using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Comprehensive E2E tests covering all 30 expanded CS_FACTORY_OP sub-operations (53/53 total coverage):
/// GridBox storage ops, logistics/conveyor/cache-transport/battery ops, fluid conveyor/valve/reaction ops,
/// field utility/pending-batch/social/sign/ud-pipe/gas-mine/formation ops, NoItemConsume trainer behavior,
/// numeric/coordinate/NaN/Inf/overflow guards, and reconnect persistence.
/// </summary>
public sealed class FactoryOpsExpansionTests
{
    [Fact]
    public async Task FactoryOps_GridBoxLifecycle_BagDepotInnerMoveSplitAndReconnectPersistence()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_gridbox_e2e");
        const string uid = "facgb01";
        const string chapterId = "domain_2";
        const string itemA = "item_iron_bottle";
        const string itemB = "item_glass_bottle";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            uint storagerNodeId;
            uint gridBoxComId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

                // Seed depot & bag deterministically
                liveCtx.Player.ItemBag.BagGrids.Clear();
                liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = itemA, Count = 20 };
                liveCtx.Player.ItemBag.BagGrids[1] = new BagGridRecord { GridIndex = 1, Id = itemA, Count = 10 };
                liveCtx.Player.ItemBag.BagGrids[2] = new BagGridRecord { GridIndex = 2, Id = itemB, Count = 15 };
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)[itemA] = 120;
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)[itemB] = 40;

                // Place storager_1 (NodeType=13, capacity=6) -> immediately attaches GridBox & CacheTransport components
                var placeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_place",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "storager_1",
                        MapId = 1,
                        Position = new SCD_VEC3_INT { X = 10, Y = 0, Z = 10 }
                    }
                });
                var placeRet = placeMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, placeRet.RetCode);
                Assert.Equal(FACTORY_OP_TYPE.Place, placeRet.OpType);
                storagerNodeId = placeRet.Place.NodeId;

                var placedProto = placeMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == storagerNodeId);
                var gridBoxCom = Assert.Single(placedProto.Components, c => c.GridBox is not null);
                Assert.Equal(6, gridBoxCom.GridBox.Items.Count);
                gridBoxComId = gridBoxCom.ComponentId;

                // 1. MoveItemDepotToGridBox (Normal -> 1 stack = 50 into slot 0)
                var depToBoxMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_dep_normal",
                    ChapterId = chapterId,
                    MoveItemDepotToGridBox = new CSD_FACTORY_OP_MOVE_ITEM_DEPOT_TO_GRID_BOX
                    {
                        ItemId = itemA,
                        ComponentId = gridBoxComId,
                        GridBoxIndex = 0,
                        Mode = ITEM_MOVE_MODE.Normal
                    }
                });
                var depToBoxRet = depToBoxMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, depToBoxRet.RetCode);
                Assert.Equal(FACTORY_OP_TYPE.MoveItemDepotToGridBox, depToBoxRet.OpType);
                Assert.Contains(0, depToBoxRet.MoveItemDepotToGridBox.ToGridIndex);
                Assert.Equal(70, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)[itemA]);

                // 2. GridBoxInnerSplit: split 20 from slot 0 -> slot 1; reject negative/excess counts
                var badSplitRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_split_bad_neg",
                    ChapterId = chapterId,
                    GridBoxInnerSplit = new CSD_FACTORY_OP_GRID_BOX_INNER_SPLIT
                    {
                        ComponentId = gridBoxComId,
                        FromIndex = 0,
                        ToIndex = 1,
                        Count = -5
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, badSplitRet.RetCode);

                var badSplitOverflow = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_split_bad_over",
                    ChapterId = chapterId,
                    GridBoxInnerSplit = new CSD_FACTORY_OP_GRID_BOX_INNER_SPLIT
                    {
                        ComponentId = gridBoxComId,
                        FromIndex = 0,
                        ToIndex = 1,
                        Count = 999
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, badSplitOverflow.RetCode);

                var splitMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_split_ok",
                    ChapterId = chapterId,
                    GridBoxInnerSplit = new CSD_FACTORY_OP_GRID_BOX_INNER_SPLIT
                    {
                        ComponentId = gridBoxComId,
                        FromIndex = 0,
                        ToIndex = 1,
                        Count = 20
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, splitMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var splitCom = splitMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.GridBox is not null);
                Assert.Equal(30, splitCom.GridBox.Items[0].Count);
                Assert.Equal(20, splitCom.GridBox.Items[1].Count);

                // 3. MoveItemBagToGridBox: HalfGrid from bag[0] (20 -> 10) into slot 2; then 1:1 swap bag[2] (itemB=15) with slot 1 (itemA=20)
                var bagHalfMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_bag_half",
                    ChapterId = chapterId,
                    MoveItemBagToGridBox = new CSD_FACTORY_OP_MOVE_ITEM_BAG_TO_GRID_BOX
                    {
                        BagGridIndex = 0,
                        ComponentId = gridBoxComId,
                        GridBoxIndex = 2,
                        Mode = ITEM_MOVE_MODE.HalfGrid
                    }
                });
                var bagHalfRet = bagHalfMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, bagHalfRet.RetCode);
                Assert.Equal(10, liveCtx.Player.ItemBag.BagGrids[0].Count);
                var bagHalfCom = bagHalfMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.GridBox is not null);
                Assert.Equal(10, bagHalfCom.GridBox.Items[2].Count);

                var bagSwapMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_bag_swap",
                    ChapterId = chapterId,
                    MoveItemBagToGridBox = new CSD_FACTORY_OP_MOVE_ITEM_BAG_TO_GRID_BOX
                    {
                        BagGridIndex = 2,
                        ComponentId = gridBoxComId,
                        GridBoxIndex = 1,
                        Mode = ITEM_MOVE_MODE.Normal
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, bagSwapMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Equal(itemA, liveCtx.Player.ItemBag.BagGrids[2].Id);
                Assert.Equal(20, liveCtx.Player.ItemBag.BagGrids[2].Count);
                var swapCom = bagSwapMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.GridBox is not null);
                Assert.Equal(itemB, swapCom.GridBox.Items[1].Id);
                Assert.Equal(15, swapCom.GridBox.Items[1].Count);

                // 4. GridBoxInnerMove: merge slot 2 (itemA=10) into slot 0 (itemA=30) -> slot 0 becomes 40, slot 2 empty;
                //    then swap slot 0 (itemA=40) with slot 1 (itemB=15); reject out-of-range index 6
                var mergeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_inner_merge",
                    ChapterId = chapterId,
                    GridBoxInnerMove = new CSD_FACTORY_OP_GRID_BOX_INNER_MOVE
                    {
                        ComponentId = gridBoxComId,
                        FromIndex = 2,
                        ToIndex = 0
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, mergeMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var mergedCom = mergeMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.GridBox is not null);
                Assert.Equal(40, mergedCom.GridBox.Items[0].Count);
                Assert.Equal(0, mergedCom.GridBox.Items[2].Count);

                var innerSwapMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_inner_swap",
                    ChapterId = chapterId,
                    GridBoxInnerMove = new CSD_FACTORY_OP_GRID_BOX_INNER_MOVE
                    {
                        ComponentId = gridBoxComId,
                        FromIndex = 0,
                        ToIndex = 1
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, innerSwapMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var innerSwappedCom = innerSwapMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.GridBox is not null);
                Assert.Equal(itemB, innerSwappedCom.GridBox.Items[0].Id);
                Assert.Equal(15, innerSwappedCom.GridBox.Items[0].Count);
                Assert.Equal(itemA, innerSwappedCom.GridBox.Items[1].Id);
                Assert.Equal(40, innerSwappedCom.GridBox.Items[1].Count);

                var oobInnerMove = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_inner_oob",
                    ChapterId = chapterId,
                    GridBoxInnerMove = new CSD_FACTORY_OP_GRID_BOX_INNER_MOVE
                    {
                        ComponentId = gridBoxComId,
                        FromIndex = 0,
                        ToIndex = 6
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, oobInnerMove.RetCode);

                // 5. MoveItemGridBoxToBag: HalfGrid from slot 1 (itemA=40 -> 20 to bag[5])
                var boxToBagMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_to_bag",
                    ChapterId = chapterId,
                    MoveItemGridBoxToBag = new CSD_FACTORY_OP_MOVE_ITEM_GRID_BOX_TO_BAG
                    {
                        ComponentId = gridBoxComId,
                        GridBoxIndex = 1,
                        BagGridIndex = 5,
                        Mode = ITEM_MOVE_MODE.HalfGrid
                    }
                });
                var boxToBagRet = boxToBagMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, boxToBagRet.RetCode);
                Assert.Contains(5, boxToBagRet.MoveItemGridBoxToBag.ToGridIndex);
                Assert.Equal(20, liveCtx.Player.ItemBag.BagGrids[5].Count);

                // 6. MoveItemGridBoxToDepot: HalfGrid on slot 1 (20 -> 10 to depot, 10 remains in slot 1)
                var boxToDepMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gb_to_dep_half",
                    ChapterId = chapterId,
                    MoveItemGridBoxToDepot = new CSD_FACTORY_OP_MOVE_ITEM_GRID_BOX_TO_DEPOT
                    {
                        ComponentId = gridBoxComId,
                        GridBoxIndex = 1,
                        Mode = ITEM_MOVE_MODE.HalfGrid
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, boxToDepMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Equal(80, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)[itemA]);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 1001 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and verify GridBox persisted accurately in SC_FACTORY_SYNC_CHAPTER
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var chSync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                var syncedNode = chSync.Nodes.Single(n => n.NodeId == storagerNodeId);
                var syncedGb = syncedNode.Components.Single(c => c.GridBox is not null).GridBox;
                Assert.Equal(itemB, syncedGb.Items[0].Id);
                Assert.Equal(15, syncedGb.Items[0].Count);
                Assert.Equal(itemA, syncedGb.Items[1].Id);
                Assert.Equal(10, syncedGb.Items[1].Count);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task FactoryOps_LogisticsConveyorCacheTransportAndBattery_WorkEndToEndWithNoItemConsume()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_logistics_e2e");
        const string uid = "faclog01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var trainers = app.Services.GetRequiredService<TrainerStateStore>();

            uint powerStationNodeId;
            uint storagerNodeId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);

                // Place conveyor, storager_1, power_station_1
                var convPlace = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "log_place_conv",
                    ChapterId = chapterId,
                    PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                    {
                        TemplateId = "log_belt_1",
                        MapId = 1,
                        DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                        Points = { new SCD_VEC3_INT { X = 1, Y = 0, Z = 1 }, new SCD_VEC3_INT { X = 2, Y = 0, Z = 1 } }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                var convNodeId = convPlace.PlaceConveyor.NodeId[0];
                var convNode = chapter.Nodes.Single(n => n.NodeId == convNodeId);
                convNode.ConveyorItems = new Dictionary<int, FactoryGridSlotRecord>
                {
                    [0] = new() { Id = "item_iron_bottle", Count = 3 },
                    [1] = new() { Id = "item_glass_bottle", Count = 4 }
                };

                var storagerRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "log_place_storager",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "storager_1", MapId = 1, Position = new SCD_VEC3_INT { X = 5, Y = 0, Z = 5 } }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                storagerNodeId = storagerRet.Place.NodeId;
                var storagerNode = chapter.Nodes.Single(n => n.NodeId == storagerNodeId);

                var powerRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "log_place_power",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "power_station_1", MapId = 1, Position = new SCD_VEC3_INT { X = 8, Y = 0, Z = 8 } }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                powerStationNodeId = powerRet.Place.NodeId;
                var powerNode = chapter.Nodes.Single(n => n.NodeId == powerStationNodeId);

                // 1. MoveItemConveyorToBag: reject negative index, collect index 0, then collect all
                liveCtx.Player.ItemBag.BagGrids.Clear();
                var negConvRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "conv_neg",
                    ChapterId = chapterId,
                    MoveItemConveyorToBag = new CSD_FACTORY_OP_MOVE_ITEM_CONVEYOR_TO_BAG
                    {
                        ComponentId = convNode.PrimaryComponentId,
                        Index = -1,
                        All = false
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, negConvRet.RetCode);

                var conv0Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "conv_idx0",
                    ChapterId = chapterId,
                    MoveItemConveyorToBag = new CSD_FACTORY_OP_MOVE_ITEM_CONVEYOR_TO_BAG
                    {
                        ComponentId = convNode.PrimaryComponentId,
                        Index = 0,
                        All = false
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, conv0Msgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.False(convNode.ConveyorItems.ContainsKey(0));
                Assert.Equal(3, liveCtx.Player.ItemBag.BagGrids.Values.Where(g => g.Id == "item_iron_bottle").Sum(g => g.Count));

                var convAllMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "conv_all",
                    ChapterId = chapterId,
                    MoveItemConveyorToBag = new CSD_FACTORY_OP_MOVE_ITEM_CONVEYOR_TO_BAG
                    {
                        ComponentId = convNode.PrimaryComponentId,
                        All = true
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, convAllMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Empty(convNode.ConveyorItems);
                Assert.Equal(4, liveCtx.Player.ItemBag.BagGrids.Values.Where(g => g.Id == "item_glass_bottle").Sum(g => g.Count));

                // 2. MoveAllCacheOutItemToBag: test bag collect + full-bag overflow into FactoryDepot
                liveCtx.Player.ItemBag.BagGrids.Clear();
                for (var i = 0; i < 99; i++)
                    liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_proc_bomb_1", Count = 50 };
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).Remove("item_iron_bottle");
                storagerNode.CacheItems["item_iron_bottle"] = 65; // 50 fit into slot 99, 15 overflow to FactoryDepot

                var cacheAllMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "cache_all_out",
                    ChapterId = chapterId,
                    MoveAllCacheOutItemToBag = new CSD_FACTORY_OP_MOVE_ALL_CACHE_OUT_ITEM_TO_BAG
                    {
                        NodeId = storagerNodeId
                    }
                });
                var cacheAllRet = cacheAllMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, cacheAllRet.RetCode);
                Assert.Contains(99, cacheAllRet.MoveAllCacheOutItemToBag.ToGridIndex);
                Assert.Contains("item_iron_bottle", cacheAllRet.MoveAllCacheOutItemToBag.ToItemInDepot);
                Assert.Equal(50, liveCtx.Player.ItemBag.BagGrids[99].Count);
                Assert.Equal(15, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"]);
                Assert.Empty(storagerNode.CacheItems);

                // 3. CacheTransportEnable & CacheTransportTransfer
                var enableCtMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ct_enable",
                    ChapterId = chapterId,
                    CacheTransportEnable = new CSD_FACTORY_OP_CACHE_TRANSPORT_ENABLE
                    {
                        ComponentId = storagerNode.PrimaryComponentId,
                        Enable = true
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, enableCtMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var ctCom = enableCtMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.CacheTransport is not null).CacheTransport;
                Assert.True(ctCom.AutoTransport);

                // Empty transfer -> Success=false
                var emptyTransferRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ct_empty",
                    ChapterId = chapterId,
                    CacheTransportTransfer = new CSD_FACTORY_OP_CACHE_TRANSPORT_TRANSFER { ComponentId = storagerNode.PrimaryComponentId }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, emptyTransferRet.RetCode);
                Assert.False(emptyTransferRet.CacheTransportTransfer.Success);

                // Seed cache + gridbox items -> transfer drains both to FactoryDepot and reports Success=true
                storagerNode.CacheItems["item_glass_bottle"] = 7;
                storagerNode.GridBoxSlots = new Dictionary<int, FactoryGridSlotRecord>
                {
                    [0] = new() { Id = "item_glass_bottle", Count = 3 }
                };
                var prevGlassDepot = liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).GetValueOrDefault("item_glass_bottle");
                var transferMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ct_transfer",
                    ChapterId = chapterId,
                    CacheTransportTransfer = new CSD_FACTORY_OP_CACHE_TRANSPORT_TRANSFER { ComponentId = storagerNode.PrimaryComponentId }
                });
                var transferRet = transferMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, transferRet.RetCode);
                Assert.True(transferRet.CacheTransportTransfer.Success);
                Assert.Equal(prevGlassDepot + 10, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_glass_bottle"]);
                Assert.Empty(storagerNode.CacheItems);
                Assert.Empty(storagerNode.GridBoxSlots);

                // 4. QuickPutBattery: fails with no battery -> succeeds consuming from bag -> respects NoItemConsume
                liveCtx.Player.ItemBag.BagGrids.Clear();
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).Remove("item_proc_battery_1");
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).Remove("item_proc_battery_3");

                var noBattRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "batt_none",
                    ChapterId = chapterId,
                    QuickPutBattery = new CSD_FACTORY_OP_QUICK_PUT_BATTERY { ComId = powerNode.PrimaryComponentId }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, noBattRet.RetCode);

                liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_proc_battery_3", Count = 4 };
                var putBattMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "batt_put",
                    ChapterId = chapterId,
                    QuickPutBattery = new CSD_FACTORY_OP_QUICK_PUT_BATTERY { ComId = powerNode.PrimaryComponentId }
                });
                var putBattRet = putBattMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, putBattRet.RetCode);
                Assert.Contains(putBattRet.QuickPutBattery.CostItems, b => b.Id == "item_proc_battery_3" && b.Count == 4);
                Assert.False(liveCtx.Player.ItemBag.BagGrids.ContainsKey(0));
                var battCom = putBattMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.BatteryBurn is not null).BatteryBurn;
                Assert.Equal(200, battCom.EnergyLoaded); // 4 * 50

                // With NoItemConsume = true, bag battery count stays intact while still loading buffer
                liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_proc_battery_3", Count = 5 };
                trainers.Update(uid, s => s.NoItemConsume = true);
                var noConsumeBattRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "batt_noconsume",
                    ChapterId = chapterId,
                    QuickPutBattery = new CSD_FACTORY_OP_QUICK_PUT_BATTERY { ComId = powerNode.PrimaryComponentId }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, noConsumeBattRet.RetCode);
                Assert.Equal(5, liveCtx.Player.ItemBag.BagGrids[0].Count); // Not consumed!
                Assert.Equal(9, powerNode.CacheItems["item_proc_battery_3"]);
                trainers.Update(uid, s => s.NoItemConsume = false);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 1002 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and verify CacheTransport & BatteryBurn persisted
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var chSync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                Assert.True(chSync.Nodes.Single(n => n.NodeId == storagerNodeId).Components.Single(c => c.CacheTransport is not null).CacheTransport.AutoTransport);
                Assert.Equal(450, chSync.Nodes.Single(n => n.NodeId == powerStationNodeId).Components.Single(c => c.BatteryBurn is not null).BatteryBurn.EnergyLoaded);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task FactoryOps_FluidConveyorValvesAndFluidReaction_AllSevenOpsPersistAndBatchClose()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_valves_e2e");
        const string uid = "facvlv01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            uint fluidConvId;
            uint boxValveId;
            uint fluidValveId;
            uint mixPoolId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);

                // Place fluid conveyor, box valve, fluid valve, mix_pool_1
                fluidConvId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_place_fconv",
                    ChapterId = chapterId,
                    PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                    {
                        TemplateId = "log_pipe_1",
                        MapId = 2,
                        DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                        Points =
                        {
                            new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 },
                            new SCD_VEC3_INT { X = 5, Y = 0, Z = 0 }
                        }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single().PlaceConveyor.NodeId[0];

                boxValveId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_place_bvalve",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "log_box_valve_1", MapId = 2, Position = new SCD_VEC3_INT { X = 1, Y = 0, Z = 1 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                fluidValveId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_place_fvalve",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "log_fluid_valve_1", MapId = 2, Position = new SCD_VEC3_INT { X = 2, Y = 0, Z = 1 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                mixPoolId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_place_mix",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "mix_pool_1", MapId = 2, Position = new SCD_VEC3_INT { X = 4, Y = 0, Z = 4 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                var boxValveNode = chapter.Nodes.Single(n => n.NodeId == boxValveId);
                var fluidValveNode = chapter.Nodes.Single(n => n.NodeId == fluidValveId);
                var mixPoolNode = chapter.Nodes.Single(n => n.NodeId == mixPoolId);

                // 1. ReverseFluidConveyorDirection
                var revMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_rev_pipe",
                    ChapterId = chapterId,
                    ReverseFluidConveyorDirection = new CSD_FACTORY_OP_REVERSE_FLUID_CONVEYOR_DIRECTION { NodeId = fluidConvId }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, revMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var revNodeProto = revMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.Equal(-1, revNodeProto.Transform.Direction.X);
                Assert.Equal(5, revNodeProto.Transform.Position.X);
                Assert.Equal(5, revNodeProto.Transform.Mesh.Points[0].X);
                Assert.Equal(0, revNodeProto.Transform.Mesh.Points[1].X);

                // 2. SetValveItem, SetValveLimit, ResetValveRecord, SetValveSpeedLimit on both BoxValve & FluidValve
                var setItemMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_set_item",
                    ChapterId = chapterId,
                    SetValveItem = new CSD_FACTORY_OP_SET_VALVE_ITEM { ComId = boxValveNode.PrimaryComponentId, ItemId = "item_iron_bottle" }
                });
                Assert.Equal("item_iron_bottle", setItemMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.BoxValve is not null).BoxValve.SelectedItemId);

                var badLimRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_bad_lim",
                    ChapterId = chapterId,
                    SetValveLimit = new CSD_FACTORY_OP_SET_VALVE_LIMIT { ComId = boxValveNode.PrimaryComponentId, Enable = true, Limit = -10 }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, badLimRet.RetCode);

                var setLimMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_set_lim",
                    ChapterId = chapterId,
                    SetValveLimit = new CSD_FACTORY_OP_SET_VALVE_LIMIT { ComId = boxValveNode.PrimaryComponentId, Enable = true, Limit = 250 }
                });
                var bvProto = setLimMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.BoxValve is not null).BoxValve;
                Assert.True(bvProto.ValveEnable);
                Assert.Equal(250, bvProto.ValvePassed);

                // Seed CurrentPassed = 42, then ResetValveRecord -> 0
                boxValveNode.ValveState!.CurrentPassed = 42;
                var resetMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_reset",
                    ChapterId = chapterId,
                    ResetValveRecord = new CSD_FACTORY_OP_RESET_VALVE_RECORD { ComId = boxValveNode.PrimaryComponentId }
                });
                Assert.Equal(0, resetMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.BoxValve is not null).BoxValve.CurrentPassed);

                // SetValveSpeedLimit on both valves (and reject negative speed limit)
                var badSpeedRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_bad_speed",
                    ChapterId = chapterId,
                    SetValveSpeedLimit = new CSD_FACTORY_OP_SET_VALVE_SPEED_LIMIT { ComId = fluidValveNode.PrimaryComponentId, Enable = true, SpeedLimit = -1 }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, badSpeedRet.RetCode);

                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_speed_box",
                    ChapterId = chapterId,
                    SetValveSpeedLimit = new CSD_FACTORY_OP_SET_VALVE_SPEED_LIMIT { ComId = boxValveNode.PrimaryComponentId, Enable = true, SpeedLimit = 4 }
                });
                var fSpeedMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_speed_fluid",
                    ChapterId = chapterId,
                    SetValveSpeedLimit = new CSD_FACTORY_OP_SET_VALVE_SPEED_LIMIT { ComId = fluidValveNode.PrimaryComponentId, Enable = true, SpeedLimit = 8 }
                });
                var fvProto = fSpeedMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.FluidValve is not null).FluidValve;
                Assert.True(fvProto.SpeedLimitEnable);
                Assert.Equal(8, fvProto.SpeedLimitValue);

                // BatchCloseValveSpeedLimit filtered by NodeType=37 (BoxValve only) -> ModifiedCount = 1, FluidValve untouched
                var batchCloseBox = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_batch_close_box",
                    ChapterId = chapterId,
                    BatchCloseValveSpeedLimit = new CSD_FACTORY_OP_BATCH_CLOSE_VALVE_SPEED_LIMIT { SceneName = "", NodeType = 37 }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, batchCloseBox.RetCode);
                Assert.Equal(1, batchCloseBox.BatchCloseValveSpeedLimit.ModifiedCount);
                Assert.False(boxValveNode.ValveState.SpeedLimitEnable);
                Assert.True(fluidValveNode.ValveState!.SpeedLimitEnable);

                // 3. SetFluidReactionAutoClearCacheWhenAllBlock on mix_pool_1
                var reactMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "vlv_react_autoclear",
                    ChapterId = chapterId,
                    SetFluidReactionAutoClearCacheWhenAllBlock = new CSD_FACTORY_OP_SET_FLUID_REACTION_AUTO_CLEAR_CACHE_WHEN_ALL_BLOCK
                    {
                        ComId = mixPoolNode.PrimaryComponentId,
                        AutoClearCacheWhenAllBlock = true
                    }
                });
                Assert.True(reactMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.FluidReaction is not null).FluidReaction.AutoClearCacheWhenAllBlock);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 1003 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and verify persistence
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var chSync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);

                Assert.Equal(-1, chSync.Nodes.Single(n => n.NodeId == fluidConvId).Transform.Direction.X);
                var bv = chSync.Nodes.Single(n => n.NodeId == boxValveId).Components.Single(c => c.BoxValve is not null).BoxValve;
                Assert.Equal("item_iron_bottle", bv.SelectedItemId);
                Assert.Equal(250, bv.ValvePassed);
                Assert.False(bv.SpeedLimitEnable);

                var fv = chSync.Nodes.Single(n => n.NodeId == fluidValveId).Components.Single(c => c.FluidValve is not null).FluidValve;
                Assert.True(fv.SpeedLimitEnable);
                Assert.Equal(8, fv.SpeedLimitValue);

                Assert.True(chSync.Nodes.Single(n => n.NodeId == mixPoolId).Components.Single(c => c.FluidReaction is not null).FluidReaction.AutoClearCacheWhenAllBlock);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task FactoryOps_FieldUtilityPendingSocialUdPipeGasMineAndFormation_AllTwelveOpsPersist()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_utility_e2e");
        const string uid = "facutil01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var trainers = app.Services.GetRequiredService<TrainerStateStore>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();

            uint pole1Id, pole2Id, medicId, cannonId, signId, pipeLoaderId, pipeUnloaderId, stakeId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);

                pole1Id = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_pole1", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "travel_pole_1", MapId = 1, Position = new SCD_VEC3_INT { X = 10, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                pole2Id = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_pole2", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "travel_pole_1", MapId = 1, Position = new SCD_VEC3_INT { X = 20, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                medicId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_medic", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "battle_medic_1", MapId = 1, Position = new SCD_VEC3_INT { X = 30, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                cannonId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_cannon", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "battle_cannon_1", MapId = 1, Position = new SCD_VEC3_INT { X = 40, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                signId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_sign", ChapterId = chapterId,
                    PlaceSign = new CSD_FACTORY_OP_PLACE_SIGN
                    {
                        Place = new CSD_FACTORY_OP_PLACE { TemplateId = "marker_1", MapId = 1, Position = new SCD_VEC3_INT { X = 50, Y = 0, Z = 0 } },
                        SignParam = { 101, 202 }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single().PlaceSign.NodeId;

                pipeLoaderId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_ud1", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "udpipe_loader_1", MapId = 1, Position = new SCD_VEC3_INT { X = 60, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                pipeUnloaderId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_ud2", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "udpipe_unloader_1", MapId = 1, Position = new SCD_VEC3_INT { X = 70, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                stakeId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "u_stake", ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "magic_spawner_1", MapId = 1, Position = new SCD_VEC3_INT { X = 80, Y = 0, Z = 0 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                var pole1 = chapter.Nodes.Single(n => n.NodeId == pole1Id);
                var medic = chapter.Nodes.Single(n => n.NodeId == medicId);
                var cannon = chapter.Nodes.Single(n => n.NodeId == cannonId);
                var pipeLoader = chapter.Nodes.Single(n => n.NodeId == pipeLoaderId);
                var pipeUnloader = chapter.Nodes.Single(n => n.NodeId == pipeUnloaderId);

                // 1. SetTravelPoleDefaultNext (reject self & missing, accept pole2)
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "tp_self", ChapterId = chapterId,
                    SetTravelPoleDefaultNext = new CSD_FACTORY_OP_SET_TRAVEL_POLE_DEFAULT_NEXT { ComponentId = pole1.PrimaryComponentId, DefaultNext = pole1Id }
                })).OfType<SC_FACTORY_OP_RET>().Single().RetCode);

                var tpMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "tp_ok", ChapterId = chapterId,
                    SetTravelPoleDefaultNext = new CSD_FACTORY_OP_SET_TRAVEL_POLE_DEFAULT_NEXT { ComponentId = pole1.PrimaryComponentId, DefaultNext = pole2Id }
                });
                Assert.Equal(pole2Id, tpMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.TravelPole is not null).TravelPole.DefaultNext);

                // 2. UseHealTowerPoint & BattleRepair
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "heal_zero", ChapterId = chapterId,
                    UseHealTowerPoint = new CSD_FACTORY_OP_USE_HEAL_TOWER_POINT { ComponentId = medic.PrimaryComponentId, UseCount = 0 }
                })).OfType<SC_FACTORY_OP_RET>().Single().RetCode);

                var healRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "heal_35", ChapterId = chapterId,
                    UseHealTowerPoint = new CSD_FACTORY_OP_USE_HEAL_TOWER_POINT { ComponentId = medic.PrimaryComponentId, UseCount = 35 }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, healRet.RetCode);
                Assert.Equal(35u, healRet.UseHealTowerPoint.UsedCount);
                Assert.Equal(65u, medic.BattleState!.HealPointsCurrent);

                cannon.IsDeactive = true;
                cannon.BattleState = new FactoryBattleState { EnergyCurrent = 10, EnergyMax = 100, InOverloading = true, HealPointsCurrent = 0, HealPointsMax = 100 };
                var repairMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "btl_repair", ChapterId = chapterId,
                    BattleRepair = new CSD_FACTORY_OP_BATTLE_REPAIR { NodeId = cannonId }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, repairMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var repairedProto = repairMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.False(repairedProto.IsDeactive);
                var repairedBtl = repairedProto.Components.Single(c => c.Battle is not null).Battle;
                Assert.Equal(100, repairedBtl.EnergyCurrent);
                Assert.False(repairedBtl.InOverloading);

                // 3. BatchMove: reject NaN float and integer overflow atomically; then translate + rotate 90 deg
                var nanBatchRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bm_nan", ChapterId = chapterId,
                    BatchMove = new CSD_FACTORY_OP_BATCH_MOVE
                    {
                        RelatedPos = new CSD_FACTORY_AREA_RELATED_POS { AreaOffset = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 } },
                        MoveNodes =
                        {
                            new CSD_FACTORY_OP_BATCH_MOVE_NODE
                            {
                                NodeId = pole1Id,
                                InteractiveParam = new CSD_FACTORY_INTERACTIVE_PARAM { Position = new VECTOR { X = float.NaN, Y = 0, Z = 0 } }
                            }
                        }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, nanBatchRet.RetCode);
                Assert.Equal(10, pole1.PosX); // Unchanged!

                var overflowBatchRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bm_over", ChapterId = chapterId,
                    BatchMove = new CSD_FACTORY_OP_BATCH_MOVE
                    {
                        RelatedPos = new CSD_FACTORY_AREA_RELATED_POS { AreaOffset = new SCD_VEC3_INT { X = 50_000_000, Y = 0, Z = 0 } },
                        MoveNodes = { new CSD_FACTORY_OP_BATCH_MOVE_NODE { NodeId = pole1Id } }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, overflowBatchRet.RetCode);
                Assert.Equal(10, pole1.PosX);

                var bmMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bm_ok", ChapterId = chapterId,
                    BatchMove = new CSD_FACTORY_OP_BATCH_MOVE
                    {
                        RelatedPos = new CSD_FACTORY_AREA_RELATED_POS
                        {
                            AreaStartPos = new SCD_VEC3_INT { X = 10, Y = 0, Z = 0 },
                            AreaOffset = new SCD_VEC3_INT { X = 5, Y = 2, Z = 3 },
                            AreaRotate = new SCD_VEC3_INT { X = 0, Y = 90, Z = 0 }
                        },
                        MoveNodes =
                        {
                            new CSD_FACTORY_OP_BATCH_MOVE_NODE { NodeId = pole1Id },
                            new CSD_FACTORY_OP_BATCH_MOVE_NODE { NodeId = pole2Id }
                        }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, bmMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                // travel_pole_1 occupies 3x3 ([10..12, 0..2]); rotating 90 deg around (10,0,0) maps
                // [10..12, 0..2] -> [10..12, -2..0], + offset (5,2,3) -> min corner (15,2,1) and Dir (0,0,1) -> (1,0,0)!
                Assert.Equal((15, 2, 1), (pole1.PosX, pole1.PosY, pole1.PosZ));
                Assert.Equal((1, 0, 0), (pole1.DirX, pole1.DirY, pole1.DirZ));
                var pole2 = chapter.Nodes.Single(n => n.NodeId == pole2Id);
                // travel_pole_1 occupies 3x3 ([20..22, 0..2]); rel [10..12, 0..2] rotated 90 deg -> [0..2, -12..-10]
                // + start(10,0,0) + offset(5,2,3) -> min corner (15,2,-9) and Dir (1,0,0)!
                Assert.Equal((15, 2, -9), (pole2.PosX, pole2.PosY, pole2.PosZ));
                Assert.Equal((1, 0, 0), (pole2.DirX, pole2.DirY, pole2.DirZ));

                // 4. SubmitItemToPendingData & CancelOneBatchPending (reject unknown slot, clamp excess, cancel refund, full materialization + NoItemConsume)
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"] = 30;
                var unknownSlotRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "pend_unknown", ChapterId = chapterId,
                    SubmitItemToPendingData = new CSD_FACTORY_OP_SUBMIT_ITEM_TO_PENDING_DATA
                    {
                        SlotId = 99,
                        SubmitItems = { ["item_iron_bottle"] = 5 }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, unknownSlotRet.RetCode);
                Assert.Equal(30, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"]); // Zero consumption on unknown SlotId!

                chapter.PendingBatches[1] = new FactoryPendingBatchRecord
                {
                    SlotId = 1,
                    PreCostItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_iron_bottle"] = 20 },
                    Nodes =
                    [
                        new FactoryNodeRecord { TemplateId = "travel_pole_1", NodeType = 15, MapId = 1, PosX = 77, PosY = 0, PosZ = 77 }
                    ]
                };
                var subCancelMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "pend_sub1", ChapterId = chapterId,
                    SubmitItemToPendingData = new CSD_FACTORY_OP_SUBMIT_ITEM_TO_PENDING_DATA
                    {
                        SlotId = 1,
                        SubmitItems = { ["item_iron_bottle"] = 12 }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, subCancelMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Single(subCancelMsgs.OfType<SC_FACTORY_MODIFY_PENDING_DATA>(), p => p.SlotId == 1 && p.PendingData is not null);
                Assert.Equal(18, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"]);

                var cancelMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "pend_cancel1", ChapterId = chapterId,
                    CancelOneBatchPending = new CSD_FACTORY_OP_CANCEL_ONE_BATCH_PENDING { SlotId = 1 }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, cancelMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Single(cancelMsgs.OfType<SC_FACTORY_MODIFY_PENDING_DATA>(), p => p.SlotId == 1 && p.PendingData is null);
                Assert.Equal(30, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"]); // Fully refunded!

                // Pre-seeded pending batch materializes node once pre-cost fulfilled (test with NoItemConsume=true)
                chapter.PendingBatches[2] = new FactoryPendingBatchRecord
                {
                    SlotId = 2,
                    PreCostItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_iron_bottle"] = 10 },
                    Nodes =
                    [
                        new FactoryNodeRecord { TemplateId = "travel_pole_2", NodeType = 15, MapId = 1, PosX = 99, PosY = 0, PosZ = 99 }
                    ]
                };
                trainers.Update(uid, s => s.NoItemConsume = true);
                var materializeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "pend_mat2", ChapterId = chapterId,
                    SubmitItemToPendingData = new CSD_FACTORY_OP_SUBMIT_ITEM_TO_PENDING_DATA
                    {
                        SlotId = 2,
                        SubmitItems = { ["item_iron_bottle"] = 10 }
                    }
                });
                trainers.Update(uid, s => s.NoItemConsume = false);
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, materializeMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Equal(30, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"]); // NoItemConsume respected!
                Assert.False(chapter.PendingBatches.ContainsKey(2));
                Assert.Contains(chapter.Nodes, n => n.TemplateId == "travel_pole_2" && n.PosX == 99 && n.PosZ == 99);

                // Partial pending batch in slot 3 persists and hydrates into SC_FACTORY_SYNC_CHAPTER.PendingPlace on reconnect
                chapter.PendingBatches[3] = new FactoryPendingBatchRecord
                {
                    SlotId = 3,
                    PreCostItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_iron_bottle"] = 10 },
                    Nodes =
                    [
                        new FactoryNodeRecord { NodeId = 777, TemplateId = "travel_pole_1", NodeType = 15, MapId = 1, PosX = 42, PosY = 0, PosZ = 42 }
                    ]
                };
                var partialPendMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "pend_partial3", ChapterId = chapterId,
                    SubmitItemToPendingData = new CSD_FACTORY_OP_SUBMIT_ITEM_TO_PENDING_DATA
                    {
                        SlotId = 3,
                        SubmitItems = { ["item_iron_bottle"] = 4 }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, partialPendMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var partialPendMod = Assert.Single(partialPendMsgs.OfType<SC_FACTORY_MODIFY_PENDING_DATA>(), p => p.SlotId == 3);
                Assert.Equal(6, partialPendMod.PendingData.PreCostItems["item_iron_bottle"]);

                // 5. SetSocialLike & SubmitReportSign
                var likeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "soc_like", ChapterId = chapterId,
                    SetSocialLike = new CSD_FACTORY_OP_SET_SOCIAL_LIKE { NodeId = signId }
                });
                Assert.Equal(1UL, likeMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.SocialValue is not null).SocialValue.Like);

                var repRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "soc_report", ChapterId = chapterId,
                    SubmitReportSign = new CSD_FACTORY_OP_SUBMIT_REPORT_SIGN { NodeId = signId, Reason = { "spam" }, Content = "test report" }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, repRet.RetCode);
                Assert.Contains((ulong)signId, liveCtx.Player.Factory.ReportedSignNodeIds);

                // 6. AddUdPipeConn & DelUdPipeConn
                var addUdMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ud_add", ChapterId = chapterId,
                    AddUdPipeConn = new CSD_FACTORY_OP_ADD_UD_PIPE_CONNECTION { FromComId = pipeLoader.PrimaryComponentId, ToComId = pipeUnloader.PrimaryComponentId }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, addUdMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Equal((ulong)FactoryHandlers.ResolveUdPipeComponentId(pipeUnloader), pipeLoader.UdPipeConnComId);
                Assert.Equal((ulong)FactoryHandlers.ResolveUdPipeComponentId(pipeLoader), pipeUnloader.UdPipeConnComId);

                var delUdMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ud_del", ChapterId = chapterId,
                    DelUdPipeConn = new CSD_FACTORY_OP_DEL_UD_PIPE_CONNECTION { FromComId = pipeLoader.PrimaryComponentId, ToComId = pipeUnloader.PrimaryComponentId }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, delUdMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Equal(0UL, pipeLoader.UdPipeConnComId);
                Assert.Equal(0UL, pipeUnloader.UdPipeConnComId);

                // Re-add UD pipe connection to verify persistence across reconnect
                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ud_add2", ChapterId = chapterId,
                    AddUdPipeConn = new CSD_FACTORY_OP_ADD_UD_PIPE_CONNECTION { FromComId = pipeLoader.PrimaryComponentId, ToComId = pipeUnloader.PrimaryComponentId }
                });

                // 7. TakeOutFluidFromGasMine
                chapter.Nodes.Add(new FactoryNodeRecord
                {
                    NodeId = 888,
                    NodeType = 50,
                    TemplateId = "gas_pump_1",
                    InstKey = "888",
                    SelectedItemId = "item_gas_xiranite",
                    PrimaryComponentId = 8880
                });
                liveCtx.Player.ItemBag.BagGrids.Clear();
                liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_copper_jar", Count = 6 };

                var badGasRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gas_bad", ChapterId = chapterId,
                    TakeOutFluidFromGasMine = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_GAS_MINE
                    {
                        GasPointShortId = -1,
                        BottleItems = { new ITEM_BUNDLE { Id = "item_copper_jar", Count = 1 } }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, badGasRet.RetCode);

                var gasMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "gas_ok", ChapterId = chapterId,
                    TakeOutFluidFromGasMine = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_GAS_MINE
                    {
                        GasPointShortId = 888,
                        BottleItems = { new ITEM_BUNDLE { Id = "item_copper_jar", Count = 4 } }
                    }
                });
                var gasRet = gasMsgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, gasRet.RetCode);
                Assert.Equal(RET_FLUID_WITH_GAS_BODY.Ok, gasRet.TakeOutFluidFromGasMine.Ret);
                Assert.Contains(gasRet.TakeOutFluidFromGasMine.CostJarItems, b => b.Id == "item_copper_jar" && b.Count == 4);
                Assert.Contains(gasRet.TakeOutFluidFromGasMine.GainJarGasItems, b => b.Id == "item_gasjar_copper_gas_xiranite" && b.Count == 4);

                // 8. SetFormation (valid + out-of-range slot guard)
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "form_bad", ChapterId = chapterId,
                    SetFormation = new CSD_FACTORY_OP_SET_FORMATION
                    {
                        NodeId = stakeId,
                        Slots = { new CSD_FACTORY_OP_SET_FORMATION_SLOT { SlotIndex = -1, FormationId = "form_a" } }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single().RetCode);

                var formMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "form_ok", ChapterId = chapterId,
                    SetFormation = new CSD_FACTORY_OP_SET_FORMATION
                    {
                        NodeId = stakeId,
                        Slots =
                        {
                            new CSD_FACTORY_OP_SET_FORMATION_SLOT { SlotIndex = 0, FormationId = "formation_heng_1" },
                            new CSD_FACTORY_OP_SET_FORMATION_SLOT { SlotIndex = 2, FormationId = "formation_hui_1" }
                        }
                    }
                });
                var stakeCom = formMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components.Single(c => c.FormationStake is not null).FormationStake;
                Assert.Equal(["formation_heng_1", "", "formation_hui_1"], stakeCom.SelectedFormationIds);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 1004 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Verify persisted save + reconnect chapter sync
            var saved = await store.LoadOrCreateAsync(uid, assets);
            Assert.Contains((ulong)signId, saved.Factory.ReportedSignNodeIds);

            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var chSync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);

                Assert.Equal(pole2Id, chSync.Nodes.Single(n => n.NodeId == pole1Id).Components.Single(c => c.TravelPole is not null).TravelPole.DefaultNext);
                Assert.Equal(1UL, chSync.Nodes.Single(n => n.NodeId == signId).Components.Single(c => c.SocialValue is not null).SocialValue.Like);
                Assert.Equal([101, 202], chSync.Nodes.Single(n => n.NodeId == signId).Components.Single(c => c.Sign is not null).Sign.SignId);
                Assert.True(chSync.Nodes.Single(n => n.NodeId == pipeLoaderId).Components.Single(c => c.UdPipe is not null).UdPipe.ConnComId > 0);
                Assert.Equal(["formation_heng_1", "", "formation_hui_1"], chSync.Nodes.Single(n => n.NodeId == stakeId).Components.Single(c => c.FormationStake is not null).FormationStake.SelectedFormationIds);

                // Verify partial pending batch slot 3 hydrated into SC_FACTORY_SYNC_CHAPTER.PendingPlace on reconnect
                var syncedPending3 = Assert.Single(chSync.PendingPlace.PendingPlaceInfo, p => p.SlotId == 3);
                Assert.Equal(6, syncedPending3.PreCostItems["item_iron_bottle"]);
                var syncedPendingNode = Assert.Single(syncedPending3.Nodes);
                Assert.Equal("travel_pole_1", syncedPendingNode.TemplateId);
                Assert.Equal(42, syncedPendingNode.Transform.Position.X);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task FactoryOps_EdgeCases_FullStorageGuardsDismantleRefundGasPartialAndSceneFilter()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_edge_e2e");
        const string uid = "facedge01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var trainers = app.Services.GetRequiredService<TrainerStateStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);

            // 1. Place / MoveNode reject NaN/Inf InteractiveParam and extreme coordinate overflow
            Assert.Equal(FACTORY_OP_RET_CODE.Fail, (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_place_nan", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "storager_1",
                    MapId = 1,
                    InteractiveParam = new CSD_FACTORY_INTERACTIVE_PARAM
                    {
                        Position = new VECTOR { X = float.PositiveInfinity, Y = 0, Z = 0 }
                    }
                }
            })).OfType<SC_FACTORY_OP_RET>().Single().RetCode);

            Assert.Equal(FACTORY_OP_RET_CODE.Fail, (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_place_oob", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "storager_1",
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 20_000_000, Y = 0, Z = 0 }
                }
            })).OfType<SC_FACTORY_OP_RET>().Single().RetCode);

            // 2. Full-box & full-bag zero-loss guards + BatchItemId(-1) drain + Dismantle refund
            var stId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_place_st", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "storager_1", MapId = 1, Position = new SCD_VEC3_INT { X = 1, Y = 0, Z = 1 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var stNode = chapter.Nodes.Single(n => n.NodeId == stId);

            // Fill all 6 storager slots to cap (50 each) with item_proc_bomb_1
            stNode.GridBoxSlots = new Dictionary<int, FactoryGridSlotRecord>();
            for (var i = 0; i < 6; i++)
                stNode.GridBoxSlots[i] = new FactoryGridSlotRecord { Id = "item_proc_bomb_1", Count = 50 };

            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_iron_bottle", Count = 10 };
            var fullBoxRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_fullbox", ChapterId = chapterId,
                MoveItemBagToGridBox = new CSD_FACTORY_OP_MOVE_ITEM_BAG_TO_GRID_BOX
                {
                    BagGridIndex = 0,
                    ComponentId = stNode.PrimaryComponentId,
                    GridBoxIndex = -1,
                    Mode = ITEM_MOVE_MODE.Normal
                }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Fail, fullBoxRet.RetCode);
            Assert.Equal(10, liveCtx.Player.ItemBag.BagGrids[0].Count); // Zero loss!

            // Fill all 100 bag slots -> MoveItemGridBoxToBag must fail with zero loss
            for (var i = 0; i < 100; i++)
                liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_iron_bottle", Count = 50 };
            var fullBagRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_fullbag", ChapterId = chapterId,
                MoveItemGridBoxToBag = new CSD_FACTORY_OP_MOVE_ITEM_GRID_BOX_TO_BAG
                {
                    ComponentId = stNode.PrimaryComponentId,
                    GridBoxIndex = 0,
                    BagGridIndex = -1,
                    Mode = ITEM_MOVE_MODE.Normal
                }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Fail, fullBagRet.RetCode);
            Assert.Equal(50, stNode.GridBoxSlots[0].Count);

            // BatchItemId(-1) drains all 6 slots (300 bombs) to FactoryDepot
            var prevBombs = liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).GetValueOrDefault("item_proc_bomb_1");
            var drainRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_drain", ChapterId = chapterId,
                MoveItemGridBoxToDepot = new CSD_FACTORY_OP_MOVE_ITEM_GRID_BOX_TO_DEPOT
                {
                    ComponentId = stNode.PrimaryComponentId,
                    GridBoxIndex = -1,
                    Mode = ITEM_MOVE_MODE.BatchItemId
                }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, drainRet.RetCode);
            Assert.Empty(stNode.GridBoxSlots);
            Assert.Equal(prevBombs + 300, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_proc_bomb_1"]);

            // Put items back into GridBoxSlots + link UD pipe, then Dismantle(itemBackToDepot=true) -> items refunded & peer detached
            stNode.GridBoxSlots[0] = new FactoryGridSlotRecord { Id = "item_glass_bottle", Count = 11 };
            var udPeerId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_udpeer", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "udpipe_unloader_1", MapId = 1, Position = new SCD_VEC3_INT { X = 2, Y = 0, Z = 2 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var udPeer = chapter.Nodes.Single(n => n.NodeId == udPeerId);
            await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_udlink", ChapterId = chapterId,
                AddUdPipeConn = new CSD_FACTORY_OP_ADD_UD_PIPE_CONNECTION { FromComId = stNode.PrimaryComponentId, ToComId = udPeer.PrimaryComponentId }
            });
            var prevGlass = liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).GetValueOrDefault("item_glass_bottle");
            await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_dismantle", ChapterId = chapterId,
                Dismantle = new CSD_FACTORY_OP_DISMANTLE { NodeId = stId, ItemBackToDepot = true }
            });
            Assert.Equal(prevGlass + 11, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_glass_bottle"]);
            Assert.Equal(0UL, udPeer.UdPipeConnComId);

            // 3. TakeOutFluidFromGasMine PartialByBag + NoItemConsume
            liveCtx.Player.ItemBag.BagGrids.Clear();
            for (var i = 0; i < 98; i++)
                liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_proc_bomb_1", Count = 50 };
            liveCtx.Player.ItemBag.BagGrids[98] = new BagGridRecord { GridIndex = 98, Id = "item_gasjar_copper_gas_copper", Count = 48 };
            liveCtx.Player.ItemBag.BagGrids[99] = new BagGridRecord { GridIndex = 99, Id = "item_copper_jar", Count = 10 };

            var partialGasRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_gas_partial", ChapterId = chapterId,
                TakeOutFluidFromGasMine = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_GAS_MINE
                {
                    GasPointShortId = 1,
                    BottleItems = { new ITEM_BUNDLE { Id = "item_copper_jar", Count = 5 } }
                }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, partialGasRet.RetCode);
            Assert.Equal(RET_FLUID_WITH_GAS_BODY.PartialByBag, partialGasRet.TakeOutFluidFromGasMine.Ret);
            Assert.Equal(50, liveCtx.Player.ItemBag.BagGrids[98].Count);
            Assert.Equal(8, liveCtx.Player.ItemBag.BagGrids[99].Count);

            // 4. UseHealTowerPoint clamping + exhaustion + NoItemConsume
            var medicId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_medic", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "battle_medic_1", MapId = 1, Position = new SCD_VEC3_INT { X = 3, Y = 0, Z = 3 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var medic = chapter.Nodes.Single(n => n.NodeId == medicId);
            medic.BattleState = new FactoryBattleState { HealPointsCurrent = 12, HealPointsMax = 100 };

            trainers.Update(uid, s => s.NoItemConsume = true);
            var ncHeal = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_heal_nc", ChapterId = chapterId,
                UseHealTowerPoint = new CSD_FACTORY_OP_USE_HEAL_TOWER_POINT { ComponentId = medic.PrimaryComponentId, UseCount = 5 }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(5u, ncHeal.UseHealTowerPoint.UsedCount);
            Assert.Equal(12u, medic.BattleState.HealPointsCurrent);
            trainers.Update(uid, s => s.NoItemConsume = false);

            var clampHeal = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_heal_clamp", ChapterId = chapterId,
                UseHealTowerPoint = new CSD_FACTORY_OP_USE_HEAL_TOWER_POINT { ComponentId = medic.PrimaryComponentId, UseCount = 50 }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, clampHeal.RetCode);
            Assert.Equal(12u, clampHeal.UseHealTowerPoint.UsedCount);
            Assert.Equal(0u, medic.BattleState.HealPointsCurrent);

            var emptyHeal = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_heal_empty", ChapterId = chapterId,
                UseHealTowerPoint = new CSD_FACTORY_OP_USE_HEAL_TOWER_POINT { ComponentId = medic.PrimaryComponentId, UseCount = 1 }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Fail, emptyHeal.RetCode);

            // 5. BatchPlace with Valve/Reaction/Sign/FormationStake component configs + SceneName-filtered BatchCloseValveSpeedLimit
            var bpMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_batch_place", ChapterId = chapterId,
                BatchPlace = new CSD_FACTORY_OP_BATCH_PLACE
                {
                    MapId = 2,
                    Nodes =
                    {
                        new CSD_BATCH_PLACE_NODE
                        {
                            TemplateId = "log_box_valve_1",
                            Position = new SCD_VEC3_INT { X = 11, Y = 0, Z = 11 },
                            Coms =
                            {
                                new CSD_BATCH_PLACE_COM
                                {
                                    BoxValve = new CSD_BATCH_PLACE_BOX_VALVE
                                    {
                                        SelectedItemId = "item_iron_bottle",
                                        ValveEnable = true,
                                        ValvePassed = 100,
                                        SpeedLimitEnable = true,
                                        SpeedLimit = 3
                                    }
                                }
                            }
                        },
                        new CSD_BATCH_PLACE_NODE
                        {
                            TemplateId = "mix_pool_1",
                            Position = new SCD_VEC3_INT { X = 12, Y = 0, Z = 12 },
                            Coms =
                            {
                                new CSD_BATCH_PLACE_COM
                                {
                                    FluidReaction = new CSD_BATCH_PLACE_FLUID_REACTION { AutoClearCacheWhenAllBlock = true }
                                }
                            }
                        }
                    }
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, bpMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
            var bpNodes = bpMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes;
            Assert.Equal(2, bpNodes.Count);
            Assert.True(bpNodes.Single(n => n.TemplateId == "log_box_valve_1").Components.Single(c => c.BoxValve is not null).BoxValve.SpeedLimitEnable);
            Assert.True(bpNodes.Single(n => n.TemplateId == "mix_pool_1").Components.Single(c => c.FluidReaction is not null).FluidReaction.AutoClearCacheWhenAllBlock);

            // Unknown non-empty SceneName must NOT match any scene (ModifiedCount == 0, valve stays enabled)
            var unknownSceneClose = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_close_unknown", ChapterId = chapterId,
                BatchCloseValveSpeedLimit = new CSD_FACTORY_OP_BATCH_CLOSE_VALVE_SPEED_LIMIT { SceneName = "nonexistent_scene_xyz", NodeType = 0 }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, unknownSceneClose.RetCode);
            Assert.Equal(0, unknownSceneClose.BatchCloseValveSpeedLimit.ModifiedCount);
            Assert.True(chapter.Nodes.Single(n => n.TemplateId == "log_box_valve_1").ValveState!.SpeedLimitEnable);

            // SceneName="1" (mapId=1) does NOT close mapId=2 valve; SceneName="2" (mapId=2) DOES!
            var missClose = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_close_m1", ChapterId = chapterId,
                BatchCloseValveSpeedLimit = new CSD_FACTORY_OP_BATCH_CLOSE_VALVE_SPEED_LIMIT { SceneName = "1", NodeType = 0 }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(0, missClose.BatchCloseValveSpeedLimit.ModifiedCount);

            var hitClose = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "edge_close_m2", ChapterId = chapterId,
                BatchCloseValveSpeedLimit = new CSD_FACTORY_OP_BATCH_CLOSE_VALVE_SPEED_LIMIT { SceneName = "2", NodeType = 0 }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(1, hitClose.BatchCloseValveSpeedLimit.ModifiedCount);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task FactoryOps_All53OneofCases_NeverReturnUnknownOpTypeAndInferNonNoneOpType()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_all53_cov");
        const string uid = "facall53";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);

            var allCases = Enum.GetValues<CS_FACTORY_OP.OpPayloadOneofCase>()
                .Where(c => c != CS_FACTORY_OP.OpPayloadOneofCase.None)
                .ToArray();
            Assert.Equal(53, allCases.Length);

            var propsByName = typeof(CS_FACTORY_OP).GetProperties()
                .ToDictionary(p => p.Name, StringComparer.Ordinal);

            foreach (var payloadCase in allCases)
            {
                var req = new CS_FACTORY_OP
                {
                    Index = $"cov_{payloadCase}",
                    OpType = FACTORY_OP_TYPE.None, // Force server InferOpType verification!
                    ChapterId = "domain_2"
                };

                var prop = propsByName[payloadCase.ToString()];
                prop.SetValue(req, Activator.CreateInstance(prop.PropertyType));

                var msgs = await SendOpAndCollectAsync(client, req);
                var ret = msgs.OfType<SC_FACTORY_OP_RET>().Single();
                Assert.NotEqual(FACTORY_OP_RET_CODE.UnknownOpType, ret.RetCode);
                Assert.NotEqual(FACTORY_OP_TYPE.None, ret.OpType);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    private static async Task<List<IMessage>> SendOpAndCollectAsync(HeadlessClient client, CS_FACTORY_OP req)
    {
        await client.SendAsync(req);
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var item = await client.ReadNextAsync(deadline - DateTime.UtcNow);
            if (item is null)
                throw new InvalidOperationException("Connection closed while waiting for SC_FACTORY_OP_RET.");
            collected.Add(item.Value.Message);
            if (item.Value.Message is SC_FACTORY_OP_RET)
                return collected;
        }
        throw new TimeoutException("Timed out waiting for SC_FACTORY_OP_RET.");
    }

    private static ServerOptions CreateOptions(int confPort, int gamePort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = false
    };

    private static (int Port1, int Port2) ReserveTwoDistinctPorts()
    {
        var p1 = TestPaths.ReserveFreePort();
        var p2 = TestPaths.ReserveFreePort();
        while (p2 == p1)
            p2 = TestPaths.ReserveFreePort();
        return (p1, p2);
    }

    private static void DeleteTempDir(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
