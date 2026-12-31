using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Remaining Factory / AIC Advanced protocol handlers: hub transport routes, soil/farming,
/// blueprints, panel store, sewage treatment plant, wonder rewards, decorate unlocks, and scope options.
/// </summary>
public sealed class FactoryAdvancedHandlers
{
    private const int SoilComponentType = 40;
    private const int SoilComponentPos = 121;
    private const int SoilNodeType = 35;
    private const int ActionUnlockPanelLevel = 3000;
    private const int ActionUnlockBusLine = 5114;
    private const int ActionAddBusFreeLimit = 5122;

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ILogger<FactoryAdvancedHandlers> _logger;

    public FactoryAdvancedHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        ILogger<FactoryAdvancedHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Builders (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SCD_FACTORY_SYNC_HUB_TRANSPORT_ROUTE_MANAGER BuildTransportRouteManager(PlayerFactoryData fac)
    {
        var mgr = new SCD_FACTORY_SYNC_HUB_TRANSPORT_ROUTE_MANAGER
        {
            UpdateTs = fac.TransportUpdateTs > 0
                ? fac.TransportUpdateTs
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };

        foreach (var route in fac.TransportRoutes)
        {
            mgr.Routes.Add(new SCD_FACTORY_HUB_TRANSPORT_ROUTE
            {
                ChapterId = route.ChapterId ?? "",
                Index = route.Index,
                TargetChapterId = route.TargetChapterId ?? "",
                ItemId = route.ItemId ?? "",
                ItemNum = route.ItemNum,
                ItemNumMax = route.ItemNumMax,
                Status = route.Status,
                Progress = route.Progress,
                Lossless = route.Lossless
            });
        }

        return mgr;
    }

    public static SCD_FACTORY_SYNC_PANEL_STORE BuildPanelStoreSync(PlayerSaveData player, AssetManager assets)
    {
        var sync = new SCD_FACTORY_SYNC_PANEL_STORE();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var goodId in player.Factory.PurchasedPanelStoreGoods)
        {
            if (string.IsNullOrWhiteSpace(goodId) || !seen.Add(goodId))
                continue;
            sync.Goods.Add(new SCD_FACTORY_PANEL_STORE_GOOD
            {
                Id = goodId,
                State = 1
            });
        }
        return sync;
    }

    public static FACTORY_SOIL_MGR_SYSTEM BuildSoilMgrSystem(
        PlayerSaveData player,
        string chapterId,
        AssetManager assets)
    {
        var sys = new FACTORY_SOIL_MGR_SYSTEM
        {
            OpenAutoSoil = player.Factory.OpenAutoSoil,
            OnlySameSoil = player.Factory.OnlySameSoil
        };

        foreach (var entry in assets.Extracted.SoilMgrs.Values)
        {
            if (!string.Equals(assets.ResolveDomainForLevel(entry.SceneId), chapterId, StringComparison.Ordinal))
                continue;

            player.Factory.SoilMgrs.TryGetValue(entry.Id, out var rec);
            var depot = new FACTORY_SOIL_DEPOT();
            if (rec is not null)
            {
                foreach (var (itemNumId, count) in rec.DepotGrids)
                {
                    if (count == 0)
                        continue;
                    depot.Grids.Add(new FACTORY_SOIL_GRID
                    {
                        ItemId = itemNumId,
                        Count = count
                    });
                }
            }

            sys.SoilMgrs.Add(new FACTORY_SOIL_MGR
            {
                Id = entry.Id,
                Level = rec is not null && rec.Level > 0 ? rec.Level : 1u,
                Depot = depot
            });
        }

        return sys;
    }

    public static SCD_FACTORY_DECORATE BuildDecorateSync(PlayerFactoryData fac)
    {
        var sync = new SCD_FACTORY_DECORATE();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in fac.ObtainedDecorateIds)
        {
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                sync.AlreadyObtainedIds.Add(id);
        }

        foreach (var dec in fac.Decorates.Values)
        {
            if (string.IsNullOrWhiteSpace(dec.Id))
                continue;
            sync.Decorates.Add(new SCD_FACTORY_DECORATE_DATA
            {
                Id = dec.Id,
                GotCnt = dec.GotCnt,
                PlacedCnt = dec.PlacedCnt
            });
        }

        return sync;
    }

    public static SCD_WONDER_MGR? BuildWonderSync(PlayerSaveData player)
    {
        var w = player.Factory.Wonder;
        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);
        if (isStory &&
            w.Stage == 0 &&
            w.CurExp == 0 &&
            w.ClaimedRewards == 0 &&
            w.SubmitTimes == 0 &&
            w.Inventory.Count == 0 &&
            w.RepeatedRewardCnt.Count == 0)
        {
            return null;
        }

        return BuildWonderProto(w);
    }

    public static void ApplyProgressStatusExtras(
        SCD_FACTORY_SYNC_PROGRESS_STATUS status,
        PlayerSaveData player,
        AssetManager assets)
    {
        foreach (var (plantId, level) in player.Factory.SewageTreatPlantLevels)
        {
            if (string.IsNullOrWhiteSpace(plantId))
                continue;
            status.SewageTreatPlant[plantId] = new SCD_FACTORY_SEWAGE_TREAT_PLANT
            {
                Level = level
            };
        }

        var wonder = BuildWonderSync(player);
        if (wonder is not null)
            status.WonderMgr = wonder;

        foreach (var (levelId, panels) in player.Factory.BusFreeLimits)
        {
            if (string.IsNullOrWhiteSpace(levelId) || panels.Count == 0)
                continue;
            var limitMsg = new SCD_FACTORY_PANEL_BUS_FREE_LIMIT();
            foreach (var (panelIndex, rec) in panels)
            {
                limitMsg.BusFreePanelLimit[panelIndex] = new SCD_FACTORY_BUS_FREE_CNT_LIMIT
                {
                    BusStartLimit = rec.BusStartLimit,
                    BusFreeLimit = rec.BusFreeLimit
                };
            }
            status.BusFreeLimit[levelId] = limitMsg;
        }
    }

    public static SC_FACTORY_SYNC_BLUE_PRINT_MGR BuildBluePrintMgrSync(PlayerSaveData player)
    {
        var fac = player.Factory;
        var sync = new SC_FACTORY_SYNC_BLUE_PRINT_MGR
        {
            FacBpPubStatus = new SCD_FACTORY_BP_PUBLIC_STATUS
            {
                ForbidShare = fac.ForbidShare,
                ForbidFetch = fac.ForbidFetch
            }
        };

        foreach (var rec in fac.Blueprints)
        {
            var data = DeserializeBlueprint(rec, player);
            if (rec.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstGift)
            {
                var gift = new SCD_FACTORY_GIFT_BLUE_PRINT_DATA
                {
                    GiftBpParam = data.BpParam?.Clone(),
                    UseCount = rec.UseCount,
                    FetchTime = rec.FetchTime,
                    IsNew = rec.IsNew
                };
                sync.GiftBluePrint.Add(gift);
                if (sync.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
                    sync.GiftBluePrint.RemoveAt(sync.GiftBluePrint.Count - 1);
            }
            else
            {
                sync.BluePrintInfo.Add(data);
                if (sync.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
                    sync.BluePrintInfo.RemoveAt(sync.BluePrintInfo.Count - 1);
            }
        }

        return sync;
    }

    public static SC_FACTORY_SCOPE_OPTION_SYNC BuildScopeOptionSync(PlayerFactoryData fac) =>
        new()
        {
            Options =
            {
                new CSD_FACTORY_SCOPE_OPTION
                {
                    DisableBackPowerAutoStartup = fac.DisableBackPowerAutoStartup
                }
            }
        };

    public static void AttachSoilComponentIfNeeded(SCD_FAC_NODE nodeProto, FactoryNodeRecord node)
    {
        if ((node.SoilState is not null || node.NodeType == SoilNodeType) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Soil))
        {
            var comId = AllocateSoilComponentId(nodeProto, node);
            if (!nodeProto.ComponentPos.ContainsKey(SoilComponentPos))
                nodeProto.ComponentPos[SoilComponentPos] = comId;

            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = comId,
                ComponentType = SoilComponentType,
                Soil = BuildSoilComponent(node.SoilState ?? new FactorySoilNodeState())
            });
        }

        FactoryHandlers.AttachExtraNodeComponents(nodeProto, node);
    }

    public static FactoryDynamicParameterRecord FromProtoDynamicParameter(DYNAMIC_PARAMETER proto) =>
        new()
        {
            ValueType = proto.ValueType,
            RealType = proto.RealType,
            BoolValues = proto.ValueBoolList.Count > 0 ? [.. proto.ValueBoolList] : null,
            IntValues = proto.ValueIntList.Count > 0 ? [.. proto.ValueIntList] : null,
            FloatValues = proto.ValueFloatList.Count > 0 ? [.. proto.ValueFloatList] : null,
            StringValues = proto.ValueStringList.Count > 0 ? [.. proto.ValueStringList] : null
        };

    public static DYNAMIC_PARAMETER ToProtoDynamicParameter(FactoryDynamicParameterRecord rec)
    {
        var proto = new DYNAMIC_PARAMETER
        {
            ValueType = rec.ValueType,
            RealType = rec.RealType
        };
        if (rec.BoolValues is { Count: > 0 })
            proto.ValueBoolList.AddRange(rec.BoolValues);
        if (rec.IntValues is { Count: > 0 })
            proto.ValueIntList.AddRange(rec.IntValues);
        if (rec.FloatValues is { Count: > 0 })
            proto.ValueFloatList.AddRange(rec.FloatValues);
        if (rec.StringValues is { Count: > 0 })
            proto.ValueStringList.AddRange(rec.StringValues);
        return proto;
    }

    public static FactoryInteractiveParamState? CaptureInteractiveParam(CSD_FACTORY_INTERACTIVE_PARAM? param)
    {
        if (param is null)
            return null;

        Dictionary<int, FactoryDynamicParameterRecord>? props = null;
        if (param.Properties.Count > 0)
        {
            props = new Dictionary<int, FactoryDynamicParameterRecord>(param.Properties.Count);
            foreach (var (key, val) in param.Properties)
            {
                if (val is not null)
                    props[key] = FromProtoDynamicParameter(val);
            }
        }

        return new FactoryInteractiveParamState
        {
            Position = param.Position is not null
                ? [param.Position.X, param.Position.Y, param.Position.Z]
                : null,
            Rotation = param.Rotation is not null
                ? [param.Rotation.X, param.Rotation.Y, param.Rotation.Z]
                : null,
            Properties = props
        };
    }

    public static SCENE_INTERACTIVE? TryBuildFactoryWrapperSceneInteractive(
        PlayerSaveData player,
        string? chapterId,
        FactoryNodeRecord node,
        AssetManager assets)
    {
        if (!assets.TryResolveFactoryInteractiveTemplate(node.TemplateId, out var wrapper))
            return null;

        _ = DefaultPlayerFactory.EnsureFactoryNodeInteractiveIdentity(
            player.Factory,
            chapterId,
            node,
            assets,
            activeSceneNumId: player.Scene.LevelId);

        var objectId = node.InteractiveObjectId;
        var sceneId = node.InteractiveSceneId > 0
            ? node.InteractiveSceneId
            : assets.ResolveSceneNumIdForFactoryNode(
                chapterId,
                node.MapId,
                node.PosX,
                node.PosY,
                node.PosZ,
                node.InstKey,
                player.Scene.LevelId);

        var (fbX, fbY, fbZ, fbRx, fbRy, fbRz) = assets.ComputeFallbackWorldTransformForFactoryNode(
            node.TemplateId,
            node.NodeType,
            node.PosX,
            node.PosY,
            node.PosZ,
            node.DirX,
            node.DirY,
            node.DirZ);

        var posArr = node.InteractiveParam?.Position;
        var rotArr = node.InteractiveParam?.Rotation;
        var worldPos = posArr is { Length: >= 3 }
            ? new VECTOR { X = posArr[0], Y = posArr[1], Z = posArr[2] }
            : new VECTOR { X = fbX, Y = fbY, Z = fbZ };
        var worldRot = rotArr is { Length: >= 3 }
            ? new VECTOR { X = rotArr[0], Y = rotArr[1], Z = rotArr[2] }
            : new VECTOR { X = fbRx, Y = fbRy, Z = fbRz };

        var meta = 0;
        var pois = player.WorldPois;
        var objKey = $"{sceneId}:{objectId}";
        if (pois?.InteractiveMetas is { Count: > 0 } metas &&
            metas.TryGetValue(objKey, out var rawMeta) &&
            int.TryParse(rawMeta, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMeta))
        {
            meta = parsedMeta;
        }

        var clientMeta = pois?.InteractiveClientMetas is { Count: > 0 } clientMetas &&
                         clientMetas.TryGetValue(objectId, out var cm)
            ? cm
            : 0;

        var interactive = new SCENE_INTERACTIVE
        {
            CommonInfo = new SCENE_OBJECT_COMMON_INFO
            {
                Id = objectId,
                Type = (int)MOVE_OBJECT_TYPE.Interactive,
                Templateid = wrapper.InteractiveTemplateId,
                Position = worldPos,
                Rotation = worldRot,
                SceneNumId = sceneId,
                Hp = 100.0
            },
            OriginId = objectId,
            BondId = 0,
            Meta = meta,
            ClientMeta = clientMeta
        };

        if (node.InteractiveParam?.Properties is { Count: > 0 } savedProps)
        {
            foreach (var (k, v) in savedProps)
            {
                if (v is not null)
                    interactive.Properties[k] = ToProtoDynamicParameter(v);
            }
        }

        if (wrapper.FactoryInstIdPropertyKey > 0)
        {
            interactive.Properties[wrapper.FactoryInstIdPropertyKey] = new DYNAMIC_PARAMETER
            {
                ValueType = 0,
                RealType = 17,
                ValueIntList = { (long)node.NodeId }
            };
        }

        return interactive;
    }

    public static List<int[]> SanitizeConveyorPointArrays(IEnumerable<int[]>? points)
    {
        if (points is null)
            return [];

        var coords = new List<(int X, int Y, int Z)>();
        foreach (var pt in points)
        {
            if (pt is not { Length: >= 3 })
                continue;
            var cur = (pt[0], pt[1], pt[2]);
            if (coords.Count == 0 || coords[^1] != cur)
                coords.Add(cur);
        }

        SanitizeConveyorReversalsInPlace(coords);

        var result = new List<int[]>(coords.Count);
        foreach (var (x, y, z) in coords)
            result.Add([x, y, z]);
        return result;
    }

    public static List<SCD_VEC3_INT> SanitizeConveyorVec3Points(IEnumerable<SCD_VEC3_INT>? points)
    {
        if (points is null)
            return [];

        var coords = new List<(int X, int Y, int Z)>();
        foreach (var pt in points)
        {
            if (pt is null)
                continue;
            var cur = (pt.X, pt.Y, pt.Z);
            if (coords.Count == 0 || coords[^1] != cur)
                coords.Add(cur);
        }

        SanitizeConveyorReversalsInPlace(coords);

        var result = new List<SCD_VEC3_INT>(coords.Count);
        foreach (var (x, y, z) in coords)
        {
            result.Add(new SCD_VEC3_INT
            {
                X = x,
                Y = y,
                Z = z
            });
        }
        return result;
    }

    private static void SanitizeConveyorReversalsInPlace(List<(int X, int Y, int Z)> coords)
    {
        if (coords.Count < 3)
            return;

        while (coords.Count >= 3)
        {
            var removed = false;
            for (var i = 0; i <= coords.Count - 3; i++)
            {
                var a = coords[i];
                var b = coords[i + 1];
                var c = coords[i + 2];

                long v1x = (long)b.X - a.X;
                long v1y = (long)b.Y - a.Y;
                long v1z = (long)b.Z - a.Z;
                long v2x = (long)c.X - b.X;
                long v2y = (long)c.Y - b.Y;
                long v2z = (long)c.Z - b.Z;

                if ((v1x == 0 && v1y == 0 && v1z == 0) ||
                    (v2x == 0 && v2y == 0 && v2z == 0))
                {
                    continue;
                }

                long cx = v1y * v2z - v1z * v2y;
                long cy = v1z * v2x - v1x * v2z;
                long cz = v1x * v2y - v1y * v2x;
                long dot = v1x * v2x + v1y * v2y + v1z * v2z;

                if (cx == 0 && cy == 0 && cz == 0 && dot < 0)
                {
                    if (a == c && coords.Count == 3)
                    {
                        // Preserve >= 2 distinct endpoints for e.g. [P0, P1, P0] -> [P0, P1].
                        coords.RemoveAt(i + 2);
                    }
                    else
                    {
                        coords.RemoveAt(i + 1);
                        if (i + 1 < coords.Count && coords[i] == coords[i + 1])
                            coords.RemoveAt(i + 1);
                    }

                    removed = true;
                    break;
                }
            }

            if (!removed)
                break;
        }
    }

    private static void SanitizeBlueprintConveyorPoints(CSD_FACTORY_BLUE_PRINT_DATA? data)
    {
        if (data is null)
            return;

        foreach (var bpNode in data.Nodes)
        {
            if (bpNode?.Transform is { Points.Count: > 1 } transform)
            {
                var sanitized = SanitizeConveyorVec3Points(transform.Points);
                transform.Points.Clear();
                transform.Points.AddRange(sanitized);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Hub Transport Routes (3)
    // -------------------------------------------------------------------------

    public async Task OnHubTransportRouteSetAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_HUB_TRANSPORT_ROUTE_SET req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var route = fac.TransportRoutes.FirstOrDefault(r =>
            string.Equals(r.ChapterId, chapterId, StringComparison.Ordinal) && r.Index == req.Index);

        if (route is null)
        {
            route = new FactoryTransportRouteRecord
            {
                ChapterId = chapterId,
                Index = req.Index
            };
            fac.TransportRoutes.Add(route);
        }

        route.TargetChapterId = req.TargetChapterId ?? "";
        route.ItemId = req.ItemId ?? "";
        route.ItemNumMax = req.ItemNumMax;
        route.Lossless = req.Lossless;
        route.Status = string.IsNullOrEmpty(route.ItemId) ? 0 : 1;
        fac.TransportUpdateTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY
        {
            TransportRouteModified = BuildTransportRouteManager(fac)
        }, ct);
    }

    public async Task OnHubTransportRouteResetAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_HUB_TRANSPORT_ROUTE_RESET req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var route = fac.TransportRoutes.FirstOrDefault(r =>
            string.Equals(r.ChapterId, chapterId, StringComparison.Ordinal) && r.Index == req.Index);

        if (route is not null)
        {
            route.TargetChapterId = "";
            route.ItemId = "";
            route.ItemNum = 0;
            route.ItemNumMax = 0;
            route.Status = 0;
            route.Progress = 0;
            route.Lossless = false;
        }

        fac.TransportUpdateTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY
        {
            TransportRouteModified = BuildTransportRouteManager(fac)
        }, ct);
    }

    public async Task OnHubTransportRouteRestartAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_HUB_TRANSPORT_ROUTE_RESTART req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var route = fac.TransportRoutes.FirstOrDefault(r =>
            string.Equals(r.ChapterId, chapterId, StringComparison.Ordinal) && r.Index == req.Index);

        if (route is not null)
        {
            route.Status = 1;
            route.Progress = 0;
        }

        fac.TransportUpdateTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY
        {
            TransportRouteModified = BuildTransportRouteManager(fac)
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Soil / Farming (7)
    // -------------------------------------------------------------------------

    public async Task OnSoilFertilizeAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_FERTILIZE req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);
        var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == req.NodeId);

        if (node is not null)
        {
            var soil = node.SoilState ??= new FactorySoilNodeState();
            if (!string.IsNullOrWhiteSpace(req.ItemId) &&
                ctx.Assets.ItemStrToNum.TryGetValue(req.ItemId, out var itemNumId) &&
                itemNumId > 0)
            {
                soil.UsedFertilizerItemIds.Add(itemNumId);
            }
            if (soil.IncreasedType == 0)
                soil.IncreasedType = 1;

            await ctx.SaveAsync(ct);
            await PushSoilComponentDeltaAsync(ctx, chapterId, node, soil, ct);
        }

        await ctx.SendAsync(new SC_FACTORY_SOIL_FERTILIZE
        {
            ScopeName = req.ScopeName,
            ChapterId = chapterId,
            NodeId = req.NodeId,
            ItemId = req.ItemId ?? "",
            Result = true
        }, ct);
    }

    public async Task OnSoilReclaimAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_RECLAIM req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);
        var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == req.NodeId);

        if (node is not null)
        {
            var soil = node.SoilState ??= new FactorySoilNodeState();
            soil.StepCursor = 1;
            soil.WaterGot = 0;
            soil.InGrowTms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            soil.GrowMs = 0;
            soil.SoilExtraStatus = 0;
            soil.UsedFertilizerItemIds.Clear();
            soil.HarvestItems.Clear();

            await ctx.SaveAsync(ct);
            await PushSoilComponentDeltaAsync(ctx, chapterId, node, soil, ct);
        }

        await ctx.SendAsync(new SC_FACTORY_SOIL_RECLAIM
        {
            ScopeName = req.ScopeName,
            ChapterId = chapterId,
            NodeId = req.NodeId,
            Result = true
        }, ct);
    }

    public async Task OnSoilWaterAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_WATER req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);
        var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == req.NodeId);

        if (node is not null)
        {
            var soil = node.SoilState ??= new FactorySoilNodeState();
            soil.WaterGot++;
            soil.StepCursor = Math.Max(soil.StepCursor, 2);
            soil.GrowMs = Math.Max(soil.GrowMs, 1000);

            await ctx.SaveAsync(ct);
            await PushSoilComponentDeltaAsync(ctx, chapterId, node, soil, ct);
        }

        await ctx.SendAsync(new SC_FACTORY_SOIL_WATER
        {
            ScopeName = req.ScopeName,
            ChapterId = chapterId,
            NodeId = req.NodeId,
            Result = true
        }, ct);
    }

    public async Task OnSoilHarvestAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_HARVEST req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);
        var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == req.NodeId);

        if (node is not null)
        {
            var soil = node.SoilState ??= new FactorySoilNodeState();
            if (soil.HarvestItems.Count > 0)
            {
                foreach (var (itemId, count) in soil.HarvestItems.ToList())
                {
                    if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);
                }
            }

            soil.HarvestItems.Clear();
            soil.RipenCount++;
            soil.StepCursor = 0;
            soil.WaterGot = 0;
            soil.UsedFertilizerItemIds.Clear();

            await ctx.SaveAsync(ct);
            await PushSoilComponentDeltaAsync(ctx, chapterId, node, soil, ct);
        }

        await ctx.SendAsync(new SC_FACTORY_SOIL_HARVEST
        {
            ScopeName = req.ScopeName,
            ChapterId = chapterId,
            NodeId = req.NodeId,
            Result = true
        }, ct);
    }

    public async Task OnSoilSetAiOptionAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_SET_AI_OPTION req,
        CancellationToken ct)
    {
        ctx.Player.Factory.OpenAutoSoil = req.OpenAutoSoil;
        ctx.Player.Factory.OnlySameSoil = req.OnlySameSoil;

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_SOIL_SET_AI_OPTION
        {
            OpenAutoSoil = req.OpenAutoSoil,
            OnlySameSoil = req.OnlySameSoil
        }, ct);
    }

    public async Task OnSoilMgrLevelUpAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_MGR_LEVEL_UP req,
        CancellationToken ct)
    {
        var mgrId = req.Id ?? "";
        if (!ctx.Assets.Extracted.SoilMgrs.TryGetValue(mgrId, out var mgrEntry))
        {
            _logger.LogWarning("UID {Uid}: unknown SoilMgr '{Id}' for level up.", ctx.Uid, mgrId);
            await SendErrorCodeAsync(ctx, CODE.ErrFactoryOpInvalid, $"Unknown soil manager: {mgrId}", ct);
            return;
        }

        if (!ctx.Player.Factory.SoilMgrs.TryGetValue(mgrEntry.Id, out var rec))
        {
            rec = new FactorySoilMgrRecord { Id = mgrEntry.Id, Level = 1u };
            ctx.Player.Factory.SoilMgrs[mgrEntry.Id] = rec;
        }

        var curLv = rec.Level > 0 ? rec.Level : 1u;
        var maxLv = mgrEntry.LevelList is { Count: > 0 }
            ? (uint)mgrEntry.LevelList.Max(l => l.Level)
            : curLv;

        if (curLv >= maxLv)
        {
            await ctx.SendAsync(new SC_FACTORY_SOIL_MGR_LEVEL_UP
            {
                Id = mgrEntry.Id,
                Level = (int)curLv
            }, ct);
            return;
        }

        var costEntry = mgrEntry.LevelList?.FirstOrDefault(l => l.Level == (int)curLv);
        var cost = costEntry?.LevelUpCost ?? 0;
        if (cost > 0 && !_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
        {
            var moneyId = string.IsNullOrWhiteSpace(mgrEntry.LevelUpMoney)
                ? "item_domain_jinlong_coupon"
                : mgrEntry.LevelUpMoney;
            var isWallet = InventoryService.IsWalletCurrency(moneyId, ctx.Assets);
            var paid = isWallet
                ? await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, moneyId, cost, ct)
                : await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, moneyId, cost, ct: ct);

            if (!paid)
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient {Currency} ({Cost}) to level up SoilMgr '{Id}' from Lv{Lv}.",
                    ctx.Uid, moneyId, cost, mgrEntry.Id, curLv);
                await SendErrorCodeAsync(
                    ctx,
                    isWallet ? CODE.ErrMoneyNotEnough : CODE.ErrItemBagItemNotEnough,
                    $"Not enough {moneyId} to upgrade {mgrEntry.Id}.",
                    ct);
                return;
            }
        }

        rec.Level = curLv + 1u;
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_SOIL_MGR_LEVEL_UP
        {
            Id = mgrEntry.Id,
            Level = (int)rec.Level
        }, ct);
    }

    public async Task OnSoilTransportDepotToFactoryAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SOIL_TRANSPORT_DEPOT_TO_FACTORY req,
        CancellationToken ct)
    {
        var mgrId = req.Id ?? "";
        var chapterId = ctx.Assets.Extracted.SoilMgrs.TryGetValue(mgrId, out var mgrEntry) &&
                        !string.IsNullOrWhiteSpace(mgrEntry.SceneId)
            ? ctx.Assets.ResolveDomainForLevel(mgrEntry.SceneId)
            : ResolveChapterId(ctx.Player, null);

        if (ctx.Player.Factory.SoilMgrs.TryGetValue(mgrId, out var rec) && rec.DepotGrids.Count > 0)
        {
            foreach (var (itemNumId, count) in rec.DepotGrids.ToList())
            {
                if (count == 0)
                    continue;
                if (ctx.Assets.ItemNumToStr.TryGetValue(itemNumId, out var itemStrId) &&
                    !string.IsNullOrWhiteSpace(itemStrId))
                {
                    await _inventory.AddFactoryDepotItemAsync(
                        ctx.Player,
                        ctx,
                        chapterId,
                        itemStrId,
                        (int)Math.Min(count, int.MaxValue),
                        ct);
                }
            }

            rec.DepotGrids.Clear();
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_FACTORY_SOIL_MGR_DEPOT_MODIFY
        {
            Id = mgrId,
            ClearFlag = true
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Blueprints (11)
    // -------------------------------------------------------------------------

    public async Task OnSaveBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SAVE_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var uid = AllocateBlueprintUid(fac);
        var nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var data = req.BluePrintData?.Clone() ?? new CSD_FACTORY_BLUE_PRINT_DATA();
        data.BpParam = new CSD_FACTORY_BLUE_PRINT_PARAM
        {
            SourceType = FACTORY_BP_SOURCE_TYPE.FbstMine,
            MyBpUid = uid
        };
        data.ReviewStatus = FACTORY_BP_REVIEW_STATUS.Approved;
        if (data.CreatorRoleId == 0)
            data.CreatorRoleId = ctx.Player.Base.RoleId;
        if (string.IsNullOrEmpty(data.CreatorUserId))
            data.CreatorUserId = ctx.Uid;
        if (data.FetchTime == 0)
            data.FetchTime = nowTs;

        SanitizeBlueprintConveyorPoints(data);

        var rawBytes = data.ToByteArray();
        if (rawBytes.Length > 50_000)
        {
            _logger.LogWarning("UID {Uid}: rejecting oversized blueprint ({Bytes} bytes).", ctx.Uid, rawBytes.Length);
            await ctx.SendAsync(new SC_FACTORY_SAVE_BLUE_PRINT { Index = req.Index ?? "" }, ct);
            return;
        }

        var rec = new FactoryBlueprintRecord
        {
            BpUid = uid,
            SourceType = (int)FACTORY_BP_SOURCE_TYPE.FbstMine,
            Name = data.Name ?? "",
            Desc = data.Desc ?? "",
            ReviewStatus = (int)FACTORY_BP_REVIEW_STATUS.Approved,
            UseCount = data.UseCount,
            IsNew = data.IsNew,
            FetchTime = data.FetchTime,
            RawProtoBase64 = Convert.ToBase64String(rawBytes)
        };
        fac.Blueprints.Add(rec);

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_SYNC_BLUE_PRINT_DATA
        {
            BluePrintData = data
        }, ct);
        await ctx.SendAsync(new SC_FACTORY_SAVE_BLUE_PRINT
        {
            Index = req.Index ?? ""
        }, ct);
    }

    public async Task OnModifyBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_MODIFY_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var rec = FindBlueprint(fac, req.BpParam);

        if (rec is not null)
        {
            var data = DeserializeBlueprint(rec, ctx.Player);
            foreach (var mod in req.ModifyData)
            {
                switch (mod.ModifyType)
                {
                    case FACTORY_BP_MODIFY_TYPE.FbmtName:
                        if (mod.HasModifyName)
                        {
                            data.Name = mod.ModifyName;
                            rec.Name = mod.ModifyName;
                        }
                        break;

                    case FACTORY_BP_MODIFY_TYPE.FbmtDesc:
                        if (mod.HasModifyDesc)
                        {
                            data.Desc = mod.ModifyDesc;
                            rec.Desc = mod.ModifyDesc;
                        }
                        break;

                    case FACTORY_BP_MODIFY_TYPE.FbmtIcon:
                        if (mod.ModifyBpIcon is not null)
                            data.BpIcon = mod.ModifyBpIcon.Clone();
                        break;

                    case FACTORY_BP_MODIFY_TYPE.FbmtProdIcon:
                        if (mod.NodesProdIcon is not null)
                        {
                            var pairCount = Math.Min(
                                mod.NodesProdIcon.NodeId.Count,
                                mod.NodesProdIcon.ProdIcon.Count);
                            var iconByNodeId = new Dictionary<int, string>(pairCount);
                            for (var i = 0; i < pairCount; i++)
                                iconByNodeId[mod.NodesProdIcon.NodeId[i]] = mod.NodesProdIcon.ProdIcon[i] ?? "";

                            foreach (var node in data.Nodes)
                            {
                                if (iconByNodeId.TryGetValue(node.NodeId, out var prodIcon))
                                    node.ProductIcon = prodIcon;
                            }
                        }
                        break;

                    case FACTORY_BP_MODIFY_TYPE.FbmtBpTags:
                        if (mod.ModifyTags is not null)
                        {
                            data.BpTags.Clear();
                            data.BpTags.AddRange(mod.ModifyTags.Tags);
                        }
                        break;

                    case FACTORY_BP_MODIFY_TYPE.FbmtBpFormulaid:
                        if (mod.NewFormulaIds is not null)
                        {
                            data.FormulaIds.Clear();
                            data.FormulaIds.AddRange(mod.NewFormulaIds.FormulaIds);
                        }
                        break;
                }
            }

            SaveBlueprintRaw(rec, data);
            await ctx.SaveAsync(ct);
        }

        var resp = new SC_FACTORY_MODIFY_BLUE_PRINT
        {
            Index = req.Index ?? "",
            BpParam = req.BpParam?.Clone()
        };
        resp.ModifyData.AddRange(req.ModifyData);
        await ctx.SendAsync(resp, ct);
    }

    public async Task OnDelBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_DEL_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var changed = false;

        foreach (var param in req.BpParam)
        {
            var rec = FindBlueprint(fac, param);
            if (rec is null)
                continue;

            fac.Blueprints.Remove(rec);
            if (!string.IsNullOrEmpty(rec.ShareCode))
                fac.ShareCodeToBpUid.Remove(rec.ShareCode);

            foreach (var code in fac.ShareCodeToBpUid
                         .Where(kv => kv.Value == rec.BpUid)
                         .Select(kv => kv.Key)
                         .ToList())
            {
                fac.ShareCodeToBpUid.Remove(code);
            }

            changed = true;
        }

        if (changed)
            await ctx.SaveAsync(ct);

        var resp = new SC_FACTORY_DEL_BLUE_PRINT
        {
            Index = req.Index ?? ""
        };
        resp.BpParam.AddRange(req.BpParam);
        await ctx.SendAsync(resp, ct);
    }

    public async Task OnUseBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_USE_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var rec = FindBlueprint(fac, req.BpParam);
        var useCount = 0;

        if (rec is not null)
        {
            rec.UseCount++;
            useCount = rec.UseCount;
            var data = DeserializeBlueprint(rec, ctx.Player);
            data.UseCount = rec.UseCount;
            SaveBlueprintRaw(rec, data);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_FACTORY_USE_BLUE_PRINT
        {
            Index = req.Index ?? "",
            BpParam = req.BpParam?.Clone(),
            UseCount = useCount
        }, ct);
    }

    public async Task OnReviewBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_REVIEW_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var rec = FindBlueprint(fac, req.BpParam);

        if (rec is not null)
        {
            rec.ReviewStatus = (int)FACTORY_BP_REVIEW_STATUS.Approved;
            var data = DeserializeBlueprint(rec, ctx.Player);
            data.ReviewStatus = FACTORY_BP_REVIEW_STATUS.Approved;
            SaveBlueprintRaw(rec, data);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_FACTORY_REVIEW_BLUE_PRINT
        {
            Index = req.Index ?? "",
            BpParam = req.BpParam?.Clone(),
            Status = FACTORY_BP_REVIEW_STATUS.Approved
        }, ct);
    }

    public async Task OnShareBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SHARE_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var rec = FindBlueprint(fac, req.BpParam);
        var shareCode = "";

        if (rec is not null)
        {
            shareCode = string.IsNullOrEmpty(rec.ShareCode)
                ? $"EFBP-{ctx.Player.Base.RoleId}-{rec.BpUid}"
                : rec.ShareCode;
            rec.ShareCode = shareCode;
            fac.ShareCodeToBpUid[shareCode] = rec.BpUid;
            await ctx.Store.RegisterShareCodeAsync(
                shareCode,
                new SharedBlueprintIndexEntry(
                    ctx.Uid,
                    ctx.Player.Base.RoleId,
                    rec.BpUid,
                    rec.Name ?? "",
                    rec.Desc ?? "",
                    rec.RawProtoBase64 ?? ""),
                ct);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_FACTORY_SHARE_BLUE_PRINT
        {
            Index = req.Index ?? "",
            ShareCode = shareCode
        }, ct);
    }

    public async Task OnQuerySharedBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_QUERY_SHARED_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        CSD_FACTORY_BLUE_PRINT_DATA? data = null;

        if (!string.IsNullOrWhiteSpace(req.ShareCode))
        {
            var shared = await ctx.Store.ResolveShareCodeAsync(req.ShareCode, ct);
            if (shared is not null)
            {
                var synthetic = new FactoryBlueprintRecord
                {
                    BpUid = shared.BpUid,
                    SourceType = (int)FACTORY_BP_SOURCE_TYPE.FbstMine,
                    Name = shared.Name,
                    Desc = shared.Desc,
                    ReviewStatus = (int)FACTORY_BP_REVIEW_STATUS.Approved,
                    RawProtoBase64 = shared.RawProtoBase64
                };
                data = DeserializeBlueprint(synthetic, ctx.Player);
            }
            else if (fac.ShareCodeToBpUid.TryGetValue(req.ShareCode, out var bpUid))
            {
                var rec = fac.Blueprints.FirstOrDefault(b => b.BpUid == bpUid);
                if (rec is not null)
                    data = DeserializeBlueprint(rec, ctx.Player);
            }
        }

        await ctx.SendAsync(new SC_FACTORY_QUERY_SHARED_BLUE_PRINT
        {
            Index = req.Index ?? "",
            BluePrintData = data
        }, ct);
    }

    public async Task OnFetchGiftBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_FETCH_GIFT_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;

        if (!string.IsNullOrWhiteSpace(req.ShareCode))
        {
            FactoryBlueprintRecord? src = null;
            var shared = await ctx.Store.ResolveShareCodeAsync(req.ShareCode, ct);
            if (shared is not null)
            {
                src = new FactoryBlueprintRecord
                {
                    BpUid = shared.BpUid,
                    SourceType = (int)FACTORY_BP_SOURCE_TYPE.FbstMine,
                    Name = shared.Name,
                    Desc = shared.Desc,
                    ReviewStatus = (int)FACTORY_BP_REVIEW_STATUS.Approved,
                    RawProtoBase64 = shared.RawProtoBase64
                };
            }
            else if (fac.ShareCodeToBpUid.TryGetValue(req.ShareCode, out var srcUid))
            {
                src = fac.Blueprints.FirstOrDefault(b => b.BpUid == srcUid);
            }

            if (src is not null)
            {
                var uid = AllocateBlueprintUid(fac);
                var nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var giftKey = new CSD_FACTORY_GIFT_BLUE_PRINT
                {
                    BpUid = uid,
                    TargetRoleId = ctx.Player.Base.RoleId,
                    ShareIdx = 0
                };

                var cloned = DeserializeBlueprint(src, ctx.Player);
                cloned.BpParam = new CSD_FACTORY_BLUE_PRINT_PARAM
                {
                    SourceType = FACTORY_BP_SOURCE_TYPE.FbstGift,
                    GiftBpKey = giftKey
                };
                cloned.ReviewStatus = FACTORY_BP_REVIEW_STATUS.Approved;
                cloned.UseCount = 0;
                cloned.IsNew = true;
                cloned.FetchTime = nowTs;

                var giftRec = new FactoryBlueprintRecord
                {
                    BpUid = uid,
                    SourceType = (int)FACTORY_BP_SOURCE_TYPE.FbstGift,
                    Key = FormatGiftKey(giftKey),
                    Name = cloned.Name ?? "",
                    Desc = cloned.Desc ?? "",
                    ReviewStatus = (int)FACTORY_BP_REVIEW_STATUS.Approved,
                    UseCount = 0,
                    IsNew = true,
                    FetchTime = nowTs,
                    RawProtoBase64 = Convert.ToBase64String(cloned.ToByteArray())
                };
                fac.Blueprints.Add(giftRec);

                await ctx.SaveAsync(ct);
                await ctx.SendAsync(new SC_FACTORY_SYNC_BLUE_PRINT_DATA
                {
                    BluePrintData = cloned
                }, ct);
            }
        }

        await ctx.SendAsync(new SC_FACTORY_FETCH_GIFT_BLUE_PRINT
        {
            Index = req.Index ?? ""
        }, ct);
    }

    public async Task OnReportBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_REPORT_BLUE_PRINT req,
        CancellationToken ct)
    {
        _logger.LogInformation(
            "UID {Uid} reported blueprint (source={Source}, myBpUid={MyUid}): reasons=[{Reasons}], content='{Content}'.",
            ctx.Uid,
            req.BpParam?.SourceType,
            req.BpParam?.HasMyBpUid == true ? req.BpParam.MyBpUid : 0UL,
            string.Join(",", req.Reason),
            req.Content ?? "");

        await ctx.SendAsync(new SC_FACTORY_REPORT_BLUE_PRINT
        {
            Index = req.Index ?? ""
        }, ct);
    }

    public async Task OnQueryGiftBluePrintAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_QUERY_GIFT_BLUE_PRINT req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var resp = new SC_FACTORY_QUERY_GIFT_BLUE_PRINT
        {
            Index = req.Index ?? ""
        };

        foreach (var param in req.BpParams)
        {
            var rec = FindBlueprint(fac, param);
            if (rec is not null)
                resp.BluePrintData.Add(DeserializeBlueprint(rec, ctx.Player));
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnSetBluePrintFlagAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SET_BLUE_PRINT_FLAG req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var resp = new SC_FACTORY_SET_BLUE_PRINT_FLAG
        {
            Index = req.Index ?? ""
        };
        var changed = false;

        foreach (var entry in req.SetBpFlag)
        {
            var rec = FindBlueprint(fac, entry.BpParam);
            if (rec is null)
                continue;

            rec.IsNew = entry.IsNew;
            var data = DeserializeBlueprint(rec, ctx.Player);
            data.IsNew = entry.IsNew;
            SaveBlueprintRaw(rec, data);
            resp.SuccessSet.Add(entry.Clone());
            changed = true;
        }

        if (changed)
            await ctx.SaveAsync(ct);

        await ctx.SendAsync(resp, ct);
    }

    // -------------------------------------------------------------------------
    // Store / Sewage / Wonder / Decorate / Scope (5)
    // -------------------------------------------------------------------------

    public async Task OnPanelStoreBuyAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_PANEL_STORE_BUY req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var goodId = req.Id ?? "";
        if (!ctx.Assets.Extracted.FactoryPanelStores.TryGetValue(goodId, out var good))
        {
            _logger.LogWarning("UID {Uid}: unknown panel store good '{Id}'.", ctx.Uid, goodId);
            await SendErrorCodeAsync(ctx, CODE.ErrFactoryOpInvalid, $"Unknown panel store good: {goodId}", ct);
            return;
        }

        if (fac.PurchasedPanelStoreGoods.Contains(good.Id))
        {
            var healedUpdates = new List<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var healedChanged = false;
            var healNowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (good.Actions is { Count: > 0 } && good.ActionParamsList is { Count: > 0 })
            {
                var healCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
                for (var i = 0; i < healCount; i++)
                {
                    if (good.Actions[i] != ActionUnlockBusLine)
                        continue;
                    var ap = good.ActionParamsList[i]?.ActionParams;
                    if (ap is { Count: >= 2 })
                    {
                        healedChanged |= TryUnlockAndMaterializeBusLine(
                            fac,
                            ap[0],
                            ap[1],
                            ctx.Assets,
                            healNowMs,
                            healedUpdates,
                            alwaysEmitProto: false);
                    }
                }
            }

            if (healedChanged)
            {
                await ctx.SaveAsync(ct);
                foreach (var mod in healedUpdates)
                    await ctx.SendAsync(mod, ct);
            }

            await SendPanelStoreGoodModifiedAsync(ctx, good.Id, ct);
            return;
        }

        if (good.Actions is { Count: > 0 })
        {
            foreach (var action in good.Actions)
            {
                if (action is not (ActionUnlockPanelLevel or ActionAddBusFreeLimit or ActionUnlockBusLine))
                {
                    _logger.LogWarning("UID {Uid}: unsupported panel store action {Action} for good '{Id}'.", ctx.Uid, action, good.Id);
                    await SendErrorCodeAsync(ctx, CODE.ErrFactoryOpInvalid, $"Unsupported panel store action {action}.", ct);
                    return;
                }
            }
        }

        // Enforce prerequisite panel purchases (5046 on panel upgrades), tech nodes (5003), and sequential panel level progression.
        var isPanelLevelUpgrade = good.GoodType == 1 ||
                                  (good.Actions is { Count: > 0 } && good.Actions.Contains(ActionUnlockPanelLevel));
        if (ctx.Assets.FactoryPanelStoreConditions.TryGetValue(good.Id, out var condEntry) &&
            condEntry.Conditions is { Count: > 0 } &&
            condEntry.ConditionParamsList is { Count: > 0 })
        {
            var condCount = Math.Min(condEntry.Conditions.Count, condEntry.ConditionParamsList.Count);
            for (var i = 0; i < condCount; i++)
            {
                var condCode = condEntry.Conditions[i];
                var cParams = condEntry.ConditionParamsList[i]?.ConditionParams;
                if (cParams is not { Count: > 0 } || string.IsNullOrWhiteSpace(cParams[0]))
                    continue;

                if (condCode == 5046 &&
                    isPanelLevelUpgrade &&
                    !fac.PurchasedPanelStoreGoods.Contains(cParams[0], StringComparer.Ordinal))
                {
                    _logger.LogWarning(
                        "UID {Uid}: prerequisite panel store good '{Prereq}' not purchased before '{Id}'.",
                        ctx.Uid, cParams[0], good.Id);
                    await SendErrorCodeAsync(
                        ctx,
                        CODE.ErrFactoryOpInvalid,
                        $"Prerequisite panel store good '{cParams[0]}' must be purchased first.",
                        ct);
                    return;
                }

                if (condCode == 5003 &&
                    !fac.UnlockedTechNodes.Contains(cParams[0], StringComparer.Ordinal))
                {
                    _logger.LogWarning(
                        "UID {Uid}: prerequisite tech node '{TechId}' not unlocked before buying '{Id}'.",
                        ctx.Uid, cParams[0], good.Id);
                    await SendErrorCodeAsync(
                        ctx,
                        CODE.ErrFactoryOpInvalid,
                        $"Prerequisite tech node '{cParams[0]}' must be unlocked first.",
                        ct);
                    return;
                }
            }
        }

        if (good.Actions is { Count: > 0 } && good.ActionParamsList is { Count: > 0 })
        {
            var preActionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
            for (var i = 0; i < preActionCount; i++)
            {
                if (good.Actions[i] != ActionUnlockPanelLevel)
                    continue;

                var actionParams = good.ActionParamsList[i]?.ActionParams;
                if (actionParams is not { Count: >= 2 } ||
                    string.IsNullOrWhiteSpace(actionParams[0]) ||
                    !int.TryParse(actionParams[1], out var targetPanelLevel))
                {
                    continue;
                }

                var chapterId = ctx.Assets.ResolveDomainForLevel(actionParams[0]);
                var sceneId = ResolveSceneId(ctx.Assets, chapterId, actionParams[0]);
                if (sceneId <= 0)
                    continue;

                var chapter = fac.GetOrAddChapter(chapterId);
                var currentLevel = Math.Max(1, chapter.ScenePanelLevels.GetValueOrDefault(sceneId, 1));
                if (targetPanelLevel > currentLevel + 1)
                {
                    _logger.LogWarning(
                        "UID {Uid}: cannot purchase panel level {TargetLv} for scene {SceneId} while current level is {CurLv}.",
                        ctx.Uid, targetPanelLevel, sceneId, currentLevel);
                    await SendErrorCodeAsync(
                        ctx,
                        CODE.ErrFactoryOpInvalid,
                        $"Prerequisite panel level {targetPanelLevel - 1} must be unlocked before level {targetPanelLevel}.",
                        ct);
                    return;
                }
            }
        }

        if (good.Cost > 0 && !_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
        {
            var currency = string.IsNullOrWhiteSpace(good.CurrencyType)
                ? "item_domain_tundra_coupon"
                : good.CurrencyType;
            var isWallet = InventoryService.IsWalletCurrency(currency, ctx.Assets);
            var paid = isWallet
                ? await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, currency, good.Cost, ct)
                : await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, currency, good.Cost, ct: ct);

            if (!paid)
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient {Currency} ({Cost}) to buy panel store good '{Id}'.",
                    ctx.Uid, currency, good.Cost, good.Id);
                await SendErrorCodeAsync(
                    ctx,
                    isWallet ? CODE.ErrMoneyNotEnough : CODE.ErrItemBagItemNotEnough,
                    $"Not enough {currency} to buy {good.Id}.",
                    ct);
                return;
            }
        }

        fac.PurchasedPanelStoreGoods.Add(good.Id);

        var sceneUpdates = new List<SC_FACTORY_MODIFY_CHAPTER_SCENE>();
        var nodeUpdates = new List<SC_FACTORY_MODIFY_CHAPTER_NODES>();
        var dirtyBusLevels = new HashSet<string>(StringComparer.Ordinal);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        if (good.Actions is { Count: > 0 } && good.ActionParamsList is { Count: > 0 })
        {
            var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
            for (var i = 0; i < actionCount; i++)
            {
                var action = good.Actions[i];
                var actionParams = good.ActionParamsList[i]?.ActionParams;
                if (actionParams is null)
                    continue;

                if (action == ActionUnlockPanelLevel && actionParams.Count >= 3)
                {
                    var levelId = actionParams[0];
                    if (!int.TryParse(actionParams[1], out var targetPanelLevel) ||
                        !int.TryParse(actionParams[2], out var panelIndex))
                    {
                        continue;
                    }

                    var chapterId = ctx.Assets.ResolveDomainForLevel(levelId);
                    var sceneId = ResolveSceneId(ctx.Assets, chapterId, levelId);
                    if (sceneId <= 0)
                        continue;

                    var chapter = fac.GetOrAddChapter(chapterId);
                    if (targetPanelLevel > chapter.ScenePanelLevels.GetValueOrDefault(sceneId))
                        chapter.ScenePanelLevels[sceneId] = targetPanelLevel;

                    var domainDevLv = ctx.Player.DomainDevLevels.TryGetValue(chapterId, out var devLv) && devLv > 0
                        ? devLv
                        : 1u;
                    var (bwMax, tpMax, btlMax) = ctx.Assets.ResolveLevelBandwidth(chapterId, levelId, domainDevLv);
                    var (bwCur, tpCur, btlCur) = LoginSyncService.ComputeSceneBandwidthUsage(chapter, ctx.Assets, sceneId);

                    var sceneModify = new SC_FACTORY_MODIFY_CHAPTER_SCENE
                    {
                        Tms = nowMs,
                        ChapterId = chapterId,
                        SceneId = sceneId,
                        Bandwidth = new SCD_FACTORY_SYNC_SCENE_BANDWIDTH
                        {
                            Current = bwCur,
                            Max = bwMax,
                            TravelPoleCurrent = tpCur,
                            TravelPoleMax = tpMax,
                            BattleCurrent = btlCur,
                            BattleMax = btlMax,
                            SpCurrent = 0,
                            SpMax = 0
                        }
                    };
                    var panelProto = BuildScenePanelProto(
                        ctx.Assets,
                        chapterId,
                        sceneId,
                        panelIndex,
                        chapter.ScenePanelLevels[sceneId]);
                    sceneModify.Panels.Add(panelProto);
                    sceneUpdates.Add(sceneModify);

                    var matchingHubs = chapter.Nodes
                        .Where(n =>
                            n.NodeType is 3 or 22 or 55 &&
                            LoginSyncService.ResolveHubSceneId(n, ctx.Assets, chapterId) == sceneId)
                        .ToList();
                    if (matchingHubs.Count > 0)
                    {
                        var (_, _, isStopped) = LoginSyncService.ComputeChapterPower(chapter);
                        var modNodes = new SC_FACTORY_MODIFY_CHAPTER_NODES
                        {
                            Tms = nowMs,
                            ChapterId = chapterId
                        };
                        foreach (var hubNode in matchingHubs)
                            modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(hubNode, !isStopped, ctx.Assets, chapter));
                        nodeUpdates.Add(modNodes);
                    }
                }
                else if (action == ActionUnlockBusLine && actionParams.Count >= 2)
                {
                    var levelId = actionParams[0];
                    var busLineId = actionParams[1];
                    _ = TryUnlockAndMaterializeBusLine(
                        fac,
                        levelId,
                        busLineId,
                        ctx.Assets,
                        nowMs,
                        nodeUpdates,
                        alwaysEmitProto: true);
                }
                else if (action == ActionAddBusFreeLimit && actionParams.Count >= 4)
                {
                    var levelId = actionParams[0];
                    var busKey = actionParams[1];
                    if (!int.TryParse(actionParams[2], out var panelIndex) ||
                        !int.TryParse(actionParams[3], out var delta))
                    {
                        continue;
                    }

                    if (!fac.BusFreeLimits.TryGetValue(levelId, out var panelMap))
                    {
                        panelMap = [];
                        fac.BusFreeLimits[levelId] = panelMap;
                    }

                    if (!panelMap.TryGetValue(panelIndex, out var limitRec))
                    {
                        limitRec = new FactoryBusFreeLimitRecord();
                        panelMap[panelIndex] = limitRec;
                    }

                    if (string.Equals(busKey, "log_hongs_bus_source", StringComparison.OrdinalIgnoreCase) ||
                        busKey.Contains("source", StringComparison.OrdinalIgnoreCase))
                    {
                        limitRec.BusStartLimit += delta;
                    }
                    else
                    {
                        limitRec.BusFreeLimit += delta;
                    }

                    dirtyBusLevels.Add(levelId);
                }
            }
        }

        await ctx.SaveAsync(ct);

        foreach (var sceneModify in sceneUpdates)
            await ctx.SendAsync(sceneModify, ct);

        foreach (var modNodes in nodeUpdates)
            await ctx.SendAsync(modNodes, ct);

        if (dirtyBusLevels.Count > 0)
        {
            var progressModify = new SC_FACTORY_MODIFY_PROGRESS_STATUS();
            foreach (var levelId in dirtyBusLevels)
            {
                if (!fac.BusFreeLimits.TryGetValue(levelId, out var panelMap))
                    continue;
                var busLimit = new SCD_FACTORY_PANEL_BUS_FREE_LIMIT();
                foreach (var (panelIndex, rec) in panelMap)
                {
                    busLimit.BusFreePanelLimit[panelIndex] = new SCD_FACTORY_BUS_FREE_CNT_LIMIT
                    {
                        BusStartLimit = rec.BusStartLimit,
                        BusFreeLimit = rec.BusFreeLimit
                    };
                }
                progressModify.BusFreeLimit[levelId] = busLimit;
            }
            await ctx.SendAsync(progressModify, ct);
        }

        await SendPanelStoreGoodModifiedAsync(ctx, good.Id, ct);
    }

    public static bool TryUnlockAndMaterializeBusLine(
        PlayerFactoryData fac,
        string? levelId,
        string? busLineId,
        AssetManager assets,
        long nowMs,
        List<SC_FACTORY_MODIFY_CHAPTER_NODES>? nodeUpdates = null,
        bool alwaysEmitProto = true)
    {
        if (string.IsNullOrWhiteSpace(busLineId))
            return false;

        var changed = false;
        var effectiveLevelId = !string.IsNullOrWhiteSpace(levelId)
            ? levelId
            : (assets.TryGetBusStructure(busLineId, out var busCfg) && busCfg is not null ? busCfg.LevelId : "");

        fac.UnlockedBusLines ??= [];
        if (!string.IsNullOrWhiteSpace(effectiveLevelId))
        {
            if (!fac.UnlockedBusLines.TryGetValue(effectiveLevelId, out var busList) || busList is null)
            {
                busList = [];
                fac.UnlockedBusLines[effectiveLevelId] = busList;
                changed = true;
            }
            if (!busList.Contains(busLineId, StringComparer.Ordinal))
            {
                busList.Add(busLineId);
                changed = true;
            }
        }

        if (DefaultPlayerFactory.TryMaterializePresetBusNode(
                fac,
                effectiveLevelId,
                busLineId,
                assets,
                out var chapterId,
                out var chapter,
                out var busNode,
                out var nodeCreatedOrUpdated))
        {
            changed |= nodeCreatedOrUpdated;
            if (nodeUpdates is not null && (alwaysEmitProto || nodeCreatedOrUpdated))
            {
                var (_, _, isStopped) = LoginSyncService.ComputeChapterPower(chapter);
                var modNodes = nodeUpdates.FirstOrDefault(m =>
                    string.Equals(m.ChapterId, chapterId, StringComparison.Ordinal));
                if (modNodes is null)
                {
                    modNodes = new SC_FACTORY_MODIFY_CHAPTER_NODES
                    {
                        Tms = nowMs,
                        ChapterId = chapterId
                    };
                    nodeUpdates.Add(modNodes);
                }

                if (modNodes.Nodes.All(n => n.NodeId != busNode.NodeId))
                {
                    modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(busNode, !isStopped, assets, chapter));
                }
            }
        }

        return changed;
    }

    public async Task OnSewageTreatPlantLevelUpAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SEWAGE_TREAT_PLANT_LEVEL_UP req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var instId = req.InstId ?? "";
        if (!ctx.Assets.Extracted.FactorySewageTreatPlants.TryGetValue(instId, out var plant))
        {
            _logger.LogWarning("UID {Uid}: unknown sewage treatment plant '{InstId}'.", ctx.Uid, instId);
            await SendErrorCodeAsync(ctx, CODE.ErrFactoryOpInvalid, $"Unknown sewage treatment plant: {instId}", ct);
            return;
        }

        var curLv = fac.SewageTreatPlantLevels.GetValueOrDefault(plant.Id, 0);
        var toLv = req.ToLevel > 0 ? req.ToLevel : curLv + 1;
        long totalCost = 0;

        if (plant.LevelList is { Count: > 0 } && toLv > curLv)
        {
            foreach (var lvEntry in plant.LevelList)
            {
                if (lvEntry.Level > curLv && lvEntry.Level <= toLv && lvEntry.Cost > 0)
                    totalCost += lvEntry.Cost;
            }
        }

        if (totalCost > 0 && !_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
        {
            var couponId = ResolveDomainCouponItemId(plant.DomainId);
            if (!await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, couponId, totalCost, ct))
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient {Coupon} ({Cost}) to upgrade sewage plant '{InstId}' to Lv{Lv}.",
                    ctx.Uid, couponId, totalCost, plant.Id, toLv);
                await SendErrorCodeAsync(
                    ctx,
                    CODE.ErrMoneyNotEnough,
                    $"Not enough {couponId} to upgrade {plant.Id}.",
                    ct);
                return;
            }
        }

        fac.SewageTreatPlantLevels[plant.Id] = toLv;
        await ctx.SaveAsync(ct);

        var progressModify = new SC_FACTORY_MODIFY_PROGRESS_STATUS();
        progressModify.SewageTreatPlant[plant.Id] = new SCD_FACTORY_SEWAGE_TREAT_PLANT
        {
            Level = toLv
        };
        await ctx.SendAsync(progressModify, ct);
    }

    public async Task OnWonderTakeRewardAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_WONDER_TAKE_REWARD req,
        CancellationToken ct)
    {
        var wonder = ctx.Player.Factory.Wonder;
        var bit = 1u << Math.Clamp(req.WonderStage, 0, 31);

        if ((wonder.ClaimedRewards & bit) == 0)
        {
            wonder.ClaimedRewards |= bit;
            await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_gold", 10_000, ct);
            await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_diamond", 100, ct);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_FACTORY_MODIFY_PROGRESS_STATUS
        {
            WonderMgr = BuildWonderProto(wonder)
        }, ct);
    }

    public async Task OnDecorateObtainAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_DECORATE_OBTAIN req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var obtainId = req.ObtainId ?? "";
        var resp = new SC_FACTORY_MODIFY_DECORATE();

        if (!string.IsNullOrWhiteSpace(obtainId))
        {
            if (!fac.ObtainedDecorateIds.Contains(obtainId))
                fac.ObtainedDecorateIds.Add(obtainId);

            if (!fac.Decorates.TryGetValue(obtainId, out var dec))
            {
                dec = new FactoryDecorateRecord { Id = obtainId };
                fac.Decorates[obtainId] = dec;
            }
            dec.GotCnt++;

            await ctx.SaveAsync(ct);
            resp.GotObtainedIds.Add(obtainId);
            resp.Decorates.Add(new SCD_FACTORY_DECORATE_DATA
            {
                Id = dec.Id,
                GotCnt = dec.GotCnt,
                PlacedCnt = dec.PlacedCnt
            });
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnScopeOptionSetAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_SCOPE_OPTION_SET req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        foreach (var opt in req.Options)
        {
            if (opt.HasDisableBackPowerAutoStartup ||
                opt.PayloadCase == CSD_FACTORY_SCOPE_OPTION.PayloadOneofCase.DisableBackPowerAutoStartup)
            {
                fac.DisableBackPowerAutoStartup = opt.DisableBackPowerAutoStartup;
            }
        }

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(BuildScopeOptionSync(fac), ct);
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private static string ResolveChapterId(PlayerSaveData player, string? requestedChapterId)
    {
        if (!string.IsNullOrWhiteSpace(requestedChapterId))
            return requestedChapterId;
        return !string.IsNullOrWhiteSpace(player.Factory.CurrentChapterId)
            ? player.Factory.CurrentChapterId
            : "domain_2";
    }

    private static string ResolveDomainCouponItemId(string? domainId) => domainId switch
    {
        "domain_2" => "item_domain_jinlong_coupon",
        _ => "item_domain_tundra_coupon"
    };

    private static int ResolveSceneId(AssetManager assets, string chapterId, string levelId)
    {
        if (assets.LevelsByStrId.TryGetValue(levelId, out var lvCfg) && lvCfg.IdNum > 0)
            return lvCfg.IdNum;

        if (assets.Extracted.LevelBasicInfos.TryGetValue(levelId, out var lvInfo) && lvInfo.IdNum > 0)
            return lvInfo.IdNum;

        if (assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var chapterPanels) &&
            chapterPanels.Levels is { Count: > 0 })
        {
            var lvl = chapterPanels.Levels.FirstOrDefault(l =>
                string.Equals(l.LevelId, levelId, StringComparison.Ordinal));
            if (lvl is not null && lvl.SceneId > 0)
                return lvl.SceneId;
        }

        return 0;
    }

    private static SCD_FACTORY_SYNC_SCENE_PANEL BuildScenePanelProto(
        AssetManager assets,
        string chapterId,
        int sceneId,
        int panelIndex,
        int targetPanelLevel)
    {
        var panelProto = new SCD_FACTORY_SYNC_SCENE_PANEL
        {
            Index = panelIndex,
            Level = targetPanelLevel
        };

        if (assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var chapterPanels) &&
            chapterPanels.Levels is { Count: > 0 })
        {
            var lvl = chapterPanels.Levels.FirstOrDefault(l => l.SceneId == sceneId);
            var panelGroup = lvl?.Panels?.Where(p => p.Index == panelIndex).ToList();
            if (panelGroup is { Count: > 0 })
            {
                var rect = panelGroup.FirstOrDefault(p => p.Level == targetPanelLevel)
                           ?? panelGroup.OrderBy(p => p.Level).Last();
                panelProto.Level = rect.Level;
                panelProto.MainMesh.Add(new SCD_RECT_INT
                {
                    X = rect.X,
                    Y = rect.Y,
                    Z = rect.Z,
                    L = rect.L,
                    W = rect.W,
                    H = rect.H
                });
            }
        }

        return panelProto;
    }

    private static SCD_WONDER_MGR BuildWonderProto(FactoryWonderRecord w)
    {
        var inv = new SCD_WONDER_INVENTORY();
        foreach (var (itemId, count) in w.Inventory)
            inv.Items[itemId] = count;

        var msg = new SCD_WONDER_MGR
        {
            Stage = w.Stage,
            CurExp = w.CurExp,
            ClaimedRewards = w.ClaimedRewards,
            SubmitTimes = w.SubmitTimes,
            WonderInventory = inv,
            LastTrySubmitTs = w.LastTrySubmitTs
        };

        foreach (var (rewardId, cnt) in w.RepeatedRewardCnt)
            msg.RepeatedRewardCnt[rewardId] = cnt;

        return msg;
    }

    private static SCD_FAC_COM_SOIL BuildSoilComponent(FactorySoilNodeState state)
    {
        var com = new SCD_FAC_COM_SOIL
        {
            StepCursor = state.StepCursor,
            WaterGot = state.WaterGot,
            InGrowTms = state.InGrowTms,
            GrowMs = state.GrowMs,
            IncreasedType = state.IncreasedType,
            RipenCount = state.RipenCount,
            SoilExtraStatus = state.SoilExtraStatus
        };

        com.UsedFertilizerItemIds.AddRange(state.UsedFertilizerItemIds);
        foreach (var (itemId, count) in state.HarvestItems)
        {
            if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
                continue;
            com.HarvestItems.Add(new SCD_FACTORY_SYNC_ITEM
            {
                Id = itemId,
                Count = count
            });
        }

        return com;
    }

    private static uint AllocateSoilComponentId(SCD_FAC_NODE? nodeProto, FactoryNodeRecord node)
    {
        var comId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId + 2u : 102u;
        if (nodeProto is not null)
        {
            while (nodeProto.Components.Any(c => c.ComponentId == comId))
                comId++;
        }
        return comId;
    }

    private static ValueTask PushSoilComponentDeltaAsync(
        PlayerSessionContext ctx,
        string chapterId,
        FactoryNodeRecord node,
        FactorySoilNodeState soil,
        CancellationToken ct)
    {
        var comId = AllocateSoilComponentId(nodeProto: null, node);
        var msg = new SC_FACTORY_MODIFY_CHAPTER_COMPONENTS
        {
            Tms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ChapterId = chapterId
        };
        msg.Components.Add(new SCD_FAC_COM
        {
            ComponentId = comId,
            ComponentType = SoilComponentType,
            Soil = BuildSoilComponent(soil)
        });
        return ctx.SendAsync(msg, ct);
    }

    private static ulong AllocateBlueprintUid(PlayerFactoryData fac)
    {
        if (fac.NextBlueprintUid == 0)
            fac.NextBlueprintUid = 1;
        while (fac.Blueprints.Any(b => b.BpUid == fac.NextBlueprintUid))
            fac.NextBlueprintUid++;
        return fac.NextBlueprintUid++;
    }

    private static string FormatGiftKey(CSD_FACTORY_GIFT_BLUE_PRINT gift) =>
        $"{gift.BpUid}:{gift.TargetRoleId}:{gift.ShareIdx}";

    private static FactoryBlueprintRecord? FindBlueprint(
        PlayerFactoryData fac,
        CSD_FACTORY_BLUE_PRINT_PARAM? param)
    {
        if (param is null)
            return null;

        return param.OpPayloadCase switch
        {
            CSD_FACTORY_BLUE_PRINT_PARAM.OpPayloadOneofCase.MyBpUid =>
                fac.Blueprints.FirstOrDefault(b =>
                    b.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstMine &&
                    b.BpUid == param.MyBpUid)
                ?? fac.Blueprints.FirstOrDefault(b => b.BpUid == param.MyBpUid),

            CSD_FACTORY_BLUE_PRINT_PARAM.OpPayloadOneofCase.GiftBpKey when param.GiftBpKey is not null =>
                fac.Blueprints.FirstOrDefault(b =>
                    b.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstGift &&
                    (string.Equals(b.Key, FormatGiftKey(param.GiftBpKey), StringComparison.Ordinal) ||
                     b.BpUid == param.GiftBpKey.BpUid)),

            CSD_FACTORY_BLUE_PRINT_PARAM.OpPayloadOneofCase.SysBpKey =>
                fac.Blueprints.FirstOrDefault(b =>
                    b.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstSys &&
                    string.Equals(b.Key, param.SysBpKey, StringComparison.Ordinal)),

            CSD_FACTORY_BLUE_PRINT_PARAM.OpPayloadOneofCase.PresetBpKey =>
                fac.Blueprints.FirstOrDefault(b =>
                    b.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstPreset &&
                    string.Equals(b.Key, param.PresetBpKey, StringComparison.Ordinal)),

            _ => param.HasMyBpUid
                ? fac.Blueprints.FirstOrDefault(b => b.BpUid == param.MyBpUid)
                : null
        };
    }

    private static CSD_FACTORY_BLUE_PRINT_DATA DeserializeBlueprint(
        FactoryBlueprintRecord rec,
        PlayerSaveData player)
    {
        CSD_FACTORY_BLUE_PRINT_DATA data;
        if (!string.IsNullOrEmpty(rec.RawProtoBase64))
        {
            try
            {
                data = CSD_FACTORY_BLUE_PRINT_DATA.Parser.ParseFrom(Convert.FromBase64String(rec.RawProtoBase64));
            }
            catch (Exception ex) when (ex is FormatException or InvalidProtocolBufferException)
            {
                data = new CSD_FACTORY_BLUE_PRINT_DATA();
            }
        }
        else
        {
            data = new CSD_FACTORY_BLUE_PRINT_DATA();
        }

        if (data.BpParam is null)
        {
            if (rec.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstGift)
            {
                data.BpParam = new CSD_FACTORY_BLUE_PRINT_PARAM
                {
                    SourceType = FACTORY_BP_SOURCE_TYPE.FbstGift,
                    GiftBpKey = new CSD_FACTORY_GIFT_BLUE_PRINT
                    {
                        BpUid = rec.BpUid,
                        TargetRoleId = player.Base.RoleId,
                        ShareIdx = 0
                    }
                };
            }
            else if (rec.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstSys)
            {
                data.BpParam = new CSD_FACTORY_BLUE_PRINT_PARAM
                {
                    SourceType = FACTORY_BP_SOURCE_TYPE.FbstSys,
                    SysBpKey = rec.Key
                };
            }
            else if (rec.SourceType == (int)FACTORY_BP_SOURCE_TYPE.FbstPreset)
            {
                data.BpParam = new CSD_FACTORY_BLUE_PRINT_PARAM
                {
                    SourceType = FACTORY_BP_SOURCE_TYPE.FbstPreset,
                    PresetBpKey = rec.Key
                };
            }
            else
            {
                data.BpParam = new CSD_FACTORY_BLUE_PRINT_PARAM
                {
                    SourceType = FACTORY_BP_SOURCE_TYPE.FbstMine,
                    MyBpUid = rec.BpUid
                };
            }
        }

        data.Name = rec.Name;
        data.Desc = rec.Desc;
        data.ReviewStatus = (FACTORY_BP_REVIEW_STATUS)rec.ReviewStatus;
        data.UseCount = rec.UseCount;
        data.IsNew = rec.IsNew;
        data.FetchTime = rec.FetchTime;
        SanitizeBlueprintConveyorPoints(data);
        return data;
    }

    private static void SaveBlueprintRaw(FactoryBlueprintRecord rec, CSD_FACTORY_BLUE_PRINT_DATA data)
    {
        rec.RawProtoBase64 = Convert.ToBase64String(data.ToByteArray());
    }

    private static ValueTask SendPanelStoreGoodModifiedAsync(
        PlayerSessionContext ctx,
        string goodId,
        CancellationToken ct)
    {
        var resp = new SC_FACTORY_MODIFY_PANEL_STORE();
        resp.Goods.Add(new SCD_FACTORY_PANEL_STORE_GOOD
        {
            Id = goodId,
            State = 1
        });
        return ctx.SendAsync(resp, ct);
    }

    private static ValueTask SendErrorCodeAsync(
        PlayerSessionContext ctx,
        CODE errorCode,
        string details,
        CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)errorCode,
            Details = details
        }, ct);
}
