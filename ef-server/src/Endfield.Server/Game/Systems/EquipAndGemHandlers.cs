using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Equip, Gem, and Weapon-Gem attachment/wish-list handlers.
/// Handles all 13 CS_EQUIP_*, 3 CS_GEM_*, and 3 CS_WEAPON_* gem requests.
/// </summary>
public sealed class EquipAndGemHandlers
{
    public const int WeaponDepotType = 1;
    public const int GemDepotType = 2;
    public const int EquipDepotType = 3;
    public const int MaxEquipProduceCount = 50;
    public const int MaxGemRecastCount = 20;
    public const int MaxWeaponGemWishListCount = 10;

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ILogger<EquipAndGemHandlers> _logger;

    public EquipAndGemHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        ILogger<EquipAndGemHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Login Sync Builders
    // -------------------------------------------------------------------------

    public static SC_SYNC_EQUIP_FORMULA_DATA BuildEquipFormulaSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_EQUIP_FORMULA_DATA
        {
            BatchChainId = player.ItemBag.EquipBatchChainId
        };

        foreach (var (formulaId, rec) in player.ItemBag.EquipFormulaSelects)
        {
            msg.EquipFormulaSelectData[formulaId] = ToFormulaSelectEntry(rec);
        }

        return msg;
    }

    public static SC_SYNC_ALL_EQUIP_CHANGE_PRESET_GROUP BuildEquipPresetSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_ALL_EQUIP_CHANGE_PRESET_GROUP
        {
            DeleteEquipNotifyTag = player.ItemBag.EquipDeleteNotifyTag
        };

        foreach (var preset in player.ItemBag.EquipPresets)
        {
            msg.GroupList.Add(ToProtoPreset(preset));
        }

        return msg;
    }

    public static SC_SYNC_WEAPON_GEM_WISH_LIST BuildWeaponGemWishListSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_WEAPON_GEM_WISH_LIST();
        msg.WeaponItemIds.AddRange(player.ItemBag.WeaponGemWishList);
        return msg;
    }

    // -------------------------------------------------------------------------
    // Equip Handlers (13)
    // -------------------------------------------------------------------------

    public async Task OnEquipPutOnAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_PUTON req,
        CancellationToken ct)
    {
        var targetChar = ctx.Player.CharBag.FindByObjId(req.Charid);
        if (targetChar is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.Charid} not found.", ct);
            return;
        }

        var equip = ctx.Player.ItemBag.FindEquip(req.Equipid);
        if (equip is null)
        {
            await SendErrorAsync(ctx, CODE.ErrEquipNotFound, $"Equip {req.Equipid} not found.", ct);
            return;
        }

        CharRecord? oldOwner = null;
        var prevOwnerInfo = ctx.Player.CharBag.FindWithEquip(equip.InstId);
        if (prevOwnerInfo is { } prev &&
            (prev.Char.ObjId != targetChar.ObjId || prev.SlotId != req.Slotid))
        {
            prev.Char.Equips.Remove(prev.SlotId);
            if (prev.Char.ObjId != targetChar.ObjId)
                oldOwner = prev.Char;
        }

        EquipRecord? displacedEquip = null;
        if (targetChar.Equips.TryGetValue(req.Slotid, out var existingEquipId) &&
            existingEquipId != 0 &&
            existingEquipId != equip.InstId)
        {
            displacedEquip = ctx.Player.ItemBag.FindEquip(existingEquipId);
        }

        targetChar.Equips[req.Slotid] = equip.InstId;

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, targetChar.ObjId, ctx.Assets));
        if (displacedEquip is not null)
            depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(displacedEquip, 0UL, ctx.Assets));

        await SendDepotModifyAsync(ctx, EquipDepotType, depotMod, scopeName: 1, ct);

        var resp = new SC_EQUIP_PUTON
        {
            Charid = targetChar.ObjId,
            Slotid = req.Slotid,
            Equipid = equip.InstId,
            PutOffCharid = oldOwner?.ObjId ?? 0UL
        };

        foreach (var (suitId, count) in CharPacketBuilder.ComputeEquipSuitCounts(targetChar, ctx.Player.ItemBag, ctx.Assets))
            resp.Suitinfo[suitId] = count;

        if (oldOwner is not null)
        {
            foreach (var (suitId, count) in CharPacketBuilder.ComputeEquipSuitCounts(oldOwner, ctx.Player.ItemBag, ctx.Assets))
                resp.OldOwnerSuitinfo[suitId] = count;
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: char {CharId} equipped {EquipId} in slot {SlotId} (oldOwner={OldOwner}).",
            ctx.Uid, targetChar.ObjId, equip.InstId, req.Slotid, resp.PutOffCharid);
    }

    public async Task OnEquipPutOffAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_PUTOFF req,
        CancellationToken ct)
    {
        var targetChar = ctx.Player.CharBag.FindByObjId(req.Charid);
        if (targetChar is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.Charid} not found.", ct);
            return;
        }

        if (targetChar.Equips.Remove(req.Slotid, out var removedEquipId) && removedEquipId != 0)
        {
            var removedEquip = ctx.Player.ItemBag.FindEquip(removedEquipId);
            if (removedEquip is not null)
            {
                var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(removedEquip, 0UL, ctx.Assets));
                await SendDepotModifyAsync(ctx, EquipDepotType, depotMod, scopeName: 1, ct);
            }
        }

        var resp = new SC_EQUIP_PUTOFF
        {
            Charid = targetChar.ObjId,
            Slotid = req.Slotid
        };

        foreach (var (suitId, count) in CharPacketBuilder.ComputeEquipSuitCounts(targetChar, ctx.Player.ItemBag, ctx.Assets))
            resp.Suitinfo[suitId] = count;

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipMedicineModifyAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_MEDICINE_MODIFY req,
        CancellationToken ct)
    {
        var targetChar = ctx.Player.CharBag.FindByObjId(req.CharId);
        if (targetChar is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharId} not found.", ct);
            return;
        }

        targetChar.EquipMedicineId = req.EquipMedicineId;

        await ctx.SendAsync(new SC_EQUIP_MEDICINE_MODIFY
        {
            CharId = targetChar.ObjId,
            EquipMedicineId = targetChar.EquipMedicineId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipRecycleAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_RECYCLE req,
        CancellationToken ct)
    {
        var scope = req.ScopeName > 0 ? req.ScopeName : 1;
        var seen = new HashSet<ulong>();
        var recycledIds = new List<ulong>();
        var refunds = new Dictionary<string, int>(StringComparer.Ordinal);
        var depotMod = new SCD_ITEM_DEPOT_MODIFY();

        foreach (var instId in req.EquipInstidList)
        {
            if (instId == 0 || !seen.Add(instId))
                continue;

            var equip = ctx.Player.ItemBag.FindEquip(instId);
            if (equip is null || equip.IsLocked || ctx.Player.CharBag.FindWithEquip(instId) is not null)
                continue;

            ctx.Player.ItemBag.Equips.Remove(equip);
            depotMod.DelInstList.Add(instId);
            recycledIds.Add(instId);

            AddRefund(refunds, "item_gold", 100);

            var (couponId, couponCnt) = ResolveEquipRecycleCoupon(equip, ctx.Assets);
            if (!string.IsNullOrWhiteSpace(couponId) && couponCnt > 0)
                AddRefund(refunds, couponId, couponCnt);
        }

        if (depotMod.DelInstList.Count > 0)
            await SendDepotModifyAsync(ctx, EquipDepotType, depotMod, scope, ct);

        var resp = new SC_EQUIP_RECYCLE { ScopeName = scope };
        resp.EquipInstidList.AddRange(recycledIds);

        foreach (var (itemId, count) in refunds)
        {
            await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
            resp.ItemId.Add(itemId);
            resp.ItemCount.Add(count);
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: recycled {Count} equip(s).", ctx.Uid, recycledIds.Count);
    }

    public async Task OnEquipEnhanceAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_ENHANCE req,
        CancellationToken ct)
    {
        var equip = ctx.Player.ItemBag.FindEquip(req.EquipInstId);
        if (equip is null)
        {
            await SendErrorAsync(ctx, CODE.ErrEquipNotFound, $"Equip {req.EquipInstId} not found.", ct);
            return;
        }

        var maxAttrLv = ctx.Assets.Extracted.EquipConst.MaxAttrEnhanceLevel > 0
            ? ctx.Assets.Extracted.EquipConst.MaxAttrEnhanceLevel
            : 3;
        var curLv = equip.Enhance.GetValueOrDefault(req.AttrIndex, 0);
        if (curLv >= maxAttrLv)
        {
            await SendErrorAsync(ctx, CODE.ErrEquipEnhanceAttrRuleNotOk,
                $"Equip {equip.InstId} attr {req.AttrIndex} is already at max level {maxAttrLv}.", ct);
            return;
        }

        // Resolve optional enhance cost item from EquipEnhanceCostTable / UsePrimeItemId
        var (costItemId, costItemCnt) = ResolveEquipEnhanceCost(equip, req.UsePrimeItemId, ctx.Assets);
        var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;
        if (!noConsume && !string.IsNullOrEmpty(costItemId) && costItemCnt > 0 &&
            _inventory.GetItemCount(ctx.Player, costItemId) < costItemCnt)
        {
            await SendErrorAsync(ctx, CODE.ErrEquipEnhanceLackOfResource,
                $"Insufficient equip enhance material '{costItemId}' (need {costItemCnt}).", ct);
            return;
        }

        // Gather distinct valid ingredient equips (excluding target, locked, equipped)
        var maxIngredients = ctx.Assets.Extracted.EquipConst.MaxEnhanceIngredientCount > 0
            ? ctx.Assets.Extracted.EquipConst.MaxEnhanceIngredientCount
            : 25;
        var ingredientSet = new HashSet<ulong>();
        var ingredientsToRemove = new List<EquipRecord>();

        void TryAddIngredient(ulong ingId)
        {
            if (ingId == 0 || ingId == equip.InstId || ingredientsToRemove.Count >= maxIngredients)
                return;
            if (!ingredientSet.Add(ingId))
                return;

            var ing = ctx.Player.ItemBag.FindEquip(ingId);
            if (ing is null || ing.IsLocked || ctx.Player.CharBag.FindWithEquip(ingId) is not null)
                return;

            ingredientsToRemove.Add(ing);
        }

        if (req.IngredientInstId != 0)
            TryAddIngredient(req.IngredientInstId);
        foreach (var ingId in req.IngredientInstIdList)
            TryAddIngredient(ingId);

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        var alreadyProduced = new List<EQUIP_PRODUCED_INFO>();

        // Optionally produce equips requested alongside enhancement
        foreach (var prod in req.ProduceList)
        {
            if (string.IsNullOrWhiteSpace(prod.FormulaId))
                continue;

            var prodCount = Math.Clamp(prod.Count <= 0 ? 1 : prod.Count, 1, MaxEquipProduceCount);
            var outcomeId = ResolveEquipFormulaOutcome(prod.FormulaId, ctx.Assets);
            if (!ctx.Assets.ItemStrToNum.TryGetValue(outcomeId, out var tmplNum) || tmplNum == 0)
                continue;

            for (var i = 0; i < prodCount; i++)
            {
                var created = ctx.Player.ItemBag.AddEquip(tmplNum);
                depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(created, 0UL, ctx.Assets));
            }

            alreadyProduced.Add(new EQUIP_PRODUCED_INFO
            {
                FormulaId = prod.FormulaId,
                Count = prodCount,
                ChainId = prod.ChainId
            });
        }

        if (!string.IsNullOrEmpty(costItemId) && costItemCnt > 0)
            await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, costItemId, costItemCnt, ct: ct);

        foreach (var ing in ingredientsToRemove)
        {
            ctx.Player.ItemBag.Equips.Remove(ing);
            depotMod.DelInstList.Add(ing.InstId);
        }

        equip.Enhance[req.AttrIndex] = curLv + 1;

        var owner = ctx.Player.CharBag.FindWithEquip(equip.InstId);
        var updatedGrid = CharPacketBuilder.BuildEquipGrid(equip, owner?.Char.ObjId ?? 0UL, ctx.Assets);
        depotMod.InstList.Add(updatedGrid);

        await SendDepotModifyAsync(ctx, EquipDepotType, depotMod, scopeName: 1, ct);

        var resp = new SC_EQUIP_ENHANCE
        {
            EquipInstId = equip.InstId,
            EquipData = updatedGrid.Inst.Equip
        };
        resp.AlreadyProducedList.AddRange(alreadyProduced);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: equip {EquipId} attr {AttrIdx} enhanced to Lv.{Lv}.",
            ctx.Uid, equip.InstId, req.AttrIndex, equip.Enhance[req.AttrIndex]);
    }

    public async Task OnEquipProduceAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_PRODUCE req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.FormulaId))
        {
            await SendErrorAsync(ctx, CODE.ErrEquipFormulaInvalid, "Equip formulaId is empty.", ct);
            return;
        }

        var count = Math.Clamp(req.Count <= 0 ? 1 : req.Count, 1, MaxEquipProduceCount);
        var outcomeId = ResolveEquipFormulaOutcome(req.FormulaId, ctx.Assets);
        if (!ctx.Assets.ItemStrToNum.TryGetValue(outcomeId, out var tmplNum) || tmplNum == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrEquipFormulaInvalid,
                $"Equip formula '{req.FormulaId}' (outcome '{outcomeId}') is invalid.", ct);
            return;
        }

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        var createdIds = new List<ulong>(count);

        for (var i = 0; i < count; i++)
        {
            var created = ctx.Player.ItemBag.AddEquip(tmplNum);
            createdIds.Add(created.InstId);
            depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(created, 0UL, ctx.Assets));
        }

        await SendDepotModifyAsync(ctx, EquipDepotType, depotMod, scopeName: 1, ct);

        var resp = new SC_EQUIP_PRODUCE
        {
            FormulaId = req.FormulaId,
            EquipInstid = createdIds[0]
        };
        resp.NewEquipInstid.AddRange(createdIds);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: produced {Count} equip(s) from formula '{FormulaId}'.",
            ctx.Uid, count, req.FormulaId);
    }

    public async Task OnEquipSetFormulaChainIdAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_SET_FORMULA_CHAIN_ID req,
        CancellationToken ct)
    {
        var bag = ctx.Player.ItemBag;
        var selects = bag.EquipFormulaSelects;
        var changed = new Dictionary<int, EQUIP_FORMULA_SELECT_ENTRY>();

        switch (req.Mode)
        {
            case EQUIP_FORMULA_CHAIN_MODE.Single:
            {
                var rec = new EquipFormulaSelectRecord
                {
                    ChainId = req.ChainId,
                    IsManual = true
                };
                selects[req.FormulaId] = rec;
                changed[req.FormulaId] = ToFormulaSelectEntry(rec);
                break;
            }
            case EQUIP_FORMULA_CHAIN_MODE.Batch:
            {
                bag.EquipBatchChainId = req.ChainId;
                foreach (var (formulaId, rec) in selects)
                {
                    rec.ChainId = req.ChainId;
                    rec.IsManual = false;
                    changed[formulaId] = ToFormulaSelectEntry(rec);
                }
                break;
            }
            case EQUIP_FORMULA_CHAIN_MODE.BatchWithPreserve:
            {
                bag.EquipBatchChainId = req.ChainId;
                foreach (var (formulaId, rec) in selects)
                {
                    if (rec.IsManual)
                        continue;
                    rec.ChainId = req.ChainId;
                    changed[formulaId] = ToFormulaSelectEntry(rec);
                }
                break;
            }
            case EQUIP_FORMULA_CHAIN_MODE.Reset:
            {
                bag.EquipBatchChainId = 0;
                foreach (var formulaId in selects.Keys.ToList())
                {
                    changed[formulaId] = new EQUIP_FORMULA_SELECT_ENTRY
                    {
                        ChainId = 0,
                        IsManual = false
                    };
                }
                selects.Clear();
                break;
            }
            case EQUIP_FORMULA_CHAIN_MODE.ResetWithPreserve:
            {
                bag.EquipBatchChainId = 0;
                foreach (var (formulaId, rec) in selects.ToList())
                {
                    if (rec.IsManual)
                        continue;
                    selects.Remove(formulaId);
                    changed[formulaId] = new EQUIP_FORMULA_SELECT_ENTRY
                    {
                        ChainId = 0,
                        IsManual = false
                    };
                }
                break;
            }
        }

        var resp = new SC_EQUIP_SET_FORMULA_CHAIN_ID
        {
            Mode = req.Mode,
            ChainId = req.ChainId,
            FormulaId = req.FormulaId,
            BatchChainId = bag.EquipBatchChainId
        };

        foreach (var (formulaId, entry) in changed)
            resp.ChangedFormulas[formulaId] = entry;

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipCreatePresetGroupAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_CREATE_PRESET_GROUP req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharId} not found.", ct);
            return;
        }

        var bag = ctx.Player.ItemBag;
        var presetId = bag.NextEquipPresetId == 0 ? 1UL : bag.NextEquipPresetId;
        while (bag.EquipPresets.Any(p => p.PresetId == presetId))
            presetId++;
        bag.NextEquipPresetId = presetId + 1;

        var name = string.IsNullOrWhiteSpace(req.Name) ? $"Preset {presetId}" : req.Name.Trim();
        var preset = new EquipPresetRecord
        {
            PresetId = presetId,
            Name = name,
            Equips = new Dictionary<int, ulong>(ch.Equips)
        };
        bag.EquipPresets.Add(preset);

        await ctx.SendAsync(new SC_EQUIP_CREATE_PRESET_GROUP
        {
            CharId = ch.ObjId,
            Name = preset.Name,
            PresetId = preset.PresetId
        }, ct);

        var updateMsg = new SC_EQUIP_UPDATE_PRESET_GROUP();
        updateMsg.GroupList.Add(ToProtoPreset(preset));
        await ctx.SendAsync(updateMsg, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipApplyPresetGroupAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_APPLY_PRESET_GROUP req,
        CancellationToken ct)
    {
        var ch = ctx.Player.CharBag.FindByObjId(req.CharId);
        if (ch is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.CharId} not found.", ct);
            return;
        }

        var preset = ctx.Player.ItemBag.EquipPresets.FirstOrDefault(p => p.PresetId == req.PresetId);
        if (preset is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Equip preset {req.PresetId} not found.", ct);
            return;
        }

        var allSlots = new SortedSet<int>([0, 1, 2, 3]);
        foreach (var s in ch.Equips.Keys)
            allSlots.Add(s);
        foreach (var s in preset.Equips.Keys)
            allSlots.Add(s);

        var affectedEquipIds = new HashSet<ulong>();
        var putOnEvents = new List<(int SlotId, ulong EquipId, ulong PutOffCharId)>();
        var putOffSlots = new List<int>();

        foreach (var slot in allSlots)
        {
            var hasPresetEquip = preset.Equips.TryGetValue(slot, out var targetEquipId) &&
                                 targetEquipId != 0 &&
                                 ctx.Player.ItemBag.FindEquip(targetEquipId) is not null;

            if (hasPresetEquip)
            {
                if (ch.Equips.TryGetValue(slot, out var curEquipId) && curEquipId == targetEquipId)
                    continue;

                if (curEquipId != 0)
                    affectedEquipIds.Add(curEquipId);

                ulong putOffCharId = 0UL;
                var prevOwnerInfo = ctx.Player.CharBag.FindWithEquip(targetEquipId);
                if (prevOwnerInfo is { } prev)
                {
                    prev.Char.Equips.Remove(prev.SlotId);
                    if (prev.Char.ObjId != ch.ObjId)
                        putOffCharId = prev.Char.ObjId;
                }

                ch.Equips[slot] = targetEquipId;
                affectedEquipIds.Add(targetEquipId);
                putOnEvents.Add((slot, targetEquipId, putOffCharId));
            }
            else if (ch.Equips.Remove(slot, out var removedEquipId) && removedEquipId != 0)
            {
                affectedEquipIds.Add(removedEquipId);
                putOffSlots.Add(slot);
            }
        }

        if (affectedEquipIds.Count > 0)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            foreach (var eqId in affectedEquipIds)
            {
                var eq = ctx.Player.ItemBag.FindEquip(eqId);
                if (eq is null)
                    continue;
                var owner = ctx.Player.CharBag.FindWithEquip(eqId);
                depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(eq, owner?.Char.ObjId ?? 0UL, ctx.Assets));
            }
            if (depotMod.InstList.Count > 0)
                await SendDepotModifyAsync(ctx, EquipDepotType, depotMod, scopeName: 1, ct);
        }

        var targetSuits = CharPacketBuilder.ComputeEquipSuitCounts(ch, ctx.Player.ItemBag, ctx.Assets);

        foreach (var (slotId, equipId, putOffCharId) in putOnEvents)
        {
            var putOnMsg = new SC_EQUIP_PUTON
            {
                Charid = ch.ObjId,
                Slotid = slotId,
                Equipid = equipId,
                PutOffCharid = putOffCharId
            };
            foreach (var (suitId, count) in targetSuits)
                putOnMsg.Suitinfo[suitId] = count;

            if (putOffCharId != 0)
            {
                var oldOwner = ctx.Player.CharBag.FindByObjId(putOffCharId);
                if (oldOwner is not null)
                {
                    foreach (var (suitId, count) in CharPacketBuilder.ComputeEquipSuitCounts(oldOwner, ctx.Player.ItemBag, ctx.Assets))
                        putOnMsg.OldOwnerSuitinfo[suitId] = count;
                }
            }

            await ctx.SendAsync(putOnMsg, ct);
        }

        foreach (var slotId in putOffSlots)
        {
            var putOffMsg = new SC_EQUIP_PUTOFF
            {
                Charid = ch.ObjId,
                Slotid = slotId
            };
            foreach (var (suitId, count) in targetSuits)
                putOffMsg.Suitinfo[suitId] = count;

            await ctx.SendAsync(putOffMsg, ct);
        }

        await ctx.SendAsync(new SC_EQUIP_APPLY_PRESET_GROUP
        {
            CharId = ch.ObjId,
            PresetId = preset.PresetId,
            UseSubstituteTemplate = req.UseSubstituteTemplate
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipDeletePresetGroupAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_DELETE_PRESET_GROUP req,
        CancellationToken ct)
    {
        var removed = ctx.Player.ItemBag.EquipPresets.RemoveAll(p => p.PresetId == req.PresetId);

        await ctx.SendAsync(new SC_EQUIP_DELETE_PRESET_GROUP
        {
            PresetId = req.PresetId
        }, ct);

        if (removed > 0)
            await ctx.SaveAsync(ct);
    }

    public async Task OnEquipRenamePresetGroupAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_RENAME_PRESET_GROUP req,
        CancellationToken ct)
    {
        var newName = (req.Name ?? "").Trim();
        if (string.IsNullOrEmpty(newName))
        {
            await SendErrorAsync(ctx, CODE.ErrEquipPresetNameChangeForbidden,
                "Equip preset name cannot be empty.", ct);
            return;
        }

        var preset = ctx.Player.ItemBag.EquipPresets.FirstOrDefault(p => p.PresetId == req.PresetId);
        if (preset is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid,
                $"Equip preset {req.PresetId} not found.", ct);
            return;
        }

        preset.Name = newName;

        var updateMsg = new SC_EQUIP_UPDATE_PRESET_GROUP();
        updateMsg.GroupList.Add(ToProtoPreset(preset));
        await ctx.SendAsync(updateMsg, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipPresetGroupPinToTopAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_PRESET_GROUP_PIN_TO_TOP req,
        CancellationToken ct)
    {
        var presets = ctx.Player.ItemBag.EquipPresets;
        var idx = presets.FindIndex(p => p.PresetId == req.PresetId);
        if (idx < 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid,
                $"Equip preset {req.PresetId} not found.", ct);
            return;
        }

        if (idx > 0)
        {
            var preset = presets[idx];
            presets.RemoveAt(idx);
            presets.Insert(0, preset);
        }

        await ctx.SendAsync(new SC_EQUIP_PRESET_GROUP_PIN_TO_TOP
        {
            PresetId = req.PresetId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnEquipReadPresetDeleteNotifyAsync(
        PlayerSessionContext ctx,
        CS_EQUIP_READ_PRESET_DELETE_NOTIFY req,
        CancellationToken ct)
    {
        ctx.Player.ItemBag.EquipDeleteNotifyTag = 0;

        await ctx.SendAsync(new SC_EQUIP_UPDATE_PRESET_DELETE_NOTIFY
        {
            DeleteEquipNotifyTag = 0
        }, ct);

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Gem Handlers (3)
    // -------------------------------------------------------------------------

    public async Task OnGemRecastAsync(
        PlayerSessionContext ctx,
        CS_GEM_RECAST req,
        CancellationToken ct)
    {
        var count = Math.Clamp(req.Count <= 0 ? 1 : req.Count, 1, MaxGemRecastCount);
        var seen = new HashSet<ulong>();
        var costGems = new List<GemRecord>();

        foreach (var costGemId in req.CostGemInstIds)
        {
            if (costGemId == 0 || !seen.Add(costGemId))
                continue;

            var costGem = ctx.Player.ItemBag.FindGem(costGemId);
            if (costGem is null)
                continue;

            if (ctx.Player.ItemBag.FindWeaponWithGem(costGemId) is not null)
            {
                await SendErrorAsync(ctx, CODE.ErrGemRecastHasEquiped,
                    $"Gem {costGemId} is currently attached to a weapon.", ct);
                return;
            }

            if (!costGem.IsLocked)
                costGems.Add(costGem);
        }

        var gemTmplNum = ResolveDefaultGemTemplateNumId(ctx.Assets);
        if (gemTmplNum == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrGemRecastRandomFailed,
                "No valid gem template found in ItemTable.", ct);
            return;
        }

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        foreach (var costGem in costGems)
        {
            ctx.Player.ItemBag.Gems.Remove(costGem);
            depotMod.DelInstList.Add(costGem.InstId);
        }

        var formulaId = req.FormulaId ?? "";
        var domainId = formulaId.Contains("wuling", StringComparison.OrdinalIgnoreCase) ||
                       formulaId.Contains("jinlong", StringComparison.OrdinalIgnoreCase) ||
                       formulaId.Contains("domain_2", StringComparison.OrdinalIgnoreCase)
            ? 2
            : 1;

        var createdIds = new List<ulong>(count);
        for (var i = 0; i < count; i++)
        {
            var terms = PickRecastGemTerms(ctx.Assets);
            var gem = ctx.Player.ItemBag.AddGem(gemTmplNum, domainId, terms);
            createdIds.Add(gem.InstId);
            depotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, 0UL, ctx.Assets));
        }

        await SendDepotModifyAsync(ctx, GemDepotType, depotMod, scopeName: 1, ct);

        var resp = new SC_GEM_RECAST
        {
            FormulaId = formulaId,
            Count = count
        };
        resp.GemInstIds.AddRange(createdIds);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: recast {Count} gem(s) (consumed={Consumed}).",
            ctx.Uid, count, costGems.Count);
    }

    public async Task OnGemEnhanceAsync(
        PlayerSessionContext ctx,
        CS_GEM_ENHANCE req,
        CancellationToken ct)
    {
        var gem = ctx.Player.ItemBag.FindGem(req.EnhanceGemInstId);
        if (gem is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonResCanNotFound,
                $"Gem {req.EnhanceGemInstId} not found.", ct);
            return;
        }

        var termType = ResolveGemTermType(req.TermId, ctx.Assets);
        if (termType is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid,
                $"Gem term {req.TermId} is not configured.", ct);
            return;
        }

        var (maxCost, enhanceCostByNextLv) = ResolveGemEnhanceRule(termType.Value, ctx.Assets);
        var term = gem.Terms.FirstOrDefault(t => t.TermNumId == req.TermId);
        if (term is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonResCanNotFound,
                $"Gem {gem.InstId} does not have term {req.TermId}.", ct);
            return;
        }
        var currentCost = term.Cost;

        if (currentCost >= maxCost)
        {
            await SendErrorAsync(ctx, CODE.ErrGemCostTooMuch,
                $"Gem {gem.InstId} term {req.TermId} is already at max cost {maxCost}.", ct);
            return;
        }

        GemRecord? costGem = null;
        if (req.CostGemInstId != 0 && req.CostGemInstId != gem.InstId)
        {
            var candidate = ctx.Player.ItemBag.FindGem(req.CostGemInstId);
            if (candidate is not null)
            {
                if (ctx.Player.ItemBag.FindWeaponWithGem(candidate.InstId) is not null)
                {
                    await SendErrorAsync(ctx, CODE.ErrGemRecastHasEquiped,
                        $"Cost gem {candidate.InstId} is currently attached to a weapon.", ct);
                    return;
                }
                if (candidate.IsLocked)
                {
                    await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked,
                        $"Cost gem {candidate.InstId} is locked.", ct);
                    return;
                }
                costGem = candidate;
            }
        }

        var enhanceItemId = !string.IsNullOrWhiteSpace(ctx.Assets.Extracted.GemConst.GemEnhancementItemId)
            ? ctx.Assets.Extracted.GemConst.GemEnhancementItemId
            : "item_wpngem_enhance_dust";
        var enhanceItemCost = req.UseEnhancementItem ? enhanceCostByNextLv(currentCost + 1) : 0;
        var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;

        if (!noConsume && costGem is null && !(req.UseEnhancementItem && enhanceItemCost > 0))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid,
                $"Gem {gem.InstId} enhancement requires a fodder gem or enhancement item.", ct);
            return;
        }

        if (req.UseEnhancementItem && enhanceItemCost > 0 &&
            !noConsume &&
            _inventory.GetItemCount(ctx.Player, enhanceItemId) < enhanceItemCost)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough,
                $"Insufficient gem enhancement item '{enhanceItemId}' (need {enhanceItemCost}).", ct);
            return;
        }

        if (req.UseEnhancementItem && enhanceItemCost > 0)
            await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, enhanceItemId, enhanceItemCost, ct: ct);

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        if (costGem is not null)
        {
            ctx.Player.ItemBag.Gems.Remove(costGem);
            depotMod.DelInstList.Add(costGem.InstId);
        }

        term.Cost = Math.Min(maxCost, term.Cost + 1);

        var attachWeapon = ctx.Player.ItemBag.FindWeaponWithGem(gem.InstId);
        depotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeapon?.InstId ?? 0UL, ctx.Assets));
        await SendDepotModifyAsync(ctx, GemDepotType, depotMod, scopeName: 1, ct);

        var resp = new SC_GEM_ENHANCE
        {
            GemInstId = gem.InstId,
            IsSuccess = true
        };
        foreach (var t in gem.Terms)
        {
            resp.Terms.Add(new GEM_TERM
            {
                TermNumId = t.TermNumId,
                Cost = t.Cost
            });
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: enhanced gem {GemId} term {TermId} to cost {Cost}/{Max}.",
            ctx.Uid, gem.InstId, req.TermId, term.Cost, maxCost);
    }

    public async Task OnGemDismantleAsync(
        PlayerSessionContext ctx,
        CS_GEM_DISMANTLE req,
        CancellationToken ct)
    {
        var seen = new HashSet<ulong>();
        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        var refundItems = new Dictionary<string, long>(StringComparer.Ordinal);
        var refundMoney = new Dictionary<string, long>(StringComparer.Ordinal);

        var defaultDustId = !string.IsNullOrWhiteSpace(ctx.Assets.Extracted.GemConst.GemEnhancementItemId)
            ? ctx.Assets.Extracted.GemConst.GemEnhancementItemId
            : "item_wpngem_enhance_dust";
        var defaultDustNum = ctx.Assets.Extracted.GemConst.GemEnhancementItemRefundNum > 0
            ? ctx.Assets.Extracted.GemConst.GemEnhancementItemRefundNum
            : 10;

        foreach (var gemId in req.GemInstIds)
        {
            if (gemId == 0 || !seen.Add(gemId))
                continue;

            var gem = ctx.Player.ItemBag.FindGem(gemId);
            if (gem is null || gem.IsLocked || ctx.Player.ItemBag.FindWeaponWithGem(gemId) is not null)
                continue;

            ctx.Player.ItemBag.Gems.Remove(gem);
            depotMod.DelInstList.Add(gemId);

            var rarity = ctx.Assets.ItemNumToStr.TryGetValue(gem.TemplateId, out var tmplStr) &&
                         ctx.Assets.Extracted.Items.TryGetValue(tmplStr, out var itemEntry)
                ? itemEntry.Rarity
                : 5;
            var domainKey = gem.DomainId == 2 ? "domain_2" : "domain_1";

            if (ctx.Assets.Extracted.GemDismantleRules.TryGetValue(rarity.ToString(), out var tableEntry) &&
                tableEntry.List is not null &&
                tableEntry.List.TryGetValue(domainKey, out var rule) &&
                (rule.GoldNum > 0 || rule.ItemNum > 0))
            {
                if (!string.IsNullOrWhiteSpace(rule.GoldId) && rule.GoldNum > 0)
                    AddRefund(refundMoney, rule.GoldId, rule.GoldNum);
                if (!string.IsNullOrWhiteSpace(rule.ItemId) && rule.ItemNum > 0)
                    AddRefund(refundItems, rule.ItemId, rule.ItemNum);
            }
            else
            {
                var fallbackCoupon = gem.DomainId == 2 ? "item_domain_jinlong_coupon" : "item_domain_tundra_coupon";
                AddRefund(refundItems, defaultDustId, defaultDustNum);
                AddRefund(refundMoney, fallbackCoupon, 50);
            }
        }

        if (depotMod.DelInstList.Count > 0)
            await SendDepotModifyAsync(ctx, GemDepotType, depotMod, scopeName: 1, ct);

        var resp = new SC_GEM_DISMANTLE();
        foreach (var (itemId, count) in refundItems)
        {
            await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
            resp.RefundItems.Add(new REWARD_ITEM { Id = itemId, Count = count });
        }
        foreach (var (moneyId, count) in refundMoney)
        {
            await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, moneyId, count, ct);
            resp.RefundMoney.Add(new REWARD_ITEM { Id = moneyId, Count = count });
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: dismantled {Count} gem(s).", ctx.Uid, depotMod.DelInstList.Count);
    }

    // -------------------------------------------------------------------------
    // Weapon-Gem Handlers (3)
    // -------------------------------------------------------------------------

    public async Task OnWeaponAttachGemAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_ATTACH_GEM req,
        CancellationToken ct)
    {
        var weapon = ctx.Player.ItemBag.FindWeapon(req.Weaponid);
        if (weapon is null)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {req.Weaponid} not found.", ct);
            return;
        }

        var gem = ctx.Player.ItemBag.FindGem(req.Gemid);
        if (gem is null)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonResCanNotFound, $"Gem {req.Gemid} not found.", ct);
            return;
        }

        var detachGemId = weapon.AttachGemId != 0 && weapon.AttachGemId != gem.InstId
            ? weapon.AttachGemId
            : 0UL;
        var prevWeapon = ctx.Player.ItemBag.FindWeaponWithGem(gem.InstId);
        var detachGemWeaponId = prevWeapon is not null && prevWeapon.InstId != weapon.InstId
            ? prevWeapon.InstId
            : 0UL;

        if (prevWeapon is not null && prevWeapon.InstId != weapon.InstId)
            prevWeapon.AttachGemId = 0;

        weapon.AttachGemId = gem.InstId;

        var weaponMod = new SCD_ITEM_DEPOT_MODIFY();
        var weaponOwner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
        weaponMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, weaponOwner?.ObjId ?? 0UL, ctx.Assets));
        if (prevWeapon is not null && prevWeapon.InstId != weapon.InstId)
        {
            var prevOwner = ctx.Player.CharBag.FindWithWeapon(prevWeapon.InstId);
            weaponMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(prevWeapon, prevOwner?.ObjId ?? 0UL, ctx.Assets));
        }

        var gemMod = new SCD_ITEM_DEPOT_MODIFY();
        gemMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, weapon.InstId, ctx.Assets));
        if (detachGemId != 0)
        {
            var detachedGem = ctx.Player.ItemBag.FindGem(detachGemId);
            if (detachedGem is not null)
                gemMod.InstList.Add(CharPacketBuilder.BuildGemGrid(detachedGem, 0UL, ctx.Assets));
        }

        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
        scopeMod.Depot[WeaponDepotType] = weaponMod;
        scopeMod.Depot[GemDepotType] = gemMod;
        await ctx.SendAsync(scopeMod, ct);

        await ctx.SendAsync(new SC_WEAPON_ATTACH_GEM
        {
            Weaponid = weapon.InstId,
            Gemid = gem.InstId,
            DetachGemid = detachGemId,
            DetachGemWeaponid = detachGemWeaponId
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: weapon {WpnId} attached gem {GemId} (detachGem={DetachGem}, detachWpn={DetachWpn}).",
            ctx.Uid, weapon.InstId, gem.InstId, detachGemId, detachGemWeaponId);
    }

    public async Task OnWeaponDetachGemAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_DETACH_GEM req,
        CancellationToken ct)
    {
        var weapon = ctx.Player.ItemBag.FindWeapon(req.Weaponid);
        if (weapon is null)
        {
            await SendErrorAsync(ctx, CODE.ErrWeaponNotFound, $"Weapon {req.Weaponid} not found.", ct);
            return;
        }

        var detachGemId = weapon.AttachGemId;
        weapon.AttachGemId = 0;

        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
        var weaponMod = new SCD_ITEM_DEPOT_MODIFY();
        var weaponOwner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
        weaponMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, weaponOwner?.ObjId ?? 0UL, ctx.Assets));
        scopeMod.Depot[WeaponDepotType] = weaponMod;

        if (detachGemId != 0)
        {
            var detachedGem = ctx.Player.ItemBag.FindGem(detachGemId);
            if (detachedGem is not null)
            {
                var gemMod = new SCD_ITEM_DEPOT_MODIFY();
                gemMod.InstList.Add(CharPacketBuilder.BuildGemGrid(detachedGem, 0UL, ctx.Assets));
                scopeMod.Depot[GemDepotType] = gemMod;
            }
        }

        await ctx.SendAsync(scopeMod, ct);

        await ctx.SendAsync(new SC_WEAPON_DETACH_GEM
        {
            Weaponid = weapon.InstId,
            DetachGemid = detachGemId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnWeaponSetGemWishListAsync(
        PlayerSessionContext ctx,
        CS_WEAPON_SET_GEM_WISH_LIST req,
        CancellationToken ct)
    {
        var deduped = new List<int>(MaxWeaponGemWishListCount);
        var seen = new HashSet<int>();

        foreach (var weaponItemId in req.WeaponItemIds)
        {
            if (weaponItemId <= 0 || !seen.Add(weaponItemId))
                continue;
            deduped.Add(weaponItemId);
            if (deduped.Count >= MaxWeaponGemWishListCount)
                break;
        }

        ctx.Player.ItemBag.WeaponGemWishList = deduped;

        await ctx.SendAsync(BuildWeaponGemWishListSync(ctx.Player), ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static EQUIP_FORMULA_SELECT_ENTRY ToFormulaSelectEntry(EquipFormulaSelectRecord rec) =>
        new()
        {
            ChainId = rec.ChainId,
            IsManual = rec.IsManual
        };

    private static EQUIP_PRESET_GROUP ToProtoPreset(EquipPresetRecord preset)
    {
        var msg = new EQUIP_PRESET_GROUP
        {
            PresetId = preset.PresetId,
            Name = preset.Name
        };
        foreach (var (slotId, equipId) in preset.Equips)
            msg.Equips[slotId] = equipId;
        return msg;
    }

    private static string ResolveEquipFormulaOutcome(string formulaId, AssetManager assets)
    {
        if (assets.Extracted.EquipFormulas.TryGetValue(formulaId, out var formula) &&
            !string.IsNullOrWhiteSpace(formula.OutcomeEquipId) &&
            assets.Extracted.Equips.ContainsKey(formula.OutcomeEquipId))
        {
            return formula.OutcomeEquipId;
        }
        return "";
    }

    private static (string CouponId, int Count) ResolveEquipRecycleCoupon(EquipRecord equip, AssetManager assets)
    {
        if (assets.ItemNumToStr.TryGetValue(equip.TemplateId, out var tmplStr) &&
            assets.Extracted.Equips.TryGetValue(tmplStr, out var equipCfg) &&
            !string.IsNullOrWhiteSpace(equipCfg.DomainId))
        {
            if (assets.Extracted.EquipEnhanceCosts.TryGetValue(equipCfg.DomainId, out var costCfg) &&
                !string.IsNullOrWhiteSpace(costCfg.ReturnbackItemId))
            {
                return (costCfg.ReturnbackItemId, costCfg.ReturnbackItemCnt > 0 ? costCfg.ReturnbackItemCnt : 10);
            }

            if (string.Equals(equipCfg.DomainId, "domain_2", StringComparison.Ordinal))
                return ("item_domain_jinlong_coupon", 10);
            if (string.Equals(equipCfg.DomainId, "domain_1", StringComparison.Ordinal))
                return ("item_domain_tundra_coupon", 10);
        }

        return ("", 0);
    }

    private static (string ItemId, int Count) ResolveEquipEnhanceCost(
        EquipRecord equip,
        string? usePrimeItemId,
        AssetManager assets)
    {
        var primeId = (usePrimeItemId ?? "").Trim();

        if (assets.ItemNumToStr.TryGetValue(equip.TemplateId, out var tmplStr) &&
            assets.Extracted.Equips.TryGetValue(tmplStr, out var equipCfg) &&
            !string.IsNullOrWhiteSpace(equipCfg.DomainId) &&
            assets.Extracted.EquipEnhanceCosts.TryGetValue(equipCfg.DomainId, out var costCfg))
        {
            if (!string.IsNullOrEmpty(primeId))
            {
                var allowed = costCfg.AllowPrimeItemIdList is null ||
                              costCfg.AllowPrimeItemIdList.Count == 0 ||
                              costCfg.AllowPrimeItemIdList.Contains(primeId, StringComparer.Ordinal);
                return allowed ? (primeId, 1) : (costCfg.ConsumeItemId, Math.Max(0, costCfg.ConsumeItemCnt));
            }

            if (!string.IsNullOrWhiteSpace(costCfg.ConsumeItemId) && costCfg.ConsumeItemCnt > 0)
                return (costCfg.ConsumeItemId, costCfg.ConsumeItemCnt);
        }

        return !string.IsNullOrEmpty(primeId) ? (primeId, 1) : ("", 0);
    }

    private static int ResolveDefaultGemTemplateNumId(AssetManager assets)
    {
        if (assets.ItemStrToNum.TryGetValue("item_gem_rarity_5", out var rarity5Id) && rarity5Id != 0)
            return rarity5Id;

        foreach (var item in assets.Extracted.Items.Values)
        {
            if (item.Type == 19 &&
                assets.ItemStrToNum.TryGetValue(item.Id, out var numId) &&
                numId != 0)
            {
                return numId;
            }
        }

        foreach (var (strId, numId) in assets.ItemStrToNum)
        {
            if (numId != 0 && strId.StartsWith("gem_", StringComparison.Ordinal))
                return numId;
        }

        return 0;
    }

    private static List<GemTermRecord> PickRecastGemTerms(AssetManager assets)
    {
        var result = new List<GemTermRecord>(3);
        if (!assets.StrIdNumCategories.TryGetValue("weapon_gem_term_id", out var termDict) || termDict.Count == 0)
            return result;

        var termIds = termDict.Values.Where(id => id != 0).Distinct().ToList();
        var take = Math.Min(3, termIds.Count);
        for (var i = 0; i < take; i++)
        {
            var swapIdx = Random.Shared.Next(i, termIds.Count);
            (termIds[i], termIds[swapIdx]) = (termIds[swapIdx], termIds[i]);
            result.Add(new GemTermRecord
            {
                TermNumId = termIds[i],
                Cost = 1
            });
        }

        return result;
    }

    private static int? ResolveGemTermType(int termNumId, AssetManager assets)
    {
        if (!assets.StrIdNumCategories.TryGetValue("weapon_gem_term_id", out var termDict))
            return null;

        foreach (var (termStrId, numId) in termDict)
        {
            if (numId == termNumId)
            {
                return assets.Extracted.GemTerms.TryGetValue(termStrId, out var cfg)
                    ? cfg.TermType
                    : null;
            }
        }

        return null;
    }

    private static (int MaxCost, Func<int, int> CostForTargetLv) ResolveGemEnhanceRule(int termType, AssetManager assets)
    {
        if (assets.Extracted.GemEnhanceRules.TryGetValue(termType.ToString(), out var table) &&
            table.List is { Count: > 0 } rules)
        {
            var maxCost = rules.Max(r => r.TermCost);
            return (maxCost > 0 ? maxCost : (termType == 2 ? 3 : 6),
                targetLv =>
                {
                    var match = rules.FirstOrDefault(r => r.TermCost == targetLv);
                    return match is not null ? Math.Max(0, match.CostEnhancementItem) : 30;
                });
        }

        return (termType == 2 ? 3 : 6, _ => 30);
    }

    private static void AddRefund(Dictionary<string, int> map, string id, int count)
    {
        if (string.IsNullOrWhiteSpace(id) || count <= 0)
            return;
        map[id] = map.TryGetValue(id, out var cur) ? cur + count : count;
    }

    private static void AddRefund(Dictionary<string, long> map, string id, long count)
    {
        if (string.IsNullOrWhiteSpace(id) || count <= 0)
            return;
        map[id] = map.TryGetValue(id, out var cur) ? cur + count : count;
    }

    private static ValueTask SendDepotModifyAsync(
        PlayerSessionContext ctx,
        int depotType,
        SCD_ITEM_DEPOT_MODIFY depotMod,
        int scopeName,
        CancellationToken ct)
    {
        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = scopeName };
        scopeMod.Depot[depotType] = depotMod;
        return ctx.SendAsync(scopeMod, ct);
    }

    private static ValueTask SendErrorAsync(PlayerSessionContext ctx, CODE code, string details, CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)code,
            Details = details
        }, ct);
}
