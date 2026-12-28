using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Wave 2D: All 24 CS_INN_MANAGEMENT_* handlers (2501..2524) plus login sync builder.
/// </summary>
public sealed class InnManagementHandlers
{
    public const int BitsetUnlockInnManagementExpansion = 109;
    public const string InnGoldItemId = "item_inn_gold";

    public const int MaxInnLevel = 10;
    public const int ExpPerInnLevel = 1000;
    public const int MaxMilestoneLevel = 20;
    public const int MilestoneExpPerLevel = 500;
    public const int MilestoneTaskExpReward = 250;
    public const int MilestoneLevelGoldReward = 500;

    public const int DefaultCustomerVolume = 100;
    public const int DefaultDishBaseGold = 120;
    public const int DefaultDrinkBaseGold = 80;
    public const int RareDishBonusGold = 60;
    public const int DefaultTipPerOrder = 25;
    public const int DefaultExpPerCheckout = 100;

    // InnOrderRecord.State values:
    //   0 = queued/cooking in kitchen (InnOrderRecord.DeskId holds kitchenId until served)
    //   1 = picked up onto Endmin tray
    //   2 = served to desk (InnOrderRecord.DeskId holds deskId)
    //   3 = checked out / completed
    //   4 = cancelled / dropped
    private const int OrderStateQueued = 0;
    private const int OrderStateOnTray = 1;
    private const int OrderStateServed = 2;
    private const int OrderStateCheckedOut = 3;
    private const int OrderStateCancelled = 4;

    private readonly InventoryService _inventory;
    private readonly ILogger<InnManagementHandlers> _logger;

    public InnManagementHandlers(
        InventoryService inventory,
        ILogger<InnManagementHandlers> logger)
    {
        _inventory = inventory;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Sync Helper (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SC_INN_MANAGEMENT_SYSTEM_SYNC BuildInnManagementSync(PlayerSaveData player, AssetManager? assets = null)
    {
        var inn = EnsureInn(player);
        var sync = new SC_INN_MANAGEMENT_SYSTEM_SYNC
        {
            SystemStatus = BuildSystemStatus(inn),
            Milestone = BuildMilestone(inn),
            Setting = ParseSettingOrDefault(inn.CurrentSettingBase64),
            OldGameSetting = inn.ActiveGame is { InGame: true }
                ? ParseSettingOrDefault(inn.CurrentSettingBase64)
                : new INN_MANAGEMENT_SETTING(),
            ExistGame = inn.ActiveGame is { InGame: true },
            ShopDepotFirst = inn.ShopDepotFirst,
            Fashion = new INN_MANAGEMENT_DAILY_FASHION(),
            PrivateChefFashion = new INN_MANAGEMENT_DAILY_FASHION()
        };

        foreach (var kv in inn.TopicSettingsBase64)
        {
            var topicId = ResolveTopicNumId(kv.Key, assets);
            if (topicId > 0)
                sync.TopicSetting[topicId] = ParseSettingOrDefault(kv.Value);
        }

        return sync;
    }

    // -------------------------------------------------------------------------
    // 2501 - 2504: Progression, Expansion Bitset & Milestones
    // -------------------------------------------------------------------------

    public async Task OnLevelUpAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_LEVEL_UP req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);

        if (inn.Level < MaxInnLevel)
        {
            inn.Exp = inn.Exp >= ExpPerInnLevel ? inn.Exp - ExpPerInnLevel : 0;
            inn.Level++;
        }

        await ctx.SendAsync(new SC_INN_MANAGEMENT_LEVEL_UP
        {
            SystemStatus = BuildSystemStatus(inn)
        }, ct);

        _logger.LogDebug("UID {Uid}: inn management leveled up to Lv.{Level} (exp={Exp}).",
            ctx.Uid, inn.Level, inn.Exp);
        await ctx.SaveAsync(ct);
    }

    public async Task OnUnlockExtendEntryAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_UNLOCK_EXTEND_ENTRY req,
        CancellationToken ct)
    {
        _ = EnsureInn(ctx.Player);

        if (!ctx.Player.Bitset.TryGetValue(BitsetUnlockInnManagementExpansion, out var existing))
        {
            existing = [];
            ctx.Player.Bitset[BitsetUnlockInnManagementExpansion] = existing;
        }

        var set = new HashSet<int>(existing);
        if (req.EntryId >= 0)
            set.Add(req.EntryId);
        ctx.Player.Bitset[BitsetUnlockInnManagementExpansion] = set.OrderBy(v => v).ToList();

        var resp = new SC_BITSET_ADD
        {
            Type = BitsetUnlockInnManagementExpansion,
            Source = 0
        };
        if (req.EntryId >= 0)
            resp.Value.Add((uint)req.EntryId);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGetMilestoneRewardAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_GET_MILESTONE_REWARD req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        PromoteMilestoneLevels(inn);

        var claimedSet = new HashSet<int>(inn.ClaimedMilestoneLevels);
        var newlyClaimed = 0;
        for (var lv = 1; lv <= inn.MilestoneLevel; lv++)
        {
            if (claimedSet.Add(lv))
                newlyClaimed++;
        }

        if (newlyClaimed > 0)
        {
            inn.ClaimedMilestoneLevels = claimedSet.OrderBy(v => v).ToList();
            await _inventory.AddMoneyAsync(
                ctx.Player,
                ctx,
                InnGoldItemId,
                (long)newlyClaimed * MilestoneLevelGoldReward,
                ct);
        }

        await ctx.SendAsync(new SC_INN_MANAGEMENT_GET_MILESTONE_REWARD
        {
            CurrLevel = inn.MilestoneLevel
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnGetMilestoneTaskRewardAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_GET_MILESTONE_TASK_REWARD req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        var resp = new SC_INN_MANAGEMENT_GET_MILESTONE_TASK_REWARD();

        foreach (var taskId in req.TaskId.Distinct())
        {
            var key = taskId.ToString(CultureInfo.InvariantCulture);
            if (!inn.MilestoneTasks.TryGetValue(key, out var record))
            {
                record = new InnMilestoneTaskRecord
                {
                    TaskId = key,
                    Progress = 1,
                    Claimed = false
                };
                inn.MilestoneTasks[key] = record;
            }

            if (record.Claimed)
                continue;

            record.Claimed = true;
            if (record.Progress <= 0)
                record.Progress = 1;

            inn.MilestoneExp += MilestoneTaskExpReward;
            PromoteMilestoneLevels(inn);
            resp.TaskId.Add(taskId);
        }

        resp.CurExp = (ulong)Math.Max(0, inn.MilestoneExp);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // 2505 - 2518: Active Game Lifecycle & Gameplay Actions
    // -------------------------------------------------------------------------

    public async Task OnStartGameAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_START_GAME req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        var setting = req.Setting ?? new INN_MANAGEMENT_SETTING();
        var serialized = SerializeSetting(setting);
        inn.CurrentSettingBase64 = serialized;

        if (!string.IsNullOrWhiteSpace(setting.Topic))
            inn.TopicSettingsBase64[setting.Topic] = serialized;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = (long)PlayerSessionContext.ServerTimeMs();

        var game = new InnActiveGameState
        {
            InGame = true,
            StageId = setting.Topic ?? "",
            StartTs = nowSec,
            Paused = false,
            TimeStopped = false,
            RushActive = false,
            GuestGeneratePaused = false,
            Score = 0,
            ServedCount = 0,
            EarnedGold = 0,
            NextOrderId = 1,
            Orders = [],
            TrayDishes = [],
            Desks = []
        };
        inn.ActiveGame = game;

        await ctx.SendAsync(new SC_INN_MANAGEMENT_START_GAME
        {
            ProgressValue = new INN_MANAGEMENT_PROGRESS_VALUE { LastTms = nowMs, V = 0 },
            Setting = setting,
            TeachingMode = req.TeachingMode,
            GuestMode = req.TeachingMode ? "teaching" : "normal"
        }, ct);

        await ctx.SendAsync(BuildGameStateUpdate(game, nowMs), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnOrderFoodAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_ORDER_FOOD req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        foreach (var dishId in req.DishIds)
        {
            var orderId = Math.Max(1, game.NextOrderId++);
            game.Orders.Add(new InnOrderRecord
            {
                OrderId = orderId,
                DeskId = req.KitchenId,
                DishId = dishId.ToString(CultureInfo.InvariantCulture),
                IsDrink = false,
                IsRare = false,
                State = OrderStateQueued
            });
        }

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnPickUpFoodAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_PICK_UP_FOOD req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        switch (req.FoodCase)
        {
            case CS_INN_MANAGEMENT_PICK_UP_FOOD.FoodOneofCase.DishList when req.DishList is not null:
                foreach (var instId in req.DishList.DishInstId)
                {
                    var order = game.Orders.FirstOrDefault(o => o.OrderId == instId && o.State == OrderStateQueued);
                    if (order is null)
                        continue;

                    order.State = OrderStateOnTray;
                    if (!game.TrayDishes.Any(d => d.OrderId == order.OrderId))
                    {
                        game.TrayDishes.Add(new InnDishRecord
                        {
                            OrderId = order.OrderId,
                            DishId = order.DishId,
                            IsDrink = false,
                            IsRare = order.IsRare
                        });
                    }
                }
                break;

            case CS_INN_MANAGEMENT_PICK_UP_FOOD.FoodOneofCase.DrinkList when req.DrinkList is not null:
                foreach (var drinkId in req.DrinkList.DrinkId)
                {
                    var orderId = Math.Max(1, game.NextOrderId++);
                    var drinkIdStr = drinkId.ToString(CultureInfo.InvariantCulture);
                    game.Orders.Add(new InnOrderRecord
                    {
                        OrderId = orderId,
                        DeskId = 0,
                        DishId = drinkIdStr,
                        IsDrink = true,
                        IsRare = false,
                        State = OrderStateOnTray
                    });
                    game.TrayDishes.Add(new InnDishRecord
                    {
                        OrderId = orderId,
                        DishId = drinkIdStr,
                        IsDrink = true,
                        IsRare = false
                    });
                }
                break;
        }

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnServeFoodCompleteAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_SERVE_FOOD_COMPLETE req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var desk = game.Desks.FirstOrDefault(d => d.DeskId == req.DeskId);
        if (desk is null)
        {
            desk = new InnDeskRecord
            {
                DeskId = req.DeskId,
                Status = (int)INN_MANAGEMENT_DESK_STATUS.DeskStatusEmpty,
                PendingGold = 0,
                OrderIds = []
            };
            game.Desks.Add(desk);
        }

        var matchedCount = 0;
        foreach (var foodId in req.FoodIds)
        {
            var trayIdx = game.TrayDishes.FindIndex(d => d.OrderId == foodId);
            if (trayIdx >= 0)
            {
                var dish = game.TrayDishes[trayIdx];
                game.TrayDishes.RemoveAt(trayIdx);

                if (!desk.OrderIds.Contains(dish.OrderId))
                    desk.OrderIds.Add(dish.OrderId);
                desk.PendingGold += ComputeDishGold(dish.IsDrink, dish.IsRare);

                var order = game.Orders.FirstOrDefault(o => o.OrderId == dish.OrderId);
                if (order is not null)
                {
                    order.State = OrderStateServed;
                    order.DeskId = req.DeskId;
                }

                matchedCount++;
                continue;
            }

            var queuedOrder = game.Orders.FirstOrDefault(o =>
                o.OrderId == foodId && (o.State == OrderStateQueued || o.State == OrderStateOnTray));
            if (queuedOrder is not null)
            {
                queuedOrder.State = OrderStateServed;
                queuedOrder.DeskId = req.DeskId;
                if (!desk.OrderIds.Contains(queuedOrder.OrderId))
                    desk.OrderIds.Add(queuedOrder.OrderId);
                desk.PendingGold += ComputeDishGold(queuedOrder.IsDrink, queuedOrder.IsRare);
                matchedCount++;
            }
        }

        if (desk.OrderIds.Count > 0)
            desk.Status = (int)INN_MANAGEMENT_DESK_STATUS.DeskStatusWaitingForPay;

        await ctx.SendAsync(new SC_INN_MANAGEMENT_SUBMIT_FOOD_OVER
        {
            DeskId = req.DeskId,
            CheckoutResult = matchedCount > 0
                ? INN_MANAGEMENT_CHECKOUT_RESULT.CheckoutResultSuccess
                : INN_MANAGEMENT_CHECKOUT_RESULT.CheckoutResultNormal
        }, ct);

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnCheckoutCompleteAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_CHECKOUT_COMPLETE req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var desk = game.Desks.FirstOrDefault(d => d.DeskId == req.DeskId);
        if (desk is null || desk.OrderIds.Count == 0 && desk.PendingGold <= 0)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementDeskCanNotCheckout,
                $"Desk {req.DeskId} has no served orders ready for checkout.", ct);
            return;
        }

        var orderCount = desk.OrderIds.Count;
        var baseMoney = Math.Max(0, desk.PendingGold);
        var tipMoney = orderCount * DefaultTipPerOrder + (game.RushActive ? DefaultTipPerOrder : 0);
        var totalDeskMoney = baseMoney + tipMoney;

        foreach (var orderId in desk.OrderIds)
        {
            var order = game.Orders.FirstOrDefault(o => o.OrderId == orderId);
            if (order is not null)
            {
                order.State = OrderStateCheckedOut;
                order.DeskId = req.DeskId;
            }
        }

        if (totalDeskMoney > 0)
            await _inventory.AddMoneyAsync(ctx.Player, ctx, InnGoldItemId, totalDeskMoney, ct);

        game.EarnedGold += totalDeskMoney;
        game.Score += totalDeskMoney;
        game.ServedCount++;
        inn.Exp += DefaultExpPerCheckout;

        desk.PendingGold = 0;
        desk.OrderIds.Clear();
        desk.Status = (int)INN_MANAGEMENT_DESK_STATUS.DeskStatusEmpty;

        var (totalBaseMoney, totalTipMoney, totalSoldFoodCount) = ComputeMoneyBreakdown(game);

        await ctx.SendAsync(new SC_INN_MANAGEMENT_CHECKOUT
        {
            DeskId = req.DeskId,
            BaseMoney = baseMoney,
            TipMoney = tipMoney,
            TotalFood = orderCount,
            TotalBaseMoney = totalBaseMoney,
            TotalTipMoney = totalTipMoney,
            ServedDeskCount = game.ServedCount,
            TotalSoldFoodCount = totalSoldFoodCount
        }, ct);

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnStopAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_STOP req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var nowMs = (long)PlayerSessionContext.ServerTimeMs();
        if (!game.Paused && !game.TimeStopped)
            game.PausedAtMs = nowMs;
        game.Paused = true;
        await ctx.SendAsync(new SC_INN_MANAGEMENT_STOP
        {
            ProgressValue = BuildProgressValue(game, nowMs)
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnContinueAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_CONTINUE req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var nowMs = (long)PlayerSessionContext.ServerTimeMs();
        game.Paused = false;
        if (!game.TimeStopped && game.PausedAtMs > 0)
        {
            game.AccumulatedPausedMs += Math.Max(0L, nowMs - game.PausedAtMs);
            game.PausedAtMs = 0;
        }
        await ctx.SendAsync(new SC_INN_MANAGEMENT_CONTINUE
        {
            ProgressValue = BuildProgressValue(game, nowMs),
            StopCumMs = game.AccumulatedPausedMs
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnExitAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_EXIT req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        var result = SettleActiveGame(inn);

        await ctx.SendAsync(result, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDropFoodAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_DROP_FOOD req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var resp = new SC_INN_MANAGEMENT_DROP_FOOD();
        foreach (var instId in req.FoodInstIds)
        {
            var trayIdx = game.TrayDishes.FindIndex(d => d.OrderId == instId);
            if (trayIdx < 0)
                continue;

            game.TrayDishes.RemoveAt(trayIdx);
            var order = game.Orders.FirstOrDefault(o => o.OrderId == instId);
            if (order is not null)
                order.State = OrderStateCancelled;
            resp.FoodInstIds.Add(instId);
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnCancelOrderAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_CANCEL_ORDER req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var queued = game.Orders
            .Where(o => o.State == OrderStateQueued && o.DeskId == req.KitchenId)
            .ToList();

        if (queued.Count > 0)
        {
            int targetIdx;
            if (req.IsCooking)
            {
                targetIdx = 0;
            }
            else if (req.WaitQueueIndex + 1 >= 0 && req.WaitQueueIndex + 1 < queued.Count)
            {
                targetIdx = req.WaitQueueIndex + 1;
            }
            else
            {
                targetIdx = req.WaitQueueIndex;
            }

            if (targetIdx >= 0 && targetIdx < queued.Count)
                queued[targetIdx].State = OrderStateCancelled;
        }

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnReturnDishToServingCounterAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_RETURN_DISH_TO_SERVING_COUNTER req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        foreach (var entry in req.Data)
        {
            var trayIdx = game.TrayDishes.FindIndex(d => d.OrderId == entry.FoodInstId);
            if (trayIdx >= 0)
                game.TrayDishes.RemoveAt(trayIdx);

            var order = game.Orders.FirstOrDefault(o => o.OrderId == entry.FoodInstId);
            if (order is not null && !order.IsDrink)
                order.State = OrderStateQueued;
        }

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnReturnDrinkAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_RETURN_DRINK req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        foreach (var drinkInstId in req.DrinkInstId)
        {
            var trayIdx = game.TrayDishes.FindIndex(d => d.OrderId == drinkInstId);
            if (trayIdx >= 0)
                game.TrayDishes.RemoveAt(trayIdx);

            var order = game.Orders.FirstOrDefault(o => o.OrderId == drinkInstId);
            if (order is not null)
                order.State = OrderStateCancelled;
        }

        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnStartRushAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_START_RUSH req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        game.RushActive = true;
        await ctx.SendAsync(BuildGameStateUpdate(game, (long)PlayerSessionContext.ServerTimeMs()), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSettleOldGameAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_SETTLE_OLD_GAME req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        var result = SettleActiveGame(inn);

        await ctx.SendAsync(result, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // 2519 - 2524: Preferences, Flow Control, Finish & Topic Setting Clear
    // -------------------------------------------------------------------------

    public async Task OnSetInnShopDepotFirstAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_SET_INN_SHOP_DEPOT_FIRST req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        inn.ShopDepotFirst = req.InnShopDepotFirst;

        await ctx.SendAsync(new SC_INN_MANAGEMENT_SET_INN_SHOP_DEPOT_FIRST
        {
            InnShopDepotFirst = inn.ShopDepotFirst
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestGenerateContinueAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_GUEST_GENERATE_CONTINUE req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not null)
            inn.ActiveGame.GuestGeneratePaused = false;

        await ctx.SendAsync(new SC_INN_MANAGEMENT_GUEST_GENERATE_CONTINUE
        {
            Index = 0
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnStopGameTimeAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_STOP_GAME_TIME req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var nowMs = (long)PlayerSessionContext.ServerTimeMs();
        if (!game.Paused && !game.TimeStopped)
            game.PausedAtMs = nowMs;
        game.TimeStopped = true;
        await ctx.SendAsync(new SC_INN_MANAGEMENT_STOP_GAME_TIME
        {
            ProgressValue = BuildProgressValue(game, nowMs)
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnContinueGameTimeAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_CONTINUE_GAME_TIME req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        if (inn.ActiveGame is not { InGame: true } game)
        {
            await SendErrorAsync(ctx, CODE.ErrInnManagementNotInGame, "Not currently in an inn management game.", ct);
            return;
        }

        var nowMs = (long)PlayerSessionContext.ServerTimeMs();
        game.TimeStopped = false;
        if (!game.Paused && game.PausedAtMs > 0)
        {
            game.AccumulatedPausedMs += Math.Max(0L, nowMs - game.PausedAtMs);
            game.PausedAtMs = 0;
        }
        await ctx.SendAsync(new SC_INN_MANAGEMENT_CONTINUE_GAME_TIME
        {
            ProgressValue = BuildProgressValue(game, nowMs)
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnGameFinishNotifyAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_GAME_FINISH_NOTIFY req,
        CancellationToken ct)
    {
        _ = req;
        var inn = EnsureInn(ctx.Player);
        var result = SettleActiveGame(inn);

        await ctx.SendAsync(new SC_INN_MANAGEMENT_GAME_FINISH_NOTIFY(), ct);
        await ctx.SendAsync(result, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnTopicSettingClearAsync(
        PlayerSessionContext ctx,
        CS_INN_MANAGEMENT_TOPIC_SETTING_CLEAR req,
        CancellationToken ct)
    {
        var inn = EnsureInn(ctx.Player);
        inn.TopicSettingsBase64.Remove(req.TopicId.ToString(CultureInfo.InvariantCulture));
        if (ctx.Assets.StrIdNumCategories.TryGetValue("inn_management_topic_id", out var topicDict))
        {
            foreach (var (strKey, numId) in topicDict)
            {
                if (numId == req.TopicId)
                    inn.TopicSettingsBase64.Remove(strKey);
            }
        }

        await ctx.SendAsync(new SC_INN_MANAGEMENT_TOPIC_SETTING_MODIFY
        {
            TopicId = req.TopicId,
            Setting = new INN_MANAGEMENT_SETTING()
        }, ct);

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static PlayerInnManagementData EnsureInn(PlayerSaveData player)
    {
        player.InnManagement ??= new PlayerInnManagementData();
        var inn = player.InnManagement;

        if (inn.Level <= 0)
            inn.Level = 1;
        if (inn.CustomerVolume <= 0)
            inn.CustomerVolume = DefaultCustomerVolume;
        if (inn.MilestoneLevel <= 0)
            inn.MilestoneLevel = 1;

        inn.StarRecords ??= [];
        inn.HistoryMaxScores ??= [];
        inn.ClaimedMilestoneLevels ??= [];
        inn.MilestoneTasks ??= [];
        inn.CurrentSettingBase64 ??= "";
        inn.TopicSettingsBase64 ??= [];

        if (inn.ActiveGame is not null)
        {
            inn.ActiveGame.StageId ??= "";
            if (inn.ActiveGame.NextOrderId <= 0)
                inn.ActiveGame.NextOrderId = 1;
            inn.ActiveGame.Orders ??= [];
            inn.ActiveGame.TrayDishes ??= [];
            inn.ActiveGame.Desks ??= [];
            foreach (var desk in inn.ActiveGame.Desks)
                desk.OrderIds ??= [];
        }

        return inn;
    }

    private static void PromoteMilestoneLevels(PlayerInnManagementData inn)
    {
        while (inn.MilestoneExp >= MilestoneExpPerLevel && inn.MilestoneLevel < MaxMilestoneLevel)
        {
            inn.MilestoneExp -= MilestoneExpPerLevel;
            inn.MilestoneLevel++;
        }
    }

    private static INN_MANAGEMENT_SYSTEM_STATUS BuildSystemStatus(PlayerInnManagementData inn)
    {
        var status = new INN_MANAGEMENT_SYSTEM_STATUS
        {
            Lv = Math.Max(1, inn.Level),
            Exp = (ulong)Math.Max(0, inn.Exp),
            CustomerVolume = inn.CustomerVolume > 0 ? inn.CustomerVolume : DefaultCustomerVolume,
            NextTs = inn.NextTs,
            DailyFashion = new INN_MANAGEMENT_DAILY_FASHION(),
            PrivateChefFashion = new INN_MANAGEMENT_DAILY_FASHION()
        };

        foreach (var kv in inn.StarRecords)
        {
            if (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var topicId))
                status.StarRecord[topicId] = kv.Value;
        }

        foreach (var kv in inn.HistoryMaxScores)
        {
            if (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var topicId))
                status.HistoryMaxScore[topicId] = kv.Value;
        }

        return status;
    }

    private static SCD_INN_MANAGEMENT_MILESTONE BuildMilestone(PlayerInnManagementData inn)
    {
        var milestone = new SCD_INN_MANAGEMENT_MILESTONE
        {
            Level = Math.Max(1, inn.MilestoneLevel),
            Exp = (ulong)Math.Max(0, inn.MilestoneExp)
        };

        foreach (var kv in inn.MilestoneTasks)
        {
            var idText = string.IsNullOrWhiteSpace(kv.Value.TaskId) ? kv.Key : kv.Value.TaskId;
            if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var taskId))
                continue;

            var status = kv.Value.Claimed
                ? INN_MANAGEMENT_MILESTONE_TASK_STATUS.MilestoneTaskStatusRewarded
                : kv.Value.Progress > 0
                    ? INN_MANAGEMENT_MILESTONE_TASK_STATUS.MilestoneTaskStatusCompleted
                    : INN_MANAGEMENT_MILESTONE_TASK_STATUS.MilestoneTaskStatusProgress;

            var task = new SCD_INN_MANAGEMENT_MILESTONE_TASK
            {
                TaskId = taskId,
                TaskStatus = status
            };
            task.Conditions.Add(new SCD_INN_MANAGEMENT_MILESTONE_TASK_CONDITION_DATA
            {
                CondId = idText,
                Value = kv.Value.Progress,
                Flag = kv.Value.Progress > 0
            });
            milestone.Task.Add(task);
        }

        return milestone;
    }

    private static SC_INN_MANAGEMENT_GAME_STATE_UPDATE BuildGameStateUpdate(InnActiveGameState game, long nowMs)
    {
        var progress = BuildProgressValue(game, nowMs);
        var update = new SC_INN_MANAGEMENT_GAME_STATE_UPDATE
        {
            GameProgress = progress,
            ServingCounter = new SCD_INN_MANAGEMENT_SERVING_COUNTER(),
            GuestQueue = new SCD_INN_MANAGEMENT_GUEST_QUEUE(),
            FoodTrayEndmin = new SCD_INN_MANAGEMENT_FOOD_TRAY(),
            FoodTrayJsspsi = new SCD_INN_MANAGEMENT_FOOD_TRAY_JSSPSI(),
            JsspsiCheckoutDesk = new SCD_INN_MANAGEMENT_CHECKOUT_DESK(),
            RushState = new INN_MANAGEMENT_RUSH_STATE
            {
                RushValueK = game.RushActive ? 1000 : 0,
                ComboCount = game.ServedCount,
                InRush = game.RushActive,
                LastTms = nowMs
            },
            GameTime = new INN_MANAGEMENT_GAME_TIME
            {
                ProgressValue = progress,
                WrapUp = false
            }
        };

        var addedFoods = new HashSet<int>();
        var servingSlot = 0;

        foreach (var kitchenGroup in game.Orders
                     .Where(o => o.State == OrderStateQueued)
                     .GroupBy(o => o.DeskId))
        {
            var queuedOrders = kitchenGroup.ToList();
            var first = queuedOrders[0];
            var kitchenState = new SCD_INN_MANAGEMENT_KITCHEN_STATE
            {
                Id = kitchenGroup.Key,
                CookState = new INN_MANAGEMENT_COOK_STATE
                {
                    NumId = ParseIntOrDefault(first.DishId, 0),
                    ProgressValue = progress,
                    Blocked = game.Paused
                }
            };

            for (var i = 1; i < queuedOrders.Count; i++)
                kitchenState.WaitQueue.Add(queuedOrders[i].OrderId);
            update.Kitchens.Add(kitchenState);

            foreach (var order in queuedOrders)
            {
                update.ServingCounter.ServingCounterFoods[servingSlot++] = order.OrderId;
                if (addedFoods.Add(order.OrderId))
                    update.Foods.Add(ToProtoFood(order.OrderId, order.DishId, order.IsDrink, order.IsRare));
            }
        }

        var traySlot = 0;
        foreach (var dish in game.TrayDishes)
        {
            update.FoodTrayEndmin.FoodTrayFoods[traySlot++] = dish.OrderId;
            if (addedFoods.Add(dish.OrderId))
                update.Foods.Add(ToProtoFood(dish.OrderId, dish.DishId, dish.IsDrink, dish.IsRare));
        }

        foreach (var desk in game.Desks)
        {
            var deskStatus = desk.Status is >= (int)INN_MANAGEMENT_DESK_STATUS.DeskStatusEmpty
                and <= (int)INN_MANAGEMENT_DESK_STATUS.DeskStatusLeaving
                ? (INN_MANAGEMENT_DESK_STATUS)desk.Status
                : INN_MANAGEMENT_DESK_STATUS.DeskStatusEmpty;

            update.Desks.Add(new SCD_INN_MANAGEMENT_DESK_STATE
            {
                Id = desk.DeskId,
                GuestId = deskStatus == INN_MANAGEMENT_DESK_STATUS.DeskStatusEmpty ? 0 : desk.DeskId,
                DeskStatus = deskStatus,
                ProgressValue = progress
            });

            if (deskStatus != INN_MANAGEMENT_DESK_STATUS.DeskStatusEmpty)
            {
                var normalGuest = new SCD_INN_MANAGEMENT_GUEST_NORMAL
                {
                    Id = desk.DeskId,
                    TemplateNumId = 1
                };
                normalGuest.GetFoodIds.AddRange(desk.OrderIds);

                update.Guests.Add(new SCD_INN_MANAGEMENT_GUEST_STATE
                {
                    GuestType = INN_MANAGEMENT_GUEST_TYPE.GuestTypeNormal,
                    Normal = normalGuest
                });
            }

            foreach (var orderId in desk.OrderIds)
            {
                if (!addedFoods.Add(orderId))
                    continue;
                var order = game.Orders.FirstOrDefault(o => o.OrderId == orderId);
                if (order is not null)
                    update.Foods.Add(ToProtoFood(order.OrderId, order.DishId, order.IsDrink, order.IsRare));
            }
        }

        return update;
    }

    private static SC_INN_MANAGEMENT_RESULT SettleActiveGame(PlayerInnManagementData inn)
    {
        var game = inn.ActiveGame;
        if (game is null)
            return new SC_INN_MANAGEMENT_RESULT();

        var topicKey = string.IsNullOrWhiteSpace(game.StageId) ? "0" : game.StageId;
        var oldMax = inn.HistoryMaxScores.TryGetValue(topicKey, out var prevMax) ? prevMax : 0;
        var oldStar = inn.StarRecords.TryGetValue(topicKey, out var prevStar) ? prevStar : 0;

        var totalScore = Math.Max(0, game.Score);
        var isNewRecord = totalScore > oldMax;
        if (isNewRecord)
            inn.HistoryMaxScores[topicKey] = totalScore;

        var topicStar = totalScore >= 500 ? 3 : totalScore >= 250 ? 2 : totalScore > 0 ? 1 : 0;
        if (topicStar > oldStar)
            inn.StarRecords[topicKey] = topicStar;

        var (totalBaseMoney, totalTipMoney, _) = ComputeMoneyBreakdown(game);
        var result = new SC_INN_MANAGEMENT_RESULT
        {
            TotalBaseMoney = totalBaseMoney,
            TotalTipMoney = totalTipMoney,
            MoneyScore = totalBaseMoney + totalTipMoney,
            MaxComboCount = game.ServedCount,
            RareDishCount = game.Orders.Count(o => o.State == OrderStateCheckedOut && o.IsRare),
            SuccessNormalGuestServed = game.ServedCount,
            RushCount = game.RushActive ? 1 : 0,
            KpiScore = totalScore,
            TopicScore = totalScore,
            TotalScore = totalScore,
            TopicStar = topicStar,
            AddExp = game.ServedCount * DefaultExpPerCheckout,
            RewardCoupon = game.EarnedGold,
            IsNewRecord = isNewRecord,
            OldTopicStar = oldStar,
            TotalGuestServed = game.ServedCount
        };

        foreach (var order in game.Orders.Where(o => o.State == OrderStateCheckedOut))
        {
            var numId = ParseIntOrDefault(order.DishId, 0);
            if (numId <= 0)
                continue;

            if (order.IsDrink)
                result.SoldDrinkCount[numId] = result.SoldDrinkCount.TryGetValue(numId, out var c) ? c + 1 : 1;
            else
                result.SoldDishCount[numId] = result.SoldDishCount.TryGetValue(numId, out var c) ? c + 1 : 1;
        }

        inn.ActiveGame = null;
        return result;
    }

    private static (int TotalBaseMoney, int TotalTipMoney, int TotalSoldFoodCount) ComputeMoneyBreakdown(
        InnActiveGameState game)
    {
        var checkedOutOrders = game.Orders.Where(o => o.State == OrderStateCheckedOut).ToList();
        var totalSoldFoodCount = checkedOutOrders.Count;
        var baseFromOrders = checkedOutOrders.Sum(o => ComputeDishGold(o.IsDrink, o.IsRare));
        var totalBaseMoney = Math.Min(Math.Max(0, game.EarnedGold), baseFromOrders);
        var totalTipMoney = Math.Max(0, game.EarnedGold - totalBaseMoney);
        return (totalBaseMoney, totalTipMoney, totalSoldFoodCount);
    }

    private static INN_MANAGEMENT_FOOD ToProtoFood(int id, string dishId, bool isDrink, bool isRare)
    {
        var numId = ParseIntOrDefault(dishId, 0);
        if (isDrink)
        {
            return new INN_MANAGEMENT_FOOD
            {
                Id = id,
                FoodType = INN_MANAGEMENT_FOOD_TYPE.FoodTypeDrink,
                Drink = new INN_MANAGEMENT_FOOD_DRINK { NumId = numId }
            };
        }

        return new INN_MANAGEMENT_FOOD
        {
            Id = id,
            FoodType = INN_MANAGEMENT_FOOD_TYPE.FoodTypeDish,
            Dish = new INN_MANAGEMENT_FOOD_DISH { NumId = numId, BRare = isRare }
        };
    }

    public static int ResolveTopicNumId(string? topicKey, AssetManager? assets)
    {
        if (string.IsNullOrWhiteSpace(topicKey))
            return 0;
        if (assets is not null &&
            assets.StrIdNumCategories.TryGetValue("inn_management_topic_id", out var topicDict) &&
            topicDict.TryGetValue(topicKey, out var mapped) &&
            mapped > 0)
        {
            return mapped;
        }
        return int.TryParse(topicKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    public static INN_MANAGEMENT_PROGRESS_VALUE BuildProgressValue(InnActiveGameState game, long nowMs)
    {
        var startMs = game.StartTs is > 0 and < 10_000_000_000L
            ? game.StartTs * 1000L
            : game.StartTs;
        var activePausedMs = (game.Paused || game.TimeStopped) && game.PausedAtMs > 0
            ? Math.Max(0L, nowMs - game.PausedAtMs)
            : 0L;
        var elapsedMs = startMs > 0
            ? Math.Max(0L, nowMs - startMs - game.AccumulatedPausedMs - activePausedMs)
            : 0L;
        return new INN_MANAGEMENT_PROGRESS_VALUE
        {
            LastTms = nowMs,
            V = elapsedMs
        };
    }

    private static int ComputeDishGold(bool isDrink, bool isRare) =>
        isDrink
            ? DefaultDrinkBaseGold
            : DefaultDishBaseGold + (isRare ? RareDishBonusGold : 0);

    private static int ParseIntOrDefault(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static string SerializeSetting(INN_MANAGEMENT_SETTING setting) =>
        Convert.ToBase64String(setting.ToByteArray());

    private static INN_MANAGEMENT_SETTING ParseSettingOrDefault(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return new INN_MANAGEMENT_SETTING();

        try
        {
            return INN_MANAGEMENT_SETTING.Parser.ParseFrom(Convert.FromBase64String(base64));
        }
        catch (Exception)
        {
            return new INN_MANAGEMENT_SETTING();
        }
    }

    private static ValueTask SendErrorAsync(
        PlayerSessionContext ctx,
        CODE code,
        string details,
        CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)code,
            Details = details
        }, ct);
}
