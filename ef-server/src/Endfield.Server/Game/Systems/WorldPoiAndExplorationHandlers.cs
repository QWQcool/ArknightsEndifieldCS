using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Block 3A: World Exploration &amp; POI handlers (32 handlers):
/// Map Marks &amp; Track Point (5), Scene QoL (8), Kite Station (3), Domain Depot (12), Recycle Bin (4).
/// </summary>
public sealed class WorldPoiAndExplorationHandlers
{
    private const int MaxKiteStationLevel = 4;
    private const int MaxDomainDepotLevel = 4;
    private const int MaxRecycleBinLevel = 4;
    internal const long MinValidUnixSeconds = -62_135_596_800L;
    internal const long MaxValidUnixSeconds = 253_402_300_799L;

    internal static long NormalizeUnixSeconds(long raw)
    {
        if (raw > MaxValidUnixSeconds)
            return Math.Clamp(raw / 1000L, MinValidUnixSeconds, MaxValidUnixSeconds);
        if (raw < MinValidUnixSeconds)
            return 0L;
        return raw;
    }

    private const int DeliverStatePacked = 0;
    private const int DeliverStateDelegated = 1;
    private const int DeliverStateAccepted = 2;
    private const int DeliverStateInTransit = 3;
    private const int DeliverStateCompleted = 4;

    private readonly InventoryService _inventory;
    private readonly BattleAndDungeonHandlers _battle;
    private readonly SceneService _sceneService;
    private readonly TrainerStateStore _trainers;
    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly ILogger<WorldPoiAndExplorationHandlers> _logger;

    public WorldPoiAndExplorationHandlers(
        InventoryService inventory,
        BattleAndDungeonHandlers battle,
        SceneService sceneService,
        TrainerStateStore trainers,
        IPlayerStore store,
        SessionRegistry sessions,
        ILogger<WorldPoiAndExplorationHandlers> logger)
    {
        _inventory = inventory;
        _battle = battle;
        _sceneService = sceneService;
        _trainers = trainers;
        _store = store;
        _sessions = sessions;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Builders (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SC_SCENE_MAP_MARK_SYNC BuildMapMarkSyncMessage(PlayerSaveData player, AssetManager assets)
    {
        var pois = player.WorldPois;
        var msg = new SC_SCENE_MAP_MARK_SYNC
        {
            TrackPoint = new SCENE_TRACK_POINT
            {
                InstId = pois.TrackPointInstId ?? ""
            }
        };

        var deleted = pois.DeletedStaticMapMarks.ToHashSet();
        var seen = new HashSet<int>();

        foreach (var mark in assets.AllMapMarks)
        {
            var idx = mark.BasicData.ServerMarkIndex;
            if (mark.BasicData.DefaultVisible &&
                idx >= 0 &&
                !deleted.Contains(idx) &&
                seen.Add(idx))
            {
                msg.SceneStaticMapMarkList.Add(new SCENE_STATIC_MAP_MARK { Index = idx });
            }
        }

        foreach (var idx in pois.AddedStaticMapMarks)
        {
            if (idx >= 0 && !deleted.Contains(idx) && seen.Add(idx))
                msg.SceneStaticMapMarkList.Add(new SCENE_STATIC_MAP_MARK { Index = idx });
        }

        foreach (var dMark in pois.DynamicMapMarks)
        {
            msg.SceneDynamicMapMarkList.Add(ToDynamicMapMarkProto(dMark));
        }

        return msg;
    }

    public static SC_KITE_STATION_SYNC_ALL BuildKiteStationSyncMessage(PlayerSaveData player, AssetManager assets)
    {
        var msg = new SC_KITE_STATION_SYNC_ALL();
        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);

        if (player.WorldPois.KiteStations.Count > 0)
        {
            foreach (var (ksId, rec) in player.WorldPois.KiteStations)
                msg.KiteStations[ksId] = ToKiteStationProto(rec);
        }
        else if (!isStory)
        {
            var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var ksId in assets.Extracted.KiteStationLevels.Keys)
            {
                msg.KiteStations[ksId] = new SCD_KITE_STATION_DATA
                {
                    CurLevel = MaxKiteStationLevel,
                    UnlockTms = nowSec
                };
            }
        }

        return msg;
    }

    public static SC_DOMAIN_DEPOT_SYNC_ALL_INFO BuildDomainDepotSyncMessage(PlayerSaveData player, AssetManager assets)
    {
        var pois = player.WorldPois;
        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);
        var msg = new SC_DOMAIN_DEPOT_SYNC_ALL_INFO
        {
            DailyTakeDelegateCount = pois.DailyTakeDelegateCount,
            CurDeliverInstId = pois.CurDeliverInstId
        };

        if (pois.DomainDepots.Count > 0)
        {
            foreach (var rec in pois.DomainDepots.Values)
            {
                msg.DomainDepotInfoList.Add(new DOMAIN_DEPOT_INFO
                {
                    DomainDepotId = rec.DomainDepotId,
                    Level = rec.Level,
                    CanPackage = rec.CanPackage,
                    DomainDepotDeliverInstId = rec.DeliverInstId
                });
            }
        }
        else if (!isStory)
        {
            foreach (var depotId in assets.Extracted.DomainDepots.Keys)
            {
                msg.DomainDepotInfoList.Add(new DOMAIN_DEPOT_INFO
                {
                    DomainDepotId = depotId,
                    Level = MaxDomainDepotLevel,
                    CanPackage = true
                });
            }
        }

        foreach (var deliver in pois.DomainDepotDelivers)
        {
            msg.DomainDepotDeliverInfoList.Add(ToDomainDepotDeliverProto(deliver, player.Base.RoleId));
        }

        return msg;
    }

    public static SC_RECYCLE_BIN_SYSTEM_SYNC_ALL BuildRecycleBinSyncMessage(PlayerSaveData player, AssetManager assets)
    {
        var msg = new SC_RECYCLE_BIN_SYSTEM_SYNC_ALL();
        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);

        if (player.WorldPois.RecycleBins.Count > 0)
        {
            foreach (var rec in player.WorldPois.RecycleBins.Values)
                msg.RecycleBins.Add(ToRecycleBinProto(rec));
        }
        else
        {
            var defaultLv = isStory ? 1 : MaxRecycleBinLevel;
            foreach (var binId in assets.Extracted.RecycleBins.Keys)
            {
                msg.RecycleBins.Add(new RECYCLE_BIN
                {
                    RecycleBinId = binId,
                    Lv = defaultLv,
                    LastCollectTime = 0
                });
            }
        }

        return msg;
    }

    // -------------------------------------------------------------------------
    // Map Marks & Track Point (5)
    // -------------------------------------------------------------------------

    public async Task OnStaticMapMarkUpdateAsync(
        PlayerSessionContext ctx,
        CS_SCENE_STATIC_MAP_MARK_UPDATE req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var resp = new SC_SCENE_STATIC_MAP_MARK_MODIFY();
        var dirty = false;

        foreach (var op in req.Ops)
        {
            if (op.Mark is null)
                continue;

            var idx = op.Mark.Index;
            if (op.IsAdd)
            {
                pois.DeletedStaticMapMarks.Remove(idx);
                if (!pois.AddedStaticMapMarks.Contains(idx))
                    pois.AddedStaticMapMarks.Add(idx);
                resp.AddedList.Add(new SCENE_STATIC_MAP_MARK { Index = idx });
                dirty = true;
            }
            else
            {
                pois.AddedStaticMapMarks.Remove(idx);
                if (!pois.DeletedStaticMapMarks.Contains(idx))
                    pois.DeletedStaticMapMarks.Add(idx);
                resp.DeletedList.Add(idx);
                dirty = true;
            }
        }

        await ctx.SendAsync(resp, ct);
        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnSetTrackPointAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_TRACK_POINT req,
        CancellationToken ct)
    {
        var instId = req.TrackPoint?.InstId ?? "";
        ctx.Player.WorldPois.TrackPointInstId = instId;

        await ctx.SendAsync(new SC_SCENE_SET_TRACK_POINT
        {
            TrackPoint = new SCENE_TRACK_POINT { InstId = instId }
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDynamicMapMarkAddAsync(
        PlayerSessionContext ctx,
        CS_SCENE_DYNAMIC_MAP_MARK_ADD req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var id = pois.NextDynamicMarkId;
        if (id == 0)
            id = 1;
        while (pois.DynamicMapMarks.Any(m => m.Id == id))
            id++;
        pois.NextDynamicMarkId = id + 1;

        var rec = new DynamicMapMarkRecord
        {
            Id = id,
            SceneNumId = req.SceneNumId != 0 ? req.SceneNumId : ctx.Player.Scene.LevelId,
            X = req.Position?.X ?? 0f,
            Y = req.Position?.Y ?? 0f,
            Z = req.Position?.Z ?? 0f,
            Note = req.Note ?? "",
            Typ = unchecked((int)req.Typ),
            TierIndex = req.TierIndex,
            TierId = req.TierId.ToString(CultureInfo.InvariantCulture)
        };
        pois.DynamicMapMarks.Add(rec);

        var resp = new SC_SCENE_DYNAMIC_MAP_MARK_MODIFY();
        resp.ModifiedMarks.Add(ToDynamicMapMarkProto(rec));
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDynamicMapMarkDeleteAsync(
        PlayerSessionContext ctx,
        CS_SCENE_DYNAMIC_MAP_MARK_DELETE req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var toDelete = req.Id.ToHashSet();
        var resp = new SC_SCENE_DYNAMIC_MAP_MARK_MODIFY();

        var removed = pois.DynamicMapMarks.RemoveAll(m =>
            toDelete.Contains(m.Id) &&
            (req.SceneNumId == 0 || m.SceneNumId == req.SceneNumId));

        foreach (var id in req.Id)
            resp.DeletedMarks.Add(id);

        await ctx.SendAsync(resp, ct);
        if (removed > 0)
            await ctx.SaveAsync(ct);
    }

    public async Task OnDynamicMapMarkUpdateAsync(
        PlayerSessionContext ctx,
        CS_SCENE_DYNAMIC_MAP_MARK_UPDATE req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var rec = pois.DynamicMapMarks.FirstOrDefault(m =>
            m.Id == req.Id &&
            (req.SceneNumId == 0 || m.SceneNumId == req.SceneNumId));

        var resp = new SC_SCENE_DYNAMIC_MAP_MARK_MODIFY();
        if (rec is not null)
        {
            rec.Note = req.Note ?? "";
            rec.Typ = unchecked((int)req.Typ);
            resp.ModifiedMarks.Add(ToDynamicMapMarkProto(rec));
        }

        await ctx.SendAsync(resp, ct);
        if (rec is not null)
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Scene QoL (8)
    // -------------------------------------------------------------------------

    public Task OnTeleportFinishAsync(
        PlayerSessionContext ctx,
        CS_SCENE_TELEPORT_FINISH req,
        CancellationToken ct)
    {
        _logger.LogDebug("UID {Uid}: teleport finish uuid={TpUuid}.", ctx.Uid, req.TpUuid);
        return Task.CompletedTask;
    }

    public async Task OnGetUnstuckReqAsync(
        PlayerSessionContext ctx,
        CS_SCENE_GET_UNSTUCK_REQ req,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var sceneNumId = req.SceneNumId != 0 ? req.SceneNumId : ctx.Player.Scene.LevelId;

        await ctx.SendAsync(new SC_SCENE_GET_UNSTUCK_RSP
        {
            SceneNumId = sceneNumId,
            LastGetUnstuckExecTs = nowSec
        }, ct);

        if (sceneNumId == ctx.Player.Scene.LevelId && ctx.Assets.LevelsByNumId.ContainsKey(sceneNumId))
        {
            await _sceneService.RepatriateInSceneAsync(
                ctx,
                new CS_SCENE_REPATRIATE
                {
                    SceneNumId = sceneNumId,
                    RepatriateSource = 8 // RepatriateSource.Default
                },
                SceneService.TeleportReasonServerGetUnstuck,
                allowLastSafeZone: false,
                ct);
        }
    }

    public async Task OnSetLastRecordCampIdAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_LAST_RECORD_CAMPID req,
        CancellationToken ct)
    {
        var sceneNumId = req.SceneNumId != 0 ? req.SceneNumId : ctx.Player.Scene.LevelId;
        ctx.Player.WorldPois.LastCampId = req.LastCampId.ToString(CultureInfo.InvariantCulture);

        await ctx.SendAsync(new SC_SCENE_SET_LAST_RECORD_CAMPID
        {
            LastCampId = req.LastCampId,
            SceneNumId = sceneNumId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSetSafeZoneAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_SAFE_ZONE req,
        CancellationToken ct)
    {
        if (req.InZone)
            ctx.Player.WorldPois.LastSafeZoneId = req.Id.ToString(CultureInfo.InvariantCulture);

        await ctx.SendAsync(new SC_SCENE_SET_SAFE_ZONE
        {
            InZone = req.InZone,
            Id = req.Id
        }, ct);

        if (req.InZone)
            await ctx.SaveAsync(ct);
    }

    public async Task OnInteractSpInteractiveListAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACT_SP_INTERACTIVE_LIST req,
        CancellationToken ct)
    {
        var resp = new SC_SCENE_INTERACT_SP_INTERACTIVE_LIST();
        var anyDirty = false;
        foreach (var interact in req.InteractList)
        {
            var (valid, dirty) = await _battle.InteractSpInteractiveCoreAsync(ctx, interact, saveImmediately: false, ct);
            anyDirty |= dirty;
            resp.InteractResult.Add(valid);
        }

        await ctx.SendAsync(resp, ct);

        if (anyDirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnSubmitEtherAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SUBMIT_ETHER req,
        CancellationToken ct)
    {
        var domainId = !string.IsNullOrWhiteSpace(req.DomainId)
            ? req.DomainId
            : ctx.Assets.ResolveDomainForLevel(ctx.Player.Scene.LevelId);

        var counts = ctx.Player.WorldPois.DomainEtherCounts;
        var nextCount = counts.GetValueOrDefault(domainId) + 1;
        counts[domainId] = nextCount;

        await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_gold", 500, ct);

        var level = Math.Max(1, 1 + (nextCount - 1) / 5);
        await ctx.SendAsync(new SC_SCENE_SUBMIT_ETHER
        {
            DomainId = domainId,
            Count = nextCount,
            Level = level
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnInteractNpcAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACT_NPC req,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        await ctx.SendAsync(new SC_SCENE_INTERACT_NPC { ObjId = req.ObjId }, ct);
        await ctx.SendAsync(new SC_SCENE_UPDATE_NPC_LAST_INTERACT_TIME
        {
            ObjId = req.ObjId,
            LastInteractTimeStamp = nowSec
        }, ct);
    }

    public async Task OnSetInteractiveClientMetaAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_INTERACTIVE_CLIENT_META req,
        CancellationToken ct)
    {
        ctx.Player.WorldPois.InteractiveClientMetas[req.ObjId] = req.ClientMeta;

        await ctx.SendAsync(new SC_SCENE_SET_INTERACTIVE_CLIENT_META(), ct);
        await ctx.SendAsync(new SC_SCENE_UPDATE_INTERACTIVE_CLIENT_META
        {
            SceneNumId = ctx.Player.Scene.LevelId,
            Id = req.ObjId,
            ClientMeta = req.ClientMeta
        }, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Kite Station (3)
    // -------------------------------------------------------------------------

    public async Task OnKiteStationLevelUpAsync(
        PlayerSessionContext ctx,
        CS_KITE_STATION_LEVEL_UP req,
        CancellationToken ct)
    {
        var ksId = req.KiteStationId ?? "";
        var rec = GetOrAddKiteStation(ctx.Player.WorldPois, ksId);
        var target = Math.Clamp(req.TargetLevel > 0 ? req.TargetLevel : rec.CurLevel + 1, 1, MaxKiteStationLevel);

        if (target > rec.CurLevel &&
            ctx.Assets.Extracted.KiteStationLevels.TryGetValue(ksId, out var ksTable) &&
            ksTable.List is not null &&
            ksTable.List.TryGetValue(target, out var lvDetail) &&
            lvDetail.CostItemCount is { Count: > 0 } costs &&
            costs[0] > 0 &&
            !_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
        {
            var couponId = ResolveDomainCouponItemId(ksTable.DomainId);
            if (!await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, couponId, costs[0], ct))
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient {CouponId} ({Cost}) to level up KiteStation '{KsId}' to {Lv}.",
                    ctx.Uid, couponId, costs[0], ksId, target);
                await ctx.SendAsync(new SC_KITE_STATION_LEVEL_UP
                {
                    KiteStationId = ksId,
                    CurLevel = rec.CurLevel
                }, ct);
                return;
            }
        }

        rec.CurLevel = target;

        await ctx.SendAsync(new SC_KITE_STATION_LEVEL_UP
        {
            KiteStationId = ksId,
            CurLevel = rec.CurLevel
        }, ct);

        var mod = new SC_KITE_STATION_MODIFY_KS();
        mod.KiteStations[ksId] = ToKiteStationProto(rec);
        await ctx.SendAsync(mod, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnKiteStationAcceptTaskAsync(
        PlayerSessionContext ctx,
        CS_KITE_STATION_ACCEPT_TASK req,
        CancellationToken ct)
    {
        var ksId = req.KiteStationId ?? "";
        var rec = GetOrAddKiteStation(ctx.Player.WorldPois, ksId);
        rec.EntrustTasks[req.TaskIdx] = new KiteStationEntrustTaskRecord
        {
            SortIdx = req.TaskIdx,
            Status = (int)KITE_STATION_ENTRUST_TASK_STATUS.Processing,
            AcceptKsLv = Math.Max(1, rec.CurLevel)
        };

        await ctx.SendAsync(new SC_KITE_STATION_ACCEPT_TASK
        {
            KiteStationId = ksId,
            TaskIdx = req.TaskIdx
        }, ct);

        var mod = new SC_KITE_STATION_MODIFY_KS();
        mod.KiteStations[ksId] = ToKiteStationProto(rec);
        await ctx.SendAsync(mod, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnKiteStationCollectRewardAsync(
        PlayerSessionContext ctx,
        CS_KITE_STATION_COLLECT_REWARD req,
        CancellationToken ct)
    {
        var ksId = req.KiteStationId ?? "";
        var rec = GetOrAddKiteStation(ctx.Player.WorldPois, ksId);
        ctx.Assets.Extracted.KiteStationRewards.TryGetValue(ksId, out var rewardTable);
        var rewardList = rewardTable?.RewardList;
        var dirty = false;

        foreach (var collCnt in req.CollCnt)
        {
            KiteStationRewardItemEntry? matched = null;
            var bitIndex = -1;

            if (rewardList is not null)
            {
                for (var i = 0; i < rewardList.Count; i++)
                {
                    if (rewardList[i].CollectionCnt == collCnt)
                    {
                        matched = rewardList[i];
                        bitIndex = i;
                        break;
                    }
                }
            }

            if (bitIndex < 0 && collCnt >= 1 && collCnt <= 32)
                bitIndex = collCnt - 1;

            if (bitIndex < 0 || bitIndex >= 32)
                continue;

            var mask = 1u << bitIndex;
            if ((rec.CollectionReward & mask) != 0)
                continue;

            if (matched is not null && !string.IsNullOrWhiteSpace(matched.RewardId))
            {
                await _inventory.GrantRewardByIdAsync(
                    ctx.Player, ctx, ctx.Assets, matched.RewardId, sendToast: true, ct: ct);
            }

            rec.CollectionReward |= mask;
            dirty = true;
        }

        var mod = new SC_KITE_STATION_MODIFY_KS();
        mod.KiteStations[ksId] = ToKiteStationProto(rec);
        await ctx.SendAsync(mod, ct);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Domain Depot (12)
    // -------------------------------------------------------------------------

    public async Task OnDomainDepotUnlockAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_UNLOCK_REQ req,
        CancellationToken ct)
    {
        var depotId = req.DomainDepotId ?? "";
        var rec = GetOrAddDomainDepot(ctx.Player.WorldPois, depotId);
        rec.Level = Math.Max(1, rec.Level);
        rec.CanPackage = true;

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_UNLOCK_RSP
        {
            DomainDepotId = depotId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDepotLevelUpgradeAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_LEVEL_UPGRADE_REQ req,
        CancellationToken ct)
    {
        var depotId = req.DomainDepotId ?? "";
        var rec = GetOrAddDomainDepot(ctx.Player.WorldPois, depotId);
        var currentLv = Math.Max(1, rec.Level);
        var nextLv = Math.Min(MaxDomainDepotLevel, currentLv + 1);
        var upgraded = false;

        if (currentLv < MaxDomainDepotLevel)
        {
            long cost = 0;
            if (ctx.Assets.Extracted.DomainDepotLevels.TryGetValue(depotId, out var lvTable) &&
                lvTable.LevelList is not null &&
                lvTable.LevelList.TryGetValue(nextLv.ToString(CultureInfo.InvariantCulture), out var lvDetail))
            {
                cost = lvDetail.CostDomainMoney;
            }

            if (cost > 0 && !_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
            {
                var couponId = ResolveDomainCouponForDepot(ctx.Assets, depotId);
                if (!await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, couponId, cost, ct))
                {
                    _logger.LogWarning(
                        "UID {Uid}: insufficient {CouponId} ({Cost}) to upgrade DomainDepot '{DepotId}' to {Lv}.",
                        ctx.Uid, couponId, cost, depotId, nextLv);
                    await ctx.SendAsync(new SC_DOMAIN_DEPOT_LEVEL_UPGRADE_RSP
                    {
                        DomainDepotId = depotId,
                        Level = (uint)rec.Level
                    }, ct);
                    return;
                }
            }

            rec.Level = nextLv;
            upgraded = true;
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_LEVEL_UPGRADE_RSP
        {
            DomainDepotId = depotId,
            Level = (uint)rec.Level
        }, ct);

        if (upgraded)
            await ctx.SaveAsync(ct);
    }

    public async Task OnReduceCargoIntegrityAsync(
        PlayerSessionContext ctx,
        CS_REDUCE_CARGO_INTEGRITY_REQ req,
        CancellationToken ct)
    {
        var deliver = ctx.Player.WorldPois.DomainDepotDelivers
            .FirstOrDefault(d => d.InstId == req.DeliverInstId);

        if (deliver is null)
        {
            await ctx.SendAsync(new SC_REDUCE_CARGO_INTEGRITY_RSP
            {
                DeliverInstId = req.DeliverInstId
            }, ct);
            return;
        }

        deliver.CargoIntegrity = Math.Max(0, deliver.CargoIntegrity - 10);
        var baseReward = deliver.BuyerList
            .FirstOrDefault(b => b.BuyerNumId == deliver.SelectedBuyerNumId)?.RewardValue
            ?? (deliver.OriginalPrice > 0 ? deliver.OriginalPrice : deliver.FinalPaymentValue);
        deliver.FinalPaymentValue = Math.Max(0L, baseReward * deliver.CargoIntegrity / 100L);

        await ctx.SendAsync(new SC_REDUCE_CARGO_INTEGRITY_RSP
        {
            DeliverInstId = deliver.InstId,
            CurrentCargoIntegrity = deliver.CargoIntegrity,
            RewardValue = deliver.FinalPaymentValue
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDepotPackItemAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_PACK_ITEM_REQ req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var depotId = req.DomainDepotId ?? "";
        var depotRec = GetOrAddDomainDepot(pois, depotId);
        var instId = AllocateDeliverInstId(pois, ctx.Player.Base.RoleId);
        var nowSec = PlayerSessionContext.ServerTimeSec();

        long totalQty = 0;
        var items = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (itemId, count) in req.Items)
        {
            if (count > 0)
            {
                items[itemId] = count;
                totalQty += count;
            }
        }

        var basePrice = Math.Max(500L, totalQty * 25L);
        var deliverNumId = ResolveDeliverTargetNumId(ctx.Assets, depotId);
        var buyers = BuildBuyerCandidates(ctx.Assets, depotId, deliverNumId, basePrice, count: 3);

        var deliver = new DomainDepotDeliverRecord
        {
            InstId = instId,
            DomainDepotId = depotId,
            DomainDepotNumId = ResolveDomainDepotNumId(ctx.Assets, depotId),
            PackageType = req.DeliverPackType,
            PackageProgress = 0,
            OriginalRoleId = ctx.Player.Base.RoleId,
            CargoIntegrity = 100,
            ExpireTs = nowSec + 86400L,
            OriginalPrice = basePrice,
            DeliverPackType = req.DeliverPackType,
            DeliverItemType = req.DeliverItemType,
            BuyerList = buyers,
            FinalPaymentValue = buyers[0].RewardValue,
            State = DeliverStatePacked,
            Items = items
        };

        pois.DomainDepotDelivers.Add(deliver);
        pois.CurDeliverInstId = instId;
        depotRec.DeliverInstId = instId;

        var resp = new SC_DOMAIN_DEPOT_PACK_ITEM_RSP
        {
            DomainDepotId = depotId,
            DeliverInstId = instId,
            PackType = req.DeliverPackType,
            ItemType = req.DeliverItemType
        };
        foreach (var buyer in buyers)
            resp.BuyerCandidateList.Add(ToBuyerProto(buyer));

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDepotSelectBuyerAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_SELECT_BUYER_REQ req,
        CancellationToken ct)
    {
        var deliver = ctx.Player.WorldPois.DomainDepotDelivers
            .FirstOrDefault(d => d.InstId == req.DeliverInstId);

        DomainDepotBuyerRecord selected;
        if (deliver is not null)
        {
            selected = SelectBuyerOnDeliver(ctx.Assets, deliver, req.BuyerId ?? "");
            await ctx.SaveAsync(ct);
        }
        else
        {
            selected = new DomainDepotBuyerRecord
            {
                BuyerNumId = ResolveBuyerNumId(ctx.Assets, req.BuyerId ?? ""),
                RewardValue = 500
            };
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_SELECT_BUYER_RSP
        {
            DeliverInstId = req.DeliverInstId,
            BuyerInfo = ToBuyerProto(selected),
            RewardValue = selected.RewardValue
        }, ct);
    }

    public async Task OnDomainDepotFetchDelegateAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_FETCH_DELEGATE_REQ req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var domainId = req.DomainId ?? "";
        var nowSec = PlayerSessionContext.ServerTimeSec();

        var activeEntries = pois.DomainDepotDelivers
            .Where(d =>
                d.State is DeliverStateDelegated or DeliverStateAccepted &&
                d.ExpireTs > nowSec &&
                MatchesDomain(ctx.Assets, d.DomainDepotId, domainId))
            .Select(d => (Deliver: d, Peer: (PlayerSaveData?)null))
            .ToList();

        var seenKeys = activeEntries
            .Select(e => (e.Deliver.OriginalRoleId, e.Deliver.InstId))
            .ToHashSet();

        foreach (var friendRoleId in ctx.Player.Social.Friends.Keys)
        {
            if (friendRoleId == 0 || friendRoleId == ctx.Player.Base.RoleId)
                continue;

            var friend = await ResolveOtherPlayerAsync(ctx, friendRoleId, ct);
            if (friend is null)
                continue;

            foreach (var deliver in friend.WorldPois.DomainDepotDelivers)
            {
                if (deliver.State != DeliverStateDelegated ||
                    deliver.OriginalRoleId == 0 ||
                    deliver.OriginalRoleId == ctx.Player.Base.RoleId ||
                    (deliver.DelegateRoleId != 0 && deliver.DelegateRoleId != deliver.OriginalRoleId) ||
                    deliver.ExpireTs <= nowSec ||
                    !MatchesDomain(ctx.Assets, deliver.DomainDepotId, domainId))
                {
                    continue;
                }

                if (seenKeys.Add((deliver.OriginalRoleId, deliver.InstId)))
                    activeEntries.Add((deliver, friend));
            }
        }

        var generated = false;
        if (activeEntries.Count == 0)
        {
            var depotId = ctx.Assets.Extracted.DomainDepots.Values
                .FirstOrDefault(e => string.IsNullOrEmpty(domainId) ||
                                     string.Equals(e.DomainId, domainId, StringComparison.Ordinal))
                ?.DomainDepotId
                ?? ctx.Assets.Extracted.DomainDepots.Keys.FirstOrDefault()
                ?? "domain_1_lv005_depot_1";

            var instId = AllocateDeliverInstId(pois, ctx.Player.Base.RoleId);
            var deliverNumId = ResolveDeliverTargetNumId(ctx.Assets, depotId);
            var buyers = BuildBuyerCandidates(ctx.Assets, depotId, deliverNumId, basePrice: 1200L, count: 2);
            var fallback = new DomainDepotDeliverRecord
            {
                InstId = instId,
                DomainDepotId = depotId,
                DomainDepotNumId = ResolveDomainDepotNumId(ctx.Assets, depotId),
                PackageType = 1,
                PackageProgress = 0,
                OriginalRoleId = 0,
                CargoIntegrity = 100,
                ExpireTs = nowSec + 86400L,
                OriginalPrice = 1200L,
                DeliverPackType = 1,
                DeliverItemType = 1,
                BuyerList = buyers,
                SelectedBuyerNumId = buyers[0].BuyerNumId,
                FinalPaymentValue = buyers[0].RewardValue,
                State = DeliverStateDelegated
            };
            pois.DomainDepotDelivers.Add(fallback);
            activeEntries.Add((fallback, null));
            generated = true;
        }

        var resp = new SC_DOMAIN_DEPOT_FETCH_DELEGATE_RSP();
        foreach (var (deliver, peer) in activeEntries)
            resp.DelegateInfoList.Add(ToDomainDepotDeliverProto(deliver, ctx.Player.Base.RoleId, peer));

        await ctx.SendAsync(resp, ct);
        if (generated)
            await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDepotDelegateAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_DELEGATE_REQ req,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var expireTs = nowSec + 86400L;
        var deliver = ctx.Player.WorldPois.DomainDepotDelivers
            .FirstOrDefault(d => d.InstId == req.DeliverInstId);

        if (deliver is not null)
        {
            deliver.ExpireTs = expireTs;
            deliver.State = DeliverStateDelegated;
            deliver.DelegateRoleId = ctx.Player.Base.RoleId;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_DELEGATE_RSP
        {
            DeliverInstId = req.DeliverInstId,
            ExpireTs = expireTs
        }, ct);
    }

    public async Task OnDomainDepotSelectBuyerAndDelegateAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_SELECT_BUYER_AND_DELEGATE_REQ req,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var deliver = ctx.Player.WorldPois.DomainDepotDelivers
            .FirstOrDefault(d => d.InstId == req.DeliverInstId);

        DOMAIN_DEPOT_DELIVER_DATA proto;
        if (deliver is not null)
        {
            SelectBuyerOnDeliver(ctx.Assets, deliver, req.BuyerId ?? "");
            deliver.ExpireTs = nowSec + 86400L;
            deliver.State = DeliverStateDelegated;
            deliver.DelegateRoleId = ctx.Player.Base.RoleId;
            proto = ToDomainDepotDeliverProto(deliver, ctx.Player.Base.RoleId);
            await ctx.SaveAsync(ct);
        }
        else
        {
            proto = new DOMAIN_DEPOT_DELIVER_DATA
            {
                InstId = req.DeliverInstId,
                ExpireTs = nowSec + 86400L,
                CargoIntegrity = 100
            };
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_SELECT_BUYER_AND_DELEGATE_RSP
        {
            Delegate = proto
        }, ct);
    }

    public async Task OnDomainDepotTakeDelegateAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_TAKE_DELEGATE_REQ req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var dailyLimit = Math.Max(1, ctx.Assets.Extracted.DomainDepotConst.DailyTakeDelegateCount);
        var expireTs = nowSec + 86400L;
        var taken = false;

        if (pois.DailyTakeDelegateCount < dailyLimit)
        {
            var deliver = pois.DomainDepotDelivers.FirstOrDefault(d =>
                d.InstId == req.DeliverInstId &&
                d.State == DeliverStateDelegated);

            if (deliver is not null)
            {
                deliver.State = DeliverStateAccepted;
                deliver.DelegateRoleId = ctx.Player.Base.RoleId;
                if (deliver.ExpireTs <= nowSec)
                    deliver.ExpireTs = expireTs;
                else
                    expireTs = deliver.ExpireTs;

                if (deliver.OriginalRoleId != 0 && deliver.OriginalRoleId != ctx.Player.Base.RoleId)
                {
                    var owner = await ResolveOtherPlayerAsync(ctx, deliver.OriginalRoleId, ct);
                    var ownerDeliver = owner?.WorldPois.DomainDepotDelivers
                        .FirstOrDefault(d => d.InstId == req.DeliverInstId && d.State == DeliverStateDelegated);
                    if (owner is not null && ownerDeliver is not null)
                    {
                        ownerDeliver.State = DeliverStateAccepted;
                        ownerDeliver.DelegateRoleId = ctx.Player.Base.RoleId;
                        ownerDeliver.ExpireTs = expireTs;
                        await _store.SaveAsync(owner, ct);
                    }
                }

                pois.DailyTakeDelegateCount++;
                pois.CurDeliverInstId = req.DeliverInstId;
                taken = true;
            }
            else
            {
                foreach (var friendRoleId in ctx.Player.Social.Friends.Keys)
                {
                    if (friendRoleId == 0 || friendRoleId == ctx.Player.Base.RoleId)
                        continue;

                    var friend = await ResolveOtherPlayerAsync(ctx, friendRoleId, ct);
                    var friendDeliver = friend?.WorldPois.DomainDepotDelivers.FirstOrDefault(d =>
                        d.InstId == req.DeliverInstId &&
                        d.State == DeliverStateDelegated &&
                        d.OriginalRoleId != 0 &&
                        d.OriginalRoleId != ctx.Player.Base.RoleId &&
                        (d.DelegateRoleId == 0 || d.DelegateRoleId == d.OriginalRoleId));
                    if (friend is null || friendDeliver is null)
                        continue;

                    friendDeliver.State = DeliverStateAccepted;
                    friendDeliver.DelegateRoleId = ctx.Player.Base.RoleId;
                    if (friendDeliver.ExpireTs <= nowSec)
                        friendDeliver.ExpireTs = expireTs;
                    else
                        expireTs = friendDeliver.ExpireTs;

                    await _store.SaveAsync(friend, ct);
                    pois.DomainDepotDelivers.Add(CloneDeliverRecord(friendDeliver));
                    pois.DailyTakeDelegateCount++;
                    pois.CurDeliverInstId = req.DeliverInstId;
                    taken = true;
                    break;
                }
            }
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_TAKE_DELEGATE_RSP
        {
            DeliverInstId = taken ? req.DeliverInstId : 0UL,
            DailyTakeDelegateCount = pois.DailyTakeDelegateCount,
            ExpireTs = taken ? expireTs : 0L
        }, ct);
        if (taken)
            await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDepotRecvPackageForDeliverAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_RECV_PACKAGE_FOR_DELIVER_REQ req,
        CancellationToken ct)
    {
        var deliver = ctx.Player.WorldPois.DomainDepotDelivers
            .FirstOrDefault(d => d.InstId == req.DeliverInstId);

        if (deliver is not null &&
            deliver.State == DeliverStateAccepted &&
            (deliver.DelegateRoleId == 0 || deliver.DelegateRoleId == ctx.Player.Base.RoleId))
        {
            deliver.State = DeliverStateInTransit;
            deliver.PackageProgress = 1;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_RECV_PACKAGE_FOR_DELIVER_RSP
        {
            DeliverInstId = req.DeliverInstId
        }, ct);
    }

    public async Task OnDomainDepotSendPackageForDeliverAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_SEND_PACKAGE_FOR_DELIVER_REQ req,
        CancellationToken ct)
    {
        var pois = ctx.Player.WorldPois;
        var deliver = pois.DomainDepotDelivers.FirstOrDefault(d => d.InstId == req.DeliverInstId);
        var extraCredit = Math.Max(1L, ctx.Assets.Extracted.DomainDepotConst.DelegateExtraRewardCreditCount);
        var rewardValue = deliver is not null && deliver.FinalPaymentValue > 0
            ? deliver.FinalPaymentValue
            : (deliver is not null && deliver.OriginalPrice > 0 ? deliver.OriginalPrice : 1000L);

        var dirty = false;
        if (deliver is not null &&
            deliver.State is DeliverStateAccepted or DeliverStateInTransit &&
            (deliver.DelegateRoleId == 0 || deliver.DelegateRoleId == ctx.Player.Base.RoleId))
        {
            var couponId = ResolveDomainCouponForDepot(ctx.Assets, deliver.DomainDepotId);
            await _inventory.AddMoneyAsync(ctx.Player, ctx, couponId, rewardValue, ct);
            await _inventory.GrantItemOrCurrencyAsync(
                ctx.Player, ctx, ctx.Assets, "item_spaceship_credit", extraCredit, ct);

            deliver.FinalPaymentValue = rewardValue;
            deliver.State = DeliverStateCompleted;
            deliver.PackageProgress = 2;
            if (pois.CurDeliverInstId == deliver.InstId)
                pois.CurDeliverInstId = 0;
            dirty = true;
        }

        await ctx.SendAsync(new SC_DOMAIN_DEPOT_SEND_PACKAGE_FOR_DELIVER_RSP
        {
            DeliverInstId = req.DeliverInstId,
            RewardValue = rewardValue,
            ExtraCreditCount = extraCredit
        }, ct);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDepotCollectDelegateRewardAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEPOT_COLLECT_DELEGATE_REWARD_REQ req,
        CancellationToken ct)
    {
        var resp = new SC_DOMAIN_DEPOT_COLLECT_DELEGATE_REWARD_RSP();
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        var dirty = false;

        foreach (var instId in req.DeliverInstId)
        {
            var deliver = ctx.Player.WorldPois.DomainDepotDelivers
                .FirstOrDefault(d => d.InstId == instId);
            if (deliver is null ||
                deliver.RewardCollected ||
                deliver.State != DeliverStateCompleted ||
                (deliver.OriginalRoleId != 0 && deliver.OriginalRoleId != ctx.Player.Base.RoleId))
            {
                continue;
            }

            var reward = deliver.FinalPaymentValue > 0
                ? deliver.FinalPaymentValue
                : Math.Max(500L, deliver.OriginalPrice);
            var couponId = ResolveDomainCouponForDepot(ctx.Assets, deliver.DomainDepotId);

            deliver.RewardCollected = true;
            deliver.State = DeliverStateCompleted;
            totals[couponId] = totals.GetValueOrDefault(couponId) + reward;
            resp.DeliverInstId.Add(instId);
            dirty = true;
        }

        foreach (var (couponId, total) in totals)
        {
            await _inventory.AddMoneyAsync(ctx.Player, ctx, couponId, total, ct);
            resp.MoneyIdToAddValue[couponId] = total;
        }

        await ctx.SendAsync(resp, ct);
        if (dirty)
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Recycle Bin (4)
    // -------------------------------------------------------------------------

    public async Task OnRecycleBinUnlockAsync(
        PlayerSessionContext ctx,
        CS_RECYCLE_BIN_UNLOCK req,
        CancellationToken ct)
    {
        var binId = req.RecycleBinId ?? "";
        var rec = GetOrAddRecycleBin(ctx.Player.WorldPois, binId);
        rec.Lv = Math.Max(1, rec.Lv);

        await ctx.SendAsync(new SC_RECYCLE_BIN_MODIFY
        {
            RecycleBin = ToRecycleBinProto(rec)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnRecycleBinLevelUpAsync(
        PlayerSessionContext ctx,
        CS_RECYCLE_BIN_LEVEL_UP req,
        CancellationToken ct)
    {
        var binId = req.RecycleBinId ?? "";
        var rec = GetOrAddRecycleBin(ctx.Player.WorldPois, binId);
        var currentLv = Math.Max(1, rec.Lv);
        var nextLv = Math.Min(MaxRecycleBinLevel, currentLv + 1);
        var dirty = false;

        if (currentLv < MaxRecycleBinLevel)
        {
            ctx.Assets.Extracted.RecycleBins.TryGetValue(binId, out var binEntry);
            var cost = 0L;
            if (binEntry?.LevelData is not null)
            {
                if (binEntry.LevelData.TryGetValue(currentLv.ToString(CultureInfo.InvariantCulture), out var curEntry) &&
                    curEntry.LvUpCost > 0)
                {
                    cost = curEntry.LvUpCost;
                }
                else if (binEntry.LevelData.TryGetValue(nextLv.ToString(CultureInfo.InvariantCulture), out var nextEntry) &&
                         nextEntry.LvUpCost > 0)
                {
                    cost = nextEntry.LvUpCost;
                }
            }

            if (cost > 0 && !_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
            {
                var couponId = ResolveDomainCouponItemId(binEntry?.DomainId);
                if (!await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, couponId, cost, ct))
                {
                    _logger.LogWarning(
                        "UID {Uid}: insufficient {CouponId} ({Cost}) to level up RecycleBin '{BinId}' to {Lv}.",
                        ctx.Uid, couponId, cost, binId, nextLv);
                    await ctx.SendAsync(new SC_RECYCLE_BIN_MODIFY
                    {
                        RecycleBin = ToRecycleBinProto(rec)
                    }, ct);
                    return;
                }
            }

            rec.Lv = nextLv;
            dirty = true;
        }

        await ctx.SendAsync(new SC_RECYCLE_BIN_MODIFY
        {
            RecycleBin = ToRecycleBinProto(rec)
        }, ct);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    private static bool CanCollectRecycleBin(RecycleBinRecord rec, RecycleBinEntry? entry, long nowSec)
    {
        if (rec.LastCollectTime <= 0)
            return true;
        var refreshMode = entry?.RefreshMode ?? 1;
        if (refreshMode == 1)
        {
            var lastDay = DateTimeOffset.FromUnixTimeSeconds(rec.LastCollectTime).UtcDateTime.Date;
            var today = DateTimeOffset.FromUnixTimeSeconds(nowSec).UtcDateTime.Date;
            return today > lastDay;
        }
        return true;
    }

    public async Task OnRecycleBinCollectAsync(
        PlayerSessionContext ctx,
        CS_RECYCLE_BIN_COLLECT req,
        CancellationToken ct)
    {
        var binId = req.RecycleBinId ?? "";
        var rec = GetOrAddRecycleBin(ctx.Player.WorldPois, binId);
        var nowSec = PlayerSessionContext.ServerTimeSec();
        ctx.Assets.Extracted.RecycleBins.TryGetValue(binId, out var binEntry);

        if (!CanCollectRecycleBin(rec, binEntry, nowSec))
        {
            await ctx.SendAsync(new SC_RECYCLE_BIN_MODIFY
            {
                RecycleBin = ToRecycleBinProto(rec)
            }, ct);
            return;
        }

        var lv = Math.Max(1, rec.Lv);
        if (binEntry is not null &&
            binEntry.LevelData is not null &&
            binEntry.LevelData.TryGetValue(lv.ToString(CultureInfo.InvariantCulture), out var lvEntry) &&
            !string.IsNullOrWhiteSpace(lvEntry.RewardId))
        {
            await _inventory.GrantRewardByIdAsync(
                ctx.Player, ctx, ctx.Assets, lvEntry.RewardId, sendToast: true, ct: ct);
        }

        rec.LastCollectTime = nowSec;

        await ctx.SendAsync(new SC_RECYCLE_BIN_MODIFY
        {
            RecycleBin = ToRecycleBinProto(rec)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnRecycleBinCollectAllAsync(
        PlayerSessionContext ctx,
        CS_RECYCLE_BIN_COLLECT_ALL req,
        CancellationToken ct)
    {
        var domainId = req.DomainId ?? "";
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var resp = new SC_RECYCLE_BIN_COLLECT_ALL { DomainId = domainId };
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        var dirty = false;

        foreach (var binEntry in ctx.Assets.Extracted.RecycleBins.Values)
        {
            if (!string.IsNullOrEmpty(domainId) &&
                !string.Equals(binEntry.DomainId, domainId, StringComparison.Ordinal))
            {
                continue;
            }

            var rec = GetOrAddRecycleBin(ctx.Player.WorldPois, binEntry.RecycleBinId);
            if (!CanCollectRecycleBin(rec, binEntry, nowSec))
                continue;

            var lv = Math.Max(1, rec.Lv);
            if (binEntry.LevelData is not null &&
                binEntry.LevelData.TryGetValue(lv.ToString(CultureInfo.InvariantCulture), out var lvEntry) &&
                !string.IsNullOrWhiteSpace(lvEntry.RewardId))
            {
                var granted = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, ctx, ctx.Assets, lvEntry.RewardId, sendToast: false, ct: ct);
                foreach (var (itemId, count) in granted)
                    totals[itemId] = totals.GetValueOrDefault(itemId) + count;
            }

            rec.LastCollectTime = nowSec;
            resp.CollectedRecycleBins.Add(ToRecycleBinProto(rec));
            dirty = true;
        }

        foreach (var (itemId, total) in totals)
            resp.RewardItems[itemId] = total;

        await ctx.SendAsync(resp, ct);
        if (dirty)
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static SCENE_DYNAMIC_MAP_MARK ToDynamicMapMarkProto(DynamicMapMarkRecord rec)
    {
        int.TryParse(rec.TierId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tierId);
        return new SCENE_DYNAMIC_MAP_MARK
        {
            Id = rec.Id,
            SceneNumId = rec.SceneNumId,
            Pos = new VECTOR { X = rec.X, Y = rec.Y, Z = rec.Z },
            Note = rec.Note ?? "",
            Typ = unchecked((uint)rec.Typ),
            TierIndex = rec.TierIndex,
            TierId = tierId
        };
    }

    private static SCD_KITE_STATION_DATA ToKiteStationProto(KiteStationRecord rec)
    {
        var proto = new SCD_KITE_STATION_DATA
        {
            CurLevel = rec.CurLevel,
            UnlockTms = NormalizeUnixSeconds(rec.UnlockTms),
            CollectionRecords = rec.CollectionRecords,
            CollectionReward = rec.CollectionReward
        };

        foreach (var (idx, task) in rec.EntrustTasks)
        {
            var status = Enum.IsDefined(typeof(KITE_STATION_ENTRUST_TASK_STATUS), task.Status)
                ? (KITE_STATION_ENTRUST_TASK_STATUS)task.Status
                : KITE_STATION_ENTRUST_TASK_STATUS.Create;

            proto.CurEntrustTaskIdx[idx] = status;
            proto.CurEntrustTaskData[idx] = new SCD_KITESTATION_ENTRUST_TASK
            {
                SortIdx = task.SortIdx,
                Status = status,
                AcceptKsLv = task.AcceptKsLv
            };
        }

        return proto;
    }

    private static DOMAIN_DEPOT_BUYER_INFO ToBuyerProto(DomainDepotBuyerRecord buyer) => new()
    {
        DeliverNumId = buyer.DeliverNumId,
        BuyerNumId = buyer.BuyerNumId,
        RewardValue = buyer.RewardValue,
        IsCritical = buyer.IsCritical,
        PriceCfgIdx = buyer.PriceCfgIdx
    };

    private static DOMAIN_DEPOT_DELIVER_DATA ToDomainDepotDeliverProto(
        DomainDepotDeliverRecord deliver,
        ulong selfRoleId,
        PlayerSaveData? peerPlayer = null)
    {
        var isSystemFallback = deliver.OriginalRoleId == 0;
        var proto = new DOMAIN_DEPOT_DELIVER_DATA
        {
            InstId = deliver.InstId,
            DomainDepotNumId = deliver.DomainDepotNumId,
            PackageType = deliver.PackageType,
            PackageProgress = deliver.PackageProgress,
            OriginalRoleId = isSystemFallback ? 0UL : (deliver.OriginalRoleId != 0 ? deliver.OriginalRoleId : selfRoleId),
            CargoIntegrity = deliver.CargoIntegrity,
            ExpireTs = deliver.ExpireTs,
            OriginalPrice = deliver.OriginalPrice,
            DeliverPackType = deliver.DeliverPackType,
            DeliverItemType = deliver.DeliverItemType,
            DelegateRoleId = deliver.DelegateRoleId,
            FinalPaymentValue = deliver.FinalPaymentValue,
            DeliverSource = isSystemFallback
                ? DOMAIN_DEPOT_DELIVER_SOURCE.SystemFallback
                : DOMAIN_DEPOT_DELIVER_SOURCE.PlayerDelegate
        };

        foreach (var buyer in deliver.BuyerList)
            proto.BuyerList.Add(ToBuyerProto(buyer));

        if (isSystemFallback)
        {
            proto.PeerRoleInfo = new DOMAIN_DEPOT_DELIVER_PEER_ROLE_INFO
            {
                RoleId = 0,
                Name = "Endfield Logistics",
                PeerType = DOMAIN_DEPOT_PEER_TYPE.SystemAgent
            };
        }
        else if (peerPlayer is not null)
        {
            proto.PeerRoleInfo = new DOMAIN_DEPOT_DELIVER_PEER_ROLE_INFO
            {
                RoleId = peerPlayer.Base.RoleId,
                Name = peerPlayer.Base.RoleName ?? "",
                UserAvatarId = peerPlayer.ProfileExtras.UserAvatarId,
                UserAvatarFrameId = peerPlayer.ProfileExtras.UserAvatarFrameId,
                AdventureLevel = peerPlayer.Adventure.Level,
                ShortId = peerPlayer.Base.GetShortId(),
                BusinessCardTopicId = unchecked((int)peerPlayer.ProfileExtras.BusinessCardTopicId),
                PeerType = DOMAIN_DEPOT_PEER_TYPE.Player
            };
        }

        return proto;
    }

    private async Task<PlayerSaveData?> ResolveOtherPlayerAsync(
        PlayerSessionContext ctx,
        ulong roleId,
        CancellationToken ct)
    {
        if (roleId == 0 || roleId == ctx.Player.Base.RoleId)
            return null;

        if (_sessions.TryGetByRoleId(roleId, out var liveCtx) && liveCtx is not null)
            return liveCtx.Player;

        return await _store.LoadByRoleIdAsync(roleId, ctx.Assets, ct);
    }

    private static DomainDepotDeliverRecord CloneDeliverRecord(DomainDepotDeliverRecord source) => new()
    {
        InstId = source.InstId,
        DomainDepotId = source.DomainDepotId,
        DomainDepotNumId = source.DomainDepotNumId,
        PackageType = source.PackageType,
        PackageProgress = source.PackageProgress,
        OriginalRoleId = source.OriginalRoleId,
        CargoIntegrity = source.CargoIntegrity,
        ExpireTs = source.ExpireTs,
        OriginalPrice = source.OriginalPrice,
        DeliverPackType = source.DeliverPackType,
        DeliverItemType = source.DeliverItemType,
        BuyerList = source.BuyerList.Select(b => new DomainDepotBuyerRecord
        {
            DeliverNumId = b.DeliverNumId,
            BuyerNumId = b.BuyerNumId,
            RewardValue = b.RewardValue,
            IsCritical = b.IsCritical,
            PriceCfgIdx = b.PriceCfgIdx
        }).ToList(),
        SelectedBuyerNumId = source.SelectedBuyerNumId,
        SelectedBuyerId = source.SelectedBuyerId,
        DelegateRoleId = source.DelegateRoleId,
        FinalPaymentValue = source.FinalPaymentValue,
        State = source.State,
        RewardCollected = source.RewardCollected,
        Items = new Dictionary<string, long>(source.Items, StringComparer.Ordinal)
    };

    private static RECYCLE_BIN ToRecycleBinProto(RecycleBinRecord rec) => new()
    {
        RecycleBinId = rec.RecycleBinId,
        Lv = rec.Lv,
        LastCollectTime = rec.LastCollectTime
    };

    private static KiteStationRecord GetOrAddKiteStation(PlayerWorldPoisData pois, string ksId)
    {
        if (!pois.KiteStations.TryGetValue(ksId, out var rec))
        {
            rec = new KiteStationRecord
            {
                KiteStationId = ksId,
                CurLevel = 1,
                UnlockTms = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            pois.KiteStations[ksId] = rec;
        }
        return rec;
    }

    private static DomainDepotRecord GetOrAddDomainDepot(PlayerWorldPoisData pois, string depotId)
    {
        if (!pois.DomainDepots.TryGetValue(depotId, out var rec))
        {
            rec = new DomainDepotRecord
            {
                DomainDepotId = depotId,
                Level = 1,
                CanPackage = true
            };
            pois.DomainDepots[depotId] = rec;
        }
        return rec;
    }

    private static RecycleBinRecord GetOrAddRecycleBin(PlayerWorldPoisData pois, string binId)
    {
        if (!pois.RecycleBins.TryGetValue(binId, out var rec))
        {
            rec = new RecycleBinRecord
            {
                RecycleBinId = binId,
                Lv = 1,
                LastCollectTime = 0
            };
            pois.RecycleBins[binId] = rec;
        }
        return rec;
    }

    private static ulong AllocateDeliverInstId(PlayerWorldPoisData pois, ulong roleId)
    {
        var seq = pois.NextDeliverInstId;
        if (seq == 0)
            seq = 1;
        ulong MakeId(ulong s) => ((roleId & 0xFFFF_FFFFUL) << 24) | (s & 0x00FF_FFFFUL);
        while (pois.DomainDepotDelivers.Any(d => d.InstId == MakeId(seq)))
            seq++;
        pois.NextDeliverInstId = seq + 1;
        return MakeId(seq);
    }

    private static string ResolveDomainCouponItemId(string? domainId) => domainId switch
    {
        "domain_1" => "item_domain_tundra_coupon",
        "domain_2" => "item_domain_jinlong_coupon",
        _ => "item_domain_tundra_coupon"
    };

    private static string ResolveDomainCouponForDepot(AssetManager assets, string depotId)
    {
        if (assets.Extracted.DomainDepots.TryGetValue(depotId, out var entry) &&
            !string.IsNullOrEmpty(entry.DomainId))
        {
            return ResolveDomainCouponItemId(entry.DomainId);
        }

        if (depotId.StartsWith("domain_2", StringComparison.OrdinalIgnoreCase))
            return "item_domain_jinlong_coupon";

        return "item_domain_tundra_coupon";
    }

    private static bool MatchesDomain(AssetManager assets, string depotId, string domainId)
    {
        if (string.IsNullOrEmpty(domainId))
            return true;
        if (assets.Extracted.DomainDepots.TryGetValue(depotId, out var entry) &&
            !string.IsNullOrEmpty(entry.DomainId))
        {
            return string.Equals(entry.DomainId, domainId, StringComparison.Ordinal);
        }
        return depotId.StartsWith(domainId, StringComparison.OrdinalIgnoreCase);
    }

    private static int ResolveDomainDepotNumId(AssetManager assets, string depotId)
    {
        if (assets.StrIdNumCategories.TryGetValue("domain_depot_id", out var dict) &&
            dict.TryGetValue(depotId, out var numId))
        {
            return numId;
        }
        return 1;
    }

    private static int ResolveBuyerNumId(AssetManager assets, string buyerId)
    {
        if (string.IsNullOrEmpty(buyerId))
            return 1;
        if (assets.StrIdNumCategories.TryGetValue("domain_depot_buyer_id", out var dict) &&
            dict.TryGetValue(buyerId, out var numId))
        {
            return numId;
        }
        return int.TryParse(buyerId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 1;
    }

    private static int ResolveDeliverTargetNumId(AssetManager assets, string depotId)
    {
        if (assets.StrIdNumCategories.TryGetValue("domain_depot_deliver_target_id", out var dict) && dict.Count > 0)
        {
            var levelTag = ExtractLevelTag(depotId);
            if (!string.IsNullOrEmpty(levelTag))
            {
                var match = dict.FirstOrDefault(kv => kv.Key.Contains(levelTag, StringComparison.OrdinalIgnoreCase));
                if (match.Value > 0)
                    return match.Value;
            }
            return dict.Values.OrderBy(v => v).First();
        }
        return 1;
    }

    private static List<DomainDepotBuyerRecord> BuildBuyerCandidates(
        AssetManager assets,
        string depotId,
        int deliverNumId,
        long basePrice,
        int count)
    {
        var buyerNumIds = new List<int>();
        if (assets.StrIdNumCategories.TryGetValue("domain_depot_buyer_id", out var dict) && dict.Count > 0)
        {
            var levelTag = ExtractLevelTag(depotId);
            if (!string.IsNullOrEmpty(levelTag))
            {
                buyerNumIds.AddRange(dict
                    .Where(kv => kv.Key.Contains(levelTag, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Take(count)
                    .Select(kv => kv.Value));
            }

            if (buyerNumIds.Count < count)
            {
                foreach (var val in dict.Values.OrderBy(v => v))
                {
                    if (!buyerNumIds.Contains(val))
                        buyerNumIds.Add(val);
                    if (buyerNumIds.Count >= count)
                        break;
                }
            }
        }

        while (buyerNumIds.Count < count)
            buyerNumIds.Add(buyerNumIds.Count + 1);

        var result = new List<DomainDepotBuyerRecord>(count);
        for (var i = 0; i < count; i++)
        {
            var mult = i switch
            {
                0 => 1.0,
                1 => 1.25,
                _ => 1.5
            };
            result.Add(new DomainDepotBuyerRecord
            {
                DeliverNumId = deliverNumId,
                BuyerNumId = buyerNumIds[i],
                RewardValue = Math.Max(100L, (long)Math.Round(basePrice * mult)),
                IsCritical = i == 1,
                PriceCfgIdx = i
            });
        }
        return result;
    }

    private static DomainDepotBuyerRecord SelectBuyerOnDeliver(
        AssetManager assets,
        DomainDepotDeliverRecord deliver,
        string buyerId)
    {
        var buyerNumId = ResolveBuyerNumId(assets, buyerId);
        var matched = deliver.BuyerList.FirstOrDefault(b => b.BuyerNumId == buyerNumId)
                      ?? deliver.BuyerList.FirstOrDefault();
        if (matched is null)
        {
            matched = new DomainDepotBuyerRecord
            {
                DeliverNumId = deliver.DomainDepotNumId,
                BuyerNumId = buyerNumId,
                RewardValue = Math.Max(500L, deliver.OriginalPrice)
            };
            deliver.BuyerList.Add(matched);
        }

        deliver.SelectedBuyerId = buyerId;
        deliver.SelectedBuyerNumId = matched.BuyerNumId;
        deliver.FinalPaymentValue = Math.Max(0L, matched.RewardValue * deliver.CargoIntegrity / 100L);
        return matched;
    }

    private static string? ExtractLevelTag(string depotId)
    {
        // e.g. "domain_1_lv005_depot_1" -> "lv005"
        var parts = depotId.Split('_');
        return parts.FirstOrDefault(p => p.StartsWith("lv", StringComparison.OrdinalIgnoreCase));
    }
}
