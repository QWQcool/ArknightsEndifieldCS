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
    private const int MaxQuickbarSlotIndex = 63;
    private const int MaxCraftMultiplier = 100_000;
    private const uint ComponentIdStride = 10;

    private const string DefaultLiquidWaterId = "item_liquid_water";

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
    private readonly ILogger<FactoryHandlers> _logger;

    public FactoryHandlers(InventoryService inventory, ILogger<FactoryHandlers> logger)
    {
        _inventory = inventory;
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
        var powerChanged = false;
        var stateMutated = false;

        switch (req.OpPayloadCase)
        {
            case CS_FACTORY_OP.OpPayloadOneofCase.Place:
            {
                var p = req.Place;
                if (string.IsNullOrWhiteSpace(p.TemplateId))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "TemplateId is required.";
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
                if (string.IsNullOrWhiteSpace(p.TemplateId))
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = "TemplateId is required for conveyor.";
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
                if (p is null || string.IsNullOrWhiteSpace(p.TemplateId))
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
                foreach (var item in bp.Nodes)
                {
                    if (string.IsNullOrWhiteSpace(item.TemplateId)) continue;
                    string? mode = null;
                    string? selectedItem = null;
                    foreach (var com in item.Coms)
                    {
                        if (com.FormulaMan is not null && !string.IsNullOrWhiteSpace(com.FormulaMan.CurMode))
                            mode = com.FormulaMan.CurMode;
                        if (com.Selector is not null && !string.IsNullOrWhiteSpace(com.Selector.SelectedItemId))
                            selectedItem = com.Selector.SelectedItemId;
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

                    chapter.Nodes.Add(node);
                    modifiedNodes.Add(node);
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
                var removed = await DismantleSingleNodeAsync(
                    ctx, chapter, chapterId, d.NodeId, d.ItemBackToDepot, removedNodeIds, wireChangesByMap, ct);
                if (!removed)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Node {d.NodeId} not found.";
                }
                else
                {
                    powerChanged = true;
                    stateMutated = true;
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
                        removedNodeIds, wireChangesByMap, ct))
                    {
                        anyRemoved = true;
                    }
                }

                foreach (var conv in b.DismantleConveyors)
                {
                    if (await DismantleSingleNodeAsync(
                        ctx, chapter, chapterId, conv.NodeId, conv.ItemBackToDepot || b.ItemBackToDepot,
                        removedNodeIds, wireChangesByMap, ct))
                    {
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
                var removed = await DismantleSingleNodeAsync(
                    ctx, chapter, chapterId, d.NodeId, d.ItemBackToDepot, removedNodeIds, wireChangesByMap, ct);
                if (!removed)
                {
                    ret.RetCode = FACTORY_OP_RET_CODE.Fail;
                    ret.ErrMessage = $"Conveyor node {d.NodeId} not found.";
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
                var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == m.NodeId);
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
            foreach (var n in modifiedNodes)
                modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(n, !isStopped));
            modNodes.RemoveNodes.AddRange(removedNodeIds);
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

            // Update chapter battery storage when net power is negative or positive
            if (powerCost > powerGen)
            {
                chapter.PowerSaveCurrent = Math.Max(0L, chapter.PowerSaveCurrent - (powerCost - powerGen));
            }
            else if (powerGen > powerCost && chapter.PowerSaveCurrent < PowerSaveMax)
            {
                chapter.PowerSaveCurrent = Math.Min(PowerSaveMax, chapter.PowerSaveCurrent + (powerGen - powerCost));
            }

            if (completedThisRound == 0)
                break;
        }

        var powerSaveChanged = chapter.PowerSaveCurrent != initialPowerSave;
        if (liveCtx is not null && (totalCompletedRounds > 0 || powerSaveChanged))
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
                    modNodes.Nodes.Add(LoginSyncService.BuildFactoryNodeProto(n, !stoppedNow));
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

        var node = new FactoryNodeRecord
        {
            NodeId = nodeId,
            NodeType = nodeType,
            TemplateId = templateId,
            MapId = resolvedMapId,
            PosX = position?.X ?? 0,
            PosY = position?.Y ?? 0,
            PosZ = position?.Z ?? 0,
            DirX = direction?.X ?? 0,
            DirY = direction?.Y ?? 0,
            DirZ = direction?.Z ?? 0,
            IsDeactive = false,
            PowerCost = powerCost,
            PowerGen = powerGen,
            PrimaryComponentId = primaryComId
        };

        if (!string.IsNullOrEmpty(producerMode))
            ApplyProducerMode(node, assets, producerMode);

        return node;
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
        CS_FACTORY_OP.OpPayloadOneofCase.TakeOutFluidFromLiquidBody => FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody,
        CS_FACTORY_OP.OpPayloadOneofCase.PutInFluidToLiquidBody => FACTORY_OP_TYPE.PutInFluidToLiquidBody,
        CS_FACTORY_OP.OpPayloadOneofCase.FillingFluidComWithBag => FACTORY_OP_TYPE.FillingFluidComWithBag,
        CS_FACTORY_OP.OpPayloadOneofCase.FillingFluidComWithDepot => FACTORY_OP_TYPE.FillingFluidComWithDepot,
        _ => FACTORY_OP_TYPE.None
    };

    private async Task<bool> DismantleSingleNodeAsync(
        PlayerSessionContext ctx,
        FactoryChapterState chapter,
        string chapterId,
        uint nodeId,
        bool returnCacheToDepot,
        List<uint> removedNodeIds,
        Dictionary<int, (List<FactoryWireRecord> Added, List<ulong> Removed)> wireChangesByMap,
        CancellationToken ct)
    {
        var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == nodeId);
        if (node is null)
            return false;

        if (returnCacheToDepot && node.CacheItems.Count > 0)
        {
            foreach (var (itemId, count) in node.CacheItems)
            {
                if (count > 0)
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, count, ct);
            }
            node.CacheItems.Clear();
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
        return true;
    }

    private static bool IsHubNodeType(int nodeType) => nodeType is 3 or 22 or 55;

    private static uint GetComponentSpan(int nodeType) => IsHubNodeType(nodeType) ? 20u : ComponentIdStride;

    private static FactoryNodeRecord? FindNodeByComponentOrNodeId(FactoryChapterState chapter, uint id) =>
        chapter.Nodes.FirstOrDefault(n =>
            (id >= n.PrimaryComponentId && id < n.PrimaryComponentId + GetComponentSpan(n.NodeType)) ||
            n.NodeId == id);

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
        node.CacheItems[itemId] = node.CacheItems.GetValueOrDefault(itemId) + count;
    }

    private static void RemoveFromNodeCache(FactoryNodeRecord node, string itemId, int count)
    {
        if (count <= 0 || !node.CacheItems.TryGetValue(itemId, out var cur)) return;
        var next = cur - count;
        if (next <= 0)
            node.CacheItems.Remove(itemId);
        else
            node.CacheItems[itemId] = next;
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
        foreach (var idx in bag.BagGrids.Keys.OrderBy(k => k).ToList())
        {
            if (remaining <= 0)
                break;

            var grid = bag.BagGrids[idx];
            if (grid.Count <= 0 || !string.Equals(grid.Id, itemId, StringComparison.Ordinal))
                continue;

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
