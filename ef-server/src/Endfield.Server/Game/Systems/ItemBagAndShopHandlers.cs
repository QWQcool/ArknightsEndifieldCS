using System.Security.Cryptography;
using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// M1 Item Bag, Wallet, Profile (Name/Gender), and Shop handlers.
/// </summary>
public sealed class ItemBagAndShopHandlers
{
    public const int DefaultBagGridLimit = 100;
    public const int MaxRoleNameLength = 24;

    private readonly InventoryService _inventoryService;
    private readonly ILogger<ItemBagAndShopHandlers> _logger;

    public ItemBagAndShopHandlers(InventoryService inventoryService, ILogger<ItemBagAndShopHandlers> logger)
    {
        _inventoryService = inventoryService;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Item Bag & Wallet
    // -------------------------------------------------------------------------

    public async Task OnItemBagSetItemLockAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_SET_ITEM_LOCK req,
        CancellationToken ct)
    {
        var scope = ResolveScope(req.ScopeName);
        var resp = new SC_ITEM_BAG_SET_ITEM_LOCK { ScopeName = scope };
        var weaponDepotMod = new SCD_ITEM_DEPOT_MODIFY();
        var gemDepotMod = new SCD_ITEM_DEPOT_MODIFY();
        var equipDepotMod = new SCD_ITEM_DEPOT_MODIFY();

        foreach (var info in req.LockInfoList)
        {
            var isLocked = info.IsLock || info.ItemFlag == ITEM_FLAG.ItemLock;
            var resolvedFlag = isLocked
                ? ITEM_FLAG.ItemLock
                : (info.ItemFlag == ITEM_FLAG.ItemTrash ? ITEM_FLAG.ItemTrash : ITEM_FLAG.ItemNormal);

            var itemId = info.ItemId ?? "";
            var itemType = !string.IsNullOrEmpty(itemId) && ctx.Assets.Extracted.Items.TryGetValue(itemId, out var itemEntry)
                ? itemEntry.Type
                : 0;

            if (itemType == 19)
            {
                var gem = ctx.Player.ItemBag.FindGem(info.InstId);
                if (gem is not null)
                {
                    gem.IsLocked = isLocked;
                    gem.ItemFlag = (int)resolvedFlag;
                    var attachWeapon = ctx.Player.ItemBag.FindWeaponWithGem(gem.InstId);
                    gemDepotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeapon?.InstId ?? 0UL, ctx.Assets));
                }
            }
            else if (itemType == 6)
            {
                var equip = ctx.Player.ItemBag.FindEquip(info.InstId);
                if (equip is not null)
                {
                    equip.IsLocked = isLocked;
                    equip.ItemFlag = (int)resolvedFlag;
                    var owner = ctx.Player.CharBag.FindWithEquip(equip.InstId);
                    equipDepotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, owner?.Char.ObjId ?? 0UL, ctx.Assets));
                }
            }
            else if (itemType == 5 || (!string.IsNullOrEmpty(itemId) && ctx.Assets.Weapons.ContainsKey(itemId)))
            {
                var weapon = ctx.Player.ItemBag.FindWeapon(info.InstId);
                if (weapon is not null)
                {
                    weapon.IsLocked = isLocked;
                    var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
                    weaponDepotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL, ctx.Assets));
                }
            }
            else if (ctx.Player.ItemBag.FindWeapon(info.InstId) is { } weapon)
            {
                weapon.IsLocked = isLocked;
                var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
                weaponDepotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL, ctx.Assets));
            }
            else if (ctx.Player.ItemBag.FindGem(info.InstId) is { } gem)
            {
                gem.IsLocked = isLocked;
                gem.ItemFlag = (int)resolvedFlag;
                var attachWeapon = ctx.Player.ItemBag.FindWeaponWithGem(gem.InstId);
                gemDepotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeapon?.InstId ?? 0UL, ctx.Assets));
            }
            else if (ctx.Player.ItemBag.FindEquip(info.InstId) is { } equip)
            {
                equip.IsLocked = isLocked;
                equip.ItemFlag = (int)resolvedFlag;
                var owner = ctx.Player.CharBag.FindWithEquip(equip.InstId);
                equipDepotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, owner?.Char.ObjId ?? 0UL, ctx.Assets));
            }

            resp.LockInfoList.Add(new ITEM_INST_LOCK_INFO
            {
                ItemId = itemId,
                InstId = info.InstId,
                IsLock = isLocked,
                ItemFlag = resolvedFlag
            });
        }

        if (weaponDepotMod.InstList.Count > 0 || gemDepotMod.InstList.Count > 0 || equipDepotMod.InstList.Count > 0)
        {
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = scope };
            if (weaponDepotMod.InstList.Count > 0)
                scopeMod.Depot[1] = weaponDepotMod;
            if (gemDepotMod.InstList.Count > 0)
                scopeMod.Depot[2] = gemDepotMod;
            if (equipDepotMod.InstList.Count > 0)
                scopeMod.Depot[3] = equipDepotMod;
            await ctx.SendAsync(scopeMod, ct);
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagUseItemAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_USE_ITEM req,
        CancellationToken ct)
    {
        var scope = ResolveScope(req.ScopeName);
        var count = req.Count > 0 ? req.Count : 1;

        var bagGrids = ctx.Player.ItemBag.BagGrids;
        BagGridRecord? sourceGrid = null;
        if (req.GridIndex >= 0 &&
            bagGrids.TryGetValue(req.GridIndex, out var candidateGrid) &&
            candidateGrid.Count > 0 &&
            (string.IsNullOrEmpty(req.ItemId) || string.Equals(candidateGrid.Id, req.ItemId, StringComparison.Ordinal)))
        {
            sourceGrid = candidateGrid;
        }

        var itemId = !string.IsNullOrEmpty(req.ItemId) ? req.ItemId : sourceGrid?.Id ?? "";
        if (string.IsNullOrWhiteSpace(itemId))
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemCanNotUse, "No item specified.", ct);
            await ctx.SendAsync(new SC_ITEM_BAG_USE_ITEM
            {
                Result = E_USE_ITEM_RESULT.UnknownFail,
                UseType = req.UseType,
                ScopeName = scope
            }, ct);
            return;
        }

        // Handle EquipMedicine assignment (does not consume the medicine item)
        if (req.UseType == ITEM_BAG_USE_TYPE.EquipMedicine)
        {
            var targetChar = ctx.Player.CharBag.FindByObjId(req.EquipMedicineCharInstId);
            if (targetChar is null)
            {
                await SendErrorAsync(ctx, CODE.ErrCharNotFound, $"Character {req.EquipMedicineCharInstId} not found.", ct);
                return;
            }

            if (ctx.Assets.ItemStrToNum.TryGetValue(itemId, out var medNumId))
                targetChar.EquipMedicineId = medNumId;

            var equipResp = new SC_ITEM_BAG_USE_ITEM
            {
                Result = E_USE_ITEM_RESULT.Ok,
                UsedItem = new SCD_ITEM_GRID { GridIndex = req.GridIndex, Id = itemId, Count = count },
                EquipMedicineCharInstId = req.EquipMedicineCharInstId,
                UseType = req.UseType,
                ScopeName = scope
            };
            equipResp.CharInstIdList.AddRange(req.CharInstIdList);
            await ctx.SendAsync(equipResp, ct);
            await ctx.SaveAsync(ct);
            return;
        }

        // Validate rename card payload before consuming item
        var isRenameCard = req.UseType == ITEM_BAG_USE_TYPE.RenameCard ||
                           req.SpecificInfoCase == CS_ITEM_BAG_USE_ITEM.SpecificInfoOneofCase.RenameCard;
        string? validatedNewName = null;
        if (isRenameCard)
        {
            validatedNewName = (req.RenameCard?.Name ?? "").Trim();
            if (string.IsNullOrEmpty(validatedNewName))
            {
                await SendErrorAsync(ctx, CODE.ErrNameEmptyString, "Rename card name cannot be empty.", ct);
                return;
            }
            if (validatedNewName.Length > MaxRoleNameLength)
            {
                await SendErrorAsync(ctx, CODE.ErrNameLengthTooLong, "Rename card name is too long.", ct);
                return;
            }
        }

        // Locate & consume the item from bag grid or stackable depot
        var consumed = false;
        if (sourceGrid is not null && sourceGrid.Count >= count)
        {
            sourceGrid.Count -= count;
            var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
            if (sourceGrid.Count <= 0)
            {
                bagGrids.Remove(sourceGrid.GridIndex);
                bagMod.DelList.Add(sourceGrid.GridIndex);
            }
            else
            {
                bagMod.Grids.Add(ToProtoGrid(sourceGrid));
            }

            await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
            {
                ScopeName = scope,
                Bag = bagMod
            }, ct);
            consumed = true;
        }
        else if (TryFindDepotWithItem(ctx.Player, itemId, count, out var foundDepotType))
        {
            await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, count, foundDepotType, ct);
            consumed = true;
        }

        if (!consumed)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Insufficient item '{itemId}' (need {count}).", ct);
            await ctx.SendAsync(new SC_ITEM_BAG_USE_ITEM
            {
                Result = E_USE_ITEM_RESULT.CondiitonFail,
                UseType = req.UseType,
                ScopeName = scope
            }, ct);
            return;
        }

        var resp = new SC_ITEM_BAG_USE_ITEM
        {
            Result = E_USE_ITEM_RESULT.Ok,
            UsedItem = new SCD_ITEM_GRID
            {
                GridIndex = req.GridIndex,
                Id = itemId,
                Count = count
            },
            EquipMedicineCharInstId = req.EquipMedicineCharInstId,
            UseType = req.UseType,
            ScopeName = scope
        };
        resp.CharInstIdList.AddRange(req.CharInstIdList);

        // Apply item effects
        if (isRenameCard && validatedNewName is not null)
        {
            ctx.Player.Base.RoleName = validatedNewName;
            resp.RenameCard = new USE_ITEM_RESULT_RENAME_CARD
            {
                Name = validatedNewName,
                ShortId = ctx.Player.Base.GetShortId()
            };
            await ctx.SendAsync(new SC_SET_NAME
            {
                Name = validatedNewName,
                ShortId = ctx.Player.Base.GetShortId()
            }, ct);
        }
        else if (ctx.Assets.Extracted.UsableChests.TryGetValue(itemId, out var chest))
        {
            IReadOnlyList<string> selected = req.SpecificInfoCase == CS_ITEM_BAG_USE_ITEM.SpecificInfoOneofCase.ItemCaseSpecificInfo &&
                                             req.ItemCaseSpecificInfo is not null
                ? (IReadOnlyList<string>)req.ItemCaseSpecificInfo.SelectRewards
                : Array.Empty<string>();
            await GrantChestRewardsAsync(ctx, chest, count, selected, ct);
        }
        else if (ctx.Assets.Extracted.RecoverApItems.TryGetValue(itemId, out var apItem))
        {
            var recoverDelta = (int)Math.Min((long)apItem.ApRecoverValue * count, int.MaxValue);
            await _inventoryService.ModifyStaminaAsync(ctx.Player, ctx, recoverDelta, ct);
        }
        else if (req.CharInstIdList.Count > 0)
        {
            // Healing / revival item applied to specified characters
            foreach (var charObjId in req.CharInstIdList)
            {
                var ch = ctx.Player.CharBag.FindByObjId(charObjId);
                if (ch is null)
                    continue;
                ch.IsDead = false;
                GrowthHandlers.RefreshCharBaseStats(ch, ctx.Assets);
                await ctx.SendAsync(new SC_CHAR_SYNC_STATUS
                {
                    Objid = ch.ObjId,
                    IsDead = ch.IsDead,
                    BattleInfo = new BATTLE_INFO
                    {
                        Hp = ch.Hp,
                        Ultimatesp = ch.UltimateSp
                    }
                }, ct);
            }
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagUseItemCaseAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_USE_ITEM_CASE req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Id) || req.Count <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Invalid item case request.", ct);
            return;
        }

        if (!TryFindDepotWithItem(ctx.Player, req.Id, req.Count, out var depotType))
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Insufficient item case '{req.Id}' (need {req.Count}).", ct);
            return;
        }

        await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, req.Id, req.Count, depotType, ct);

        if (ctx.Assets.Extracted.UsableChests.TryGetValue(req.Id, out var chest))
        {
            await GrantChestRewardsAsync(ctx, chest, req.Count, req.SelectRewards, ct);
        }

        await ctx.SendAsync(new SC_ITEM_BAG_USE_ITEM_CASE
        {
            Id = req.Id,
            Count = req.Count
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagDestroyInDepotAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_DESTROY_IN_DEPOT req,
        CancellationToken ct)
    {
        var scope = ResolveScope(req.ScopeName);
        var depotType = req.Depot > 0 ? req.Depot : InventoryService.DefaultStackableDepotType;

        // Validate instance deletions strictly by req.Depot (1=Weapons, 2=Gems, 3=Equips)
        var weaponsToRemove = new List<WeaponRecord>();
        var gemsToRemove = new List<GemRecord>();
        var equipsToRemove = new List<EquipRecord>();
        var seenInstIds = new HashSet<ulong>();
        if (req.InstIdList.Count > 0 && req.Depot is < 1 or > 3)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Invalid instance depot {req.Depot}.", ct);
            return;
        }

        foreach (var instId in req.InstIdList)
        {
            if (!seenInstIds.Add(instId))
                continue;

            switch (req.Depot)
            {
                case 1:
                {
                    var weapon = ctx.Player.ItemBag.FindWeapon(instId);
                    if (weapon is null)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemInstNotFound, $"Weapon {instId} not found.", ct);
                        return;
                    }
                    if (weapon.IsLocked)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked, $"Weapon {instId} is locked.", ct);
                        return;
                    }
                    if (ctx.Player.CharBag.FindWithWeapon(instId) is not null)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemCannotDiscard, $"Weapon {instId} is equipped.", ct);
                        return;
                    }
                    weaponsToRemove.Add(weapon);
                    break;
                }
                case 2:
                {
                    var gem = ctx.Player.ItemBag.FindGem(instId);
                    if (gem is null)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemInstNotFound, $"Gem {instId} not found.", ct);
                        return;
                    }
                    if (gem.IsLocked)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked, $"Gem {instId} is locked.", ct);
                        return;
                    }
                    if (ctx.Player.ItemBag.FindWeaponWithGem(instId) is not null)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemCannotDiscard, $"Gem {instId} is attached.", ct);
                        return;
                    }
                    gemsToRemove.Add(gem);
                    break;
                }
                case 3:
                {
                    var equip = ctx.Player.ItemBag.FindEquip(instId);
                    if (equip is null)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemInstNotFound, $"Equip {instId} not found.", ct);
                        return;
                    }
                    if (equip.IsLocked)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemLocked, $"Equip {instId} is locked.", ct);
                        return;
                    }
                    if (ctx.Player.CharBag.FindWithEquip(instId) is not null)
                    {
                        await SendErrorAsync(ctx, CODE.ErrItemBagItemCannotDiscard, $"Equip {instId} is equipped.", ct);
                        return;
                    }
                    equipsToRemove.Add(equip);
                    break;
                }
            }
        }

        // Validate stackable deletions
        var stackToRemove = new List<(string ItemId, int Count)>();
        foreach (var (itemId, count) in req.Items)
        {
            if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
                continue;

            if (_inventoryService.GetItemCount(ctx.Player, itemId, depotType) < count)
            {
                await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Insufficient item '{itemId}' in depot {depotType}.", ct);
                return;
            }
            stackToRemove.Add((itemId, count));
        }

        if (weaponsToRemove.Count == 0 && gemsToRemove.Count == 0 && equipsToRemove.Count == 0 && stackToRemove.Count == 0)
            return;

        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = scope };

        if (weaponsToRemove.Count > 0 || gemsToRemove.Count > 0 || equipsToRemove.Count > 0)
        {
            var instMod = new SCD_ITEM_DEPOT_MODIFY();
            foreach (var wpn in weaponsToRemove)
            {
                ctx.Player.ItemBag.Weapons.Remove(wpn);
                instMod.DelInstList.Add(wpn.InstId);
            }
            foreach (var gem in gemsToRemove)
            {
                ctx.Player.ItemBag.Gems.Remove(gem);
                instMod.DelInstList.Add(gem.InstId);
            }
            foreach (var eq in equipsToRemove)
            {
                ctx.Player.ItemBag.Equips.Remove(eq);
                instMod.DelInstList.Add(eq.InstId);
            }
            scopeMod.Depot[req.Depot] = instMod;
        }

        if (stackToRemove.Count > 0)
        {
            var depot = ctx.Player.ItemBag.GetOrAddDepot(depotType);
            if (!scopeMod.Depot.TryGetValue(depotType, out var stackMod))
            {
                stackMod = new SCD_ITEM_DEPOT_MODIFY();
                scopeMod.Depot[depotType] = stackMod;
            }

            foreach (var (itemId, count) in stackToRemove)
            {
                var next = Math.Max(0, depot[itemId] - count);
                if (next == 0)
                    depot.Remove(itemId);
                else
                    depot[itemId] = next;
                stackMod.Items[itemId] = next;
            }
        }

        await ctx.SendAsync(scopeMod, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagAbandonInBagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_ABANDON_IN_BAG req,
        CancellationToken ct)
    {
        var scope = ResolveScope(req.ScopeName);
        var grids = ctx.Player.ItemBag.BagGrids;

        foreach (var (gridIdx, cutCount) in req.GridCut)
        {
            if (cutCount <= 0)
                continue;
            if (!grids.TryGetValue(gridIdx, out var grid) || grid.Count < cutCount)
            {
                await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Grid {gridIdx} has insufficient count to abandon.", ct);
                return;
            }
        }

        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
        foreach (var (gridIdx, cutCount) in req.GridCut)
        {
            if (cutCount <= 0)
                continue;
            var grid = grids[gridIdx];
            grid.Count -= cutCount;
            if (grid.Count <= 0)
            {
                grids.Remove(gridIdx);
                bagMod.DelList.Add(gridIdx);
            }
            else
            {
                bagMod.Grids.Add(ToProtoGrid(grid));
            }
        }

        if (bagMod.Grids.Count > 0 || bagMod.DelList.Count > 0)
        {
            await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
            {
                ScopeName = scope,
                Bag = bagMod
            }, ct);
        }

        await ctx.SendAsync(new SC_ITEM_BAG_ABANDON_IN_BAG(), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagMoveInBagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_MOVE_IN_BAG req,
        CancellationToken ct)
    {
        if (req.FromGrid < 0 || req.FromGrid >= DefaultBagGridLimit ||
            req.ToGrid < 0 || req.ToGrid >= DefaultBagGridLimit)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Bag grid index out of range.", ct);
            return;
        }

        if (req.FromGrid == req.ToGrid)
            return;

        var grids = ctx.Player.ItemBag.BagGrids;
        if (!grids.TryGetValue(req.FromGrid, out var from) || from.Count <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Source grid {req.FromGrid} is empty.", ct);
            return;
        }

        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };

        if (!grids.TryGetValue(req.ToGrid, out var to) || to.Count <= 0)
        {
            grids.Remove(req.FromGrid);
            from.GridIndex = req.ToGrid;
            grids[req.ToGrid] = from;
            bagMod.DelList.Add(req.FromGrid);
            bagMod.Grids.Add(ToProtoGrid(from));
        }
        else if (string.Equals(from.Id, to.Id, StringComparison.Ordinal))
        {
            var maxStack = GetMaxBackpackStack(from.Id, ctx.Assets);
            var space = Math.Max(0, maxStack - to.Count);
            if (space > 0)
            {
                var transfer = Math.Min(space, from.Count);
                to.Count += transfer;
                from.Count -= transfer;
                bagMod.Grids.Add(ToProtoGrid(to));

                if (from.Count <= 0)
                {
                    grids.Remove(req.FromGrid);
                    bagMod.DelList.Add(req.FromGrid);
                }
                else
                {
                    bagMod.Grids.Add(ToProtoGrid(from));
                }
            }
            else
            {
                // Target stack is full: swap positions
                from.GridIndex = req.ToGrid;
                to.GridIndex = req.FromGrid;
                grids[req.ToGrid] = from;
                grids[req.FromGrid] = to;
                bagMod.Grids.Add(ToProtoGrid(from));
                bagMod.Grids.Add(ToProtoGrid(to));
            }
        }
        else
        {
            // Different item types: swap slots
            from.GridIndex = req.ToGrid;
            to.GridIndex = req.FromGrid;
            grids[req.ToGrid] = from;
            grids[req.FromGrid] = to;
            bagMod.Grids.Add(ToProtoGrid(from));
            bagMod.Grids.Add(ToProtoGrid(to));
        }

        await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = ResolveScope(req.ScopeName),
            Bag = bagMod
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagSplitInBagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_SPLIT_IN_BAG req,
        CancellationToken ct)
    {
        if (req.FromGrid < 0 || req.FromGrid >= DefaultBagGridLimit ||
            req.ToGrid < 0 || req.ToGrid >= DefaultBagGridLimit ||
            req.FromGrid == req.ToGrid ||
            req.MoveCount <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Invalid bag split parameters.", ct);
            return;
        }

        var grids = ctx.Player.ItemBag.BagGrids;
        if (!grids.TryGetValue(req.FromGrid, out var from) || from.Count < req.MoveCount)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Source grid {req.FromGrid} lacks items to split.", ct);
            return;
        }

        if (grids.TryGetValue(req.ToGrid, out var existingTo) && existingTo.Count > 0)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagSplitToGridNotEmpty, $"Target grid {req.ToGrid} is not empty.", ct);
            return;
        }

        from.Count -= req.MoveCount;
        var splitGrid = new BagGridRecord
        {
            GridIndex = req.ToGrid,
            Id = from.Id,
            Count = req.MoveCount
        };
        grids[req.ToGrid] = splitGrid;

        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
        if (from.Count <= 0)
        {
            grids.Remove(req.FromGrid);
            bagMod.DelList.Add(req.FromGrid);
        }
        else
        {
            bagMod.Grids.Add(ToProtoGrid(from));
        }
        bagMod.Grids.Add(ToProtoGrid(splitGrid));

        await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = ResolveScope(req.ScopeName),
            Bag = bagMod
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagTidyInBagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_TIDY_IN_BAG req,
        CancellationToken ct)
    {
        var grids = ctx.Player.ItemBag.BagGrids;
        var oldIndices = grids.Keys.ToHashSet();

        // Merge totals per itemId
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var grid in grids.Values)
        {
            if (string.IsNullOrWhiteSpace(grid.Id) || grid.Count <= 0)
                continue;
            totals[grid.Id] = totals.TryGetValue(grid.Id, out var c) ? c + grid.Count : grid.Count;
        }

        var sortedItems = totals
            .OrderByDescending(kv => ctx.Assets.Extracted.Items.TryGetValue(kv.Key, out var info) ? info.Rarity : 0)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToList();

        grids.Clear();
        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
        var nextIdx = 0;

        foreach (var (itemId, totalCount) in sortedItems)
        {
            var maxStack = GetMaxBackpackStack(itemId, ctx.Assets);
            var remaining = totalCount;
            while (remaining > 0 && nextIdx < DefaultBagGridLimit)
            {
                var stack = Math.Min(remaining, maxStack);
                var rec = new BagGridRecord
                {
                    GridIndex = nextIdx,
                    Id = itemId,
                    Count = stack
                };
                grids[nextIdx] = rec;
                bagMod.Grids.Add(ToProtoGrid(rec));
                remaining -= stack;
                nextIdx++;
            }
        }

        foreach (var oldIdx in oldIndices)
        {
            if (!grids.ContainsKey(oldIdx))
                bagMod.DelList.Add(oldIdx);
        }

        await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = ResolveScope(req.ScopeName),
            Bag = bagMod
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagFactoryDepotToBagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_FACTORY_DEPOT_TO_BAG req,
        CancellationToken ct)
    {
        var scope = ResolveScope(req.ScopeName);
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var depot = ctx.Player.ItemBag.GetOrAddFactoryDepot(chapterId);

        if (string.IsNullOrWhiteSpace(req.ItemId) ||
            !depot.TryGetValue(req.ItemId, out var available) ||
            available <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotFoundInDepot, $"Item '{req.ItemId}' not found in factory depot '{chapterId}'.", ct);
            return;
        }

        var maxStack = GetMaxBackpackStack(req.ItemId, ctx.Assets);
        var desiredCount = req.Count > 0
            ? Math.Min(req.Count, available)
            : (req.Mode == ITEM_MOVE_MODE.HalfGrid
                ? Math.Max(1, Math.Min(maxStack / 2, available))
                : Math.Min(maxStack, available));

        var grids = ctx.Player.ItemBag.BagGrids;
        var touched = new Dictionary<int, BagGridRecord>();
        var remaining = desiredCount;

        void TryFillGrid(int idx)
        {
            if (remaining <= 0 || idx < 0 || idx >= DefaultBagGridLimit)
                return;

            if (grids.TryGetValue(idx, out var existing) && existing.Count > 0)
            {
                if (!string.Equals(existing.Id, req.ItemId, StringComparison.Ordinal))
                    return;
                var space = Math.Max(0, maxStack - existing.Count);
                if (space <= 0)
                    return;
                var add = Math.Min(space, remaining);
                existing.Count += add;
                remaining -= add;
                touched[idx] = existing;
            }
            else
            {
                var add = Math.Min(maxStack, remaining);
                var rec = new BagGridRecord { GridIndex = idx, Id = req.ItemId, Count = add };
                grids[idx] = rec;
                remaining -= add;
                touched[idx] = rec;
            }
        }

        if (req.GridIndex >= 0 && req.GridIndex < DefaultBagGridLimit)
            TryFillGrid(req.GridIndex);

        if (remaining > 0)
        {
            foreach (var idx in grids.Keys.OrderBy(k => k).ToList())
            {
                if (remaining <= 0) break;
                if (string.Equals(grids[idx].Id, req.ItemId, StringComparison.Ordinal))
                    TryFillGrid(idx);
            }
        }

        if (remaining > 0)
        {
            for (var idx = 0; idx < DefaultBagGridLimit && remaining > 0; idx++)
            {
                if (!grids.ContainsKey(idx))
                    TryFillGrid(idx);
            }
        }

        var moved = desiredCount - remaining;
        if (moved <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagBagSpaceNotEnough, "Backpack has no available space.", ct);
            return;
        }

        var nextDepotCount = Math.Max(0, available - moved);
        if (nextDepotCount == 0)
            depot.Remove(req.ItemId);
        else
            depot[req.ItemId] = nextDepotCount;

        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
        foreach (var rec in touched.Values.OrderBy(g => g.GridIndex))
            bagMod.Grids.Add(ToProtoGrid(rec));

        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        depotMod.Items[req.ItemId] = nextDepotCount;

        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = scope,
            CurrentChapterId = chapterId,
            Bag = bagMod
        };
        scopeMod.FactoryDepot[chapterId] = depotMod;

        await ctx.SendAsync(scopeMod, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnItemBagBagToFactoryDepotAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_BAG_TO_FACTORY_DEPOT req,
        CancellationToken ct)
    {
        var scope = ResolveScope(req.ScopeName);
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var depot = ctx.Player.ItemBag.GetOrAddFactoryDepot(chapterId);
        var grids = ctx.Player.ItemBag.BagGrids;

        List<int> targetIndices;
        if (req.GridList.Count > 0)
        {
            targetIndices = req.GridList.Distinct().ToList();
        }
        else if (req.Mode == ITEM_MOVE_MODE.AutoBatch)
        {
            targetIndices = grids.Keys.OrderBy(k => k).ToList();
        }
        else
        {
            return;
        }

        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
        var movedAny = false;

        foreach (var gridIdx in targetIndices)
        {
            if (!grids.TryGetValue(gridIdx, out var grid) || grid.Count <= 0)
                continue;

            var moveCount = req.Mode == ITEM_MOVE_MODE.HalfGrid
                ? Math.Max(1, grid.Count / 2)
                : grid.Count;

            grid.Count -= moveCount;
            var nextDepot = (depot.TryGetValue(grid.Id, out var cur) ? cur : 0) + moveCount;
            depot[grid.Id] = nextDepot;
            depotMod.Items[grid.Id] = nextDepot;

            if (grid.Count <= 0)
            {
                grids.Remove(gridIdx);
                bagMod.DelList.Add(gridIdx);
            }
            else
            {
                bagMod.Grids.Add(ToProtoGrid(grid));
            }

            movedAny = true;
        }

        if (!movedAny)
            return;

        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = scope,
            CurrentChapterId = chapterId,
            Bag = bagMod
        };
        scopeMod.FactoryDepot[chapterId] = depotMod;

        await ctx.SendAsync(scopeMod, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWalletRecordRequireAsync(
        PlayerSessionContext ctx,
        CS_WALLET_RECORD_REQUIRE req,
        CancellationToken ct)
    {
        await ctx.SendAsync(new SC_SYNC_WALLET_RECORD
        {
            Record = new WALLET_MONEY_RECORD
            {
                RecordType = 1,
                MoneyId = req.Id ?? "",
                DailySourceData = new WALLET_DAILY_SOURCE_MONEY_RECORD()
            }
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Profile (Name & Gender)
    // -------------------------------------------------------------------------

    public async Task OnSetNameAsync(
        PlayerSessionContext ctx,
        CS_SET_NAME req,
        CancellationToken ct)
    {
        var trimmed = (req.Name ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            await SendErrorAsync(ctx, CODE.ErrNameEmptyString, "Role name cannot be empty.", ct);
            return;
        }

        if (trimmed.Length > MaxRoleNameLength)
        {
            await SendErrorAsync(ctx, CODE.ErrNameLengthTooLong, $"Role name exceeds max length {MaxRoleNameLength}.", ct);
            return;
        }

        ctx.Player.Base.RoleName = trimmed;

        await ctx.SendAsync(new SC_SET_NAME
        {
            Name = trimmed,
            ShortId = ctx.Player.Base.GetShortId()
        }, ct);

        await ctx.SaveAsync(ct);
        _logger.LogInformation("UID {Uid}: role name updated to '{Name}'.", ctx.Uid, trimmed);
    }

    public async Task OnCheckNameAsync(
        PlayerSessionContext ctx,
        CS_CHECK_NAME req,
        CancellationToken ct)
    {
        var raw = req.Name ?? "";
        var trimmed = raw.Trim();
        var pass = !string.IsNullOrEmpty(trimmed) && trimmed.Length <= MaxRoleNameLength;

        await ctx.SendAsync(new SC_CHECK_NAME
        {
            Name = raw,
            Pass = pass
        }, ct);
    }

    public async Task OnSetGenderAsync(
        PlayerSessionContext ctx,
        CS_SET_GENDER req,
        CancellationToken ct)
    {
        if (req.Gender != GENDER.GenMale && req.Gender != GENDER.GenFemale)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Invalid gender value {req.Gender}.", ct);
            return;
        }

        ctx.Player.Base.Gender = (int)req.Gender;

        await ctx.SendAsync(new SC_SET_GENDER
        {
            Gender = req.Gender,
            FirstSet = req.FirstSet
        }, ct);

        await ctx.SaveAsync(ct);
        _logger.LogInformation("UID {Uid}: gender updated to {Gender} (firstSet={FirstSet}).",
            ctx.Uid, req.Gender, req.FirstSet);
    }

    // -------------------------------------------------------------------------
    // Shop System
    // -------------------------------------------------------------------------

    public async Task OnShopBuyAsync(
        PlayerSessionContext ctx,
        CS_SHOP_BUY req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.GoodsId) || req.Count <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Invalid shop buy parameters.", ct);
            return;
        }

        if (!ctx.Assets.Extracted.ShopGoods.TryGetValue(req.GoodsId, out var goods))
        {
            await SendErrorAsync(ctx, CODE.ErrBizGoodsNotFound, $"Shop goods '{req.GoodsId}' not found.", ct);
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var currentPeriod = GetShopLimitPeriodKey(goods.LimitCountRefreshType, nowUtc);
        var alreadyBought = GetEffectivePurchasedCount(ctx.Player.Shop, goods, nowUtc);
        if (goods.LimitCount > 0 && alreadyBought + req.Count > goods.LimitCount)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrBizGoodsNotEnough,
                $"Purchase limit exceeded for '{goods.GoodsId}' ({alreadyBought}/{goods.LimitCount}).",
                ct);
            return;
        }

        var hasReward = !string.IsNullOrWhiteSpace(goods.RewardId) &&
                        ctx.Assets.Extracted.Rewards.ContainsKey(goods.RewardId);
        var weaponPoolId = goods.WeaponGachaPoolId?.Trim() ?? "";
        var hasWeaponPool = !string.IsNullOrWhiteSpace(weaponPoolId) &&
                            ctx.Assets.GachaWeaponPools.ContainsKey(weaponPoolId);
        if (!hasReward && !hasWeaponPool)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrBizGoodsNotFound,
                $"Shop goods '{goods.GoodsId}' has no deliverable reward or weapon pool.",
                ct);
            return;
        }

        var totalPrice = (long)Math.Round(goods.Price * (goods.CnDiscount > 0 ? goods.CnDiscount : 1.0)) * req.Count;
        if (!string.IsNullOrEmpty(goods.MoneyId) && totalPrice > 0)
        {
            if (!await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, goods.MoneyId, totalPrice, ct))
            {
                await SendErrorAsync(
                    ctx,
                    CODE.ErrBizNotEnoughMoney,
                    $"Not enough '{goods.MoneyId}' (need {totalPrice}).",
                    ct);
                return;
            }
        }

        foreach (var (extraId, extraCnt) in req.ExtraCostItems)
        {
            if (string.IsNullOrWhiteSpace(extraId) || extraCnt <= 0)
                continue;
            if (InventoryService.IsWalletCurrency(extraId, ctx.Assets))
            {
                if (_inventoryService.GetMoney(ctx.Player, extraId) >= extraCnt)
                    await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, extraId, extraCnt, ct);
            }
            else if (_inventoryService.GetItemCount(ctx.Player, extraId) >= extraCnt)
            {
                await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, extraId, extraCnt, ct: ct);
            }
        }

        if (hasReward)
        {
            await _inventoryService.GrantRewardByIdAsync(
                ctx.Player,
                ctx,
                ctx.Assets,
                goods.RewardId,
                multiplier: req.Count,
                sendToast: true,
                ct: ct);
        }
        else if (hasWeaponPool)
        {
            var candidates = new List<string>();
            if (ctx.Assets.GachaWeaponPoolContents.TryGetValue(weaponPoolId, out var content) &&
                content.List is { Count: > 0 })
            {
                candidates.AddRange(content.List.Select(e => e.ItemId).Where(id => !string.IsNullOrWhiteSpace(id)));
            }
            if (candidates.Count == 0 &&
                ctx.Assets.GachaWeaponPools.TryGetValue(weaponPoolId, out var pool) &&
                pool.UpWeaponIds is { Count: > 0 })
            {
                candidates.AddRange(pool.UpWeaponIds.Where(id => !string.IsNullOrWhiteSpace(id)));
            }
            if (candidates.Count == 0)
                candidates.AddRange(ctx.Assets.Weapons.Keys);

            if (candidates.Count > 0)
            {
                for (var i = 0; i < req.Count; i++)
                {
                    var picked = candidates[Random.Shared.Next(candidates.Count)];
                    await _inventoryService.GrantWeaponAsync(ctx.Player, ctx, ctx.Assets, picked, ct: ct);
                }
            }
        }

        var newBought = alreadyBought + req.Count;
        ctx.Player.Shop.PurchasedPeriods ??= [];
        ctx.Player.Shop.PurchasedCounts[goods.GoodsId] = newBought;
        if (!string.IsNullOrEmpty(currentPeriod))
            ctx.Player.Shop.PurchasedPeriods[goods.GoodsId] = currentPeriod;
        else
            ctx.Player.Shop.PurchasedPeriods.Remove(goods.GoodsId);

        var lim = new SCD_SHOP_FREQUENCY_LIMIT
        {
            FrequencyLimitId = goods.GoodsId,
            Count = newBought
        };
        var limitMsg = new SC_SHOP_MODIFY_FREQUENCY_LIMIT
        {
            FrequencyLimitMgr = new SCD_SHOP_FREQUENCY_LIMIT_MGR()
        };
        limitMsg.FrequencyLimits.Add(lim);
        limitMsg.FrequencyLimitMgr.UseCount.Add(lim.Clone());
        await ctx.SendAsync(limitMsg, ct);

        await ctx.SendAsync(new SC_SHOP_BUY_RESP
        {
            ShopId = !string.IsNullOrWhiteSpace(req.ShopId) ? req.ShopId : goods.ShopId,
            GoodsId = goods.GoodsId,
            Count = req.Count
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: bought {Count}x '{GoodsId}' from '{ShopId}' for {Price} '{MoneyId}'.",
            ctx.Uid, req.Count, goods.GoodsId, goods.ShopId, totalPrice, goods.MoneyId);
    }

    public async Task OnShopSwapMoneyAsync(
        PlayerSessionContext ctx,
        CS_SHOP_SWAP_MONEY req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.SourceMoneyId) ||
            string.IsNullOrWhiteSpace(req.TargetMoneyId) ||
            req.SwapSourceMoneyNum <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Invalid money swap request.", ct);
            return;
        }

        var rule = ctx.Assets.Extracted.MoneyExchanges.Values.FirstOrDefault(e =>
            string.Equals(e.SourceMoneyId, req.SourceMoneyId, StringComparison.Ordinal) &&
            string.Equals(e.TargetMoneyId, req.TargetMoneyId, StringComparison.Ordinal));

        if (rule is null)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrMoneyChangeUndefineCombi,
                $"No money exchange rule from '{req.SourceMoneyId}' to '{req.TargetMoneyId}'.",
                ct);
            return;
        }

        var minSwap = Math.Max(1L, rule.SourceMoneyMinSwap);
        var unitCost = Math.Max(1L, rule.SourceMoneyCost);
        if (req.SwapSourceMoneyNum < minSwap)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Swap amount {req.SwapSourceMoneyNum} is below minimum {minSwap}.", ct);
            return;
        }

        var swaps = req.SwapSourceMoneyNum / unitCost;
        if (swaps <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "Swap amount too small for exchange ratio.", ct);
            return;
        }

        var actualCost = swaps * unitCost;
        var targetGain = swaps * rule.TargetMoneyGet;

        if (!await _inventoryService.TryConsumeMoneyAsync(ctx.Player, ctx, req.SourceMoneyId, actualCost, ct))
        {
            await SendErrorAsync(ctx, CODE.ErrMoneyNotEnough, $"Insufficient '{req.SourceMoneyId}' (need {actualCost}).", ct);
            return;
        }

        await _inventoryService.AddMoneyAsync(ctx.Player, ctx, req.TargetMoneyId, targetGain, ct);

        await ctx.SendAsync(new SC_SHOP_SWAP_MONEY
        {
            SourceMoneyId = req.SourceMoneyId,
            TargetMoneyId = req.TargetMoneyId,
            CostSourceMoneyNum = actualCost,
            GetTargetMoneyNum = targetGain
        }, ct);

        await ctx.SaveAsync(ct);

        _logger.LogDebug("UID {Uid}: swapped {Cost} '{Src}' -> {Gain} '{Dst}'.",
            ctx.Uid, actualCost, req.SourceMoneyId, targetGain, req.TargetMoneyId);
    }

    public async Task OnShopSellAsync(
        PlayerSessionContext ctx,
        CS_SHOP_SELL req,
        CancellationToken ct)
    {
        if (req.SellGoods.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No goods specified to sell.", ct);
            return;
        }

        var soldEntries = new List<CSD_SHOP_SELL_GOODS>();
        foreach (var entry in req.SellGoods)
        {
            if (string.IsNullOrWhiteSpace(entry.GoodsId) || entry.Count <= 0)
                continue;

            string payoutMoneyId = "item_gold";
            long unitPayout = 10L;
            var consumed = false;

            if (ctx.Assets.Extracted.ShopGoods.TryGetValue(entry.GoodsId, out var goods))
            {
                if (!string.IsNullOrWhiteSpace(goods.MoneyId))
                    payoutMoneyId = goods.MoneyId;
                if (goods.Price > 0)
                    unitPayout = goods.Price;

                if (ctx.Assets.Extracted.Rewards.TryGetValue(goods.RewardId, out var reward) &&
                    reward.ItemBundles is { Count: > 0 })
                {
                    var itemId = reward.ItemBundles[0].Id;
                    var qty = Math.Max(1, reward.ItemBundles[0].Count) * entry.Count;
                    if (TryFindDepotWithItem(ctx.Player, itemId, qty, out var dType))
                        consumed = await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, qty, dType, ct);
                }
            }
            else if (TryFindDepotWithItem(ctx.Player, entry.GoodsId, entry.Count, out var dType))
            {
                consumed = await _inventoryService.TryConsumeStackableItemAsync(ctx.Player, ctx, entry.GoodsId, entry.Count, dType, ct);
            }

            if (!consumed)
                continue;

            await _inventoryService.AddMoneyAsync(ctx.Player, ctx, payoutMoneyId, unitPayout * entry.Count, ct);
            soldEntries.Add(entry);
        }

        if (soldEntries.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, "No sellable items held in inventory.", ct);
            return;
        }

        var resp = new SC_SHOP_SELL_RESP
        {
            ShopId = req.ShopId ?? "",
            RoleId = req.RoleId,
            GoodsId = soldEntries[0].GoodsId ?? "",
            Count = soldEntries[0].Count
        };
        resp.SellGoods.AddRange(soldEntries);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnShopManualRefreshAsync(
        PlayerSessionContext ctx,
        CS_SHOP_MANUAL_REFRESH req,
        CancellationToken ct)
    {
        var key = !string.IsNullOrWhiteSpace(req.ShopId) ? req.ShopId : (req.ShopGroupId ?? "");
        if (string.IsNullOrWhiteSpace(key))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "ShopId and ShopGroupId are both empty.", ct);
            return;
        }

        var nextCount = (ctx.Player.Shop.ManualRefreshCounts.TryGetValue(key, out var cur) ? cur : 0) + 1;
        ctx.Player.Shop.ManualRefreshCounts[key] = nextCount;

        // Reset purchase limits for goods belonging to this shop
        if (!string.IsNullOrWhiteSpace(req.ShopId) &&
            ctx.Assets.Extracted.Shops.TryGetValue(req.ShopId, out var shop) &&
            shop.ShopGoodsIds is { Count: > 0 })
        {
            var deletedLimits = new SC_SHOP_DELETE_FREQUENCY_LIMIT();
            foreach (var goodsId in shop.ShopGoodsIds)
            {
                if (ctx.Player.Shop.PurchasedCounts.Remove(goodsId))
                    deletedLimits.FrequencyLimits.Add(goodsId);
            }
            if (deletedLimits.FrequencyLimits.Count > 0)
                await ctx.SendAsync(deletedLimits, ct);
        }

        var refLim = new SCD_SHOP_FREQUENCY_LIMIT
        {
            FrequencyLimitId = key,
            Count = nextCount
        };
        var limitMsg = new SC_SHOP_MODIFY_FREQUENCY_LIMIT
        {
            FrequencyLimitMgr = new SCD_SHOP_FREQUENCY_LIMIT_MGR()
        };
        limitMsg.ManualRefreshLimits.Add(refLim);
        limitMsg.FrequencyLimitMgr.ManualRefreshLimits.Add(refLim.Clone());
        await ctx.SendAsync(limitMsg, ct);

        await ctx.SendAsync(new SC_SHOP_MANUAL_REFRESH
        {
            ShopGroupId = req.ShopGroupId ?? "",
            ShopId = req.ShopId ?? "",
            RefreshCount = nextCount
        }, ct);

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Private Helpers
    // -------------------------------------------------------------------------

    private async Task GrantChestRewardsAsync(
        PlayerSessionContext ctx,
        UsableItemChestEntry chest,
        int count,
        IReadOnlyList<string> selectedRewards,
        CancellationToken ct)
    {
        if (selectedRewards.Count > 0)
        {
            foreach (var selId in selectedRewards)
            {
                if (string.IsNullOrWhiteSpace(selId))
                    continue;
                if (ctx.Assets.Extracted.Rewards.ContainsKey(selId))
                {
                    await _inventoryService.GrantRewardByIdAsync(
                        ctx.Player, ctx, ctx.Assets, selId, multiplier: count, sendToast: true, ct: ct);
                }
                else
                {
                    await _inventoryService.GrantItemOrCurrencyAsync(
                        ctx.Player, ctx, ctx.Assets, selId, count, ct);
                }
            }
            return;
        }

        if (chest.RewardIdList is { Count: > 0 })
        {
            if (chest.RewardIdList.Count == 1)
            {
                await _inventoryService.GrantRewardByIdAsync(
                    ctx.Player, ctx, ctx.Assets, chest.RewardIdList[0], multiplier: count, sendToast: true, ct: ct);
            }
            else
            {
                for (var i = 0; i < count; i++)
                {
                    var picked = chest.RewardIdList[RandomNumberGenerator.GetInt32(chest.RewardIdList.Count)];
                    await _inventoryService.GrantRewardByIdAsync(
                        ctx.Player, ctx, ctx.Assets, picked, multiplier: 1, sendToast: true, ct: ct);
                }
            }
            return;
        }

        if (chest.RandomChestItemIds is { Count: > 0 })
        {
            for (var i = 0; i < count; i++)
            {
                var idx = RandomNumberGenerator.GetInt32(chest.RandomChestItemIds.Count);
                var rewardItemId = chest.RandomChestItemIds[idx];
                var rewardItemCnt = chest.RandomChestItemCounts is not null && idx < chest.RandomChestItemCounts.Count
                    ? Math.Max(1, chest.RandomChestItemCounts[idx])
                    : 1;
                await _inventoryService.GrantItemOrCurrencyAsync(
                    ctx.Player, ctx, ctx.Assets, rewardItemId, rewardItemCnt, ct);
            }
        }
    }

    private static bool TryFindDepotWithItem(PlayerSaveData player, string itemId, int needed, out int depotType)
    {
        var defaultDepot = player.ItemBag.GetOrAddDepot(InventoryService.DefaultStackableDepotType);
        if (defaultDepot.TryGetValue(itemId, out var defCount) && defCount >= needed)
        {
            depotType = InventoryService.DefaultStackableDepotType;
            return true;
        }

        foreach (var (type, items) in player.ItemBag.StackableDepot)
        {
            if (type == InventoryService.DefaultStackableDepotType)
                continue;
            if (items.TryGetValue(itemId, out var c) && c >= needed)
            {
                depotType = type;
                return true;
            }
        }

        depotType = InventoryService.DefaultStackableDepotType;
        return false;
    }

    private static int GetMaxBackpackStack(string itemId, AssetManager assets)
    {
        if (assets.Extracted.Items.TryGetValue(itemId, out var entry))
        {
            if (entry.MaxBackpackStackCount > 0)
                return entry.MaxBackpackStackCount;
            if (entry.MaxStackCount > 0)
                return entry.MaxStackCount;
        }
        return 50;
    }

    private static int ResolveScope(int scopeName) => scopeName > 0 ? scopeName : 1;

    private static string ResolveChapterId(PlayerSaveData player, string? chapterId) =>
        string.IsNullOrWhiteSpace(chapterId) ? player.Factory.CurrentChapterId : chapterId;

    private static SCD_ITEM_GRID ToProtoGrid(BagGridRecord grid) => new()
    {
        GridIndex = grid.GridIndex,
        Id = grid.Id,
        Count = grid.Count
    };

    public static string GetShopLimitPeriodKey(int limitCountRefreshType, DateTimeOffset nowUtc) =>
        limitCountRefreshType switch
        {
            1 => nowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            2 => $"{ISOWeek.GetYear(nowUtc.UtcDateTime):D4}-W{ISOWeek.GetWeekOfYear(nowUtc.UtcDateTime):D2}",
            3 => nowUtc.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            _ => ""
        };

    public static int GetEffectivePurchasedCount(PlayerShopData shop, ShopGoodsEntry goods, DateTimeOffset nowUtc)
    {
        if (!shop.PurchasedCounts.TryGetValue(goods.GoodsId, out var count) || count <= 0)
            return 0;
        var currentPeriod = GetShopLimitPeriodKey(goods.LimitCountRefreshType, nowUtc);
        if (string.IsNullOrEmpty(currentPeriod))
            return count;
        return shop.PurchasedPeriods is not null &&
               shop.PurchasedPeriods.TryGetValue(goods.GoodsId, out var savedPeriod) &&
               string.Equals(savedPeriod, currentPeriod, StringComparison.Ordinal)
            ? count
            : 0;
    }

    private static ValueTask SendErrorAsync(PlayerSessionContext ctx, CODE code, string details, CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)code,
            Details = details
        }, ct);
}
