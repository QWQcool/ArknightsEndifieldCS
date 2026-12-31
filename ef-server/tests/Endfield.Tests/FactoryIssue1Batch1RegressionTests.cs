using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Comprehensive 1.7.2 regression suite for GitHub Issue #1 Batch 1:
/// - §1.1 Soil (ComponentType = 40, ComponentPos = 121) in node sync &amp; SC_FACTORY_MODIFY_CHAPTER_COMPONENTS delta
/// - §1.2 miner_4 WaterCollector (NodeType = 36, Type = 39, Pos = 106, CacheFluidIn1 = 46, CacheOut1 = 51) &amp; legacy save self-heal
/// - §1.3 Producer multi-slot caches (41..44, 46..49, 51..54, 56..59), FormulaMan (Type = 9, Pos = 18), stride >= 24, slot cache moves
/// - §2.2 Conveyor 180° U-turn apex sanitization in live PlaceConveyor, BatchPlace, and CS_FACTORY_SAVE_BLUE_PRINT
/// - §2.3 gas_pump_1 GasCollector (Type = 54, Pos = 107) + CacheOut1 (Type = 5, Pos = 51) without FluidContainer (34 / 56) + 1000x progress
/// - §2.4 Power pole auto-wiring (power_diffuser_2 &lt;= 30m, power_pole_3 &lt;= 80m, manual power_diffuser_1 &amp; power_pole_2)
/// - §4 Full default component Type / Pos / NodeType enum coverage
/// </summary>
public sealed class FactoryIssue1Batch1RegressionTests
{
    private static readonly JsonSerializerOptions WriteJsonOpts = new()
    {
        WriteIndented = true
    };

    [Fact]
    public async Task Section1_1_Soil_EmitsComponentType40AndComponentPos121_OnPlaceDeltaAndChapterSync()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec1_1_soil");
        const string uid = "i1soil01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            uint soilNodeId;
            uint soilComId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                var placeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "soil_place",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "soil_1",
                        MapId = 85,
                        Position = new SCD_VEC3_INT { X = 12, Y = 0, Z = 12 }
                    }
                });
                soilNodeId = placeMsgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
                var placedSoil = placeMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == soilNodeId);

                Assert.Equal(35, placedSoil.NodeType);
                Assert.True(placedSoil.ComponentPos.TryGetValue(121, out soilComId));
                Assert.False(placedSoil.ComponentPos.ContainsKey(35));
                var soilCom = Assert.Single(placedSoil.Components, c => c.Soil is not null);
                Assert.Equal(40, soilCom.ComponentType);
                Assert.Equal(soilComId, soilCom.ComponentId);

                // Water & reclaim emit SC_FACTORY_MODIFY_CHAPTER_COMPONENTS delta with ComponentType == 40
                await client.SendAsync(new CS_FACTORY_SOIL_WATER
                {
                    ScopeName = 1,
                    ChapterId = chapterId,
                    NodeId = soilNodeId
                });
                var waterMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_WATER>(client);
                Assert.True(waterMsgs.OfType<SC_FACTORY_SOIL_WATER>().Single().Result);
                var deltaCom = Assert.Single(
                    waterMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_COMPONENTS>().Single().Components,
                    c => c.Soil is not null);
                Assert.Equal(40, deltaCom.ComponentType);
                Assert.Equal(soilComId, deltaCom.ComponentId);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 1101 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and verify SC_FACTORY_SYNC_CHAPTER preserves ComponentType == 40 and ComponentPos[121]
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var chSync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                var syncedSoil = Assert.Single(chSync.Nodes, n => n.NodeId == soilNodeId);
                Assert.Equal(35, syncedSoil.NodeType);
                Assert.True(syncedSoil.ComponentPos.ContainsKey(121));
                Assert.False(syncedSoil.ComponentPos.ContainsKey(35));
                var syncedSoilCom = Assert.Single(syncedSoil.Components, c => c.Soil is not null);
                Assert.Equal(40, syncedSoilCom.ComponentType);
                Assert.Equal(syncedSoil.ComponentPos[121], syncedSoilCom.ComponentId);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section1_2_Miner4WaterCollector_Mounts39At106_FluidIn46_Out51_PreservesMiner1To3_AndSelfHealsLegacySave()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec1_2_miner4");
        const string uid = "i1miner4";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            // AssetManager reverse-map disambiguation checks
            Assert.Equal(36, assets.ResolveFcNodeType("miner_4"));
            Assert.Equal(4, assets.ResolveFcNodeType("miner_1"));
            Assert.Equal(4, assets.ResolveFcNodeType("miner_2"));
            Assert.Equal(4, assets.ResolveFcNodeType("miner_3"));
            Assert.Equal(47, assets.ResolveFcNodeType("magic_balancer_1"));
            Assert.Equal(28, assets.ResolveFcNodeType("v_fluid_container_1"));
            foreach (var machineId in new[]
                     {
                         "component_mc_1", "dismantler_1", "filling_powder_mc_1", "furnance_1", "furnance_nop_1",
                         "gas_reactor_1", "grinder_1", "liquid_purifier_1", "planter_1", "seedcollector_1",
                         "shaper_1", "thickener_1", "tools_assebling_mc_1", "winder_1", "xiranite_oven_1"
                     })
            {
                Assert.Equal(5, assets.ResolveFcNodeType(machineId));
            }

            var d1Orig = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_originium_ore");
            var d1Quartz = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_quartz_sand");
            var d1Iron = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_iron_ore");
            var d2Copper = assets.FactoryMinesByChapter["domain_2"].First(m => m.ItemId == "item_copper_ore");

            // Seed a legacy save JSON on disk with miner_4 at nodeType=4 (live + pending batch) and component_mc_1 at nodeType=47
            var legacySave = DefaultPlayerFactory.CreateDefault(uid, assets);
            var legCh2 = legacySave.Factory.GetOrAddChapter("domain_2");
            legCh2.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 7101,
                NodeType = 4, // Legacy wrong NodeType
                TemplateId = "miner_4",
                MapId = 85,
                PosX = d2Copper.Trans.VoxelX - 1,
                PosY = d2Copper.Trans.VoxelY,
                PosZ = d2Copper.Trans.VoxelZ - 1,
                DirZ = 1,
                MiningItemId = "item_copper_ore",
                PrimaryComponentId = 71000
            });
            legCh2.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 7102,
                NodeType = 47, // Legacy FacBuildingType=6 collision
                TemplateId = "component_mc_1",
                MapId = 85,
                PosX = 10,
                PosY = 0,
                PosZ = 10,
                DirZ = 1,
                PrimaryComponentId = 71100
            });
            legCh2.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 7103,
                NodeType = 47, // Authentic EnvReceiver must stay 47
                TemplateId = "magic_balancer_1",
                MapId = 85,
                PosX = 20,
                PosY = 0,
                PosZ = 10,
                DirZ = 1,
                PrimaryComponentId = 71200
            });
            legCh2.PendingBatches[9] = new FactoryPendingBatchRecord
            {
                SlotId = 9,
                PreCostItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_iron_bottle"] = 2 },
                Nodes =
                [
                    new FactoryNodeRecord
                    {
                        NodeId = 7104,
                        NodeType = 4,
                        TemplateId = "miner_4",
                        MapId = 85,
                        PosX = 30,
                        PosY = 0,
                        PosZ = 30,
                        PrimaryComponentId = 71300
                    }
                ]
            };

            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            await File.WriteAllTextAsync(
                Path.Combine(playersDir, $"{uid}.json"),
                JsonSerializer.Serialize(legacySave, WriteJsonOpts));

            var loadedFromDisk = await store.LoadOrCreateAsync(uid, assets);
            var loadedCh2 = loadedFromDisk.Factory.GetOrAddChapter("domain_2");
            Assert.Equal(36, loadedCh2.Nodes.Single(n => n.NodeId == 7101).NodeType);
            Assert.Equal(5, loadedCh2.Nodes.Single(n => n.NodeId == 7102).NodeType);
            Assert.Equal(47, loadedCh2.Nodes.Single(n => n.NodeId == 7103).NodeType);
            Assert.Equal(36, loadedCh2.PendingBatches[9].Nodes![0].NodeType);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            var d2Sync = initialSync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
            var healedMiner4 = Assert.Single(d2Sync.Nodes, n => n.NodeId == 7101);
            Assert.Equal(36, healedMiner4.NodeType);
            Assert.True(healedMiner4.ComponentPos.ContainsKey(106));
            Assert.False(healedMiner4.ComponentPos.ContainsKey(16));
            Assert.DoesNotContain(healedMiner4.Components, c => c.Collector is not null);
            var healedWc = Assert.Single(healedMiner4.Components, c => c.WaterCollector is not null);
            Assert.Equal(39, healedWc.ComponentType);
            Assert.False(healedWc.WaterCollector.InProduce);
            Assert.True(healedMiner4.ComponentPos.ContainsKey(46));
            Assert.True(healedMiner4.ComponentPos.ContainsKey(51));

            // Place miner_1, miner_2, miner_3 live -> keep NodeType == 4 and Collector (7 / 16) + CacheOut1 (5 / 51)
            foreach (var (tpl, vein) in new[] { ("miner_1", d1Orig), ("miner_2", d1Quartz), ("miner_3", d1Iron) })
            {
                var offset = tpl == "miner_2" ? 0 : 1;
                var msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = $"place_{tpl}",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = tpl,
                        MapId = 2,
                        Position = new SCD_VEC3_INT
                        {
                            X = vein.Trans.VoxelX - offset,
                            Y = vein.Trans.VoxelY,
                            Z = vein.Trans.VoxelZ - offset
                        }
                    }
                });
                var proto = msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.Equal(4, proto.NodeType);
                Assert.True(proto.ComponentPos.ContainsKey(16));
                Assert.False(proto.ComponentPos.ContainsKey(106));
                Assert.DoesNotContain(proto.Components, c => c.WaterCollector is not null);
                var col = Assert.Single(proto.Components, c => c.Collector is not null);
                Assert.Equal(7, col.ComponentType);
                Assert.True(proto.ComponentPos.ContainsKey(51));
            }

            // Place fresh miner_4 live -> mounts WaterCollector (39/106), CacheFluidIn1 (32/46), CacheOut1 (5/51), NO Collector (7/16)
            var secondCopper = assets.FactoryMinesByChapter["domain_2"].Skip(1).First(m => m.ItemId == "item_copper_ore");
            var m4PlaceMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_live_m4",
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_4",
                    MapId = 85,
                    Position = new SCD_VEC3_INT
                    {
                        X = secondCopper.Trans.VoxelX - 1,
                        Y = secondCopper.Trans.VoxelY,
                        Z = secondCopper.Trans.VoxelZ - 1
                    }
                }
            });
            var liveM4 = m4PlaceMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            Assert.Equal(36, liveM4.NodeType);
            Assert.True(liveM4.ComponentPos.TryGetValue(106, out var wcComId));
            Assert.False(liveM4.ComponentPos.ContainsKey(16));
            Assert.DoesNotContain(liveM4.Components, c => c.Collector is not null);
            var liveWc = Assert.Single(liveM4.Components, c => c.WaterCollector is not null);
            Assert.Equal(39, liveWc.ComponentType);
            Assert.Equal(wcComId, liveWc.ComponentId);
            Assert.False(liveWc.WaterCollector.InProduce);

            Assert.True(liveM4.ComponentPos.TryGetValue(46, out var fluidInComId));
            var fluidInCom = Assert.Single(liveM4.Components, c => c.ComponentId == fluidInComId);
            Assert.Equal(32, fluidInCom.ComponentType);
            Assert.NotNull(fluidInCom.FluidContainer);

            Assert.True(liveM4.ComponentPos.TryGetValue(51, out var outComId));
            var outCom = Assert.Single(liveM4.Components, c => c.ComponentId == outComId);
            Assert.Equal(5, outCom.ComponentType);
            Assert.NotNull(outCom.Cache);

            // Pour water into miner_4's CacheFluidIn1 (Pos 46) -> WaterCollector.InProduce becomes true!
            liveCtx.Player.ItemBag.GetOrAddFactoryDepot("domain_2")["item_fbottle_iron_water"] = 10;
            var fillM4Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "fill_m4_water",
                ChapterId = "domain_2",
                FillingFluidComWithDepot = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_DEPOT
                {
                    ComponentId = fluidInComId,
                    ItemId = "item_fbottle_iron_water"
                }
            });
            var filledM4 = fillM4Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == liveM4.NodeId);
            var filledWc = Assert.Single(filledM4.Components, c => c.WaterCollector is not null);
            Assert.True(filledWc.WaterCollector.InProduce);
            var filledFluidIn = Assert.Single(filledM4.Components, c => c.ComponentId == fluidInComId);
            Assert.Equal("item_liquid_water", filledFluidIn.FluidContainer.HoldItem.Id);
            Assert.Equal(10, filledFluidIn.FluidContainer.HoldItem.Count);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section1_3_ProducerMultiSlotCaches_FormulaMan_Stride24ZeroOverlap_AndSlotCacheMoves()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec1_3_producer");
        const string uid = "i1prod01";
        const string chapterId = "domain_2";

        try
        {
            Assert.True(FactoryHandlers.ComponentIdStride >= 24);

            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);

            // 1. Freshly place empty solid Producer (component_mc_1), liquid-solid Producer (filling_powder_mc_1),
            //    and liquid-output Producer (dismantler_1) with NO formula and empty caches.
            var cmcMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_cmc",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "component_mc_1",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = 10, Y = 0, Z = 10 }
                }
            });
            var cmcProto = cmcMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();

            var fpmMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_fpm",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "filling_powder_mc_1",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = 20, Y = 0, Z = 10 }
                }
            });
            var fpmProto = fpmMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();

            var dismMcMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_dism_mc",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "dismantler_1",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = 30, Y = 0, Z = 10 }
                }
            });
            var dismMcProto = dismMcMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();

            foreach (var (proto, expectedMode) in new[]
                     {
                         (cmcProto, "normal"),
                         (fpmProto, "normal"),
                         (dismMcProto, "liquid")
                     })
            {
                Assert.Equal(5, proto.NodeType);
                Assert.True(proto.ComponentPos.TryGetValue(17, out var prodComId));
                var prodCom = Assert.Single(proto.Components, c => c.Producer is not null);
                Assert.Equal(8, prodCom.ComponentType);
                Assert.Equal(prodComId, prodCom.ComponentId);

                Assert.True(proto.ComponentPos.TryGetValue(18, out var fmComId));
                var fmCom = Assert.Single(proto.Components, c => c.FormulaMan is not null);
                Assert.Equal(9, fmCom.ComponentType);
                Assert.Equal(fmComId, fmCom.ComponentId);
                Assert.NotEmpty(fmCom.FormulaMan.FormulaIds);
                Assert.Equal(expectedMode, fmCom.FormulaMan.CurrentMode);
                Assert.False(string.IsNullOrWhiteSpace(fmCom.FormulaMan.CurrentGroup));
            }

            // Verify fixed solid/fluid input & output slots exist on empty machines before any items or formula are set:
            // - component_mc_1: 1 solid input (41), 1 solid output (51), 0 fluid ports
            Assert.True(cmcProto.ComponentPos.ContainsKey(41));
            Assert.False(cmcProto.ComponentPos.ContainsKey(42));
            Assert.False(cmcProto.ComponentPos.ContainsKey(46));
            Assert.True(cmcProto.ComponentPos.ContainsKey(51));
            Assert.False(cmcProto.ComponentPos.ContainsKey(56));

            // - filling_powder_mc_1: 2 solid inputs (41, 42), 1 fluid input (46), 1 solid output (51)
            Assert.True(fpmProto.ComponentPos.ContainsKey(41));
            Assert.True(fpmProto.ComponentPos.ContainsKey(42));
            Assert.True(fpmProto.ComponentPos.ContainsKey(46)); // CacheFluidIn1 (Type 32)
            Assert.True(fpmProto.ComponentPos.ContainsKey(51));
            Assert.Equal(32, Assert.Single(fpmProto.Components, c => c.ComponentId == fpmProto.ComponentPos[46]).ComponentType);

            // - dismantler_1: 1 solid input (41, no fluid input port), 1 solid output (51), 1 fluid output (56)
            Assert.True(dismMcProto.ComponentPos.ContainsKey(41));
            Assert.False(dismMcProto.ComponentPos.ContainsKey(46));
            Assert.True(dismMcProto.ComponentPos.ContainsKey(51));
            Assert.True(dismMcProto.ComponentPos.ContainsKey(56)); // CacheFluidOut1 (Type 32)
            Assert.Equal(32, Assert.Single(dismMcProto.Components, c => c.ComponentId == dismMcProto.ComponentPos[56]).ComponentType);

            // 2. Verify ComponentIdStride >= 24 and zero ComponentId overlap across adjacent Producer machines
            var cmcNode = chapter.Nodes.Single(n => n.NodeId == cmcProto.NodeId);
            var fpmNode = chapter.Nodes.Single(n => n.NodeId == fpmProto.NodeId);
            var dismNode = chapter.Nodes.Single(n => n.NodeId == dismMcProto.NodeId);
            Assert.True(fpmNode.PrimaryComponentId - cmcNode.PrimaryComponentId >= 24u);
            Assert.True(dismNode.PrimaryComponentId - fpmNode.PrimaryComponentId >= 24u);

            var allComIds = cmcProto.Components.Select(c => c.ComponentId)
                .Concat(fpmProto.Components.Select(c => c.ComponentId))
                .Concat(dismMcProto.Components.Select(c => c.ComponentId))
                .ToList();
            Assert.Equal(allComIds.Count, allComIds.Distinct().Count());

            // 3. MoveItemDepotToCache, MoveItemBagToCache, MoveItemCacheToBag against exact slot ComponentIds on filling_powder_mc_1
            var fpmSlot41 = fpmProto.ComponentPos[41];
            var fpmSlot42 = fpmProto.ComponentPos[42];
            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_originium_ore"] = 20;
            liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_quartz_sand", Count = 14 };

            var depToSlot41Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "fpm_dep_to_41",
                ChapterId = chapterId,
                MoveItemDepotToCache = new CSD_FACTORY_OP_MOVE_ITEM_DEPOT_TO_CACHE
                {
                    ItemId = "item_originium_ore",
                    ComponentId = fpmSlot41,
                    CacheGridIndex = 0,
                    Mode = ITEM_MOVE_MODE.BatchItemId
                }
            });
            var depToSlot41Ret = depToSlot41Msgs.OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, depToSlot41Ret.RetCode);
            Assert.Equal(fpmSlot41, depToSlot41Ret.MoveItemDepotToCache.ToComponentId);

            var bagToSlot42Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "fpm_bag_to_42",
                ChapterId = chapterId,
                MoveItemBagToCache = new CSD_FACTORY_OP_MOVE_ITEM_BAG_TO_CACHE
                {
                    GridIndex = 0,
                    ComponentId = fpmSlot42,
                    CacheGridIndex = 0,
                    Mode = ITEM_MOVE_MODE.Normal
                }
            });
            var bagToSlot42Ret = bagToSlot42Msgs.OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, bagToSlot42Ret.RetCode);
            Assert.Equal(fpmSlot42, bagToSlot42Ret.MoveItemBagToCache.ToComponentId);
            Assert.False(liveCtx.Player.ItemBag.BagGrids.ContainsKey(0));

            var afterBothProto = bagToSlot42Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == fpmProto.NodeId);
            var slot41Com = Assert.Single(afterBothProto.Components, c => c.ComponentId == fpmSlot41);
            var slot42Com = Assert.Single(afterBothProto.Components, c => c.ComponentId == fpmSlot42);
            Assert.Contains(slot41Com.Cache.Items, i => i.Id == "item_originium_ore" && i.Count == 20);
            Assert.Contains(slot42Com.Cache.Items, i => i.Id == "item_quartz_sand" && i.Count == 14);

            // MoveItemCacheToBag from slot 42 only -> slot 41 keeps all 20 originium ore untouched!
            var slot42ToBagMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "fpm_42_to_bag",
                ChapterId = chapterId,
                MoveItemCacheToBag = new CSD_FACTORY_OP_MOVE_ITEM_CACHE_TO_BAG
                {
                    ComponentId = fpmSlot42,
                    ItemId = "item_quartz_sand",
                    All = true,
                    GridIndex = 3,
                    Mode = ITEM_MOVE_MODE.Normal
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, slot42ToBagMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
            Assert.Equal("item_quartz_sand", liveCtx.Player.ItemBag.BagGrids[3].Id);
            Assert.Equal(14, liveCtx.Player.ItemBag.BagGrids[3].Count);
            var afterWithdraw42 = slot42ToBagMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == fpmProto.NodeId);
            Assert.Contains(
                Assert.Single(afterWithdraw42.Components, c => c.ComponentId == fpmSlot41).Cache.Items,
                i => i.Id == "item_originium_ore" && i.Count == 20);
            Assert.Empty(Assert.Single(afterWithdraw42.Components, c => c.ComponentId == fpmSlot42).Cache.Items);

            // 4. Legacy stride-10 backward compatibility: two legacy nodes at PrimaryComponentId 9000 and 9010 must not cross-route 9012!
            chapter.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 9901,
                NodeType = 5,
                TemplateId = "grinder_1",
                MapId = 85,
                PosX = 60,
                PosY = 0,
                PosZ = 60,
                PrimaryComponentId = 9000
            });
            chapter.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 9902,
                NodeType = 5,
                TemplateId = "grinder_1",
                MapId = 85,
                PosX = 65,
                PosY = 0,
                PosZ = 60,
                PrimaryComponentId = 9010
            });
            liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_ore"] = 9;
            var legStrideRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "legacy_stride10_put",
                ChapterId = chapterId,
                MoveItemDepotToCache = new CSD_FACTORY_OP_MOVE_ITEM_DEPOT_TO_CACHE
                {
                    ItemId = "item_iron_ore",
                    ComponentId = 9012, // CacheIn1 (9010 + 2) on second legacy node (must NOT match 9000 + 12!)
                    Mode = ITEM_MOVE_MODE.BatchItemId
                }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, legStrideRet.RetCode);
            Assert.Empty(chapter.Nodes.Single(n => n.NodeId == 9901).CacheItems);
            Assert.Equal(9, chapter.Nodes.Single(n => n.NodeId == 9902).CacheItems["item_iron_ore"]);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section2_2_Conveyor180UTurnSanitization_StripsFoldBackApexInPlaceConveyorBatchPlaceAndBlueprints()
    {
        // Unit check on SanitizeConveyorPointArrays & SanitizeConveyorVec3Points
        var foldBack = new[]
        {
            new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 },
            new SCD_VEC3_INT { X = 4, Y = 0, Z = 0 },
            new SCD_VEC3_INT { X = 2, Y = 0, Z = 0 },
            new SCD_VEC3_INT { X = 2, Y = 0, Z = 3 }
        };
        var sanitizedUnit = FactoryAdvancedHandlers.SanitizeConveyorVec3Points(foldBack);
        AssertNo180Reversal(sanitizedUnit);
        Assert.DoesNotContain(sanitizedUnit, p => p.X == 4 && p.Y == 0 && p.Z == 0);

        var twoPointBounce = FactoryAdvancedHandlers.SanitizeConveyorPointArrays(
        [
            [0, 0, 0],
            [3, 0, 0],
            [0, 0, 0]
        ]);
        Assert.True(twoPointBounce.Count >= 2);
        AssertNo180Reversal(twoPointBounce.Select(a => new SCD_VEC3_INT { X = a[0], Y = a[1], Z = a[2] }).ToList());

        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec2_2_uturn");
        const string uid = "i1uturn01";
        const string chapterId = "domain_2";

        try
        {
            ulong savedBpUid;

            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir)))
            {
                await app.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // 1. Live PlaceConveyor with 180° fold-back (0,0,0) -> (4,0,0) -> (2,0,0) -> (2,0,3)
                var convMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "conv_uturn",
                    ChapterId = chapterId,
                    PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                    {
                        TemplateId = "log_belt_01",
                        MapId = 85,
                        DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                        DirectionOut = new SCD_VEC3_INT { X = 0, Y = 0, Z = 1 },
                        Points = { foldBack.Select(p => p.Clone()) }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, convMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var convProto = convMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                AssertNo180Reversal(convProto.Transform.Mesh.Points);
                Assert.DoesNotContain(convProto.Transform.Mesh.Points, p => p.X == 4 && p.Y == 0 && p.Z == 0);

                // 2. Live BatchPlace (ConveyorNodes) with 180° fold-back
                var bpPlaceMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "batch_conv_uturn",
                    ChapterId = chapterId,
                    BatchPlace = new CSD_FACTORY_OP_BATCH_PLACE
                    {
                        MapId = 85,
                        ConveyorNodes =
                        {
                            new CSD_BATCH_PLACE_CONVEYORS
                            {
                                TemplateId = "log_belt_01",
                                DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                                DirectionOut = new SCD_VEC3_INT { X = 0, Y = 0, Z = 1 },
                                Points = { foldBack.Select(p => p.Clone()) }
                            }
                        }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, bpPlaceMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var bpConvProto = bpPlaceMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                AssertNo180Reversal(bpConvProto.Transform.Mesh.Points);
                Assert.DoesNotContain(bpConvProto.Transform.Mesh.Points, p => p.X == 4 && p.Y == 0 && p.Z == 0);

                // 3. CS_FACTORY_SAVE_BLUE_PRINT with 180° fold-back in CSD_BLUE_PRINT_NODE.Transform.Points
                await client.SendAsync(new CS_FACTORY_SAVE_BLUE_PRINT
                {
                    Index = "save_uturn_bp",
                    BluePrintData = new CSD_FACTORY_BLUE_PRINT_DATA
                    {
                        Name = "UTurn Sanitized BP",
                        Desc = "Fold-back test",
                        BpSize = new CSD_FACTORY_BLUE_PRINT_SIZE { XLen = 8, ZLen = 8 },
                        IsNew = true,
                        Nodes =
                        {
                            new CSD_BLUE_PRINT_NODE
                            {
                                NodeId = 1,
                                TemplateId = "log_belt_01",
                                Transform = new CSD_BLUE_PRINT_TRANSFORM
                                {
                                    Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 },
                                    DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                                    DirectionOut = new SCD_VEC3_INT { X = 0, Y = 0, Z = 1 },
                                    Points = { foldBack.Select(p => p.Clone()) }
                                }
                            }
                        }
                    }
                });
                var saveBpMsgs = await CollectUntilAsync<SC_FACTORY_SAVE_BLUE_PRINT>(client);
                var syncedBp = saveBpMsgs.OfType<SC_FACTORY_SYNC_BLUE_PRINT_DATA>().Single().BluePrintData;
                savedBpUid = syncedBp.BpParam.MyBpUid;
                var syncedBpPts = Assert.Single(syncedBp.Nodes).Transform.Points;
                AssertNo180Reversal(syncedBpPts);
                Assert.DoesNotContain(syncedBpPts, p => p.X == 4 && p.Y == 0 && p.Z == 0);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 2201 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
                await app.StopAsync();
            }

            // Reconnect on fresh server instance -> DeserializeBlueprint also yields sanitized points
            var (confPort2, gamePort2) = ReserveTwoDistinctPorts();
            await using (var app2 = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, storeDir)))
            {
                await app2.StartAsync();
                await using var client2 = new HeadlessClient();
                await client2.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client2.LoginAndCollectInitialSyncAsync(uid);

                var bpMgr = resync.OfType<SC_FACTORY_SYNC_BLUE_PRINT_MGR>().Single();
                var reBp = Assert.Single(bpMgr.BluePrintInfo, b => b.BpParam.MyBpUid == savedBpUid);
                var rePts = Assert.Single(reBp.Nodes).Transform.Points;
                AssertNo180Reversal(rePts);
                Assert.DoesNotContain(rePts, p => p.X == 4 && p.Y == 0 && p.Z == 0);

                await app2.StopAsync();
            }
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section2_3_GasPump1_EmitsGasCollector54At107AndCacheOut51_WithoutFluidContainerAt34Or56()
    {
        Assert.Equal(1000L, FactoryHandlers.CraftProgressMultiplier);

        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec2_3_gaspump");
        const string uid = "i1gas01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var factoryHandlers = app.Services.GetRequiredService<FactoryHandlers>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            var gasVein = assets.FactoryMinesByChapter[chapterId].First(m => m.ItemId == "item_gas_inert");
            uint gasNodeId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

                var placeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "place_gaspump",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "gas_pump_1",
                        MapId = 85,
                        Position = new SCD_VEC3_INT
                        {
                            X = gasVein.Trans.VoxelX - 1,
                            Y = gasVein.Trans.VoxelY,
                            Z = gasVein.Trans.VoxelZ - 1
                        }
                    }
                });
                gasNodeId = placeMsgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                // Tick 3 rounds so gas_pump_1 holds 3 item_gas_inert
                var completed = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx, assets, chapterId, rounds: 3);
                Assert.True(completed >= 3);

                var liveProto = LoginSyncService.BuildFactoryNodeProto(
                    liveCtx.Player.Factory.GetOrAddChapter(chapterId).Nodes.Single(n => n.NodeId == gasNodeId),
                    inPower: true,
                    assets,
                    liveCtx.Player.Factory.GetOrAddChapter(chapterId),
                    liveCtx.Player.Factory);

                AssertGasPumpClean(liveProto, expectedGasCount: 3);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 2301 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and confirm SC_FACTORY_SYNC_CHAPTER also keeps gas_pump_1 free of FluidContainer (Pos 34 / Pos 56)
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var chSync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                var syncedGas = Assert.Single(chSync.Nodes, n => n.NodeId == gasNodeId);
                AssertGasPumpClean(syncedGas, expectedGasCount: 3);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }

        static void AssertGasPumpClean(SCD_FAC_NODE proto, int expectedGasCount)
        {
            Assert.Equal(50, proto.NodeType);
            Assert.True(proto.ComponentPos.TryGetValue(107, out var gasComId));
            var gasCom = Assert.Single(proto.Components, c => c.GasCollector is not null);
            Assert.Equal(54, gasCom.ComponentType);
            Assert.Equal(gasComId, gasCom.ComponentId);

            Assert.True(proto.ComponentPos.TryGetValue(51, out var cacheOutComId));
            var cacheOut = Assert.Single(proto.Components, c => c.ComponentId == cacheOutComId);
            Assert.Equal(5, cacheOut.ComponentType);
            Assert.NotNull(cacheOut.Cache);
            Assert.Contains(cacheOut.Cache.Items, i => i.Id == "item_gas_inert" && i.Count == expectedGasCount);

            Assert.False(proto.ComponentPos.ContainsKey(34));
            Assert.False(proto.ComponentPos.ContainsKey(56));
            Assert.DoesNotContain(proto.Components, c => c.FluidContainer is not null);
            Assert.DoesNotContain(proto.Components, c => c.ComponentType == 32);
        }
    }

    [Fact]
    public async Task Section2_4_PowerPoleAutoConnect_WiresWithin30mAnd80mThresholds_AndSkipsManualPoles()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec2_4_autowire");
        const string uid = "i1wire01";
        const string chapterId = "domain_2";
        const int mapId = 85;

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);
            chapter.Nodes.Clear();
            chapter.Wires.Clear();

            // Place anchor Hub at (0, 0, 0)
            var hubMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_hub",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "sp_hub_1",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }
                }
            });
            var hubProto = hubMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            var hubPoleComId = (ulong)hubProto.ComponentPos[22];
            Assert.Empty(chapter.Wires);

            // 1. power_diffuser_2 at (30, 0, 0) -> distance == 30 <= 30 -> auto-wires to Hub!
            var pd2InMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_pd2_in",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "power_diffuser_2",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = 30, Y = 0, Z = 0 }
                }
            });
            var pd2InProto = pd2InMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            var pd2InComId = (ulong)pd2InProto.ComponentPos[22];
            var pd2MapMod = Assert.Single(pd2InMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_MAP>());
            var pd2Wire = Assert.Single(pd2MapMod.Wires);
            Assert.True(
                (pd2Wire.FromComId == hubPoleComId && pd2Wire.ToComId == pd2InComId) ||
                (pd2Wire.FromComId == pd2InComId && pd2Wire.ToComId == hubPoleComId));
            Assert.Single(chapter.Wires);

            // 2. power_diffuser_2 at (-31, 0, 0) -> distance 31 > 30 from Hub, 61 > 30 from pd2In -> NO auto-wire!
            var pd2OutMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_pd2_out",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "power_diffuser_2",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = -31, Y = 0, Z = 0 }
                }
            });
            Assert.Empty(pd2OutMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_MAP>());
            Assert.Single(chapter.Wires);

            // 3. power_pole_3 at (0, 0, 80) -> distance == 80 <= 80 from Hub (and > 85 from +/-30 X) -> auto-wires to Hub!
            var pp3InMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_pp3_in",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "power_pole_3",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = 80 }
                }
            });
            var pp3InProto = pp3InMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            var pp3InComId = (ulong)pp3InProto.ComponentPos[22];
            var pp3MapMod = Assert.Single(pp3InMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_MAP>());
            var pp3Wire = Assert.Single(pp3MapMod.Wires);
            Assert.True(
                (pp3Wire.FromComId == hubPoleComId && pp3Wire.ToComId == pp3InComId) ||
                (pp3Wire.FromComId == pp3InComId && pp3Wire.ToComId == hubPoleComId));
            Assert.Equal(2, chapter.Wires.Count);

            // 4. power_pole_3 at (0, 0, -81) -> distance 81 > 80 from Hub (and > 85 from others) -> NO auto-wire!
            var pp3OutMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_pp3_out",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "power_pole_3",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = -81 }
                }
            });
            Assert.Empty(pp3OutMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_MAP>());
            Assert.Equal(2, chapter.Wires.Count);

            // 5. power_diffuser_1 at (0, 8, 0) & power_pole_2 at (0, -8, 0):
            //    both are 8 units (<= 10) from Hub, > 31 units from (30,0,0), and > 80.3 units from (0,0,80) -> NO auto-wire!
            var pd1Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_pd1_manual",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "power_diffuser_1",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = 0, Y = 8, Z = 0 }
                }
            });
            Assert.Empty(pd1Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_MAP>());
            Assert.Equal(2, chapter.Wires.Count);

            var pp2Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "aw_pp2_manual",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "power_pole_2",
                    MapId = mapId,
                    Position = new SCD_VEC3_INT { X = 0, Y = -8, Z = 0 }
                }
            });
            Assert.Empty(pp2Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_MAP>());
            Assert.Equal(2, chapter.Wires.Count);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section4_ComponentEnumCoverage_AllNewlyCoveredNodeTypesAttachExpectedTypeAndPos()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec4_enum_cov");
        const string uid = "i1sec4";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();

            // 1. Direct BuildFactoryNodeProto verification across all Section 4 NodeTypes
            var expectedSpecs = new (int NodeType, string TemplateId, int ExpectedType, int ExpectedPos, SCD_FAC_COM.ComponentPayloadOneofCase ExpectedCase)[]
            {
                (7, "log_splitter", 11, 20, SCD_FAC_COM.ComponentPayloadOneofCase.BoxRouterM1),
                (7, "log_converger", 11, 20, SCD_FAC_COM.ComponentPayloadOneofCase.BoxRouterM1),
                (8, "unloader_1", 13, 31, SCD_FAC_COM.ComponentPayloadOneofCase.None),
                (9, "loader_1", 14, 32, SCD_FAC_COM.ComponentPayloadOneofCase.BusLoader),
                (11, "power_pole_2", 17, 22, SCD_FAC_COM.ComponentPayloadOneofCase.PowerPole),
                (23, "power_diffuser_1", 17, 22, SCD_FAC_COM.ComponentPayloadOneofCase.PowerPole),
                (16, "log_connector", 24, 71, SCD_FAC_COM.ComponentPayloadOneofCase.BoxBridge),
                (26, "log_pipe_splitter", 31, 97, SCD_FAC_COM.ComponentPayloadOneofCase.FluidRouterM1),
                (26, "log_pipe_converger", 31, 97, SCD_FAC_COM.ComponentPayloadOneofCase.FluidRouterM1),
                (27, "log_pipe_connector", 30, 91, SCD_FAC_COM.ComponentPayloadOneofCase.FluidBridge),
                (37, "log_conditioner", 41, 131, SCD_FAC_COM.ComponentPayloadOneofCase.BoxValve),
                (38, "log_pipe_conditioner", 42, 141, SCD_FAC_COM.ComponentPayloadOneofCase.FluidValve),
                (30, "pump_1", 33, 35, SCD_FAC_COM.ComponentPayloadOneofCase.FluidPumpIn),
                (31, "dumper_1", 34, 36, SCD_FAC_COM.ComponentPayloadOneofCase.FluidPumpOut),
                (33, "liquid_cleaner_1", 36, 38, SCD_FAC_COM.ComponentPayloadOneofCase.FluidConsume),
                (34, "squirter_1", 37, 39, SCD_FAC_COM.ComponentPayloadOneofCase.FluidSpray),
                (39, "log_hongs_bus_source", 44, 122, SCD_FAC_COM.ComponentPayloadOneofCase.BusStart),
                (40, "log_hongs_bus", 45, 123, SCD_FAC_COM.ComponentPayloadOneofCase.BusFree),
                (45, "liquid_clean_gate_1", 50, 126, SCD_FAC_COM.ComponentPayloadOneofCase.SewageTreatProduct),
                (46, "liquid_recycle_gate_1", 50, 126, SCD_FAC_COM.ComponentPayloadOneofCase.SewageTreatProduct),
                (47, "magic_balancer_1", 53, 129, SCD_FAC_COM.ComponentPayloadOneofCase.EnvReceiver),
                (48, "transmuter_1", 51, 127, SCD_FAC_COM.ComponentPayloadOneofCase.ActivatorCost),
                (49, "vaporizer_1", 52, 128, SCD_FAC_COM.ComponentPayloadOneofCase.EnvGenerator),
                (53, "wonder_supply_port_1", 55, 152, SCD_FAC_COM.ComponentPayloadOneofCase.None)
            };

            uint idx = 1;
            foreach (var spec in expectedSpecs)
            {
                var record = new FactoryNodeRecord
                {
                    NodeId = 8000 + idx,
                    NodeType = spec.NodeType,
                    TemplateId = spec.TemplateId,
                    MapId = 85,
                    DirZ = 1,
                    PrimaryComponentId = 80_000 + idx * 24
                };
                idx++;

                var proto = LoginSyncService.BuildFactoryNodeProto(record, inPower: true, assets);
                Assert.True(
                    proto.ComponentPos.TryGetValue(spec.ExpectedPos, out var comId),
                    $"NodeType {spec.NodeType} ({spec.TemplateId}) missing ComponentPos[{spec.ExpectedPos}].");
                var com = Assert.Single(proto.Components, c => c.ComponentId == comId);
                Assert.Equal(spec.ExpectedType, com.ComponentType);
                Assert.Equal(spec.ExpectedCase, com.ComponentPayloadCase);

                if (spec.NodeType == 8)
                {
                    Assert.True(proto.ComponentPos.TryGetValue(15, out var selComId));
                    Assert.Equal(6, Assert.Single(proto.Components, c => c.ComponentId == selComId).ComponentType);
                }
                else if (spec.NodeType == 40)
                {
                    Assert.True(com.BusFree.Enabled);
                }
                else if (spec.NodeType == 47)
                {
                    Assert.True(com.EnvReceiver.Enable);
                }
                else if (spec.NodeType == 49)
                {
                    // EnvGenWithActivator (49) carries both EnvGenerator (52/128) and ActivatorCost (51/127)
                    Assert.True(proto.ComponentPos.TryGetValue(127, out var actComId));
                    var actCom = Assert.Single(proto.Components, c => c.ComponentId == actComId);
                    Assert.Equal(51, actCom.ComponentType);
                    Assert.Equal(SCD_FAC_COM.ComponentPayloadOneofCase.ActivatorCost, actCom.ComponentPayloadCase);
                }
            }

            // 2. Live CS_FACTORY_OP.Place verification across real 1.7.2 templates (including StrIdNumTable logistics templates)
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);

            var posOffset = 0;
            foreach (var spec in expectedSpecs)
            {
                posOffset += 15;
                var msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = $"sec4_place_{spec.NodeType}_{spec.TemplateId}",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = spec.TemplateId,
                        MapId = 85,
                        Position = new SCD_VEC3_INT { X = 200 + posOffset, Y = 0, Z = 200 }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, msgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                var liveNode = msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.Equal(spec.NodeType, liveNode.NodeType);
                Assert.True(
                    liveNode.ComponentPos.TryGetValue(spec.ExpectedPos, out var liveComId),
                    $"Live placed '{spec.TemplateId}' (NodeType={liveNode.NodeType}) missing ComponentPos[{spec.ExpectedPos}].");
                var liveCom = Assert.Single(liveNode.Components, c => c.ComponentId == liveComId);
                Assert.Equal(spec.ExpectedType, liveCom.ComponentType);
                Assert.Equal(spec.ExpectedCase, liveCom.ComponentPayloadCase);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section2_1_PanelStore5114UnlockBusLine_MaterializesPresetBusWithChapterMapId_GuardsImmovability_AndSelfHealsLegacySaves()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec2_1_bus5114");
        const string uid = "i1bus5114";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            Assert.True(assets.TryGetBusStructure("map01_lv001_bus_1", out var bus1Cfg) && bus1Cfg is not null);
            Assert.Equal(21, bus1Cfg!.SceneId);
            Assert.Equal(2, bus1Cfg.MapId);
            Assert.True(assets.TryGetBusStructure("map01_lv001_bus_4", out var bus4Cfg) && bus4Cfg is not null);
            Assert.Equal(270, bus4Cfg!.WorldRotation.Y);

            // 1. Pre-seed legacy save on disk:
            //    - PurchasedPanelStoreGoods contains "map01_lv002_bus_1" (actionParams[1] == "map01_lv002_bus_3_1") without a node yet
            //    - UnlockedBusLines["map01_lv005"] contains "map01_lv005_bus_3_1" without a node yet
            //    - domain_1 has "map01_lv001_bus_2" saved with wrong level SceneId mapId=21 (must self-heal to 2)
            //    - domain_2 has "map02_lv002_bus_legacy" saved with wrong level SceneId mapId=228 (must self-heal to 85)
            var legacySave = DefaultPlayerFactory.CreateDefault(uid, assets);
            legacySave.Factory.PurchasedPanelStoreGoods.Add("map01_lv002_bus_1");
            legacySave.Factory.PurchasedPanelStoreGoods.Add("map01_lv001_bus_2");
            legacySave.Factory.UnlockedBusLines["map01_lv005"] = ["map01_lv005_bus_3_1"];

            var legCh1 = legacySave.Factory.GetOrAddChapter("domain_1");
            legCh1.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 7601,
                NodeType = 2,
                TemplateId = "region_102_bus_1_3",
                InstKey = "map01_lv001_bus_2",
                MapId = 21, // Wrong level SceneId! Must heal to chapter MapId == 2
                PosX = -361,
                PosY = 118,
                PosZ = -169,
                DirY = 180,
                PrimaryComponentId = 76_000
            });

            var legCh2 = legacySave.Factory.GetOrAddChapter("domain_2");
            legCh2.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 7602,
                NodeType = 2,
                TemplateId = "region_102_bus_1_3",
                InstKey = "map02_lv002_bus_legacy",
                MapId = 228, // Wrong level SceneId! Must heal to chapter MapId == 85
                PosX = -1200,
                PosY = 252,
                PosZ = 40,
                DirY = 90,
                PrimaryComponentId = 76_100
            });

            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            await File.WriteAllTextAsync(
                Path.Combine(playersDir, $"{uid}.json"),
                JsonSerializer.Serialize(legacySave, WriteJsonOpts));

            var loaded = await store.LoadOrCreateAsync(uid, assets);
            var loadedCh1 = loaded.Factory.GetOrAddChapter("domain_1");
            var loadedCh2 = loaded.Factory.GetOrAddChapter("domain_2");
            Assert.Equal(2, loadedCh1.Nodes.Single(n => n.InstKey == "map01_lv002_bus_3_1").MapId);
            Assert.Equal(2, loadedCh1.Nodes.Single(n => n.InstKey == "map01_lv005_bus_3_1").MapId);
            Assert.Equal(2, loadedCh1.Nodes.Single(n => n.InstKey == "map01_lv001_bus_2").MapId);
            Assert.Equal(85, loadedCh2.Nodes.Single(n => n.InstKey == "map02_lv002_bus_legacy").MapId);

            uint bus1NodeId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var initSync = await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

                // Verify initial SC_FACTORY_SYNC_CHAPTER carries healed chapter MapId (2 / 85, NEVER 21 / 34 / 228)
                var d1Init = initSync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_1");
                foreach (var key in new[] { "map01_lv002_bus_3_1", "map01_lv005_bus_3_1", "map01_lv001_bus_2" })
                {
                    var syncedBus = Assert.Single(d1Init.Nodes, n => n.InstKey == key);
                    Assert.Equal(2, syncedBus.NodeType);
                    Assert.Equal(2, syncedBus.Transform.MapId);
                    Assert.NotEqual(21, syncedBus.Transform.MapId);
                    Assert.True(syncedBus.ComponentPos.TryGetValue(12, out var busComId));
                    var busCom = Assert.Single(syncedBus.Components, c => c.ComponentId == busComId);
                    Assert.Equal(3, busCom.ComponentType);
                    Assert.Equal(SCD_FAC_COM.ComponentPayloadOneofCase.None, busCom.ComponentPayloadCase);
                }

                var d2Init = initSync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
                var healedD2Bus = Assert.Single(d2Init.Nodes, n => n.InstKey == "map02_lv002_bus_legacy");
                Assert.Equal(2, healedD2Bus.NodeType);
                Assert.Equal(85, healedD2Bus.Transform.MapId);
                Assert.NotEqual(228, healedD2Bus.Transform.MapId);

                // 2. Live CS_FACTORY_PANEL_STORE_BUY on map01_lv001_bus_1 (SceneId 21 -> Transform.MapId MUST be 2!)
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv001_bus_1" });
                var buyBus1Msgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var bus1NodeMod = Assert.Single(buyBus1Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>(), m => m.ChapterId == "domain_1");
                var bus1Proto = Assert.Single(bus1NodeMod.Nodes, n => n.InstKey == "map01_lv001_bus_1");
                bus1NodeId = bus1Proto.NodeId;

                Assert.Equal(2, bus1Proto.NodeType);
                Assert.Equal(bus1Cfg.TemplateId, bus1Proto.TemplateId);
                Assert.Equal(2, bus1Proto.Transform.MapId);
                Assert.NotEqual(21, bus1Proto.Transform.MapId);
                Assert.Equal((bus1Cfg.MinPoint.X, bus1Cfg.MinPoint.Y, bus1Cfg.MinPoint.Z),
                    (bus1Proto.Transform.Position.X, bus1Proto.Transform.Position.Y, bus1Proto.Transform.Position.Z));
                Assert.Equal((bus1Cfg.WorldRotation.X, bus1Cfg.WorldRotation.Y, bus1Cfg.WorldRotation.Z),
                    (bus1Proto.Transform.Direction.X, bus1Proto.Transform.Direction.Y, bus1Proto.Transform.Direction.Z));
                Assert.NotNull(bus1Proto.Transform.Mesh);
                Assert.Equal(0, bus1Proto.Transform.Mesh.MeshType);
                Assert.Equal(2, bus1Proto.Transform.Mesh.Points.Count);
                Assert.Equal((bus1Cfg.MinPoint.X, bus1Cfg.MinPoint.Y, bus1Cfg.MinPoint.Z),
                    (bus1Proto.Transform.Mesh.Points[0].X, bus1Proto.Transform.Mesh.Points[0].Y, bus1Proto.Transform.Mesh.Points[0].Z));
                Assert.Equal((bus1Cfg.MaxPoint.X, bus1Cfg.MaxPoint.Y, bus1Cfg.MaxPoint.Z),
                    (bus1Proto.Transform.Mesh.Points[1].X, bus1Proto.Transform.Mesh.Points[1].Y, bus1Proto.Transform.Mesh.Points[1].Z));
                Assert.True(bus1Proto.Power.InPower);
                Assert.False(bus1Proto.Power.NeedInPower);
                Assert.Equal(0L, bus1Proto.Power.PowerCost);
                Assert.True(bus1Proto.ComponentPos.TryGetValue(12, out var b1ComId));
                Assert.False(bus1Proto.ComponentPos.ContainsKey(14));
                var b1Com = Assert.Single(bus1Proto.Components, c => c.ComponentId == b1ComId);
                Assert.Equal(3, b1Com.ComponentType);

                // Buy region_2 + bus_3 + rotated 270° corner bus map01_lv001_bus_4 -> verifies rotated 28x3x4 Mesh AABB
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv001_region_2" });
                await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv001_bus_3" });
                await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv001_bus_4" });
                var buyBus4Msgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var bus4Proto = Assert.Single(
                    buyBus4Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().SelectMany(m => m.Nodes),
                    n => n.InstKey == "map01_lv001_bus_4");
                Assert.Equal(2, bus4Proto.Transform.MapId);
                Assert.Equal(270, bus4Proto.Transform.Direction.Y);
                Assert.Equal((bus4Cfg.MinPoint.X, bus4Cfg.MinPoint.Y, bus4Cfg.MinPoint.Z),
                    (bus4Proto.Transform.Mesh.Points[0].X, bus4Proto.Transform.Mesh.Points[0].Y, bus4Proto.Transform.Mesh.Points[0].Z));
                Assert.Equal((bus4Cfg.MaxPoint.X, bus4Cfg.MaxPoint.Y, bus4Cfg.MaxPoint.Z),
                    (bus4Proto.Transform.Mesh.Points[1].X, bus4Proto.Transform.Mesh.Points[1].Y, bus4Proto.Transform.Mesh.Points[1].Z));

                // Also verify domain_2 (MapId == 85 vs SceneId 228) preset Bus unlock materialization
                var d2Updates = new List<SC_FACTORY_MODIFY_CHAPTER_NODES>();
                Assert.True(FactoryAdvancedHandlers.TryUnlockAndMaterializeBusLine(
                    liveCtx.Player.Factory,
                    "map02_lv002",
                    "map02_lv002_bus_synth_1",
                    assets,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    d2Updates));
                var d2BusMod = Assert.Single(d2Updates, m => m.ChapterId == "domain_2");
                var d2BusProto = Assert.Single(d2BusMod.Nodes, n => n.InstKey == "map02_lv002_bus_synth_1");
                Assert.Equal(2, d2BusProto.NodeType);
                Assert.Equal(85, d2BusProto.Transform.MapId);
                Assert.NotEqual(228, d2BusProto.Transform.MapId);
                Assert.True(d2BusProto.ComponentPos.ContainsKey(12));

                // 3. Re-buy idempotency: re-sending CS_FACTORY_PANEL_STORE_BUY does not duplicate the preset Bus node
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv001_bus_1" });
                await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var liveCh1 = liveCtx.Player.Factory.GetOrAddChapter("domain_1");
                Assert.Single(liveCh1.Nodes, n => n.InstKey == "map01_lv001_bus_1");

                // 4. Immovability & indestructibility guards: Dismantle, DismantleBatch, MoveNode, and BatchMove are rejected
                var dismRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bus_dism_reject",
                    ChapterId = "domain_1",
                    Dismantle = new CSD_FACTORY_OP_DISMANTLE { NodeId = bus1NodeId, ItemBackToDepot = true }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, dismRet.RetCode);

                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bus_dism_batch_reject",
                    ChapterId = "domain_1",
                    DismantleBatch = new CSD_FACTORY_OP_DISMANTLE_BATCH
                    {
                        Dismantles = { new CSD_FACTORY_OP_DISMANTLE { NodeId = bus1NodeId, ItemBackToDepot = true } }
                    }
                });
                Assert.Single(liveCh1.Nodes, n => n.NodeId == bus1NodeId);

                var moveRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bus_move_reject",
                    ChapterId = "domain_1",
                    MoveNode = new CSD_FACTORY_OP_MOVE_NODE
                    {
                        NodeId = bus1NodeId,
                        Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, moveRet.RetCode);

                var batchMoveRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "bus_bmove_reject",
                    ChapterId = "domain_1",
                    BatchMove = new CSD_FACTORY_OP_BATCH_MOVE
                    {
                        RelatedPos = new CSD_FACTORY_AREA_RELATED_POS { AreaOffset = new SCD_VEC3_INT { X = 10, Y = 0, Z = 10 } },
                        MoveNodes = { new CSD_FACTORY_OP_BATCH_MOVE_NODE { NodeId = bus1NodeId } }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, batchMoveRet.RetCode);

                var intactBus1 = liveCh1.Nodes.Single(n => n.NodeId == bus1NodeId);
                Assert.Equal((bus1Cfg.MinPoint.X, bus1Cfg.MinPoint.Y, bus1Cfg.MinPoint.Z), (intactBus1.PosX, intactBus1.PosY, intactBus1.PosZ));
                Assert.Equal(2, intactBus1.MapId);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 2501 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // 5. Cold reconnect: verify single idempotent preset Bus nodes persist in SC_FACTORY_SYNC_CHAPTER with chapter MapId
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var d1After = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_1");
                var persistedBus1 = Assert.Single(d1After.Nodes, n => n.InstKey == "map01_lv001_bus_1");
                Assert.Equal(bus1NodeId, persistedBus1.NodeId);
                Assert.Equal(2, persistedBus1.Transform.MapId);
                Assert.Single(d1After.Nodes, n => n.InstKey == "map01_lv001_bus_4");

                var d2After = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
                var persistedD2Bus = Assert.Single(d2After.Nodes, n => n.InstKey == "map02_lv002_bus_synth_1");
                Assert.Equal(85, persistedD2Bus.Transform.MapId);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Section2_5_Type62FactoryWrapperInteractiveBridge_Bit62ObjectId_PlaceMoveSceneReloadDismantleAndLegacySelfHeal()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("issue1_sec2_5_fac62");
        const string uid = "i1fac62";
        const string chapterId = "domain_1";
        const int chapterMapId = 2;

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            var map01Lv001Id = assets.LevelsByStrId["map01_lv001"].IdNum;
            Assert.Equal(21, map01Lv001Id);
            Assert.True(assets.TryResolveFactoryInteractiveTemplate("travel_pole_1", out var tpWrapper));
            Assert.Equal("int_fac_travel_pole_1", tpWrapper.InteractiveTemplateId);
            Assert.Equal(5, tpWrapper.FactoryInstIdPropertyKey);
            Assert.True(assets.TryResolveFactoryInteractiveTemplate("battle_medic_1", out var medicWrapper));
            Assert.Equal("int_fac_battle_medic_1", medicWrapper.InteractiveTemplateId);
            Assert.Equal(4, medicWrapper.FactoryInstIdPropertyKey);

            // 1. Pre-seed legacy save on disk with:
            //    - travel_pole_1 missing InteractiveObjectId (0)
            //    - battle_medic_1 carrying a non-bit-62 InteractiveObjectId (12345)
            var legacySave = DefaultPlayerFactory.CreateDefault(uid, assets);
            legacySave.Scene.LevelId = map01Lv001Id;
            var legCh1 = legacySave.Factory.GetOrAddChapter(chapterId);
            legCh1.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 8501,
                NodeType = 15,
                TemplateId = "travel_pole_1",
                MapId = chapterMapId,
                PosX = -355,
                PosY = 118,
                PosZ = -185,
                DirZ = 1,
                PrimaryComponentId = 85_000,
                InteractiveObjectId = 0UL // Missing ID -> must self-heal to bit-62
            });
            legCh1.Nodes.Add(new FactoryNodeRecord
            {
                NodeId = 8502,
                NodeType = 14,
                TemplateId = "battle_medic_1",
                MapId = chapterMapId,
                PosX = -350,
                PosY = 118,
                PosZ = -185,
                DirZ = 1,
                PrimaryComponentId = 85_100,
                InteractiveObjectId = 12345UL // Non-bit-62 ID -> must self-heal to bit-62
            });

            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            await File.WriteAllTextAsync(
                Path.Combine(playersDir, $"{uid}.json"),
                JsonSerializer.Serialize(legacySave, WriteJsonOpts));

            var loaded = await store.LoadOrCreateAsync(uid, assets);
            var healedPoleId = loaded.Factory.GetOrAddChapter(chapterId).Nodes.Single(n => n.NodeId == 8501).InteractiveObjectId;
            var healedMedicId = loaded.Factory.GetOrAddChapter(chapterId).Nodes.Single(n => n.NodeId == 8502).InteractiveObjectId;
            Assert.True(AssetManager.IsValidBit62InteractiveObjectId(healedPoleId));
            Assert.True(AssetManager.IsValidBit62InteractiveObjectId(healedMedicId));
            Assert.NotEqual(12345UL, healedMedicId);
            Assert.NotEqual(healedPoleId, healedMedicId);

            uint livePoleNodeId;
            ulong livePoleObjectId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var initSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var d1Sync = initSync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                Assert.Equal(healedPoleId, d1Sync.Nodes.Single(n => n.NodeId == 8501).InteractiveObject.ObjectId);
                Assert.Equal(healedMedicId, d1Sync.Nodes.Single(n => n.NodeId == 8502).InteractiveObject.ObjectId);

                // Finish loading map01_lv001 -> overworld SC_OBJECT_ENTER_VIEW must spawn healed type-62 factory wrappers!
                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv001Id });
                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 3101 });
                var loadMsgs = await CollectUntilAsync<SC_FLUSH_SYNC>(client);
                var loadInteractives = loadMsgs
                    .OfType<SC_OBJECT_ENTER_VIEW>()
                    .SelectMany(v => v.Detail.InteractiveList)
                    .ToList();

                var spawnedHealedPole = Assert.Single(loadInteractives, i => i.CommonInfo.Id == healedPoleId);
                Assert.Equal("int_fac_travel_pole_1", spawnedHealedPole.CommonInfo.Templateid);
                Assert.Equal(map01Lv001Id, spawnedHealedPole.CommonInfo.SceneNumId);
                Assert.Equal(healedPoleId, spawnedHealedPole.OriginId);
                Assert.Equal(17, spawnedHealedPole.Properties[5].RealType);
                Assert.Equal(8501L, Assert.Single(spawnedHealedPole.Properties[5].ValueIntList));

                var spawnedHealedMedic = Assert.Single(loadInteractives, i => i.CommonInfo.Id == healedMedicId);
                Assert.Equal("int_fac_battle_medic_1", spawnedHealedMedic.CommonInfo.Templateid);
                Assert.Equal(17, spawnedHealedMedic.Properties[4].RealType);
                Assert.Equal(8502L, Assert.Single(spawnedHealedMedic.Properties[4].ValueIntList));

                // 2. Live Place of travel_pole_1 with CSD_FACTORY_INTERACTIVE_PARAM (Position, Rotation, Properties)
                var placeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "fac62_place_pole",
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "travel_pole_1",
                        MapId = chapterMapId,
                        Position = new SCD_VEC3_INT { X = -345, Y = 118, Z = -180 },
                        Direction = new SCD_VEC3_INT { X = 0, Y = 90, Z = 0 },
                        InteractiveParam = new CSD_FACTORY_INTERACTIVE_PARAM
                        {
                            Position = new VECTOR { X = -343.5f, Y = 118.25f, Z = -178.5f },
                            Rotation = new VECTOR { X = 0f, Y = 90f, Z = 0f },
                            Properties =
                            {
                                [77] = new DYNAMIC_PARAMETER
                                {
                                    ValueType = 0,
                                    RealType = 5,
                                    ValueStringList = { "pole_custom_tag" }
                                }
                            }
                        }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, placeMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);

                // Verify SC_FACTORY_MODIFY_CHAPTER_NODES arrives BEFORE SC_OBJECT_ENTER_VIEW
                var placeNodeModIdx = placeMsgs.FindIndex(m => m is SC_FACTORY_MODIFY_CHAPTER_NODES);
                var placeEnterIdx = placeMsgs.FindIndex(m => m is SC_OBJECT_ENTER_VIEW);
                Assert.True(placeNodeModIdx >= 0 && placeEnterIdx > placeNodeModIdx);

                var placedProto = placeMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                livePoleNodeId = placedProto.NodeId;
                Assert.NotNull(placedProto.InteractiveObject);
                livePoleObjectId = placedProto.InteractiveObject.ObjectId;
                Assert.True(AssetManager.IsValidBit62InteractiveObjectId(livePoleObjectId));
                Assert.True((livePoleObjectId & AssetManager.Bit62EntityMask) != 0UL);
                Assert.Equal(0UL, livePoleObjectId & AssetManager.ClientSpawnedEntityBitMask);

                var placedInteractive = Assert.Single(
                    placeMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList),
                    i => i.CommonInfo.Id == livePoleObjectId);
                Assert.Equal(livePoleObjectId, placedInteractive.OriginId);
                Assert.Equal(5, placedInteractive.CommonInfo.Type);
                Assert.Equal("int_fac_travel_pole_1", placedInteractive.CommonInfo.Templateid);
                Assert.Equal(map01Lv001Id, placedInteractive.CommonInfo.SceneNumId);
                Assert.Equal(100.0, placedInteractive.CommonInfo.Hp);
                Assert.Equal(-343.5f, placedInteractive.CommonInfo.Position.X, 3);
                Assert.Equal(118.25f, placedInteractive.CommonInfo.Position.Y, 3);
                Assert.Equal(-178.5f, placedInteractive.CommonInfo.Position.Z, 3);
                Assert.Equal(90f, placedInteractive.CommonInfo.Rotation.Y, 3);
                Assert.Equal("pole_custom_tag", Assert.Single(placedInteractive.Properties[77].ValueStringList));
                Assert.Equal(17, placedInteractive.Properties[5].RealType);
                Assert.Equal((long)livePoleNodeId, Assert.Single(placedInteractive.Properties[5].ValueIntList));

                // 3. MoveNode updates transform and refreshes overworld entity (SC_OBJECT_LEAVE_VIEW -> SC_OBJECT_ENTER_VIEW)
                var moveMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "fac62_move_pole",
                    ChapterId = chapterId,
                    MoveNode = new CSD_FACTORY_OP_MOVE_NODE
                    {
                        NodeId = livePoleNodeId,
                        Position = new SCD_VEC3_INT { X = -340, Y = 119, Z = -175 },
                        Direction = new SCD_VEC3_INT { X = 0, Y = 270, Z = 0 },
                        InteractiveParam = new CSD_FACTORY_INTERACTIVE_PARAM
                        {
                            Position = new VECTOR { X = -338.5f, Y = 119.5f, Z = -173.5f },
                            Rotation = new VECTOR { X = 0f, Y = 270f, Z = 0f }
                        }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, moveMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);

                var moveLeaveIdx = moveMsgs.FindIndex(m => m is SC_OBJECT_LEAVE_VIEW);
                var moveEnterIdx = moveMsgs.FindIndex(m => m is SC_OBJECT_ENTER_VIEW);
                Assert.True(moveLeaveIdx >= 0 && moveEnterIdx > moveLeaveIdx);
                Assert.Contains(
                    moveMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().SelectMany(l => l.ObjList),
                    o => o.ObjType == 5 && o.ObjId == livePoleObjectId);

                var movedInteractive = Assert.Single(
                    moveMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList),
                    i => i.CommonInfo.Id == livePoleObjectId);
                Assert.Equal(-338.5f, movedInteractive.CommonInfo.Position.X, 3);
                Assert.Equal(119.5f, movedInteractive.CommonInfo.Position.Y, 3);
                Assert.Equal(-338.5f + 165.0f, movedInteractive.CommonInfo.Position.Z, 3); // -173.5f
                Assert.Equal(270f, movedInteractive.CommonInfo.Rotation.Y, 3);
                Assert.Equal((long)livePoleNodeId, Assert.Single(movedInteractive.Properties[5].ValueIntList));

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 3102 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // 4. Reconnect & re-enter scene -> persisted wrapper spawns via SC_OBJECT_ENTER_VIEW with same bit-62 ObjectId,
            //    then Dismantle emits SC_OBJECT_LEAVE_VIEW for that exact bit-62 ObjectId!
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var d1After = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                var syncedPole = Assert.Single(d1After.Nodes, n => n.NodeId == livePoleNodeId);
                Assert.Equal(livePoleObjectId, syncedPole.InteractiveObject.ObjectId);

                await client2.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv001Id });
                await client2.SendAsync(new CS_FLUSH_SYNC { ClientTs = 3103 });
                var reloadMsgs = await CollectUntilAsync<SC_FLUSH_SYNC>(client2);
                var reloadedPole = Assert.Single(
                    reloadMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList),
                    i => i.CommonInfo.Id == livePoleObjectId);
                Assert.Equal("int_fac_travel_pole_1", reloadedPole.CommonInfo.Templateid);
                Assert.Equal(-338.5f, reloadedPole.CommonInfo.Position.X, 3);
                Assert.Equal(270f, reloadedPole.CommonInfo.Rotation.Y, 3);
                Assert.Equal((long)livePoleNodeId, Assert.Single(reloadedPole.Properties[5].ValueIntList));

                // 5. Dismantle emits SC_OBJECT_LEAVE_VIEW for livePoleObjectId
                var dismMsgs = await SendOpAndCollectAsync(client2, new CS_FACTORY_OP
                {
                    Index = "fac62_dismantle_pole",
                    ChapterId = chapterId,
                    Dismantle = new CSD_FACTORY_OP_DISMANTLE
                    {
                        NodeId = livePoleNodeId,
                        ItemBackToDepot = true
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, dismMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
                Assert.Contains(livePoleNodeId, dismMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().RemoveNodes);
                Assert.Contains(
                    dismMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().SelectMany(l => l.ObjList),
                    o => o.ObjType == 5 && o.ObjId == livePoleObjectId);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    private static void AssertNo180Reversal(IList<SCD_VEC3_INT> pts)
    {
        Assert.True(pts.Count >= 2, $"Expected >= 2 conveyor points, got {pts.Count}.");
        for (var i = 1; i < pts.Count; i++)
        {
            var same = pts[i].X == pts[i - 1].X && pts[i].Y == pts[i - 1].Y && pts[i].Z == pts[i - 1].Z;
            Assert.False(same, $"Found consecutive duplicate point at index {i}: ({pts[i].X},{pts[i].Y},{pts[i].Z}).");
        }

        for (var i = 1; i + 1 < pts.Count; i++)
        {
            long v1x = (long)pts[i].X - pts[i - 1].X;
            long v1y = (long)pts[i].Y - pts[i - 1].Y;
            long v1z = (long)pts[i].Z - pts[i - 1].Z;

            long v2x = (long)pts[i + 1].X - pts[i].X;
            long v2y = (long)pts[i + 1].Y - pts[i].Y;
            long v2z = (long)pts[i + 1].Z - pts[i].Z;

            var crossX = v1y * v2z - v1z * v2y;
            var crossY = v1z * v2x - v1x * v2z;
            var crossZ = v1x * v2y - v1y * v2x;
            var dot = v1x * v2x + v1y * v2y + v1z * v2z;

            Assert.False(
                crossX == 0 && crossY == 0 && crossZ == 0 && dot < 0,
                $"Found 180-degree reversal at apex index {i}: ({pts[i - 1].X},{pts[i - 1].Y},{pts[i - 1].Z}) -> ({pts[i].X},{pts[i].Y},{pts[i].Z}) -> ({pts[i + 1].X},{pts[i + 1].Y},{pts[i + 1].Z}).");
        }
    }

    private static async Task<List<IMessage>> SendOpAndCollectAsync(HeadlessClient client, CS_FACTORY_OP req)
    {
        await client.SendAsync(req);
        return await CollectUntilAsync<SC_FACTORY_OP_RET>(client);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<T>(HeadlessClient client) where T : IMessage
    {
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var item = await client.ReadNextAsync(deadline - DateTime.UtcNow);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(T).Name}.");
            collected.Add(item.Value.Message);
            if (item.Value.Message is T)
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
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
        if (!Directory.Exists(dir))
            return;

        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 9)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException) when (attempt < 9)
            {
                Thread.Sleep(50);
            }
        }
    }
}
