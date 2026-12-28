using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Remaining CharBag (6), Shop (4), and ItemBag (7) handlers plus login sync builders.
/// </summary>
public sealed class CharShopAndBagExtrasHandlers
{
    private const int DefaultBagGridLimit = 100;
    private const string PotentialTicketItemId = "item_gachabyproducts_potentialticket";
    private const long PotentialTicketsPerItem = 10L;

    // Longer *enr_ prefixes intentionally precede non-enr prefixes.
    private static readonly (string Prefix, string EmptyBottleId)[] FilledBottlePrefixes =
    [
        ("item_fbottle_copperenr_", "item_copper_enr_bottle"),
        ("item_fbottle_copper_", "item_copper_bottle"),
        ("item_fbottle_glassenr_", "item_glass_enr_bottle"),
        ("item_fbottle_glass_", "item_glass_bottle"),
        ("item_fbottle_ironenr_", "item_iron_enr_bottle"),
        ("item_fbottle_iron_", "item_iron_bottle"),
        ("item_fbottle_xiranenr_", "item_activity_xiranite_enr_bottle")
    ];

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly ILogger<CharShopAndBagExtrasHandlers> _logger;

    public CharShopAndBagExtrasHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        IPlayerStore store,
        SessionRegistry sessions,
        ILogger<CharShopAndBagExtrasHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _store = store;
        _sessions = sessions;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Login Sync Builders
    // -------------------------------------------------------------------------

    public static SC_SYNC_CHAR_CULTIVATE_INFOS BuildCharCultivateInfosSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_CHAR_CULTIVATE_INFOS();

        if (player.CharBag.CharPriorityList is { Count: > 0 })
        {
            msg.CharPriorityList.AddRange(player.CharBag.CharPriorityList.Where(id => id > 0).Distinct());
        }

        if (player.CharBag.CharCultivatePlans is { Count: > 0 })
        {
            foreach (var (charTemplateId, planId) in player.CharBag.CharCultivatePlans)
            {
                if (planId > 0)
                    msg.CharPlans[charTemplateId] = planId;
            }
        }

        return msg;
    }

    public static void PopulateShopGroupData(SC_SHOP_SYNC msg, PlayerSaveData player, AssetManager assets)
    {
        msg.ShopGroupData ??= new SCD_SHOP_GROUP_DATA();
        var seenGroups = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (shopGroupId, entry) in assets.Extracted.ShopGroupDomains)
        {
            seenGroups.Add(shopGroupId);
            var channelProto = new SCD_SHOP_DOMAIN_CHANNEL
            {
                DomainId = !string.IsNullOrWhiteSpace(entry.DomainId) ? entry.DomainId : shopGroupId,
                Version = ""
            };

            player.Shop.DomainChannels.TryGetValue(shopGroupId, out var savedChannels);

            if (entry.ChannelPartnerList is { Count: > 0 })
            {
                foreach (var channelId in entry.ChannelPartnerList)
                {
                    if (string.IsNullOrWhiteSpace(channelId))
                        continue;

                    var level = savedChannels is not null && savedChannels.TryGetValue(channelId, out var lv) && lv > 0
                        ? lv
                        : 1;
                    channelProto.Channels[channelId] = level;
                }
            }

            if (savedChannels is not null)
            {
                foreach (var (channelId, level) in savedChannels)
                {
                    if (!string.IsNullOrWhiteSpace(channelId) && level > 0 && !channelProto.Channels.ContainsKey(channelId))
                        channelProto.Channels[channelId] = level;
                }
            }

            msg.ShopGroupData.DomainChannels.Add(channelProto);
        }

        foreach (var (shopGroupId, savedChannels) in player.Shop.DomainChannels)
        {
            if (seenGroups.Contains(shopGroupId) || savedChannels.Count == 0)
                continue;

            var channelProto = new SCD_SHOP_DOMAIN_CHANNEL
            {
                DomainId = shopGroupId,
                Version = ""
            };
            foreach (var (channelId, level) in savedChannels)
            {
                if (!string.IsNullOrWhiteSpace(channelId) && level > 0)
                    channelProto.Channels[channelId] = level;
            }

            if (channelProto.Channels.Count > 0)
                msg.ShopGroupData.DomainChannels.Add(channelProto);
        }
    }

    public static SC_ITEM_BAG_COMMON_SYNC BuildItemBagCommonSync(PlayerSaveData player)
    {
        var lostAndFound = new SCD_ITEM_LOST_AND_FOUND();
        if (player.ItemBag.LostAndFoundItems is { Count: > 0 })
        {
            foreach (var (itemId, count) in player.ItemBag.LostAndFoundItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    lostAndFound.StackableItems[itemId] = count;
            }
        }

        return new SC_ITEM_BAG_COMMON_SYNC
        {
            LostAndFound = lostAndFound
        };
    }

    // -------------------------------------------------------------------------
    // CharBag (6)
    // -------------------------------------------------------------------------

    public async Task OnSetTeamComboSkillOrderAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_TEAM_COMBO_SKILL_ORDER req,
        CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        if (req.TeamIndex < 0 || req.TeamIndex >= bag.Teams.Count)
        {
            _logger.LogWarning("UID {Uid}: invalid team index {TeamIndex} for combo skill order.", ctx.Uid, req.TeamIndex);
            return;
        }

        bag.Teams[req.TeamIndex].ComboSkillOrder = [.. req.ComboSkillOrder];

        var resp = new SC_CHAR_BAG_SET_TEAM_COMBO_SKILL_ORDER
        {
            TeamIndex = req.TeamIndex,
            ScopeName = ResolveScope(req.ScopeName),
            UseEditBuffer = req.UseEditBuffer,
            TeamType = CHAR_BAG_TEAM_TYPE.Main
        };
        resp.ComboSkillOrder.AddRange(req.ComboSkillOrder);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnReleaseNpcTeammatesFromAiControlAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_RELEASE_NPC_TEAMMATES_FROM_AI_CONTROL req,
        CancellationToken ct)
    {
        _logger.LogDebug(
            "UID {Uid}: release NPC teammates from AI control (dungeon='{DungeonId}', action='{ActionId}', leaderTemplate='{LeaderTemplate}', env={EnvType}:'{EnvId}').",
            ctx.Uid, req.DungeonId, req.NpcTeammateEnterActionId, req.NewLeaderTemplateId, req.EnvType, req.EnvId);

        await ctx.SendAsync(new SC_CHAR_BAG_SET_NPC_TEAMMATES
        {
            TeamType = CHAR_BAG_TEAM_TYPE.Main,
            TeamIndex = ctx.Player.CharBag.CurrTeamIndex,
            ScopeName = 1
        }, ct);
    }

    public async Task OnSetTeamRecordAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_TEAM_RECORD req,
        CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        bag.TeamRecords ??= [];

        if (!bag.TeamRecords.TryGetValue(req.RecordType, out var record))
        {
            record = new TeamRecord();
            bag.TeamRecords[req.RecordType] = record;
        }

        var resolvedLeaderId = req.CharTeam.Count == 0
            ? 0UL
            : (req.LeaderId != 0 && req.CharTeam.Contains(req.LeaderId)
                ? req.LeaderId
                : req.CharTeam[0]);

        record.CharObjIds = [.. req.CharTeam];
        record.LeaderObjId = resolvedLeaderId;

        var resp = new SC_CHAR_BAG_SET_TEAM_RECORD
        {
            RecordType = req.RecordType,
            LeaderId = resolvedLeaderId
        };
        resp.CharTeam.AddRange(record.CharObjIds);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSetTeamRecordComboSkillOrderAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_TEAM_RECORD_COMBO_SKILL_ORDER req,
        CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        bag.TeamRecords ??= [];

        if (!bag.TeamRecords.TryGetValue(req.RecordType, out var record))
        {
            record = new TeamRecord();
            bag.TeamRecords[req.RecordType] = record;
        }

        record.ComboSkillOrder = [.. req.ComboSkillOrder];

        var resp = new SC_CHAR_BAG_SET_TEAM_RECORD_COMBO_SKILL_ORDER
        {
            RecordType = req.RecordType
        };
        resp.ComboSkillOrder.AddRange(record.ComboSkillOrder);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSetCultivatePlanAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_CULTIVATE_PLAN req,
        CancellationToken ct)
    {
        var plans = ctx.Player.CharBag.CharCultivatePlans ??= [];
        if (req.PlanId <= 0)
            plans.Remove(req.CharTemplateId);
        else
            plans[req.CharTemplateId] = req.PlanId;

        await ctx.SendAsync(new SC_CHAR_BAG_SET_CULTIVATE_PLAN
        {
            CharTemplateId = req.CharTemplateId,
            PlanId = req.PlanId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnSetPriorityListAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_PRIORITY_LIST req,
        CancellationToken ct)
    {
        var list = ctx.Player.CharBag.CharPriorityList ??= [];
        if (req.IsRemove)
        {
            list.RemoveAll(id => id == req.CharTemplateId);
        }
        else if (req.CharTemplateId != 0 && !list.Contains(req.CharTemplateId))
        {
            list.Add(req.CharTemplateId);
        }

        await ctx.SendAsync(new SC_CHAR_BAG_SET_PRIORITY_LIST
        {
            IsRemove = req.IsRemove,
            CharTemplateId = req.CharTemplateId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Shop (4)
    // -------------------------------------------------------------------------

    public async Task OnShopDomainChannelLevelUpAsync(
        PlayerSessionContext ctx,
        CS_SHOP_DOMAIN_CHANNEL_LEVEL_UP req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ShopGroupId) || string.IsNullOrWhiteSpace(req.ChannelId))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "ShopGroupId and ChannelId are required.", ct);
            return;
        }

        var domainChannels = ctx.Player.Shop.DomainChannels ??= [];
        if (!domainChannels.TryGetValue(req.ShopGroupId, out var channels))
        {
            channels = new Dictionary<string, int>(StringComparer.Ordinal);
            domainChannels[req.ShopGroupId] = channels;
        }

        var targetLevel = Math.Max(1, req.TargetLevel);
        channels[req.ChannelId] = targetLevel;

        await ctx.SendAsync(new SC_SHOP_DOMAIN_CHANNEL_LEVEL_UP
        {
            ShopGroupId = req.ShopGroupId,
            ChannelId = req.ChannelId,
            TargetLevel = targetLevel
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnShopSwapCharPotentialUpAsync(
        PlayerSessionContext ctx,
        CS_SHOP_SWAP_CHAR_POTENTIAL_UP req,
        CancellationToken ct)
    {
        var noConsume = _trainers.GetOrDefault(ctx.Player.Uid).NoItemConsume;
        var aggregated = new Dictionary<string, int>(StringComparer.Ordinal);
        long totalCount = 0;

        foreach (var bundle in req.PuItems)
        {
            if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                continue;

            aggregated[bundle.Id] = aggregated.TryGetValue(bundle.Id, out var existing)
                ? existing + bundle.Count
                : bundle.Count;
            totalCount += bundle.Count;
        }

        if (!noConsume)
        {
            foreach (var (itemId, count) in aggregated)
            {
                if (_inventory.GetItemCount(ctx.Player, itemId, InventoryService.DefaultStackableDepotType) < count)
                {
                    await SendErrorAsync(
                        ctx,
                        CODE.ErrItemBagItemNotEnough,
                        $"Insufficient item '{itemId}' (need {count}).",
                        ct);
                    return;
                }
            }

            foreach (var (itemId, count) in aggregated)
            {
                await _inventory.AddStackableItemAsync(
                    ctx.Player,
                    ctx,
                    itemId,
                    -count,
                    InventoryService.DefaultStackableDepotType,
                    ct);
            }
        }

        if (totalCount > 0)
        {
            await _inventory.AddMoneyAsync(
                ctx.Player,
                ctx,
                PotentialTicketItemId,
                totalCount * PotentialTicketsPerItem,
                ct);
        }

        await ctx.SendAsync(new SC_SHOP_SWAP_CHAR_POTENTIAL_UP(), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnShopQueryFriendGoodsPriceAsync(
        PlayerSessionContext ctx,
        CS_SHOP_QUERY_FRIEND_GOODS_PRICE req,
        CancellationToken ct)
    {
        var basePrice = 100;
        var baseDiscount = 1.0f;
        var shopId = req.ShopId ?? "";
        var goodsId = req.GoodsId ?? "";
        if (!string.IsNullOrWhiteSpace(goodsId) &&
            ctx.Assets.Extracted.ShopGoods.TryGetValue(goodsId, out var goods))
        {
            if (goods.Price > 0)
                basePrice = (int)Math.Min(goods.Price, int.MaxValue);
            if (goods.CnDiscount > 0)
                baseDiscount = (float)goods.CnDiscount;
        }

        var resp = new SC_SHOP_QUERY_FRIEND_GOODS_PRICE();
        IEnumerable<ulong> roleIds = req.RoleIds.Count > 0
            ? req.RoleIds
            : new[] { ctx.Player.Base.RoleId };

        foreach (var roleId in roleIds)
        {
            var isRealFriend = await IsRealOtherPlayerAsync(ctx, roleId, ct);
            var price = isRealFriend
                ? ComputeFriendGoodsOffer(roleId, shopId, goodsId, basePrice, baseDiscount).Price
                : basePrice;

            var his = new SCD_GOODS_HIS_PRICE
            {
                RoleId = roleId,
                ShopId = shopId,
                GoodsId = goodsId
            };
            his.Price.Add(price);
            resp.HisPrice.Add(his);
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnShopQueryFriendShopAsync(
        PlayerSessionContext ctx,
        CS_SHOP_QUERY_FRIEND_SHOP req,
        CancellationToken ct)
    {
        var isRealFriend = await IsRealOtherPlayerAsync(ctx, req.FriendRoleId, ct);
        var resp = new SC_SHOP_QUERY_FRIEND_SHOP
        {
            FriendRoleId = req.FriendRoleId
        };

        foreach (var shopId in req.ShopIds)
        {
            if (string.IsNullOrWhiteSpace(shopId))
                continue;

            var priceMap = new SCD_SHOP_GOODS_PRICE();
            if (ctx.Assets.Extracted.Shops.TryGetValue(shopId, out var shop) && shop.ShopGoodsIds is { Count: > 0 })
            {
                foreach (var goodsId in shop.ShopGoodsIds)
                {
                    if (string.IsNullOrWhiteSpace(goodsId))
                        continue;

                    var discount = 1.0f;
                    var price = 100;
                    if (ctx.Assets.Extracted.ShopGoods.TryGetValue(goodsId, out var goods))
                    {
                        if (goods.CnDiscount > 0)
                            discount = (float)goods.CnDiscount;
                        if (goods.Price > 0)
                            price = (int)Math.Min(goods.Price, int.MaxValue);
                    }

                    if (isRealFriend)
                        (price, discount) = ComputeFriendGoodsOffer(req.FriendRoleId, shopId, goodsId, price, discount);

                    priceMap.Discounts.Add(new SCD_SHOP_DISCOUNT
                    {
                        GoodsId = goodsId,
                        Discount = discount
                    });

                    var his = new SCD_GOODS_HIS_PRICE
                    {
                        RoleId = req.FriendRoleId,
                        ShopId = shopId,
                        GoodsId = goodsId
                    };
                    his.Price.Add(price);
                    resp.HisPrice.Add(his);
                }
            }

            resp.ShopGoods[shopId] = priceMap;
        }

        await ctx.SendAsync(resp, ct);
    }

    private async Task<bool> IsRealOtherPlayerAsync(
        PlayerSessionContext ctx,
        ulong roleId,
        CancellationToken ct)
    {
        if (roleId == 0 || roleId == ctx.Player.Base.RoleId)
            return false;

        if (_sessions.TryGetByRoleId(roleId, out var liveCtx) && liveCtx is not null)
            return true;

        return await _store.LoadByRoleIdAsync(roleId, ctx.Assets, ct) is not null;
    }

    private static (int Price, float Discount) ComputeFriendGoodsOffer(
        ulong targetRoleId,
        string shopId,
        string goodsId,
        int basePrice,
        float baseDiscount)
    {
        var dayBucket = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 86400L;
        unchecked
        {
            ulong hash = 14695981039346656037UL;
            hash ^= targetRoleId;
            hash *= 1099511628211UL;
            hash ^= (ulong)dayBucket;
            hash *= 1099511628211UL;
            foreach (var ch in shopId)
            {
                hash ^= ch;
                hash *= 1099511628211UL;
            }
            foreach (var ch in goodsId)
            {
                hash ^= ch;
                hash *= 1099511628211UL;
            }

            var step = (int)(hash % 41UL);
            var multiplier = 0.80f + step * 0.01f;
            var variedPrice = Math.Max(1, (int)Math.Round(basePrice * multiplier));
            var variedDiscount = (float)Math.Round(baseDiscount * multiplier, 2);
            return (variedPrice, variedDiscount);
        }
    }

    // -------------------------------------------------------------------------
    // ItemBag (7)
    // -------------------------------------------------------------------------

    public async Task OnDestroyInFactoryDepotAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_DESTROY_IN_FACTORY_DEPOT req,
        CancellationToken ct)
    {
        if (req.Items.Count == 0)
            return;

        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var toDestroy = new List<(string ItemId, int Count)>();

        foreach (var (itemId, count) in req.Items)
        {
            if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
                continue;

            if (_inventory.GetFactoryDepotCount(ctx.Player, chapterId, itemId) < count)
            {
                await SendErrorAsync(
                    ctx,
                    CODE.ErrItemBagItemNotEnough,
                    $"Insufficient item '{itemId}' in factory depot '{chapterId}'.",
                    ct);
                return;
            }

            toDestroy.Add((itemId, count));
        }

        if (toDestroy.Count == 0)
            return;

        foreach (var (itemId, count) in toDestroy)
        {
            await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, -count, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnDumpBottleInBagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_DUMP_BOTTLE_IN_BAG req,
        CancellationToken ct)
    {
        var grids = ctx.Player.ItemBag.BagGrids;
        if (!grids.TryGetValue(req.GridIndex, out var grid) || grid.Count <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemNotEnough, $"Grid {req.GridIndex} is empty.", ct);
            return;
        }

        if (!TryResolveEmptyBottleId(grid.Id, out var emptyBottleId))
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemCanNotUse, $"Item '{grid.Id}' is not a filled bottle.", ct);
            return;
        }

        var dumpCount = req.Count > 0 ? req.Count : grid.Count;
        if (dumpCount > grid.Count)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrItemBagItemNotEnough,
                $"Grid {req.GridIndex} has only {grid.Count} of '{grid.Id}' (need {dumpCount}).",
                ct);
            return;
        }

        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = ResolveScope(req.ScopeName),
            Bag = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit }
        };

        if (dumpCount == grid.Count)
        {
            grid.Id = emptyBottleId;
            scopeMod.Bag.Grids.Add(ToProtoGrid(grid));
        }
        else
        {
            grid.Count -= dumpCount;
            scopeMod.Bag.Grids.Add(ToProtoGrid(grid));

            var remaining = dumpCount;
            var maxStack = GetMaxBackpackStack(emptyBottleId, ctx.Assets);
            var touched = new Dictionary<int, BagGridRecord>();

            foreach (var idx in grids.Keys.OrderBy(k => k).ToList())
            {
                if (remaining <= 0)
                    break;

                var existing = grids[idx];
                if (!string.Equals(existing.Id, emptyBottleId, StringComparison.Ordinal))
                    continue;

                var space = Math.Max(0, maxStack - existing.Count);
                if (space <= 0)
                    continue;

                var add = Math.Min(space, remaining);
                existing.Count += add;
                remaining -= add;
                touched[idx] = existing;
            }

            for (var idx = 0; idx < DefaultBagGridLimit && remaining > 0; idx++)
            {
                if (grids.ContainsKey(idx))
                    continue;

                var add = Math.Min(maxStack, remaining);
                var rec = new BagGridRecord
                {
                    GridIndex = idx,
                    Id = emptyBottleId,
                    Count = add
                };
                grids[idx] = rec;
                remaining -= add;
                touched[idx] = rec;
            }

            foreach (var rec in touched.Values.OrderBy(g => g.GridIndex))
            {
                scopeMod.Bag.Grids.Add(ToProtoGrid(rec));
            }

            if (remaining > 0)
            {
                var depot = ctx.Player.ItemBag.GetOrAddDepot(InventoryService.DefaultStackableDepotType);
                var nextDepot = (depot.TryGetValue(emptyBottleId, out var cur) ? cur : 0) + remaining;
                depot[emptyBottleId] = nextDepot;

                var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                depotMod.Items[emptyBottleId] = nextDepot;
                scopeMod.Depot[InventoryService.DefaultStackableDepotType] = depotMod;
            }
        }

        await ctx.SendAsync(scopeMod, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDumpBottleInFactoryDepotAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_DUMP_BOTTLE_IN_FACTORY_DEPOT req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ItemId) || !TryResolveEmptyBottleId(req.ItemId, out var emptyBottleId))
        {
            await SendErrorAsync(ctx, CODE.ErrItemBagItemCanNotUse, $"Item '{req.ItemId}' is not a filled bottle.", ct);
            return;
        }

        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var available = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, req.ItemId);
        var dumpCount = req.Count > 0 ? req.Count : available;
        if (available <= 0 || dumpCount > available)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrItemBagItemNotEnough,
                $"Insufficient '{req.ItemId}' in factory depot '{chapterId}'.",
                ct);
            return;
        }

        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, req.ItemId, -dumpCount, ct);
        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, emptyBottleId, dumpCount, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnTakeoutLostAndFoundAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_TAKEOUT_LOST_AND_FOUND req,
        CancellationToken ct)
    {
        var lost = ctx.Player.ItemBag.LostAndFoundItems ??= [];
        var toTake = new List<(string ItemId, int Count)>();

        if (req.All)
        {
            foreach (var (itemId, count) in lost)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    toTake.Add((itemId, count));
            }
        }
        else
        {
            foreach (var (itemId, requested) in req.Items)
            {
                if (string.IsNullOrWhiteSpace(itemId) || requested <= 0)
                    continue;
                if (!lost.TryGetValue(itemId, out var available) || available <= 0)
                    continue;

                toTake.Add((itemId, Math.Min(requested, available)));
            }
        }

        if (toTake.Count == 0)
        {
            await ctx.SendAsync(new SC_ITEM_BAG_TAKEOUT_LOST_AND_FOUND
            {
                NothingGot = true
            }, ct);
            return;
        }

        var lostMod = new SCD_ITEM_LOST_AND_FOUND_MODIFY();
        foreach (var (itemId, count) in toTake)
        {
            var next = Math.Max(0, lost[itemId] - count);
            if (next == 0)
                lost.Remove(itemId);
            else
                lost[itemId] = next;

            lostMod.Items[itemId] = next;

            await _inventory.AddStackableItemAsync(
                ctx.Player,
                ctx,
                itemId,
                count,
                InventoryService.DefaultStackableDepotType,
                ct);
        }

        await ctx.SendAsync(new SC_ITEM_BAG_COMMON_MODIFY
        {
            LostAndFound = lostMod
        }, ct);

        await ctx.SendAsync(new SC_ITEM_BAG_TAKEOUT_LOST_AND_FOUND
        {
            NothingGot = false
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnSetBatchMoveFlagAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_SET_BATCH_MOVE_FLAG req,
        CancellationToken ct)
    {
        ctx.Player.ItemBag.BatchMoveFlag = req.BatchMoveFlag;

        await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = ResolveScope(req.ScopeName),
            Assistant = new SCD_ITEM_BAG_SCOPE_ASSISTANT_MODIFY
            {
                BatchMoveFlag = req.BatchMoveFlag
            }
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnSprayToBuildingAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_SPRAY_TO_BUILDING req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ItemId))
            return;

        long total = Math.Max(0, req.BulletWaste);
        foreach (var amount in req.BulletTo.Values)
        {
            if (amount > 0)
                total += amount;
        }

        if (total <= 0 || _trainers.GetOrDefault(ctx.Player.Uid).NoItemConsume)
            return;

        var requested = (int)Math.Min(total, int.MaxValue);
        var available = _inventory.GetItemCount(ctx.Player, req.ItemId, InventoryService.DefaultStackableDepotType);
        if (available <= 0)
            return;

        await _inventory.AddStackableItemAsync(
            ctx.Player,
            ctx,
            req.ItemId,
            -Math.Min(requested, available),
            InventoryService.DefaultStackableDepotType,
            ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnLtItemsExpireConfirmAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_LT_ITEMS_EXPIRE_CONFIRM_REQ req,
        CancellationToken ct)
    {
        var confirmed = ctx.Player.ItemBag.ConfirmedExpireRecordIds ??= [];
        var seen = confirmed.ToHashSet();
        var addedAny = false;

        foreach (var recordId in req.RecordIdList)
        {
            if (seen.Add(recordId))
            {
                confirmed.Add(recordId);
                addedAny = true;
            }
        }

        var resp = new SC_ITEM_BAG_LT_ITEMS_EXPIRE_CONFIRM_RSP();
        resp.RecordIdList.AddRange(req.RecordIdList);
        await ctx.SendAsync(resp, ct);

        if (addedAny)
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Private Helpers
    // -------------------------------------------------------------------------

    private static bool TryResolveEmptyBottleId(string filledItemId, out string emptyBottleId)
    {
        if (!string.IsNullOrEmpty(filledItemId))
        {
            foreach (var (prefix, candidateEmptyId) in FilledBottlePrefixes)
            {
                if (filledItemId.StartsWith(prefix, StringComparison.Ordinal))
                {
                    emptyBottleId = candidateEmptyId;
                    return true;
                }
            }
        }

        emptyBottleId = "";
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

    private static ValueTask SendErrorAsync(PlayerSessionContext ctx, CODE code, string details, CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)code,
            Details = details
        }, ct);
}
