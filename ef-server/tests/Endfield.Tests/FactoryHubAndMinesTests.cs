using System.Text.Json;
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
/// E2E and regression tests for Track 2:
/// - Playtest Bug #2A: 3D SCD_FAC_TRANSFORM.Mesh (MeshType = 0, 2 voxel AABB corners), rotated span swap,
///   non-zero Direction normalization, SCD_FACTORY_SYNC_BLACKBOARD.InventoryNodeId, dynamic SubHub.Level.
/// - Playtest Bug #2B: Option A Lv 1 base upgrade experience, unpurchased Lv 3 -> Lv 1 migration,
///   regional coupon seeding, and live CS_FACTORY_PANEL_STORE_BUY scene Bandwidth + SubHub.Level push.
/// - Playtest Bug #3B: All 211 extracted mine veins (94 domain_1 + 117 domain_2) and powered Miner / GasCollector production.
/// - Astra Module 3 Factory P1 &amp; P2 audit fixes: ItemBackToDepot=false bag+overflow conservation, FluidContainer component,
///   NodeId vs ComponentId disambiguation, UdPipe component ID &amp; BatchPlace blueprint links, SubmitItemToPendingData clamping,
///   partial conveyor IndexList split/trim, TravelPoleDefaultNext cleanup, FluidHeight, smallest-stack bottle freeing, and BatteryBurn power.
/// </summary>
public sealed class FactoryHubAndMinesTests
{
    private static readonly JsonSerializerOptions WriteJsonOpts = new()
    {
        WriteIndented = true
    };

    [Fact]
    public async Task MainBaseMesh_BlackboardInventoryNode_RotatedBuildingSpan_AndOptionALv1UpgradeLifecycle()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_hub_mesh_opt_a");
        const string uid = "fachub01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();

            // Pre-seed an existing endgame save matching live pre-fix saves on disk (e.g. 73y352y.json):
            // ScenePanelLevels = 3, all 54 FactoryPanelStores synthetically stuffed into PurchasedPanelStoreGoods
            // with 0 UnlockedBusLines & 0 BusFreeLimits, 999,999 regional coupons, and zero Direction (0,0,0).
            var legacyEndgame = DefaultPlayerFactory.CreateDefault(uid, assets);
            legacyEndgame.Factory.PurchasedPanelStoreGoods.Clear();
            legacyEndgame.Factory.PurchasedPanelStoreGoods.AddRange(assets.Extracted.FactoryPanelStores.Keys);
            legacyEndgame.Factory.UnlockedBusLines.Clear();
            legacyEndgame.Factory.BusFreeLimits.Clear();
            Assert.Equal(54, legacyEndgame.Factory.PurchasedPanelStoreGoods.Count);
            legacyEndgame.Wallet["item_domain_tundra_coupon"] = 999_999L;
            legacyEndgame.Wallet["item_domain_jinlong_coupon"] = 999_999L;
            foreach (var ch in legacyEndgame.Factory.Chapters.Values)
            {
                foreach (var sceneKey in ch.ScenePanelLevels.Keys.ToList())
                    ch.ScenePanelLevels[sceneKey] = 3;
                foreach (var n in ch.Nodes)
                {
                    n.DirX = 0;
                    n.DirY = 0;
                    n.DirZ = 0;
                }
            }

            // Also verify direct EnsureSchemaDefaults return value on a 54-good / 0-bus clone where only synthetic goods + panels need migration
            var directProbe = JsonSerializer.Deserialize<PlayerSaveData>(JsonSerializer.Serialize(legacyEndgame, WriteJsonOpts))!;
            Assert.True(DefaultPlayerFactory.EnsureSchemaDefaults(directProbe, assets));
            Assert.Empty(directProbe.Factory.PurchasedPanelStoreGoods);
            Assert.All(directProbe.Factory.Chapters.Values.SelectMany(c => c.ScenePanelLevels.Values), lv => Assert.Equal(1, lv));

            // Conversely, if a player genuinely purchased all 54 goods (UnlockedBusLines non-empty), EnsureSchemaDefaults preserves all 54 & Lv 3!
            var genuineAllBought = JsonSerializer.Deserialize<PlayerSaveData>(JsonSerializer.Serialize(legacyEndgame, WriteJsonOpts))!;
            genuineAllBought.Factory.UnlockedBusLines["map01_lv001"] = ["map01_lv001_bus_1"];
            _ = DefaultPlayerFactory.EnsureSchemaDefaults(genuineAllBought, assets);
            Assert.Equal(54, genuineAllBought.Factory.PurchasedPanelStoreGoods.Count);
            Assert.Equal(3, genuineAllBought.Factory.GetOrAddChapter("domain_1").ScenePanelLevels[2]);

            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            var savePath = Path.Combine(playersDir, $"{uid}.json");
            await File.WriteAllTextAsync(savePath, JsonSerializer.Serialize(legacyEndgame, WriteJsonOpts));

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);

                // Scope PanelStore must be cleared to 0 purchased goods so [E] upgrade terminals are fresh!
                var facScope = sync.OfType<SC_FACTORY_SYNC_SCOPE>().Single();
                Assert.Empty(facScope.PanelStore.Goods);

                // Wallet must have abundant regional coupons (>= 20M) migrated automatically
                var wallet = sync.OfType<SC_SYNC_WALLET>().Single();
                Assert.True(wallet.MoneyList.Single(m => m.Id == "item_domain_tundra_coupon").Amount >= 20_000_000L);
                Assert.True(wallet.MoneyList.Single(m => m.Id == "item_domain_jinlong_coupon").Amount >= 20_000_000L);

                // Domain 1 & Domain 2 hubs must have Transform.Mesh (MeshType=0, 2 corners), Direction=(0,0,1), and InventoryNodeId
                var domain1 = sync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_1");
                var d1MainHub = Assert.Single(domain1.Nodes, n => n.InstKey == "map01_lv001_sp_hub_1");
                Assert.Equal(d1MainHub.NodeId, domain1.Blackboard.InventoryNodeId);
                Assert.Equal(0, d1MainHub.Transform.Direction.X);
                Assert.Equal(0, d1MainHub.Transform.Direction.Y);
                Assert.Equal(1, d1MainHub.Transform.Direction.Z);
                Assert.NotNull(d1MainHub.Transform.Mesh);
                Assert.Equal(0, d1MainHub.Transform.Mesh.MeshType);
                Assert.Equal(2, d1MainHub.Transform.Mesh.Points.Count);
                // sp_hub_1 range is width=9, height=10, depth=9 -> maxCorner = minCorner + (8, 9, 8)
                var p0 = d1MainHub.Transform.Mesh.Points[0];
                var p1 = d1MainHub.Transform.Mesh.Points[1];
                Assert.Equal(d1MainHub.Transform.Position.X, p0.X);
                Assert.Equal(d1MainHub.Transform.Position.Y, p0.Y);
                Assert.Equal(d1MainHub.Transform.Position.Z, p0.Z);
                Assert.Equal(p0.X + 8, p1.X);
                Assert.Equal(p0.Y + 9, p1.Y);
                Assert.Equal(p0.Z + 8, p1.Z);

                // SubHub in map01_lv002 (sceneId 2) must start at Lv 1 after Option A reconciliation
                var d1SubHub = Assert.Single(domain1.Nodes, n => n.InstKey == "map01_lv002_sp_sub_hub_1_1");
                Assert.NotNull(d1SubHub.Transform.Mesh);
                Assert.Equal(2, d1SubHub.Transform.Mesh.Points.Count);
                var subHubComLv1 = Assert.Single(d1SubHub.Components, c => c.SubHub is not null).SubHub;
                Assert.Equal(1, subHubComLv1.Level);
                var scene2 = Assert.Single(domain1.Scenes, s => s.SceneId == 2);
                Assert.Equal(1, Assert.Single(scene2.Panels, p => p.Index == 0).Level);

                // Upgrade map01_lv002_region_2 -> pushes SC_FACTORY_MODIFY_CHAPTER_SCENE (with Bandwidth + Lv 2 Panel)
                // AND SC_FACTORY_MODIFY_CHAPTER_NODES (updating SubHub.Level to 2 live!)
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv002_region_2" });
                var buyLv2Msgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var sceneMod2 = Assert.Single(buyLv2Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_SCENE>());
                Assert.Equal(2, sceneMod2.SceneId);
                Assert.NotNull(sceneMod2.Bandwidth);
                Assert.True(sceneMod2.Bandwidth.Max > 0);
                Assert.Equal(2, Assert.Single(sceneMod2.Panels).Level);
                var nodeMod2 = Assert.Single(buyLv2Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>());
                var liveSubHub2 = Assert.Single(nodeMod2.Nodes, n => n.NodeId == d1SubHub.NodeId);
                Assert.Equal(2, Assert.Single(liveSubHub2.Components, c => c.SubHub is not null).SubHub.Level);

                // Upgrade map01_lv002_region_3 -> SubHub.Level becomes 3 live
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv002_region_3" });
                var buyLv3Msgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var liveSubHub3 = Assert.Single(buyLv3Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes, n => n.NodeId == d1SubHub.NodeId);
                Assert.Equal(3, Assert.Single(liveSubHub3.Components, c => c.SubHub is not null).SubHub.Level);

                // Place a non-square building (barbecue_1: width=2, height=1, depth=1) rotated 90 deg (DirX=1, DirZ=0) -> spanX=1, spanZ=2
                var rotPlaceMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "mesh_rot90",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "barbecue_1",
                        MapId = 2,
                        Position = new SCD_VEC3_INT { X = 100, Y = 50, Z = 200 },
                        Direction = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 }
                    }
                });
                var rotProto = rotPlaceMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.Equal(0, rotProto.Transform.Mesh.MeshType);
                Assert.Equal(100, rotProto.Transform.Mesh.Points[0].X);
                Assert.Equal(100, rotProto.Transform.Mesh.Points[1].X); // spanX = depth = 1 -> 100 + 1 - 1 = 100
                Assert.Equal(200, rotProto.Transform.Mesh.Points[0].Z);
                Assert.Equal(201, rotProto.Transform.Mesh.Points[1].Z); // spanZ = width = 2 -> 200 + 2 - 1 = 201

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 2001 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect: purchased map01_lv002 stays at Lv 3 while unpurchased scenes stay at Lv 1!
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var domain1After = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_1");
                Assert.Equal(3, Assert.Single(domain1After.Scenes, s => s.SceneId == 2).Panels.Single().Level);
                Assert.Equal(1, Assert.Single(domain1After.Scenes, s => s.SceneId == 21).Panels.Single().Level);
                var subHubAfter = Assert.Single(domain1After.Nodes, n => n.InstKey == "map01_lv002_sp_sub_hub_1_1");
                Assert.Equal(3, Assert.Single(subHubAfter.Components, c => c.SubHub is not null).SubHub.Level);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Extracted211Mines_AndPoweredMinerAndGasCollectorProductionIntoCache()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_211_mines");
        const string uid = "facmine01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var factoryHandlers = app.Services.GetRequiredService<FactoryHandlers>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            // Verify all 211 mines (94 domain_1 + 117 domain_2) and all 6 ore/gas item types
            Assert.Equal(211, assets.AllFactoryMines.Count);
            Assert.Equal(94, assets.FactoryMinesByChapter["domain_1"].Count);
            Assert.Equal(117, assets.FactoryMinesByChapter["domain_2"].Count);

            var d1Originium = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_originium_ore");
            var d1Quartz = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_quartz_sand");
            var d1Iron = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_iron_ore");
            var d2Copper = assets.FactoryMinesByChapter["domain_2"].First(m => m.ItemId == "item_copper_ore");
            var d2GasInert = assets.FactoryMinesByChapter["domain_2"].First(m => m.ItemId == "item_gas_inert");
            var d2GasXiranite = assets.FactoryMinesByChapter["domain_2"].First(m => m.ItemId == "item_gas_xiranite");

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // Place miner_1 (3x3, center at Pos + (1,0,1)) on Originium, miner_2 on Quartz, miner_3 on Iron in domain_1
            var m1Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_m1",
                ChapterId = "domain_1",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_1",
                    MapId = 2,
                    Position = new SCD_VEC3_INT { X = d1Originium.Trans.VoxelX - 1, Y = d1Originium.Trans.VoxelY, Z = d1Originium.Trans.VoxelZ - 1 }
                }
            });
            var m1Proto = m1Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            Assert.Equal(4, m1Proto.NodeType);
            Assert.True(m1Proto.ComponentPos.ContainsKey(16));
            var m1Collector = Assert.Single(m1Proto.Components, c => c.Collector is not null);
            Assert.Equal(7, m1Collector.ComponentType);
            Assert.Equal("item_originium_ore", Assert.Single(m1Collector.Collector.ItemsRound).Id);

            await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_m2",
                ChapterId = "domain_1",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_2",
                    MapId = 2,
                    Position = new SCD_VEC3_INT { X = d1Quartz.Trans.VoxelX, Y = d1Quartz.Trans.VoxelY, Z = d1Quartz.Trans.VoxelZ }
                }
            });

            await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_m3",
                ChapterId = "domain_1",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_3",
                    MapId = 2,
                    Position = new SCD_VEC3_INT { X = d1Iron.Trans.VoxelX - 1, Y = d1Iron.Trans.VoxelY, Z = d1Iron.Trans.VoxelZ - 1 }
                }
            });

            // Place incompatible miner_1 on Copper vein in domain_2 -> mineable check must NOT bind copper to miner_1!
            var badMinerMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_m1_copper",
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_1",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = d2Copper.Trans.VoxelX - 1, Y = d2Copper.Trans.VoxelY, Z = d2Copper.Trans.VoxelZ - 1 }
                }
            });
            var badMinerNodeId = badMinerMsgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

            // Place compatible miner_4 on Copper vein and gas_pump_1 on GasInert & GasXiranite veins in domain_2
            var m4Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_m4_copper",
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_4",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = d2Copper.Trans.VoxelX - 1, Y = d2Copper.Trans.VoxelY, Z = d2Copper.Trans.VoxelZ - 1 }
                }
            });
            var m4NodeId = m4Msgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

            var gas1Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_gas_inert",
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "gas_pump_1",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = d2GasInert.Trans.VoxelX - 1, Y = d2GasInert.Trans.VoxelY, Z = d2GasInert.Trans.VoxelZ - 1 }
                }
            });
            var gas1Proto = gas1Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            Assert.Equal(50, gas1Proto.NodeType);
            Assert.True(gas1Proto.ComponentPos.ContainsKey(107));
            var gas1Com = Assert.Single(gas1Proto.Components, c => c.GasCollector is not null);
            Assert.Equal(54, gas1Com.ComponentType);
            Assert.Equal("item_gas_inert", Assert.Single(gas1Com.GasCollector.ItemsRound).Id);

            var gas2Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "place_gas_xiranite",
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "gas_pump_1",
                    MapId = 85,
                    Position = new SCD_VEC3_INT { X = d2GasXiranite.Trans.VoxelX - 1, Y = d2GasXiranite.Trans.VoxelY, Z = d2GasXiranite.Trans.VoxelZ - 1 }
                }
            });
            var gas2NodeId = gas2Msgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

            // Tick 3 rounds in domain_1 and domain_2 -> verify ore/gas produced into node.CacheItems!
            var d1Completed = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_1", rounds: 3);
            Assert.Equal(9, d1Completed); // 3 miners * 3 rounds
            var ch1 = liveCtx.Player.Factory.GetOrAddChapter("domain_1");
            Assert.Contains(ch1.Nodes, n => n.CacheItems.GetValueOrDefault("item_originium_ore") == 3);
            Assert.Contains(ch1.Nodes, n => n.CacheItems.GetValueOrDefault("item_quartz_sand") == 3);
            Assert.Contains(ch1.Nodes, n => n.CacheItems.GetValueOrDefault("item_iron_ore") == 3);

            var d2Completed = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_2", rounds: 4);
            Assert.True(d2Completed >= 12);
            var ch2 = liveCtx.Player.Factory.GetOrAddChapter("domain_2");
            Assert.False(ch2.Nodes.Single(n => n.NodeId == badMinerNodeId).CacheItems.ContainsKey("item_copper_ore"));
            Assert.Equal(4, ch2.Nodes.Single(n => n.NodeId == m4NodeId).CacheItems["item_copper_ore"]);
            Assert.Equal(4, ch2.Nodes.Single(n => n.NodeId == gas1Proto.NodeId).CacheItems["item_gas_inert"]);
            Assert.Equal(4, ch2.Nodes.Single(n => n.NodeId == gas2NodeId).CacheItems["item_gas_xiranite"]);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task AstraFactoryAuditFixes_P1AndP2_ConservationFluidContainerDisambiguationConveyorSplitAndBatteryBurn()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_astra_p1_p2");
        const string uid = "facastra01";
        const string chapterId = "domain_2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var factoryHandlers = app.Services.GetRequiredService<FactoryHandlers>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var chapter = liveCtx.Player.Factory.GetOrAddChapter(chapterId);

            // --- P1-7: Dismantle with ItemBackToDepot = false puts items in Bag first and overflows excess to FactoryDepot ---
            liveCtx.Player.ItemBag.BagGrids.Clear();
            for (var i = 0; i < 99; i++)
                liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_proc_bomb_1", Count = 50 };
            // Only 1 free slot (slot 99, max stack 50 for item_originium_ore)
            liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId).Remove("item_originium_ore");

            var stId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p17_place",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "storager_1", MapId = 85, Position = new SCD_VEC3_INT { X = 10, Y = 0, Z = 10 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var stNode = chapter.Nodes.Single(n => n.NodeId == stId);
            stNode.CacheItems["item_originium_ore"] = 40;
            stNode.GridBoxSlots = new Dictionary<int, FactoryGridSlotRecord>
            {
                [0] = new() { Id = "item_originium_ore", Count = 35 } // Total = 75 -> 50 into bag[99], 25 overflow into FactoryDepot!
            };

            var dismMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p17_dismantle_bag",
                ChapterId = chapterId,
                Dismantle = new CSD_FACTORY_OP_DISMANTLE { NodeId = stId, ItemBackToDepot = false }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, dismMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
            Assert.Contains(dismMsgs, m => m is SC_ITEM_BAG_SCOPE_MODIFY);
            Assert.Equal("item_originium_ore", liveCtx.Player.ItemBag.BagGrids[99].Id);
            Assert.Equal(50, liveCtx.Player.ItemBag.BagGrids[99].Count);
            Assert.Equal(25, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_originium_ore"]);

            // --- P1-8 & P2 FluidHeight: FluidContainer emits SCD_FAC_COM_FLUID_CONTAINER.HoldItem; reversed empty pipe has FluidHeight == 0 ---
            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_fbottle_iron_water"] = 12;
            var tankMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p18_tank",
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "liquid_storager_1", MapId = 85, Position = new SCD_VEC3_INT { X = 20, Y = 0, Z = 20 } }
            });
            var tankProto = tankMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            Assert.Equal(28, tankProto.NodeType);
            var emptyTankCom = Assert.Single(tankProto.Components, c => c.FluidContainer is not null);
            Assert.Equal(0, emptyTankCom.FluidContainer.HoldItem.Count);

            var fillMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p18_fill",
                ChapterId = chapterId,
                FillingFluidComWithDepot = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_DEPOT
                {
                    ComponentId = emptyTankCom.ComponentId,
                    ItemId = "item_fbottle_iron_water"
                }
            });
            var filledTankCom = Assert.Single(fillMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components, c => c.FluidContainer is not null);
            Assert.Equal("item_liquid_water", filledTankCom.FluidContainer.HoldItem.Id);
            Assert.Equal(12, filledTankCom.FluidContainer.HoldItem.Count);

            var pipeId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_pipe",
                ChapterId = chapterId,
                PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                {
                    TemplateId = "log_pipe_1",
                    MapId = 85,
                    DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                    Points = { new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }, new SCD_VEC3_INT { X = 3, Y = 0, Z = 0 } }
                }
            })).OfType<SC_FACTORY_OP_RET>().Single().PlaceConveyor.NodeId[0];
            var revPipeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_rev_pipe",
                ChapterId = chapterId,
                ReverseFluidConveyorDirection = new CSD_FACTORY_OP_REVERSE_FLUID_CONVEYOR_DIRECTION { NodeId = pipeId }
            });
            var revPipeCom = Assert.Single(revPipeMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single().Components, c => c.FluidConveyor is not null);
            Assert.Equal(0, revPipeCom.FluidConveyor.FluidHeight); // Empty reversed pipe must NOT report FluidHeight = 1!

            // --- P1-9: NodeId == 100 vs PrimaryComponentId == 100 disambiguation + BatchPlace FluidUdPipe blueprint links ---
            var firstNodeWithCom100 = chapter.Nodes.First(n => n.PrimaryComponentId == 100);
            firstNodeWithCom100.CacheItems["item_iron_ore"] = 17;
            var node100 = new FactoryNodeRecord
            {
                NodeId = 100,
                NodeType = 13,
                TemplateId = "storager_1",
                MapId = 85,
                PosX = 30,
                PosY = 0,
                PosZ = 30,
                DirZ = 1,
                PrimaryComponentId = 5000,
                CacheItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_quartz_sand"] = 9 }
            };
            chapter.Nodes.Add(node100);

            var drain100Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p19_drain_node100",
                ChapterId = chapterId,
                MoveAllCacheOutItemToBag = new CSD_FACTORY_OP_MOVE_ALL_CACHE_OUT_ITEM_TO_BAG { NodeId = 100 }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, drain100Msgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
            Assert.Empty(node100.CacheItems);
            Assert.Equal(17, firstNodeWithCom100.CacheItems["item_iron_ore"]); // Node with PrimaryComponentId=100 untouched!
            Assert.Equal(9, liveCtx.Player.ItemBag.BagGrids.Values.Where(g => g.Id == "item_quartz_sand").Sum(g => g.Count));

            var bpUdMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p19_bp_udpipe",
                ChapterId = chapterId,
                BatchPlace = new CSD_FACTORY_OP_BATCH_PLACE
                {
                    MapId = 85,
                    Nodes =
                    {
                        new CSD_BATCH_PLACE_NODE
                        {
                            NodeId = 10,
                            TemplateId = "udpipe_loader_1",
                            Position = new SCD_VEC3_INT { X = 40, Y = 0, Z = 40 },
                            Coms =
                            {
                                new CSD_BATCH_PLACE_COM
                                {
                                    FluidUdPipe = new CSD_BATCH_PLACE_FLUID_UD_PIPE { PeerBlueprintNodeId = 20 }
                                }
                            }
                        },
                        new CSD_BATCH_PLACE_NODE
                        {
                            NodeId = 20,
                            TemplateId = "udpipe_unloader_1",
                            Position = new SCD_VEC3_INT { X = 45, Y = 0, Z = 45 }
                        }
                    }
                }
            });
            var bpUdNodes = bpUdMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes;
            var bpLoader = bpUdNodes.Single(n => n.TemplateId == "udpipe_loader_1");
            var bpUnloader = bpUdNodes.Single(n => n.TemplateId == "udpipe_unloader_1");
            var bpLoaderUdCom = Assert.Single(bpLoader.Components, c => c.UdPipe is not null);
            var bpUnloaderUdCom = Assert.Single(bpUnloader.Components, c => c.UdPipe is not null);
            Assert.Equal((ulong)bpUnloaderUdCom.ComponentId, bpLoaderUdCom.UdPipe.ConnComId);
            Assert.Equal((ulong)bpLoaderUdCom.ComponentId, bpUnloaderUdCom.UdPipe.ConnComId);

            // P2: DismantleBatch of both linked UD pipes must NOT emit removed nodes in SC_FACTORY_MODIFY_CHAPTER_NODES.Nodes
            var batchDismUdMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_dism_both_ud",
                ChapterId = chapterId,
                DismantleBatch = new CSD_FACTORY_OP_DISMANTLE_BATCH
                {
                    ItemBackToDepot = true,
                    Dismantles =
                    {
                        new CSD_FACTORY_OP_DISMANTLE { NodeId = bpLoader.NodeId, ItemBackToDepot = true },
                        new CSD_FACTORY_OP_DISMANTLE { NodeId = bpUnloader.NodeId, ItemBackToDepot = true }
                    }
                }
            });
            var batchDismMod = batchDismUdMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single();
            Assert.DoesNotContain(batchDismMod.Nodes, n => n.NodeId == bpLoader.NodeId || n.NodeId == bpUnloader.NodeId);
            Assert.Contains(bpLoader.NodeId, batchDismMod.RemoveNodes);
            Assert.Contains(bpUnloader.NodeId, batchDismMod.RemoveNodes);

            // --- P1-10: SubmitItemToPendingData clamps excess items + DismantleBoxConveyor partial IndexList splits conveyor ---
            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"] = 50;
            chapter.PendingBatches[7] = new FactoryPendingBatchRecord
            {
                SlotId = 7,
                PreCostItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_iron_bottle"] = 6 },
                Nodes = [new FactoryNodeRecord { TemplateId = "travel_pole_1", NodeType = 15, MapId = 85, PosX = 60, PosY = 0, PosZ = 60 }]
            };
            var clampSubMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p110_clamp_sub",
                ChapterId = chapterId,
                SubmitItemToPendingData = new CSD_FACTORY_OP_SUBMIT_ITEM_TO_PENDING_DATA
                {
                    SlotId = 7,
                    SubmitItems = { ["item_iron_bottle"] = 25 } // Only 6 needed!
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, clampSubMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
            Assert.Equal(44, liveCtx.Player.ItemBag.GetOrAddFactoryDepot(chapterId)["item_iron_bottle"]); // Clamped to 6!

            var beltId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p110_belt",
                ChapterId = chapterId,
                PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                {
                    TemplateId = "log_belt_01",
                    MapId = 85,
                    DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                    Points =
                    {
                        new SCD_VEC3_INT { X = 0, Y = 0, Z = 10 },
                        new SCD_VEC3_INT { X = 1, Y = 0, Z = 10 },
                        new SCD_VEC3_INT { X = 2, Y = 0, Z = 10 },
                        new SCD_VEC3_INT { X = 3, Y = 0, Z = 10 },
                        new SCD_VEC3_INT { X = 4, Y = 0, Z = 10 }
                    }
                }
            })).OfType<SC_FACTORY_OP_RET>().Single().PlaceConveyor.NodeId[0];
            var beltNode = chapter.Nodes.Single(n => n.NodeId == beltId);
            beltNode.ConveyorItems = new Dictionary<int, FactoryGridSlotRecord>
            {
                [0] = new() { Id = "item_copper_ore", Count = 1 },
                [2] = new() { Id = "item_copper_ore", Count = 2 }, // Middle point to be dismantled
                [4] = new() { Id = "item_copper_ore", Count = 3 }
            };

            var splitBeltMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p110_split_belt",
                ChapterId = chapterId,
                DismantleBoxConveyor = new CSD_FACTORY_OP_DISMANTLE_BOX_CONVEYOR
                {
                    NodeId = beltId,
                    IndexList = { 2 },
                    ItemBackToDepot = false
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, splitBeltMsgs.OfType<SC_FACTORY_OP_RET>().Single().RetCode);
            var splitModNodes = splitBeltMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes;
            Assert.Equal(2, splitModNodes.Count); // Original segment [0,1] + split segment [3,4]
            Assert.Equal(2, beltNode.ConveyorPoints!.Count);
            Assert.Equal(2, liveCtx.Player.ItemBag.BagGrids.Values.Where(g => g.Id == "item_copper_ore").Sum(g => g.Count));

            // --- P2: TravelPoleDefaultNext cleared on target dismantle ---
            var tp1Id = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_tp1", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "travel_pole_1", MapId = 85, Position = new SCD_VEC3_INT { X = 70, Y = 0, Z = 70 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var tp2Id = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_tp2", ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "travel_pole_1", MapId = 85, Position = new SCD_VEC3_INT { X = 75, Y = 0, Z = 75 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var tp1 = chapter.Nodes.Single(n => n.NodeId == tp1Id);
            await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_tp_link", ChapterId = chapterId,
                SetTravelPoleDefaultNext = new CSD_FACTORY_OP_SET_TRAVEL_POLE_DEFAULT_NEXT { ComponentId = tp1.PrimaryComponentId, DefaultNext = tp2Id }
            });
            Assert.Equal(tp2Id, tp1.TravelPoleDefaultNext);
            var dismTp2Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_tp_dism2", ChapterId = chapterId,
                Dismantle = new CSD_FACTORY_OP_DISMANTLE { NodeId = tp2Id, ItemBackToDepot = true }
            });
            Assert.Equal(0u, tp1.TravelPoleDefaultNext);
            var updatedTp1Proto = Assert.Single(dismTp2Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes, n => n.NodeId == tp1Id);
            Assert.Equal(0u, Assert.Single(updatedTp1Proto.Components, c => c.TravelPole is not null).TravelPole.DefaultNext);

            // --- P2: Full 100-slot bag prioritizes freeing smaller empty-bottle stack (slot 0 has 50, slot 99 has 3 -> converts 5!) ---
            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_iron_bottle", Count = 50 };
            for (var i = 1; i < 99; i++)
                liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_proc_bomb_1", Count = 50 };
            liveCtx.Player.ItemBag.BagGrids[99] = new BagGridRecord { GridIndex = 99, Id = "item_iron_bottle", Count = 3 };

            var smallStackFillRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_small_stack",
                ChapterId = chapterId,
                TakeOutFluidFromLiquidBody = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_LIQUID_BODY
                {
                    LiquidBodyInstKey = "water_pool",
                    BottleItems = { new ITEM_BUNDLE { Id = "item_iron_bottle", Count = 5 } }
                }
            })).OfType<SC_FACTORY_OP_RET>().Single();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, smallStackFillRet.RetCode);
            Assert.Equal(RET_FLUID_WITH_LIQUID_BODY.Ok, smallStackFillRet.TakeOutFluidFromLiquidBody.Ret);
            Assert.Equal(48, liveCtx.Player.ItemBag.BagGrids[0].Count); // 3 from slot 99 + 2 from slot 0
            Assert.Equal("item_fbottle_iron_water", liveCtx.Player.ItemBag.BagGrids[99].Id);
            Assert.Equal(5, liveCtx.Player.ItemBag.BagGrids[99].Count);

            // --- P2: BatteryBurn.EnergyCurrent > 0 powers a hubless chapter and stops once exhausted ---
            var ch1 = liveCtx.Player.Factory.GetOrAddChapter("domain_1");
            ch1.Nodes.Clear();
            ch1.PowerSaveCurrent = 0;
            var d1Quartz = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_quartz_sand");
            await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_batt_miner",
                ChapterId = "domain_1",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "miner_2", // PowerCost = 5
                    MapId = 2,
                    Position = new SCD_VEC3_INT { X = d1Quartz.Trans.VoxelX, Y = d1Quartz.Trans.VoxelY, Z = d1Quartz.Trans.VoxelZ }
                }
            });
            var psId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
            {
                Index = "p2_batt_ps",
                ChapterId = "domain_1",
                Place = new CSD_FACTORY_OP_PLACE { TemplateId = "power_station_1", MapId = 2, Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 } }
            })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
            var psNode = ch1.Nodes.Single(n => n.NodeId == psId);

            // Empty power_station_1 provides 0 power -> chapter stalled!
            Assert.True(LoginSyncService.ComputeChapterPower(ch1).IsStopByPower);
            Assert.Equal(0, await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_1", rounds: 2));

            // Load 2 energy units -> powers 2 rounds, then drains to 0!
            psNode.BatteryBurn = new FactoryBatteryBurnState { BurnItemId = "item_proc_battery_1", EnergyLoaded = 2, EnergyCurrent = 2 };
            ch1.PowerSaveCurrent = 0;
            Assert.False(LoginSyncService.ComputeChapterPower(ch1).IsStopByPower);
            Assert.Equal(1, await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_1", rounds: 1));
            Assert.Equal(1, psNode.BatteryBurn.EnergyCurrent);
            ch1.PowerSaveCurrent = 0;
            Assert.Equal(1, await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_1", rounds: 1));
            Assert.Equal(0, psNode.BatteryBurn.EnergyCurrent);
            ch1.PowerSaveCurrent = 0;
            Assert.True(LoginSyncService.ComputeChapterPower(ch1).IsStopByPower);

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
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
