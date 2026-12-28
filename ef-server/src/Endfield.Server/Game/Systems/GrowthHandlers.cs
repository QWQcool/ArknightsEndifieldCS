using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// M1 Character &amp; Weapon Growth handlers: level-up, talent/breakthrough nodes,
/// potential unlock &amp; CG, skill upgrades, weapon equip/exp/breakthrough/refine/lock/recycle.
/// </summary>
public sealed class GrowthHandlers
{
    public const int MaxCharLevel = 90;
    public const uint MaxCharPotential = 5;
    public const uint MaxWeaponRefineLevel = 5;
    public const uint DefaultMaxWeaponBreakthrough = 4;

    private readonly InventoryService _inventoryService;
    private readonly ILogger<GrowthHandlers> _logger;

    public GrowthHandlers(InventoryService inventoryService, ILogger<GrowthHandlers> logger)
    {
        _inventoryService = inventoryService;
        _logger = logger;
    }

    /// <summary>
    /// Refreshes a character's base HP and Ultimate SP from CharacterTable at its current Level and BreakStage.
    /// </summary>
    public static void RefreshCharBaseStats(CharRecord ch, AssetManager assets)
    {
        if (!assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId))
            return;
        if (!assets.Characters.TryGetValue(templateId, out var charData) || charData.Attributes.Count == 0)
            return;

        AttributeDataPack? exactMatch = null;
        AttributeDataPack? levelMatch = null;

        foreach (var pack in charData.Attributes)
        {
            var packLevel = -1;
            foreach (var attr in pack.Attribute.Attrs)
            {
                if (attr.AttrType == 0)
                {
                    packLevel = (int)Math.Round(attr.AttrValue);
                    break;
                }
            }

            if (packLevel == ch.Level)
            {
                levelMatch = pack;
                if (pack.BreakStage == (int)ch.Talents.CharBreak)
                {
                    exactMatch = pack;
                    break;
                }
            }
        }

        var selected = exactMatch
            ?? levelMatch
            ?? charData.Attributes[Math.Clamp(ch.Level - 1, 0, charData.Attributes.Count - 1)];

        foreach (var attr in selected.Attribute.Attrs)
        {
            if (attr.AttrType == EndfieldConstants.AttrMaxHp)
                ch.Hp = attr.AttrValue;
            else if (attr.AttrType == EndfieldConstants.AttrMaxUltimateSp)
                ch.UltimateSp = (float)attr.AttrValue;
        }
    }

    // -------------------------------------------------------------------------
    // Character Growth
    // -------------------------------------------------------------------------

    public async Task OnCharLevelUpAsync(
        PlayerSessionContext ctx,
        CS_CHAR_LEVEL_UP req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharObjId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharObjId} not found.", ct);
            return;
        }

        var levelCap = ResolveCharLevelCap(ch.Talents.CharBreak, ctx.Assets);
        if (ch.Level >= levelCap)
        {
            var code = levelCap < MaxCharLevel ? CODE.ErrCharLevelUpNeedBreak : CODE.ErrCharBreakLevelLimit;
            await SendErrorAsync(ctx, code, $"Character level {ch.Level} has reached cap {levelCap}.", ct);
            return;
        }

        if (req.Items.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No exp items supplied.", ct);
            return;
        }

        // Aggregate requested exp items and validate availability before mutating state
        var itemCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in req.Items)
        {
            if (string.IsNullOrWhiteSpace(item.ResId) || item.ResCount <= 0)
                continue;
            itemCounts[item.ResId] = itemCounts.TryGetValue(item.ResId, out var prev)
                ? (int)Math.Min((long)prev + item.ResCount, int.MaxValue)
                : item.ResCount;
        }

        if (itemCounts.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No valid exp items supplied.", ct);
            return;
        }

        long totalExpGain = 0;
        foreach (var (itemId, count) in itemCounts)
        {
            var expPerItem = ResolveCharExpItemGain(itemId, ctx.Assets);
            if (expPerItem <= 0)
            {
                await SendErrorAsync(ctx, CODE.ErrCharLevelUpCanNotUseItem, $"Item '{itemId}' is not a character exp item.", ct);
                return;
            }

            if (_inventoryService.GetItemCount(ctx.Player, itemId) < count)
            {
                await SendErrorAsync(ctx, CODE.ErrCharLevelUpLackItem, $"Insufficient exp item '{itemId}' (need {count}).", ct);
                return;
            }

            totalExpGain += (long)expPerItem * count;
        }

        // Simulate level progression and total gold cost
        var simLevel = ch.Level;
        long simExp = ch.Exp + totalExpGain;
        long totalGoldCost = 0;

        while (simLevel < levelCap)
        {
            var (needExp, lvGold) = ResolveCharLevelUpCost(simLevel, ctx.Assets);
            if (simExp < needExp)
                break;

            simExp -= needExp;
            simLevel++;
            totalGoldCost += lvGold;
        }

        if (simLevel >= levelCap)
            simExp = 0;

        if (totalGoldCost > 0 && _inventoryService.GetMoney(ctx.Player, "item_gold") < totalGoldCost)
        {
            await SendErrorAsync(ctx, CODE.ErrMoneyNotEnough, $"Insufficient gold (need {totalGoldCost}).", ct);
            return;
        }

        // Commit consumption and state updates
        foreach (var (itemId, count) in itemCounts)
        {
            await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, count, ct: ct);
        }

        if (totalGoldCost > 0)
        {
            await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, "item_gold", totalGoldCost, ct);
        }

        ch.Level = simLevel;
        ch.Exp = (int)Math.Clamp(simExp, 0L, int.MaxValue);
        RefreshCharBaseStats(ch, ctx.Assets);

        await ctx.SendAsync(new SC_CHAR_SYNC_LEVEL_EXP
        {
            CharObjId = ch.ObjId,
            Level = ch.Level,
            Exp = ch.Exp
        }, ct);

        await SendCharStatusAsync(ctx, ch, ct);

        await ctx.SendAsync(new SC_CHAR_LEVEL_UP
        {
            CharObjId = ch.ObjId
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: char {ObjId} leveled to Lv.{Level} (exp={Exp}, goldCost={Gold}).",
            ctx.Uid, ch.ObjId, ch.Level, ch.Exp, totalGoldCost);
    }

    public async Task OnCharUnlockTalentNodeAsync(
        PlayerSessionContext ctx,
        CS_CHAR_UNLOCK_TALENT_NODE req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharObjId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharObjId} not found.", ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(req.NodeId))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "NodeId is empty.", ct);
            return;
        }

        if (!ctx.Assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId) ||
            !ctx.Assets.CharGrowths.TryGetValue(templateId, out var growth))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonResCanNotFound, $"Growth config missing for char {ch.TemplateId}.", ct);
            return;
        }

        var nodeId = req.NodeId;
        var breakEntry = growth.CharBreakCostMap.FirstOrDefault(kv => string.Equals(kv.Key, nodeId, StringComparison.Ordinal))?.Value;
        var talentEntry = growth.TalentNodeMap.FirstOrDefault(kv => string.Equals(kv.Key, nodeId, StringComparison.Ordinal))?.Value;

        if (breakEntry is null && talentEntry is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharCanNotUnlockTalentNode, $"Unknown talent/break node '{nodeId}'.", ct);
            return;
        }

        var isCharBreakNode = breakEntry is not null && breakEntry.NodeType == EndfieldConstants.TalentNodeCharBreak;

        if (isCharBreakNode)
        {
            var targetStage = breakEntry!.BreakStage;
            if (targetStage <= ch.Talents.CharBreak)
            {
                await SendErrorAsync(ctx, CODE.ErrCharCanNotUnlockTalentNode, $"Break stage {targetStage} already unlocked.", ct);
                return;
            }

            if (targetStage != ch.Talents.CharBreak + 1)
            {
                await SendErrorAsync(ctx, CODE.ErrCharBreakStageNotNext, $"Expected break stage {ch.Talents.CharBreak + 1}, got {targetStage}.", ct);
                return;
            }

            var minRequiredLv = ResolveBreakMinLevel(targetStage, ctx.Assets);
            if (ch.Level < minRequiredLv)
            {
                await SendErrorAsync(ctx, CODE.ErrCharBreakLevelLimit, $"Character must reach Lv.{minRequiredLv} before breakthrough {targetStage}.", ct);
                return;
            }

            if (!await TryConsumeBreakCostsAsync(ctx, breakEntry.RequiredItem, ct))
                return;

            ch.Talents.CharBreak = targetStage;
            ch.LatestBreakNode = breakEntry.NodeId;
            if (!ch.UnlockedTalentNodes.Contains(nodeId, StringComparer.Ordinal))
                ch.UnlockedTalentNodes.Add(nodeId);

            RefreshCharBaseStats(ch, ctx.Assets);
            await SendCharStatusAsync(ctx, ch, ct);
        }
        else if (breakEntry is not null)
        {
            // Secondary break node (e.g. equip tier unlock)
            if (ch.UnlockedTalentNodes.Contains(nodeId, StringComparer.Ordinal))
            {
                await SendErrorAsync(ctx, CODE.ErrCharCanNotUnlockTalentNode, $"Node '{nodeId}' already unlocked.", ct);
                return;
            }

            if (breakEntry.BreakStage > ch.Talents.CharBreak)
            {
                await SendErrorAsync(ctx, CODE.ErrCharCanNotUnlockTalentNode, $"Requires break stage {breakEntry.BreakStage}.", ct);
                return;
            }

            if (!await TryConsumeBreakCostsAsync(ctx, breakEntry.RequiredItem, ct))
                return;

            ch.UnlockedTalentNodes.Add(nodeId);
        }
        else
        {
            // Regular talent node (attribute / passive skill / factory skill)
            if (ch.UnlockedTalentNodes.Contains(nodeId, StringComparer.Ordinal))
            {
                await SendErrorAsync(ctx, CODE.ErrCharCanNotUnlockTalentNode, $"Talent node '{nodeId}' already unlocked.", ct);
                return;
            }

            var reqBreak = talentEntry!.NodeType switch
            {
                EndfieldConstants.TalentNodeAttr => talentEntry.AttributeNodeInfo?.BreakStage ?? 0u,
                EndfieldConstants.TalentNodePassiveSkill => talentEntry.PassiveSkillNodeInfo?.BreakStage ?? 0u,
                EndfieldConstants.TalentNodeFactorySkill => talentEntry.FactorySkillNodeInfo?.BreakStage ?? 0u,
                _ => 0u
            };

            if (reqBreak > ch.Talents.CharBreak)
            {
                await SendErrorAsync(ctx, CODE.ErrCharCanNotUnlockTalentNode, $"Talent node '{nodeId}' requires break stage {reqBreak}.", ct);
                return;
            }

            ch.UnlockedTalentNodes.Add(nodeId);
        }

        await ctx.SendAsync(new SC_CHAR_UNLOCK_TALENT_NODE
        {
            CharObjId = ch.ObjId,
            NodeId = nodeId
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: char {ObjId} unlocked talent node '{NodeId}' (charBreak={Break}).",
            ctx.Uid, ch.ObjId, nodeId, ch.Talents.CharBreak);
    }

    public async Task OnCharPotentialUnlockAsync(
        PlayerSessionContext ctx,
        CS_CHAR_POTENTIAL_UNLOCK req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharObjId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharObjId} not found.", ct);
            return;
        }

        if (req.Level < 1 || req.Level > MaxCharPotential || req.Level != ch.PotentialLevel + 1)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrCharPotentialLevelInvalid,
                $"Invalid potential target {req.Level} for current potential {ch.PotentialLevel}.",
                ct);
            return;
        }

        // Consume potential unlock material if player holds it
        var consumedFromTable = false;
        if (ctx.Assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId) &&
            ctx.Assets.Extracted.CharPotentials.TryGetValue(templateId, out var potEntry) &&
            potEntry.PotentialUnlockBundle is not null)
        {
            var bundle = potEntry.PotentialUnlockBundle.FirstOrDefault(b => b.Level == req.Level);
            if (bundle?.ItemIds is not null)
            {
                for (var i = 0; i < bundle.ItemIds.Count; i++)
                {
                    var costItemId = bundle.ItemIds[i];
                    var costCnt = bundle.ItemCnts is not null && i < bundle.ItemCnts.Count ? bundle.ItemCnts[i] : 1;
                    if (string.IsNullOrWhiteSpace(costItemId) || costCnt <= 0)
                        continue;

                    if (InventoryService.IsWalletCurrency(costItemId, ctx.Assets))
                    {
                        if (_inventoryService.GetMoney(ctx.Player, costItemId) >= costCnt)
                        {
                            await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, costItemId, costCnt, ct);
                            consumedFromTable = true;
                        }
                    }
                    else if (_inventoryService.GetItemCount(ctx.Player, costItemId) >= costCnt)
                    {
                        await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, costItemId, costCnt, ct: ct);
                        consumedFromTable = true;
                    }
                }
            }
        }

        if (!consumedFromTable &&
            req.ItemId != 0 &&
            ctx.Assets.ItemNumToStr.TryGetValue(req.ItemId, out var reqItemStr) &&
            _inventoryService.GetItemCount(ctx.Player, reqItemStr) >= 1)
        {
            await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, reqItemStr, 1, ct: ct);
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        ch.PotentialLevel = req.Level;
        ch.PotentialUnlockTs[(int)req.Level] = nowSec;

        await ctx.SendAsync(new SC_CHAR_POTENTIAL_UNLOCK
        {
            CharObjId = ch.ObjId,
            Level = req.Level,
            UnlockTs = nowSec
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: char {ObjId} unlocked potential {Level}.", ctx.Uid, ch.ObjId, req.Level);
    }

    public async Task OnCharSetPotentialCgAsync(
        PlayerSessionContext ctx,
        CS_CHAR_SET_POTENTIAL_CG req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharObjId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharObjId} not found.", ct);
            return;
        }

        if (req.PotentialLevel < 0 || req.PotentialLevel > (int)ch.PotentialLevel)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrCharPotentialLevelInvalid,
                $"Potential level {req.PotentialLevel} is not unlocked (current={ch.PotentialLevel}).",
                ct);
            return;
        }

        var cgId = req.CgId ?? "";
        ch.PotentialCg[req.PotentialLevel] = cgId;

        await ctx.SendAsync(new SC_CHAR_SET_POTENTIAL_CG
        {
            CharObjId = ch.ObjId,
            PotentialLevel = req.PotentialLevel,
            CgId = cgId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnCharSkillLevelUpAsync(
        PlayerSessionContext ctx,
        CS_CHAR_SKILL_LEVEL_UP req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharObjId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharObjId} not found.", ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(req.SkillId))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "SkillId is empty.", ct);
            return;
        }

        if (ctx.Assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId) &&
            ctx.Assets.CharSkillMap.TryGetValue(templateId, out var skills) &&
            !skills.AllSkills.Contains(req.SkillId, StringComparer.Ordinal))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Skill '{req.SkillId}' does not belong to character '{templateId}'.", ct);
            return;
        }

        var skillMaxLv = (int)Math.Min(3 + ch.Talents.CharBreak * 3, 12);
        var curLv = ch.SkillLevels.TryGetValue(req.SkillId, out var existingLv) && existingLv > 0 ? existingLv : 1;

        if (curLv >= skillMaxLv)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrCharSkillUpLevelLimit,
                $"Skill '{req.SkillId}' is already at max level {skillMaxLv}.",
                ct);
            return;
        }

        var goldCost = 1000L * curLv;
        if (!await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, "item_gold", goldCost, ct))
        {
            await SendErrorAsync(ctx, CODE.ErrMoneyNotEnough, $"Insufficient gold for skill upgrade (need {goldCost}).", ct);
            return;
        }

        var nextLv = curLv + 1;
        ch.SkillLevels[req.SkillId] = nextLv;

        await ctx.SendAsync(new SC_CHAR_SKILL_LEVEL_UP
        {
            CharObjId = ch.ObjId,
            LevelInfo = new SKILL_LEVEL_INFO
            {
                SkillId = req.SkillId,
                SkillLevel = nextLv,
                SkillMaxLevel = skillMaxLv,
                SkillEnhancedLevel = 0
            }
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: char {ObjId} upgraded skill '{SkillId}' to Lv.{Lv}/{Max}.",
            ctx.Uid, ch.ObjId, req.SkillId, nextLv, skillMaxLv);
    }

    // -------------------------------------------------------------------------
    // Weapon Growth & Management
    // -------------------------------------------------------------------------

    public async Task OnWeaponPutOnAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_PUTON req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.Charid);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.Charid} not found.", ct);
            return;
        }

        var weapon = ctx.Player.ItemBag.FindWeapon(req.Weaponid);
        if (weapon is null)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {req.Weaponid} not found.", ct);
            return;
        }

        // Validate weapon type compatibility when both tables resolve
        if (ctx.Assets.CharNumToStr.TryGetValue(ch.TemplateId, out var charTemplateId) &&
            ctx.Assets.Characters.TryGetValue(charTemplateId, out var charData) &&
            ctx.Assets.ItemNumToStr.TryGetValue(weapon.TemplateId, out var wpnTemplateId) &&
            ctx.Assets.Weapons.TryGetValue(wpnTemplateId, out var wpnData) &&
            charData.WeaponType != wpnData.WeaponType)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Weapon type does not match character weapon type.", ct);
            return;
        }

        if (ch.WeaponInstId == weapon.InstId)
        {
            await ctx.SendAsync(new SC_WEAPON_PUTON
            {
                Charid = ch.ObjId,
                Weaponid = weapon.InstId,
                Offweaponid = 0,
                PutOffCharid = 0
            }, ct);
            return;
        }

        var oldWeaponId = ch.WeaponInstId;
        var prevOwner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
        var putOffCharId = prevOwner is not null && prevOwner.ObjId != ch.ObjId ? prevOwner.ObjId : 0UL;

        if (prevOwner is not null && prevOwner.ObjId != ch.ObjId)
        {
            prevOwner.WeaponInstId = oldWeaponId;
        }

        ch.WeaponInstId = weapon.InstId;

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, ch.ObjId, ctx.Assets));
        if (oldWeaponId != 0)
        {
            var oldWeapon = ctx.Player.ItemBag.FindWeapon(oldWeaponId);
            if (oldWeapon is not null)
                depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(oldWeapon, putOffCharId, ctx.Assets));
        }

        await SendWeaponDepotModifyAsync(ctx, depotMod, ct);

        await ctx.SendAsync(new SC_WEAPON_PUTON
        {
            Charid = ch.ObjId,
            Weaponid = weapon.InstId,
            Offweaponid = oldWeaponId,
            PutOffCharid = putOffCharId
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: char {CharId} equipped weapon {WpnId} (offWeapon={OffWpn}, prevOwner={PrevOwner}).",
            ctx.Uid, ch.ObjId, weapon.InstId, oldWeaponId, putOffCharId);
    }

    public async Task OnWeaponAddExpAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_ADD_EXP req,
        CancellationToken ct)
    {
        var weapon = ctx.Player.ItemBag.FindWeapon(req.Weaponid);
        if (weapon is null)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {req.Weaponid} not found.", ct);
            return;
        }

        var wpnData = ResolveWeaponData(weapon.TemplateId, ctx.Assets);
        var maxLv = wpnData is { MaxLv: > 0 } ? wpnData.MaxLv : 90u;
        var currentCap = ResolveWeaponLevelCap(weapon.BreakthroughLv, wpnData, ctx.Assets);

        if (weapon.WeaponLv >= maxLv)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponMaxLevel, $"Weapon {weapon.InstId} is already at max level {maxLv}.", ct);
            return;
        }

        if (weapon.WeaponLv >= currentCap)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNeedBreakthrough, $"Weapon {weapon.InstId} must break through at Lv.{currentCap}.", ct);
            return;
        }

        // Validate exp items and fodder weapons before mutating anything
        var costItems = new List<(string ItemId, int Count)>();
        ulong totalExpGain = 0;

        foreach (var (itemId, rawCount) in req.CostItemId2Count)
        {
            if (string.IsNullOrWhiteSpace(itemId) || rawCount == 0)
                continue;

            var count = (int)Math.Min(rawCount, (ulong)int.MaxValue);
            var itemExp = ResolveWeaponExpItemGain(itemId, ctx.Assets);
            if (itemExp == 0)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponAddExpCostInvalidItem, $"Item '{itemId}' is not a valid weapon exp item.", ct);
                return;
            }

            if (_inventoryService.GetItemCount(ctx.Player, itemId) < count)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponAddExpCostFailed, $"Insufficient weapon exp item '{itemId}' (need {count}).", ct);
                return;
            }

            costItems.Add((itemId, count));
            totalExpGain += itemExp * (ulong)count;
        }

        var fodderWeapons = new List<WeaponRecord>();
        var seenFodder = new HashSet<ulong>();

        foreach (var costWpnId in req.CostWeaponIds)
        {
            if (costWpnId == weapon.InstId)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponAddExpCostItSelf, "Weapon cannot consume itself for exp.", ct);
                return;
            }

            if (!seenFodder.Add(costWpnId))
                continue;

            var fodder = ctx.Player.ItemBag.FindWeapon(costWpnId);
            if (fodder is null)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Cost weapon {costWpnId} not found.", ct);
                return;
            }

            if (fodder.IsLocked)
            {
                await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked, $"Cost weapon {costWpnId} is locked.", ct);
                return;
            }

            if (ctx.Player.CharBag.FindWithWeapon(costWpnId) is not null)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostWithChar, $"Cost weapon {costWpnId} is equipped.", ct);
                return;
            }

            if (fodder.AttachGemId != 0)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostWithGem, $"Cost weapon {costWpnId} has an attached gem.", ct);
                return;
            }

            fodderWeapons.Add(fodder);
            totalExpGain += ResolveWeaponFodderExp(fodder, ctx.Assets);
        }

        if (costItems.Count == 0 && fodderWeapons.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No exp items or fodder weapons supplied.", ct);
            return;
        }

        // Simulate weapon level progression using WeaponUpgradeCurves
        var curveLookup = BuildWeaponCurveLookup(wpnData, ctx.Assets);
        var simLv = weapon.WeaponLv;
        var simExp = weapon.Exp + totalExpGain;
        long totalGoldCost = 0;

        while (simLv < currentCap)
        {
            ulong needExp;
            long lvGold;
            if (curveLookup is not null && curveLookup.TryGetValue(simLv, out var lvEntry) && lvEntry.LvUpExp > 0)
            {
                needExp = lvEntry.LvUpExp;
                lvGold = Math.Max(0L, lvEntry.LvUpGold);
            }
            else
            {
                needExp = 100UL * simLv;
                lvGold = simLv >= 10 ? 10L * simLv : 0L;
            }

            if (simExp < needExp)
                break;

            simExp -= needExp;
            simLv++;
            totalGoldCost += lvGold;
        }

        if (simLv >= currentCap)
            simExp = 0;

        if (totalGoldCost > 0 && _inventoryService.GetMoney(ctx.Player, "item_gold") < totalGoldCost)
        {
            await SendErrorAsync(ctx, CODE.ErrMoneyNotEnough, $"Insufficient gold for weapon upgrade (need {totalGoldCost}).", ct);
            return;
        }

        // Commit consumption
        foreach (var (itemId, count) in costItems)
        {
            await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, count, ct: ct);
        }

        if (totalGoldCost > 0)
        {
            await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, "item_gold", totalGoldCost, ct);
        }

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        foreach (var fodder in fodderWeapons)
        {
            ctx.Player.ItemBag.Weapons.Remove(fodder);
            depotMod.DelInstList.Add(fodder.InstId);
        }

        weapon.WeaponLv = simLv;
        weapon.Exp = simExp;

        var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
        depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL, ctx.Assets));
        await SendWeaponDepotModifyAsync(ctx, depotMod, ct);

        await ctx.SendAsync(new SC_WEAPON_ADD_EXP
        {
            Weaponid = weapon.InstId,
            NewExp = weapon.Exp,
            WeaponLv = weapon.WeaponLv
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: weapon {WpnId} upgraded to Lv.{Lv} (exp={Exp}, goldCost={Gold}).",
            ctx.Uid, weapon.InstId, weapon.WeaponLv, weapon.Exp, totalGoldCost);
    }

    public async Task OnWeaponBreakthroughAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_BREAKTHROUGH req,
        CancellationToken ct)
    {
        var weapon = ctx.Player.ItemBag.FindWeapon(req.Weaponid);
        if (weapon is null)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {req.Weaponid} not found.", ct);
            return;
        }

        var wpnData = ResolveWeaponData(weapon.TemplateId, ctx.Assets);
        var nextBt = weapon.BreakthroughLv + 1;
        var nextStep = FindWeaponBreakStep(nextBt, wpnData, ctx.Assets);

        uint requiredLv;
        long goldCost;
        List<ItemCountEntry>? breakItems;

        if (nextStep is not null)
        {
            requiredLv = nextStep.BreakthroughLv;
            goldCost = Math.Max(0L, nextStep.BreakthroughGold);
            breakItems = nextStep.BreakItemList;
        }
        else if (wpnData is null || string.IsNullOrEmpty(wpnData.BreakthroughTemplateId) ||
                 !ctx.Assets.Extracted.WeaponBreakThroughs.ContainsKey(wpnData.BreakthroughTemplateId))
        {
            if (nextBt > DefaultMaxWeaponBreakthrough)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponNotNeedBreakthrough, "Weapon is already at max breakthrough.", ct);
                return;
            }
            requiredLv = nextBt * 20u;
            goldCost = nextBt * 2000L;
            breakItems = null;
        }
        else
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotNeedBreakthrough, "Weapon is already at max breakthrough.", ct);
            return;
        }

        if (weapon.WeaponLv < requiredLv)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrWeaponNotNeedBreakthrough,
                $"Weapon must reach Lv.{requiredLv} before breakthrough {nextBt} (current Lv.{weapon.WeaponLv}).",
                ct);
            return;
        }

        if (goldCost > 0 && !await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, "item_gold", goldCost, ct))
        {
            await SendErrorAsync(ctx, CODE.ErrMoneyNotEnough, $"Insufficient gold for weapon breakthrough (need {goldCost}).", ct);
            return;
        }

        if (breakItems is not null)
        {
            foreach (var item in breakItems)
            {
                if (string.IsNullOrWhiteSpace(item.Id) || item.Count <= 0)
                    continue;
                if (_inventoryService.GetItemCount(ctx.Player, item.Id) >= item.Count)
                {
                    await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, item.Id, item.Count, ct: ct);
                }
            }
        }

        weapon.BreakthroughLv = nextBt;

        var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL, ctx.Assets));
        await SendWeaponDepotModifyAsync(ctx, depotMod, ct);

        await ctx.SendAsync(new SC_WEAPON_BREAKTHROUGH
        {
            Weaponid = weapon.InstId,
            BreakthroughLv = weapon.BreakthroughLv
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: weapon {WpnId} broke through to stage {Stage}.",
            ctx.Uid, weapon.InstId, weapon.BreakthroughLv);
    }

    public async Task OnWeaponRefineUpgradeAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_REFINE_UPGRADE req,
        CancellationToken ct)
    {
        var weapon = ctx.Player.ItemBag.FindWeapon(req.Weaponid);
        if (weapon is null)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {req.Weaponid} not found.", ct);
            return;
        }

        if (weapon.RefineLv >= MaxWeaponRefineLevel)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponRefineLvInvalid, "Weapon is already at max refine level.", ct);
            return;
        }

        if (req.UpgradeRefineLv > 0 &&
            (req.UpgradeRefineLv <= weapon.RefineLv || req.UpgradeRefineLv > MaxWeaponRefineLevel))
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrWeaponRefineLvInvalid,
                $"Invalid target refine level {req.UpgradeRefineLv} (current={weapon.RefineLv}, max={MaxWeaponRefineLevel}).",
                ct);
            return;
        }

        var costWeapons = new List<WeaponRecord>();
        var seenWeaponIds = new HashSet<ulong>();
        ulong providedUnits = 0;

        foreach (var costWpnId in req.CostWeaponIds)
        {
            if (costWpnId == weapon.InstId)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostInstIdInvalid, "Cannot refine weapon with itself.", ct);
                return;
            }

            if (!seenWeaponIds.Add(costWpnId))
                continue;

            var costWpn = ctx.Player.ItemBag.FindWeapon(costWpnId);
            if (costWpn is null)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Cost weapon {costWpnId} not found.", ct);
                return;
            }

            if (costWpn.TemplateId != weapon.TemplateId)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostInstIdInvalid, "Cost weapon template does not match target weapon.", ct);
                return;
            }

            if (costWpn.IsLocked)
            {
                await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked, $"Cost weapon {costWpnId} is locked.", ct);
                return;
            }

            if (ctx.Player.CharBag.FindWithWeapon(costWpnId) is not null)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostWithChar, $"Cost weapon {costWpnId} is equipped.", ct);
                return;
            }

            if (costWpn.AttachGemId != 0)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostWithGem, $"Cost weapon {costWpnId} has an attached gem.", ct);
                return;
            }

            costWeapons.Add(costWpn);
            providedUnits += 1UL + costWpn.RefineLv;
        }

        var costItems = new List<(string ItemId, int Count)>();
        foreach (var (itemId, rawCount) in req.CostWeaponPotentialUpItems)
        {
            if (string.IsNullOrWhiteSpace(itemId) || rawCount == 0)
                continue;

            var count = (int)Math.Min(rawCount, (ulong)int.MaxValue);
            if (_inventoryService.GetItemCount(ctx.Player, itemId) < count)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostNotEnough, $"Insufficient refine item '{itemId}' (need {count}).", ct);
                return;
            }

            costItems.Add((itemId, count));
            providedUnits += (ulong)count;
        }

        if (providedUnits == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostNotEnough, "No refine materials or duplicate weapons supplied.", ct);
            return;
        }

        uint targetRefineLv;
        if (req.UpgradeRefineLv > 0)
        {
            var needed = req.UpgradeRefineLv - weapon.RefineLv;
            if (providedUnits < needed)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponRefineCostNotEnough, $"Need {needed} refine units, only {providedUnits} provided.", ct);
                return;
            }
            targetRefineLv = req.UpgradeRefineLv;
        }
        else
        {
            targetRefineLv = (uint)Math.Min(MaxWeaponRefineLevel, weapon.RefineLv + providedUnits);
        }

        // Commit consumption
        foreach (var (itemId, count) in costItems)
        {
            await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, count, ct: ct);
        }

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        foreach (var costWpn in costWeapons)
        {
            ctx.Player.ItemBag.Weapons.Remove(costWpn);
            depotMod.DelInstList.Add(costWpn.InstId);
        }

        weapon.RefineLv = targetRefineLv;

        var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
        depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL, ctx.Assets));
        await SendWeaponDepotModifyAsync(ctx, depotMod, ct);

        await ctx.SendAsync(new SC_WEAPON_REFINE_UPGRADE
        {
            Weaponid = weapon.InstId,
            RefineLv = weapon.RefineLv
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: weapon {WpnId} refined to Lv.{RefineLv}.", ctx.Uid, weapon.InstId, weapon.RefineLv);
    }

    public async Task OnWeaponBatchLockAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_BATCH_LOCK req,
        CancellationToken ct)
    {
        var depotMod = new SCD_ITEM_DEPOT_MODIFY();

        switch (req.Mode)
        {
            case WEAPON_BATCH_LOCK_MODE.LockAllFiveStar:
            case WEAPON_BATCH_LOCK_MODE.UnlockAllFiveStar:
            {
                var targetLock = req.Mode == WEAPON_BATCH_LOCK_MODE.LockAllFiveStar;
                foreach (var wpn in ctx.Player.ItemBag.Weapons)
                {
                    var data = ResolveWeaponData(wpn.TemplateId, ctx.Assets);
                    if (data?.Rarity != 5)
                        continue;
                    if (wpn.IsLocked == targetLock)
                        continue;

                    wpn.IsLocked = targetLock;
                    var owner = ctx.Player.CharBag.FindWithWeapon(wpn.InstId);
                    depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(wpn, owner?.ObjId ?? 0UL, ctx.Assets));
                }
                break;
            }
            case WEAPON_BATCH_LOCK_MODE.UnlockFiveStarBeyondPotentialCap:
            {
                var fiveStarByTemplate = ctx.Player.ItemBag.Weapons
                    .Where(w => ResolveWeaponData(w.TemplateId, ctx.Assets)?.Rarity == 5)
                    .GroupBy(w => w.TemplateId);

                foreach (var group in fiveStarByTemplate)
                {
                    // Keep the highest-progress / equipped copies locked up to 6 copies (base + 5 refines)
                    var ordered = group
                        .OrderByDescending(w => ctx.Player.CharBag.FindWithWeapon(w.InstId) is not null)
                        .ThenByDescending(w => w.RefineLv)
                        .ThenByDescending(w => w.WeaponLv)
                        .ThenBy(w => w.InstId)
                        .ToList();

                    uint accumulatedCopies = 0;
                    foreach (var wpn in ordered)
                    {
                        var copyWeight = 1u + wpn.RefineLv;
                        if (accumulatedCopies >= 1u + MaxWeaponRefineLevel)
                        {
                            if (wpn.IsLocked &&
                                wpn.WeaponLv <= 1 &&
                                wpn.RefineLv == 0 &&
                                ctx.Player.CharBag.FindWithWeapon(wpn.InstId) is null)
                            {
                                wpn.IsLocked = false;
                                depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(wpn, 0UL, ctx.Assets));
                            }
                        }
                        else
                        {
                            accumulatedCopies += copyWeight;
                        }
                    }
                }
                break;
            }
        }

        if (depotMod.InstList.Count > 0)
            await SendWeaponDepotModifyAsync(ctx, depotMod, ct);

        await ctx.SendAsync(new SC_WEAPON_BATCH_LOCK
        {
            Mode = req.Mode
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnWeaponRecycleAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_RECYCLE req,
        CancellationToken ct)
    {
        if (req.WeaponIds.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No weapons specified for recycle.", ct);
            return;
        }

        var toRecycle = new List<WeaponRecord>();
        var seen = new HashSet<ulong>();

        foreach (var wpnId in req.WeaponIds)
        {
            if (!seen.Add(wpnId))
                continue;

            var wpn = ctx.Player.ItemBag.FindWeapon(wpnId);
            if (wpn is null)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {wpnId} not found.", ct);
                return;
            }

            if (wpn.IsLocked)
            {
                await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked, $"Weapon {wpnId} is locked.", ct);
                return;
            }

            if (ctx.Player.CharBag.FindWithWeapon(wpnId) is not null || wpn.AttachGemId != 0)
            {
                await SendErrorAsync(ctx, CODE.ErrWeaponCannotRecycle, $"Weapon {wpnId} is equipped or has an attached gem.", ct);
                return;
            }

            toRecycle.Add(wpn);
        }

        var rewards = new Dictionary<string, int>(StringComparer.Ordinal);
        var depotMod = new SCD_ITEM_DEPOT_MODIFY();

        foreach (var wpn in toRecycle)
        {
            ctx.Player.ItemBag.Weapons.Remove(wpn);
            depotMod.DelInstList.Add(wpn.InstId);

            var data = ResolveWeaponData(wpn.TemplateId, ctx.Assets);
            var rarity = data?.Rarity ?? 3u;
            var (rewardItemId, baseCount) = rarity switch
            {
                >= 6 => ("item_weapon_expcard_high", 3),
                5 => ("item_weapon_expcard_high", 1),
                4 => ("item_weapon_expcard_mid", 2),
                _ => ("item_weapon_expcard_low", 2)
            };

            rewards[rewardItemId] = rewards.TryGetValue(rewardItemId, out var c) ? c + baseCount : baseCount;

            if (wpn.WeaponLv > 1)
            {
                var levelBonus = Math.Max(1, (int)(wpn.WeaponLv / 10));
                rewards["item_weapon_expcard_mid"] = rewards.TryGetValue("item_weapon_expcard_mid", out var m)
                    ? m + levelBonus
                    : levelBonus;
            }
        }

        await SendWeaponDepotModifyAsync(ctx, depotMod, ct);

        var resp = new SC_WEAPON_RECYCLE();
        foreach (var (itemId, count) in rewards)
        {
            await _inventoryService.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
            resp.ItemList[itemId] = count;
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: recycled {Count} weapon(s).", ctx.Uid, toRecycle.Count);
    }

    // -------------------------------------------------------------------------
    // Private Helpers
    // -------------------------------------------------------------------------

    private async Task<bool> TryConsumeBreakCostsAsync(
        PlayerSessionContext ctx,
        List<ItemCountEntry>? requiredItems,
        CancellationToken ct)
    {
        if (requiredItems is null || requiredItems.Count == 0)
            return true;

        long goldNeeded = 0;
        foreach (var reqItem in requiredItems)
        {
            if (reqItem.Count <= 0) continue;
            if (string.Equals(reqItem.Id, "item_gold", StringComparison.Ordinal))
                goldNeeded += reqItem.Count;
        }

        if (goldNeeded > 0 && _inventoryService.GetMoney(ctx.Player, "item_gold") < goldNeeded)
        {
            await SendErrorAsync(ctx, CODE.ErrMoneyNotEnough, $"Insufficient gold (need {goldNeeded}).", ct);
            return false;
        }

        if (goldNeeded > 0)
            await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, "item_gold", goldNeeded, ct);

        foreach (var reqItem in requiredItems)
        {
            if (string.IsNullOrWhiteSpace(reqItem.Id) || reqItem.Count <= 0)
                continue;
            if (string.Equals(reqItem.Id, "item_gold", StringComparison.Ordinal))
                continue;

            if (InventoryService.IsWalletCurrency(reqItem.Id, ctx.Assets))
            {
                if (_inventoryService.GetMoney(ctx.Player, reqItem.Id) >= reqItem.Count)
                    await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, reqItem.Id, reqItem.Count, ct);
            }
            else if (_inventoryService.GetItemCount(ctx.Player, reqItem.Id) >= reqItem.Count)
            {
                await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, reqItem.Id, reqItem.Count, ct: ct);
            }
        }

        return true;
    }

    private static int ResolveCharLevelCap(uint breakStage, AssetManager assets)
    {
        if (assets.CharBreakStages.TryGetValue(breakStage, out var stage) && stage.MaxCharLevel > 0)
            return (int)Math.Min(stage.MaxCharLevel, (uint)MaxCharLevel);
        if (assets.Extracted.CharBreakCaps.TryGetValue((int)breakStage, out var cap) && cap.MaxLevel > 0)
            return Math.Min(cap.MaxLevel, MaxCharLevel);

        return breakStage switch
        {
            0 => 20,
            1 => 40,
            2 => 60,
            3 => 80,
            _ => MaxCharLevel
        };
    }

    private static int ResolveBreakMinLevel(uint targetBreakStage, AssetManager assets)
    {
        if (assets.CharBreakStages.TryGetValue(targetBreakStage, out var stage) && stage.MinCharLevel > 0)
            return (int)stage.MinCharLevel;
        return (int)(targetBreakStage * 20u);
    }

    private static int ResolveCharExpItemGain(string itemId, AssetManager assets)
    {
        if (assets.Extracted.CharExpItems.TryGetValue(itemId, out var entry) && entry.ExpGain > 0)
            return entry.ExpGain;

        return itemId switch
        {
            "item_expcard_stage1_low" => 200,
            "item_expcard_stage1_mid" => 1000,
            "item_expcard_stage1_high" => 10000,
            "item_expcard_stage2_low" => 1000,
            "item_expcard_stage2_high" => 10000,
            _ => 0
        };
    }

    private static (int NeedExp, long GoldCost) ResolveCharLevelUpCost(int currentLevel, AssetManager assets)
    {
        if (assets.Extracted.CharLevelUps.TryGetValue(currentLevel, out var entry) && entry.Exp > 0)
            return (entry.Exp, Math.Max(0, entry.Gold));
        return (Math.Max(20, currentLevel * 100), currentLevel >= 10 ? currentLevel * 10L : 0L);
    }

    private static WeaponBasicData? ResolveWeaponData(int templateId, AssetManager assets)
    {
        if (!assets.ItemNumToStr.TryGetValue(templateId, out var strId))
            return null;
        return assets.Weapons.TryGetValue(strId, out var data) ? data : null;
    }

    private static uint ResolveWeaponLevelCap(uint breakthroughLv, WeaponBasicData? wpnData, AssetManager assets)
    {
        var maxLv = wpnData is { MaxLv: > 0 } ? wpnData.MaxLv : 90u;
        var nextStep = FindWeaponBreakStep(breakthroughLv + 1, wpnData, assets);
        if (nextStep is not null && nextStep.BreakthroughLv > 0)
            return Math.Min(nextStep.BreakthroughLv, maxLv);

        if (wpnData is not null &&
            !string.IsNullOrEmpty(wpnData.BreakthroughTemplateId) &&
            assets.Extracted.WeaponBreakThroughs.ContainsKey(wpnData.BreakthroughTemplateId))
        {
            return maxLv;
        }

        return breakthroughLv switch
        {
            0 => Math.Min(20u, maxLv),
            1 => Math.Min(40u, maxLv),
            2 => Math.Min(60u, maxLv),
            3 => Math.Min(80u, maxLv),
            _ => maxLv
        };
    }

    private static WeaponBreakThroughStepEntry? FindWeaponBreakStep(
        uint showLv,
        WeaponBasicData? wpnData,
        AssetManager assets)
    {
        if (wpnData is null || string.IsNullOrEmpty(wpnData.BreakthroughTemplateId))
            return null;
        if (!assets.Extracted.WeaponBreakThroughs.TryGetValue(wpnData.BreakthroughTemplateId, out var tmpl) ||
            tmpl.List is null)
            return null;

        return tmpl.List.FirstOrDefault(s => s.BreakthroughShowLv == showLv);
    }

    private static Dictionary<uint, WeaponUpgradeLevelEntry>? BuildWeaponCurveLookup(
        WeaponBasicData? wpnData,
        AssetManager assets)
    {
        if (wpnData is null || string.IsNullOrEmpty(wpnData.LevelTemplateId))
            return null;
        if (!assets.Extracted.WeaponUpgradeCurves.TryGetValue(wpnData.LevelTemplateId, out var curve) ||
            curve.List is null ||
            curve.List.Count == 0)
            return null;

        var dict = new Dictionary<uint, WeaponUpgradeLevelEntry>(curve.List.Count);
        foreach (var entry in curve.List)
            dict[entry.WeaponLv] = entry;
        return dict;
    }

    private static ulong ResolveWeaponExpItemGain(string itemId, AssetManager assets)
    {
        if (assets.Extracted.WeaponExpItemsById.TryGetValue(itemId, out var entry) && entry.ItemExp > 0)
            return entry.ItemExp;

        return itemId switch
        {
            "item_weapon_expcard_low" => 200UL,
            "item_weapon_expcard_mid" => 1000UL,
            "item_weapon_expcard_high" => 10000UL,
            _ => 0UL
        };
    }

    private static ulong ResolveWeaponFodderExp(WeaponRecord fodder, AssetManager assets)
    {
        var data = ResolveWeaponData(fodder.TemplateId, assets);
        var rarity = data?.Rarity ?? 3u;
        var baseExp = rarity switch
        {
            >= 6 => 30000UL,
            5 => 10000UL,
            4 => 1500UL,
            _ => 500UL
        };

        return baseExp + (fodder.Exp * 8UL) / 10UL + (fodder.WeaponLv > 1 ? (ulong)(fodder.WeaponLv - 1) * 100UL : 0UL);
    }

    private static ValueTask SendCharStatusAsync(PlayerSessionContext ctx, CharRecord ch, CancellationToken ct) =>
        ctx.SendAsync(new SC_CHAR_SYNC_STATUS
        {
            Objid = ch.ObjId,
            IsDead = ch.IsDead,
            BattleInfo = new BATTLE_INFO
            {
                Hp = ch.Hp,
                Ultimatesp = ch.UltimateSp
            }
        }, ct);

    private static ValueTask SendWeaponDepotModifyAsync(
        PlayerSessionContext ctx,
        SCD_ITEM_DEPOT_MODIFY depotMod,
        CancellationToken ct)
    {
        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
        scopeMod.Depot[1] = depotMod;
        return ctx.SendAsync(scopeMod, ct);
    }

    private static ValueTask SendErrorAsync(PlayerSessionContext ctx, CODE code, string details, CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)code,
            Details = details
        }, ct);
}
