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
    public const long CraftProgressMultiplier = 1000L;
    public const uint ComponentIdStride = 24;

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
    private const uint UdPipePreferredOffset = 6;

    private const string DefaultLiquidWaterId = "item_liquid_water";
    private const string EmptyCopperJarId = "item_copper_jar";
    private const string DefaultGasItemId = "item_gas_copper";

    // Authentic 1.7.2 FCNodeType / FCComponentType / FCComponentPos constants from global-metadata.dat
    private const int NodeTypeBus = 2;
    private const int NodeTypeCollector = 4;
    private const int NodeTypeProducer = 5;
    private const int NodeTypeBoxConveyor = 6;
    private const int NodeTypeBoxRouterM1 = 7;
    private const int NodeTypeBusUnloader = 8;
    private const int NodeTypeBusLoader = 9;
    private const int NodeTypeBurnPower = 10;
    private const int NodeTypePowerPole = 11;
    private const int NodeTypeDepositBox = 13;
    private const int NodeTypeHealTower = 14;
    private const int NodeTypeTravelPole = 15;
    private const int NodeTypeBoxBridge = 16;
    private const int NodeTypeBattle = 21;
    private const int NodeTypePowerDiffuser = 23;
    private const int NodeTypeFluidConveyor = 24;
    private const int NodeTypeFluidRouterM1 = 26;
    private const int NodeTypeFluidBridge = 27;
    private const int NodeTypeFluidContainer = 28;
    private const int NodeTypeVirtualFluidContainer = 29;
    private const int NodeTypeFluidPumpIn = 30;
    private const int NodeTypeFluidPumpOut = 31;
    private const int NodeTypeFluidReaction = 32;
    private const int NodeTypeFluidConsume = 33;
    private const int NodeTypeFluidSpray = 34;
    private const int NodeTypeWaterCollector = 36;
    private const int NodeTypeBoxValve = 37;
    private const int NodeTypeFluidValve = 38;
    private const int NodeTypeBusStart = 39;
    private const int NodeTypeBusFree = 40;
    private const int NodeTypeSign = 42;
    private const int NodeTypeUdPipeLoader = 43;
    private const int NodeTypeUdPipeUnloader = 44;
    private const int NodeTypeSewageTreatImport = 45;
    private const int NodeTypeSewageTreatExport = 46;
    private const int NodeTypeProducerWithEnv = 47;
    private const int NodeTypeProducerWithActivator = 48;
    private const int NodeTypeEnvGenWithActivator = 49;
    private const int NodeTypeGasCollector = 50;
    private const int NodeTypeWonderSupplyPort = 53;
    private const int NodeTypeFormationStake = 54;

    private const int ComTypeBus = 3;
    private const int ComTypeCache = 5;
    private const int ComTypeSelector = 6;
    private const int ComTypeCollector = 7;
    private const int ComTypeProducer = 8;
    private const int ComTypeFormulaMan = 9;
    private const int ComTypeBoxConveyor = 10;
    private const int ComTypeBoxRouterM1 = 11;
    private const int ComTypeBusUnloader = 13;
    private const int ComTypeBusLoader = 14;
    private const int ComTypePowerPole = 17;
    private const int ComTypeGridBox = 19;
    private const int ComTypeCacheTransport = 21;
    private const int ComTypeTravelPole = 23;
    private const int ComTypeBoxBridge = 24;
    private const int ComTypeBattle = 26;
    private const int ComTypeFluidConveyor = 29;
    private const int ComTypeFluidBridge = 30;
    private const int ComTypeFluidRouterM1 = 31;
    private const int ComTypeFluidContainer = 32;
    private const int ComTypeFluidPumpIn = 33;
    private const int ComTypeFluidPumpOut = 34;
    private const int ComTypeFluidReaction = 35;
    private const int ComTypeFluidConsume = 36;
    private const int ComTypeFluidSpray = 37;
    private const int ComTypeBatteryBurn = 38;
    private const int ComTypeWaterCollector = 39;
    private const int ComTypeBoxValve = 41;
    private const int ComTypeFluidValve = 42;
    private const int ComTypeSocial = 43;
    private const int ComTypeBusStart = 44;
    private const int ComTypeBusFree = 45;
    private const int ComTypeSign = 46;
    private const int ComTypeFluidUdPipe = 47;
    private const int ComTypeSewageTreatProduct = 50;
    private const int ComTypeActivatorCost = 51;
    private const int ComTypeEnvGenerator = 52;
    private const int ComTypeEnvReceiver = 53;
    private const int ComTypeGasCollector = 54;
    private const int ComTypeWonderSupply = 55;
    private const int ComTypeFormationStake = 56;

    private const int ComPosBus = 12;
    private const int ComPosCache = 14;
    private const int ComPosSelector = 15;
    private const int ComPosCollector = 16;
    private const int ComPosProducer = 17;
    private const int ComPosFormulaMan = 18;
    private const int ComPosBoxConveyor = 19;
    private const int ComPosBoxRouter = 20;
    private const int ComPosPowerPole = 22;
    private const int ComPosCacheTransport = 26;
    private const int ComPosTravelPole = 28;
    private const int ComPosBusUnloader = 31;
    private const int ComPosBusLoader = 32;
    private const int ComPosFluidContainer = 34;
    private const int ComPosFluidPumpIn = 35;
    private const int ComPosFluidPumpOut = 36;
    private const int ComPosFluidReaction = 37;
    private const int ComPosFluidConsume = 38;
    private const int ComPosFluidSpray = 39;
    private const int ComPosBatteryBurn = 40;
    private const int ComPosCacheIn1 = 41;
    private const int ComPosCacheFluidIn1 = 46;
    private const int ComPosCacheOut1 = 51;
    private const int ComPosCacheFluidOut1 = 56;
    private const int ComPosBoxBridge1 = 71;
    private const int ComPosGridBox1 = 81;
    private const int ComPosFluidBridge1 = 91;
    private const int ComPosFluidConveyor = 96;
    private const int ComPosFluidRouter = 97;
    private const int ComPosFluidUdPipe = 98;
    private const int ComPosBattle1 = 101;
    private const int ComPosWaterCollector = 106;
    private const int ComPosGasCollector = 107;
    private const int ComPosBusStart = 122;
    private const int ComPosBusFree = 123;
    private const int ComPosSewageTreatProduct = 126;
    private const int ComPosActivatorCost = 127;
    private const int ComPosEnvGenerator = 128;
    private const int ComPosEnvReceiver = 129;
    private const int ComPosBoxValve1 = 131;
    private const int ComPosFluidValve1 = 141;
    private const int ComPosSocial = 150;
    private const int ComPosSign = 151;
    private const int ComPosWonderSupply = 152;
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
    private readonly SceneService? _sceneService;

    public FactoryHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        ILogger<FactoryHandlers> logger,
        SceneService? sceneService = null)
    {
        _inventory = inventory;
        _trainers = trainers;
        _logger = logger;
        _sceneService = sceneService;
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
        var spawnedInteractiveNodes = new List<FactoryNodeRecord>();
        var movedInteractiveNodes = new List<(FactoryNodeRecord Node, int PrevSceneId, ulong PrevObjectId)>();
        var removedInteractives = new List<(ulong ObjectId, int SceneId)>();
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
                node.InteractiveParam = FactoryAdvancedHandlers.CaptureInteractiveParam(p.InteractiveParam);
                if (EnsureNodeInteractiveIdentityForOp(ctx, chapterId, node, p.MapId))
                    spawnedInteractiveNodes.Add(node);

                chapter.Nodes.Add(node);
                AutoConnectPowerPoleNode(chapter, ctx.Assets, node, wireChangesByMap);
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

                var sanitizedPts = p.Points.Count > 0
                    ? FactoryAdvancedHandlers.SanitizeConveyorPointArrays(p.Points.Select(pt => new[] { pt.X, pt.Y, pt.Z }))
                    : [];
                var startPos = sanitizedPts.Count > 0
                    ? new SCD_VEC3_INT { X = sanitizedPts[0][0], Y = sanitizedPts[0][1], Z = sanitizedPts[0][2] }
                    : (p.Points.Count > 0 ? p.Points[0] : null);
                var dir = p.DirectionIn ?? p.DirectionOut;
                var node = CreateNode(
                    chapter,
                    ctx.Assets,
                    p.TemplateId,
                    p.MapId,
                    startPos,
                    dir,
                    producerMode: null);
                if (sanitizedPts.Count > 0)
                    node.ConveyorPoints = sanitizedPts;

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
                node.InteractiveParam = FactoryAdvancedHandlers.CaptureInteractiveParam(p.InteractiveParam);
                if (EnsureNodeInteractiveIdentityForOp(ctx, chapterId, node, p.MapId))
                    spawnedInteractiveNodes.Add(node);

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
                    node.InteractiveParam = FactoryAdvancedHandlers.CaptureInteractiveParam(item.InteractiveParam);
                    if (EnsureNodeInteractiveIdentityForOp(ctx, chapterId, node, bp.MapId))
                        spawnedInteractiveNodes.Add(node);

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

                foreach (var placedNode in placedByBpIndex)
                {
                    if (placedNode is not null)
                        AutoConnectPowerPoleNode(chapter, ctx.Assets, placedNode, wireChangesByMap);
                }

                foreach (var conv in bp.ConveyorNodes)
                {
                    if (string.IsNullOrWhiteSpace(conv.TemplateId)) continue;
                    var sanitizedPts = conv.Points.Count > 0
                        ? FactoryAdvancedHandlers.SanitizeConveyorPointArrays(conv.Points.Select(pt => new[] { pt.X, pt.Y, pt.Z }))
                        : [];
                    var startPos = sanitizedPts.Count > 0
                        ? new SCD_VEC3_INT { X = sanitizedPts[0][0], Y = sanitizedPts[0][1], Z = sanitizedPts[0][2] }
                        : (conv.Points.Count > 0 ? conv.Points[0] : null);
                    var dir = conv.DirectionIn ?? conv.DirectionOut;
                    var node = CreateNode(
                        chapter,
                        ctx.Assets,
                        conv.TemplateId,
                        bp.MapId,
                        startPos,
                        dir,
                        producerMode: null);
                    if (sanitizedPts.Count > 0)
                        node.ConveyorPoints = sanitizedPts;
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
                        ctx, chapter, chapterId, d.NodeId, d.ItemBackToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives);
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
                        removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives))
                    {
                        anyRemoved = true;
                    }
                }

                foreach (var conv in b.DismantleConveyors)
                {
                    if (await DismantleConveyorNodeAsync(
                        ctx, chapter, chapterId, conv.NodeId, conv.IndexList, conv.ItemBackToDepot || b.ItemBackToDepot,
                        removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives))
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
                    ctx, chapter, chapterId, d.NodeId, d.IndexList, d.ItemBackToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives);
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
                else if (IsPresetBusNode(node, ctx.Assets))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Preset bus node {m.NodeId} ({node.TemplateId}) cannot be moved.";
                }
                else
                {
                    var prevSceneId = node.InteractiveSceneId;
                    var prevObjId = node.InteractiveObjectId;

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

                    ApplyMovedInteractiveParam(
                        node,
                        m.InteractiveParam,
                        positionChanged: m.Position is not null,
                        directionChanged: m.Direction is not null);
                    if (EnsureNodeInteractiveIdentityForOp(ctx, chapterId, node, explicitMapId: 0))
                        movedInteractiveNodes.Add((node, prevSceneId, prevObjId));

                    if (IsMinerOrGasCollector(node))
                    {
                        UpdateMinerVeinBinding(chapter, ctx.Assets, node);
                    }

                    if (!string.IsNullOrEmpty(m.ToProducerMode))
                    {
                        ApplyProducerMode(node, ctx.Assets, m.ToProducerMode);
                    }

                    if (!HasAnyWireOnNode(chapter, node) &&
                        AutoConnectPowerPoleNode(chapter, ctx.Assets, node, wireChangesByMap) > 0)
                    {
                        powerChanged = true;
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

                SyncNodeSlotCaches(node, ctx.Assets);
                var targetPos = ResolveTargetSlotPosForPut(node, m.ComponentId, m.ItemId, ctx.Assets);
                var moveCount = ComputeDepotMoveCount(ctx.Assets, m.ItemId, available, m.Mode);
                if (useFactoryDepot)
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, m.ItemId, -moveCount, ct);
                else
                    await _inventory.AddStackableItemAsync(ctx.Player, ctx, m.ItemId, -moveCount, ct: ct);

                AddToNodeCache(node, m.ItemId, moveCount, targetPos, ctx.Assets);
                if (node.NodeType == NodeTypeBurnPower && CreditBatteryBurnEnergy(node, m.ItemId, moveCount))
                    powerChanged = true;
                modifiedNodes.Add(node);
                stateMutated = true;

                ret.MoveItemDepotToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_DEPOT_TO_CACHE
                {
                    ToComponentId = ResolveSlotComponentId(node, targetPos, ctx.Assets),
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

                SyncNodeSlotCaches(node, ctx.Assets);
                var sourcePos = TryResolveExactSlotPosFromComId(node, m.ComponentId, ctx.Assets);
                var movedAny = false;
                if (!string.IsNullOrWhiteSpace(m.ItemId))
                {
                    var count = GetAvailableCountFromSlotOrNode(node, m.ItemId, sourcePos, out var resolvedPos);
                    if (count > 0)
                    {
                        var moveCount = (!m.All && m.Mode == ITEM_MOVE_MODE.HalfGrid)
                            ? Math.Max(1, count / 2)
                            : count;
                        RemoveFromNodeCache(node, m.ItemId, moveCount, resolvedPos);
                        await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, m.ItemId, moveCount, ct);
                        movedAny = true;
                    }
                    else
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Item '{m.ItemId}' not found in node cache.";
                    }
                }
                else
                {
                    var snapshot = GetSlotOrNodeItemsSnapshot(node, sourcePos);
                    foreach (var (itemId, count, itemSlotPos) in snapshot)
                    {
                        if (count <= 0) continue;
                        RemoveFromNodeCache(node, itemId, count, itemSlotPos);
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

                SyncNodeSlotCaches(node, ctx.Assets);
                var moveCount = m.Mode == ITEM_MOVE_MODE.HalfGrid
                    ? Math.Max(1, grid.Count / 2)
                    : grid.Count;
                var itemId = grid.Id;
                var targetPos = ResolveTargetSlotPosForPut(node, m.ComponentId, itemId, ctx.Assets);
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

                AddToNodeCache(node, itemId, moveCount, targetPos, ctx.Assets);
                if (node.NodeType == NodeTypeBurnPower && CreditBatteryBurnEnergy(node, itemId, moveCount))
                    powerChanged = true;
                modifiedNodes.Add(node);
                stateMutated = true;

                ret.MoveItemBagToCache = new SCD_FACTORY_OP_RET_MOVE_ITEM_BAG_TO_CACHE
                {
                    ToComponentId = ResolveSlotComponentId(node, targetPos, ctx.Assets),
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

                SyncNodeSlotCaches(node, ctx.Assets);
                var sourcePos = TryResolveExactSlotPosFromComId(node, m.ComponentId, ctx.Assets);
                var itemsToMove = new List<(string ItemId, int Count, int? SlotPos)>();
                if (!string.IsNullOrWhiteSpace(m.ItemId))
                {
                    var count = GetAvailableCountFromSlotOrNode(node, m.ItemId, sourcePos, out var resolvedPos);
                    if (count > 0)
                    {
                        var moveCount = (!m.All && m.Mode == ITEM_MOVE_MODE.HalfGrid)
                            ? Math.Max(1, count / 2)
                            : count;
                        itemsToMove.Add((m.ItemId, moveCount, resolvedPos));
                    }
                    else
                    {
                        ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                        ret.ErrMessage = $"Item '{m.ItemId}' not found in node cache.";
                    }
                }
                else
                {
                    var snapshot = GetSlotOrNodeItemsSnapshot(node, sourcePos);
                    if (m.All)
                    {
                        foreach (var (id, count, itemSlotPos) in snapshot)
                            itemsToMove.Add((id, count, itemSlotPos));
                    }
                    else if (snapshot.Count > 0)
                    {
                        var idx = m.CacheGridIndex >= 0 && m.CacheGridIndex < snapshot.Count ? m.CacheGridIndex : 0;
                        var (id, count, itemSlotPos) = snapshot[idx];
                        var moveCount = m.Mode == ITEM_MOVE_MODE.HalfGrid ? Math.Max(1, count / 2) : count;
                        itemsToMove.Add((id, moveCount, itemSlotPos));
                    }
                }

                if (itemsToMove.Count > 0)
                {
                    var bagMod = new SCD_ITEM_BAG_MODIFY { GridLimit = DefaultBagGridLimit };
                    var touchedIndices = new HashSet<int>();
                    var preferredIndex = m.GridIndex;

                    foreach (var (itemId, count, itemSlotPos) in itemsToMove)
                    {
                        var targetGrid = TryAddToBagGrid(ctx.Player.ItemBag, itemId, count, preferredIndex);
                        preferredIndex = -1; // Only apply preferred grid index to the first item
                        if (targetGrid is not null)
                        {
                            RemoveFromNodeCache(node, itemId, count, itemSlotPos);
                            touchedIndices.Add(targetGrid.GridIndex);
                        }
                        else
                        {
                            // Bag full: overflow safely to factory depot rather than losing items
                            RemoveFromNodeCache(node, itemId, count, itemSlotPos);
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
                if (fromNode is not null)
                    SyncNodeSlotCaches(fromNode, ctx.Assets);
                if (toNode is not null && !ReferenceEquals(fromNode, toNode))
                    SyncNodeSlotCaches(toNode, ctx.Assets);

                var fromSourcePos = fromNode is not null
                    ? TryResolveExactSlotPosFromComId(fromNode, m.FromComponentId, ctx.Assets)
                    : null;
                var count = (fromNode is not null && !string.IsNullOrWhiteSpace(m.ItemId))
                    ? GetAvailableCountFromSlotOrNode(fromNode, m.ItemId, fromSourcePos, out fromSourcePos)
                    : 0;

                if (fromNode is null || toNode is null || string.IsNullOrWhiteSpace(m.ItemId) || count <= 0)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Source or destination cache invalid.";
                }
                else
                {
                    var toTargetPos = ResolveTargetSlotPosForPut(toNode, m.ToComponentId, m.ItemId, ctx.Assets);
                    RemoveFromNodeCache(fromNode, m.ItemId, count, fromSourcePos);
                    AddToNodeCache(toNode, m.ItemId, count, toTargetPos, ctx.Assets);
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

                SyncNodeSlotCaches(node, ctx.Assets);
                var touchedIndices = new HashSet<int>();
                var deletedIndices = new HashSet<int>();
                if (TryResolveFullBottleInfo(grid.Id, out var emptyBottleId, out var liquidId, out var capacity))
                {
                    var targetFluidPos = ResolveTargetFluidSlotPosForPourIn(node, f.ComponentId, liquidId, ctx.Assets);
                    var existingLiquid = FindSlotOrNodeLiquidItemId(node, targetFluidPos);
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
                        AddToNodeCache(node, liquidId, qty * capacity, targetFluidPos, ctx.Assets);
                        modifiedNodes.Add(node);
                        stateMutated = true;
                    }
                }
                else if (EmptyBottleSpecs.ContainsKey(grid.Id))
                {
                    var sourceFluidPos = ResolveSourceFluidSlotPosForScoopOut(node, f.ComponentId, ctx.Assets);
                    var (heldLiquid, availLiquid) = GetSlotOrNodeLiquid(node, sourceFluidPos);
                    if (string.IsNullOrEmpty(heldLiquid) ||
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
                            RemoveFromNodeCache(node, heldLiquid, fillable * cap, sourceFluidPos);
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
                                RemoveFromNodeCache(node, heldLiquid, added * cap, sourceFluidPos);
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
                                RemoveFromNodeCache(node, heldLiquid, added * cap, sourceFluidPos);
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

                SyncNodeSlotCaches(node, ctx.Assets);
                if (TryResolveFullBottleInfo(f.ItemId, out var emptyId, out var liquidId, out var cap))
                {
                    var targetFluidPos = ResolveTargetFluidSlotPosForPourIn(node, f.ComponentId, liquidId, ctx.Assets);
                    var existingLiquid = FindSlotOrNodeLiquidItemId(node, targetFluidPos);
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
                        AddToNodeCache(node, liquidId, qty * cap, targetFluidPos, ctx.Assets);
                        modifiedNodes.Add(node);
                        stateMutated = true;
                    }
                }
                else if (EmptyBottleSpecs.ContainsKey(f.ItemId))
                {
                    var sourceFluidPos = ResolveSourceFluidSlotPosForScoopOut(node, f.ComponentId, ctx.Assets);
                    var (heldLiquid, availLiquid) = GetSlotOrNodeLiquid(node, sourceFluidPos);
                    if (string.IsNullOrEmpty(heldLiquid) ||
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
                            RemoveFromNodeCache(node, heldLiquid, qty * fillCap, sourceFluidPos);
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

                SyncNodeSlotCaches(node, ctx.Assets);
                var snapshot = GetAllCacheOutSolidSnapshot(node);

                var touchedBag = new HashSet<int>();
                var deletedBag = new HashSet<int>();
                var depotOverflowIds = new HashSet<string>(StringComparer.Ordinal);

                foreach (var (itemId, count, itemSlotPos) in snapshot)
                {
                    RemoveFromNodeCache(node, itemId, count, itemSlotPos);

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
                if (allNodesToTransform.Any(n => IsPresetBusNode(n, ctx.Assets)))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "Preset bus structures cannot be moved.";
                    ret.BatchMove = new SCD_FACTORY_OP_RET_BATCH_MOVE();
                    break;
                }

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

                var moveParamByNodeId = new Dictionary<uint, CSD_FACTORY_INTERACTIVE_PARAM>();
                foreach (var mn in bm.MoveNodes)
                {
                    if (mn.InteractiveParam is not null)
                        moveParamByNodeId[mn.NodeId] = mn.InteractiveParam;
                }
                var liveTargetSet = targets.ToHashSet();

                foreach (var (node, nx, ny, nz, ndx, ndy, ndz, newPoints) in computed)
                {
                    var prevSceneId = node.InteractiveSceneId;
                    var prevObjId = node.InteractiveObjectId;

                    node.PosX = nx;
                    node.PosY = ny;
                    node.PosZ = nz;
                    node.DirX = ndx;
                    node.DirY = ndy;
                    node.DirZ = ndz;
                    if (node.DirX == 0 && node.DirY == 0 && node.DirZ == 0)
                        node.DirZ = 1;
                    if (newPoints is not null)
                        node.ConveyorPoints = FactoryAdvancedHandlers.SanitizeConveyorPointArrays(newPoints);
                    if (IsMinerOrGasCollector(node))
                        UpdateMinerVeinBinding(chapter, ctx.Assets, node);

                    moveParamByNodeId.TryGetValue(node.NodeId, out var bmParam);
                    ApplyMovedInteractiveParam(node, bmParam, positionChanged: true, directionChanged: true);
                    if (liveTargetSet.Contains(node) && EnsureNodeInteractiveIdentityForOp(ctx, chapterId, node, explicitMapId: 0))
                        movedInteractiveNodes.Add((node, prevSceneId, prevObjId));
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
                        if (EnsureNodeInteractiveIdentityForOp(ctx, chapterId, pNode, pNode.MapId))
                            spawnedInteractiveNodes.Add(pNode);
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
                    modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(n, !isStopped, ctx.Assets, chapter, ctx.Player.Factory));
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
                modPending.PendingData = BuildPendingBatchProto(batch, !isStopped, ctx.Assets, chapter, ctx.Player.Factory);
            await ctx.SendAsync(modPending, ct);
        }

        if (powerChanged)
            await SendPowerHsAsync(ctx, chapter, ct);

        if (spawnedInteractiveNodes.Count > 0 || movedInteractiveNodes.Count > 0 || removedInteractives.Count > 0)
        {
            await SyncFactoryWrapperInteractivesForOpAsync(
                ctx,
                chapterId,
                removedNodeIds,
                spawnedInteractiveNodes,
                movedInteractiveNodes,
                removedInteractives,
                ct);
        }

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
                                RemoveFromNodeCache(node, consumeItem.Id, consumeItem.Count, node.NodeType == NodeTypeWaterCollector ? ComPosCacheFluidIn1 : null);

                            var add = Math.Min(produceRate, space);
                            AddToNodeCache(node, miningItemId, add, ComPosCacheOut1, assets);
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
                    modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(n, !stoppedNow, assets, chapter, player.Factory));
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
        {
            node.FormulaId = mode;
            return;
        }

        if (string.IsNullOrEmpty(mode))
        {
            node.FormulaId = "";
            return;
        }

        if (!string.IsNullOrEmpty(node.FormulaId) &&
            assets.Extracted.FactoryMachineCrafts.TryGetValue(node.FormulaId, out var curFormula) &&
            !string.IsNullOrWhiteSpace(node.TemplateId) &&
            assets.Extracted.FactoryMachineCrafters.TryGetValue(node.TemplateId, out var crafter) &&
            crafter.ModeMap is { Count: > 0 })
        {
            var matchedMode = crafter.ModeMap.FirstOrDefault(m =>
                string.Equals(m.ModeName, mode, StringComparison.Ordinal) ||
                string.Equals(m.GroupName, mode, StringComparison.Ordinal));
            if (matchedMode is not null &&
                !string.Equals(matchedMode.GroupName, curFormula.FormulaGroupId, StringComparison.Ordinal))
            {
                node.FormulaId = "";
            }
        }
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
        CancellationToken ct,
        List<(ulong ObjectId, int SceneId)>? removedInteractives = null)
    {
        var node = FindNodeById(chapter, nodeId);
        if (node is null)
            return false;

        if (indexList is not { Count: > 0 } || node.ConveyorPoints is not { Count: > 0 })
        {
            return await DismantleSingleNodeAsync(
                ctx, chapter, chapterId, nodeId, returnCacheToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives);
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
                ctx, chapter, chapterId, nodeId, returnCacheToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives);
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
                ctx, chapter, chapterId, nodeId, returnCacheToDepot, removedNodeIds, modifiedNodes, wireChangesByMap, ct, removedInteractives);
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
        CancellationToken ct,
        List<(ulong ObjectId, int SceneId)>? removedInteractives = null)
    {
        var node = FindNodeById(chapter, nodeId);
        if (node is null || !CanDismantleNode(node, ctx.Assets))
            return false;

        SyncNodeSlotCaches(node, ctx.Assets);
        var toReturn = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (itemId, count) in node.CacheItems)
        {
            if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                toReturn[itemId] = (int)Math.Min(int.MaxValue, (long)toReturn.GetValueOrDefault(itemId) + count);
        }
        node.CacheItems.Clear();
        node.SlotCaches?.Clear();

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

        // Remove wires attached to this node's components (capped at next node's PrimaryComponentId for legacy stride-10 compatibility)
        var minCom = (ulong)node.PrimaryComponentId;
        var maxComExclusive = GetEffectiveComponentEndExclusive(chapter, node);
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

        if (node.InteractiveObjectId != 0)
        {
            var removedSceneId = node.InteractiveSceneId > 0
                ? node.InteractiveSceneId
                : ctx.Assets.ResolveSceneNumIdForFactoryNode(
                    chapterId,
                    node.MapId,
                    node.PosX,
                    node.PosY,
                    node.PosZ,
                    node.InstKey,
                    ctx.Player.Scene.LevelId);
            removedInteractives?.Add((node.InteractiveObjectId, removedSceneId));
            ctx.Player.WorldPois?.InteractiveClientMetas?.Remove(node.InteractiveObjectId);
            if (removedSceneId > 0)
                ctx.Player.WorldPois?.InteractiveMetas?.Remove($"{removedSceneId}:{node.InteractiveObjectId}");
        }

        chapter.Nodes.Remove(node);
        removedNodeIds.Add(node.NodeId);

        if (toReturn.Count > 0)
            await ReturnConservedItemsAsync(ctx, chapterId, toReturn, returnCacheToDepot, ct);

        return true;
    }

    private static bool EnsureNodeInteractiveIdentityForOp(
        PlayerSessionContext ctx,
        string chapterId,
        FactoryNodeRecord node,
        int explicitMapId)
    {
        if (!ctx.Assets.TryResolveFactoryInteractiveTemplate(node.TemplateId, out _))
            return false;

        var curLevelId = ctx.Player.Scene.LevelId;
        var chapterMapId = ctx.Assets.ResolveMapIdForChapter(chapterId);
        if (curLevelId > 0 &&
            (explicitMapId == 0 || explicitMapId == chapterMapId) &&
            string.Equals(ctx.Assets.ResolveDomainForLevel(curLevelId), chapterId, StringComparison.Ordinal))
        {
            node.InteractiveSceneId = curLevelId;
        }
        else if (explicitMapId > 0 && explicitMapId != chapterMapId)
        {
            node.InteractiveSceneId = ctx.Assets.ResolveSceneNumIdForFactoryNode(
                chapterId,
                explicitMapId,
                node.PosX,
                node.PosY,
                node.PosZ,
                node.InstKey,
                curLevelId);
        }

        _ = DefaultPlayerFactory.EnsureFactoryNodeInteractiveIdentity(
            ctx.Player.Factory,
            chapterId,
            node,
            ctx.Assets,
            activeSceneNumId: curLevelId);

        return AssetManager.IsValidBit62InteractiveObjectId(node.InteractiveObjectId);
    }

    private static void ApplyMovedInteractiveParam(
        FactoryNodeRecord node,
        CSD_FACTORY_INTERACTIVE_PARAM? newParam,
        bool positionChanged,
        bool directionChanged)
    {
        var captured = FactoryAdvancedHandlers.CaptureInteractiveParam(newParam);
        if (captured is not null)
        {
            if (captured.Properties is null && node.InteractiveParam?.Properties is { Count: > 0 } prevProps)
                captured.Properties = prevProps;
            if (captured.Position is null && !positionChanged && node.InteractiveParam?.Position is { Length: >= 3 } prevPos)
                captured.Position = prevPos;
            if (captured.Rotation is null && !directionChanged && node.InteractiveParam?.Rotation is { Length: >= 3 } prevRot)
                captured.Rotation = prevRot;
            node.InteractiveParam = captured;
        }
        else if (node.InteractiveParam is not null && (positionChanged || directionChanged))
        {
            if (positionChanged)
                node.InteractiveParam.Position = null;
            if (directionChanged)
                node.InteractiveParam.Rotation = null;
            if (node.InteractiveParam.Position is null &&
                node.InteractiveParam.Rotation is null &&
                node.InteractiveParam.Properties is not { Count: > 0 })
            {
                node.InteractiveParam = null;
            }
        }
    }

    private async Task SyncFactoryWrapperInteractivesForOpAsync(
        PlayerSessionContext ctx,
        string chapterId,
        List<uint> removedNodeIds,
        List<FactoryNodeRecord> spawnedNodes,
        List<(FactoryNodeRecord Node, int PrevSceneId, ulong PrevObjectId)> movedNodes,
        List<(ulong ObjectId, int SceneId)> removedInteractives,
        CancellationToken ct)
    {
        var curLevelId = ctx.Player.Scene.LevelId;
        if (curLevelId <= 0)
            return;

        var removedNodeSet = removedNodeIds.Count > 0 ? removedNodeIds.ToHashSet() : null;
        var leaveIds = new List<ulong>();
        var leaveIdSet = new HashSet<ulong>();

        foreach (var (objId, sceneId) in removedInteractives)
        {
            if (objId == 0)
                continue;
            var wasSpawnedHere = _sceneService?.IsInteractiveSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, curLevelId, objId) == true;
            if ((sceneId == curLevelId || wasSpawnedHere) && leaveIdSet.Add(objId))
                leaveIds.Add(objId);
        }

        foreach (var (movedNode, prevSceneId, prevObjId) in movedNodes)
        {
            if (removedNodeSet is not null && removedNodeSet.Contains(movedNode.NodeId))
                continue;
            var candidateLeaveId = prevObjId != 0 ? prevObjId : movedNode.InteractiveObjectId;
            if (candidateLeaveId == 0)
                continue;
            var wasSpawnedHere = _sceneService?.IsInteractiveSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, curLevelId, candidateLeaveId) == true;
            if ((prevSceneId == curLevelId || movedNode.InteractiveSceneId == curLevelId || wasSpawnedHere) &&
                leaveIdSet.Add(candidateLeaveId))
            {
                leaveIds.Add(candidateLeaveId);
            }
        }

        if (leaveIds.Count > 0)
        {
            var leaveMsg = new SC_OBJECT_LEAVE_VIEW();
            foreach (var objId in leaveIds)
            {
                leaveMsg.ObjList.Add(new LEAVE_OBJECT_INFO
                {
                    ObjType = SceneService.InteractiveObjType,
                    ObjId = objId
                });
            }
            await ctx.SendAsync(leaveMsg, ct);
            _sceneService?.UnmarkInteractivesSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, curLevelId, leaveIds);
        }

        var enterNodeIds = new HashSet<uint>();
        var enterList = new List<SCENE_INTERACTIVE>();
        var enterObjIds = new List<ulong>();

        void TryQueueEnter(FactoryNodeRecord node)
        {
            if (removedNodeSet is not null && removedNodeSet.Contains(node.NodeId))
                return;
            if (!enterNodeIds.Add(node.NodeId))
                return;

            var nodeSceneId = node.InteractiveSceneId > 0
                ? node.InteractiveSceneId
                : ctx.Assets.ResolveSceneNumIdForFactoryNode(
                    chapterId,
                    node.MapId,
                    node.PosX,
                    node.PosY,
                    node.PosZ,
                    node.InstKey,
                    curLevelId);
            if (nodeSceneId != curLevelId)
                return;

            var sceneInteractive = FactoryAdvancedHandlers.TryBuildFactoryWrapperSceneInteractive(
                ctx.Player,
                chapterId,
                node,
                ctx.Assets);
            if (sceneInteractive is null)
                return;

            sceneInteractive.CommonInfo.SceneNumId = curLevelId;
            enterList.Add(sceneInteractive);
            enterObjIds.Add(sceneInteractive.CommonInfo.Id);
        }

        foreach (var node in spawnedNodes)
            TryQueueEnter(node);
        foreach (var (node, _, _) in movedNodes)
            TryQueueEnter(node);

        if (enterList.Count > 0)
        {
            const int maxPerPacket = 128;
            for (var offset = 0; offset < enterList.Count; offset += maxPerPacket)
            {
                var container = new SCENE_OBJECT_DETAIL_CONTAINER();
                var end = Math.Min(enterList.Count, offset + maxPerPacket);
                for (var i = offset; i < end; i++)
                    container.InteractiveList.Add(enterList[i]);
                await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = container }, ct);
            }

            _sceneService?.MarkInteractivesSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, curLevelId, enterObjIds);
        }
    }

    private static bool CanDismantleNode(FactoryNodeRecord node, AssetManager assets)
    {
        if (IsHubNodeType(node.NodeType) || IsPresetBusNode(node, assets))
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

    private static uint GetComponentSpan(int nodeType) => ComponentIdStride;

    private static ulong GetEffectiveComponentEndExclusive(FactoryChapterState chapter, FactoryNodeRecord node)
    {
        var maxEnd = (ulong)node.PrimaryComponentId + GetComponentSpan(node.NodeType);
        foreach (var other in chapter.Nodes)
        {
            if (!ReferenceEquals(other, node) &&
                other.PrimaryComponentId > node.PrimaryComponentId &&
                other.PrimaryComponentId < maxEnd)
            {
                maxEnd = other.PrimaryComponentId;
            }
        }
        return maxEnd;
    }

    private static FactoryNodeRecord? FindNodeById(FactoryChapterState chapter, uint nodeId) =>
        chapter.Nodes.FirstOrDefault(n => n.NodeId == nodeId);

    private static FactoryNodeRecord? FindNodeByComponentId(FactoryChapterState chapter, uint comId)
    {
        foreach (var n in chapter.Nodes)
        {
            if (n.PrimaryComponentId <= 0 || comId < n.PrimaryComponentId)
                continue;

            var maxEnd = GetEffectiveComponentEndExclusive(chapter, n);
            if (comId < maxEnd)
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

    private static void AddToNodeCache(
        FactoryNodeRecord node,
        string itemId,
        int count,
        int? targetSlotPos = null,
        AssetManager? assets = null)
    {
        if (count <= 0 || string.IsNullOrWhiteSpace(itemId)) return;
        node.CacheItems[itemId] = (int)Math.Min(int.MaxValue, (long)node.CacheItems.GetValueOrDefault(itemId) + count);

        var resolvedPos = targetSlotPos ?? ResolveDefaultSlotPosForItem(node, itemId, assets);
        if (resolvedPos > 0)
        {
            node.SlotCaches ??= [];
            if (!node.SlotCaches.TryGetValue(resolvedPos, out var slotDict) || slotDict is null)
            {
                slotDict = new Dictionary<string, int>(StringComparer.Ordinal);
                node.SlotCaches[resolvedPos] = slotDict;
            }
            slotDict[itemId] = (int)Math.Min(int.MaxValue, (long)slotDict.GetValueOrDefault(itemId) + count);
        }
    }

    /// <summary>
    /// Attaches factory node components (core Collector / WaterCollector / GasCollector / Producer+FormulaMan+SlotCaches,
    /// GridBox, CacheTransport, Valve, TravelPole, Battle/HealTower, BatteryBurn, BoxConveyor, FluidConveyor,
    /// FluidContainer, FluidReaction, FluidUdPipe, Social, Sign, FormationStake, Section 4 logistical/fluid/bus/env
    /// components, and sanitized conveyor mesh points) onto <see cref="SCD_FAC_NODE"/> without duplicates.
    /// </summary>
    public static void AttachExtraNodeComponents(
        SCD_FAC_NODE nodeProto,
        FactoryNodeRecord node,
        AssetManager? assets = null,
        bool? inPower = null,
        PlayerFactoryData? factoryData = null)
    {
        SyncNodeSlotCaches(node, assets);
        var baseId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;
        var activeInPower = (inPower ?? (nodeProto.Power?.InPower ?? true)) && !node.IsDeactive;

        if (node.ConveyorPoints is { Count: > 0 } && nodeProto.Transform is not null)
        {
            var sanitizedPts = FactoryAdvancedHandlers.SanitizeConveyorPointArrays(node.ConveyorPoints);
            var mesh = new SCD_FAC_MESH { MeshType = 1 };
            foreach (var pt in sanitizedPts)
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

        void AddExactComponentIfMissing(int pos, int comType, uint exactComId, SCD_FAC_COM com)
        {
            if (nodeProto.ComponentPos.ContainsKey(pos))
                return;
            var comId = nodeProto.Components.Any(c => c.ComponentId == exactComId)
                ? AllocateExtraComponentId(nodeProto, node, exactComId >= baseId ? exactComId - baseId : 0u)
                : exactComId;
            com.ComponentId = comId;
            com.ComponentType = comType;
            nodeProto.ComponentPos[pos] = comId;
            nodeProto.Components.Add(com);
        }

        if (IsProducerMachineNode(node, assets))
        {
            AttachProducerNodeComponents(nodeProto, node, activeInPower, assets, factoryData);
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

        if (node.NodeType == NodeTypeCollector)
        {
            if (!nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Collector))
            {
                var collector = new SCD_FAC_COM_COLLECTOR();
                var miningId = LoginSyncService.ResolveAdvertisedMinerItemId(node, assets, isGasCollector: false);
                if (!string.IsNullOrWhiteSpace(miningId))
                    collector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });
                AddExactComponentIfMissing(ComPosCollector, ComTypeCollector, baseId, new SCD_FAC_COM { Collector = collector });
            }

            AddExactComponentIfMissing(
                ComPosCacheOut1,
                ComTypeCache,
                baseId + 1u,
                new SCD_FAC_COM { Cache = BuildSolidSlotCacheProto(node, ComPosCacheOut1, includeFallbackNonFluid: true) });
        }
        else if (node.NodeType == NodeTypeWaterCollector)
        {
            if (!nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.WaterCollector))
            {
                var waterCollector = new SCD_FAC_COM_WATER_COLLECTOR
                {
                    InProduce = activeInPower && GetNodeItemCount(node, DefaultLiquidWaterId) > 0
                };
                var miningId = LoginSyncService.ResolveAdvertisedMinerItemId(node, assets, isGasCollector: false);
                if (!string.IsNullOrWhiteSpace(miningId))
                    waterCollector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });
                AddExactComponentIfMissing(ComPosWaterCollector, ComTypeWaterCollector, baseId, new SCD_FAC_COM { WaterCollector = waterCollector });
            }

            AddExactComponentIfMissing(
                ComPosCacheFluidIn1,
                ComTypeFluidContainer,
                baseId + 1u,
                new SCD_FAC_COM { FluidContainer = BuildFluidSlotContainerProto(node, ComPosCacheFluidIn1, preferredFluidId: DefaultLiquidWaterId) });
            AddExactComponentIfMissing(
                ComPosCacheOut1,
                ComTypeCache,
                baseId + 2u,
                new SCD_FAC_COM { Cache = BuildSolidSlotCacheProto(node, ComPosCacheOut1, includeFallbackNonFluid: true) });
        }
        else if (node.NodeType == NodeTypeGasCollector)
        {
            if (!nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.GasCollector))
            {
                var gasCollector = new SCD_FAC_COM_GAS_COLLECTOR
                {
                    CurrentProgress = FormatGasCollectorProgress(0L)
                };
                var miningId = LoginSyncService.ResolveAdvertisedMinerItemId(node, assets, isGasCollector: true);
                if (!string.IsNullOrWhiteSpace(miningId))
                    gasCollector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });
                AddExactComponentIfMissing(ComPosGasCollector, ComTypeGasCollector, baseId, new SCD_FAC_COM { GasCollector = gasCollector });
            }

            AddExactComponentIfMissing(
                ComPosCacheOut1,
                ComTypeCache,
                baseId + 1u,
                new SCD_FAC_COM { Cache = BuildAllItemsSlotCacheProto(node, ComPosCacheOut1) });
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

        // Pos 34 FluidContainer is strictly for dedicated FluidContainer buildings (NodeType 28/29).
        if (node.NodeType is NodeTypeFluidContainer or NodeTypeVirtualFluidContainer &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidContainer))
        {
            AddExactComponentIfMissing(
                ComPosFluidContainer,
                ComTypeFluidContainer,
                baseId + 2u,
                new SCD_FAC_COM { FluidContainer = BuildFluidSlotContainerProto(node, ComPosFluidContainer) });
        }

        // UdPipeLoader (43) / UdPipeUnloader (44) mount their pipe input/output fluid container slot (46 / 56).
        if (node.NodeType == NodeTypeUdPipeLoader && !nodeProto.ComponentPos.ContainsKey(ComPosCacheFluidIn1))
        {
            AddExactComponentIfMissing(
                ComPosCacheFluidIn1,
                ComTypeFluidContainer,
                baseId + 2u,
                new SCD_FAC_COM { FluidContainer = BuildFluidSlotContainerProto(node, ComPosCacheFluidIn1) });
        }
        else if (node.NodeType == NodeTypeUdPipeUnloader && !nodeProto.ComponentPos.ContainsKey(ComPosCacheFluidOut1))
        {
            AddExactComponentIfMissing(
                ComPosCacheFluidOut1,
                ComTypeFluidContainer,
                baseId + 2u,
                new SCD_FAC_COM { FluidContainer = BuildFluidSlotContainerProto(node, ComPosCacheFluidOut1) });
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

        // Issue #1 §4 — Default Component Enum Coverage
        if (node.NodeType == NodeTypeBoxRouterM1 &&
            !nodeProto.ComponentPos.ContainsKey(ComPosBoxRouter) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BoxRouterM1))
        {
            AddComponent(ComPosBoxRouter, ComTypeBoxRouterM1, 0u, new SCD_FAC_COM
            {
                BoxRouterM1 = new SCD_FAC_COM_BOX_ROUTER_M1
                {
                    HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
                }
            });
        }

        if (node.NodeType == NodeTypeBusUnloader)
        {
            if (!nodeProto.ComponentPos.ContainsKey(ComPosBusUnloader) &&
                !nodeProto.Components.Any(c => c.ComponentType == ComTypeBusUnloader))
            {
                AddComponent(ComPosBusUnloader, ComTypeBusUnloader, 0u, new SCD_FAC_COM());
            }

            if (!nodeProto.ComponentPos.ContainsKey(ComPosSelector) &&
                !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Selector))
            {
                AddComponent(ComPosSelector, ComTypeSelector, 1u, new SCD_FAC_COM
                {
                    Selector = new SCD_FAC_COM_SELECTOR { SelectedItemId = node.SelectedItemId ?? "" }
                });
            }
        }

        if (node.NodeType == NodeTypeBusLoader &&
            !nodeProto.ComponentPos.ContainsKey(ComPosBusLoader) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BusLoader))
        {
            AddComponent(ComPosBusLoader, ComTypeBusLoader, 0u, new SCD_FAC_COM
            {
                BusLoader = new SCD_FAC_COM_BUS_LOADER { LastPutinItemId = "" }
            });
        }

        if (node.NodeType is NodeTypePowerPole or NodeTypePowerDiffuser &&
            !nodeProto.ComponentPos.ContainsKey(ComPosPowerPole) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.PowerPole))
        {
            AddExactComponentIfMissing(ComPosPowerPole, ComTypePowerPole, baseId, new SCD_FAC_COM
            {
                PowerPole = new SCD_FAC_COM_POWER_POLE()
            });
        }

        if (node.NodeType == NodeTypeBoxBridge &&
            !nodeProto.ComponentPos.ContainsKey(ComPosBoxBridge1) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BoxBridge))
        {
            AddComponent(ComPosBoxBridge1, ComTypeBoxBridge, 0u, new SCD_FAC_COM
            {
                BoxBridge = new SCD_FAC_COM_BOX_BRIDGE
                {
                    HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
                }
            });
        }

        if (node.NodeType == NodeTypeFluidRouterM1 &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidRouter) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidRouterM1))
        {
            AddComponent(ComPosFluidRouter, ComTypeFluidRouterM1, 0u, new SCD_FAC_COM
            {
                FluidRouterM1 = new SCD_FAC_COM_FLUID_ROUTER_M1
                {
                    HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
                }
            });
        }

        if (node.NodeType == NodeTypeFluidBridge &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidBridge1) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidBridge))
        {
            AddComponent(ComPosFluidBridge1, ComTypeFluidBridge, 0u, new SCD_FAC_COM
            {
                FluidBridge = new SCD_FAC_COM_FLUID_BRIDGE
                {
                    HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
                }
            });
        }

        if (node.NodeType == NodeTypeFluidPumpIn &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidPumpIn) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidPumpIn))
        {
            AddComponent(ComPosFluidPumpIn, ComTypeFluidPumpIn, 0u, new SCD_FAC_COM
            {
                FluidPumpIn = new SCD_FAC_COM_FLUID_PUMP_IN
                {
                    ItemRound = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
                }
            });
        }

        if (node.NodeType == NodeTypeFluidPumpOut &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidPumpOut) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidPumpOut))
        {
            AddComponent(ComPosFluidPumpOut, ComTypeFluidPumpOut, 0u, new SCD_FAC_COM
            {
                FluidPumpOut = new SCD_FAC_COM_FLUID_PUMP_OUT()
            });
        }

        if (node.NodeType == NodeTypeFluidConsume &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidConsume) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidConsume))
        {
            AddComponent(ComPosFluidConsume, ComTypeFluidConsume, 0u, new SCD_FAC_COM
            {
                FluidConsume = new SCD_FAC_COM_FLUID_CONSUME()
            });
        }

        if (node.NodeType == NodeTypeFluidSpray &&
            !nodeProto.ComponentPos.ContainsKey(ComPosFluidSpray) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FluidSpray))
        {
            AddComponent(ComPosFluidSpray, ComTypeFluidSpray, 0u, new SCD_FAC_COM
            {
                FluidSpray = new SCD_FAC_COM_FLUID_SPRAY()
            });
        }

        if (IsPresetBusNode(node, assets) &&
            !nodeProto.ComponentPos.ContainsKey(ComPosBus) &&
            !nodeProto.Components.Any(c => c.ComponentType == ComTypeBus))
        {
            AddExactComponentIfMissing(ComPosBus, ComTypeBus, baseId, new SCD_FAC_COM());
        }

        if (node.NodeType == NodeTypeBusStart &&
            !nodeProto.ComponentPos.ContainsKey(ComPosBusStart) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BusStart))
        {
            AddComponent(ComPosBusStart, ComTypeBusStart, 0u, new SCD_FAC_COM
            {
                BusStart = new SCD_FAC_COM_BUS_START()
            });
        }

        if (node.NodeType == NodeTypeBusFree &&
            !nodeProto.ComponentPos.ContainsKey(ComPosBusFree) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.BusFree))
        {
            AddComponent(ComPosBusFree, ComTypeBusFree, 0u, new SCD_FAC_COM
            {
                BusFree = new SCD_FAC_COM_BUS_FREE { Enabled = true }
            });
        }

        if (node.NodeType is NodeTypeSewageTreatImport or NodeTypeSewageTreatExport &&
            !nodeProto.ComponentPos.ContainsKey(ComPosSewageTreatProduct) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.SewageTreatProduct))
        {
            AddComponent(ComPosSewageTreatProduct, ComTypeSewageTreatProduct, 0u, new SCD_FAC_COM
            {
                SewageTreatProduct = new SCD_FAC_COM_SEWAGE_TREAT_PRODUCT()
            });
        }

        if (node.NodeType == NodeTypeProducerWithEnv &&
            !nodeProto.ComponentPos.ContainsKey(ComPosEnvReceiver) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.EnvReceiver))
        {
            AddComponent(ComPosEnvReceiver, ComTypeEnvReceiver, 0u, new SCD_FAC_COM
            {
                EnvReceiver = new SCD_FAC_COM_ENV_RECEIVER { Enable = true }
            });
        }

        if (node.NodeType == NodeTypeEnvGenWithActivator &&
            !nodeProto.ComponentPos.ContainsKey(ComPosEnvGenerator) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.EnvGenerator))
        {
            AddComponent(ComPosEnvGenerator, ComTypeEnvGenerator, 0u, new SCD_FAC_COM
            {
                EnvGenerator = new SCD_FAC_COM_ENV_GENERATOR()
            });
        }

        if (node.NodeType is NodeTypeProducerWithActivator or NodeTypeEnvGenWithActivator &&
            !nodeProto.ComponentPos.ContainsKey(ComPosActivatorCost) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.ActivatorCost))
        {
            AddComponent(ComPosActivatorCost, ComTypeActivatorCost, 0u, new SCD_FAC_COM
            {
                ActivatorCost = new SCD_FAC_COM_ACTIVATOR_COST()
            });
        }

        if (node.NodeType == NodeTypeWonderSupplyPort &&
            !nodeProto.ComponentPos.ContainsKey(ComPosWonderSupply) &&
            !nodeProto.Components.Any(c => c.ComponentType == ComTypeWonderSupply))
        {
            AddComponent(ComPosWonderSupply, ComTypeWonderSupply, 0u, new SCD_FAC_COM());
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
        var effectiveOffset = nodeProto.ComponentPos.ContainsKey(ComPosProducer)
            ? Math.Max(preferredOffset, 18u)
            : preferredOffset;
        var comId = baseId + effectiveOffset;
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
        FactoryChapterState? chapter = null,
        PlayerFactoryData? factoryData = null)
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
                    proto.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(node, inPower, assets, chapter, factoryData));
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
            transformedPts = FactoryAdvancedHandlers.SanitizeConveyorPointArrays(transformedPts);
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
        var normOrigRotY = ((origDirY % 360) + 360) % 360;
        var rotated90 = (Math.Abs(origDirX) == 1 && origDirZ == 0) || (normOrigRotY is 90 or 270);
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
            DecrementFromSlotCaches(node, consumeId, 1, preferredSlotPos: null);

            if (string.IsNullOrWhiteSpace(burn.BurnItemId))
                burn.BurnItemId = consumeId;
            totalCachedBatteryEnergy -= consumeEnergy;
        }
    }

    private static void RemoveFromNodeCache(
        FactoryNodeRecord node,
        string itemId,
        int count,
        int? preferredSlotPos = null)
    {
        if (count <= 0 || !node.CacheItems.TryGetValue(itemId, out var cur) || cur <= 0) return;
        var actualRemoved = Math.Min(cur, count);
        var next = cur - actualRemoved;
        if (next <= 0)
            node.CacheItems.Remove(itemId);
        else
            node.CacheItems[itemId] = next;

        DecrementFromSlotCaches(node, itemId, actualRemoved, preferredSlotPos);
        DeductBatteryBurnEnergy(node, itemId, actualRemoved);
    }

    // -------------------------------------------------------------------------
    // Issue #1 Batch 1 — Producer Multi-Slot Caches, FormulaMan & Auto-Connect
    // -------------------------------------------------------------------------

    public static long FormatGasCollectorProgress(long rawProgress) =>
        rawProgress <= 0 ? 0L : rawProgress * CraftProgressMultiplier;

    public static int GetNodeItemCount(FactoryNodeRecord node, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return 0;
        if (node.CacheItems.TryGetValue(itemId, out var cnt) && cnt > 0)
            return cnt;
        if (node.SlotCaches is { Count: > 0 })
        {
            var sum = 0;
            foreach (var dict in node.SlotCaches.Values)
            {
                if (dict is not null && dict.TryGetValue(itemId, out var sc) && sc > 0)
                    sum += sc;
            }
            return sum;
        }
        return 0;
    }

    public static bool IsFluidItemId(string? itemId) =>
        !string.IsNullOrWhiteSpace(itemId) &&
        (LiquidIdToBottleSuffix.ContainsKey(itemId) ||
         GasIdToFilledJarId.ContainsKey(itemId) ||
         itemId.StartsWith("item_liquid_", StringComparison.Ordinal) ||
         itemId.StartsWith("item_gas_", StringComparison.Ordinal));

    public static bool IsPresetBusNode(FactoryNodeRecord node, AssetManager? assets = null) =>
        node.NodeType == NodeTypeBus ||
        AssetManager.IsPresetBusTemplate(node.TemplateId) ||
        (!string.IsNullOrWhiteSpace(node.InstKey) &&
         assets is not null &&
         assets.TryGetBusStructure(node.InstKey, out _));

    public static bool IsProducerMachineNode(FactoryNodeRecord node, AssetManager? assets = null)
    {
        if (IsPresetBusNode(node, assets))
            return false;

        if (node.NodeType == NodeTypeProducer)
            return true;

        if (!string.IsNullOrWhiteSpace(node.TemplateId) &&
            AssetManager.IsStandardProducerMachineTemplate(node.TemplateId))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(node.TemplateId) &&
            !string.Equals(node.TemplateId, "magic_balancer_1", StringComparison.Ordinal) &&
            assets is not null &&
            assets.Extracted.FactoryBuildings.TryGetValue(node.TemplateId, out var bld) &&
            bld.Type == 6)
        {
            return true;
        }

        if ((!string.IsNullOrEmpty(node.FormulaId) || !string.IsNullOrEmpty(node.ProducerMode)) &&
            node.NodeType is not (
                3 or 22 or 55 or
                NodeTypeCollector or
                NodeTypeBurnPower or
                NodeTypeFluidConveyor or
                NodeTypeFluidContainer or
                NodeTypeVirtualFluidContainer or
                NodeTypeFluidPumpIn or
                NodeTypeFluidPumpOut or
                NodeTypeFluidReaction or
                NodeTypeFluidConsume or
                NodeTypeFluidSpray or
                NodeTypeWaterCollector or
                NodeTypeUdPipeLoader or
                NodeTypeUdPipeUnloader or
                NodeTypeSewageTreatImport or
                NodeTypeSewageTreatExport or
                NodeTypeEnvGenWithActivator or
                NodeTypeGasCollector or
                NodeTypeWonderSupplyPort or
                NodeTypeFormationStake))
        {
            return true;
        }

        return false;
    }

    internal static bool ShouldMountGenericCachePos14(FactoryNodeRecord node, AssetManager? assets = null)
    {
        if (IsHubNodeType(node.NodeType) || IsPresetBusNode(node, assets))
            return false;
        if (node.NodeType is
            NodeTypeCollector or
            NodeTypeWaterCollector or
            NodeTypeGasCollector or
            NodeTypeFluidConveyor or
            NodeTypeFluidContainer or
            NodeTypeVirtualFluidContainer or
            NodeTypeUdPipeLoader or
            NodeTypeUdPipeUnloader)
        {
            return false;
        }
        return !IsProducerMachineNode(node, assets);
    }

    private static uint GetProducerSlotOffset(int pos) => pos switch
    {
        >= 41 and <= 44 => (uint)(2 + (pos - 41)),
        >= 46 and <= 49 => (uint)(6 + (pos - 46)),
        >= 51 and <= 54 => (uint)(10 + (pos - 51)),
        >= 56 and <= 59 => (uint)(14 + (pos - 56)),
        _ => 2u
    };

    private static bool TryGetProducerSlotPosFromOffset(uint offset, out int pos)
    {
        if (offset is >= 2 and <= 5) { pos = 41 + (int)(offset - 2); return true; }
        if (offset is >= 6 and <= 9) { pos = 46 + (int)(offset - 6); return true; }
        if (offset is >= 10 and <= 13) { pos = 51 + (int)(offset - 10); return true; }
        if (offset is >= 14 and <= 17) { pos = 56 + (int)(offset - 14); return true; }
        pos = 0;
        return false;
    }

    public static (int SolidIn, int FluidIn, int SolidOut, int FluidOut) ResolveProducerSlotCounts(
        FactoryNodeRecord node,
        AssetManager? assets)
    {
        var solidIn = 0;
        var fluidIn = 0;
        var solidOut = 0;
        var fluidOut = 0;

        static void AccumulateFormulaCounts(
            FactoryMachineCraftEntry f,
            ref int maxSolidIn,
            ref int maxFluidIn,
            ref int maxSolidOut,
            ref int maxFluidOut)
        {
            var fSolidIn = 0;
            var fFluidIn = 0;
            if (f.Ingredients is not null)
            {
                foreach (var grp in f.Ingredients)
                {
                    if (grp.Group is null) continue;
                    foreach (var item in grp.Group)
                    {
                        if (string.IsNullOrWhiteSpace(item.Id) || item.Count <= 0) continue;
                        if (IsFluidItemId(item.Id)) fFluidIn++;
                        else fSolidIn++;
                    }
                }
            }

            var fSolidOut = 0;
            var fFluidOut = 0;
            if (f.Outcomes is not null)
            {
                foreach (var grp in f.Outcomes)
                {
                    if (grp.Group is null) continue;
                    foreach (var item in grp.Group)
                    {
                        if (string.IsNullOrWhiteSpace(item.Id) || item.Count <= 0) continue;
                        if (IsFluidItemId(item.Id)) fFluidOut++;
                        else fSolidOut++;
                    }
                }
            }

            if (fSolidIn > maxSolidIn) maxSolidIn = fSolidIn;
            if (fFluidIn > maxFluidIn) maxFluidIn = fFluidIn;
            if (fSolidOut > maxSolidOut) maxSolidOut = fSolidOut;
            if (fFluidOut > maxFluidOut) maxFluidOut = fFluidOut;
        }

        var foundAnyCraft = false;
        if (assets is not null)
        {
            if (TryResolveMachineFormula(assets, node, out var activeFormula))
            {
                AccumulateFormulaCounts(activeFormula, ref solidIn, ref fluidIn, ref solidOut, ref fluidOut);
                foundAnyCraft = true;
            }

            if (!string.IsNullOrWhiteSpace(node.TemplateId))
            {
                foreach (var craft in assets.Extracted.FactoryMachineCrafts.Values)
                {
                    if (!string.Equals(craft.MachineId, node.TemplateId, StringComparison.Ordinal))
                        continue;
                    AccumulateFormulaCounts(craft, ref solidIn, ref fluidIn, ref solidOut, ref fluidOut);
                    foundAnyCraft = true;
                }

                if (!foundAnyCraft &&
                    assets.Extracted.FactoryMachineCrafters.TryGetValue(node.TemplateId, out var crafter) &&
                    crafter.ModeMap is { Count: > 0 })
                {
                    var groupSet = crafter.ModeMap
                        .Where(m => !string.IsNullOrWhiteSpace(m.GroupName))
                        .Select(m => m.GroupName!)
                        .ToHashSet(StringComparer.Ordinal);
                    if (groupSet.Count > 0)
                    {
                        foreach (var craft in assets.Extracted.FactoryMachineCrafts.Values)
                        {
                            if (!string.IsNullOrWhiteSpace(craft.FormulaGroupId) && groupSet.Contains(craft.FormulaGroupId))
                            {
                                AccumulateFormulaCounts(craft, ref solidIn, ref fluidIn, ref solidOut, ref fluidOut);
                                foundAnyCraft = true;
                            }
                        }
                    }
                }

                if (assets.Extracted.FactoryBuildings.TryGetValue(node.TemplateId, out var bld))
                {
                    var pipeInPorts = bld.InputPorts?.Count(p => p.IsPipe) ?? 0;
                    var pipeOutPorts = bld.OutputPorts?.Count(p => p.IsPipe) ?? 0;
                    var solidInPorts = bld.InputPorts?.Count(p => !p.IsPipe) ?? 0;
                    var solidOutPorts = bld.OutputPorts?.Count(p => !p.IsPipe) ?? 0;

                    if (pipeInPorts > 0 && fluidIn == 0)
                        fluidIn = Math.Min(4, pipeInPorts);
                    if (pipeOutPorts > 0 && fluidOut == 0)
                        fluidOut = Math.Min(4, pipeOutPorts);
                    if (!foundAnyCraft)
                    {
                        if (solidInPorts > 0 && solidIn == 0)
                            solidIn = 1;
                        if (solidOutPorts > 0 && solidOut == 0)
                            solidOut = 1;
                    }
                }
            }
        }

        if (node.SlotCaches is { Count: > 0 })
        {
            foreach (var (pos, dict) in node.SlotCaches)
            {
                if (dict is not { Count: > 0 } || !dict.Values.Any(v => v > 0))
                    continue;
                if (pos is >= 41 and <= 44) solidIn = Math.Max(solidIn, pos - 40);
                else if (pos is >= 46 and <= 49) fluidIn = Math.Max(fluidIn, pos - 45);
                else if (pos is >= 51 and <= 54) solidOut = Math.Max(solidOut, pos - 50);
                else if (pos is >= 56 and <= 59) fluidOut = Math.Max(fluidOut, pos - 55);
            }
        }

        if (solidIn == 0 && fluidIn == 0 && solidOut == 0 && fluidOut == 0)
        {
            solidIn = 1;
            solidOut = 1;
        }

        return (
            Math.Clamp(solidIn, 0, 4),
            Math.Clamp(fluidIn, 0, 4),
            Math.Clamp(solidOut, 0, 4),
            Math.Clamp(fluidOut, 0, 4));
    }

    internal static SCD_FAC_COM_FORMULA_MAN BuildFormulaManProto(
        FactoryNodeRecord node,
        AssetManager? assets,
        PlayerFactoryData? factoryData)
    {
        var fm = new SCD_FAC_COM_FORMULA_MAN
        {
            LockedFormulaId = node.FormulaId ?? ""
        };

        FactoryMachineCrafterEntry? crafter = null;
        if (assets is not null && !string.IsNullOrWhiteSpace(node.TemplateId))
        {
            assets.Extracted.FactoryMachineCrafters.TryGetValue(node.TemplateId, out crafter);

            var allMatching = assets.Extracted.FactoryMachineCrafts.Values
                .Where(f => string.Equals(f.MachineId, node.TemplateId, StringComparison.Ordinal))
                .OrderBy(f => f.Id, StringComparer.Ordinal)
                .Select(f => f.Id)
                .ToList();

            if (allMatching.Count == 0 && crafter?.ModeMap is { Count: > 0 })
            {
                var groups = crafter.ModeMap
                    .Where(m => !string.IsNullOrWhiteSpace(m.GroupName))
                    .Select(m => m.GroupName!)
                    .ToHashSet(StringComparer.Ordinal);
                if (groups.Count > 0)
                {
                    allMatching = assets.Extracted.FactoryMachineCrafts.Values
                        .Where(f => !string.IsNullOrWhiteSpace(f.FormulaGroupId) && groups.Contains(f.FormulaGroupId))
                        .OrderBy(f => f.Id, StringComparer.Ordinal)
                        .Select(f => f.Id)
                        .ToList();
                }
            }

            List<string> selectedFormulas;
            if (factoryData?.UnlockedFormulas is { Count: > 0 })
            {
                var unlockedSet = factoryData.UnlockedFormulas.ToHashSet(StringComparer.Ordinal);
                selectedFormulas = allMatching.Where(id => unlockedSet.Contains(id)).ToList();
                if (!string.IsNullOrWhiteSpace(node.FormulaId) &&
                    !selectedFormulas.Contains(node.FormulaId, StringComparer.Ordinal) &&
                    assets.Extracted.FactoryMachineCrafts.ContainsKey(node.FormulaId))
                {
                    selectedFormulas.Add(node.FormulaId);
                }

                if (selectedFormulas.Count == 0)
                    selectedFormulas = allMatching;
            }
            else
            {
                selectedFormulas = allMatching;
            }

            fm.FormulaIds.AddRange(selectedFormulas);
        }
        else if (!string.IsNullOrWhiteSpace(node.FormulaId))
        {
            fm.FormulaIds.Add(node.FormulaId);
        }

        var (curMode, curGroup) = ResolveProducerModeAndGroup(node, assets, crafter);
        fm.CurrentMode = curMode;
        fm.CurrentGroup = curGroup;
        return fm;
    }

    private static (string Mode, string Group) ResolveProducerModeAndGroup(
        FactoryNodeRecord node,
        AssetManager? assets,
        FactoryMachineCrafterEntry? crafter)
    {
        if (!string.IsNullOrWhiteSpace(node.FormulaId) &&
            assets is not null &&
            assets.Extracted.FactoryMachineCrafts.TryGetValue(node.FormulaId, out var activeCraft) &&
            !string.IsNullOrWhiteSpace(activeCraft.FormulaGroupId))
        {
            var matched = crafter?.ModeMap?.FirstOrDefault(m =>
                string.Equals(m.GroupName, activeCraft.FormulaGroupId, StringComparison.Ordinal));
            if (matched is not null)
                return (matched.ModeName ?? "normal", matched.GroupName ?? activeCraft.FormulaGroupId);
            return ("normal", activeCraft.FormulaGroupId);
        }

        if (!string.IsNullOrWhiteSpace(node.ProducerMode))
        {
            if (crafter?.ModeMap is { Count: > 0 })
            {
                var byMode = crafter.ModeMap.FirstOrDefault(m =>
                    string.Equals(m.ModeName, node.ProducerMode, StringComparison.Ordinal));
                if (byMode is not null)
                    return (byMode.ModeName ?? node.ProducerMode, byMode.GroupName ?? "");

                var byGroup = crafter.ModeMap.FirstOrDefault(m =>
                    string.Equals(m.GroupName, node.ProducerMode, StringComparison.Ordinal));
                if (byGroup is not null)
                    return (byGroup.ModeName ?? "normal", byGroup.GroupName ?? node.ProducerMode);
            }

            if (assets is not null &&
                assets.Extracted.FactoryMachineCrafts.TryGetValue(node.ProducerMode, out var modeCraft) &&
                !string.IsNullOrWhiteSpace(modeCraft.FormulaGroupId))
            {
                var matched = crafter?.ModeMap?.FirstOrDefault(m =>
                    string.Equals(m.GroupName, modeCraft.FormulaGroupId, StringComparison.Ordinal));
                if (matched is not null)
                    return (matched.ModeName ?? "normal", matched.GroupName ?? modeCraft.FormulaGroupId);
                return ("normal", modeCraft.FormulaGroupId);
            }
        }

        if (crafter?.ModeMap is { Count: > 0 })
        {
            var defUnlocked = crafter.ModeMap.FirstOrDefault(m =>
                !string.IsNullOrWhiteSpace(m.ModeName) &&
                crafter.ModeUnlockDefaultMap is not null &&
                crafter.ModeUnlockDefaultMap.TryGetValue(m.ModeName, out var unlocked) &&
                unlocked);
            var chosen = defUnlocked ?? crafter.ModeMap[0];
            return (chosen.ModeName ?? "normal", chosen.GroupName ?? "");
        }

        return (!string.IsNullOrWhiteSpace(node.ProducerMode) ? node.ProducerMode : "normal", "");
    }

    internal static void AttachProducerNodeComponents(
        SCD_FAC_NODE nodeProto,
        FactoryNodeRecord node,
        bool activeInPower,
        AssetManager? assets,
        PlayerFactoryData? factoryData)
    {
        SyncNodeSlotCaches(node, assets);
        var baseId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;

        if (!nodeProto.ComponentPos.ContainsKey(ComPosProducer) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Producer))
        {
            var formulaId = node.FormulaId ?? "";
            nodeProto.ComponentPos[ComPosProducer] = baseId;
            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseId,
                ComponentType = ComTypeProducer,
                Producer = new SCD_FAC_COM_PRODUCER
                {
                    FormulaId = formulaId,
                    LastFormulaId = formulaId,
                    InProduce = activeInPower && !string.IsNullOrEmpty(formulaId)
                }
            });
        }

        if (!nodeProto.ComponentPos.ContainsKey(ComPosFormulaMan) &&
            !nodeProto.Components.Any(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.FormulaMan))
        {
            var fmComId = baseId + 1u;
            nodeProto.ComponentPos[ComPosFormulaMan] = fmComId;
            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = fmComId,
                ComponentType = ComTypeFormulaMan,
                FormulaMan = BuildFormulaManProto(node, assets, factoryData)
            });
        }

        var (solidIn, fluidIn, solidOut, fluidOut) = ResolveProducerSlotCounts(node, assets);

        for (var i = 0; i < solidIn; i++)
        {
            var pos = ComPosCacheIn1 + i;
            if (nodeProto.ComponentPos.ContainsKey(pos)) continue;
            var comId = baseId + GetProducerSlotOffset(pos);
            nodeProto.ComponentPos[pos] = comId;
            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = comId,
                ComponentType = ComTypeCache,
                Cache = BuildSolidSlotCacheProto(node, pos, includeFallbackNonFluid: false)
            });
        }

        for (var i = 0; i < fluidIn; i++)
        {
            var pos = ComPosCacheFluidIn1 + i;
            if (nodeProto.ComponentPos.ContainsKey(pos)) continue;
            var comId = baseId + GetProducerSlotOffset(pos);
            nodeProto.ComponentPos[pos] = comId;
            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = comId,
                ComponentType = ComTypeFluidContainer,
                FluidContainer = BuildFluidSlotContainerProto(node, pos)
            });
        }

        for (var i = 0; i < solidOut; i++)
        {
            var pos = ComPosCacheOut1 + i;
            if (nodeProto.ComponentPos.ContainsKey(pos)) continue;
            var comId = baseId + GetProducerSlotOffset(pos);
            nodeProto.ComponentPos[pos] = comId;
            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = comId,
                ComponentType = ComTypeCache,
                Cache = BuildSolidSlotCacheProto(node, pos, includeFallbackNonFluid: false)
            });
        }

        for (var i = 0; i < fluidOut; i++)
        {
            var pos = ComPosCacheFluidOut1 + i;
            if (nodeProto.ComponentPos.ContainsKey(pos)) continue;
            var comId = baseId + GetProducerSlotOffset(pos);
            nodeProto.ComponentPos[pos] = comId;
            nodeProto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = comId,
                ComponentType = ComTypeFluidContainer,
                FluidContainer = BuildFluidSlotContainerProto(node, pos)
            });
        }
    }

    internal static SCD_FAC_COM_CACHE BuildSolidSlotCacheProto(
        FactoryNodeRecord node,
        int slotPos,
        bool includeFallbackNonFluid)
    {
        var cache = new SCD_FAC_COM_CACHE { Size = DefaultCacheStackLimit };
        if (node.SlotCaches is not null && node.SlotCaches.TryGetValue(slotPos, out var slotItems) && slotItems is not null)
        {
            foreach (var (itemId, count) in slotItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
            }
            return cache;
        }

        if (includeFallbackNonFluid)
        {
            foreach (var (itemId, count) in node.CacheItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0 && !IsFluidItemId(itemId))
                    cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
            }
        }
        return cache;
    }

    internal static SCD_FAC_COM_CACHE BuildAllItemsSlotCacheProto(FactoryNodeRecord node, int slotPos)
    {
        var cache = new SCD_FAC_COM_CACHE { Size = DefaultCacheStackLimit };
        if (node.SlotCaches is not null && node.SlotCaches.TryGetValue(slotPos, out var slotItems) && slotItems is not null)
        {
            foreach (var (itemId, count) in slotItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
            }
            return cache;
        }

        foreach (var (itemId, count) in node.CacheItems)
        {
            if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
        }
        return cache;
    }

    internal static SCD_FAC_COM_FLUID_CONTAINER BuildFluidSlotContainerProto(
        FactoryNodeRecord node,
        int slotPos,
        string? preferredFluidId = null)
    {
        if (node.SlotCaches is not null && node.SlotCaches.TryGetValue(slotPos, out var slotItems) && slotItems is not null)
        {
            if (!string.IsNullOrEmpty(preferredFluidId) &&
                slotItems.TryGetValue(preferredFluidId, out var prefCnt) &&
                prefCnt > 0)
            {
                return new SCD_FAC_COM_FLUID_CONTAINER
                {
                    HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = preferredFluidId, Count = prefCnt }
                };
            }

            foreach (var (itemId, count) in slotItems)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                {
                    return new SCD_FAC_COM_FLUID_CONTAINER
                    {
                        HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count }
                    };
                }
            }

            return new SCD_FAC_COM_FLUID_CONTAINER
            {
                HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
            };
        }

        if (!string.IsNullOrEmpty(preferredFluidId) &&
            node.CacheItems.TryGetValue(preferredFluidId, out var directCnt) &&
            directCnt > 0)
        {
            return new SCD_FAC_COM_FLUID_CONTAINER
            {
                HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = preferredFluidId, Count = directCnt }
            };
        }

        if (slotPos is ComPosFluidContainer or ComPosCacheFluidIn1 or ComPosCacheFluidOut1 &&
            !IsProducerMachineNode(node) &&
            TryFindNodeFluidHoldItem(node, out var fallbackFluidId, out var fallbackFluidCnt))
        {
            return new SCD_FAC_COM_FLUID_CONTAINER
            {
                HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = fallbackFluidId, Count = fallbackFluidCnt }
            };
        }

        return new SCD_FAC_COM_FLUID_CONTAINER
        {
            HoldItem = new SCD_FACTORY_SYNC_ITEM { Id = "", Count = 0 }
        };
    }

    public static void SyncNodeSlotCaches(FactoryNodeRecord node, AssetManager? assets = null)
    {
        node.CacheItems ??= [];

        // If a caller/test seeded SlotCaches directly while CacheItems was left empty, populate CacheItems from SlotCaches.
        if (node.CacheItems.Count == 0 && node.SlotCaches is { Count: > 0 })
        {
            foreach (var dict in node.SlotCaches.Values)
            {
                if (dict is null) continue;
                foreach (var (itemId, cnt) in dict)
                {
                    if (!string.IsNullOrWhiteSpace(itemId) && cnt > 0)
                        node.CacheItems[itemId] = (int)Math.Min(int.MaxValue, (long)node.CacheItems.GetValueOrDefault(itemId) + cnt);
                }
            }
        }

        if (!UsesStructuredSlotCaches(node, assets))
            return;

        // Remove stale or non-positive entries from SlotCaches first.
        if (node.SlotCaches is { Count: > 0 })
        {
            var emptyPositions = new List<int>();
            foreach (var (pos, dict) in node.SlotCaches)
            {
                if (dict is null)
                {
                    emptyPositions.Add(pos);
                    continue;
                }

                var deadItems = dict
                    .Where(kv => string.IsNullOrWhiteSpace(kv.Key) || kv.Value <= 0 || node.CacheItems.GetValueOrDefault(kv.Key) <= 0)
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var k in deadItems)
                    dict.Remove(k);

                if (dict.Count == 0)
                    emptyPositions.Add(pos);
            }

            foreach (var pos in emptyPositions)
                node.SlotCaches.Remove(pos);
        }

        if (node.CacheItems.Count == 0)
            return;

        foreach (var (itemId, totalInCache) in node.CacheItems)
        {
            if (string.IsNullOrWhiteSpace(itemId) || totalInCache <= 0)
                continue;

            var assigned = 0;
            if (node.SlotCaches is { Count: > 0 })
            {
                foreach (var dict in node.SlotCaches.Values)
                {
                    if (dict is not null && dict.TryGetValue(itemId, out var sc) && sc > 0)
                        assigned += sc;
                }
            }

            if (assigned < totalInCache)
            {
                var delta = totalInCache - assigned;
                var slotPos = ResolveDefaultSlotPosForItem(node, itemId, assets);
                if (slotPos > 0)
                {
                    node.SlotCaches ??= [];
                    if (!node.SlotCaches.TryGetValue(slotPos, out var slotDict) || slotDict is null)
                    {
                        slotDict = new Dictionary<string, int>(StringComparer.Ordinal);
                        node.SlotCaches[slotPos] = slotDict;
                    }
                    slotDict[itemId] = (int)Math.Min(int.MaxValue, (long)slotDict.GetValueOrDefault(itemId) + delta);
                }
            }
            else if (assigned > totalInCache && node.SlotCaches is { Count: > 0 })
            {
                DecrementFromSlotCaches(node, itemId, assigned - totalInCache, preferredSlotPos: null);
            }
        }
    }

    private static bool UsesStructuredSlotCaches(FactoryNodeRecord node, AssetManager? assets) =>
        node.NodeType is
            NodeTypeCollector or
            NodeTypeWaterCollector or
            NodeTypeGasCollector or
            NodeTypeFluidContainer or
            NodeTypeVirtualFluidContainer or
            NodeTypeUdPipeLoader or
            NodeTypeUdPipeUnloader ||
        IsProducerMachineNode(node, assets);

    private static int ResolveDefaultSlotPosForItem(
        FactoryNodeRecord node,
        string itemId,
        AssetManager? assets)
    {
        if (node.NodeType == NodeTypeCollector || node.NodeType == NodeTypeGasCollector)
            return ComPosCacheOut1;

        if (node.NodeType == NodeTypeWaterCollector)
            return IsFluidItemId(itemId) ? ComPosCacheFluidIn1 : ComPosCacheOut1;

        if (node.NodeType is NodeTypeFluidContainer or NodeTypeVirtualFluidContainer)
            return ComPosFluidContainer;

        if (node.NodeType == NodeTypeUdPipeLoader)
            return ComPosCacheFluidIn1;

        if (node.NodeType == NodeTypeUdPipeUnloader)
            return ComPosCacheFluidOut1;

        if (IsProducerMachineNode(node, assets))
        {
            var (solidIn, fluidIn, solidOut, fluidOut) = ResolveProducerSlotCounts(node, assets);
            var isFluid = IsFluidItemId(itemId);
            var isPureOutcome = false;

            if (assets is not null && TryResolveMachineFormula(assets, node, out var activeFormula))
            {
                var inIng = activeFormula.Ingredients?.Any(g => g.Group?.Any(i => string.Equals(i.Id, itemId, StringComparison.Ordinal)) == true) == true;
                var inOut = activeFormula.Outcomes?.Any(g => g.Group?.Any(i => string.Equals(i.Id, itemId, StringComparison.Ordinal)) == true) == true;
                isPureOutcome = inOut && !inIng;
            }

            if (isFluid)
            {
                if (isPureOutcome && fluidOut > 0)
                    return PickBestSlotInRange(node, ComPosCacheFluidOut1, fluidOut, itemId);
                if (fluidIn > 0)
                    return PickBestSlotInRange(node, ComPosCacheFluidIn1, fluidIn, itemId);
                if (fluidOut > 0)
                    return PickBestSlotInRange(node, ComPosCacheFluidOut1, fluidOut, itemId);
                return ComPosCacheFluidIn1;
            }

            if (isPureOutcome && solidOut > 0)
                return PickBestSlotInRange(node, ComPosCacheOut1, solidOut, itemId);
            if (solidIn > 0)
                return PickBestSlotInRange(node, ComPosCacheIn1, solidIn, itemId);
            if (solidOut > 0)
                return PickBestSlotInRange(node, ComPosCacheOut1, solidOut, itemId);
            return ComPosCacheIn1;
        }

        return ShouldMountGenericCachePos14(node, assets) ? ComPosCache : 0;
    }

    private static int PickBestSlotInRange(FactoryNodeRecord node, int startPos, int slotCount, string itemId)
    {
        var count = Math.Clamp(slotCount, 1, 4);
        if (node.SlotCaches is { Count: > 0 })
        {
            for (var i = 0; i < count; i++)
            {
                var pos = startPos + i;
                if (node.SlotCaches.TryGetValue(pos, out var dict) &&
                    dict is not null &&
                    dict.TryGetValue(itemId, out var cur) &&
                    cur > 0)
                {
                    return pos;
                }
            }

            for (var i = 0; i < count; i++)
            {
                var pos = startPos + i;
                if (!node.SlotCaches.TryGetValue(pos, out var dict) ||
                    dict is null ||
                    !dict.Values.Any(v => v > 0))
                {
                    return pos;
                }
            }
        }

        return startPos;
    }

    private static int? TryResolveExactSlotPosFromComId(
        FactoryNodeRecord node,
        uint comId,
        AssetManager? assets)
    {
        var baseId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;
        if (comId == node.NodeId || comId == baseId)
            return null;
        if (comId < baseId)
            return null;

        var offset = comId - baseId;
        if (IsProducerMachineNode(node, assets))
        {
            if (TryGetProducerSlotPosFromOffset(offset, out var prodPos))
                return prodPos;
            return null;
        }

        if (node.NodeType == NodeTypeCollector || node.NodeType == NodeTypeGasCollector)
            return offset == 1u ? ComPosCacheOut1 : null;

        if (node.NodeType == NodeTypeWaterCollector)
        {
            if (offset == 1u) return ComPosCacheFluidIn1;
            if (offset == 2u) return ComPosCacheOut1;
            return null;
        }

        if (node.NodeType is NodeTypeFluidContainer or NodeTypeVirtualFluidContainer)
            return offset == 2u ? ComPosFluidContainer : null;

        if (node.NodeType == NodeTypeUdPipeLoader)
            return offset == 2u ? ComPosCacheFluidIn1 : null;

        if (node.NodeType == NodeTypeUdPipeUnloader)
            return offset == 2u ? ComPosCacheFluidOut1 : null;

        if (offset == 1u && ShouldMountGenericCachePos14(node, assets))
            return ComPosCache;

        return null;
    }

    private static int ResolveTargetSlotPosForPut(
        FactoryNodeRecord node,
        uint requestedComId,
        string itemId,
        AssetManager? assets)
    {
        var exact = TryResolveExactSlotPosFromComId(node, requestedComId, assets);
        if (exact.HasValue)
            return exact.Value;

        if (IsProducerMachineNode(node, assets))
        {
            var (solidIn, fluidIn, solidOut, fluidOut) = ResolveProducerSlotCounts(node, assets);
            if (IsFluidItemId(itemId))
            {
                if (fluidIn > 0)
                    return PickBestSlotInRange(node, ComPosCacheFluidIn1, fluidIn, itemId);
                if (fluidOut > 0)
                    return PickBestSlotInRange(node, ComPosCacheFluidOut1, fluidOut, itemId);
                return ComPosCacheFluidIn1;
            }

            if (solidIn > 0)
                return PickBestSlotInRange(node, ComPosCacheIn1, solidIn, itemId);
            if (solidOut > 0)
                return PickBestSlotInRange(node, ComPosCacheOut1, solidOut, itemId);
            return ComPosCacheIn1;
        }

        return ResolveDefaultSlotPosForItem(node, itemId, assets);
    }

    public static uint ResolveSlotComponentId(
        FactoryNodeRecord node,
        int slotPos,
        AssetManager? assets = null)
    {
        var baseId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;
        if (IsProducerMachineNode(node, assets))
            return baseId + GetProducerSlotOffset(slotPos);

        if (node.NodeType == NodeTypeWaterCollector)
            return slotPos == ComPosCacheOut1 ? baseId + 2u : baseId + 1u;

        if (node.NodeType is NodeTypeCollector or NodeTypeGasCollector)
            return baseId + 1u;

        if (node.NodeType is NodeTypeFluidContainer or NodeTypeVirtualFluidContainer or NodeTypeUdPipeLoader or NodeTypeUdPipeUnloader)
            return baseId + 2u;

        return baseId + 1u;
    }

    private static int GetAvailableCountFromSlotOrNode(
        FactoryNodeRecord node,
        string itemId,
        int? preferredSlotPos,
        out int? resolvedSlotPos)
    {
        if (preferredSlotPos.HasValue &&
            node.SlotCaches is not null &&
            node.SlotCaches.TryGetValue(preferredSlotPos.Value, out var slotDict) &&
            slotDict is not null &&
            slotDict.TryGetValue(itemId, out var slotCnt) &&
            slotCnt > 0)
        {
            resolvedSlotPos = preferredSlotPos;
            return slotCnt;
        }

        resolvedSlotPos = null;
        return node.CacheItems.TryGetValue(itemId, out var totalCnt) && totalCnt > 0 ? totalCnt : 0;
    }

    private static int GetAvailableCountFromSlotOrNode(
        FactoryNodeRecord node,
        string itemId,
        int? preferredSlotPos) =>
        GetAvailableCountFromSlotOrNode(node, itemId, preferredSlotPos, out _);

    private static List<(string ItemId, int Count, int? SlotPos)> GetSlotOrNodeItemsSnapshot(
        FactoryNodeRecord node,
        int? sourceSlotPos)
    {
        var result = new List<(string ItemId, int Count, int? SlotPos)>();
        if (sourceSlotPos.HasValue &&
            node.SlotCaches is not null &&
            node.SlotCaches.TryGetValue(sourceSlotPos.Value, out var slotDict) &&
            slotDict is { Count: > 0 })
        {
            foreach (var (id, cnt) in slotDict)
            {
                if (!string.IsNullOrWhiteSpace(id) && cnt > 0)
                    result.Add((id, cnt, sourceSlotPos));
            }
            if (result.Count > 0)
                return result;
        }

        foreach (var (id, cnt) in node.CacheItems)
        {
            if (!string.IsNullOrWhiteSpace(id) && cnt > 0)
                result.Add((id, cnt, null));
        }
        return result;
    }

    private static List<(string ItemId, int Count, int? SlotPos)> GetAllCacheOutSolidSnapshot(FactoryNodeRecord node)
    {
        var outSnapshot = new List<(string ItemId, int Count, int? SlotPos)>();
        if (node.SlotCaches is { Count: > 0 })
        {
            for (var pos = ComPosCacheOut1; pos <= ComPosCacheOut1 + 3; pos++)
            {
                if (!node.SlotCaches.TryGetValue(pos, out var slotDict) || slotDict is null)
                    continue;
                foreach (var (id, cnt) in slotDict.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (!string.IsNullOrWhiteSpace(id) && cnt > 0 && !IsFluidItemId(id))
                        outSnapshot.Add((id, cnt, pos));
                }
            }

            if (outSnapshot.Count > 0)
                return outSnapshot;
        }

        return node.CacheItems
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value > 0 && !IsFluidItemId(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => (kv.Key, kv.Value, (int?)null))
            .ToList();
    }

    private static void DecrementFromSlotCaches(
        FactoryNodeRecord node,
        string itemId,
        int countToRemove,
        int? preferredSlotPos)
    {
        if (countToRemove <= 0 || node.SlotCaches is not { Count: > 0 })
            return;

        var rem = countToRemove;

        void TryTakeFromPos(int pos)
        {
            if (rem <= 0 || !node.SlotCaches.TryGetValue(pos, out var dict) || dict is null)
                return;
            if (!dict.TryGetValue(itemId, out var cur) || cur <= 0)
                return;
            var take = Math.Min(cur, rem);
            var next = cur - take;
            if (next <= 0)
                dict.Remove(itemId);
            else
                dict[itemId] = next;
            if (dict.Count == 0)
                node.SlotCaches.Remove(pos);
            rem -= take;
        }

        if (preferredSlotPos.HasValue)
            TryTakeFromPos(preferredSlotPos.Value);

        if (rem > 0)
        {
            // Prefer input slots first (for ingredient consumption), then remaining slots in ascending order.
            var orderedPositions = node.SlotCaches.Keys
                .OrderBy(p => p is >= 41 and <= 49 ? 0 : 1)
                .ThenBy(p => p)
                .ToList();
            foreach (var pos in orderedPositions)
            {
                if (rem <= 0) break;
                TryTakeFromPos(pos);
            }
        }
    }

    private static int ResolveTargetFluidSlotPosForPourIn(
        FactoryNodeRecord node,
        uint requestedComId,
        string liquidId,
        AssetManager? assets)
    {
        var exact = TryResolveExactSlotPosFromComId(node, requestedComId, assets);
        if (exact.HasValue && (exact.Value is ComPosFluidContainer or (>= 46 and <= 49) or (>= 56 and <= 59)))
            return exact.Value;

        if (IsProducerMachineNode(node, assets))
        {
            var (_, fluidIn, _, fluidOut) = ResolveProducerSlotCounts(node, assets);
            if (fluidIn > 0)
                return PickBestSlotInRange(node, ComPosCacheFluidIn1, fluidIn, liquidId);
            if (fluidOut > 0)
                return PickBestSlotInRange(node, ComPosCacheFluidOut1, fluidOut, liquidId);
            return ComPosCacheFluidIn1;
        }

        if (node.NodeType == NodeTypeWaterCollector || node.NodeType == NodeTypeUdPipeLoader)
            return ComPosCacheFluidIn1;
        if (node.NodeType == NodeTypeUdPipeUnloader)
            return ComPosCacheFluidOut1;
        if (node.NodeType is NodeTypeFluidContainer or NodeTypeVirtualFluidContainer)
            return ComPosFluidContainer;

        return ComPosCacheFluidIn1;
    }

    private static int? ResolveSourceFluidSlotPosForScoopOut(
        FactoryNodeRecord node,
        uint requestedComId,
        AssetManager? assets)
    {
        var exact = TryResolveExactSlotPosFromComId(node, requestedComId, assets);
        if (exact.HasValue)
            return exact.Value;

        if (node.SlotCaches is { Count: > 0 })
        {
            foreach (var pos in node.SlotCaches.Keys.OrderBy(p => p))
            {
                if (pos is not (ComPosFluidContainer or (>= 46 and <= 49) or (>= 56 and <= 59)))
                    continue;
                if (node.SlotCaches.TryGetValue(pos, out var dict) &&
                    dict is not null &&
                    dict.Any(kv => kv.Value > 0 && LiquidIdToBottleSuffix.ContainsKey(kv.Key)))
                {
                    return pos;
                }
            }
        }

        return null;
    }

    private static string? FindSlotOrNodeLiquidItemId(FactoryNodeRecord node, int? slotPos)
    {
        if (slotPos.HasValue)
        {
            if (node.SlotCaches is not null &&
                node.SlotCaches.TryGetValue(slotPos.Value, out var dict) &&
                dict is not null)
            {
                foreach (var (id, cnt) in dict)
                {
                    if (cnt > 0 && LiquidIdToBottleSuffix.ContainsKey(id))
                        return id;
                }
            }

            if (UsesStructuredSlotCaches(node, assets: null))
                return null;
        }

        return FindNodeLiquidItemId(node);
    }

    private static (string? LiquidId, int Count) GetSlotOrNodeLiquid(FactoryNodeRecord node, int? slotPos)
    {
        if (slotPos.HasValue &&
            node.SlotCaches is not null &&
            node.SlotCaches.TryGetValue(slotPos.Value, out var dict) &&
            dict is not null)
        {
            foreach (var (id, cnt) in dict)
            {
                if (cnt > 0 && LiquidIdToBottleSuffix.ContainsKey(id))
                    return (id, cnt);
            }
        }

        var fallback = FindNodeLiquidItemId(node);
        return !string.IsNullOrEmpty(fallback) && node.CacheItems.TryGetValue(fallback, out var avail) && avail > 0
            ? (fallback, avail)
            : (null, 0);
    }

    private static bool TryResolvePowerPoleComponentId(FactoryNodeRecord node, out uint powerPoleComId)
    {
        var baseId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;
        if (IsHubNodeType(node.NodeType))
        {
            powerPoleComId = baseId + 2u;
            return true;
        }

        if (node.NodeType is NodeTypePowerPole or NodeTypePowerDiffuser)
        {
            powerPoleComId = baseId;
            return true;
        }

        powerPoleComId = 0u;
        return false;
    }

    private static bool HasAnyWireOnNode(FactoryChapterState chapter, FactoryNodeRecord node)
    {
        var minCom = (ulong)node.PrimaryComponentId;
        var maxComExclusive = GetEffectiveComponentEndExclusive(chapter, node);
        foreach (var w in chapter.Wires)
        {
            if ((w.FromComId >= minCom && w.FromComId < maxComExclusive) ||
                (w.ToComId >= minCom && w.ToComId < maxComExclusive))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasWireBetweenNodes(
        FactoryChapterState chapter,
        FactoryNodeRecord nodeA,
        uint comA,
        FactoryNodeRecord nodeB,
        uint comB)
    {
        var minA = (ulong)nodeA.PrimaryComponentId;
        var maxA = GetEffectiveComponentEndExclusive(chapter, nodeA);
        var minB = (ulong)nodeB.PrimaryComponentId;
        var maxB = GetEffectiveComponentEndExclusive(chapter, nodeB);

        foreach (var w in chapter.Wires)
        {
            if ((w.FromComId == comA && w.ToComId == comB) ||
                (w.FromComId == comB && w.ToComId == comA))
            {
                return true;
            }

            var fromInA = w.FromComId >= minA && w.FromComId < maxA;
            var toInB = w.ToComId >= minB && w.ToComId < maxB;
            var fromInB = w.FromComId >= minB && w.FromComId < maxB;
            var toInA = w.ToComId >= minA && w.ToComId < maxA;
            if ((fromInA && toInB) || (fromInB && toInA))
                return true;
        }

        return false;
    }

    private static int AutoConnectPowerPoleNode(
        FactoryChapterState chapter,
        AssetManager assets,
        FactoryNodeRecord placedNode,
        Dictionary<int, (List<FactoryWireRecord> Added, List<ulong> Removed)> wireChangesByMap)
    {
        if (placedNode.IsDeactive || !TryResolvePowerPoleComponentId(placedNode, out var placedComId))
            return 0;

        FactoryPowerPoleEntry? placedPole = null;
        if (!string.IsNullOrWhiteSpace(placedNode.TemplateId))
            assets.Extracted.FactoryPowerPoles.TryGetValue(placedNode.TemplateId, out placedPole);

        var addedCount = 0;
        foreach (var other in chapter.Nodes)
        {
            if (ReferenceEquals(other, placedNode) ||
                other.IsDeactive ||
                other.MapId != placedNode.MapId ||
                !TryResolvePowerPoleComponentId(other, out var otherComId))
            {
                continue;
            }

            FactoryPowerPoleEntry? otherPole = null;
            if (!string.IsNullOrWhiteSpace(other.TemplateId))
                assets.Extracted.FactoryPowerPoles.TryGetValue(other.TemplateId, out otherPole);

            var maxLen = 0f;
            if (placedPole is { AutoConnect: true, AutoConnectLength: > 0f })
                maxLen = Math.Max(maxLen, placedPole.AutoConnectLength);
            if (otherPole is { AutoConnect: true, AutoConnectLength: > 0f })
                maxLen = Math.Max(maxLen, otherPole.AutoConnectLength);

            if (maxLen <= 0f)
                continue;

            var dx = (long)placedNode.PosX - other.PosX;
            var dy = (long)placedNode.PosY - other.PosY;
            var dz = (long)placedNode.PosZ - other.PosZ;
            var distSq = (double)dx * dx + (double)dy * dy + (double)dz * dz;
            var limitSq = (double)maxLen * maxLen;
            if (distSq > limitSq + 1e-6)
                continue;

            if (HasWireBetweenNodes(chapter, placedNode, placedComId, other, otherComId))
                continue;

            var wireIndex = AllocateWireIndex(chapter);
            var wire = new FactoryWireRecord
            {
                Index = wireIndex,
                MapId = placedNode.MapId,
                FromComId = otherComId,
                ToComId = placedComId
            };
            chapter.Wires.Add(wire);
            GetWireChangeBucket(wireChangesByMap, placedNode.MapId).Added.Add(wire);
            addedCount++;
        }

        return addedCount;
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
