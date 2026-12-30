using System.Diagnostics.CodeAnalysis;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// M2 Factory / AIC (Automated Industry Complex) simulation and protocol handlers:
/// building placement/dismantle/move/enable/wiring/cache transfers, STT tech tree,
/// manual &amp; hub workshop crafting, quickbar/pinboard/bookmarks/statistics/power backup,
/// and deterministic production tick simulation.
/// </summary>
public sealed class FactoryHandlers
{
    public const long PowerSaveMax = 100_000;

    private const int DefaultBagGridLimit = 100;
    private const int DefaultCacheStackLimit = 50;
    private const int DefaultBottleStackLimit = 50;
    private const int DefaultStoragerGridBoxCapacity = 6;
    private const int DefaultGridBoxCapacity = 24;
    private const int MaxQuickbarSlotIndex = 63;
    private const int MaxCraftMultiplier = 100_000;
    private const int MaxValveCountLimit = 1_000_000;
    private const int MaxValveSpeedLimit = 1_000;
    private const uint MaxHealTowerUseCount = 100_000u;
    private const int MaxPendingSlotId = 1_000;
    private const int MaxPendingItemCount = 1_000_000;
    private const int MaxFormationSlots = 16;
    private const int MaxCoordinateAbs = 10_000_000;
    private const int MaxReportReasonCount = 20;
    private const int MaxReportContentLength = 2_000;
    private const int MaxGasJarBundleCount = 100_000;
    private const uint ComponentIdStride = 10;
    private const uint UdPipePreferredOffset = 6;

    private const string DefaultLiquidWaterId = "item_liquid_water";
    private const string EmptyCopperJarId = "item_copper_jar";
    private const string DefaultGasItemId = "item_gas_copper";

    // Authentic 1.7.2 FCNodeType / FCComponentType / FCComponentPos constants from global-metadata.dat
    private const int NodeTypeCollector = 4;
    private const int NodeTypeBoxConveyor = 6;
    private const int NodeTypeBurnPower = 10;
    private const int NodeTypeDepositBox = 13;
    private const int NodeTypeHealTower = 14;
    private const int NodeTypeTravelPole = 15;
    private const int NodeTypeBattle = 21;
    private const int NodeTypeFluidConveyor = 24;
    private const int NodeTypeFluidContainer = 28;
    private const int NodeTypeFluidReaction = 32;
    private const int NodeTypeWaterCollector = 36;
    private const int NodeTypeBoxValve = 37;
    private const int NodeTypeFluidValve = 38;
    private const int NodeTypeSign = 42;
    private const int NodeTypeUdPipeLoader = 43;
    private const int NodeTypeUdPipeUnloader = 44;
    private const int NodeTypeGasCollector = 50;
    private const int NodeTypeFormationStake = 54;

    private const int ComTypeCollector = 7;
    private const int ComTypeBoxConveyor = 10;
    private const int ComTypeGridBox = 19;
    private const int ComTypeCacheTransport = 21;
    private const int ComTypeTravelPole = 23;
    private const int ComTypeBattle = 26;
    private const int ComTypeFluidConveyor = 29;
    private const int ComTypeFluidContainer = 32;
    private const int ComTypeFluidReaction = 35;
    private const int ComTypeBatteryBurn = 38;
    private const int ComTypeBoxValve = 41;
    private const int ComTypeFluidValve = 42;
    private const int ComTypeSocial = 43;
    private const int ComTypeSign = 46;
    private const int ComTypeFluidUdPipe = 47;
    private const int ComTypeGasCollector = 54;
    private const int ComTypeFormationStake = 56;

    private const int ComPosCollector = 16;
    private const int ComPosBoxConveyor = 19;
    private const int ComPosCacheTransport = 26;
    private const int ComPosTravelPole = 28;
    private const int ComPosFluidContainer = 34;
    private const int ComPosFluidReaction = 37;
    private const int ComPosBatteryBurn = 40;
    private const int ComPosGridBox1 = 81;
    private const int ComPosFluidConveyor = 96;
    private const int ComPosFluidUdPipe = 98;
    private const int ComPosBattle1 = 101;
    private const int ComPosGasCollector = 107;
    private const int ComPosBoxValve1 = 131;
    private const int ComPosFluidValve1 = 141;
    private const int ComPosSocial = 150;
    private const int ComPosSign = 151;
    private const int ComPosFormationStake = 153;

    // Verified against FactoryItemTable.json (highest tier first).
    private static readonly (string ItemId, int EnergyValue)[] KnownBatterySpecs =
    [
        ("item_proc_battery_6", 500),
        ("item_proc_battery_5", 100),
        ("item_proc_battery_4", 50),
        ("item_proc_battery_3", 50),
        ("item_proc_battery_2", 20),
        ("item_proc_battery_1", 20)
    ];

    // Verified against ItemTable.json (all 12 gas jar items).
    private static readonly Dictionary<string, string> GasIdToFilledJarId =
        new(StringComparer.Ordinal)
        {
            ["item_gas_acid"] = "item_gasjar_copper_gas_acid",
            ["item_gas_copper"] = "item_gasjar_copper_gas_copper",
            ["item_gas_copper_bright_clear"] = "item_gasjar_copper_gas_copper_bright_clear",
            ["item_gas_copper_bright_turbid"] = "item_gasjar_copper_gas_copper_bright_turbid",
            ["item_gas_copper_enr"] = "item_gasjar_copper_gas_copper_enr",
            ["item_gas_copper_enr2"] = "item_gasjar_copper_gas_copper_enr2",
            ["item_gas_copper_enr_heng"] = "item_gasjar_copper_gas_copper_enr_heng",
            ["item_gas_inert"] = "item_gasjar_copper_gas_inert",
            ["item_gas_water"] = "item_gasjar_copper_gas_water",
            ["item_gas_xiranite"] = "item_gasjar_copper_gas_xiranite",
            ["item_gas_xiranite_enr"] = "item_gasjar_copper_gas_xiranite_enr",
            ["item_gas_xiranite_enr_heng"] = "item_gasjar_copper_gas_xiranite_enr_heng"
        };

    // Verified against EmptyBottleTable.bytes / FullBottleTable.bytes / LiquidTable.bytes (67 entries total).
    private static readonly Dictionary<string, (string FullPrefix, int Capacity, string? OnlyLiquidId)> EmptyBottleSpecs =
        new(StringComparer.Ordinal)
        {
            ["item_glass_bottle"] = ("item_fbottle_glass_", 1, null),
            ["item_glass_enr_bottle"] = ("item_fbottle_glassenr_", 1, null),
            ["item_iron_bottle"] = ("item_fbottle_iron_", 1, null),
            ["item_iron_enr_bottle"] = ("item_fbottle_ironenr_", 1, null),
            ["item_copper_bottle"] = ("item_fbottle_copper_", 1, null),
            ["item_copper_enr_bottle"] = ("item_fbottle_copperenr_", 1, null),
            ["item_activity_xiranite_enr_bottle"] = ("item_fbottle_xiranenr_", 5, "item_liquid_plant_grass_2")
        };

    private static readonly Dictionary<string, string> LiquidIdToBottleSuffix =
        new(StringComparer.Ordinal)
        {
            ["item_liquid_water"] = "water",
            ["item_liquid_acid"] = "acid",
            ["item_liquid_sewage"] = "sewage",
            ["item_liquid_plant_grass_1"] = "grass_1",
            ["item_liquid_plant_grass_2"] = "grass_2",
            ["item_liquid_xiranite"] = "xiranite",
            ["item_liquid_xiranite_enr"] = "xiranite_enr",
            ["item_liquid_xiranite_poly"] = "xiranite_poly",
            ["item_liquid_xiranite_lowpoly"] = "xiranite_lowpoly",
            ["item_liquid_copper"] = "copper",
            ["item_liquid_copper_enr"] = "copper_enr"
        };

    private static readonly Dictionary<string, string> BottleSuffixToLiquidId =
        LiquidIdToBottleSuffix.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);

    private static readonly (string Prefix, string EmptyBottleId, int Capacity)[] FilledBottlePrefixes =
    [
        ("item_fbottle_copperenr_", "item_copper_enr_bottle", 1),
        ("item_fbottle_copper_", "item_copper_bottle", 1),
        ("item_fbottle_glassenr_", "item_glass_enr_bottle", 1),
        ("item_fbottle_glass_", "item_glass_bottle", 1),
        ("item_fbottle_ironenr_", "item_iron_enr_bottle", 1),
        ("item_fbottle_iron_", "item_iron_bottle", 1),
        ("item_fbottle_xiranenr_", "item_activity_xiranite_enr_bottle", 5)
    ];

    // All non-water LevelWaterVolumeData IDs extracted from map02 LevelData; all other water volumes are item_liquid_water.
    private static readonly Dictionary<string, string> KnownNonWaterLiquidBodyIds =
        new(StringComparer.Ordinal)
        {
            // Acid pools (map02_lv002/004/005/006/007/011)
            ["22800680001"] = "item_liquid_acid",
            ["23400070001"] = "item_liquid_acid",
            ["23200030001"] = "item_liquid_acid",
            ["23200030002"] = "item_liquid_acid",
            ["23200030003"] = "item_liquid_acid",
            ["25000110001"] = "item_liquid_acid",
            ["10200270001"] = "item_liquid_acid",
            ["42200071005"] = "item_liquid_acid",
            // Sewage pools (map02_lv003/005)
            ["23300000003"] = "item_liquid_sewage",
            ["23200010000"] = "item_liquid_sewage",
            ["23200010001"] = "item_liquid_sewage",
            ["23200010003"] = "item_liquid_sewage",
            ["23200010004"] = "item_liquid_sewage",
            // Xiranite pools (map02_lv008)
            ["23100010111"] = "item_liquid_xiranite",
            ["23100010112"] = "item_liquid_xiranite",
            ["23100010113"] = "item_liquid_xiranite",
            ["23100020031"] = "item_liquid_xiranite",
            ["23100030031"] = "item_liquid_xiranite"
        };

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ILogger<FactoryHandlers> _logger;

    public FactoryHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        ILogger<FactoryHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // CS_FACTORY_OP (Unified Factory Operation Dispatcher)
    // -------------------------------------------------------------------------

    public async Task OnFactoryOpAsync(PlayerSessionContext ctx, CS_FACTORY_OP req, CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);

        var ret = new SC_FACTORY_OP_RET
        {
            Index = req.Index ?? "",
            OpType = req.OpType != FACTORY_OP_TYPE.None ? req.OpType : InferOpType(req.OpPayloadCase),
            RetCode = FACTORY_OP_RET_CODE.Ok
        };

        var modifiedNodes = new List<FactoryNodeRecord>();
        var removedNodeIds = new List<uint>();
        var wireChangesByMap = new Dictionary<int, (List<FactoryWireRecord> Added, List<ulong> Removed)>();
        var pendingChanges = new List<(int SlotId, FactoryPendingBatchRecord? Batch)>();
        var powerChanged = false;
        var stateMutated = false;

        switch (req.OpPayloadCase)
        {
            case CS_FACTORY_OP.OpPayloadOneofCase.Place:
            {
                var p = req.Place;
                if (string.IsNullOrWhiteSpace(p.TemplateId) ||
                    HasInvalidVec3(p.Position) ||
                    HasInvalidVec3(p.Direction) ||
                    HasInvalidInteractiveParam(p.InteractiveParam))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Valid TemplateId and transform are required.";
                    ret.Place = new SCD_FACTORY_OP_RET_PLACE();
                    break;
                }

                var node = CreateNode(
                    chapter,
                    ctx.Assets,
                    p.TemplateId,
                    p.MapId,
                    p.Position,
                    p.Direction,
                    p.ToProducerMode);

                chapter.Nodes.Add(node);
                modifiedNodes.Add(node);
                powerChanged = true;
                stateMutated = true;
                ret.Place = new SCD_FACTORY_OP_RET_PLACE { NodeId = node.NodeId };
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.PlaceConveyor:
            {
                var p = req.PlaceConveyor;
                if (string.IsNullOrWhiteSpace(p.TemplateId) ||
                    HasInvalidVec3(p.DirectionIn) ||
                    HasInvalidVec3(p.DirectionOut) ||
                    p.Points.Any(HasInvalidVec3))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Valid TemplateId and conveyor geometry are required.";
                    ret.PlaceConveyor = new SCD_FACTORY_OP_RET_PLACE_CONVEYOR();
                    break;
                }

                var startPos = p.Points.Count > 0 ? p.Points[0] : null;
                var dir = p.DirectionIn ?? p.DirectionOut;
                var node = CreateNode(
                    chapter,
                    ctx.Assets,
                    p.TemplateId,
                    p.MapId,
                    startPos,
                    dir,
                    producerMode: null);
                if (p.Points.Count > 0)
                    node.ConveyorPoints = p.Points.Select(pt => new[] { pt.X, pt.Y, pt.Z }).ToList();

                chapter.Nodes.Add(node);
                modifiedNodes.Add(node);
                powerChanged = node.PowerCost > 0 || node.PowerGen > 0 || chapter.Nodes.Count == 1;
                stateMutated = true;

                var convRet = new SCD_FACTORY_OP_RET_PLACE_CONVEYOR();
                convRet.NodeId.Add(node.NodeId);
                ret.PlaceConveyor = convRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.PlaceSign:
            {
                var p = req.PlaceSign.Place;
                if (p is null ||
                    string.IsNullOrWhiteSpace(p.TemplateId) ||
                    HasInvalidVec3(p.Position) ||
                    HasInvalidVec3(p.Direction) ||
                    HasInvalidInteractiveParam(p.InteractiveParam))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid PlaceSign payload.";
                    ret.PlaceSign = new SCD_FACTORY_OP_RET_PLACE_SIGN();
                    break;
                }

                var node = CreateNode(
                    chapter,
                    ctx.Assets,
                    p.TemplateId,
                    p.MapId,
                    p.Position,
                    p.Direction,
                    p.ToProducerMode);
                if (req.PlaceSign.SignParam.Count > 0)
                    node.SignParams = [.. req.PlaceSign.SignParam];

                chapter.Nodes.Add(node);
                modifiedNodes.Add(node);
                powerChanged = node.PowerCost > 0 || node.PowerGen > 0 || chapter.Nodes.Count == 1;
                stateMutated = true;
                ret.PlaceSign = new SCD_FACTORY_OP_RET_PLACE_SIGN { NodeId = node.NodeId };
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.BatchPlace:
            {
                var bp = req.BatchPlace;
                if (bp.Nodes.Any(n => HasInvalidVec3(n.Position) || HasInvalidVec3(n.Direction) || HasInvalidInteractiveParam(n.InteractiveParam)) ||
                    bp.ConveyorNodes.Any(c => HasInvalidVec3(c.DirectionIn) || HasInvalidVec3(c.DirectionOut) || c.Points.Any(HasInvalidVec3)))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid transform in BatchPlace payload.";
                    ret.BatchPlace = new SCD_FACTORY_OP_RET_BATCH_PLACE();
                    break;
                }

                var hasExplicitBpNodeIds = bp.Nodes.Select(n => n.NodeId).Distinct().Count() > 1 ||
                                           bp.Nodes.Any(n => n.NodeId != 0);
                var placedByBpNodeId = new Dictionary<int, FactoryNodeRecord>();
                var placedByBpIndex = new List<FactoryNodeRecord?>(bp.Nodes.Count);
                var pendingUdPipeLinks = new List<(FactoryNodeRecord Node, int PeerBlueprintNodeId)>();

                foreach (var item in bp.Nodes)
                {
                    if (string.IsNullOrWhiteSpace(item.TemplateId))
                    {
                        placedByBpIndex.Add(null);
                        continue;
                    }

                    string? mode = null;
                    string? selectedItem = null;
                    int? udPipePeerBpId = null;
                    foreach (var com in item.Coms)
                    {
                        if (com.FormulaMan is not null && !string.IsNullOrWhiteSpace(com.FormulaMan.CurMode))
                            mode = com.FormulaMan.CurMode;
                        if (com.Selector is not null && !string.IsNullOrWhiteSpace(com.Selector.SelectedItemId))
                            selectedItem = com.Selector.SelectedItemId;
                        if (com.ComponentPayloadCase == CSD_BATCH_PLACE_COM.ComponentPayloadOneofCase.FluidUdPipe &&
                            com.FluidUdPipe is not null)
                        {
                            udPipePeerBpId = com.FluidUdPipe.PeerBlueprintNodeId;
                        }
                    }

                    var node = CreateNode(
                        chapter,
                        ctx.Assets,
                        item.TemplateId,
                        bp.MapId,
                        item.Position,
                        item.Direction,
                        mode);
                    if (!string.IsNullOrEmpty(selectedItem))
                        node.SelectedItemId = selectedItem;

                    ApplyBatchPlaceComs(node, item.Coms);

                    chapter.Nodes.Add(node);
                    modifiedNodes.Add(node);
                    placedByBpIndex.Add(node);
                    if (hasExplicitBpNodeIds)
                        placedByBpNodeId.TryAdd(item.NodeId, node);
                    if (udPipePeerBpId.HasValue)
                        pendingUdPipeLinks.Add((node, udPipePeerBpId.Value));
                }

                foreach (var (placedNode, peerBpId) in pendingUdPipeLinks)
                {
                    FactoryNodeRecord? peerNode = null;
                    if (hasExplicitBpNodeIds)
                        placedByBpNodeId.TryGetValue(peerBpId, out peerNode);
                    else if (peerBpId >= 0 && peerBpId < placedByBpIndex.Count)
                        peerNode = placedByBpIndex[peerBpId];

                    if (peerNode is not null && !ReferenceEquals(peerNode, placedNode))
                    {
                        DetachUdPipePeer(chapter, placedNode, modifiedNodes);
                        DetachUdPipePeer(chapter, peerNode, modifiedNodes);
                        placedNode.UdPipeConnComId = ResolveUdPipeComponentId(peerNode);
                        peerNode.UdPipeConnComId = ResolveUdPipeComponentId(placedNode);
                    }
                }

                foreach (var conv in bp.ConveyorNodes)
                {
                    if (string.IsNullOrWhiteSpace(conv.TemplateId)) continue;
                    var startPos = conv.Points.Count > 0 ? conv.Points[0] : null;
                    var dir = conv.DirectionIn ?? conv.DirectionOut;
                    var node = CreateNode(
                        chapter,
                        ctx.Assets,
                        conv.TemplateId,
                        bp.MapId,
                        startPos,
                        dir,
                        producerMode: null);
                    if (conv.Points.Count > 0)
                        node.ConveyorPoints = conv.Points.Select(pt => new[] { pt.X, pt.Y, pt.Z }).ToList();
                    chapter.Nodes.Add(node);
                    modifiedNodes.Add(node);
                }

                if (modifiedNodes.Count > 0)
                {
                    powerChanged = true;
                    stateMutated = true;
                }
                ret.BatchPlace = new SCD_FACTORY_OP_RET_BATCH_PLACE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.Dismantle:
            {
                var d = req.Dismantle;
                var targetNode = FindNodeById(chapter, d.NodeId);
                if (targetNode is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {d.NodeId} not found.";
                }
                else if (!CanDismantleNode(targetNode, ctx.Assets))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {d.NodeId} ({targetNode.TemplateId}) cannot be dismantled.";
                }
                else
                {
                    var removed = await DismantleSingleNodeAsync(
                        ctx, chapter, chapterId, d.NodeId, d.ItemBackToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct);
                    if (!removed)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Node {d.NodeId} could not be dismantled.";
                    }
                    else
                    {
                        powerChanged = true;
                        stateMutated = true;
                    }
                }
                ret.Dismantle = new SCD_FACTORY_OP_RET_DISMANTLE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.DismantleBatch:
            {
                var b = req.DismantleBatch;
                var anyRemoved = false;

                foreach (var d in b.Dismantles)
                {
                    if (await DismantleSingleNodeAsync(
                        ctx, chapter, chapterId, d.NodeId, d.ItemBackToDepot || b.ItemBackToDepot,
                        removedNodeIds, modifiedNodes, wireChangesByMap, ct))
                    {
                        anyRemoved = true;
                    }
                }

                foreach (var conv in b.DismantleConveyors)
                {
                    if (await DismantleConveyorNodeAsync(
                        ctx, chapter, chapterId, conv.NodeId, conv.IndexList, conv.ItemBackToDepot || b.ItemBackToDepot,
                        removedNodeIds, modifiedNodes, wireChangesByMap, ct))
                    {
                        anyRemoved = true;
                    }
                }

                chapter.PendingBatches ??= [];
                foreach (var slotId in b.SlotId)
                {
                    if (slotId >= 0 && chapter.PendingBatches.Remove(slotId, out var batch) && batch is not null)
                    {
                        if (b.ItemBackToDepot)
                            await RefundPendingBatchItemsAsync(ctx, chapterId, batch, ct);
                        else
                            await RefundPendingBatchItemsToBagOrDepotAsync(ctx, chapterId, batch, ct);
                        pendingChanges.Add((slotId, null));
                        anyRemoved = true;
                    }
                }

                if (anyRemoved)
                {
                    powerChanged = true;
                    stateMutated = true;
                }
                ret.DismantleBatch = new SCD_FACTORY_OP_RET_DISMANTLE_BATCH();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.DismantleBoxConveyor:
            {
                var d = req.DismantleBoxConveyor;
                var removed = await DismantleConveyorNodeAsync(
                    ctx, chapter, chapterId, d.NodeId, d.IndexList, d.ItemBackToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct);
                if (!removed)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Conveyor node {d.NodeId} not found or index_list invalid.";
                }
                else
                {
                    powerChanged = true;
                    stateMutated = true;
                }
                ret.DismantleBoxConveyor = new SCD_FACTORY_OP_RET_DISMANTLE_BOX_CONVEYOR();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveNode:
            {
                var m = req.MoveNode;
                if (HasInvalidVec3(m.Position) || HasInvalidVec3(m.Direction) || HasInvalidInteractiveParam(m.InteractiveParam))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid transform in MoveNode.";
                    ret.MoveNode = new SCD_FACTORY_OP_RET_MOVE_NODE();
                    break;
                }

                var node = FindNodeById(chapter, m.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {m.NodeId} not found.";
                }
                else
                {
                    if (m.Position is not null)
                    {
                        node.PosX = m.Position.X;
                        node.PosY = m.Position.Y;
                        node.PosZ = m.Position.Z;
                    }

                    if (m.Direction is not null)
                    {
                        node.DirX = m.Direction.X;
                        node.DirY = m.Direction.Y;
                        node.DirZ = m.Direction.Z;
                        if (node.DirX == 0 && node.DirY == 0 && node.DirZ == 0)
                            node.DirZ = 1;
                    }

                    if (IsMinerOrGasCollector(node))
                    {
                        UpdateMinerVeinBinding(chapter, ctx.Assets, node);
                    }

                    if (!string.IsNullOrEmpty(m.ToProducerMode))
                    {
                        ApplyProducerMode(node, ctx.Assets, m.ToProducerMode);
                    }

                    modifiedNodes.Add(node);
                    stateMutated = true;
                }
                ret.MoveNode = new SCD_FACTORY_OP_RET_MOVE_NODE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.EnableNode:
            {
                var e = req.EnableNode;
                var targetIds = new HashSet<uint>();
                if (e.NodeId != 0)
                    targetIds.Add(e.NodeId);
                foreach (var id in e.NodeIdList)
                {
                    if (id != 0)
                        targetIds.Add(id);
                }

                var updatedAny = false;
                foreach (var targetId in targetIds)
                {
                    var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == targetId);
                    if (node is null) continue;
                    node.IsDeactive = !e.Enable;
                    modifiedNodes.Add(node);
                    updatedAny = true;
                }

                if (!updatedAny && targetIds.Count > 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target node(s) not found.";
                }
                else if (updatedAny)
                {
                    powerChanged = true;
                    stateMutated = true;
                }

                ret.EnableNode = new SCD_FACTORY_OP_RET_ENABLE_NODE { ToEnable = e.Enable };
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.RepairNode:
            {
                var r = req.RepairNode;
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == r.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {r.NodeId} not found.";
                }
                else
                {
                    node.IsDeactive = false;
                    modifiedNodes.Add(node);
                    powerChanged = true;
                    stateMutated = true;
                }
                ret.RepairNode = new SCD_FACTORY_OP_RET_REPAIR_NODE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.ChangeProducerMode:
            {
                var c = req.ChangeProducerMode;
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == c.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {c.NodeId} not found.";
                }
                else
                {
                    ApplyProducerMode(node, ctx.Assets, c.ToMode);
                    modifiedNodes.Add(node);
                    stateMutated = true;
                }
                ret.ChangeProducerMode = new SCD_FACTORY_OP_RET_CHANGE_PRODUCER_MODE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetSelectTarget:
            {
                var s = req.SetSelectTarget;
                var node = FindNodeByComponentOrNodeId(chapter, s.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Component {s.ComponentId} not found.";
                }
                else
                {
                    node.SelectedItemId = s.ItemId ?? "";
                    modifiedNodes.Add(node);
                    stateMutated = true;
                }
                ret.SetSelectTarget = new SCD_FACTORY_OP_RET_SET_SELECT_TARGET();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.AddConnection:
            {
                var a = req.AddConnection;
                var wireIndex = AllocateWireIndex(chapter);
                var wire = new FactoryWireRecord
                {
                    Index = wireIndex,
                    MapId = a.MapId,
                    FromComId = a.FromComId,
                    ToComId = a.ToComId
                };
                chapter.Wires.Add(wire);
                GetWireChangeBucket(wireChangesByMap, a.MapId).Added.Add(wire);
                powerChanged = true;
                stateMutated = true;
                ret.AddConnection = new SCD_FACTORY_OP_RET_ADD_CONNECTION { Index = wireIndex };
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.DelConnection:
            {
                var d = req.DelConnection;
                var wire = chapter.Wires.FirstOrDefault(w => w.Index == d.Index && (d.MapId == 0 || w.MapId == d.MapId))
                           ?? chapter.Wires.FirstOrDefault(w => w.Index == d.Index);
                if (wire is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Wire {d.Index} not found.";
                }
                else
                {
                    chapter.Wires.Remove(wire);
                    GetWireChangeBucket(wireChangesByMap, wire.MapId).Removed.Add(wire.Index);
                    powerChanged = true;
                    stateMutated = true;
                }
                ret.DelConnection = new SCD_FACTORY_OP_RET_DEL_CONNECTION();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemDepotToCache:
            {
                var m = req.MoveItemDepotToCache;
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null || string.IsNullOrWhiteSpace(m.ItemId))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target cache component or item_id not found.";
                    ret.MoveItemDepotToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_DEPOT_TO_CACHE();
                    break;
                }

                var facAvail = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, m.ItemId);
                var useFactoryDepot = facAvail > 0;
                var available = useFactoryDepot
                    ? facAvail
                    : _inventory.GetItemCount(ctx.Player, m.ItemId);

                if (available <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Item '{m.ItemId}' not available in depot.";
                    ret.MoveItemDepotToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_DEPOT_TO_CACHE();
                    break;
                }

                var moveCount = ComputeDepotMoveCount(ctx.Assets, m.ItemId, available, m.Mode);
                if (useFactoryDepot)
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, m.ItemId, -moveCount, ct);
                else
                    await _inventory.AddStackableItemAsync(ctx.Player, ctx, m.ItemId, -moveCount, ct: ct);

                AddToNodeCache(node, m.ItemId, moveCount);
                if (node.NodeType == NodeTypeBurnPower && CreditBatteryBurnEnergy(node, m.ItemId, moveCount))
                    powerChanged = true;
                modifiedNodes.Add(node);
                stateMutated = true;

                ret.MoveItemDepotToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_DEPOT_TO_CACHE
                {
                    ToComponentId = node.PrimaryComponentId + 1,
                    ToGridIndex = m.CacheGridIndex
                };
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemCacheToDepot:
            {
                var m = req.MoveItemCacheToDepot;
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Cache component {m.ComponentId} not found.";
                    ret.MoveItemCacheToDepot = new SCD_FACTORY_OP_RET_MOVE_ITEM_CACHE_TO_DEPOT();
                    break;
                }

                var movedAny = false;
                if (!string.IsNullOrWhiteSpace(m.ItemId))
                {
                    if (node.CacheItems.TryGetValue(m.ItemId, out var count) && count > 0)
                    {
                        var moveCount = (!m.All && m.Mode == ITEM_MOVE_MODE.HalfGrid)
                            ? Math.Max(1, count / 2)
                            : count;
                        RemoveFromNodeCache(node, m.ItemId, moveCount);
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, m.ItemId, moveCount, ct);
                        movedAny = true;
                    }
                    else
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Item '{m.ItemId}' not found in node cache.";
                    }
                }
                else if (node.CacheItems.Count > 0)
                {
                    var snapshot = node.CacheItems.ToList();
                    foreach (var (itemId, count) in snapshot)
                    {
                        if (count <= 0) continue;
                        RemoveFromNodeCache(node, itemId, count);
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);
                        movedAny = true;
                        if (!m.All) break;
                    }
                }

                if (movedAny)
                {
                    if (node.NodeType == NodeTypeBurnPower)
                        powerChanged = true;
                    modifiedNodes.Add(node);
                    stateMutated = true;
                }
                ret.MoveItemCacheToDepot = new SCD_FACTORY_OP_RET_MOVE_ITEM_CACHE_TO_DEPOT();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemBagToCache:
            {
                var m = req.MoveItemBagToCache;
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null ||
                    !ctx.Player.ItemBag.BagGrids.TryGetValue(m.GridIndex, out var grid) ||
                    string.IsNullOrWhiteSpace(grid.Id) ||
                    grid.Count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target cache component or bag grid not found.";
                    ret.MoveItemBagToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_BAG_TO_CACHE();
                    break;
                }

                var moveCount = m.Mode == ITEM_MOVE_MODE.HalfGrid
                    ? Math.Max(1, grid.Count / 2)
                    : grid.Count;
                var itemId = grid.Id;
                grid.Count -= moveCount;

                var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
                if (grid.Count <= 0)
                {
                    ctx.Player.ItemBag.BagGrids.Remove(m.GridIndex);
                    bagMod.DelList.Add(m.GridIndex);
                }
                else
                {
                    bagMod.Grids.Add(new SCD_ITEM_GRID
                    {
                        GridIndex = grid.GridIndex,
                        Id = grid.Id,
                        Count = grid.Count
                    });
                }

                await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
                {
                    ScopeName = 1,
                    CurrentChapterId = chapterId,
                    Bag = bagMod
                }, ct);

                AddToNodeCache(node, itemId, moveCount);
                if (node.NodeType == NodeTypeBurnPower && CreditBatteryBurnEnergy(node, itemId, moveCount))
                    powerChanged = true;
                modifiedNodes.Add(node);
                stateMutated = true;

                ret.MoveItemBagToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_BAG_TO_CACHE
                {
                    ToComponentId = node.PrimaryComponentId + 1,
                    ToGridIndex = m.CacheGridIndex
                };
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemCacheToBag:
            {
                var m = req.MoveItemCacheToBag;
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                var cacheToBagRet = new SCD_FACTORY_OP_RET_MOVE_ITEM_CACHE_TO_BAG();
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Cache component {m.ComponentId} not found.";
                    ret.MoveItemCacheToBag = cacheToBagRet;
                    break;
                }

                var itemsToMove = new List<(string ItemId, int Count)>();
                if (!string.IsNullOrWhiteSpace(m.ItemId))
                {
                    if (node.CacheItems.TryGetValue(m.ItemId, out var count) && count > 0)
                    {
                        var moveCount = (!m.All && m.Mode == ITEM_MOVE_MODE.HalfGrid)
                            ? Math.Max(1, count / 2)
                            : count;
                        itemsToMove.Add((m.ItemId, moveCount));
                    }
                    else
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Item '{m.ItemId}' not found in node cache.";
                    }
                }
                else if (node.CacheItems.Count > 0)
                {
                    var snapshot = node.CacheItems.Where(kv => kv.Value > 0).ToList();
                    if (m.All)
                    {
                        foreach (var (id, count) in snapshot)
                            itemsToMove.Add((id, count));
                    }
                    else if (snapshot.Count > 0)
                    {
                        var idx = m.CacheGridIndex >= 0 && m.CacheGridIndex < snapshot.Count ? m.CacheGridIndex : 0;
                        var (id, count) = snapshot[idx];
                        var moveCount = m.Mode == ITEM_MOVE_MODE.HalfGrid ? Math.Max(1, count / 2) : count;
                        itemsToMove.Add((id, moveCount));
                    }
                }

                if (itemsToMove.Count > 0)
                {
                    var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
                    var touchedIndices = new HashSet<int>();
                    var preferredIndex = m.GridIndex;

                    foreach (var (itemId, count) in itemsToMove)
                    {
                        var targetGrid = TryAddToBagGrid(ctx.Player.ItemBag, itemId, count, preferredIndex);
                        preferredIndex = -1; // Only apply preferred grid index to the first item
                        if (targetGrid is not null)
                        {
                            RemoveFromNodeCache(node, itemId, count);
                            touchedIndices.Add(targetGrid.GridIndex);
                        }
                        else
                        {
                            // Bag full: overflow safely to factory depot rather than losing items
                            RemoveFromNodeCache(node, itemId, count);
                            await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);
                        }
                    }

                    if (touchedIndices.Count > 0)
                    {
                        foreach (var idx in touchedIndices.OrderBy(i => i))
                        {
                            var g = ctx.Player.ItemBag.BagGrids[idx];
                            bagMod.Grids.Add(new SCD_ITEM_GRID
                            {
                                GridIndex = g.GridIndex,
                                Id = g.Id,
                                Count = g.Count
                            });
                            cacheToBagRet.ToGridIndex.Add(idx);
                        }

                        await ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
                        {
                            ScopeName = 1,
                            CurrentChapterId = chapterId,
                            Bag = bagMod
                        }, ct);
                    }

                    if (node.NodeType == NodeTypeBurnPower)
                        powerChanged = true;
                    modifiedNodes.Add(node);
                    stateMutated = true;
                }

                ret.MoveItemCacheToBag = cacheToBagRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemCacheToCache:
            {
                var m = req.MoveItemCacheToCache;
                var fromNode = FindNodeByComponentOrNodeId(chapter, m.FromComponentId);
                var toNode = FindNodeByComponentOrNodeId(chapter, m.ToComponentId);
                if (fromNode is null || toNode is null || string.IsNullOrWhiteSpace(m.ItemId) ||
                    !fromNode.CacheItems.TryGetValue(m.ItemId, out var count) || count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Source or destination cache invalid.";
                }
                else
                {
                    RemoveFromNodeCache(fromNode, m.ItemId, count);
                    AddToNodeCache(toNode, m.ItemId, count);
                    if (fromNode.NodeType == NodeTypeBurnPower)
                        powerChanged = true;
                    if (toNode.NodeType == NodeTypeBurnPower && CreditBatteryBurnEnergy(toNode, m.ItemId, count))
                        powerChanged = true;
                    modifiedNodes.Add(fromNode);
                    if (!ReferenceEquals(fromNode, toNode))
                        modifiedNodes.Add(toNode);
                    stateMutated = true;
                }
                ret.MoveItemCacheToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_CACHE_TO_CACHE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.TakeOutFluidFromLiquidBody:
            {
                var reqOp = req.TakeOutFluidFromLiquidBody;
                var opRet = new SCD_FACTORY_OP_RET_TAKE_OUT_FLUID_FROM_LIQUID_BODY
                {
                    Ret = RET_FLUID_WITH_LIQUID_BODY.None
                };

                var liquidId = ResolveLiquidBodyItemId(chapter, reqOp.LiquidBodyInstKey);
                var touchedIndices = new HashSet<int>();
                var deletedIndices = new HashSet<int>();
                var costBottles = new Dictionary<string, int>(StringComparer.Ordinal);
                var gainBottles = new Dictionary<string, int>(StringComparer.Ordinal);
                var totalProcessed = 0;
                var totalLiquid = 0;
                var partialByBag = false;

                foreach (var bundle in reqOp.BottleItems)
                {
                    if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                        continue;
                    if (!TryResolveFilledBottleId(bundle.Id, liquidId, out var filledBottleId, out var capacity))
                        continue;

                    var available = CountItemInBag(ctx.Player.ItemBag, bundle.Id);
                    var desired = Math.Min(bundle.Count, available);
                    if (desired <= 0)
                        continue;

                    var targetMaxStack = GetMaxBackpackStack(filledBottleId, ctx.Assets);
                    var fillable = ComputeMaxConvertibleInBag(
                        ctx.Player.ItemBag,
                        bundle.Id,
                        filledBottleId,
                        desired,
                        targetMaxStack);
                    if (fillable < desired)
                        partialByBag = true;
                    if (fillable <= 0)
                        continue;

                    var consumed = ConsumeItemFromBag(
                        ctx.Player.ItemBag,
                        bundle.Id,
                        fillable,
                        touchedIndices,
                        deletedIndices);
                    if (consumed <= 0)
                        continue;

                    var added = AddItemToBagRespectingStack(
                        ctx.Player.ItemBag,
                        filledBottleId,
                        consumed,
                        targetMaxStack,
                        touchedIndices,
                        deletedIndices);
                    if (added < consumed)
                        partialByBag = true;

                    costBottles[bundle.Id] = costBottles.GetValueOrDefault(bundle.Id) + consumed;
                    gainBottles[filledBottleId] = gainBottles.GetValueOrDefault(filledBottleId) + added;
                    totalProcessed += consumed;
                    totalLiquid += consumed * capacity;
                }

                if (touchedIndices.Count > 0 || deletedIndices.Count > 0)
                {
                    await SendBagGridDeltaAsync(ctx, chapterId, touchedIndices, deletedIndices, ct);
                    stateMutated = true;
                }

                foreach (var (id, cnt) in costBottles)
                    opRet.CostBottleItems.Add(new ITEM_BUNDLE { Id = id, Count = cnt });
                foreach (var (id, cnt) in gainBottles)
                    opRet.GainBottleWaterItems.Add(new ITEM_BUNDLE { Id = id, Count = cnt });
                opRet.CostLiquid = totalLiquid;
                opRet.Ret = totalProcessed <= 0
                    ? RET_FLUID_WITH_LIQUID_BODY.None
                    : (partialByBag ? RET_FLUID_WITH_LIQUID_BODY.PartialByBag : RET_FLUID_WITH_LIQUID_BODY.Ok);

                ret.TakeOutFluidFromLiquidBody = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.PutInFluidToLiquidBody:
            {
                var reqOp = req.PutInFluidToLiquidBody;
                var opRet = new SCD_FACTORY_OP_RET_PUT_IN_FLUID_TO_LIQUID_BODY
                {
                    Ret = RET_FLUID_WITH_LIQUID_BODY.None
                };

                var touchedIndices = new HashSet<int>();
                var deletedIndices = new HashSet<int>();
                var costBottles = new Dictionary<string, int>(StringComparer.Ordinal);
                var gainBottles = new Dictionary<string, int>(StringComparer.Ordinal);
                var totalProcessed = 0;
                var totalLiquid = 0;
                var partialByBag = false;

                foreach (var bundle in reqOp.BottleWaterItems)
                {
                    if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                        continue;
                    if (!TryResolveFullBottleInfo(bundle.Id, out var emptyBottleId, out _, out var capacity))
                        continue;

                    var available = CountItemInBag(ctx.Player.ItemBag, bundle.Id);
                    var desired = Math.Min(bundle.Count, available);
                    if (desired <= 0)
                        continue;

                    var targetMaxStack = GetMaxBackpackStack(emptyBottleId, ctx.Assets);
                    var convertible = ComputeMaxConvertibleInBag(
                        ctx.Player.ItemBag,
                        bundle.Id,
                        emptyBottleId,
                        desired,
                        targetMaxStack);
                    if (convertible < desired)
                        partialByBag = true;
                    if (convertible <= 0)
                        continue;

                    var consumed = ConsumeItemFromBag(
                        ctx.Player.ItemBag,
                        bundle.Id,
                        convertible,
                        touchedIndices,
                        deletedIndices);
                    if (consumed <= 0)
                        continue;

                    var added = AddItemToBagRespectingStack(
                        ctx.Player.ItemBag,
                        emptyBottleId,
                        consumed,
                        targetMaxStack,
                        touchedIndices,
                        deletedIndices);
                    if (added < consumed)
                        partialByBag = true;

                    costBottles[bundle.Id] = costBottles.GetValueOrDefault(bundle.Id) + consumed;
                    gainBottles[emptyBottleId] = gainBottles.GetValueOrDefault(emptyBottleId) + added;
                    totalProcessed += consumed;
                    totalLiquid += consumed * capacity;
                }

                if (touchedIndices.Count > 0 || deletedIndices.Count > 0)
                {
                    await SendBagGridDeltaAsync(ctx, chapterId, touchedIndices, deletedIndices, ct);
                    stateMutated = true;
                }

                foreach (var (id, cnt) in costBottles)
                    opRet.CostBottleWaterItems.Add(new ITEM_BUNDLE { Id = id, Count = cnt });
                foreach (var (id, cnt) in gainBottles)
                    opRet.GainBottleItems.Add(new ITEM_BUNDLE { Id = id, Count = cnt });
                opRet.GainLiquid = totalLiquid;
                opRet.Ret = totalProcessed <= 0
                    ? RET_FLUID_WITH_LIQUID_BODY.None
                    : (partialByBag ? RET_FLUID_WITH_LIQUID_BODY.PartialByBag : RET_FLUID_WITH_LIQUID_BODY.Ok);

                ret.PutInFluidToLiquidBody = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.FillingFluidComWithBag:
            {
                var f = req.FillingFluidComWithBag;
                var node = FindNodeByComponentOrNodeId(chapter, f.ComponentId);
                if (node is null ||
                    !ctx.Player.ItemBag.BagGrids.TryGetValue(f.BagGridIndex, out var grid) ||
                    string.IsNullOrWhiteSpace(grid.Id) ||
                    grid.Count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target fluid component or bag grid not found.";
                    ret.FillingFluidComWithBag = new SCD_FACTORY_OP_RET_FILLING_FLUID_COM_WITH_BAG();
                    break;
                }

                var touchedIndices = new HashSet<int>();
                var deletedIndices = new HashSet<int>();
                if (TryResolveFullBottleInfo(grid.Id, out var emptyBottleId, out var liquidId, out var capacity))
                {
                    var existingLiquid = FindNodeLiquidItemId(node);
                    if (!string.IsNullOrEmpty(existingLiquid) &&
                        !string.Equals(existingLiquid, liquidId, StringComparison.Ordinal))
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Fluid container already holds '{existingLiquid}', cannot mix '{liquidId}'.";
                    }
                    else
                    {
                        var qty = grid.Count;
                        grid.Id = emptyBottleId;
                        touchedIndices.Add(grid.GridIndex);
                        AddToNodeCache(node, liquidId, qty * capacity);
                        modifiedNodes.Add(node);
                        stateMutated = true;
                    }
                }
                else if (EmptyBottleSpecs.ContainsKey(grid.Id))
                {
                    var heldLiquid = FindNodeLiquidItemId(node);
                    if (string.IsNullOrEmpty(heldLiquid) ||
                        !node.CacheItems.TryGetValue(heldLiquid, out var availLiquid) ||
                        availLiquid <= 0 ||
                        !TryResolveFilledBottleId(grid.Id, heldLiquid, out var filledId, out var cap))
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "Fluid container has no compatible liquid to take out.";
                    }
                    else
                    {
                        var maxByLiquid = availLiquid / Math.Max(1, cap);
                        var desired = Math.Min(grid.Count, maxByLiquid);
                        var targetMaxStack = GetMaxBackpackStack(filledId, ctx.Assets);
                        var fillable = desired > 0
                            ? ComputeMaxSingleGridConvertibleInBag(ctx.Player.ItemBag, grid, filledId, desired, targetMaxStack)
                            : 0;
                        if (fillable <= 0)
                        {
                            ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                            ret.ErrMessage = "Insufficient fluid or bag space.";
                        }
                        else if (fillable == grid.Count && grid.Count <= targetMaxStack)
                        {
                            grid.Id = filledId;
                            touchedIndices.Add(grid.GridIndex);
                            RemoveFromNodeCache(node, heldLiquid, fillable * cap);
                            modifiedNodes.Add(node);
                            stateMutated = true;
                        }
                        else if (fillable == grid.Count)
                        {
                            var origCount = grid.Count;
                            var origId = grid.Id;
                            var origIdx = grid.GridIndex;
                            ctx.Player.ItemBag.BagGrids.Remove(origIdx);
                            deletedIndices.Add(origIdx);
                            var added = AddItemToBagRespectingStack(
                                ctx.Player.ItemBag,
                                filledId,
                                origCount,
                                targetMaxStack,
                                touchedIndices,
                                deletedIndices);
                            if (added < origCount)
                            {
                                var leftover = origCount - added;
                                if (!ctx.Player.ItemBag.BagGrids.ContainsKey(origIdx))
                                {
                                    ctx.Player.ItemBag.BagGrids[origIdx] = new BagGridRecord
                                    {
                                        GridIndex = origIdx,
                                        Id = origId,
                                        Count = leftover
                                    };
                                    deletedIndices.Remove(origIdx);
                                    touchedIndices.Add(origIdx);
                                }
                            }
                            if (added > 0)
                            {
                                RemoveFromNodeCache(node, heldLiquid, added * cap);
                                modifiedNodes.Add(node);
                                stateMutated = true;
                            }
                            else
                            {
                                ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                                ret.ErrMessage = "Insufficient fluid or bag space.";
                            }
                        }
                        else
                        {
                            var added = AddItemToBagRespectingStack(
                                ctx.Player.ItemBag,
                                filledId,
                                fillable,
                                targetMaxStack,
                                touchedIndices,
                                deletedIndices);
                            if (added <= 0)
                            {
                                ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                                ret.ErrMessage = "Insufficient fluid or bag space.";
                            }
                            else
                            {
                                grid.Count -= added;
                                touchedIndices.Add(grid.GridIndex);
                                RemoveFromNodeCache(node, heldLiquid, added * cap);
                                modifiedNodes.Add(node);
                                stateMutated = true;
                            }
                        }
                    }
                }
                else
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Item '{grid.Id}' is not a valid bottle.";
                }

                if (touchedIndices.Count > 0 || deletedIndices.Count > 0)
                    await SendBagGridDeltaAsync(ctx, chapterId, touchedIndices, deletedIndices, ct);

                ret.FillingFluidComWithBag = new SCD_FACTORY_OP_RET_FILLING_FLUID_COM_WITH_BAG();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.FillingFluidComWithDepot:
            {
                var f = req.FillingFluidComWithDepot;
                var node = FindNodeByComponentOrNodeId(chapter, f.ComponentId);
                if (node is null || string.IsNullOrWhiteSpace(f.ItemId))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target fluid component or item_id not found.";
                    ret.FillingFluidComWithDepot = new SCD_FACTORY_OP_RET_FILLING_FLUID_COM_WITH_DEPOT();
                    break;
                }

                var avail = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, f.ItemId);
                if (avail <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Item '{f.ItemId}' not available in factory depot.";
                    ret.FillingFluidComWithDepot = new SCD_FACTORY_OP_RET_FILLING_FLUID_COM_WITH_DEPOT();
                    break;
                }

                if (TryResolveFullBottleInfo(f.ItemId, out var emptyId, out var liquidId, out var cap))
                {
                    var existingLiquid = FindNodeLiquidItemId(node);
                    if (!string.IsNullOrEmpty(existingLiquid) &&
                        !string.Equals(existingLiquid, liquidId, StringComparison.Ordinal))
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Fluid container already holds '{existingLiquid}', cannot mix '{liquidId}'.";
                    }
                    else
                    {
                        var qty = Math.Min(avail, DefaultBottleStackLimit);
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, f.ItemId, -qty, ct);
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, emptyId, qty, ct);
                        AddToNodeCache(node, liquidId, qty * cap);
                        modifiedNodes.Add(node);
                        stateMutated = true;
                    }
                }
                else if (EmptyBottleSpecs.ContainsKey(f.ItemId))
                {
                    var heldLiquid = FindNodeLiquidItemId(node);
                    if (string.IsNullOrEmpty(heldLiquid) ||
                        !node.CacheItems.TryGetValue(heldLiquid, out var availLiquid) ||
                        availLiquid <= 0 ||
                        !TryResolveFilledBottleId(f.ItemId, heldLiquid, out var filledId, out var fillCap))
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "Fluid container has no compatible liquid to take out.";
                    }
                    else
                    {
                        var qty = Math.Min(Math.Min(avail, DefaultBottleStackLimit), availLiquid / Math.Max(1, fillCap));
                        if (qty <= 0)
                        {
                            ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                            ret.ErrMessage = "Insufficient fluid in container.";
                        }
                        else
                        {
                            await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, f.ItemId, -qty, ct);
                            await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, filledId, qty, ct);
                            RemoveFromNodeCache(node, heldLiquid, qty * fillCap);
                            modifiedNodes.Add(node);
                            stateMutated = true;
                        }
                    }
                }
                else
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Item '{f.ItemId}' is not a valid bottle.";
                }

                ret.FillingFluidComWithDepot = new SCD_FACTORY_OP_RET_FILLING_FLUID_COM_WITH_DEPOT();
                break;
            }

            // -----------------------------------------------------------------
            // Grid Box / Storage Ops (6)
            // -----------------------------------------------------------------

            case CS_FACTORY_OP.OpPayloadOneofCase.GridBoxInnerMove:
            {
                var m = req.GridBoxInnerMove;
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"GridBox component {m.ComponentId} not found.";
                    ret.GridBoxInnerMove = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_MOVE();
                    break;
                }

                var capacity = GetGridBoxCapacity(node);
                if (m.FromIndex < 0 || m.FromIndex >= capacity ||
                    m.ToIndex < 0 || m.ToIndex >= capacity ||
                    m.FromIndex == m.ToIndex)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Invalid GridBox slot indices ({m.FromIndex} -> {m.ToIndex}).";
                    ret.GridBoxInnerMove = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_MOVE();
                    break;
                }

                var slots = EnsureGridBoxSlots(node);
                if (!slots.TryGetValue(m.FromIndex, out var src) || string.IsNullOrWhiteSpace(src.Id) || src.Count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Source GridBox slot {m.FromIndex} is empty.";
                    ret.GridBoxInnerMove = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_MOVE();
                    break;
                }

                if (!slots.TryGetValue(m.ToIndex, out var dst) || string.IsNullOrWhiteSpace(dst.Id) || dst.Count <= 0)
                {
                    slots[m.ToIndex] = new FactoryGridSlotRecord { Id = src.Id, Count = src.Count };
                    slots.Remove(m.FromIndex);
                }
                else if (string.Equals(dst.Id, src.Id, StringComparison.Ordinal))
                {
                    var stackCap = GetMaxBackpackStack(src.Id, ctx.Assets);
                    var space = Math.Max(0, stackCap - dst.Count);
                    if (space > 0)
                    {
                        var add = Math.Min(space, src.Count);
                        dst.Count += add;
                        src.Count -= add;
                        if (src.Count <= 0)
                            slots.Remove(m.FromIndex);
                    }
                    else
                    {
                        (slots[m.FromIndex], slots[m.ToIndex]) = (dst, src);
                    }
                }
                else
                {
                    (slots[m.FromIndex], slots[m.ToIndex]) = (dst, src);
                }

                modifiedNodes.Add(node);
                stateMutated = true;
                ret.GridBoxInnerMove = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_MOVE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.GridBoxInnerSplit:
            {
                var s = req.GridBoxInnerSplit;
                var node = FindNodeByComponentOrNodeId(chapter, s.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"GridBox component {s.ComponentId} not found.";
                    ret.GridBoxInnerSplit = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_SPLIT();
                    break;
                }

                var capacity = GetGridBoxCapacity(node);
                if (s.FromIndex < 0 || s.FromIndex >= capacity ||
                    s.ToIndex < 0 || s.ToIndex >= capacity ||
                    s.FromIndex == s.ToIndex ||
                    s.Count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Invalid GridBox split parameters ({s.FromIndex} -> {s.ToIndex}, count={s.Count}).";
                    ret.GridBoxInnerSplit = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_SPLIT();
                    break;
                }

                var slots = EnsureGridBoxSlots(node);
                if (!slots.TryGetValue(s.FromIndex, out var src) ||
                    string.IsNullOrWhiteSpace(src.Id) ||
                    src.Count < s.Count)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Source GridBox slot has insufficient items to split.";
                    ret.GridBoxInnerSplit = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_SPLIT();
                    break;
                }

                var stackCap = GetMaxBackpackStack(src.Id, ctx.Assets);
                if (slots.TryGetValue(s.ToIndex, out var dst) && !string.IsNullOrWhiteSpace(dst.Id) && dst.Count > 0)
                {
                    if (!string.Equals(dst.Id, src.Id, StringComparison.Ordinal) ||
                        (long)dst.Count + s.Count > stackCap)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "Destination GridBox slot cannot accept split items.";
                        ret.GridBoxInnerSplit = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_SPLIT();
                        break;
                    }

                    dst.Count += s.Count;
                }
                else
                {
                    if (s.Count > stackCap)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Split count {s.Count} exceeds stack limit {stackCap}.";
                        ret.GridBoxInnerSplit = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_SPLIT();
                        break;
                    }

                    slots[s.ToIndex] = new FactoryGridSlotRecord { Id = src.Id, Count = s.Count };
                }

                src.Count -= s.Count;
                if (src.Count <= 0)
                    slots.Remove(s.FromIndex);

                modifiedNodes.Add(node);
                stateMutated = true;
                ret.GridBoxInnerSplit = new SCD_FACTORY_OP_RET_GRID_BOX_INNER_SPLIT();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemBagToGridBox:
            {
                var m = req.MoveItemBagToGridBox;
                var opRet = new SCD_FACTORY_OP_RET_MOVE_ITEM_BAG_TO_GRID_BOX();
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"GridBox component {m.ComponentId} not found.";
                    ret.MoveItemBagToGridBox = opRet;
                    break;
                }

                var capacity = GetGridBoxCapacity(node);
                if (m.BagGridIndex < 0 || m.BagGridIndex >= DefaultBagGridLimit ||
                    m.GridBoxIndex < -1 || m.GridBoxIndex >= capacity ||
                    !ctx.Player.ItemBag.BagGrids.TryGetValue(m.BagGridIndex, out var bagGrid) ||
                    string.IsNullOrWhiteSpace(bagGrid.Id) ||
                    bagGrid.Count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid bag grid or target GridBox index.";
                    ret.MoveItemBagToGridBox = opRet;
                    break;
                }

                var slots = EnsureGridBoxSlots(node);
                var itemId = bagGrid.Id;
                var stackCap = GetMaxBackpackStack(itemId, ctx.Assets);
                var touchedBag = new HashSet<int>();
                var deletedBag = new HashSet<int>();
                var touchedBox = new HashSet<int>();

                if (m.Mode is ITEM_MOVE_MODE.Normal or ITEM_MOVE_MODE.Grid &&
                    m.GridBoxIndex >= 0 &&
                    slots.TryGetValue(m.GridBoxIndex, out var occupiedBox) &&
                    !string.IsNullOrWhiteSpace(occupiedBox.Id) &&
                    occupiedBox.Count > 0 &&
                    !string.Equals(occupiedBox.Id, itemId, StringComparison.Ordinal))
                {
                    // Direct 1:1 slot swap between bag grid and occupied GridBox slot
                    var prevBoxId = occupiedBox.Id;
                    var prevBoxCount = occupiedBox.Count;
                    slots[m.GridBoxIndex] = new FactoryGridSlotRecord { Id = itemId, Count = bagGrid.Count };
                    bagGrid.Id = prevBoxId;
                    bagGrid.Count = prevBoxCount;
                    touchedBag.Add(bagGrid.GridIndex);
                    touchedBox.Add(m.GridBoxIndex);
                }
                else if (m.Mode is ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch)
                {
                    var sourceBagIndices = ctx.Player.ItemBag.BagGrids.Values
                        .Where(g => g.Count > 0 && string.Equals(g.Id, itemId, StringComparison.Ordinal))
                        .OrderBy(g => g.GridIndex == m.BagGridIndex ? -1 : g.GridIndex)
                        .Select(g => g.GridIndex)
                        .ToList();

                    var totalAvail = sourceBagIndices.Sum(idx => (long)ctx.Player.ItemBag.BagGrids[idx].Count);
                    var desired = (int)Math.Min(totalAvail, int.MaxValue);
                    var added = AddItemToGridBox(slots, capacity, itemId, desired, stackCap, m.GridBoxIndex, touchedBox);
                    if (added <= 0)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "GridBox has no available space.";
                        ret.MoveItemBagToGridBox = opRet;
                        break;
                    }

                    var remaining = added;
                    foreach (var idx in sourceBagIndices)
                    {
                        if (remaining <= 0) break;
                        var g = ctx.Player.ItemBag.BagGrids[idx];
                        var take = Math.Min(g.Count, remaining);
                        g.Count -= take;
                        remaining -= take;
                        if (g.Count <= 0)
                        {
                            ctx.Player.ItemBag.BagGrids.Remove(idx);
                            deletedBag.Add(idx);
                        }
                        else
                        {
                            touchedBag.Add(idx);
                        }
                    }
                }
                else
                {
                    if (m.Mode == ITEM_MOVE_MODE.HalfGrid &&
                        m.GridBoxIndex >= 0 &&
                        slots.TryGetValue(m.GridBoxIndex, out var occ) &&
                        !string.IsNullOrWhiteSpace(occ.Id) &&
                        occ.Count > 0 &&
                        !string.Equals(occ.Id, itemId, StringComparison.Ordinal))
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "Target GridBox slot is occupied by a different item.";
                        ret.MoveItemBagToGridBox = opRet;
                        break;
                    }

                    var desired = m.Mode == ITEM_MOVE_MODE.HalfGrid
                        ? Math.Max(1, bagGrid.Count / 2)
                        : bagGrid.Count;
                    var added = AddItemToGridBox(slots, capacity, itemId, desired, stackCap, m.GridBoxIndex, touchedBox);
                    if (added <= 0)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "GridBox has no available space.";
                        ret.MoveItemBagToGridBox = opRet;
                        break;
                    }

                    bagGrid.Count -= added;
                    if (bagGrid.Count <= 0)
                    {
                        ctx.Player.ItemBag.BagGrids.Remove(m.BagGridIndex);
                        deletedBag.Add(m.BagGridIndex);
                    }
                    else
                    {
                        touchedBag.Add(m.BagGridIndex);
                    }
                }

                await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
                modifiedNodes.Add(node);
                stateMutated = true;

                opRet.ToComponentId = ResolveGridBoxComponentId(node);
                opRet.ToGridIndex.AddRange(touchedBox.OrderBy(i => i));
                ret.MoveItemBagToGridBox = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemGridBoxToBag:
            {
                var m = req.MoveItemGridBoxToBag;
                var opRet = new SCD_FACTORY_OP_RET_MOVE_ITEM_GRID_BOX_TO_BAG();
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"GridBox component {m.ComponentId} not found.";
                    ret.MoveItemGridBoxToBag = opRet;
                    break;
                }

                var capacity = GetGridBoxCapacity(node);
                var slots = EnsureGridBoxSlots(node);
                if (m.GridBoxIndex < 0 || m.GridBoxIndex >= capacity ||
                    m.BagGridIndex < -1 || m.BagGridIndex >= DefaultBagGridLimit ||
                    !slots.TryGetValue(m.GridBoxIndex, out var boxSlot) ||
                    string.IsNullOrWhiteSpace(boxSlot.Id) ||
                    boxSlot.Count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid GridBox slot or target bag index.";
                    ret.MoveItemGridBoxToBag = opRet;
                    break;
                }

                var itemId = boxSlot.Id;
                var stackCap = GetMaxBackpackStack(itemId, ctx.Assets);
                var touchedBag = new HashSet<int>();
                var deletedBag = new HashSet<int>();

                if (m.Mode is ITEM_MOVE_MODE.Normal or ITEM_MOVE_MODE.Grid &&
                    m.BagGridIndex >= 0 &&
                    ctx.Player.ItemBag.BagGrids.TryGetValue(m.BagGridIndex, out var occupiedBag) &&
                    !string.IsNullOrWhiteSpace(occupiedBag.Id) &&
                    occupiedBag.Count > 0 &&
                    !string.Equals(occupiedBag.Id, itemId, StringComparison.Ordinal))
                {
                    var prevBagId = occupiedBag.Id;
                    var prevBagCount = occupiedBag.Count;
                    occupiedBag.Id = itemId;
                    occupiedBag.Count = boxSlot.Count;
                    slots[m.GridBoxIndex] = new FactoryGridSlotRecord { Id = prevBagId, Count = prevBagCount };
                    touchedBag.Add(occupiedBag.GridIndex);
                }
                else
                {
                    var sourceBoxIndices = m.Mode is ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch
                        ? slots.Where(kv => kv.Value.Count > 0 && string.Equals(kv.Value.Id, itemId, StringComparison.Ordinal))
                            .OrderBy(kv => kv.Key == m.GridBoxIndex ? -1 : kv.Key)
                            .Select(kv => kv.Key)
                            .ToList()
                        : [m.GridBoxIndex];

                    var desired = m.Mode == ITEM_MOVE_MODE.HalfGrid
                        ? Math.Max(1, boxSlot.Count / 2)
                        : (int)Math.Min(sourceBoxIndices.Sum(idx => (long)slots[idx].Count), int.MaxValue);

                    var added = AddItemToBagPreferred(
                        ctx.Player.ItemBag,
                        itemId,
                        desired,
                        stackCap,
                        m.BagGridIndex,
                        touchedBag,
                        deletedBag);

                    if (added <= 0)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = "Bag has no available space.";
                        ret.MoveItemGridBoxToBag = opRet;
                        break;
                    }

                    var remaining = added;
                    foreach (var idx in sourceBoxIndices)
                    {
                        if (remaining <= 0) break;
                        var s = slots[idx];
                        var take = Math.Min(s.Count, remaining);
                        s.Count -= take;
                        remaining -= take;
                        if (s.Count <= 0)
                            slots.Remove(idx);
                    }
                }

                await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
                modifiedNodes.Add(node);
                stateMutated = true;

                opRet.ToGridIndex.AddRange(touchedBag.OrderBy(i => i));
                ret.MoveItemGridBoxToBag = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemDepotToGridBox:
            {
                var m = req.MoveItemDepotToGridBox;
                var opRet = new SCD_FACTORY_OP_RET_MOVE_ITEM_DEPOT_TO_GRID_BOX();
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null || string.IsNullOrWhiteSpace(m.ItemId))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target GridBox component or item_id not found.";
                    ret.MoveItemDepotToGridBox = opRet;
                    break;
                }

                var capacity = GetGridBoxCapacity(node);
                if (m.GridBoxIndex < -1 || m.GridBoxIndex >= capacity)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"GridBox index {m.GridBoxIndex} out of range.";
                    ret.MoveItemDepotToGridBox = opRet;
                    break;
                }

                var facAvail = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, m.ItemId);
                var useFactoryDepot = facAvail > 0;
                var available = useFactoryDepot
                    ? facAvail
                    : _inventory.GetItemCount(ctx.Player, m.ItemId);

                if (available <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Item '{m.ItemId}' not available in depot.";
                    ret.MoveItemDepotToGridBox = opRet;
                    break;
                }

                var slots = EnsureGridBoxSlots(node);
                if (m.GridBoxIndex >= 0 &&
                    m.Mode is not (ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch) &&
                    slots.TryGetValue(m.GridBoxIndex, out var occ) &&
                    !string.IsNullOrWhiteSpace(occ.Id) &&
                    occ.Count > 0 &&
                    !string.Equals(occ.Id, m.ItemId, StringComparison.Ordinal))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Target GridBox slot is occupied by a different item.";
                    ret.MoveItemDepotToGridBox = opRet;
                    break;
                }

                var stackCap = GetMaxBackpackStack(m.ItemId, ctx.Assets);
                var desired = m.Mode switch
                {
                    ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch => available,
                    ITEM_MOVE_MODE.HalfGrid => Math.Max(1, Math.Min(available, stackCap) / 2),
                    _ => Math.Min(available, stackCap)
                };

                var touchedBox = new HashSet<int>();
                var added = AddItemToGridBox(slots, capacity, m.ItemId, desired, stackCap, m.GridBoxIndex, touchedBox);
                if (added <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "GridBox has no available space.";
                    ret.MoveItemDepotToGridBox = opRet;
                    break;
                }

                if (useFactoryDepot)
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, m.ItemId, -added, ct);
                else
                    await _inventory.AddStackableItemAsync(ctx.Player, ctx, m.ItemId, -added, ct: ct);

                modifiedNodes.Add(node);
                stateMutated = true;

                opRet.ToComponentId = ResolveGridBoxComponentId(node);
                opRet.ToGridIndex.AddRange(touchedBox.OrderBy(i => i));
                ret.MoveItemDepotToGridBox = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemGridBoxToDepot:
            {
                var m = req.MoveItemGridBoxToDepot;
                var opRet = new SCD_FACTORY_OP_RET_MOVE_ITEM_GRID_BOX_TO_DEPOT();
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"GridBox component {m.ComponentId} not found.";
                    ret.MoveItemGridBoxToDepot = opRet;
                    break;
                }

                var capacity = GetGridBoxCapacity(node);
                var slots = EnsureGridBoxSlots(node);
                var toTransfer = new List<(int SlotIndex, string ItemId, int Count)>();

                if (m.GridBoxIndex == -1 && m.Mode is ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch)
                {
                    foreach (var (idx, slot) in slots.OrderBy(kv => kv.Key))
                    {
                        if (!string.IsNullOrWhiteSpace(slot.Id) && slot.Count > 0)
                            toTransfer.Add((idx, slot.Id, slot.Count));
                    }
                }
                else
                {
                    if (m.GridBoxIndex < 0 || m.GridBoxIndex >= capacity ||
                        !slots.TryGetValue(m.GridBoxIndex, out var slot) ||
                        string.IsNullOrWhiteSpace(slot.Id) ||
                        slot.Count <= 0)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"GridBox slot {m.GridBoxIndex} is invalid or empty.";
                        ret.MoveItemGridBoxToDepot = opRet;
                        break;
                    }

                    if (m.Mode is ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch)
                    {
                        var targetId = slot.Id;
                        foreach (var (idx, s) in slots.OrderBy(kv => kv.Key))
                        {
                            if (s.Count > 0 && string.Equals(s.Id, targetId, StringComparison.Ordinal))
                                toTransfer.Add((idx, s.Id, s.Count));
                        }
                    }
                    else
                    {
                        var count = m.Mode == ITEM_MOVE_MODE.HalfGrid
                            ? Math.Max(1, slot.Count / 2)
                            : slot.Count;
                        toTransfer.Add((m.GridBoxIndex, slot.Id, count));
                    }
                }

                if (toTransfer.Count == 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "GridBox has no items to transfer.";
                    ret.MoveItemGridBoxToDepot = opRet;
                    break;
                }

                var totalsByItem = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (idx, itemId, count) in toTransfer)
                {
                    var s = slots[idx];
                    s.Count -= count;
                    if (s.Count <= 0)
                        slots.Remove(idx);
                    totalsByItem[itemId] = (int)Math.Min(int.MaxValue, (long)totalsByItem.GetValueOrDefault(itemId) + count);
                }

                foreach (var (itemId, count) in totalsByItem)
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);

                modifiedNodes.Add(node);
                stateMutated = true;
                ret.MoveItemGridBoxToDepot = opRet;
                break;
            }

            // -----------------------------------------------------------------
            // Logistics / Cache / Battery Ops (5)
            // -----------------------------------------------------------------

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveItemConveyorToBag:
            {
                var m = req.MoveItemConveyorToBag;
                var node = FindNodeByComponentOrNodeId(chapter, m.ComponentId);
                if (node is null || (!m.All && m.Index < 0))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid conveyor component or index.";
                    ret.MoveItemConveyorToBag = new SCD_FACTORY_OP_RET_MOVE_ITEM_CONVEYOR_TO_BAG();
                    break;
                }

                var touchedBag = new HashSet<int>();
                var deletedBag = new HashSet<int>();
                var movedAny = false;

                if (node.ConveyorItems is { Count: > 0 })
                {
                    var targetIndices = m.All
                        ? node.ConveyorItems.Keys.OrderBy(k => k).ToList()
                        : (node.ConveyorItems.ContainsKey(m.Index) ? [m.Index] : new List<int>());

                    if (targetIndices.Count == 0)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"No item at conveyor index {m.Index}.";
                        ret.MoveItemConveyorToBag = new SCD_FACTORY_OP_RET_MOVE_ITEM_CONVEYOR_TO_BAG();
                        break;
                    }

                    foreach (var idx in targetIndices)
                    {
                        var slot = node.ConveyorItems[idx];
                        if (string.IsNullOrWhiteSpace(slot.Id) || slot.Count <= 0) continue;
                        var added = AddItemToBagRespectingStack(
                            ctx.Player.ItemBag,
                            slot.Id,
                            slot.Count,
                            GetMaxBackpackStack(slot.Id, ctx.Assets),
                            touchedBag,
                            deletedBag);
                        if (added <= 0) continue;

                        slot.Count -= added;
                        if (slot.Count <= 0)
                            node.ConveyorItems.Remove(idx);
                        movedAny = true;
                    }
                }
                else if (node.CacheItems.Count > 0)
                {
                    var snapshot = node.CacheItems.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
                    var entries = m.All
                        ? snapshot
                        : (m.Index < snapshot.Count ? [snapshot[m.Index]] : new List<KeyValuePair<string, int>>());

                    if (entries.Count == 0)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"No conveyor item at index {m.Index}.";
                        ret.MoveItemConveyorToBag = new SCD_FACTORY_OP_RET_MOVE_ITEM_CONVEYOR_TO_BAG();
                        break;
                    }

                    foreach (var (itemId, count) in entries)
                    {
                        var added = AddItemToBagRespectingStack(
                            ctx.Player.ItemBag,
                            itemId,
                            count,
                            GetMaxBackpackStack(itemId, ctx.Assets),
                            touchedBag,
                            deletedBag);
                        if (added <= 0) continue;
                        RemoveFromNodeCache(node, itemId, added);
                        movedAny = true;
                    }
                }
                else
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Conveyor has no items to collect.";
                    ret.MoveItemConveyorToBag = new SCD_FACTORY_OP_RET_MOVE_ITEM_CONVEYOR_TO_BAG();
                    break;
                }

                if (!movedAny)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Bag has no space for conveyor items.";
                    ret.MoveItemConveyorToBag = new SCD_FACTORY_OP_RET_MOVE_ITEM_CONVEYOR_TO_BAG();
                    break;
                }

                await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.MoveItemConveyorToBag = new SCD_FACTORY_OP_RET_MOVE_ITEM_CONVEYOR_TO_BAG();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.MoveAllCacheOutItemToBag:
            {
                var m = req.MoveAllCacheOutItemToBag;
                var opRet = new SCD_FACTORY_OP_RET_MOVE_ALL_CACHE_OUT_ITEM_TO_BAG();
                var node = FindNodeById(chapter, m.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {m.NodeId} not found.";
                    ret.MoveAllCacheOutItemToBag = opRet;
                    break;
                }

                var snapshot = node.CacheItems
                    .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value > 0)
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .ToList();

                var touchedBag = new HashSet<int>();
                var deletedBag = new HashSet<int>();
                var depotOverflowIds = new HashSet<string>(StringComparer.Ordinal);

                foreach (var (itemId, count) in snapshot)
                {
                    RemoveFromNodeCache(node, itemId, count);

                    var addedToBag = AddItemToBagRespectingStack(
                        ctx.Player.ItemBag,
                        itemId,
                        count,
                        GetMaxBackpackStack(itemId, ctx.Assets),
                        touchedBag,
                        deletedBag);

                    var overflow = count - addedToBag;
                    if (overflow > 0)
                    {
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, overflow, ct);
                        depotOverflowIds.Add(itemId);
                    }
                }

                if (touchedBag.Count > 0 || deletedBag.Count > 0)
                {
                    await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
                    opRet.ToGridIndex.AddRange(touchedBag.OrderBy(i => i));
                }

                if (depotOverflowIds.Count > 0)
                    opRet.ToItemInDepot.AddRange(depotOverflowIds.OrderBy(id => id, StringComparer.Ordinal));

                if (snapshot.Count > 0)
                {
                    if (node.NodeType == NodeTypeBurnPower)
                        powerChanged = true;
                    modifiedNodes.Add(node);
                    stateMutated = true;
                }

                ret.MoveAllCacheOutItemToBag = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.QuickPutBattery:
            {
                var q = req.QuickPutBattery;
                var opRet = new SCD_FACTORY_OP_RET_QUICK_PUT_BATTERY();
                var node = FindNodeByComponentOrNodeId(chapter, q.ComId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Battery component {q.ComId} not found.";
                    ret.QuickPutBattery = opRet;
                    break;
                }

                if (node.NodeType != NodeTypeBurnPower)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {node.NodeId} ({node.TemplateId}) is not a burn-power generator.";
                    ret.QuickPutBattery = opRet;
                    break;
                }

                var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;
                var found = FindBestBatteryInInventory(ctx.Player, chapterId);
                string batteryId;
                int energyPerBattery;
                int available;
                int sourceKind; // 0=bag, 1=factoryDepot, 2=stackableDepot, 3=noConsumeSynthetic

                if (found.HasValue)
                {
                    (batteryId, energyPerBattery, available, sourceKind) = found.Value;
                }
                else if (noConsume)
                {
                    batteryId = "item_proc_battery_1";
                    energyPerBattery = 20;
                    available = 1;
                    sourceKind = 3;
                }
                else
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "No battery item available in bag or depot.";
                    ret.QuickPutBattery = opRet;
                    break;
                }

                var existingInCache = node.CacheItems.GetValueOrDefault(batteryId);
                var space = DefaultCacheStackLimit - existingInCache;
                if (space <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Battery buffer is full.";
                    ret.QuickPutBattery = opRet;
                    break;
                }

                var putCount = Math.Min(available, space);
                if (!noConsume)
                {
                    if (sourceKind == 0)
                    {
                        var touchedBag = new HashSet<int>();
                        var deletedBag = new HashSet<int>();
                        putCount = ConsumeItemFromBag(ctx.Player.ItemBag, batteryId, putCount, touchedBag, deletedBag);
                        if (touchedBag.Count > 0 || deletedBag.Count > 0)
                            await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
                    }
                    else if (sourceKind == 1)
                    {
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, batteryId, -putCount, ct);
                    }
                    else if (sourceKind == 2)
                    {
                        await _inventory.AddStackableItemAsync(ctx.Player, ctx, batteryId, -putCount, ct: ct);
                    }
                }

                if (putCount <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Failed to load battery.";
                    ret.QuickPutBattery = opRet;
                    break;
                }

                AddToNodeCache(node, batteryId, putCount);
                node.BatteryBurn ??= new FactoryBatteryBurnState();
                node.BatteryBurn.BurnItemId = batteryId;
                var addedEnergy = (long)putCount * energyPerBattery;
                node.BatteryBurn.EnergyLoaded = (int)Math.Min(int.MaxValue, (long)node.BatteryBurn.EnergyLoaded + addedEnergy);
                node.BatteryBurn.EnergyCurrent = (int)Math.Min(int.MaxValue, (long)node.BatteryBurn.EnergyCurrent + addedEnergy);

                opRet.CostItems.Add(new ITEM_BUNDLE { Id = batteryId, Count = putCount });
                modifiedNodes.Add(node);
                powerChanged = node.PowerGen > 0 || node.NodeType == NodeTypeBurnPower;
                stateMutated = true;
                ret.QuickPutBattery = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.CacheTransportTransfer:
            {
                var c = req.CacheTransportTransfer;
                var opRet = new SCD_FACTORY_OP_RET_CACHE_TRANSPORT_TRANSFER();
                var node = FindNodeByComponentOrNodeId(chapter, c.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"CacheTransport component {c.ComponentId} not found.";
                    ret.CacheTransportTransfer = opRet;
                    break;
                }

                var toDepot = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (itemId, count) in node.CacheItems)
                {
                    if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                        toDepot[itemId] = (int)Math.Min(int.MaxValue, (long)toDepot.GetValueOrDefault(itemId) + count);
                }

                if (node.GridBoxSlots is { Count: > 0 })
                {
                    foreach (var slot in node.GridBoxSlots.Values)
                    {
                        if (!string.IsNullOrWhiteSpace(slot.Id) && slot.Count > 0)
                            toDepot[slot.Id] = (int)Math.Min(int.MaxValue, (long)toDepot.GetValueOrDefault(slot.Id) + slot.Count);
                    }
                }

                node.CacheTransport ??= new FactoryCacheTransportState();
                if (toDepot.Count > 0)
                {
                    foreach (var (itemId, count) in node.CacheItems.ToList())
                        RemoveFromNodeCache(node, itemId, count);
                    node.GridBoxSlots?.Clear();
                    foreach (var (itemId, count) in toDepot)
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);

                    node.CacheTransport.CurrentProgress = 0;
                    node.CacheTransport.InUse = false;
                    node.CacheTransport.LastTransferTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    opRet.Success = true;
                    if (node.NodeType == NodeTypeBurnPower)
                        powerChanged = true;
                    modifiedNodes.Add(node);
                    stateMutated = true;
                }
                else
                {
                    opRet.Success = false;
                }

                ret.CacheTransportTransfer = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.CacheTransportEnable:
            {
                var c = req.CacheTransportEnable;
                var node = FindNodeByComponentOrNodeId(chapter, c.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"CacheTransport component {c.ComponentId} not found.";
                    ret.CacheTransportEnable = new SCD_FACTORY_OP_RET_CACHE_TRANSPORT_ENABLE();
                    break;
                }

                node.CacheTransport ??= new FactoryCacheTransportState();
                node.CacheTransport.AutoTransport = c.Enable;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.CacheTransportEnable = new SCD_FACTORY_OP_RET_CACHE_TRANSPORT_ENABLE();
                break;
            }

            // -----------------------------------------------------------------
            // Fluid Conveyor & Valve Ops (7)
            // -----------------------------------------------------------------

            case CS_FACTORY_OP.OpPayloadOneofCase.ReverseFluidConveyorDirection:
            {
                var r = req.ReverseFluidConveyorDirection;
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == r.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Fluid conveyor node {r.NodeId} not found.";
                    ret.ReverseFluidConveyorDirection = new SCD_FACTORY_OP_RET_REVERSE_FLUID_CONVEYOR_DIRECTION();
                    break;
                }

                node.FluidConveyorReversed = !node.FluidConveyorReversed;
                node.DirX = -node.DirX;
                node.DirY = -node.DirY;
                node.DirZ = -node.DirZ;
                if (node.ConveyorPoints is { Count: > 1 })
                {
                    node.ConveyorPoints.Reverse();
                    var first = node.ConveyorPoints[0];
                    if (first.Length >= 3)
                    {
                        node.PosX = first[0];
                        node.PosY = first[1];
                        node.PosZ = first[2];
                    }
                }

                modifiedNodes.Add(node);
                stateMutated = true;
                ret.ReverseFluidConveyorDirection = new SCD_FACTORY_OP_RET_REVERSE_FLUID_CONVEYOR_DIRECTION();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetValveItem:
            {
                var v = req.SetValveItem;
                var node = FindNodeByComponentOrNodeId(chapter, v.ComId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Valve component {v.ComId} not found.";
                    ret.SetValveItem = new SCD_FACTORY_OP_RET_SET_VALVE_ITEM();
                    break;
                }

                var valve = EnsureValveState(node);
                valve.SelectedItemId = v.ItemId ?? "";
                node.SelectedItemId = valve.SelectedItemId;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetValveItem = new SCD_FACTORY_OP_RET_SET_VALVE_ITEM();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetValveLimit:
            {
                var v = req.SetValveLimit;
                if (v.Limit < 0 || v.Limit > MaxValveCountLimit)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Invalid valve limit: {v.Limit}.";
                    ret.SetValveLimit = new SCD_FACTORY_OP_RET_SET_VALVE_LIMIT();
                    break;
                }

                var node = FindNodeByComponentOrNodeId(chapter, v.ComId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Valve component {v.ComId} not found.";
                    ret.SetValveLimit = new SCD_FACTORY_OP_RET_SET_VALVE_LIMIT();
                    break;
                }

                var valve = EnsureValveState(node);
                valve.ValveEnable = v.Enable;
                valve.ValveLimit = v.Limit;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetValveLimit = new SCD_FACTORY_OP_RET_SET_VALVE_LIMIT();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.ResetValveRecord:
            {
                var v = req.ResetValveRecord;
                var node = FindNodeByComponentOrNodeId(chapter, v.ComId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Valve component {v.ComId} not found.";
                    ret.ResetValveRecord = new SCD_FACTORY_OP_RET_RESET_VALVE_RECORD();
                    break;
                }

                var valve = EnsureValveState(node);
                valve.CurrentPassed = 0;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.ResetValveRecord = new SCD_FACTORY_OP_RET_RESET_VALVE_RECORD();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetValveSpeedLimit:
            {
                var v = req.SetValveSpeedLimit;
                if (v.SpeedLimit < 0 || v.SpeedLimit > MaxValveSpeedLimit)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Invalid valve speed limit: {v.SpeedLimit}.";
                    ret.SetValveSpeedLimit = new SCD_FACTORY_OP_RET_SET_VALVE_SPEED_LIMIT();
                    break;
                }

                var node = FindNodeByComponentOrNodeId(chapter, v.ComId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Valve component {v.ComId} not found.";
                    ret.SetValveSpeedLimit = new SCD_FACTORY_OP_RET_SET_VALVE_SPEED_LIMIT();
                    break;
                }

                var valve = EnsureValveState(node);
                valve.SpeedLimitEnable = v.Enable;
                valve.SpeedLimitValue = v.SpeedLimit;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetValveSpeedLimit = new SCD_FACTORY_OP_RET_SET_VALVE_SPEED_LIMIT();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.BatchCloseValveSpeedLimit:
            {
                var b = req.BatchCloseValveSpeedLimit;
                var opRet = new SCD_FACTORY_OP_RET_BATCH_CLOSE_VALVE_SPEED_LIMIT();
                if (b.NodeType < 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Invalid node_type: {b.NodeType}.";
                    ret.BatchCloseValveSpeedLimit = opRet;
                    break;
                }

                var hasSceneFilter = !string.IsNullOrWhiteSpace(b.SceneName);
                var targetMapId = hasSceneFilter ? ResolveSceneNameToMapId(ctx.Assets, b.SceneName) : 0;
                var modifiedCount = 0;

                if (!hasSceneFilter || targetMapId > 0)
                {
                    foreach (var node in chapter.Nodes)
                    {
                        if (node.ValveState is not { SpeedLimitEnable: true })
                            continue;
                        if (b.NodeType > 0 && node.NodeType != b.NodeType)
                            continue;
                        if (hasSceneFilter && node.MapId != targetMapId)
                            continue;

                        node.ValveState.SpeedLimitEnable = false;
                        modifiedNodes.Add(node);
                        modifiedCount++;
                    }
                }

                if (modifiedCount > 0)
                    stateMutated = true;

                opRet.ModifiedCount = modifiedCount;
                ret.BatchCloseValveSpeedLimit = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetFluidReactionAutoClearCacheWhenAllBlock:
            {
                var f = req.SetFluidReactionAutoClearCacheWhenAllBlock;
                var node = FindNodeByComponentOrNodeId(chapter, f.ComId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"FluidReaction component {f.ComId} not found.";
                    ret.SetFluidReactionAutoClearCacheWhenAllBlock =
                        new SCD_FACTORY_OP_RET_SET_FLUID_REACTION_AUTO_CLEAR_CACHE_WHEN_ALL_BLOCK();
                    break;
                }

                node.FluidReactionAutoClear = f.AutoClearCacheWhenAllBlock;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetFluidReactionAutoClearCacheWhenAllBlock =
                    new SCD_FACTORY_OP_RET_SET_FLUID_REACTION_AUTO_CLEAR_CACHE_WHEN_ALL_BLOCK();
                break;
            }

            // -----------------------------------------------------------------
            // Field Utility, Building, Social, Pipe, Gas & Formation Ops (12)
            // -----------------------------------------------------------------

            case CS_FACTORY_OP.OpPayloadOneofCase.SetTravelPoleDefaultNext:
            {
                var t = req.SetTravelPoleDefaultNext;
                var node = FindNodeByComponentId(chapter, t.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"TravelPole component {t.ComponentId} not found.";
                    ret.SetTravelPoleDefaultNext = new SCD_FACTORY_OP_RET_SET_TRAVEL_POLE_DEFAULT_NEXT();
                    break;
                }

                uint resolvedNextNodeId = 0;
                if (t.DefaultNext != 0)
                {
                    var nextNode = FindNodeById(chapter, t.DefaultNext) ?? FindNodeByComponentId(chapter, t.DefaultNext);
                    if (nextNode is null || ReferenceEquals(nextNode, node))
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Invalid TravelPole default_next target {t.DefaultNext}.";
                        ret.SetTravelPoleDefaultNext = new SCD_FACTORY_OP_RET_SET_TRAVEL_POLE_DEFAULT_NEXT();
                        break;
                    }
                    resolvedNextNodeId = nextNode.NodeId;
                }

                node.TravelPoleDefaultNext = resolvedNextNodeId;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetTravelPoleDefaultNext = new SCD_FACTORY_OP_RET_SET_TRAVEL_POLE_DEFAULT_NEXT();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.UseHealTowerPoint:
            {
                var u = req.UseHealTowerPoint;
                var opRet = new SCD_FACTORY_OP_RET_USE_HEAL_TOWER_POINT();
                if (u.UseCount == 0 || u.UseCount > MaxHealTowerUseCount)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Invalid heal tower use_count: {u.UseCount}.";
                    ret.UseHealTowerPoint = opRet;
                    break;
                }

                var node = FindNodeByComponentOrNodeId(chapter, u.ComponentId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"HealTower component {u.ComponentId} not found.";
                    ret.UseHealTowerPoint = opRet;
                    break;
                }

                node.BattleState ??= new FactoryBattleState();
                if (node.BattleState.HealPointsCurrent == 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Heal tower has no remaining heal points.";
                    ret.UseHealTowerPoint = opRet;
                    break;
                }

                var used = Math.Min(u.UseCount, node.BattleState.HealPointsCurrent);
                if (!_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
                    node.BattleState.HealPointsCurrent -= used;

                opRet.UsedCount = used;
                modifiedNodes.Add(node);
                stateMutated = true;
                ret.UseHealTowerPoint = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.BattleRepair:
            {
                var b = req.BattleRepair;
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == b.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Battle building node {b.NodeId} not found.";
                    ret.BattleRepair = new SCD_FACTORY_OP_RET_BATTLE_REPAIR();
                    break;
                }

                node.IsDeactive = false;
                node.BattleState ??= new FactoryBattleState();
                node.BattleState.InOverloading = false;
                node.BattleState.EnergyCurrent = Math.Max(1, node.BattleState.EnergyMax);
                node.BattleState.HealPointsCurrent = Math.Max(1u, node.BattleState.HealPointsMax);
                node.BattleState.LastRepairTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                modifiedNodes.Add(node);
                powerChanged = true;
                stateMutated = true;
                ret.BattleRepair = new SCD_FACTORY_OP_RET_BATTLE_REPAIR();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.BatchMove:
            {
                var bm = req.BatchMove;
                if ((bm.MoveNodes.Count == 0 && bm.MoveConveyors.Count == 0 && bm.SlotId.Count == 0) ||
                    HasInvalidAreaRelatedPos(bm.RelatedPos) ||
                    bm.MoveNodes.Any(n => HasInvalidInteractiveParam(n.InteractiveParam)))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid BatchMove payload or transform.";
                    ret.BatchMove = new SCD_FACTORY_OP_RET_BATCH_MOVE();
                    break;
                }

                var targets = new List<FactoryNodeRecord>();
                var seenIds = new HashSet<uint>();
                foreach (var mn in bm.MoveNodes)
                {
                    if (!seenIds.Add(mn.NodeId)) continue;
                    var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == mn.NodeId);
                    if (node is not null)
                        targets.Add(node);
                }

                foreach (var mc in bm.MoveConveyors)
                {
                    if (!seenIds.Add(mc.NodeId)) continue;
                    var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == mc.NodeId);
                    if (node is not null)
                        targets.Add(node);
                }

                chapter.PendingBatches ??= [];
                var pendingSlotsToShift = new List<FactoryPendingBatchRecord>();
                foreach (var slotId in bm.SlotId.Distinct())
                {
                    if (slotId >= 0 && chapter.PendingBatches.TryGetValue(slotId, out var batch) && batch is not null)
                    {
                        batch.Nodes ??= [];
                        pendingSlotsToShift.Add(batch);
                    }
                }

                if (targets.Count == 0 && pendingSlotsToShift.Count == 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "No target nodes found for BatchMove.";
                    ret.BatchMove = new SCD_FACTORY_OP_RET_BATCH_MOVE();
                    break;
                }

                // Atomic bounds validation before mutating any node
                var allNodesToTransform = targets
                    .Concat(pendingSlotsToShift.SelectMany(b => b.Nodes))
                    .ToList();
                var computed = new List<(FactoryNodeRecord Node, int NewX, int NewY, int NewZ, int NewDirX, int NewDirY, int NewDirZ, List<int[]>? NewPoints)>(allNodesToTransform.Count);
                var overflow = false;

                foreach (var node in allNodesToTransform)
                {
                    if (!TryTransformNodePosition(node, bm.RelatedPos, ctx.Assets, out var nx, out var ny, out var nz, out var ndx, out var ndy, out var ndz, out var newPoints))
                    {
                        overflow = true;
                        break;
                    }
                    computed.Add((node, nx, ny, nz, ndx, ndy, ndz, newPoints));
                }

                if (overflow)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "BatchMove target coordinates out of bounds.";
                    ret.BatchMove = new SCD_FACTORY_OP_RET_BATCH_MOVE();
                    break;
                }

                foreach (var (node, nx, ny, nz, ndx, ndy, ndz, newPoints) in computed)
                {
                    node.PosX = nx;
                    node.PosY = ny;
                    node.PosZ = nz;
                    node.DirX = ndx;
                    node.DirY = ndy;
                    node.DirZ = ndz;
                    if (node.DirX == 0 && node.DirY == 0 && node.DirZ == 0)
                        node.DirZ = 1;
                    if (newPoints is not null)
                        node.ConveyorPoints = newPoints;
                    if (IsMinerOrGasCollector(node))
                        UpdateMinerVeinBinding(chapter, ctx.Assets, node);
                }

                modifiedNodes.AddRange(targets);
                foreach (var batch in pendingSlotsToShift)
                    pendingChanges.Add((batch.SlotId, batch));
                stateMutated = true;
                ret.BatchMove = new SCD_FACTORY_OP_RET_BATCH_MOVE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SubmitItemToPendingData:
            {
                var sub = req.SubmitItemToPendingData;
                if (sub.SlotId < 0 || sub.SlotId > MaxPendingSlotId || sub.SubmitItems.Count == 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid pending batch slot_id or empty submit_items.";
                    ret.SubmitItemToPendingData = new SCD_FACTORY_OP_RET_SUBMIT_ITEM_TO_PENDING_DATA();
                    break;
                }

                chapter.PendingBatches ??= [];
                if (!chapter.PendingBatches.TryGetValue(sub.SlotId, out var batch) || batch is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Pending batch slot {sub.SlotId} not found.";
                    ret.SubmitItemToPendingData = new SCD_FACTORY_OP_RET_SUBMIT_ITEM_TO_PENDING_DATA();
                    break;
                }

                var invalidItem = false;
                foreach (var (itemId, count) in sub.SubmitItems)
                {
                    if (string.IsNullOrWhiteSpace(itemId) || count <= 0 || count > MaxPendingItemCount)
                    {
                        invalidItem = true;
                        break;
                    }
                }

                if (invalidItem)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "SubmitItems contains invalid item_id or out-of-range count.";
                    ret.SubmitItemToPendingData = new SCD_FACTORY_OP_RET_SUBMIT_ITEM_TO_PENDING_DATA();
                    break;
                }

                batch.PreCostItems ??= [];
                batch.SubmittedItems ??= [];
                batch.Nodes ??= [];

                var effectiveSubmit = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (itemId, requestedCount) in sub.SubmitItems)
                {
                    var remainNeed = batch.PreCostItems.TryGetValue(itemId, out var rem) ? Math.Max(0, rem) : 0;
                    var clamped = Math.Min(requestedCount, remainNeed);
                    if (clamped > 0)
                        effectiveSubmit[itemId] = clamped;
                }

                if (effectiveSubmit.Count == 0 && batch.PreCostItems.Values.Any(v => v > 0))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Submitted items do not match remaining PreCostItems.";
                    ret.SubmitItemToPendingData = new SCD_FACTORY_OP_RET_SUBMIT_ITEM_TO_PENDING_DATA();
                    break;
                }

                var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;
                if (!noConsume && effectiveSubmit.Count > 0)
                {
                    var insufficient = false;
                    foreach (var (itemId, needed) in effectiveSubmit)
                    {
                        long avail = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, itemId);
                        avail += _inventory.GetItemCount(ctx.Player, itemId);
                        avail += CountItemInBag(ctx.Player.ItemBag, itemId);
                        if (avail < needed)
                        {
                            insufficient = true;
                            ret.ErrMessage = $"Insufficient '{itemId}' (need {needed}, have {avail}).";
                            break;
                        }
                    }

                    if (insufficient)
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.SubmitItemToPendingData = new SCD_FACTORY_OP_RET_SUBMIT_ITEM_TO_PENDING_DATA();
                        break;
                    }

                    // Consume atomically: FactoryDepot -> StackableDepot -> Bag
                    var touchedBag = new HashSet<int>();
                    var deletedBag = new HashSet<int>();
                    foreach (var (itemId, needed) in effectiveSubmit)
                    {
                        var remaining = needed;
                        var facAvail = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, itemId);
                        if (facAvail > 0 && remaining > 0)
                        {
                            var take = Math.Min(facAvail, remaining);
                            await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, -take, ct);
                            remaining -= take;
                        }

                        if (remaining > 0)
                        {
                            var stackAvail = _inventory.GetItemCount(ctx.Player, itemId);
                            if (stackAvail > 0)
                            {
                                var take = Math.Min(stackAvail, remaining);
                                await _inventory.AddStackableItemAsync(ctx.Player, ctx, itemId, -take, ct: ct);
                                remaining -= take;
                            }
                        }

                        if (remaining > 0)
                        {
                            ConsumeItemFromBag(ctx.Player.ItemBag, itemId, remaining, touchedBag, deletedBag);
                        }
                    }

                    if (touchedBag.Count > 0 || deletedBag.Count > 0)
                        await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
                }

                foreach (var (itemId, count) in effectiveSubmit)
                {
                    if (!noConsume)
                        batch.SubmittedItems[itemId] = (int)Math.Min(int.MaxValue, (long)batch.SubmittedItems.GetValueOrDefault(itemId) + count);
                    if (batch.PreCostItems.TryGetValue(itemId, out var remainCost))
                    {
                        var nextCost = remainCost - count;
                        if (nextCost <= 0)
                            batch.PreCostItems.Remove(itemId);
                        else
                            batch.PreCostItems[itemId] = nextCost;
                    }
                }

                // If pending batch had pre-defined nodes and all pre-cost items are now fulfilled, materialize them!
                if (batch.Nodes.Count > 0 && batch.PreCostItems.Values.All(v => v <= 0))
                {
                    var materialized = new List<FactoryNodeRecord>(batch.Nodes.Count);
                    foreach (var pNode in batch.Nodes)
                    {
                        if (pNode.NodeId == 0 || chapter.Nodes.Any(n => n.NodeId == pNode.NodeId))
                            pNode.NodeId = AllocateNodeId(chapter);
                        if (pNode.PrimaryComponentId == 0)
                            pNode.PrimaryComponentId = AllocateComponentId(chapter, pNode.NodeType);
                        if (pNode.DirX == 0 && pNode.DirY == 0 && pNode.DirZ == 0)
                            pNode.DirZ = 1;
                        if (IsMinerOrGasCollector(pNode) && string.IsNullOrWhiteSpace(pNode.MiningItemId))
                            UpdateMinerVeinBinding(chapter, ctx.Assets, pNode);
                        chapter.Nodes.Add(pNode);
                        modifiedNodes.Add(pNode);
                        materialized.Add(pNode);
                    }

                    RecordPaidConstructionRefunds(chapter, materialized, batch.SubmittedItems);
                    chapter.PendingBatches.Remove(sub.SlotId);
                    pendingChanges.Add((sub.SlotId, null));
                    powerChanged = true;
                }
                else
                {
                    pendingChanges.Add((sub.SlotId, batch));
                }

                stateMutated = true;
                ret.SubmitItemToPendingData = new SCD_FACTORY_OP_RET_SUBMIT_ITEM_TO_PENDING_DATA();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.CancelOneBatchPending:
            {
                var c = req.CancelOneBatchPending;
                chapter.PendingBatches ??= [];
                if (c.SlotId < 0 || c.SlotId > MaxPendingSlotId ||
                    !chapter.PendingBatches.Remove(c.SlotId, out var batch) ||
                    batch is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Pending batch slot {c.SlotId} not found.";
                    ret.CancelOneBatchPending = new SCD_FACTORY_OP_RET_CANCEL_ONE_BATCH_PENDING();
                    break;
                }

                await RefundPendingBatchItemsAsync(ctx, chapterId, batch, ct);
                pendingChanges.Add((c.SlotId, null));
                stateMutated = true;
                ret.CancelOneBatchPending = new SCD_FACTORY_OP_RET_CANCEL_ONE_BATCH_PENDING();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetSocialLike:
            {
                var s = req.SetSocialLike;
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == s.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Social node {s.NodeId} not found.";
                    ret.SetSocialLike = new SCD_FACTORY_OP_RET_SET_SOCIAL_LIKE();
                    break;
                }

                node.SocialState ??= new FactorySocialState
                {
                    OwnerId = ctx.Player.Base.RoleId,
                    SocialNodeId = node.NodeId
                };
                if (node.SocialState.Like < ulong.MaxValue)
                    node.SocialState.Like++;
                node.SocialState.LastSetLikeTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetSocialLike = new SCD_FACTORY_OP_RET_SET_SOCIAL_LIKE();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.AddUdPipeConn:
            {
                var a = req.AddUdPipeConn;
                if (a.FromComId == 0 || a.ToComId == 0 ||
                    a.FromComId == a.ToComId ||
                    a.FromComId > uint.MaxValue || a.ToComId > uint.MaxValue)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid UD pipe component IDs.";
                    ret.AddUdPipeConn = new SCD_FACTORY_OP_RET_ADD_UD_PIPE_CONNECTION();
                    break;
                }

                var fromNode = FindNodeByComponentId(chapter, (uint)a.FromComId);
                var toNode = FindNodeByComponentId(chapter, (uint)a.ToComId);
                if (fromNode is null || toNode is null || ReferenceEquals(fromNode, toNode))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Source or target UD pipe node not found or identical.";
                    ret.AddUdPipeConn = new SCD_FACTORY_OP_RET_ADD_UD_PIPE_CONNECTION();
                    break;
                }

                DetachUdPipePeer(chapter, fromNode, modifiedNodes);
                DetachUdPipePeer(chapter, toNode, modifiedNodes);

                fromNode.UdPipeConnComId = ResolveUdPipeComponentId(toNode);
                toNode.UdPipeConnComId = ResolveUdPipeComponentId(fromNode);
                modifiedNodes.Add(fromNode);
                modifiedNodes.Add(toNode);
                stateMutated = true;
                ret.AddUdPipeConn = new SCD_FACTORY_OP_RET_ADD_UD_PIPE_CONNECTION();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.DelUdPipeConn:
            {
                var d = req.DelUdPipeConn;
                if ((d.FromComId == 0 && d.ToComId == 0) ||
                    d.FromComId > uint.MaxValue || d.ToComId > uint.MaxValue)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid UD pipe component IDs.";
                    ret.DelUdPipeConn = new SCD_FACTORY_OP_RET_DEL_UD_PIPE_CONNECTION();
                    break;
                }

                var fromNode = d.FromComId != 0 ? FindNodeByComponentId(chapter, (uint)d.FromComId) : null;
                var toNode = d.ToComId != 0 ? FindNodeByComponentId(chapter, (uint)d.ToComId) : null;
                var detached = false;

                if (fromNode is not null && fromNode.UdPipeConnComId != 0)
                {
                    DetachUdPipePeer(chapter, fromNode, modifiedNodes);
                    modifiedNodes.Add(fromNode);
                    detached = true;
                }

                if (toNode is not null && toNode.UdPipeConnComId != 0)
                {
                    DetachUdPipePeer(chapter, toNode, modifiedNodes);
                    modifiedNodes.Add(toNode);
                    detached = true;
                }

                if (!detached)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "UD pipe connection not found.";
                }
                else
                {
                    stateMutated = true;
                }

                ret.DelUdPipeConn = new SCD_FACTORY_OP_RET_DEL_UD_PIPE_CONNECTION();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SubmitReportSign:
            {
                var r = req.SubmitReportSign;
                if (r.NodeId == 0 ||
                    r.Reason.Count > MaxReportReasonCount ||
                    (r.Content is not null && r.Content.Length > MaxReportContentLength))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid sign report payload.";
                    ret.SubmitReportSign = new SCD_FACTORY_OP_SUBMIT_REPORT_SIGN();
                    break;
                }

                ctx.Player.Factory.ReportedSignNodeIds ??= [];
                if (!ctx.Player.Factory.ReportedSignNodeIds.Contains(r.NodeId))
                {
                    ctx.Player.Factory.ReportedSignNodeIds.Add(r.NodeId);
                    stateMutated = true;
                }

                _logger.LogInformation(
                    "UID {Uid}: reported factory sign node {NodeId} (reasons={ReasonCount}).",
                    ctx.Uid,
                    r.NodeId,
                    r.Reason.Count);
                ret.SubmitReportSign = new SCD_FACTORY_OP_SUBMIT_REPORT_SIGN();
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.TakeOutFluidFromGasMine:
            {
                var reqOp = req.TakeOutFluidFromGasMine;
                var opRet = new SCD_FACTORY_OP_RET_TAKE_OUT_FLUID_FROM_GAS_MINE
                {
                    Ret = RET_FLUID_WITH_GAS_BODY.None
                };

                if (reqOp.GasPointShortId < 0 ||
                    reqOp.BottleItems.Any(b => b.Count < 0 || b.Count > MaxGasJarBundleCount))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Invalid gas mine point id or jar bundle count.";
                    ret.TakeOutFluidFromGasMine = opRet;
                    break;
                }

                var gasId = ResolveGasMineItemId(chapter, ctx.Assets, reqOp.GasPointShortId);
                if (!GasIdToFilledJarId.TryGetValue(gasId, out var filledJarId))
                    filledJarId = GasIdToFilledJarId[DefaultGasItemId];

                var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;
                var touchedIndices = new HashSet<int>();
                var deletedIndices = new HashSet<int>();
                var costJars = new Dictionary<string, int>(StringComparer.Ordinal);
                var gainJars = new Dictionary<string, int>(StringComparer.Ordinal);
                var totalProcessed = 0;
                var partialByBag = false;

                foreach (var bundle in reqOp.BottleItems)
                {
                    if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                        continue;
                    if (!string.Equals(bundle.Id, EmptyCopperJarId, StringComparison.Ordinal))
                        continue;

                    var available = noConsume ? bundle.Count : CountItemInBag(ctx.Player.ItemBag, bundle.Id);
                    var desired = Math.Min(bundle.Count, available);
                    if (desired <= 0)
                        continue;

                    var targetMaxStack = GetMaxBackpackStack(filledJarId, ctx.Assets);
                    var fillable = noConsume
                        ? ComputeMaxAddableToBag(ctx.Player.ItemBag, filledJarId, desired, targetMaxStack)
                        : ComputeMaxConvertibleInBag(ctx.Player.ItemBag, bundle.Id, filledJarId, desired, targetMaxStack);

                    if (fillable < desired)
                        partialByBag = true;
                    if (fillable <= 0)
                        continue;

                    var consumed = noConsume
                        ? fillable
                        : ConsumeItemFromBag(ctx.Player.ItemBag, bundle.Id, fillable, touchedIndices, deletedIndices);
                    if (consumed <= 0)
                        continue;

                    var added = AddItemToBagRespectingStack(
                        ctx.Player.ItemBag,
                        filledJarId,
                        consumed,
                        targetMaxStack,
                        touchedIndices,
                        deletedIndices);
                    if (added < consumed)
                        partialByBag = true;

                    costJars[bundle.Id] = costJars.GetValueOrDefault(bundle.Id) + consumed;
                    gainJars[filledJarId] = gainJars.GetValueOrDefault(filledJarId) + added;
                    totalProcessed += added;
                }

                if (touchedIndices.Count > 0 || deletedIndices.Count > 0)
                {
                    await SendBagGridDeltaAsync(ctx, chapterId, touchedIndices, deletedIndices, ct);
                    stateMutated = true;
                }

                foreach (var (id, cnt) in costJars)
                    opRet.CostJarItems.Add(new ITEM_BUNDLE { Id = id, Count = cnt });
                foreach (var (id, cnt) in gainJars)
                    opRet.GainJarGasItems.Add(new ITEM_BUNDLE { Id = id, Count = cnt });
                opRet.Ret = totalProcessed <= 0
                    ? RET_FLUID_WITH_GAS_BODY.None
                    : (partialByBag ? RET_FLUID_WITH_GAS_BODY.PartialByBag : RET_FLUID_WITH_GAS_BODY.Ok);

                ret.TakeOutFluidFromGasMine = opRet;
                break;
            }

            case CS_FACTORY_OP.OpPayloadOneofCase.SetFormation:
            {
                var f = req.SetFormation;
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == f.NodeId);
                if (node is null)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Formation stake node {f.NodeId} not found.";
                    ret.SetFormation = new SCD_FACTORY_OP_RET_SET_FORMATION();
                    break;
                }

                if (f.Slots.Any(s => s.SlotIndex < 0 || s.SlotIndex >= MaxFormationSlots))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Formation slot_index out of range.";
                    ret.SetFormation = new SCD_FACTORY_OP_RET_SET_FORMATION();
                    break;
                }

                node.FormationIds ??= [];
                foreach (var slot in f.Slots)
                {
                    while (node.FormationIds.Count <= slot.SlotIndex)
                        node.FormationIds.Add("");
                    node.FormationIds[slot.SlotIndex] = slot.FormationId ?? "";
                }

                modifiedNodes.Add(node);
                stateMutated = true;
                ret.SetFormation = new SCD_FACTORY_OP_RET_SET_FORMATION();
                break;
            }

            default:
            {
                _logger.LogWarning(
                    "UID {Uid}: unsupported factory op {OpType} (payload={PayloadCase}).",
                    ctx.Uid,
                    req.OpType,
                    req.OpPayloadCase);
                ret.RetCode = FACTORY_OP_RET_CODE.UnknownOpType;
                ret.ErrMessage = $"Unsupported factory operation: {req.OpType}";
                break;
            }
        }

        if (stateMutated)
            await ctx.SaveAsync(ct);

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var (_, _, isStopped) = LoginSyncService.ComputeChapterPower(chapter);

        if (modifiedNodes.Count > 0 || removedNodeIds.Count > 0)
        {
            var modNodes = new SC_FACTORY_MODIFY_CHAPTER_NODES
            {
                Tms = nowMs,
                ChapterId = chapterId
            };
            var removedSet = removedNodeIds.Count > 0 ? removedNodeIds.ToHashSet() : null;
            var emittedNodeIds = new HashSet<uint>();
            foreach (var n in modifiedNodes)
            {
                if (removedSet is not null && removedSet.Contains(n.NodeId))
                    continue;
                if (emittedNodeIds.Add(n.NodeId))
                    modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(n, !isStopped, ctx.Assets, chapter));
            }
            modNodes.RemoveNodes.AddRange(removedNodeIds.Distinct());
            await ctx.SendAsync(modNodes, ct);
        }

        foreach (var (mapId, (added, removed)) in wireChangesByMap)
        {
            if (added.Count == 0 && removed.Count == 0) continue;
            var modMap = new SC_FACTORY_MODIFY_CHAPTER_MAP
            {
                Tms = nowMs,
                ChapterId = chapterId,
                MapId = mapId
            };
            foreach (var w in added)
            {
                modMap.Wires.Add(new SCD_FACTORY_SYNC_MAP_WIRE
                {
                    Index = w.Index,
                    FromComId = w.FromComId,
                    ToComId = w.ToComId
                });
            }
            modMap.RemoveWires.AddRange(removed);
            await ctx.SendAsync(modMap, ct);
        }

        foreach (var (slotId, batch) in pendingChanges)
        {
            var modPending = new SC_FACTORY_MODIFY_PENDING_DATA
            {
                Tms = nowMs,
                ChapterId = chapterId,
                SlotId = slotId
            };
            if (batch is not null)
                modPending.PendingData = BuildPendingBatchProto(batch, !isStopped, ctx.Assets, chapter);
            await ctx.SendAsync(modPending, ct);
        }

        if (powerChanged)
            await SendPowerHsAsync(ctx, chapter, ct);

        await ctx.SendAsync(ret, ct);
    }

    // -------------------------------------------------------------------------
    // Tech Tree (STT)
    // -------------------------------------------------------------------------

    public async Task OnSttUnlockNodeAsync(PlayerSessionContext ctx, CS_FACTORY_STT_UNLOCK_NODE req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.NodeId) ||
            !ctx.Assets.Extracted.FacSttNodes.ContainsKey(req.NodeId))
        {
            await SendErrorCodeAsync(
                ctx,
                CODE.ErrFactorySttcanNotUnlock,
                $"Unknown STT tech node '{req.NodeId}'.",
                ct);
            return;
        }

        var fac = ctx.Player.Factory;
        var changed = false;
        if (!fac.UnlockedTechNodes.Contains(req.NodeId, StringComparer.Ordinal))
        {
            fac.UnlockedTechNodes.Add(req.NodeId);
            changed = true;
        }

        if (changed)
            await ctx.SaveAsync(ct);

        var mod = new SC_FACTORY_MODIFY_STT();
        mod.Nodes.Add(new SCD_FACTORY_STT_NODE
        {
            Id = req.NodeId,
            State = 1
        });
        await ctx.SendAsync(mod, ct);
    }

    public async Task OnSttUnlockLayerAsync(PlayerSessionContext ctx, CS_FACTORY_STT_UNLOCK_LAYER req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.LayerId) ||
            !ctx.Assets.Extracted.FacSttLayers.ContainsKey(req.LayerId))
        {
            await SendErrorCodeAsync(
                ctx,
                CODE.ErrFactorySttcanNotUnlock,
                $"Unknown STT tech layer '{req.LayerId}'.",
                ct);
            return;
        }

        var fac = ctx.Player.Factory;
        var changed = false;
        if (!fac.UnlockedTechLayers.Contains(req.LayerId, StringComparer.Ordinal))
        {
            fac.UnlockedTechLayers.Add(req.LayerId);
            changed = true;
        }

        if (changed)
            await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_FACTORY_UNLOCK_STT_LAYERS_BEGIN(), ct);

        var mod = new SC_FACTORY_MODIFY_STT();
        mod.Layers.Add(new SCD_FACTORY_STT_LAYER
        {
            Id = req.LayerId,
            State = 1
        });
        await ctx.SendAsync(mod, ct);

        await ctx.SendAsync(new SC_FACTORY_UNLOCK_STT_LAYERS_END(), ct);
    }

    // -------------------------------------------------------------------------
    // Crafting & Product Manual
    // -------------------------------------------------------------------------

    public async Task OnManuallyWorkExecAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_MANUALLY_WORK_EXEC req,
        CancellationToken ct)
    {
        if (req.Count <= 0 || req.Count > MaxCraftMultiplier)
        {
            await SendErrorCodeAsync(
                ctx,
                CODE.ErrCommonParamInvalid,
                $"Invalid manual craft count: {req.Count}.",
                ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(req.FormulaId) ||
            !ctx.Assets.Extracted.FactoryManualCrafts.TryGetValue(req.FormulaId, out var formula))
        {
            await SendErrorCodeAsync(
                ctx,
                CODE.ErrFactoryFormulaNotUnlock,
                $"Unknown manual craft formula '{req.FormulaId}'.",
                ct);
            return;
        }

        var primaryChapter = ResolveChapterId(ctx.Player, null);
        var altChapter = !string.IsNullOrWhiteSpace(formula.DomainId) &&
                         !string.Equals(formula.DomainId, primaryChapter, StringComparison.Ordinal)
            ? formula.DomainId
            : null;

        var required = AggregateItemCounts(formula.Ingredients, req.Count);

        // Atomic sufficiency check across StackableDepot then FactoryDepot
        foreach (var (itemId, needed) in required)
        {
            long available = _inventory.GetItemCount(ctx.Player, itemId);
            available += _inventory.GetFactoryDepotCount(ctx.Player, primaryChapter, itemId);
            if (altChapter is not null)
                available += _inventory.GetFactoryDepotCount(ctx.Player, altChapter, itemId);

            if (available < needed)
            {
                await SendErrorCodeAsync(
                    ctx,
                    CODE.ErrItemBagItemNotEnough,
                    $"Insufficient '{itemId}' for manual craft '{req.FormulaId}' (need {needed}, have {available}).",
                    ct);
                return;
            }
        }

        // Consume ingredients (StackableDepot first, then FactoryDepot)
        foreach (var (itemId, needed) in required)
        {
            var remaining = needed;

            var stackAvail = _inventory.GetItemCount(ctx.Player, itemId);
            if (stackAvail > 0 && remaining > 0)
            {
                var take = (int)Math.Min(stackAvail, remaining);
                await _inventory.AddStackableItemAsync(ctx.Player, ctx, itemId, -take, ct: ct);
                remaining -= take;
            }

            if (remaining > 0)
            {
                var facAvail = _inventory.GetFactoryDepotCount(ctx.Player, primaryChapter, itemId);
                if (facAvail > 0)
                {
                    var take = (int)Math.Min(facAvail, remaining);
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, primaryChapter, itemId, -take, ct);
                    remaining -= take;
                }
            }

            if (remaining > 0 && altChapter is not null)
            {
                var altAvail = _inventory.GetFactoryDepotCount(ctx.Player, altChapter, itemId);
                if (altAvail > 0)
                {
                    var take = (int)Math.Min(altAvail, remaining);
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, altChapter, itemId, -take, ct);
                }
            }
        }

        // Grant outcomes * count via InventoryService
        if (formula.Outcomes is not null)
        {
            foreach (var outcome in formula.Outcomes)
            {
                if (string.IsNullOrWhiteSpace(outcome.Id) || outcome.Count <= 0) continue;
                var totalOut = (long)outcome.Count * req.Count;
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, outcome.Id, totalOut, ct);
            }
        }

        await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_FACTORY_MANUALLY_WORK_EXEC
        {
            ScopeName = req.ScopeName != 0 ? req.ScopeName : 1,
            FormulaId = req.FormulaId,
            Count = req.Count
        }, ct);
    }

    public async Task OnHubWorkshopMakeAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_HUB_WORKSHOP_MAKE req,
        CancellationToken ct)
    {
        if (req.Multi <= 0 ||
            req.Multi > MaxCraftMultiplier ||
            string.IsNullOrWhiteSpace(req.FormulaId) ||
            !ctx.Assets.Extracted.FactoryHubCrafts.TryGetValue(req.FormulaId, out var formula))
        {
            await ctx.SendAsync(new SC_FACTORY_HUB_WORKSHOP_MAKE { Success = false }, ct);
            return;
        }

        var chapterId = ResolveChapterId(ctx.Player, null);
        var required = AggregateItemCounts(formula.Ingredients, req.Multi);

        // Atomic sufficiency check across FactoryDepot then StackableDepot
        foreach (var (itemId, needed) in required)
        {
            long available = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, itemId);
            available += _inventory.GetItemCount(ctx.Player, itemId);
            if (available < needed)
            {
                await ctx.SendAsync(new SC_FACTORY_HUB_WORKSHOP_MAKE { Success = false }, ct);
                return;
            }
        }

        // Consume ingredients (FactoryDepot first, then StackableDepot)
        foreach (var (itemId, needed) in required)
        {
            var remaining = needed;

            var facAvail = _inventory.GetFactoryDepotCount(ctx.Player, chapterId, itemId);
            if (facAvail > 0 && remaining > 0)
            {
                var take = (int)Math.Min(facAvail, remaining);
                await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, -take, ct);
                remaining -= take;
            }

            if (remaining > 0)
            {
                var stackAvail = _inventory.GetItemCount(ctx.Player, itemId);
                if (stackAvail > 0)
                {
                    var take = (int)Math.Min(stackAvail, remaining);
                    await _inventory.AddStackableItemAsync(ctx.Player, ctx, itemId, -take, ct: ct);
                }
            }
        }

        // Grant outcomes * multi to FactoryDepot (or InventoryService for currency/weapon/char/exp)
        if (formula.Outcomes is not null)
        {
            foreach (var outcome in formula.Outcomes)
            {
                if (string.IsNullOrWhiteSpace(outcome.Id) || outcome.Count <= 0) continue;
                var totalOut = (long)outcome.Count * req.Multi;
                if (IsSpecialInventoryReward(outcome.Id, ctx.Assets))
                {
                    await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, outcome.Id, totalOut, ct);
                }
                else
                {
                    await _inventory.AddFactoryDepotItemAsync(
                        ctx.Player,
                        ctx,
                        chapterId,
                        outcome.Id,
                        (int)Math.Min(totalOut, int.MaxValue),
                        ct);
                }
            }
        }

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FACTORY_HUB_WORKSHOP_MAKE { Success = true }, ct);
    }

    public async Task OnProductManualUnlockAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_PRODUCT_MANUAL_UNLOCK req,
        CancellationToken ct)
    {
        var fac = ctx.Player.Factory;
        var newlyAdded = new List<string>();
        foreach (var id in req.IdList)
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            if (!fac.ProductManual.Contains(id, StringComparer.Ordinal))
            {
                fac.ProductManual.Add(id);
                newlyAdded.Add(id);
            }
        }

        if (newlyAdded.Count > 0)
        {
            await ctx.SaveAsync(ct);

            var modFormula = new SC_FACTORY_MODIFY_FORMULA_MAN();
            modFormula.NewProductManual.AddRange(newlyAdded);
            await ctx.SendAsync(modFormula, ct);
        }

        var resp = new SC_FACTORY_PRODUCT_MANUAL_UNLOCK
        {
            ScopeName = req.ScopeName != 0 ? req.ScopeName : 1
        };
        resp.IdList.AddRange(req.IdList);
        await ctx.SendAsync(resp, ct);
    }

    // -------------------------------------------------------------------------
    // Quickbar / PinBoard / Bookmarks / Power Backup / Statistics
    // -------------------------------------------------------------------------

    public async Task OnQuickbarSetOneAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_QUICKBAR_SET_ONE req,
        CancellationToken ct)
    {
        if (req.Index < 0 || req.Index > MaxQuickbarSlotIndex)
        {
            _logger.LogWarning("UID {Uid}: invalid quickbar index {Index}.", ctx.Uid, req.Index);
            return;
        }

        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);

        if (!chapter.Quickbars.TryGetValue(req.Type, out var list))
        {
            list = [];
            chapter.Quickbars[req.Type] = list;
        }

        while (list.Count <= req.Index)
            list.Add("");
        list[req.Index] = req.ItemId ?? "";

        await ctx.SaveAsync(ct);
        await SendQuickbarModifyAsync(ctx, chapterId, req.Type, list, ct);
    }

    public async Task OnQuickbarMoveOneAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_QUICKBAR_MOVE_ONE req,
        CancellationToken ct)
    {
        if (req.FromIndex < 0 || req.FromIndex > MaxQuickbarSlotIndex ||
            req.ToIndex < 0 || req.ToIndex > MaxQuickbarSlotIndex)
        {
            _logger.LogWarning(
                "UID {Uid}: invalid quickbar move indices ({From} -> {To}).",
                ctx.Uid,
                req.FromIndex,
                req.ToIndex);
            return;
        }

        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);

        if (!chapter.Quickbars.TryGetValue(req.Type, out var list))
        {
            list = [];
            chapter.Quickbars[req.Type] = list;
        }

        var neededLen = Math.Max(req.FromIndex, req.ToIndex) + 1;
        while (list.Count < neededLen)
            list.Add("");

        (list[req.FromIndex], list[req.ToIndex]) = (list[req.ToIndex], list[req.FromIndex]);

        await ctx.SaveAsync(ct);
        await SendQuickbarModifyAsync(ctx, chapterId, req.Type, list, ct);
    }

    public async Task OnPinSetAsync(PlayerSessionContext ctx, CS_FACTORY_PIN_SET req, CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, null);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);

        var mod = new SC_FACTORY_MODIFY_CHAPTER_PIN_BOARD
        {
            Tms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ChapterId = chapterId
        };

        if (req.Release)
        {
            chapter.PinBoard.Remove(req.Pos);
            mod.ReleasePos.Add(req.Pos);
        }
        else
        {
            var pin = new FactoryPinRecord
            {
                Pos = req.Pos,
                StrId = req.StrId ?? "",
                NumId = req.NumId
            };
            chapter.PinBoard[req.Pos] = pin;
            mod.Modified.Add(new SCD_FACTORY_PIN_CARD
            {
                Pos = pin.Pos,
                StrId = pin.StrId,
                NumId = pin.NumId
            });
        }

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(mod, ct);
    }

    public async Task OnStatisticSetBookmarkItemIdsAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_STATISTIC_SET_BOOKMARK_ITEM_IDS req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);

        if (req.IsRemove)
        {
            foreach (var itemId in req.ItemIds)
            {
                if (string.IsNullOrWhiteSpace(itemId)) continue;
                chapter.Bookmarks.RemoveAll(b => string.Equals(b, itemId, StringComparison.Ordinal));
            }
        }
        else
        {
            foreach (var itemId in req.ItemIds)
            {
                if (string.IsNullOrWhiteSpace(itemId)) continue;
                if (!chapter.Bookmarks.Contains(itemId, StringComparer.Ordinal))
                    chapter.Bookmarks.Add(itemId);
            }
        }

        await ctx.SaveAsync(ct);

        var bookmark = new SCD_FACTORY_STATISTIC_BOOKMARK();
        bookmark.BookmarkItemIds.AddRange(chapter.Bookmarks);

        await ctx.SendAsync(new SC_FACTORY_MODIFY_STATISTIC_BOOKMARK
        {
            BookMark = bookmark,
            ScopeName = req.ScopeName != 0 ? req.ScopeName : 1,
            ChapterId = chapterId
        }, ct);
    }

    public async Task OnUsePowerBackupAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_USE_POWER_BACKUP req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);

        chapter.PowerSaveCurrent = PowerSaveMax;
        chapter.BackupLastStartTs = PlayerSessionContext.ServerTimeSec();

        await ctx.SaveAsync(ct);
        await SendPowerHsAsync(ctx, chapter, ct);
    }

    public async Task OnStatisticRequireAsync(
        PlayerSessionContext ctx,
        CS_FACTORY_STATISTIC_REQUIRE req,
        CancellationToken ct)
    {
        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);
        var (powerGen, powerCost, _) = LoginSyncService.ComputeChapterPower(chapter);

        var powerRec = new SCD_FACTORY_STATISTIC_RECORD
        {
            Rank = req.RankPower,
            TheoreticalGen = powerGen,
            TheoreticalCost = powerCost
        };
        powerRec.PointsGen.Add(powerGen);
        powerRec.PointsCost.Add(powerCost);

        var theoreticalGen = new Dictionary<string, long>(StringComparer.Ordinal);
        var theoreticalCost = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var node in chapter.Nodes)
        {
            if (node.IsDeactive) continue;
            if (IsMinerOrGasCollector(node))
            {
                var miningId = ResolveMinerOutputItemId(chapter, ctx.Assets, node, out var rate, out var consumeItem);
                if (!string.IsNullOrWhiteSpace(miningId) && rate > 0)
                {
                    theoreticalGen[miningId] = theoreticalGen.GetValueOrDefault(miningId) + rate;
                    if (consumeItem is { Count: > 0 } && !string.IsNullOrWhiteSpace(consumeItem.Id))
                        theoreticalCost[consumeItem.Id] = theoreticalCost.GetValueOrDefault(consumeItem.Id) + consumeItem.Count;
                }
                continue;
            }
            if (!TryResolveMachineFormula(ctx.Assets, node, out var formula)) continue;

            if (formula.Ingredients is not null)
            {
                foreach (var grp in formula.Ingredients)
                {
                    if (grp.Group is null) continue;
                    foreach (var ing in grp.Group)
                    {
                        if (string.IsNullOrWhiteSpace(ing.Id) || ing.Count <= 0) continue;
                        theoreticalCost[ing.Id] = theoreticalCost.GetValueOrDefault(ing.Id) + ing.Count;
                    }
                }
            }

            if (formula.Outcomes is not null)
            {
                foreach (var grp in formula.Outcomes)
                {
                    if (grp.Group is null) continue;
                    foreach (var outItem in grp.Group)
                    {
                        if (string.IsNullOrWhiteSpace(outItem.Id) || outItem.Count <= 0) continue;
                        theoreticalGen[outItem.Id] = theoreticalGen.GetValueOrDefault(outItem.Id) + outItem.Count;
                    }
                }
            }
        }

        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in req.ProductivityItemIds)
        {
            if (!string.IsNullOrWhiteSpace(id))
                itemIds.Add(id);
        }

        if (req.AllProductivity)
        {
            foreach (var id in theoreticalGen.Keys) itemIds.Add(id);
            foreach (var id in theoreticalCost.Keys) itemIds.Add(id);
            foreach (var id in chapter.Bookmarks)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    itemIds.Add(id);
            }
        }
        else if (itemIds.Count == 0)
        {
            foreach (var id in chapter.Bookmarks)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    itemIds.Add(id);
            }
        }

        var resp = new SC_FACTORY_STATISTIC_REQUIRE
        {
            Chapter = chapterId,
            Power = powerRec
        };

        foreach (var itemId in itemIds)
        {
            var gen = theoreticalGen.GetValueOrDefault(itemId);
            var cost = theoreticalCost.GetValueOrDefault(itemId);
            var rec = new SCD_FACTORY_STATISTIC_RECORD
            {
                Rank = req.RankProductivity,
                TheoreticalGen = gen,
                TheoreticalCost = cost
            };
            rec.PointsGen.Add(gen);
            rec.PointsCost.Add(cost);
            resp.Productivity[itemId] = rec;
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnHsFbAsync(PlayerSessionContext ctx, CS_FACTORY_HS_FB req, CancellationToken ct)
    {
        if (req.Undo)
            return;

        var chapterId = ResolveChapterId(ctx.Player, req.ChapterId);
        var chapter = ctx.Player.Factory.GetOrAddChapter(chapterId);
        await SendPowerHsAsync(ctx, chapter, ct);
    }

    // -------------------------------------------------------------------------
    // Production Simulation Helper
    // -------------------------------------------------------------------------

    public async Task<int> TickProductionAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        AssetManager assets,
        string chapterId,
        int rounds,
        CancellationToken ct = default)
    {
        if (rounds <= 0)
            return 0;

        chapterId = ResolveChapterId(player, chapterId);
        var chapter = player.Factory.GetOrAddChapter(chapterId);

        var (_, _, initiallyStopped) = LoginSyncService.ComputeChapterPower(chapter);
        if (initiallyStopped)
            return 0;

        var totalCompletedRounds = 0;
        var initialPowerSave = chapter.PowerSaveCurrent;
        var cacheModifiedNodes = new HashSet<FactoryNodeRecord>();

        for (var r = 0; r < rounds; r++)
        {
            var (powerGen, powerCost, isStopped) = LoginSyncService.ComputeChapterPower(chapter);
            if (isStopped)
                break;

            var completedThisRound = 0;

            foreach (var node in chapter.Nodes)
            {
                if (node.IsDeactive) continue;

                if (IsMinerOrGasCollector(node))
                {
                    var miningItemId = ResolveMinerOutputItemId(chapter, assets, node, out var produceRate, out var consumeItem);
                    if (!string.IsNullOrWhiteSpace(miningItemId) && produceRate > 0)
                    {
                        if (consumeItem is { Count: > 0 } && !string.IsNullOrWhiteSpace(consumeItem.Id))
                        {
                            var availConsume = node.CacheItems.GetValueOrDefault(consumeItem.Id);
                            if (availConsume < consumeItem.Count)
                                continue;
                        }

                        var maxCache = Math.Max(DefaultCacheStackLimit, GetMaxBackpackStack(miningItemId, assets));
                        var curInCache = node.CacheItems.GetValueOrDefault(miningItemId);
                        var space = maxCache - curInCache;
                        if (space > 0)
                        {
                            if (consumeItem is { Count: > 0 } && !string.IsNullOrWhiteSpace(consumeItem.Id))
                                RemoveFromNodeCache(node, consumeItem.Id, consumeItem.Count);

                            var add = Math.Min(produceRate, space);
                            AddToNodeCache(node, miningItemId, add);
                            cacheModifiedNodes.Add(node);
                            completedThisRound++;
                            totalCompletedRounds++;
                        }
                    }
                    continue;
                }

                if (!TryResolveMachineFormula(assets, node, out var formula)) continue;

                var required = AggregateMachineIngredients(formula.Ingredients);
                var canProduce = true;
                foreach (var (itemId, needed) in required)
                {
                    var inCache = node.CacheItems.TryGetValue(itemId, out var c) ? c : 0;
                    var inDepot = _inventory.GetFactoryDepotCount(player, chapterId, itemId);
                    if ((long)inCache + inDepot < needed)
                    {
                        canProduce = false;
                        break;
                    }
                }

                if (!canProduce)
                    continue;

                // Consume ingredients (node cache first, then FactoryDepot)
                foreach (var (itemId, needed) in required)
                {
                    var rem = needed;
                    if (node.CacheItems.TryGetValue(itemId, out var inCache) && inCache > 0)
                    {
                        var takeCache = Math.Min(inCache, rem);
                        RemoveFromNodeCache(node, itemId, takeCache);
                        rem -= takeCache;
                        cacheModifiedNodes.Add(node);
                    }

                    if (rem > 0)
                    {
                        await _inventory.AddFactoryDepotItemAsync(player, liveCtx, chapterId, itemId, -rem, ct);
                    }
                }

                // Produce outcomes into FactoryDepot
                if (formula.Outcomes is not null)
                {
                    foreach (var grp in formula.Outcomes)
                    {
                        if (grp.Group is null) continue;
                        foreach (var outItem in grp.Group)
                        {
                            if (string.IsNullOrWhiteSpace(outItem.Id) || outItem.Count <= 0) continue;
                            await _inventory.AddFactoryDepotItemAsync(
                                player,
                                liveCtx,
                                chapterId,
                                outItem.Id,
                                outItem.Count,
                                ct);
                        }
                    }
                }

                completedThisRound++;
                totalCompletedRounds++;
            }

            // Consume loaded BatteryBurn energy when active burn power stations run this tick
            var batteryBurnTicked = false;
            foreach (var node in chapter.Nodes)
            {
                if (node.IsDeactive ||
                    node.NodeType != NodeTypeBurnPower ||
                    node.BatteryBurn is not { EnergyCurrent: > 0 } burn)
                {
                    continue;
                }
                burn.EnergyCurrent = Math.Max(0, burn.EnergyCurrent - 1);
                ConsumeBurnedBatteryFuelFromCache(node, burn);
                cacheModifiedNodes.Add(node);
                batteryBurnTicked = true;
            }

            // Update chapter battery storage when net power is negative or positive
            if (powerCost > powerGen)
            {
                chapter.PowerSaveCurrent = Math.Max(0L, chapter.PowerSaveCurrent - (powerCost - powerGen));
            }
            else if (powerGen > powerCost && chapter.PowerSaveCurrent < PowerSaveMax)
            {
                chapter.PowerSaveCurrent = Math.Min(PowerSaveMax, chapter.PowerSaveCurrent + (powerGen - powerCost));
            }

            if (completedThisRound == 0 && !batteryBurnTicked)
                break;
        }

        var powerSaveChanged = chapter.PowerSaveCurrent != initialPowerSave;
        if (liveCtx is not null && (totalCompletedRounds > 0 || powerSaveChanged || cacheModifiedNodes.Count > 0))
        {
            await liveCtx.SaveAsync(ct);

            if (cacheModifiedNodes.Count > 0)
            {
                var (_, _, stoppedNow) = LoginSyncService.ComputeChapterPower(chapter);
                var modNodes = new SC_FACTORY_MODIFY_CHAPTER_NODES
                {
                    Tms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    ChapterId = chapterId
                };
                foreach (var n in cacheModifiedNodes)
                    modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(n, !stoppedNow, assets, chapter));
                await liveCtx.SendAsync(modNodes, ct);
            }

            await SendPowerHsAsync(liveCtx, chapter, ct);
        }

        return totalCompletedRounds;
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

    private static (int NodeType, long PowerCost, long PowerGen) ResolveBuildingStats(
        AssetManager assets,
        string templateId)
    {
        var rawType = 0;
        var powerCost = 0L;
        if (assets.Extracted.FactoryBuildings.TryGetValue(templateId, out var bld))
        {
            rawType = bld.Type;
            powerCost = bld.PowerConsume;
        }

        var nodeType = assets.ResolveFcNodeType(templateId, rawType);
        if (nodeType == 0 && !string.IsNullOrWhiteSpace(templateId))
        {
            if (templateId.Contains("valve", StringComparison.OrdinalIgnoreCase))
            {
                nodeType = templateId.Contains("fluid", StringComparison.OrdinalIgnoreCase) ||
                           templateId.Contains("pipe", StringComparison.OrdinalIgnoreCase)
                    ? NodeTypeFluidValve
                    : NodeTypeBoxValve;
            }
            else if (templateId.Contains("pipe", StringComparison.OrdinalIgnoreCase) ||
                     templateId.Contains("fluid_conveyor", StringComparison.OrdinalIgnoreCase))
            {
                nodeType = NodeTypeFluidConveyor;
            }
            else if (templateId.Contains("belt", StringComparison.OrdinalIgnoreCase) ||
                     templateId.Contains("conveyor", StringComparison.OrdinalIgnoreCase))
            {
                nodeType = NodeTypeBoxConveyor;
            }
            else if (templateId.Contains("heal", StringComparison.OrdinalIgnoreCase))
            {
                nodeType = NodeTypeHealTower;
            }
        }

        var powerGen = 0L;
        if (assets.Extracted.FactoryHubs.TryGetValue(templateId, out var hub) && hub.PowerGenerate > 0)
        {
            powerGen = hub.PowerGenerate;
        }
        else if (assets.Extracted.FactoryPowerStations.TryGetValue(templateId, out var ps) && ps.PowerProvide > 0)
        {
            powerGen = ps.PowerProvide;
        }

        return (nodeType, powerCost, powerGen);
    }

    private static FactoryNodeRecord CreateNode(
        FactoryChapterState chapter,
        AssetManager assets,
        string templateId,
        int mapId,
        SCD_VEC3_INT? position,
        SCD_VEC3_INT? direction,
        string? producerMode)
    {
        var (nodeType, powerCost, powerGen) = ResolveBuildingStats(assets, templateId);
        var nodeId = AllocateNodeId(chapter);
        var primaryComId = AllocateComponentId(chapter, nodeType);
        var resolvedMapId = mapId != 0 ? mapId : assets.ResolveMapIdForChapter(chapter.ChapterId);

        var dirX = direction?.X ?? 0;
        var dirY = direction?.Y ?? 0;
        var dirZ = direction?.Z ?? 0;
        if (dirX == 0 && dirY == 0 && dirZ == 0)
            dirZ = 1;

        var node = new FactoryNodeRecord
        {
            NodeId = nodeId,
            NodeType = nodeType,
            TemplateId = templateId,
            MapId = resolvedMapId,
            PosX = position?.X ?? 0,
            PosY = position?.Y ?? 0,
            PosZ = position?.Z ?? 0,
            DirX = dirX,
            DirY = dirY,
            DirZ = dirZ,
            IsDeactive = false,
            PowerCost = powerCost,
            PowerGen = powerGen,
            PrimaryComponentId = primaryComId
        };

        if (IsMinerOrGasCollector(node))
            UpdateMinerVeinBinding(chapter, assets, node);

        if (!string.IsNullOrEmpty(producerMode))
            ApplyProducerMode(node, assets, producerMode);

        return node;
    }

    private static bool IsMinerOrGasCollector(FactoryNodeRecord node) =>
        node.NodeType is NodeTypeCollector or NodeTypeWaterCollector or NodeTypeGasCollector;

    private static void UpdateMinerVeinBinding(
        FactoryChapterState chapter,
        AssetManager assets,
        FactoryNodeRecord node)
    {
        if (assets.TryResolveMineForPlacement(
                chapter.ChapterId,
                node.MapId,
                node.PosX,
                node.PosY,
                node.PosZ,
                node.DirX,
                node.DirZ,
                node.TemplateId,
                node.NodeType,
                out var mine) &&
            mine is not null)
        {
            node.MiningItemId = mine.ItemId;
        }
        else
        {
            node.MiningItemId = null;
        }
    }

    private static string? ResolveMinerOutputItemId(
        FactoryChapterState chapter,
        AssetManager assets,
        FactoryNodeRecord node,
        out int produceRate,
        out ItemCountEntry? consumeItem)
    {
        produceRate = 1;
        consumeItem = null;

        var miningId = node.MiningItemId;
        if (string.IsNullOrWhiteSpace(miningId) &&
            assets.TryResolveMineForPlacement(
                chapter.ChapterId,
                node.MapId,
                node.PosX,
                node.PosY,
                node.PosZ,
                node.DirX,
                node.DirZ,
                node.TemplateId,
                node.NodeType,
                out var mine) &&
            mine is not null)
        {
            node.MiningItemId = mine.ItemId;
            miningId = mine.ItemId;
        }

        if (string.IsNullOrWhiteSpace(miningId))
            return null;

        var isGasCollector = node.NodeType == NodeTypeGasCollector ||
                             string.Equals(node.TemplateId, "gas_pump_1", StringComparison.Ordinal);
        if (isGasCollector)
        {
            return miningId.StartsWith("item_gas_", StringComparison.Ordinal) ? miningId : null;
        }

        if (!string.IsNullOrWhiteSpace(node.TemplateId) &&
            assets.FactoryMiners.TryGetValue(node.TemplateId, out var minerCfg) &&
            minerCfg.Mineable is { Count: > 0 })
        {
            var spec = minerCfg.Mineable.FirstOrDefault(m =>
                string.Equals(m.MiningItemId, miningId, StringComparison.Ordinal));
            if (spec is null)
                return null;

            if (spec.ProduceRate > 0)
                produceRate = spec.ProduceRate;
            if (spec.ConsumeItem is { Count: > 0 } && !string.IsNullOrWhiteSpace(spec.ConsumeItem.Id))
                consumeItem = spec.ConsumeItem;
        }

        return miningId;
    }

    private static void ApplyProducerMode(FactoryNodeRecord node, AssetManager assets, string? toMode)
    {
        var mode = toMode ?? "";
        node.ProducerMode = mode;
        if (!string.IsNullOrEmpty(mode) && assets.Extracted.FactoryMachineCrafts.ContainsKey(mode))
            node.FormulaId = mode;
    }

    private static bool TryResolveMachineFormula(
        AssetManager assets,
        FactoryNodeRecord node,
        [NotNullWhen(true)] out FactoryMachineCraftEntry? formula)
    {
        if (!string.IsNullOrEmpty(node.FormulaId) &&
            assets.Extracted.FactoryMachineCrafts.TryGetValue(node.FormulaId, out var f1))
        {
            formula = f1;
            return true;
        }

        if (!string.IsNullOrEmpty(node.ProducerMode) &&
            assets.Extracted.FactoryMachineCrafts.TryGetValue(node.ProducerMode, out var f2))
        {
            formula = f2;
            return true;
        }

        formula = null;
        return false;
    }

    private static FACTORY_OP_TYPE InferOpType(CS_FACTORY_OP.OpPayloadOneofCase payloadCase) => payloadCase switch
    {
        CS_FACTORY_OP.OpPayloadOneofCase.Place => FACTORY_OP_TYPE.Place,
        CS_FACTORY_OP.OpPayloadOneofCase.PlaceConveyor => FACTORY_OP_TYPE.PlaceConveyor,
        CS_FACTORY_OP.OpPayloadOneofCase.PlaceSign => FACTORY_OP_TYPE.PlaceSign,
        CS_FACTORY_OP.OpPayloadOneofCase.BatchPlace => FACTORY_OP_TYPE.PlaceBatch,
        CS_FACTORY_OP.OpPayloadOneofCase.BatchMove => FACTORY_OP_TYPE.MoveBatch,
        CS_FACTORY_OP.OpPayloadOneofCase.Dismantle => FACTORY_OP_TYPE.Dismantle,
        CS_FACTORY_OP.OpPayloadOneofCase.DismantleBatch => FACTORY_OP_TYPE.DismantleBatch,
        CS_FACTORY_OP.OpPayloadOneofCase.DismantleBoxConveyor => FACTORY_OP_TYPE.DismantleBoxConveyor,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveNode => FACTORY_OP_TYPE.MoveNode,
        CS_FACTORY_OP.OpPayloadOneofCase.EnableNode => FACTORY_OP_TYPE.EnableNode,
        CS_FACTORY_OP.OpPayloadOneofCase.RepairNode => FACTORY_OP_TYPE.RepairNode,
        CS_FACTORY_OP.OpPayloadOneofCase.ChangeProducerMode => FACTORY_OP_TYPE.ChangeProducerMode,
        CS_FACTORY_OP.OpPayloadOneofCase.SetSelectTarget => FACTORY_OP_TYPE.SetSelectTarget,
        CS_FACTORY_OP.OpPayloadOneofCase.AddConnection => FACTORY_OP_TYPE.AddConnection,
        CS_FACTORY_OP.OpPayloadOneofCase.DelConnection => FACTORY_OP_TYPE.DelConnection,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemDepotToCache => FACTORY_OP_TYPE.MoveItemDepotToCache,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemCacheToDepot => FACTORY_OP_TYPE.MoveItemCacheToDepot,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemBagToCache => FACTORY_OP_TYPE.MoveItemBagToCache,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemCacheToBag => FACTORY_OP_TYPE.MoveItemCacheToBag,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemCacheToCache => FACTORY_OP_TYPE.MoveItemCacheToCache,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemConveyorToBag => FACTORY_OP_TYPE.MoveItemConveyorToBag,
        CS_FACTORY_OP.OpPayloadOneofCase.CacheTransportTransfer => FACTORY_OP_TYPE.CacheTransportTransfer,
        CS_FACTORY_OP.OpPayloadOneofCase.CacheTransportEnable => FACTORY_OP_TYPE.CacheTransportEnable,
        CS_FACTORY_OP.OpPayloadOneofCase.SetTravelPoleDefaultNext => FACTORY_OP_TYPE.SetTravelPoleDefaultNext,
        CS_FACTORY_OP.OpPayloadOneofCase.UseHealTowerPoint => FACTORY_OP_TYPE.UseHealTowerPoint,
        CS_FACTORY_OP.OpPayloadOneofCase.BattleRepair => FACTORY_OP_TYPE.BattleRepair,
        CS_FACTORY_OP.OpPayloadOneofCase.GridBoxInnerMove => FACTORY_OP_TYPE.GridBoxInnerMove,
        CS_FACTORY_OP.OpPayloadOneofCase.GridBoxInnerSplit => FACTORY_OP_TYPE.GridBoxInnerSplit,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemBagToGridBox => FACTORY_OP_TYPE.MoveItemBagToGridBox,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemGridBoxToBag => FACTORY_OP_TYPE.MoveItemGridBoxToBag,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemDepotToGridBox => FACTORY_OP_TYPE.MoveItemDepotToGridBox,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveItemGridBoxToDepot => FACTORY_OP_TYPE.MoveItemGridBoxToDepot,
        CS_FACTORY_OP.OpPayloadOneofCase.MoveAllCacheOutItemToBag => FACTORY_OP_TYPE.MoveAllCacheOutItemToBag,
        CS_FACTORY_OP.OpPayloadOneofCase.QuickPutBattery => FACTORY_OP_TYPE.QuickPutBattery,
        CS_FACTORY_OP.OpPayloadOneofCase.ReverseFluidConveyorDirection => FACTORY_OP_TYPE.ReverseFluidConveyorDirection,
        CS_FACTORY_OP.OpPayloadOneofCase.SetValveItem => FACTORY_OP_TYPE.SetValveItem,
        CS_FACTORY_OP.OpPayloadOneofCase.SetValveLimit => FACTORY_OP_TYPE.SetValveLimit,
        CS_FACTORY_OP.OpPayloadOneofCase.ResetValveRecord => FACTORY_OP_TYPE.ResetValveRecord,
        CS_FACTORY_OP.OpPayloadOneofCase.SetValveSpeedLimit => FACTORY_OP_TYPE.SetValveSpeedLimit,
        CS_FACTORY_OP.OpPayloadOneofCase.BatchCloseValveSpeedLimit => FACTORY_OP_TYPE.BatchCloseValveSpeedLimit,
        CS_FACTORY_OP.OpPayloadOneofCase.SetFluidReactionAutoClearCacheWhenAllBlock => FACTORY_OP_TYPE.SetFluidReactionAutoClearCacheWhenAllBlock,
        CS_FACTORY_OP.OpPayloadOneofCase.TakeOutFluidFromLiquidBody => FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody,
        CS_FACTORY_OP.OpPayloadOneofCase.PutInFluidToLiquidBody => FACTORY_OP_TYPE.PutInFluidToLiquidBody,
        CS_FACTORY_OP.OpPayloadOneofCase.FillingFluidComWithBag => FACTORY_OP_TYPE.FillingFluidComWithBag,
        CS_FACTORY_OP.OpPayloadOneofCase.FillingFluidComWithDepot => FACTORY_OP_TYPE.FillingFluidComWithDepot,
        CS_FACTORY_OP.OpPayloadOneofCase.SubmitItemToPendingData => FACTORY_OP_TYPE.SubmitPendingItems,
        CS_FACTORY_OP.OpPayloadOneofCase.CancelOneBatchPending => FACTORY_OP_TYPE.CancelBatchPending,
        CS_FACTORY_OP.OpPayloadOneofCase.SetSocialLike => FACTORY_OP_TYPE.SetSocialLike,
        CS_FACTORY_OP.OpPayloadOneofCase.AddUdPipeConn => FACTORY_OP_TYPE.AddUdPipeConnection,
        CS_FACTORY_OP.OpPayloadOneofCase.DelUdPipeConn => FACTORY_OP_TYPE.DelUdPipeConnection,
        CS_FACTORY_OP.OpPayloadOneofCase.SubmitReportSign => FACTORY_OP_TYPE.SubmitReportSign,
        CS_FACTORY_OP.OpPayloadOneofCase.TakeOutFluidFromGasMine => FACTORY_OP_TYPE.TakeOutFluidFromGasMine,
        CS_FACTORY_OP.OpPayloadOneofCase.SetFormation => FACTORY_OP_TYPE.SetFormation,
        _ => FACTORY_OP_TYPE.None
    };

    private async Task<bool> DismantleConveyorNodeAsync(
        PlayerSessionContext ctx,
        FactoryChapterState chapter,
        string chapterId,
        uint nodeId,
        IList<int>? indexList,
        bool returnCacheToDepot,
        List<uint> removedNodeIds,
        List<FactoryNodeRecord> modifiedNodes,
        Dictionary<int, (List<FactoryWireRecord> Added, List<ulong> Removed)> wireChangesByMap,
        CancellationToken ct)
    {
        var node = FindNodeById(chapter, nodeId);
        if (node is null)
            return false;

        if (indexList is not { Count: > 0 } || node.ConveyorPoints is not { Count: > 0 })
        {
            return await DismantleSingleNodeAsync(
                ctx, chapter, chapterId, nodeId, returnCacheToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct);
        }

        var pointCount = node.ConveyorPoints.Count;
        var removeSet = new HashSet<int>();
        foreach (var idx in indexList)
        {
            if (idx >= 0 && idx < pointCount)
                removeSet.Add(idx);
        }

        if (removeSet.Count == 0)
            return false;

        if (removeSet.Count >= pointCount)
        {
            return await DismantleSingleNodeAsync(
                ctx, chapter, chapterId, nodeId, returnCacheToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct);
        }

        // Build contiguous surviving point index segments
        var segments = new List<List<int>>();
        List<int>? currentSeg = null;
        for (var i = 0; i < pointCount; i++)
        {
            if (removeSet.Contains(i))
            {
                currentSeg = null;
                continue;
            }

            if (currentSeg is null)
            {
                currentSeg = [];
                segments.Add(currentSeg);
            }
            currentSeg.Add(i);
        }

        if (segments.Count == 0)
        {
            return await DismantleSingleNodeAsync(
                ctx, chapter, chapterId, nodeId, returnCacheToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct);
        }

        // Snapshot items at removed indices before mutating conveyor state atomically in memory.
        var removedItems = new Dictionary<string, int>(StringComparer.Ordinal);
        if (node.ConveyorItems is { Count: > 0 })
        {
            foreach (var remIdx in removeSet)
            {
                if (node.ConveyorItems.TryGetValue(remIdx, out var slot) &&
                    !string.IsNullOrWhiteSpace(slot.Id) &&
                    slot.Count > 0)
                {
                    removedItems[slot.Id] = (int)Math.Min(int.MaxValue, (long)removedItems.GetValueOrDefault(slot.Id) + slot.Count);
                }
            }

            // Also conserve any out-of-range ConveyorItems (>= pointCount) that weren't in any segment
            foreach (var (slotIdx, slot) in node.ConveyorItems)
            {
                if ((slotIdx < 0 || slotIdx >= pointCount) &&
                    !string.IsNullOrWhiteSpace(slot.Id) &&
                    slot.Count > 0)
                {
                    removedItems[slot.Id] = (int)Math.Min(int.MaxValue, (long)removedItems.GetValueOrDefault(slot.Id) + slot.Count);
                }
            }
        }

        var oldPoints = node.ConveyorPoints;
        var oldItems = node.ConveyorItems;

        // Mutate conveyor geometry, items, and split nodes in memory BEFORE awaiting any socket I/O
        // so a mid-send disconnect can never leave both credited inventory and un-mutated belt items.
        var firstSeg = segments[0];
        node.ConveyorPoints = firstSeg.Select(i => oldPoints[i]).ToList();
        if (node.ConveyorPoints[0].Length >= 3)
        {
            node.PosX = node.ConveyorPoints[0][0];
            node.PosY = node.ConveyorPoints[0][1];
            node.PosZ = node.ConveyorPoints[0][2];
        }
        node.ConveyorItems = RemapConveyorSegmentItems(oldItems, firstSeg);
        modifiedNodes.Add(node);

        // Additional surviving segments (when split in the middle) spawn new conveyor nodes
        var dirVec = new SCD_VEC3_INT { X = node.DirX, Y = node.DirY, Z = node.DirZ };
        for (var s = 1; s < segments.Count; s++)
        {
            var seg = segments[s];
            var segPts = seg.Select(i => oldPoints[i]).ToList();
            var startPt = segPts[0];
            var startVec = startPt.Length >= 3
                ? new SCD_VEC3_INT { X = startPt[0], Y = startPt[1], Z = startPt[2] }
                : new SCD_VEC3_INT { X = node.PosX, Y = node.PosY, Z = node.PosZ };
            var splitNode = CreateNode(
                chapter,
                ctx.Assets,
                node.TemplateId,
                node.MapId,
                startVec,
                dirVec,
                producerMode: null);
            splitNode.ConveyorPoints = segPts;
            splitNode.FluidConveyorReversed = node.FluidConveyorReversed;
            splitNode.ConveyorItems = RemapConveyorSegmentItems(oldItems, seg);
            chapter.Nodes.Add(splitNode);
            modifiedNodes.Add(splitNode);
        }

        if (removedItems.Count > 0)
            await ReturnConservedItemsAsync(ctx, chapterId, removedItems, returnCacheToDepot, ct);

        return true;
    }

    private static Dictionary<int, FactoryGridSlotRecord>? RemapConveyorSegmentItems(
        Dictionary<int, FactoryGridSlotRecord>? oldItems,
        List<int> segmentIndices)
    {
        if (oldItems is not { Count: > 0 })
            return null;

        Dictionary<int, FactoryGridSlotRecord>? remapped = null;
        for (var newIdx = 0; newIdx < segmentIndices.Count; newIdx++)
        {
            var oldIdx = segmentIndices[newIdx];
            if (oldItems.TryGetValue(oldIdx, out var slot) &&
                !string.IsNullOrWhiteSpace(slot.Id) &&
                slot.Count > 0)
            {
                remapped ??= [];
                remapped[newIdx] = new FactoryGridSlotRecord { Id = slot.Id, Count = slot.Count };
            }
        }

        return remapped;
    }

    private async Task ReturnConservedItemsAsync(
        PlayerSessionContext ctx,
        string chapterId,
        Dictionary<string, int> items,
        bool returnToDepot,
        CancellationToken ct)
    {
        if (items.Count == 0)
            return;

        if (returnToDepot)
        {
            foreach (var (itemId, count) in items)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);
            }
            return;
        }

        var touchedBag = new HashSet<int>();
        var deletedBag = new HashSet<int>();
        foreach (var (itemId, count) in items)
        {
            if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
                continue;

            var canPutInBag = !LiquidIdToBottleSuffix.ContainsKey(itemId) &&
                              !GasIdToFilledJarId.ContainsKey(itemId) &&
                              (!ctx.Assets.Extracted.Items.TryGetValue(itemId, out var it) ||
                               it.MaxBackpackStackCount > 0 ||
                               it.MaxStackCount > 0);
            var addedToBag = canPutInBag
                ? AddItemToBagRespectingStack(
                    ctx.Player.ItemBag,
                    itemId,
                    count,
                    GetMaxBackpackStack(itemId, ctx.Assets),
                    touchedBag,
                    deletedBag)
                : 0;

            var overflow = count - addedToBag;
            if (overflow > 0)
                await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, overflow, ct);
        }

        if (touchedBag.Count > 0 || deletedBag.Count > 0)
            await SendBagGridDeltaAsync(ctx, chapterId, touchedBag, deletedBag, ct);
    }

    private async Task<bool> DismantleSingleNodeAsync(
        PlayerSessionContext ctx,
        FactoryChapterState chapter,
        string chapterId,
        uint nodeId,
        bool returnCacheToDepot,
        List<uint> removedNodeIds,
        List<FactoryNodeRecord> modifiedNodes,
        Dictionary<int, (List<FactoryWireRecord> Added, List<ulong> Removed)> wireChangesByMap,
        CancellationToken ct)
    {
        var node = FindNodeById(chapter, nodeId);
        if (node is null || !CanDismantleNode(node, ctx.Assets))
            return false;

        var toReturn = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (itemId, count) in node.CacheItems)
        {
            if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                toReturn[itemId] = (int)Math.Min(int.MaxValue, (long)toReturn.GetValueOrDefault(itemId) + count);
        }
        node.CacheItems.Clear();

        if (node.GridBoxSlots is { Count: > 0 })
        {
            foreach (var slot in node.GridBoxSlots.Values)
            {
                if (!string.IsNullOrWhiteSpace(slot.Id) && slot.Count > 0)
                    toReturn[slot.Id] = (int)Math.Min(int.MaxValue, (long)toReturn.GetValueOrDefault(slot.Id) + slot.Count);
            }
            node.GridBoxSlots.Clear();
        }

        if (node.ConveyorItems is { Count: > 0 })
        {
            foreach (var slot in node.ConveyorItems.Values)
            {
                if (!string.IsNullOrWhiteSpace(slot.Id) && slot.Count > 0)
                    toReturn[slot.Id] = (int)Math.Min(int.MaxValue, (long)toReturn.GetValueOrDefault(slot.Id) + slot.Count);
            }
            node.ConveyorItems.Clear();
        }

        if (node.NodeId > 0 &&
            node.NodeId <= int.MaxValue &&
            chapter.PendingBatches is not null &&
            chapter.PendingBatches.Remove(-(int)node.NodeId, out var paidRecord) &&
            paidRecord?.SubmittedItems is { Count: > 0 })
        {
            foreach (var (itemId, count) in paidRecord.SubmittedItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    toReturn[itemId] = (int)Math.Min(int.MaxValue, (long)toReturn.GetValueOrDefault(itemId) + count);
            }
        }

        DetachUdPipePeer(chapter, node, modifiedNodes);

        // Clear any dangling TravelPoleDefaultNext references pointing to this node
        foreach (var other in chapter.Nodes)
        {
            if (!ReferenceEquals(other, node) && other.TravelPoleDefaultNext == node.NodeId)
            {
                other.TravelPoleDefaultNext = 0u;
                modifiedNodes.Add(other);
            }
        }

        // Remove wires attached to this node's components
        var minCom = (ulong)node.PrimaryComponentId;
        var maxComExclusive = minCom + GetComponentSpan(node.NodeType);
        var matchNodeIdAsCom = node.NodeId < 100;
        var nodeAsCom = (ulong)node.NodeId;
        for (var i = chapter.Wires.Count - 1; i >= 0; i--)
        {
            var w = chapter.Wires[i];
            if ((w.FromComId >= minCom && w.FromComId < maxComExclusive) ||
                (w.ToComId >= minCom && w.ToComId < maxComExclusive) ||
                (matchNodeIdAsCom && (w.FromComId == nodeAsCom || w.ToComId == nodeAsCom)))
            {
                chapter.Wires.RemoveAt(i);
                GetWireChangeBucket(wireChangesByMap, w.MapId).Removed.Add(w.Index);
            }
        }

        chapter.Nodes.Remove(node);
        removedNodeIds.Add(node.NodeId);

        if (toReturn.Count > 0)
            await ReturnConservedItemsAsync(ctx, chapterId, toReturn, returnCacheToDepot, ct);

        return true;
    }

    private static bool CanDismantleNode(FactoryNodeRecord node, AssetManager assets)
    {
        if (IsHubNodeType(node.NodeType))
            return false;

        if (!string.IsNullOrWhiteSpace(node.TemplateId) &&
            assets.Extracted.FactoryBuildings.TryGetValue(node.TemplateId, out var bld) &&
            !bld.CanDelete)
        {
            return false;
        }

        return true;
    }

    private static void RecordPaidConstructionRefunds(
        FactoryChapterState chapter,
        List<FactoryNodeRecord> materializedNodes,
        Dictionary<string, int>? submittedItems)
    {
        if (materializedNodes.Count == 0 || submittedItems is not { Count: > 0 })
            return;

        chapter.PendingBatches ??= [];
        var count = materializedNodes.Count;
        var perNodeRefunds = new Dictionary<string, int>[count];
        for (var i = 0; i < count; i++)
            perNodeRefunds[i] = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (itemId, total) in submittedItems)
        {
            if (string.IsNullOrWhiteSpace(itemId) || total <= 0)
                continue;

            var baseShare = total / count;
            var rem = total % count;
            for (var i = 0; i < count; i++)
            {
                var share = baseShare + (i < rem ? 1 : 0);
                if (share > 0)
                    perNodeRefunds[i][itemId] = share;
            }
        }

        for (var i = 0; i < count; i++)
        {
            var node = materializedNodes[i];
            if (perNodeRefunds[i].Count == 0 || node.NodeId == 0 || node.NodeId > int.MaxValue)
                continue;

            var refundKey = -(int)node.NodeId;
            chapter.PendingBatches[refundKey] = new FactoryPendingBatchRecord
            {
                SlotId = refundKey,
                SubmittedItems = perNodeRefunds[i]
            };
        }
    }

    private static bool IsHubNodeType(int nodeType) => nodeType is 3 or 22 or 55;

    private static uint GetComponentSpan(int nodeType) => IsHubNodeType(nodeType) ? 20u : ComponentIdStride;

    private static FactoryNodeRecord? FindNodeById(FactoryChapterState chapter, uint nodeId) =>
        chapter.Nodes.FirstOrDefault(n => n.NodeId == nodeId);

    private static FactoryNodeRecord? FindNodeByComponentId(FactoryChapterState chapter, uint comId)
    {
        foreach (var n in chapter.Nodes)
        {
            var span = GetComponentSpan(n.NodeType);
            if (n.PrimaryComponentId > 0 && comId >= n.PrimaryComponentId && comId < n.PrimaryComponentId + span)
                return n;
        }

        return comId < 100
            ? chapter.Nodes.FirstOrDefault(n => n.NodeId == comId)
            : null;
    }

    private static FactoryNodeRecord? FindNodeByComponentOrNodeId(FactoryChapterState chapter, uint id) =>
        FindNodeByComponentId(chapter, id);

    public static uint ResolveUdPipeComponentId(FactoryNodeRecord node)
    {
        var proto = LoginSyncService.BuildFactoryNodeProto(node, inPower: false);
        var existing = proto.Components.FirstOrDefault(
            c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.UdPipe);
        if (existing is not null && existing.ComponentId > 0)
            return existing.ComponentId;

        return AllocateExtraComponentId(proto, node, UdPipePreferredOffset);
    }

    private static uint AllocateNodeId(FactoryChapterState chapter)
    {
        if (chapter.NextNodeId == 0)
            chapter.NextNodeId = 1;
        while (chapter.Nodes.Any(n => n.NodeId == chapter.NextNodeId))
            chapter.NextNodeId++;
        return chapter.NextNodeId++;
    }

    private static uint AllocateComponentId(FactoryChapterState chapter, int nodeType)
    {
        var stride = GetComponentSpan(nodeType);
        if (chapter.NextComponentId < 100)
            chapter.NextComponentId = 100;
        while (chapter.Nodes.Any(n =>
        {
            var existingSpan = GetComponentSpan(n.NodeType);
            return chapter.NextComponentId < n.PrimaryComponentId + existingSpan &&
                   chapter.NextComponentId + stride > n.PrimaryComponentId;
        }))
        {
            chapter.NextComponentId += stride;
        }

        var id = chapter.NextComponentId;
        chapter.NextComponentId += stride;
        return id;
    }

    private static ulong AllocateWireIndex(FactoryChapterState chapter)
    {
        if (chapter.NextWireIndex == 0)
            chapter.NextWireIndex = 1;
        while (chapter.Wires.Any(w => w.Index == chapter.NextWireIndex))
            chapter.NextWireIndex++;
        return chapter.NextWireIndex++;
    }

    private static (List<FactoryWireRecord> Added, List<ulong> Removed) GetWireChangeBucket(
        Dictionary<int, (List<FactoryWireRecord> Added, List<ulong> Removed)> map,
        int mapId)
    {
        if (!map.TryGetValue(mapId, out var bucket))
        {
            bucket = ([], []);
            map[mapId] = bucket;
        }
        return bucket;
    }

    private static int ComputeDepotMoveCount(
        AssetManager assets,
        string itemId,
        int available,
        ITEM_MOVE_MODE mode)
    {
        if (mode is ITEM_MOVE_MODE.BatchItemId or ITEM_MOVE_MODE.AutoBatch)
            return available;

        var stackLimit = assets.Extracted.Items.TryGetValue(itemId, out var itemEntry) && itemEntry.MaxStackCount > 0
            ? itemEntry.MaxStackCount
            : DefaultCacheStackLimit;
        var capped = Math.Min(available, stackLimit);
        return mode == ITEM_MOVE_MODE.HalfGrid
            ? Math.Max(1, capped / 2)
            : capped;
    }

    private static void AddToNodeCache(FactoryNodeRecord node, string itemId, int count)
    {
        if (count <= 0) return;
        node.CacheItems[itemId] = (int)Math.Min(int.MaxValue, (long)node.CacheItems.GetValueOrDefault(itemId) + count);
    }

    /// <summary>
    /// Attaches persisted non-core factory node components (GridBox, CacheTransport, Valve, TravelPole,
    /// Battle/HealTower, BatteryBurn, BoxConveyor, FluidConveyor, FluidReaction, FluidUdPipe, Social, Sign,
    /// FormationStake, and conveyor mesh points) onto <see cref="SCD_FAC_NODE"/> for both live node updates
    /// and login chapter sync.
    /// </summary>
    public static void AttachExtraNodeComponents(SCD_FAC_NODE nodeProto, FactoryNodeRecord node)
    {
        if (node.ConveyorPoints is { Count: > 0 } && nodeProto.Transform is not null)
        {
            var mesh = new SCD_FAC_MESH { MeshType = 1 };
            foreach (var pt in node.ConveyorPoints)
            {
                if (pt.Length >= 3)
                    mesh.Points.Add(new SCD_VEC3_INT { X = pt[0], Y = pt[1], Z = pt[2] });
            }
            if (mesh.Points.Count > 0)
                nodeProto.Transform.Mesh = mesh;
        }

        void AddComponent(int pos, int comType, uint preferredOffset, SCD_FAC_COM com)
        {
            var comId = AllocateExtraComponentId(nodeProto, node, preferredOffset);
            com.ComponentId = comId;
            com.ComponentType = comType;
            if (!nodeProto.ComponentPos.ContainsKey(pos))
                nodeProto.ComponentPos[pos] = comId;
            nodeProto.Components.Add(com);
        }

        if ((node.GridBoxSlots is not null || node.NodeType == NodeTypeDepositBox) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.GridBox))
        {
            var capacity = GetGridBoxCapacity(node);
            var slots = node.GridBoxSlots;
            var maxIdx = slots is { Count: > 0 } ? Math.Max(capacity - 1, slots.Keys.Max()) : capacity - 1;
            var gridBox = new SCD_FAC_COM_GRID_BOX();
            for (var i = 0; i <= maxIdx; i++)
            {
                if (slots is not null && slots.TryGetValue(i, out var slot) && !string.IsNullOrWhiteSpace(slot.Id) && slot.Count > 0)
                    gridBox.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = slot.Id, Count = slot.Count, Offset = i });
                else
                    gridBox.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0, Offset = i });
            }
            AddComponent(ComPosGridBox1, ComTypeGridBox, 2u, new SCD_FAC_COM { GridBox = gridBox });
        }

        if ((node.CacheTransport is not null || node.NodeType == NodeTypeDepositBox) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.CacheTransport))
        {
            var ctState = node.CacheTransport ?? new FactoryCacheTransportState();
            AddComponent(ComPosCacheTransport, ComTypeCacheTransport, 3u, new SCD_FAC_COM
            {
                CacheTransport = new SCD_FAC_COM_CACHE_TRANSPORT
                {
                    CurrentProgress = ctState.CurrentProgress,
                    TotalProgress = ctState.TotalProgress,
                    AutoTransport = ctState.AutoTransport,
                    InUse = ctState.InUse
                }
            });
        }

        if ((node.TravelPoleDefaultNext.HasValue || node.NodeType == NodeTypeTravelPole) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.TravelPole))
        {
            AddComponent(ComPosTravelPole, ComTypeTravelPole, 2u, new SCD_FAC_COM
            {
                TravelPole = new SCD_FAC_COM_TRAVEL_POLE
                {
                    DefaultNext = node.TravelPoleDefaultNext ?? 0u
                }
            });
        }

        if ((node.BattleState is not null || node.NodeType is NodeTypeBattle or NodeTypeHealTower) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Battle))
        {
            var b = node.BattleState ?? new FactoryBattleState();
            AddComponent(ComPosBattle1, ComTypeBattle, 2u, new SCD_FAC_COM
            {
                Battle = new SCD_FAC_COM_BATTLE
                {
                    EnergyCurrent = b.EnergyCurrent,
                    EnergyMax = b.EnergyMax,
                    InOverloading = b.InOverloading
                }
            });
        }

        if (node.BatteryBurn is not null &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BatteryBurn))
        {
            AddComponent(ComPosBatteryBurn, ComTypeBatteryBurn, 3u, new SCD_FAC_COM
            {
                BatteryBurn = new SCD_FAC_COM_BATTERY_BURN
                {
                    EnergyLoaded = node.BatteryBurn.EnergyLoaded,
                    EnergyCurrent = node.BatteryBurn.EnergyCurrent
                }
            });
        }

        if (node.ConveyorItems is not null &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BoxConveyor))
        {
            var bc = new SCD_FAC_COM_BOX_CONVEYOR();
            foreach (var (idx, slot) in node.ConveyorItems.OrderBy(kv => kv.Key))
            {
                if (string.IsNullOrWhiteSpace(slot.Id) || slot.Count <= 0) continue;
                bc.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = slot.Id, Count = slot.Count, Offset = idx });
                bc.ItemsV2.Add(new SCD_FACTORY_SYNC_BC_ITEM { Id = slot.Id, Index = idx, Offset = idx });
            }
            AddComponent(ComPosBoxConveyor, ComTypeBoxConveyor, 2u, new SCD_FAC_COM { BoxConveyor = bc });
        }

        if (node.NodeType is NodeTypeCollector or NodeTypeWaterCollector &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Collector))
        {
            var collector = new SCD_FAC_COM_COLLECTOR();
            var miningId = LoginSyncService.ResolveAdvertisedMinerItemId(node, assets: null, isGasCollector: false);
            if (!string.IsNullOrWhiteSpace(miningId))
                collector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });
            AddComponent(ComPosCollector, ComTypeCollector, 0u, new SCD_FAC_COM { Collector = collector });
        }
        else if (node.NodeType == NodeTypeGasCollector &&
                 !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.GasCollector))
        {
            var gasCollector = new SCD_FAC_COM_GAS_COLLECTOR();
            var miningId = LoginSyncService.ResolveAdvertisedMinerItemId(node, assets: null, isGasCollector: true);
            if (!string.IsNullOrWhiteSpace(miningId))
                gasCollector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });
            AddComponent(ComPosGasCollector, ComTypeGasCollector, 0u, new SCD_FAC_COM { GasCollector = gasCollector });
        }

        if ((node.FluidConveyorReversed || node.NodeType == NodeTypeFluidConveyor) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidConveyor))
        {
            var heldLiquidId = FindNodeLiquidItemId(node);
            var heldLiquidCount = !string.IsNullOrEmpty(heldLiquidId)
                ? node.CacheItems.GetValueOrDefault(heldLiquidId)
                : 0;
            var fc = new SCD_FAC_COM_FLUID_CONVEYOR
            {
                ItemId = heldLiquidId ?? "",
                FluidHeight = heldLiquidCount > 0 ? Math.Min(heldLiquidCount, DefaultBottleStackLimit) : 0
            };
            AddComponent(ComPosFluidConveyor, ComTypeFluidConveyor, 2u, new SCD_FAC_COM { FluidConveyor = fc });
        }

        var hasHeldFluid = TryFindNodeFluidHoldItem(node, out var containerFluidId, out var containerFluidCount);
        if ((node.NodeType == NodeTypeFluidContainer || (hasHeldFluid && node.NodeType != NodeTypeFluidConveyor)) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidContainer))
        {
            var fluidContainer = new SCD_FAC_COM_FLUID_CONTAINER
            {
                HoldItem = hasHeldFluid
                    ? new SCD_FACTORY_SYNC_ITEM { Id = containerFluidId, Count = containerFluidCount }
                    : new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
            };
            AddComponent(ComPosFluidContainer, ComTypeFluidContainer, 2u, new SCD_FAC_COM { FluidContainer = fluidContainer });
        }

        if ((node.ValveState is not null || node.NodeType is NodeTypeBoxValve or NodeTypeFluidValve) &&
            !nodeProto.Components.Any(c =>
                c.ComponentPayloadCase is SCD_FAC_COM.ComponentPayloadOneofCase.BoxValve or SCD_FAC_COM.ComponentPayloadOneofCase.FluidValve))
        {
            var v = node.ValveState ?? new FactoryValveState { IsFluid = node.NodeType == NodeTypeFluidValve };
            if (v.IsFluid)
            {
                AddComponent(ComPosFluidValve1, ComTypeFluidValve, 2u, new SCD_FAC_COM
                {
                    FluidValve = new SCD_FAC_COM_FLUID_VALVE
                    {
                        SelectedItemId = v.SelectedItemId,
                        ValveEnable = v.ValveEnable,
                        ValvePassed = v.ValveLimit,
                        CurrentPassed = v.CurrentPassed,
                        SpeedLimitEnable = v.SpeedLimitEnable,
                        SpeedLimitValue = v.SpeedLimitValue
                    }
                });
            }
            else
            {
                AddComponent(ComPosBoxValve1, ComTypeBoxValve, 2u, new SCD_FAC_COM
                {
                    BoxValve = new SCD_FAC_COM_BOX_VALVE
                    {
                        SelectedItemId = v.SelectedItemId,
                        ValveEnable = v.ValveEnable,
                        ValvePassed = v.ValveLimit,
                        CurrentPassed = v.CurrentPassed,
                        SpeedLimitEnable = v.SpeedLimitEnable,
                        SpeedLimitValue = v.SpeedLimitValue
                    }
                });
            }
        }

        if ((node.FluidReactionAutoClear.HasValue || node.NodeType == NodeTypeFluidReaction) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidReaction))
        {
            AddComponent(ComPosFluidReaction, ComTypeFluidReaction, 3u, new SCD_FAC_COM
            {
                FluidReaction = new SCD_FAC_COM_FLUID_REACTION
                {
                    AutoClearCacheWhenAllBlock = node.FluidReactionAutoClear ?? false
                }
            });
        }

        if ((node.UdPipeConnComId != 0 || node.NodeType is NodeTypeUdPipeLoader or NodeTypeUdPipeUnloader) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.UdPipe))
        {
            AddComponent(ComPosFluidUdPipe, ComTypeFluidUdPipe, UdPipePreferredOffset, new SCD_FAC_COM
            {
                UdPipe = new SCD_FAC_COM_FLUID_UD_PIPE
                {
                    ConnComId = node.UdPipeConnComId
                }
            });
        }

        if (node.SocialState is not null &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.SocialValue))
        {
            AddComponent(ComPosSocial, ComTypeSocial, 4u, new SCD_FAC_COM
            {
                SocialValue = new SCD_FAC_COM_SOCIAL
                {
                    OwnerId = node.SocialState.OwnerId,
                    SocialNodeId = node.SocialState.SocialNodeId,
                    Like = node.SocialState.Like,
                    LastSetLikeTs = node.SocialState.LastSetLikeTs,
                    ExpirationTs = node.SocialState.ExpirationTs,
                    Preset = node.SocialState.Preset
                }
            });
        }

        if ((node.SignParams is not null || node.NodeType == NodeTypeSign) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Sign))
        {
            var sign = new SCD_FAC_COM_SIGN();
            if (node.SignParams is not null)
                sign.SignId.AddRange(node.SignParams);
            AddComponent(ComPosSign, ComTypeSign, 5u, new SCD_FAC_COM { Sign = sign });
        }

        if ((node.FormationIds is not null || node.NodeType == NodeTypeFormationStake) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FormationStake))
        {
            var stake = new SCD_FAC_COM_FORMATION_STAKE();
            if (node.FormationIds is not null)
                stake.SelectedFormationIds.AddRange(node.FormationIds);
            AddComponent(ComPosFormationStake, ComTypeFormationStake, 2u, new SCD_FAC_COM { FormationStake = stake });
        }
    }

    private static uint AllocateExtraComponentId(SCD_FAC_NODE nodeProto, FactoryNodeRecord node, uint preferredOffset)
    {
        var baseId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;
        var comId = baseId + preferredOffset;
        while (nodeProto.Components.Any(c => c.ComponentId == comId))
            comId++;
        return comId;
    }

    private static int GetGridBoxCapacity(FactoryNodeRecord node) =>
        node.TemplateId is "storager_1" or "storager_nop_1"
            ? DefaultStoragerGridBoxCapacity
            : DefaultGridBoxCapacity;

    private static uint ResolveGridBoxComponentId(FactoryNodeRecord node) =>
        (node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u) + 2u;

    private static Dictionary<int, FactoryGridSlotRecord> EnsureGridBoxSlots(FactoryNodeRecord node) =>
        node.GridBoxSlots ??= [];

    private static FactoryValveState EnsureValveState(FactoryNodeRecord node)
    {
        if (node.ValveState is not null)
            return node.ValveState;

        var isFluid = node.NodeType == NodeTypeFluidValve ||
                      node.TemplateId.Contains("fluid", StringComparison.OrdinalIgnoreCase) ||
                      node.TemplateId.Contains("pipe", StringComparison.OrdinalIgnoreCase);
        node.ValveState = new FactoryValveState
        {
            IsFluid = isFluid,
            SelectedItemId = node.SelectedItemId ?? ""
        };
        return node.ValveState;
    }

    private static int AddItemToGridBox(
        Dictionary<int, FactoryGridSlotRecord> slots,
        int capacity,
        string itemId,
        int count,
        int maxStack,
        int preferredIndex,
        HashSet<int> touchedBoxIndices)
    {
        if (count <= 0)
            return 0;

        var stackCap = Math.Max(1, maxStack);
        var remaining = count;

        if (preferredIndex >= 0 && preferredIndex < capacity)
        {
            if (!slots.TryGetValue(preferredIndex, out var pref) || string.IsNullOrWhiteSpace(pref.Id) || pref.Count <= 0)
            {
                var add = Math.Min(stackCap, remaining);
                slots[preferredIndex] = new FactoryGridSlotRecord { Id = itemId, Count = add };
                remaining -= add;
                touchedBoxIndices.Add(preferredIndex);
            }
            else if (string.Equals(pref.Id, itemId, StringComparison.Ordinal))
            {
                var space = Math.Max(0, stackCap - pref.Count);
                if (space > 0)
                {
                    var add = Math.Min(space, remaining);
                    pref.Count += add;
                    remaining -= add;
                    touchedBoxIndices.Add(preferredIndex);
                }
            }
        }

        // Stack into existing matching slots
        for (var idx = 0; idx < capacity && remaining > 0; idx++)
        {
            if (!slots.TryGetValue(idx, out var slot) || slot.Count <= 0 ||
                !string.Equals(slot.Id, itemId, StringComparison.Ordinal))
            {
                continue;
            }

            var space = Math.Max(0, stackCap - slot.Count);
            if (space <= 0) continue;

            var add = Math.Min(space, remaining);
            slot.Count += add;
            remaining -= add;
            touchedBoxIndices.Add(idx);
        }

        // Allocate into empty slots
        for (var idx = 0; idx < capacity && remaining > 0; idx++)
        {
            if (slots.TryGetValue(idx, out var slot) && !string.IsNullOrWhiteSpace(slot.Id) && slot.Count > 0)
                continue;

            var add = Math.Min(stackCap, remaining);
            slots[idx] = new FactoryGridSlotRecord { Id = itemId, Count = add };
            remaining -= add;
            touchedBoxIndices.Add(idx);
        }

        return count - remaining;
    }

    private static int AddItemToBagPreferred(
        PlayerItemBagData bag,
        string itemId,
        int count,
        int maxStack,
        int preferredIndex,
        HashSet<int> touchedIndices,
        HashSet<int> deletedIndices)
    {
        if (count <= 0)
            return 0;

        var stackCap = Math.Max(1, maxStack);
        var remaining = count;

        if (preferredIndex >= 0 && preferredIndex < DefaultBagGridLimit)
        {
            if (!bag.BagGrids.TryGetValue(preferredIndex, out var pref) || pref.Count <= 0)
            {
                var add = Math.Min(stackCap, remaining);
                bag.BagGrids[preferredIndex] = new BagGridRecord
                {
                    GridIndex = preferredIndex,
                    Id = itemId,
                    Count = add
                };
                remaining -= add;
                deletedIndices.Remove(preferredIndex);
                touchedIndices.Add(preferredIndex);
            }
            else if (string.Equals(pref.Id, itemId, StringComparison.Ordinal))
            {
                var space = Math.Max(0, stackCap - pref.Count);
                if (space > 0)
                {
                    var add = Math.Min(space, remaining);
                    pref.Count += add;
                    remaining -= add;
                    deletedIndices.Remove(preferredIndex);
                    touchedIndices.Add(preferredIndex);
                }
            }
        }

        if (remaining > 0)
        {
            var rest = AddItemToBagRespectingStack(bag, itemId, remaining, stackCap, touchedIndices, deletedIndices);
            remaining -= rest;
        }

        return count - remaining;
    }

    private static int ComputeMaxAddableToBag(
        PlayerItemBagData bag,
        string targetItemId,
        int desired,
        int targetMaxStack)
    {
        if (desired <= 0)
            return 0;

        var stackCap = Math.Max(1, targetMaxStack);
        var occupiedSlots = 0;
        long existingSpace = 0;
        foreach (var grid in bag.BagGrids.Values)
        {
            if (grid.Count <= 0) continue;
            occupiedSlots++;
            if (string.Equals(grid.Id, targetItemId, StringComparison.Ordinal))
                existingSpace += Math.Max(0, stackCap - grid.Count);
        }

        var freeSlots = Math.Max(0, DefaultBagGridLimit - occupiedSlots);
        var totalCap = existingSpace + (long)freeSlots * stackCap;
        return (int)Math.Min(desired, totalCap);
    }

    private (string ItemId, int EnergyValue, int Available, int SourceKind)? FindBestBatteryInInventory(
        PlayerSaveData player,
        string chapterId)
    {
        // Priority 1: Bag (highest tier battery first)
        foreach (var (id, energy) in KnownBatterySpecs)
        {
            var cnt = CountItemInBag(player.ItemBag, id);
            if (cnt > 0)
                return (id, energy, cnt, 0);
        }

        // Priority 2: Chapter FactoryDepot
        foreach (var (id, energy) in KnownBatterySpecs)
        {
            var cnt = _inventory.GetFactoryDepotCount(player, chapterId, id);
            if (cnt > 0)
                return (id, energy, cnt, 1);
        }

        // Priority 3: StackableDepot
        foreach (var (id, energy) in KnownBatterySpecs)
        {
            var cnt = _inventory.GetItemCount(player, id);
            if (cnt > 0)
                return (id, energy, cnt, 2);
        }

        return null;
    }

    private static int ResolveSceneNameToMapId(AssetManager assets, string? sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName))
            return 0;

        var trimmed = sceneName.Trim();
        if (assets.LevelsByStrId.TryGetValue(trimmed, out var lv))
            return assets.ResolveMapIdForLevel(lv.IdNum);

        if (assets.Extracted.MapIds.MapIdStrToNum.TryGetValue(trimmed, out var mapNum) && mapNum > 0)
            return mapNum;

        if (int.TryParse(trimmed, out var parsed) && parsed > 0)
            return parsed;

        return 0;
    }

    private static string ResolveGasMineItemId(FactoryChapterState chapter, AssetManager assets, int gasPointShortId)
    {
        if (gasPointShortId > 0)
        {
            var key = gasPointShortId.ToString();
            var node = chapter.Nodes.FirstOrDefault(n =>
                n.NodeId == (uint)gasPointShortId ||
                (!string.IsNullOrEmpty(n.InstKey) && string.Equals(n.InstKey, key, StringComparison.Ordinal)));

            if (node is not null)
            {
                if (!string.IsNullOrEmpty(node.MiningItemId) && GasIdToFilledJarId.ContainsKey(node.MiningItemId))
                    return node.MiningItemId;

                if (!string.IsNullOrEmpty(node.SelectedItemId) && GasIdToFilledJarId.ContainsKey(node.SelectedItemId))
                    return node.SelectedItemId;

                foreach (var (itemId, count) in node.CacheItems)
                {
                    if (count > 0 && GasIdToFilledJarId.ContainsKey(itemId))
                        return itemId;
                }
            }

            if (assets.FactoryMinesByChapter.TryGetValue(chapter.ChapterId, out var chMines))
            {
                var matchedMine = chMines.FirstOrDefault(m =>
                    (m.LogicId == gasPointShortId || (int)(m.LogicId % 100_000_000L) == gasPointShortId) &&
                    GasIdToFilledJarId.ContainsKey(m.ItemId));
                if (matchedMine is not null)
                    return matchedMine.ItemId;
            }
        }

        return DefaultGasItemId;
    }

    private static void DetachUdPipePeer(
        FactoryChapterState chapter,
        FactoryNodeRecord node,
        List<FactoryNodeRecord> modifiedNodes)
    {
        if (node.UdPipeConnComId == 0)
            return;

        var peerComId = node.UdPipeConnComId;
        node.UdPipeConnComId = 0;

        if (peerComId <= uint.MaxValue)
        {
            var peer = FindNodeByComponentId(chapter, (uint)peerComId);
            if (peer is not null && !ReferenceEquals(peer, node) && peer.UdPipeConnComId != 0)
            {
                peer.UdPipeConnComId = 0;
                modifiedNodes.Add(peer);
            }
        }
    }

    private static void ApplyBatchPlaceComs(FactoryNodeRecord node, IEnumerable<CSD_BATCH_PLACE_COM> coms)
    {
        foreach (var com in coms)
        {
            switch (com.ComponentPayloadCase)
            {
                case CSD_BATCH_PLACE_COM.ComponentPayloadOneofCase.BoxValve when com.BoxValve is not null:
                {
                    node.ValveState = new FactoryValveState
                    {
                        IsFluid = false,
                        SelectedItemId = com.BoxValve.SelectedItemId ?? "",
                        ValveEnable = com.BoxValve.ValveEnable,
                        ValveLimit = Math.Clamp(com.BoxValve.ValvePassed, 0, MaxValveCountLimit),
                        SpeedLimitEnable = com.BoxValve.SpeedLimitEnable,
                        SpeedLimitValue = Math.Clamp(com.BoxValve.SpeedLimit, 0, MaxValveSpeedLimit)
                    };
                    break;
                }

                case CSD_BATCH_PLACE_COM.ComponentPayloadOneofCase.FluidValve when com.FluidValve is not null:
                {
                    node.ValveState = new FactoryValveState
                    {
                        IsFluid = true,
                        SelectedItemId = com.FluidValve.SelectedItemId ?? "",
                        ValveEnable = com.FluidValve.ValveEnable,
                        ValveLimit = Math.Clamp(com.FluidValve.ValvePassed, 0, MaxValveCountLimit),
                        SpeedLimitEnable = com.FluidValve.SpeedLimitEnable,
                        SpeedLimitValue = Math.Clamp(com.FluidValve.SpeedLimit, 0, MaxValveSpeedLimit)
                    };
                    break;
                }

                case CSD_BATCH_PLACE_COM.ComponentPayloadOneofCase.FluidReaction when com.FluidReaction is not null:
                    node.FluidReactionAutoClear = com.FluidReaction.AutoClearCacheWhenAllBlock;
                    break;

                case CSD_BATCH_PLACE_COM.ComponentPayloadOneofCase.Sign when com.Sign is not null:
                    node.SignParams = [.. com.Sign.SignIds];
                    break;

                case CSD_BATCH_PLACE_COM.ComponentPayloadOneofCase.FormationStake when com.FormationStake is not null:
                    node.FormationIds = com.FormationStake.SelectedFormationIds.Take(MaxFormationSlots).ToList();
                    break;
            }
        }
    }

    private async Task RefundPendingBatchItemsAsync(
        PlayerSessionContext ctx,
        string chapterId,
        FactoryPendingBatchRecord batch,
        CancellationToken ct)
    {
        if (batch.SubmittedItems is null)
            return;
        foreach (var (itemId, count) in batch.SubmittedItems)
        {
            if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);
        }
    }

    private async Task RefundPendingBatchItemsToBagOrDepotAsync(
        PlayerSessionContext ctx,
        string chapterId,
        FactoryPendingBatchRecord batch,
        CancellationToken ct)
    {
        var items = new Dictionary<string, int>(StringComparer.Ordinal);
        if (batch.SubmittedItems is not null)
        {
            foreach (var (itemId, count) in batch.SubmittedItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    items[itemId] = (int)Math.Min(int.MaxValue, (long)items.GetValueOrDefault(itemId) + count);
            }
        }
        if (items.Count > 0)
            await ReturnConservedItemsAsync(ctx, chapterId, items, returnToDepot: false, ct);
    }

    internal static SCD_BATCH_PENDING_BUILDING_DATA BuildPendingBatchProto(
        FactoryPendingBatchRecord batch,
        bool inPower,
        AssetManager? assets = null,
        FactoryChapterState? chapter = null)
    {
        var proto = new SCD_BATCH_PENDING_BUILDING_DATA
        {
            SlotId = batch.SlotId
        };
        if (batch.PreCostItems is not null)
        {
            foreach (var (itemId, count) in batch.PreCostItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    proto.PreCostItems[itemId] = count;
            }
        }
        if (batch.Nodes is not null)
        {
            foreach (var node in batch.Nodes)
            {
                if (node is not null)
                    proto.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(node, inPower, assets, chapter));
            }
        }
        return proto;
    }

    private static bool HasInvalidVec3(SCD_VEC3_INT? vec) =>
        vec is not null &&
        (Math.Abs((long)vec.X) > MaxCoordinateAbs ||
         Math.Abs((long)vec.Y) > MaxCoordinateAbs ||
         Math.Abs((long)vec.Z) > MaxCoordinateAbs);

    private static bool HasInvalidFloatVec(VECTOR? vec) =>
        vec is not null &&
        (!float.IsFinite(vec.X) || !float.IsFinite(vec.Y) || !float.IsFinite(vec.Z));

    private static bool HasInvalidInteractiveParam(CSD_FACTORY_INTERACTIVE_PARAM? param) =>
        param is not null &&
        (HasInvalidFloatVec(param.Position) || HasInvalidFloatVec(param.Rotation));

    private static bool HasInvalidAreaRelatedPos(CSD_FACTORY_AREA_RELATED_POS? rel) =>
        rel is not null &&
        (HasInvalidVec3(rel.AreaStartPos) ||
         HasInvalidVec3(rel.AreaOffset) ||
         HasInvalidVec3(rel.AreaRotate));

    private static bool TryTransformPoint(
        int x,
        int y,
        int z,
        CSD_FACTORY_AREA_RELATED_POS? rel,
        out int newX,
        out int newY,
        out int newZ)
    {
        if (rel is null)
        {
            newX = x;
            newY = y;
            newZ = z;
            return true;
        }

        long px = rel.AreaStartPos?.X ?? 0;
        long py = rel.AreaStartPos?.Y ?? 0;
        long pz = rel.AreaStartPos?.Z ?? 0;
        long dx = rel.AreaOffset?.X ?? 0;
        long dy = rel.AreaOffset?.Y ?? 0;
        long dz = rel.AreaOffset?.Z ?? 0;
        var ry = rel.AreaRotate?.Y ?? 0;

        var relX = (long)x - px;
        var relY = (long)y - py;
        var relZ = (long)z - pz;

        long rotX;
        long rotZ;
        var normY = ((ry % 360) + 360) % 360;
        switch (normY)
        {
            case 0:
                rotX = relX;
                rotZ = relZ;
                break;
            case 90:
                rotX = relZ;
                rotZ = -relX;
                break;
            case 180:
                rotX = -relX;
                rotZ = -relZ;
                break;
            case 270:
                rotX = -relZ;
                rotZ = relX;
                break;
            default:
                var rad = normY * (Math.PI / 180.0);
                var cos = Math.Cos(rad);
                var sin = Math.Sin(rad);
                rotX = (long)Math.Round(relX * cos + relZ * sin);
                rotZ = (long)Math.Round(-relX * sin + relZ * cos);
                break;
        }

        var outX = px + rotX + dx;
        var outY = py + relY + dy;
        var outZ = pz + rotZ + dz;

        if (Math.Abs(outX) > MaxCoordinateAbs ||
            Math.Abs(outY) > MaxCoordinateAbs ||
            Math.Abs(outZ) > MaxCoordinateAbs)
        {
            newX = newY = newZ = 0;
            return false;
        }

        newX = (int)outX;
        newY = (int)outY;
        newZ = (int)outZ;
        return true;
    }

    private static void RotateCardinalDirectionY(int dirX, int dirZ, int rotateYDeg, out int newDirX, out int newDirZ)
    {
        if (dirX == 0 && dirZ == 0)
            dirZ = 1;

        var normY = ((rotateYDeg % 360) + 360) % 360;
        var snapped = (((int)Math.Round(normY / 90.0) % 4) + 4) % 4 * 90;
        switch (snapped)
        {
            case 90:
                newDirX = dirZ;
                newDirZ = -dirX;
                break;
            case 180:
                newDirX = -dirX;
                newDirZ = -dirZ;
                break;
            case 270:
                newDirX = -dirZ;
                newDirZ = dirX;
                break;
            default:
                newDirX = dirX;
                newDirZ = dirZ;
                break;
        }
    }

    private static bool TryTransformNodePosition(
        FactoryNodeRecord node,
        CSD_FACTORY_AREA_RELATED_POS? rel,
        AssetManager assets,
        out int newX,
        out int newY,
        out int newZ,
        out int newDirX,
        out int newDirY,
        out int newDirZ,
        out List<int[]>? newPoints)
    {
        newPoints = null;
        var origDirX = node.DirX;
        var origDirY = node.DirY;
        var origDirZ = node.DirZ;
        if (origDirX == 0 && origDirY == 0 && origDirZ == 0)
            origDirZ = 1;

        var ry = rel?.AreaRotate?.Y ?? 0;
        RotateCardinalDirectionY(origDirX, origDirZ, ry, out newDirX, out newDirZ);
        newDirY = origDirY;

        if (node.ConveyorPoints is { Count: > 0 })
        {
            var transformedPts = new List<int[]>(node.ConveyorPoints.Count);
            foreach (var pt in node.ConveyorPoints)
            {
                if (pt.Length < 3) continue;
                if (!TryTransformPoint(pt[0], pt[1], pt[2], rel, out var ptx, out var pty, out var ptz))
                {
                    newX = newY = newZ = 0;
                    return false;
                }
                transformedPts.Add([ptx, pty, ptz]);
            }
            newPoints = transformedPts;

            if (transformedPts.Count > 0)
            {
                newX = transformedPts[0][0];
                newY = transformedPts[0][1];
                newZ = transformedPts[0][2];
                return true;
            }

            return TryTransformPoint(node.PosX, node.PosY, node.PosZ, rel, out newX, out newY, out newZ);
        }

        // Transform the building's full occupied voxel footprint [minCorner, maxCorner]
        // and take the new minimum corner so non-square & multi-voxel footprints rotate accurately.
        var (width, _, depth) = assets.ResolveFactoryBuildingDimensions(node.TemplateId, node.NodeType);
        var rotated90 = Math.Abs(origDirX) == 1 && origDirZ == 0;
        var spanX = Math.Max(1, rotated90 ? depth : width);
        var spanZ = Math.Max(1, rotated90 ? width : depth);
        var minX = node.PosX;
        var maxX = node.PosX + spanX - 1;
        var minZ = node.PosZ;
        var maxZ = node.PosZ + spanZ - 1;

        if (!TryTransformPoint(minX, node.PosY, minZ, rel, out var x0, out var y0, out var z0) ||
            !TryTransformPoint(maxX, node.PosY, minZ, rel, out var x1, out _, out var z1) ||
            !TryTransformPoint(minX, node.PosY, maxZ, rel, out var x2, out _, out var z2) ||
            !TryTransformPoint(maxX, node.PosY, maxZ, rel, out var x3, out _, out var z3))
        {
            newX = newY = newZ = 0;
            return false;
        }

        newX = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
        newY = y0;
        newZ = Math.Min(Math.Min(z0, z1), Math.Min(z2, z3));
        return true;
    }

    private static bool TryGetBatteryEnergyValue(string? itemId, out int energyValue)
    {
        if (!string.IsNullOrWhiteSpace(itemId))
        {
            foreach (var (knownId, energy) in KnownBatterySpecs)
            {
                if (string.Equals(knownId, itemId, StringComparison.Ordinal))
                {
                    energyValue = energy;
                    return true;
                }
            }
        }

        energyValue = 0;
        return false;
    }

    private static bool CreditBatteryBurnEnergy(FactoryNodeRecord node, string itemId, int count)
    {
        if (count <= 0 || !TryGetBatteryEnergyValue(itemId, out var energyPerBattery))
            return false;

        node.BatteryBurn ??= new FactoryBatteryBurnState();
        node.BatteryBurn.BurnItemId = itemId;
        var addedEnergy = (long)count * energyPerBattery;
        node.BatteryBurn.EnergyLoaded = (int)Math.Min(int.MaxValue, (long)node.BatteryBurn.EnergyLoaded + addedEnergy);
        node.BatteryBurn.EnergyCurrent = (int)Math.Min(int.MaxValue, (long)node.BatteryBurn.EnergyCurrent + addedEnergy);
        return true;
    }

    private static void DeductBatteryBurnEnergy(FactoryNodeRecord node, string itemId, int removedCount)
    {
        if (removedCount <= 0 ||
            node.BatteryBurn is not { EnergyCurrent: > 0 } burn ||
            !TryGetBatteryEnergyValue(itemId, out var energyPerBattery))
        {
            return;
        }

        var deducted = (long)removedCount * energyPerBattery;
        var nextCurrent = Math.Max(0L, (long)burn.EnergyCurrent - deducted);
        burn.EnergyCurrent = (int)nextCurrent;
        if (burn.EnergyLoaded > burn.EnergyCurrent)
            burn.EnergyLoaded = (int)Math.Max(nextCurrent, (long)burn.EnergyLoaded - deducted);
    }

    private static void ConsumeBurnedBatteryFuelFromCache(FactoryNodeRecord node, FactoryBatteryBurnState burn)
    {
        if (node.CacheItems.Count == 0)
            return;

        long totalCachedBatteryEnergy = 0;
        foreach (var (itemId, cnt) in node.CacheItems)
        {
            if (cnt > 0 && TryGetBatteryEnergyValue(itemId, out var energy))
                totalCachedBatteryEnergy += (long)cnt * energy;
        }

        while (totalCachedBatteryEnergy > burn.EnergyCurrent)
        {
            string? consumeId = null;
            int consumeEnergy = 0;

            if (!string.IsNullOrWhiteSpace(burn.BurnItemId) &&
                node.CacheItems.TryGetValue(burn.BurnItemId, out var activeCnt) &&
                activeCnt > 0 &&
                TryGetBatteryEnergyValue(burn.BurnItemId, out var activeEnergy))
            {
                consumeId = burn.BurnItemId;
                consumeEnergy = activeEnergy;
            }
            else
            {
                foreach (var (knownId, energy) in KnownBatterySpecs)
                {
                    if (node.CacheItems.TryGetValue(knownId, out var cnt) && cnt > 0)
                    {
                        consumeId = knownId;
                        consumeEnergy = energy;
                        break;
                    }
                }
            }

            if (consumeId is null || consumeEnergy <= 0)
                break;

            var cur = node.CacheItems[consumeId];
            if (cur <= 1)
                node.CacheItems.Remove(consumeId);
            else
                node.CacheItems[consumeId] = cur - 1;

            if (string.IsNullOrWhiteSpace(burn.BurnItemId))
                burn.BurnItemId = consumeId;
            totalCachedBatteryEnergy -= consumeEnergy;
        }
    }

    private static void RemoveFromNodeCache(FactoryNodeRecord node, string itemId, int count)
    {
        if (count <= 0 || !node.CacheItems.TryGetValue(itemId, out var cur) || cur <= 0) return;
        var actualRemoved = Math.Min(cur, count);
        var next = cur - actualRemoved;
        if (next <= 0)
            node.CacheItems.Remove(itemId);
        else
            node.CacheItems[itemId] = next;

        DeductBatteryBurnEnergy(node, itemId, actualRemoved);
    }

    public static string ResolveLiquidBodyItemId(FactoryChapterState chapter, string? liquidBodyInstKey)
    {
        if (!string.IsNullOrWhiteSpace(liquidBodyInstKey))
        {
            var key = liquidBodyInstKey.Trim();

            var node = chapter.Nodes.FirstOrDefault(n =>
                (!string.IsNullOrEmpty(n.InstKey) && string.Equals(n.InstKey, key, StringComparison.Ordinal)) ||
                string.Equals(n.NodeId.ToString(), key, StringComparison.Ordinal));
            if (node is not null)
            {
                var nodeLiquid = FindNodeLiquidItemId(node);
                if (!string.IsNullOrEmpty(nodeLiquid))
                    return nodeLiquid;
            }

            if (KnownNonWaterLiquidBodyIds.TryGetValue(key, out var exactLiquid))
                return exactLiquid;

            foreach (var (volumeId, mappedLiquid) in KnownNonWaterLiquidBodyIds)
            {
                if (key.Contains(volumeId, StringComparison.Ordinal))
                    return mappedLiquid;
            }

            if (LiquidIdToBottleSuffix.ContainsKey(key))
                return key;

            var lower = key.ToLowerInvariant();
            if (lower.Contains("xiranite_enr", StringComparison.Ordinal)) return "item_liquid_xiranite_enr";
            if (lower.Contains("xiranite_lowpoly", StringComparison.Ordinal)) return "item_liquid_xiranite_lowpoly";
            if (lower.Contains("xiranite_poly", StringComparison.Ordinal)) return "item_liquid_xiranite_poly";
            if (lower.Contains("xiranite", StringComparison.Ordinal)) return "item_liquid_xiranite";
            if (lower.Contains("sewage", StringComparison.Ordinal)) return "item_liquid_sewage";
            if (lower.Contains("acid", StringComparison.Ordinal)) return "item_liquid_acid";
            if (lower.Contains("grass_2", StringComparison.Ordinal)) return "item_liquid_plant_grass_2";
            if (lower.Contains("grass_1", StringComparison.Ordinal)) return "item_liquid_plant_grass_1";
            if (lower.Contains("copper_enr", StringComparison.Ordinal)) return "item_liquid_copper_enr";
            if (lower.Contains("copper", StringComparison.Ordinal)) return "item_liquid_copper";
        }

        return DefaultLiquidWaterId;
    }

    public static bool TryResolveFilledBottleId(
        string emptyBottleId,
        string liquidId,
        out string filledBottleId,
        out int liquidCapacity)
    {
        if (!string.IsNullOrWhiteSpace(emptyBottleId) &&
            !string.IsNullOrWhiteSpace(liquidId) &&
            EmptyBottleSpecs.TryGetValue(emptyBottleId, out var spec) &&
            (spec.OnlyLiquidId is null || string.Equals(spec.OnlyLiquidId, liquidId, StringComparison.Ordinal)) &&
            LiquidIdToBottleSuffix.TryGetValue(liquidId, out var suffix))
        {
            filledBottleId = spec.FullPrefix + suffix;
            liquidCapacity = spec.Capacity;
            return true;
        }

        filledBottleId = "";
        liquidCapacity = 0;
        return false;
    }

    public static bool TryResolveFullBottleInfo(
        string filledBottleId,
        out string emptyBottleId,
        out string liquidId,
        out int liquidCapacity)
    {
        if (!string.IsNullOrWhiteSpace(filledBottleId))
        {
            foreach (var (prefix, candidateEmptyId, capacity) in FilledBottlePrefixes)
            {
                if (filledBottleId.StartsWith(prefix, StringComparison.Ordinal))
                {
                    var suffix = filledBottleId[prefix.Length..];
                    if (BottleSuffixToLiquidId.TryGetValue(suffix, out var mappedLiquid))
                    {
                        emptyBottleId = candidateEmptyId;
                        liquidId = mappedLiquid;
                        liquidCapacity = capacity;
                        return true;
                    }
                }
            }
        }

        emptyBottleId = "";
        liquidId = "";
        liquidCapacity = 0;
        return false;
    }

    private static string? FindNodeLiquidItemId(FactoryNodeRecord node)
    {
        foreach (var (itemId, count) in node.CacheItems)
        {
            if (count > 0 && LiquidIdToBottleSuffix.ContainsKey(itemId))
                return itemId;
        }
        return null;
    }

    private static bool TryFindNodeFluidHoldItem(FactoryNodeRecord node, out string itemId, out int count)
    {
        foreach (var (id, cnt) in node.CacheItems)
        {
            if (cnt > 0 && (LiquidIdToBottleSuffix.ContainsKey(id) || GasIdToFilledJarId.ContainsKey(id)))
            {
                itemId = id;
                count = cnt;
                return true;
            }
        }

        itemId = "";
        count = 0;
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

        return DefaultBottleStackLimit;
    }

    private static int CountItemInBag(PlayerItemBagData bag, string itemId)
    {
        var total = 0;
        foreach (var grid in bag.BagGrids.Values)
        {
            if (grid.Count > 0 && string.Equals(grid.Id, itemId, StringComparison.Ordinal))
                total += grid.Count;
        }
        return total;
    }

    private static int ComputeMaxSingleGridConvertibleInBag(
        PlayerItemBagData bag,
        BagGridRecord sourceGrid,
        string targetItemId,
        int desired,
        int targetMaxStack)
    {
        if (desired <= 0 || sourceGrid.Count <= 0)
            return 0;

        var clampedDesired = Math.Min(desired, sourceGrid.Count);
        var stackCap = Math.Max(1, targetMaxStack);

        // Full-grid in-place swap requires 0 extra bag slots when the stack fits in one grid.
        if (clampedDesired == sourceGrid.Count && sourceGrid.Count <= stackCap)
            return clampedDesired;

        var occupiedSlots = 0;
        var existingTargetSpace = 0;
        foreach (var grid in bag.BagGrids.Values)
        {
            if (grid.Count <= 0)
                continue;
            occupiedSlots++;
            if (string.Equals(grid.Id, targetItemId, StringComparison.Ordinal))
                existingTargetSpace += Math.Max(0, stackCap - grid.Count);
        }

        var freeSlots = Math.Max(0, DefaultBagGridLimit - occupiedSlots);

        if (clampedDesired == sourceGrid.Count)
        {
            var capacityWhenEmptied = existingTargetSpace + (long)(freeSlots + 1) * stackCap;
            if (clampedDesired <= capacityWhenEmptied)
                return clampedDesired;
        }

        var partialCapacity = existingTargetSpace + (long)freeSlots * stackCap;
        return (int)Math.Min(clampedDesired, partialCapacity);
    }

    private static int ComputeMaxConvertibleInBag(
        PlayerItemBagData bag,
        string sourceItemId,
        string targetItemId,
        int desired,
        int targetMaxStack)
    {
        if (desired <= 0)
            return 0;

        var stackCap = Math.Max(1, targetMaxStack);
        var sourceCounts = new List<int>();
        var occupiedSlots = 0;
        var existingTargetSpace = 0;

        foreach (var grid in bag.BagGrids.Values.OrderBy(g => g.GridIndex))
        {
            if (grid.Count <= 0)
                continue;
            occupiedSlots++;
            if (string.Equals(grid.Id, sourceItemId, StringComparison.Ordinal))
                sourceCounts.Add(grid.Count);
            if (string.Equals(grid.Id, targetItemId, StringComparison.Ordinal))
                existingTargetSpace += Math.Max(0, stackCap - grid.Count);
        }

        var freeSlots = Math.Max(0, DefaultBagGridLimit - occupiedSlots);
        sourceCounts.Sort();

        int FreedSlotsFor(int count)
        {
            var rem = count;
            var freed = 0;
            foreach (var c in sourceCounts)
            {
                if (rem <= 0) break;
                if (rem >= c)
                {
                    rem -= c;
                    freed++;
                }
                else
                {
                    break;
                }
            }
            return freed;
        }

        for (var k = desired; k >= 1; k--)
        {
            var totalCapacity = existingTargetSpace + (long)(freeSlots + FreedSlotsFor(k)) * stackCap;
            if (k <= totalCapacity)
                return k;
        }

        return 0;
    }

    private static int ConsumeItemFromBag(
        PlayerItemBagData bag,
        string itemId,
        int count,
        HashSet<int> touchedIndices,
        HashSet<int> deletedIndices)
    {
        var remaining = count;
        var matchingIndices = bag.BagGrids
            .Where(kv => kv.Value.Count > 0 && string.Equals(kv.Value.Id, itemId, StringComparison.Ordinal))
            .OrderBy(kv => kv.Value.Count)
            .ThenBy(kv => kv.Key)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var idx in matchingIndices)
        {
            if (remaining <= 0)
                break;

            var grid = bag.BagGrids[idx];

            var take = Math.Min(grid.Count, remaining);
            grid.Count -= take;
            remaining -= take;

            if (grid.Count <= 0)
            {
                bag.BagGrids.Remove(idx);
                touchedIndices.Remove(idx);
                deletedIndices.Add(idx);
            }
            else
            {
                deletedIndices.Remove(idx);
                touchedIndices.Add(idx);
            }
        }

        return count - remaining;
    }

    private static int AddItemToBagRespectingStack(
        PlayerItemBagData bag,
        string itemId,
        int count,
        int maxStack,
        HashSet<int> touchedIndices,
        HashSet<int> deletedIndices)
    {
        var stackCap = Math.Max(1, maxStack);
        var remaining = count;

        foreach (var idx in bag.BagGrids.Keys.OrderBy(k => k).ToList())
        {
            if (remaining <= 0)
                break;

            var grid = bag.BagGrids[idx];
            if (grid.Count <= 0 || !string.Equals(grid.Id, itemId, StringComparison.Ordinal))
                continue;

            var space = Math.Max(0, stackCap - grid.Count);
            if (space <= 0)
                continue;

            var add = Math.Min(space, remaining);
            grid.Count += add;
            remaining -= add;
            deletedIndices.Remove(idx);
            touchedIndices.Add(idx);
        }

        for (var idx = 0; idx < DefaultBagGridLimit && remaining > 0; idx++)
        {
            if (bag.BagGrids.TryGetValue(idx, out var slot) && slot.Count > 0)
                continue;

            var add = Math.Min(stackCap, remaining);
            bag.BagGrids[idx] = new BagGridRecord
            {
                GridIndex = idx,
                Id = itemId,
                Count = add
            };
            remaining -= add;
            deletedIndices.Remove(idx);
            touchedIndices.Add(idx);
        }

        return count - remaining;
    }

    private static ValueTask SendBagGridDeltaAsync(
        PlayerSessionContext ctx,
        string chapterId,
        HashSet<int> touchedIndices,
        HashSet<int> deletedIndices,
        CancellationToken ct)
    {
        var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
        foreach (var idx in touchedIndices.OrderBy(i => i))
        {
            if (ctx.Player.ItemBag.BagGrids.TryGetValue(idx, out var g) && g.Count > 0)
            {
                bagMod.Grids.Add(new SCD_ITEM_GRID
                {
                    GridIndex = g.GridIndex,
                    Id = g.Id,
                    Count = g.Count
                });
            }
        }

        foreach (var idx in deletedIndices.OrderBy(i => i))
        {
            if (!ctx.Player.ItemBag.BagGrids.ContainsKey(idx))
                bagMod.DelList.Add(idx);
        }

        return ctx.SendAsync(new SC_ITEM_BAG_SCOPE_MODIFY
        {
            ScopeName = 1,
            CurrentChapterId = chapterId,
            Bag = bagMod
        }, ct);
    }

    private static BagGridRecord? TryAddToBagGrid(
        PlayerItemBagData bag,
        string itemId,
        int count,
        int preferredGridIndex)
    {
        if (preferredGridIndex >= 0 && preferredGridIndex < DefaultBagGridLimit)
        {
            if (!bag.BagGrids.TryGetValue(preferredGridIndex, out var pref) || pref.Count <= 0)
            {
                var created = new BagGridRecord
                {
                    GridIndex = preferredGridIndex,
                    Id = itemId,
                    Count = count
                };
                bag.BagGrids[preferredGridIndex] = created;
                return created;
            }

            if (string.Equals(pref.Id, itemId, StringComparison.Ordinal))
            {
                pref.Count += count;
                return pref;
            }
        }

        // Stack onto an existing grid with the same item ID
        foreach (var existing in bag.BagGrids.Values.OrderBy(g => g.GridIndex))
        {
            if (existing.Count > 0 && string.Equals(existing.Id, itemId, StringComparison.Ordinal))
            {
                existing.Count += count;
                return existing;
            }
        }

        // Allocate first free grid index
        for (var idx = 0; idx < DefaultBagGridLimit; idx++)
        {
            if (!bag.BagGrids.TryGetValue(idx, out var slot) || slot.Count <= 0)
            {
                var created = new BagGridRecord
                {
                    GridIndex = idx,
                    Id = itemId,
                    Count = count
                };
                bag.BagGrids[idx] = created;
                return created;
            }
        }

        return null;
    }

    private static Dictionary<string, long> AggregateItemCounts(List<ItemCountEntry>? entries, int multiplier)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        if (entries is null) return result;
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || entry.Count <= 0) continue;
            result[entry.Id] = result.GetValueOrDefault(entry.Id) + (long)entry.Count * multiplier;
        }
        return result;
    }

    private static Dictionary<string, int> AggregateMachineIngredients(List<FactoryMachineCraftGroup>? groups)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (groups is null) return result;
        foreach (var grp in groups)
        {
            if (grp.Group is null) continue;
            foreach (var entry in grp.Group)
            {
                if (string.IsNullOrWhiteSpace(entry.Id) || entry.Count <= 0) continue;
                result[entry.Id] = result.GetValueOrDefault(entry.Id) + entry.Count;
            }
        }
        return result;
    }

    private static bool IsSpecialInventoryReward(string itemId, AssetManager assets) =>
        itemId is "item_adventure_exp" or "item_player_exp" ||
        InventoryService.IsWalletCurrency(itemId, assets) ||
        assets.Weapons.ContainsKey(itemId) ||
        (assets.Characters.ContainsKey(itemId) && assets.CharSkillMap.ContainsKey(itemId));

    private static ValueTask SendQuickbarModifyAsync(
        PlayerSessionContext ctx,
        string chapterId,
        int quickbarType,
        List<string> items,
        CancellationToken ct)
    {
        var qb = new SCD_FACTORY_SYNC_QUICKBAR { Type = quickbarType };
        qb.List.AddRange(items);

        var msg = new SC_FACTORY_MODIFY_QUICKBAR
        {
            ScopeName = 1,
            ChapterId = chapterId
        };
        msg.Quickbars.Add(qb);
        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SendPowerHsAsync(
        PlayerSessionContext ctx,
        FactoryChapterState chapter,
        CancellationToken ct)
    {
        var (powerGen, powerCost, isStopped) = LoginSyncService.ComputeChapterPower(chapter);
        return ctx.SendAsync(new SC_FACTORY_HS
        {
            Tms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ChapterId = chapter.ChapterId,
            Blackboard = new SCD_FACTORY_HS_BB
            {
                Power = new SCD_FACTORY_HS_BB_POWER
                {
                    PowerGenLastSec = powerGen,
                    PowerCostSum = powerCost,
                    PowerSaveMax = PowerSaveMax,
                    PowerSaveCurrent = chapter.PowerSaveCurrent,
                    IsStopByPower = isStopped,
                    BackupLastStartTs = chapter.BackupLastStartTs
                }
            }
        }, ct);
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
