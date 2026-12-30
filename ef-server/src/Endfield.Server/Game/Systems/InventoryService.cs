using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Authoritative mutation helper for Wallet currencies, Stackable Depot items, Factory Depot items,
/// Weapons, Characters, RewardTable bundles, Adventure EXP, and Stamina.
/// Works both for live online sessions (pushing SC_* notifications immediately) and offline player saves.
/// </summary>
public sealed class InventoryService
{
    public const int DefaultStackableDepotType = 4;

    private readonly TrainerStateStore _trainers;

    public InventoryService(TrainerStateStore trainers)
    {
        _trainers = trainers;
    }

    internal static readonly HashSet<string> WalletItemIds = new(StringComparer.Ordinal)
    {
        "item_diamond",
        "item_gold",
        "item_originium_recharge",
        "item_domain_tundra_coupon",
        "item_domain_jinlong_coupon",
        "item_gachabyproducts_weapongold",
        "item_gachabyproducts_weaponticket",
        "item_gachabyproducts_charticket",
        "item_gachabyproducts_potentialticket",
        "item_inn_gold",
        "item_cardgame_gold_1",
        "item_activity_cardgame_token_1"
    };

    public static bool IsWalletCurrency(string itemId, AssetManager assets) =>
        assets.ResolveCanonicalItemDepot(itemId) == 0;

    public long GetMoney(PlayerSaveData player, string moneyId) =>
        player.Wallet.TryGetValue(moneyId, out var amount) ? amount : 0L;

    public async Task<long> AddMoneyAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string moneyId,
        long delta,
        CancellationToken ct)
    {
        var current = GetMoney(player, moneyId);
        var next = Math.Max(0L, current + delta);
        player.Wallet[moneyId] = next;

        if (liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_WALLET_SYNC_MONEY
            {
                Id = moneyId,
                Amount = next,
                OpAmount = delta
            }, ct);
        }

        return next;
    }

    public async Task<bool> TryConsumeMoneyAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string moneyId,
        long cost,
        CancellationToken ct)
    {
        if (cost <= 0) return true;
        if (_trainers.GetOrDefault(player.Uid).NoItemConsume) return true;
        if (GetMoney(player, moneyId) < cost) return false;
        await AddMoneyAsync(player, liveCtx, moneyId, -cost, ct);
        return true;
    }

    public int GetItemCount(PlayerSaveData player, string itemId, int depotType = DefaultStackableDepotType)
    {
        if (depotType is >= 1 and <= 3)
            return 0;
        return player.ItemBag.StackableDepot.TryGetValue(depotType, out var depot) &&
               depot.TryGetValue(itemId, out var count)
            ? count
            : 0;
    }

    public int GetFactoryDepotCount(PlayerSaveData player, string chapterId, string itemId)
    {
        if (string.IsNullOrWhiteSpace(chapterId))
            chapterId = player.Factory.CurrentChapterId;
        return player.ItemBag.FactoryDepot.TryGetValue(chapterId, out var depot) &&
               depot.TryGetValue(itemId, out var count)
            ? count
            : 0;
    }

    public async Task<int> AddStackableItemAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string itemId,
        int delta,
        int depotType = DefaultStackableDepotType,
        CancellationToken ct = default)
    {
        if (depotType is >= 1 and <= 3)
            return 0;
        var depot = player.ItemBag.GetOrAddDepot(depotType);
        var current = depot.TryGetValue(itemId, out var c) ? c : 0;
        var next = Math.Max(0, current + delta);
        if (next == 0)
            depot.Remove(itemId);
        else
            depot[itemId] = next;

        if (liveCtx is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.Items[itemId] = next;
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[depotType] = depotMod;
            await liveCtx.SendAsync(scopeMod, ct);
        }

        return next;
    }

    public async Task<int> AddFactoryDepotItemAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string chapterId,
        string itemId,
        int delta,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(chapterId))
            chapterId = player.Factory.CurrentChapterId;

        var depot = player.ItemBag.GetOrAddFactoryDepot(chapterId);
        var current = depot.TryGetValue(itemId, out var c) ? c : 0;
        var next = Math.Max(0, current + delta);
        if (next == 0)
            depot.Remove(itemId);
        else
            depot[itemId] = next;

        if (liveCtx is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.Items[itemId] = next;
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY
            {
                ScopeName = 1,
                CurrentChapterId = chapterId
            };
            scopeMod.FactoryDepot[chapterId] = depotMod;
            await liveCtx.SendAsync(scopeMod, ct);
        }

        return next;
    }

    public async Task<bool> TryConsumeStackableItemAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string itemId,
        int count,
        int depotType = DefaultStackableDepotType,
        CancellationToken ct = default)
    {
        if (count <= 0) return true;
        if (depotType is >= 1 and <= 3) return false;
        if (_trainers.GetOrDefault(player.Uid).NoItemConsume) return true;
        if (GetItemCount(player, itemId, depotType) < count) return false;
        await AddStackableItemAsync(player, liveCtx, itemId, -count, depotType, ct);
        return true;
    }

    public async Task<WeaponRecord?> GrantWeaponAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string weaponTemplateStrId,
        uint level = 1,
        uint breakthroughLv = 0,
        uint refineLv = 0,
        CancellationToken ct = default)
    {
        if (!assets.ItemStrToNum.TryGetValue(weaponTemplateStrId, out var tmplNum) || tmplNum == 0)
            return null;

        var weapon = player.ItemBag.AddWeapon(tmplNum, level, breakthroughLv);
        weapon.RefineLv = refineLv;

        if (liveCtx is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, equipCharObjId: 0, assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[1] = depotMod;
            await liveCtx.SendAsync(scopeMod, ct);
        }

        return weapon;
    }

    public async Task<EquipRecord?> GrantEquipAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string equipTemplateStrId,
        CancellationToken ct = default)
    {
        if (!assets.ItemStrToNum.TryGetValue(equipTemplateStrId, out var tmplNum) || tmplNum == 0)
            return null;

        var equip = player.ItemBag.AddEquip(tmplNum);

        if (liveCtx is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, equipCharObjId: 0, assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[3] = depotMod;
            await liveCtx.SendAsync(scopeMod, ct);
        }

        return equip;
    }

    public async Task<GemRecord?> GrantGemAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string gemTemplateStrId,
        int domainId = 1,
        List<GemTermRecord>? terms = null,
        CancellationToken ct = default)
    {
        if (!assets.ItemStrToNum.TryGetValue(gemTemplateStrId, out var tmplNum) || tmplNum == 0)
            return null;

        var resolvedTerms = terms;
        if (resolvedTerms is null)
        {
            resolvedTerms = [];
            if (assets.StrIdNumCategories.TryGetValue("weapon_gem_term_id", out var termDict) && termDict.Count > 0)
            {
                foreach (var termNumId in termDict.Values.OrderBy(x => x).Take(3))
                {
                    resolvedTerms.Add(new GemTermRecord
                    {
                        TermNumId = termNumId,
                        Cost = 1
                    });
                }
            }
        }

        var gem = player.ItemBag.AddGem(tmplNum, domainId, resolvedTerms);

        if (liveCtx is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeaponId: 0, assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[2] = depotMod;
            await liveCtx.SendAsync(scopeMod, ct);
        }

        return gem;
    }

    public async Task<CharRecord?> GrantCharacterAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string charTemplateId,
        int level = 1,
        uint potentialLevel = 0,
        CancellationToken ct = default)
    {
        charTemplateId = DefaultPlayerFactory.NormalizeEndminTemplateId(charTemplateId);
        if (!assets.CharStrToNum.TryGetValue(charTemplateId, out var charIdNum))
            return null;
        if (!assets.CharSkillMap.TryGetValue(charTemplateId, out var skills))
            return null;

        var existing = player.CharBag.FindByTemplateId(charIdNum);
        if (existing is not null)
        {
            if (existing.PotentialLevel < 5)
                existing.PotentialLevel = Math.Min(5u, Math.Max(existing.PotentialLevel + 1, potentialLevel));
            return existing;
        }

        var breakStage = assets.BreakStageForLevel((uint)Math.Max(1, level));
        var weaponTmplId = assets.ResolveDefaultWeaponTemplateId(charTemplateId);
        var weapon = player.ItemBag.AddWeapon(weaponTmplId, (uint)Math.Max(1, level), breakStage);

        double hp = 100.0;
        float sp = 100.0f;
        if (assets.Characters.TryGetValue(charTemplateId, out var charData) && charData.Attributes.Count > 0)
        {
            var idx = Math.Clamp(level - 1, 0, charData.Attributes.Count - 1);
            foreach (var attr in charData.Attributes[idx].Attribute.Attrs)
            {
                if (attr.AttrType == EndfieldConstants.AttrMaxHp) hp = attr.AttrValue;
                else if (attr.AttrType == EndfieldConstants.AttrMaxUltimateSp) sp = (float)attr.AttrValue;
            }
        }

        var skillLevels = new Dictionary<string, int>(StringComparer.Ordinal);
        var defaultSkillLv = Math.Max(1, (int)Math.Min(3 + breakStage * 3, 12));
        foreach (var s in skills.AllSkills)
            skillLevels[s] = level <= 1 ? 1 : defaultSkillLv;

        var newChar = player.CharBag.AddChar(new CharRecord
        {
            TemplateId = charIdNum,
            Level = Math.Clamp(level, 1, 90),
            Exp = 0,
            IsDead = false,
            Hp = hp,
            UltimateSp = sp,
            WeaponInstId = weapon.InstId,
            OwnTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            EquipMedicineId = 0,
            PotentialLevel = Math.Min(5u, potentialLevel),
            Talents = new CharTalentsRecord
            {
                CharBreak = breakStage,
                Attr = breakStage,
                PassiveSkill = breakStage,
                FactorySkill = breakStage
            },
            SkillLevels = skillLevels
        });

        if (liveCtx is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, newChar.ObjId, assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[1] = depotMod;
            await liveCtx.SendAsync(scopeMod, ct);

            var charInfo = CharPacketBuilder.BuildCharInfo(newChar, assets, includeTalents: true);
            if (charInfo is not null)
            {
                await liveCtx.SendAsync(new SC_CHAR_BAG_ADD_CHAR
                {
                    Char = charInfo,
                    ScopeName = 1
                }, ct);
            }
        }

        return newChar;
    }

    public async Task GrantItemOrCurrencyAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string itemId,
        long count,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
            return;

        if (itemId == "item_adventureexp" || itemId == "item_adventure_exp" || itemId == "item_player_exp")
        {
            await AddAdventureExpAsync(player, liveCtx, assets, count, ct);
            return;
        }

        if (assets.Extracted.Items.TryGetValue(itemId, out var itemEntry))
        {
            if (itemEntry.Type == 6)
            {
                for (var i = 0; i < Math.Min(count, 50); i++)
                    await GrantEquipAsync(player, liveCtx, assets, itemId, ct);
                return;
            }

            if (itemEntry.Type == 19)
            {
                for (var i = 0; i < Math.Min(count, 50); i++)
                    await GrantGemAsync(player, liveCtx, assets, itemId, ct: ct);
                return;
            }

            if (itemEntry.Type == 5)
            {
                for (var i = 0; i < Math.Min(count, 50); i++)
                    await GrantWeaponAsync(player, liveCtx, assets, itemId, ct: ct);
                return;
            }
        }

        if (assets.Weapons.ContainsKey(itemId))
        {
            for (var i = 0; i < Math.Min(count, 50); i++)
                await GrantWeaponAsync(player, liveCtx, assets, itemId, ct: ct);
            return;
        }

        if (assets.Characters.ContainsKey(itemId) && assets.CharSkillMap.ContainsKey(itemId))
        {
            await GrantCharacterAsync(player, liveCtx, assets, itemId, ct: ct);
            return;
        }

        if (IsWalletCurrency(itemId, assets))
        {
            await AddMoneyAsync(player, liveCtx, itemId, count, ct);
            return;
        }

        await AddStackableItemAsync(player, liveCtx, itemId, (int)Math.Min(count, int.MaxValue), DefaultStackableDepotType, ct);
    }

    public async Task<List<(string Id, long Count)>> GrantRewardByIdAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string? rewardId,
        int multiplier = 1,
        bool sendToast = false,
        CancellationToken ct = default,
        int rewardSourceType = 1)
    {
        var granted = new List<(string Id, long Count)>();
        if (string.IsNullOrWhiteSpace(rewardId) || multiplier <= 0)
            return granted;

        if (!assets.Extracted.Rewards.TryGetValue(rewardId, out var reward) || reward.ItemBundles is null)
            return granted;

        var toastId = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (sendToast && liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_REWARD_TOAST_BEGIN
            {
                RewardSourceType = rewardSourceType,
                RewardToastInstId = toastId
            }, ct);
        }

        var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = toastId };
        foreach (var bundle in reward.ItemBundles)
        {
            if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0) continue;
            var total = (long)bundle.Count * multiplier;
            await GrantItemOrCurrencyAsync(player, liveCtx, assets, bundle.Id, total, ct);
            granted.Add((bundle.Id, total));
            toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = bundle.Id, Count = total });
        }

        if (sendToast && liveCtx is not null)
        {
            await liveCtx.SendAsync(toastEnd, ct);
        }

        return granted;
    }

    public async Task AddAdventureExpAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        long expDelta,
        CancellationToken ct = default)
    {
        if (expDelta <= 0) return;

        var adv = player.Adventure;
        var maxAdvLevel = Math.Max(1, assets.GetMaxAdventureLevel());
        var levelChanged = false;
        var staminaChanged = false;
        var unlockWlChanged = false;

        adv.Exp += expDelta;

        while (adv.Level < maxAdvLevel)
        {
            long reqExp = 1000L * Math.Max(1, adv.Level);
            if (assets.Extracted.AdventureLevels.TryGetValue(adv.Level, out var lvEntry) && lvEntry.NextLevelUpExp > 0)
            {
                reqExp = lvEntry.NextLevelUpExp > lvEntry.LevelUpExp
                    ? lvEntry.NextLevelUpExp - lvEntry.LevelUpExp
                    : lvEntry.NextLevelUpExp;
            }

            if (adv.Exp < reqExp)
                break;

            adv.Exp -= reqExp;
            adv.Level++;
            player.Base.Level = (uint)adv.Level;
            levelChanged = true;

            var targetMaxStamina = assets.ComputeMaxStaminaForLevel(adv.Level);
            if (targetMaxStamina > adv.MaxStamina)
            {
                adv.MaxStamina = targetMaxStamina;
                staminaChanged = true;
            }

            foreach (var (wlv, cfg) in assets.Extracted.AdventureWorldLevels)
            {
                if (adv.Level >= cfg.NeedAdventureLv && wlv > adv.UnlockWorldLevel)
                {
                    adv.UnlockWorldLevel = wlv;
                    unlockWlChanged = true;
                }
            }
        }

        if (liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_ADVENTURE_LEVEL_MODIFY
            {
                Level = adv.Level,
                Exp = adv.Exp
            }, ct);

            if (levelChanged)
            {
                await LoginSyncService.SyncBaseDataAsync(liveCtx, ct);
            }

            if (staminaChanged)
            {
                await liveCtx.SendAsync(new SC_SYNC_STAMINA
                {
                    CurStamina = adv.CurStamina,
                    MaxStamina = adv.MaxStamina,
                    NextRecoverTime = adv.NextRecoverTime
                }, ct);
            }

            if (unlockWlChanged)
            {
                await liveCtx.SendAsync(new SC_ADVENTURE_WORLD_LEVEL_MODIFY
                {
                    WorldLevel = adv.WorldLevel,
                    UnlockWorldLevel = adv.UnlockWorldLevel,
                    LastSetWorldLevelTs = adv.LastSetWorldLevelTs
                }, ct);
            }
        }
    }

    public async Task<uint> ModifyStaminaAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        int delta,
        CancellationToken ct = default)
    {
        var adv = player.Adventure;
        if (delta < 0 && _trainers.GetOrDefault(player.Uid).InfiniteStamina)
        {
            adv.CurStamina = Math.Max(adv.CurStamina, adv.MaxStamina);
            if (liveCtx is not null)
            {
                await liveCtx.SendAsync(new SC_SYNC_STAMINA
                {
                    CurStamina = adv.CurStamina,
                    MaxStamina = adv.MaxStamina,
                    NextRecoverTime = adv.NextRecoverTime,
                    Delta = 0
                }, ct);
            }
            return adv.CurStamina;
        }

        var next = (long)adv.CurStamina + delta;
        adv.CurStamina = (uint)Math.Max(0L, next);

        if (liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_SYNC_STAMINA
            {
                CurStamina = adv.CurStamina,
                MaxStamina = adv.MaxStamina,
                NextRecoverTime = adv.NextRecoverTime,
                Delta = delta
            }, ct);
        }

        return adv.CurStamina;
    }
}
