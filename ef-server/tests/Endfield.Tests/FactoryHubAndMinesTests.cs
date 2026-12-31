using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Admin;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

            // Even when stale partial bus records survive (e.g. story -> endgame preset toggle),
            // a synthetic 54-good save that doesn't match ALL catalog bus lines & bus free limits MUST be cleared!
            var partialStaleBus = JsonSerializer.Deserialize<PlayerSaveData>(JsonSerializer.Serialize(legacyEndgame, WriteJsonOpts))!;
            partialStaleBus.Factory.UnlockedBusLines["map01_lv001"] = ["map01_lv001_bus_1"];
            Assert.True(DefaultPlayerFactory.EnsureSchemaDefaults(partialStaleBus, assets));
            Assert.Empty(partialStaleBus.Factory.PurchasedPanelStoreGoods);
            Assert.Equal(1, partialStaleBus.Factory.GetOrAddChapter("domain_1").ScenePanelLevels[2]);

            // Conversely, if a player genuinely owns all 54 goods with ALL corresponding bus lines & bus free limits,
            // EnsureSchemaDefaults preserves all 54 goods & Lv 3!
            var genuineAllBought = JsonSerializer.Deserialize<PlayerSaveData>(JsonSerializer.Serialize(legacyEndgame, WriteJsonOpts))!;
            genuineAllBought.Factory.PurchasedPanelStoreGoods.Clear();
            DefaultPlayerFactory.UnlockAllPanelStoreGoods(genuineAllBought, assets);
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
            var m4Proto = m4Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
            Assert.Equal(36, m4Proto.NodeType);
            Assert.True(m4Proto.ComponentPos.ContainsKey(106));
            Assert.False(m4Proto.ComponentPos.ContainsKey(16));
            Assert.DoesNotContain(m4Proto.Components, c => c.Collector is not null);
            var m4WaterCom = Assert.Single(m4Proto.Components, c => c.WaterCollector is not null);
            Assert.Equal(39, m4WaterCom.ComponentType);
            Assert.Equal("item_copper_ore", Assert.Single(m4WaterCom.WaterCollector.ItemsRound).Id);
            Assert.True(m4Proto.ComponentPos.ContainsKey(46));
            Assert.True(m4Proto.ComponentPos.ContainsKey(51));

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
            Assert.True(gas1Proto.ComponentPos.ContainsKey(51));
            Assert.False(gas1Proto.ComponentPos.ContainsKey(34));
            Assert.False(gas1Proto.ComponentPos.ContainsKey(56));
            Assert.DoesNotContain(gas1Proto.Components, c => c.FluidContainer is not null);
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

            // P2-01: miner_4 requires item_liquid_water (1 per round) — with zero water, it must NOT produce copper!
            var ch2 = liveCtx.Player.Factory.GetOrAddChapter("domain_2");
            var m4Node = ch2.Nodes.Single(n => n.NodeId == m4NodeId);
            var d2NoWaterCompleted = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_2", rounds: 2);
            Assert.Equal(4, d2NoWaterCompleted); // Only the 2 gas pumps * 2 rounds; miner_4 stalled without water!
            Assert.False(m4Node.CacheItems.ContainsKey("item_copper_ore"));
            Assert.False(ch2.Nodes.Single(n => n.NodeId == badMinerNodeId).CacheItems.ContainsKey("item_copper_ore"));
            Assert.Equal(2, ch2.Nodes.Single(n => n.NodeId == gas1Proto.NodeId).CacheItems["item_gas_inert"]);
            Assert.Equal(2, ch2.Nodes.Single(n => n.NodeId == gas2NodeId).CacheItems["item_gas_xiranite"]);

            // Supply 4 units of item_liquid_water to miner_4 -> next 4 rounds produce 4 copper and consume all 4 water!
            m4Node.CacheItems["item_liquid_water"] = 4;
            var d2Completed = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_2", rounds: 4);
            Assert.Equal(12, d2Completed); // miner_4 (4) + 2 gas pumps (8)
            Assert.False(ch2.Nodes.Single(n => n.NodeId == badMinerNodeId).CacheItems.ContainsKey("item_copper_ore"));
            Assert.Equal(4, m4Node.CacheItems["item_copper_ore"]);
            Assert.Equal(0, m4Node.CacheItems.GetValueOrDefault("item_liquid_water"));
            Assert.Equal(6, ch2.Nodes.Single(n => n.NodeId == gas1Proto.NodeId).CacheItems["item_gas_inert"]);
            Assert.Equal(6, ch2.Nodes.Single(n => n.NodeId == gas2NodeId).CacheItems["item_gas_xiranite"]);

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

    [Fact]
    public async Task Round2P0_RuntimeProductionTicker_AdvancesPoweredMinerLiveOverTcpAndPersistsToDisk()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_r2_p0_ticker");
        const string uid = "factick01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            // Verify FactoryProductionTicker is registered as a hosted BackgroundService in DI.
            var ticker = app.Services.GetServices<IHostedService>().OfType<FactoryProductionTicker>().SingleOrDefault();
            Assert.NotNull(ticker);

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var d1Originium = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_originium_ore");
            uint minerNodeId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

                // Place a powered miner_1 on an originium vein in domain_1 — do NOT call TickProductionAsync manually!
                var placeMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "ticker_m1",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "miner_1",
                        MapId = 2,
                        Position = new SCD_VEC3_INT
                        {
                            X = d1Originium.Trans.VoxelX - 1,
                            Y = d1Originium.Trans.VoxelY,
                            Z = d1Originium.Trans.VoxelZ - 1
                        }
                    }
                });
                minerNodeId = placeMsgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                // Wait for the real background PeriodicTimer (3s) to push SC_FACTORY_MODIFY_CHAPTER_NODES with produced ore + SC_FACTORY_HS!
                var sawMinerCachePush = false;
                var sawPowerHsPush = false;
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
                while (DateTime.UtcNow < deadline && (!sawMinerCachePush || !sawPowerHsPush))
                {
                    var next = await client.ReadNextAsync(deadline - DateTime.UtcNow);
                    if (next is null)
                        break;

                    if (next.Value.Message is SC_FACTORY_MODIFY_CHAPTER_NODES mod &&
                        mod.ChapterId == "domain_1")
                    {
                        var mNode = mod.Nodes.FirstOrDefault(n => n.NodeId == minerNodeId);
                        var cacheCom = mNode?.Components.FirstOrDefault(c => c.Cache is not null)?.Cache;
                        if (cacheCom?.Items.Any(i => i.Id == "item_originium_ore" && i.Count >= 1) == true)
                            sawMinerCachePush = true;
                    }
                    else if (next.Value.Message is SC_FACTORY_HS hs && hs.ChapterId == "domain_1")
                    {
                        sawPowerHsPush = true;
                    }
                }

                Assert.True(sawMinerCachePush, "Expected background FactoryProductionTicker to push SC_FACTORY_MODIFY_CHAPTER_NODES with produced ore.");
                Assert.True(sawPowerHsPush, "Expected background FactoryProductionTicker to push SC_FACTORY_HS.");

                // Verify non-blocking PlayerLock behavior: holding the lock causes TickOnceAsync to skip gracefully without stalling!
                var playerLock = sessions.GetPlayerLock(uid);
                await playerLock.WaitAsync();
                try
                {
                    var skippedCount = await ticker!.TickOnceAsync();
                    Assert.Equal(0, skippedCount);
                }
                finally
                {
                    playerLock.Release();
                }

                // Verify sessions with !IsFullSyncCompleted are skipped by TickOnceAsync.
                var unsyncedRegistry = new SessionRegistry();
                var unsyncedPlayer = DefaultPlayerFactory.CreateDefault("unsync01", assets);
                var unsyncedCh = unsyncedPlayer.Factory.GetOrAddChapter("domain_1");
                unsyncedCh.Nodes.Add(new FactoryNodeRecord
                {
                    NodeId = 9001,
                    NodeType = 4,
                    TemplateId = "miner_1",
                    MapId = 2,
                    PosX = d1Originium.Trans.VoxelX - 1,
                    PosY = d1Originium.Trans.VoxelY,
                    PosZ = d1Originium.Trans.VoxelZ - 1,
                    DirZ = 1,
                    MiningItemId = "item_originium_ore",
                    PrimaryComponentId = 9000
                });
                var unsyncedCtx = new PlayerSessionContext(
                    session: null!,
                    unsyncedPlayer,
                    assets,
                    app.Services.GetRequiredService<IPlayerStore>());
                Assert.False(unsyncedCtx.IsFullSyncCompleted);
                unsyncedRegistry.Register(unsyncedCtx);
                var isolatedTicker = new FactoryProductionTicker(
                    unsyncedRegistry,
                    app.Services.GetRequiredService<FactoryHandlers>(),
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<FactoryProductionTicker>.Instance);
                Assert.Equal(0, await isolatedTicker.TickOnceAsync());
                Assert.Empty(unsyncedCh.Nodes.Single(n => n.NodeId == 9001).CacheItems);
            }

            // Reconnect cold and confirm background-ticked ore was persisted to disk!
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var d1After = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_1");
                var persistedMiner = Assert.Single(d1After.Nodes, n => n.NodeId == minerNodeId);
                var cache = Assert.Single(persistedMiner.Components, c => c.Cache is not null).Cache;
                Assert.Contains(cache.Items, i => i.Id == "item_originium_ore" && i.Count >= 1);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Round2P1Fixes_BatchRotation_ChapterAndElevationMines_SelectorExploit_RepeatedColdLogins_BatteryFuel_AndAtomicConveyor()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_r2_p1");
        const string uid = "facr2p1";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var factoryHandlers = app.Services.GetRequiredService<FactoryHandlers>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            uint pipeNodeId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                var ch1 = liveCtx.Player.Factory.GetOrAddChapter("domain_1");
                var ch2 = liveCtx.Player.Factory.GetOrAddChapter("domain_2");

                // --- P1-02: BatchMove 90-degree rotation of non-square barbecue_1 (2x1 -> 1x2) rotates Dir vector & footprint ---
                var bbqId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bbq_place",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "barbecue_1",
                        MapId = 2,
                        Position = new SCD_VEC3_INT { X = 10, Y = 5, Z = 20 },
                        Direction = new SCD_VEC3_INT { X = 0, Y = 0, Z = 1 }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;

                var rot90Msgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bbq_rot90",
                    ChapterId = "domain_1",
                    BatchMove = new CSD_FACTORY_OP_BATCH_MOVE
                    {
                        RelatedPos = new CSD_FACTORY_AREA_RELATED_POS
                        {
                            AreaStartPos = new SCD_VEC3_INT { X = 10, Y = 5, Z = 20 },
                            AreaOffset = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 },
                            AreaRotate = new SCD_VEC3_INT { X = 0, Y = 90, Z = 0 }
                        },
                        MoveNodes = { new CSD_FACTORY_OP_BATCH_MOVE_NODE { NodeId = bbqId } }
                    }
                });
                var bbqProto = rot90Msgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == bbqId);
                Assert.Equal((1, 0, 0), (bbqProto.Transform.Direction.X, bbqProto.Transform.Direction.Y, bbqProto.Transform.Direction.Z));
                Assert.Equal((10, 5, 19), (bbqProto.Transform.Position.X, bbqProto.Transform.Position.Y, bbqProto.Transform.Position.Z));
                Assert.Equal((10, 5, 19), (bbqProto.Transform.Mesh.Points[0].X, bbqProto.Transform.Mesh.Points[0].Y, bbqProto.Transform.Mesh.Points[0].Z));
                Assert.Equal((10, 5, 20), (bbqProto.Transform.Mesh.Points[1].X, bbqProto.Transform.Mesh.Points[1].Y, bbqProto.Transform.Mesh.Points[1].Z));

                // 3 more 90-degree rotations around the same pivot return barbecue_1 to original (10,5,20) facing (0,0,1)!
                for (var step = 0; step < 3; step++)
                {
                    await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                    {
                        Index = $"r2_bbq_rot_{step}",
                        ChapterId = "domain_1",
                        BatchMove = new CSD_FACTORY_OP_BATCH_MOVE
                        {
                            RelatedPos = new CSD_FACTORY_AREA_RELATED_POS
                            {
                                AreaStartPos = new SCD_VEC3_INT { X = 10, Y = 5, Z = 20 },
                                AreaRotate = new SCD_VEC3_INT { X = 0, Y = 90, Z = 0 }
                            },
                            MoveNodes = { new CSD_FACTORY_OP_BATCH_MOVE_NODE { NodeId = bbqId } }
                        }
                    });
                }
                var bbqNode = ch1.Nodes.Single(n => n.NodeId == bbqId);
                Assert.Equal((10, 5, 20), (bbqNode.PosX, bbqNode.PosY, bbqNode.PosZ));
                Assert.Equal((0, 0, 1), (bbqNode.DirX, bbqNode.DirY, bbqNode.DirZ));

                // --- P1-03: Mine binding rejects cross-chapter MapId and out-of-tolerance Y elevation ---
                var d2Gas = assets.FactoryMinesByChapter["domain_2"].First(m => m.ItemId == "item_gas_inert");
                Assert.False(assets.TryResolveMineForPlacement(
                    "domain_1", 85, d2Gas.Trans.VoxelX - 1, d2Gas.Trans.VoxelY, d2Gas.Trans.VoxelZ - 1,
                    0, 1, "gas_pump_1", 50, out _));
                Assert.False(assets.TryResolveMineForPlacement(
                    "domain_2", 85, d2Gas.Trans.VoxelX - 1, 999, d2Gas.Trans.VoxelZ - 1,
                    0, 1, "gas_pump_1", 50, out _));

                var crossChapterGasMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_cross_ch_gas",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "gas_pump_1",
                        MapId = 85,
                        Position = new SCD_VEC3_INT { X = d2Gas.Trans.VoxelX - 1, Y = d2Gas.Trans.VoxelY, Z = d2Gas.Trans.VoxelZ - 1 }
                    }
                });
                var crossChapterGasProto = crossChapterGasMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.Empty(Assert.Single(crossChapterGasProto.Components, c => c.GasCollector is not null).GasCollector.ItemsRound);

                var badElevGasMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bad_elev_gas",
                    ChapterId = "domain_2",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "gas_pump_1",
                        MapId = 85,
                        Position = new SCD_VEC3_INT { X = d2Gas.Trans.VoxelX - 1, Y = 999, Z = d2Gas.Trans.VoxelZ - 1 }
                    }
                });
                var badElevGasProto = badElevGasMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single();
                Assert.Empty(Assert.Single(badElevGasProto.Components, c => c.GasCollector is not null).GasCollector.ItemsRound);

                // --- P1-04: Off-vein miner_1 selecting copper must NOT advertise or produce copper ---
                var offVeinMinerMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_offvein_m1",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "miner_1",
                        MapId = 2,
                        Position = new SCD_VEC3_INT { X = 9999, Y = 100, Z = 9999 }
                    }
                });
                var offVeinId = offVeinMinerMsgs.OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
                var offVeinNode = ch1.Nodes.Single(n => n.NodeId == offVeinId);
                var selMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_sel_copper",
                    ChapterId = "domain_1",
                    SetSelectTarget = new CSD_FACTORY_OP_SET_SELECT_TARGET
                    {
                        ComponentId = offVeinNode.PrimaryComponentId,
                        ItemId = "item_copper_ore"
                    }
                });
                var selProto = selMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == offVeinId);
                Assert.Empty(Assert.Single(selProto.Components, c => c.Collector is not null).Collector.ItemsRound);
                Assert.Equal(0, await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_1", rounds: 3));
                Assert.Empty(offVeinNode.CacheItems);

                // Even if saved MiningItemId is tampered to incompatible copper on miner_1, it neither advertises nor produces!
                offVeinNode.MiningItemId = "item_copper_ore";
                var tamperedProto = LoginSyncService.BuildFactoryNodeProto(offVeinNode, inPower: true, assets, ch1);
                Assert.Empty(Assert.Single(tamperedProto.Components, c => c.Collector is not null).Collector.ItemsRound);
                Assert.Equal(0, await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_1", rounds: 2));
                Assert.Empty(offVeinNode.CacheItems);
                offVeinNode.MiningItemId = null;

                // --- P1-05: log_pipe_1 stays NodeType == 24 across repeated cold logins ---
                pipeNodeId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_log_pipe",
                    ChapterId = "domain_2",
                    PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                    {
                        TemplateId = "log_pipe_1",
                        MapId = 85,
                        DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                        Points = { new SCD_VEC3_INT { X = 1, Y = 0, Z = 1 }, new SCD_VEC3_INT { X = 4, Y = 0, Z = 1 } }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single().PlaceConveyor.NodeId[0];
                Assert.Equal(24, ch2.Nodes.Single(n => n.NodeId == pipeNodeId).NodeType);

                // --- P1-07: Battery energy accounting (non-generator ignored, withdrawal deducts energy, ticking consumes fuel) ---
                var stId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_batt_storager",
                    ChapterId = "domain_2",
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "storager_1", MapId = 85, Position = new SCD_VEC3_INT { X = 15, Y = 0, Z = 15 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
                var stNode = ch2.Nodes.Single(n => n.NodeId == stId);
                liveCtx.Player.ItemBag.BagGrids.Clear();
                liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_proc_battery_1", Count = 2 };
                var badPutRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bad_put_batt",
                    ChapterId = "domain_2",
                    QuickPutBattery = new CSD_FACTORY_OP_QUICK_PUT_BATTERY { ComId = stNode.PrimaryComponentId }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, badPutRet.RetCode);

                // Even if BatteryBurn is manually attached to a non-generator node, ComputeChapterPower ignores it!
                var isolatedCh = new FactoryChapterState { ChapterId = "domain_1", PowerSaveCurrent = 0 };
                isolatedCh.Nodes.Add(new FactoryNodeRecord
                {
                    NodeId = 1,
                    NodeType = 13,
                    TemplateId = "storager_1",
                    PowerGen = 0,
                    PowerCost = 5,
                    BatteryBurn = new FactoryBatteryBurnState { BurnItemId = "item_proc_battery_1", EnergyLoaded = 40, EnergyCurrent = 40 }
                });
                var (isoGen, _, isoStopped) = LoginSyncService.ComputeChapterPower(isolatedCh);
                Assert.Equal(0L, isoGen);
                Assert.True(isoStopped);

                // On a real power_station_1 (NodeType=10): load 2 batteries (40 energy) -> withdraw 1 (20 energy left) -> tick 1 (19 energy, 0 cache left!)
                var psId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_batt_ps",
                    ChapterId = "domain_2",
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "power_station_1", MapId = 85, Position = new SCD_VEC3_INT { X = 18, Y = 0, Z = 18 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
                var psNode = ch2.Nodes.Single(n => n.NodeId == psId);
                var putRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ps_put",
                    ChapterId = "domain_2",
                    QuickPutBattery = new CSD_FACTORY_OP_QUICK_PUT_BATTERY { ComId = psNode.PrimaryComponentId }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, putRet.RetCode);
                Assert.Equal(2, psNode.CacheItems["item_proc_battery_1"]);
                Assert.Equal(40, psNode.BatteryBurn!.EnergyCurrent);

                // Withdraw 1 battery via HalfGrid (2 / 2 == 1) -> EnergyCurrent drops from 40 to 20!
                var withdrawRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ps_withdraw_1",
                    ChapterId = "domain_2",
                    MoveItemCacheToDepot = new CSD_FACTORY_OP_MOVE_ITEM_CACHE_TO_DEPOT
                    {
                        ComponentId = psNode.PrimaryComponentId,
                        ItemId = "item_proc_battery_1",
                        All = false,
                        Mode = ITEM_MOVE_MODE.HalfGrid
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, withdrawRet.RetCode);
                Assert.Equal(1, psNode.CacheItems["item_proc_battery_1"]);
                Assert.Equal(20, psNode.BatteryBurn.EnergyCurrent);

                // Tick 1 round -> EnergyCurrent drops to 19 AND the burning battery is removed from CacheItems (cannot be withdrawn!)
                await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx: null, assets, "domain_2", rounds: 1);
                Assert.Equal(19, psNode.BatteryBurn.EnergyCurrent);
                Assert.Equal(0, psNode.CacheItems.GetValueOrDefault("item_proc_battery_1"));

                var dupAttemptRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ps_dup_fail",
                    ChapterId = "domain_2",
                    MoveItemCacheToDepot = new CSD_FACTORY_OP_MOVE_ITEM_CACHE_TO_DEPOT
                    {
                        ComponentId = psNode.PrimaryComponentId,
                        ItemId = "item_proc_battery_1",
                        All = true
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, dupAttemptRet.RetCode);

                // --- P1-08: Partial conveyor dismantle mutates conveyor geometry/items BEFORE awaiting socket I/O ---
                var beltId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_p108_belt",
                    ChapterId = "domain_2",
                    PlaceConveyor = new CSD_FACTORY_OP_PLACE_CONVEYOR
                    {
                        TemplateId = "log_belt_01",
                        MapId = 85,
                        DirectionIn = new SCD_VEC3_INT { X = 1, Y = 0, Z = 0 },
                        Points =
                        {
                            new SCD_VEC3_INT { X = 0, Y = 0, Z = 30 },
                            new SCD_VEC3_INT { X = 1, Y = 0, Z = 30 },
                            new SCD_VEC3_INT { X = 2, Y = 0, Z = 30 },
                            new SCD_VEC3_INT { X = 3, Y = 0, Z = 30 },
                            new SCD_VEC3_INT { X = 4, Y = 0, Z = 30 }
                        }
                    }
                })).OfType<SC_FACTORY_OP_RET>().Single().PlaceConveyor.NodeId[0];
                var beltNode = ch2.Nodes.Single(n => n.NodeId == beltId);
                beltNode.ConveyorItems = new Dictionary<int, FactoryGridSlotRecord>
                {
                    [0] = new() { Id = "item_iron_ore", Count = 1 },
                    [2] = new() { Id = "item_iron_ore", Count = 4 },
                    [4] = new() { Id = "item_iron_ore", Count = 2 }
                };
                // Simulate a mid-send cancellation when calling OnFactoryOpAsync directly with an already-cancelled token:
                // Inventory credit + socket SendAsync fails on cancellation, yet conveyor geometry/items MUST already be split/removed!
                using var canceledCts = new CancellationTokenSource();
                canceledCts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                    await factoryHandlers.OnFactoryOpAsync(
                        liveCtx,
                        new CS_FACTORY_OP
                        {
                            Index = "r2_p108_canceled_split",
                            ChapterId = "domain_2",
                            DismantleBoxConveyor = new CSD_FACTORY_OP_DISMANTLE_BOX_CONVEYOR
                            {
                                NodeId = beltId,
                                IndexList = { 2 },
                                ItemBackToDepot = true
                            }
                        },
                        canceledCts.Token));
                // Original belt MUST already be trimmed to 2 points [0,1] with only 1 iron ore, and split segment [3,4] added with 2 iron ore (item[2]=4 is gone, NEVER duplicated)!
                Assert.Equal(2, beltNode.ConveyorPoints!.Count);
                Assert.Equal(1, beltNode.ConveyorItems!.Values.Sum(s => s.Count));
                var totalBeltIronAfterCancel = ch2.Nodes
                    .Where(n => n.TemplateId == "log_belt_01" && n.ConveyorItems is not null)
                    .SelectMany(n => n.ConveyorItems!.Values)
                    .Where(s => s.Id == "item_iron_ore")
                    .Sum(s => s.Count);
                Assert.Equal(3, totalBeltIronAfterCancel);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 3001 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // P1-05 verification: 3 consecutive cold logins must keep log_pipe_1 at NodeType == 24 (strictly idempotent!)
            for (var loginAttempt = 1; loginAttempt <= 3; loginAttempt++)
            {
                await using var coldClient = new HeadlessClient();
                await coldClient.ConnectAsync("127.0.0.1", gamePort);
                var coldSync = await coldClient.LoginAndCollectInitialSyncAsync(uid);
                var d2Sync = coldSync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
                var syncedPipe = Assert.Single(d2Sync.Nodes, n => n.NodeId == pipeNodeId);
                Assert.Equal(24, syncedPipe.NodeType);
                await coldClient.SendAsync(new CS_FLUSH_SYNC { ClientTs = (ulong)(3010 + loginAttempt) });
                await coldClient.ExpectAsync<SC_FLUSH_SYNC>();
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Round2P2Fixes_NonDroneTolerance_MovedSubHub_ProtectedHub_PaidRefund_PanelPrereq_Bandwidth_UdPipeFluid_BpLinks_AndUnlockAll()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("fac_r2_p2");
        const string uid = "facr2p2";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var gmService = app.Services.GetRequiredService<GmCommandService>();

            uint paidPoleId;
            uint movedSubHubId;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                var ch1 = liveCtx.Player.Factory.GetOrAddChapter("domain_1");
                var ch2 = liveCtx.Player.Factory.GetOrAddChapter("domain_2");

                // --- P2-02: Non-drone miner_1 rejects veins 6 voxels outside its 3x3 footprint ---
                var d1Originium = assets.FactoryMinesByChapter["domain_1"].First(m => m.ItemId == "item_originium_ore");
                Assert.False(assets.TryResolveMineForPlacement(
                    "domain_1", 2, d1Originium.Trans.VoxelX - 8, d1Originium.Trans.VoxelY, d1Originium.Trans.VoxelZ - 1,
                    0, 1, "miner_1", 4, out _));
                Assert.True(assets.TryResolveMineForPlacement(
                    "domain_1", 2, d1Originium.Trans.VoxelX - 1, d1Originium.Trans.VoxelY, d1Originium.Trans.VoxelZ - 1,
                    0, 1, "miner_1", 4, out var matchedOrig));
                Assert.Equal("item_originium_ore", matchedOrig!.ItemId);

                // --- P2-04: Non-deletable sp_hub_1 (canDelete=false) cannot be dismantled via Dismantle or DismantleBatch ---
                var mainHub = ch1.Nodes.Single(n => n.InstKey == "map01_lv001_sp_hub_1");
                var dismHubRet = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_dism_hub",
                    ChapterId = "domain_1",
                    Dismantle = new CSD_FACTORY_OP_DISMANTLE { NodeId = mainHub.NodeId, ItemBackToDepot = true }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Fail, dismHubRet.RetCode);
                Assert.Contains(ch1.Nodes, n => n.NodeId == mainHub.NodeId);
                Assert.Equal(mainHub.NodeId, LoginSyncService.ResolveChapterInventoryNodeId(ch1));

                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_dism_hub_batch",
                    ChapterId = "domain_1",
                    DismantleBatch = new CSD_FACTORY_OP_DISMANTLE_BATCH
                    {
                        Dismantles = { new CSD_FACTORY_OP_DISMANTLE { NodeId = mainHub.NodeId, ItemBackToDepot = true } }
                    }
                });
                Assert.Contains(ch1.Nodes, n => n.NodeId == mainHub.NodeId);

                // --- P2-06: Lv3 panel store purchase rejects when Lv2 has not been purchased ---
                var couponsBefore = liveCtx.Player.Wallet["item_domain_tundra_coupon"];
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv007_region_3" });
                var errMsg = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrFactoryOpInvalid, errMsg.ErrorCode);
                Assert.Equal(couponsBefore, liveCtx.Player.Wallet["item_domain_tundra_coupon"]);
                Assert.DoesNotContain("map01_lv007_region_3", liveCtx.Player.Factory.PurchasedPanelStoreGoods);
                Assert.Equal(1, ch1.ScenePanelLevels[28]);

                // Buying Lv2 first, then Lv3 succeeds cleanly!
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv007_region_2" });
                await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                Assert.Equal(2, ch1.ScenePanelLevels[28]);
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv007_region_3" });
                await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                Assert.Equal(3, ch1.ScenePanelLevels[28]);

                // --- P2-03 & P2-07: Moved sub-hub tracks destination scene level + real scene Bandwidth usage ---
                // Move scene-2 sub-hub (map01_lv002_sp_sub_hub_1_1) into scene 34's panel (747, 83, -335).
                var subHub2 = ch1.Nodes.Single(n => n.InstKey == "map01_lv002_sp_sub_hub_1_1");
                movedSubHubId = subHub2.NodeId;
                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_move_subhub",
                    ChapterId = "domain_1",
                    MoveNode = new CSD_FACTORY_OP_MOVE_NODE
                    {
                        NodeId = movedSubHubId,
                        Position = new SCD_VEC3_INT { X = 747, Y = 83, Z = -335 }
                    }
                });
                Assert.Equal(34, LoginSyncService.ResolveHubSceneId(subHub2, assets, "domain_1"));

                // Place a travel_pole_1 (bw=3) and battle_cannon_1 (bw=2) inside scene 2 (map01_lv002 panel [-732..-692, 182..222]).
                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bw_pole",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "travel_pole_1", MapId = 2, Position = new SCD_VEC3_INT { X = -715, Y = 130, Z = 200 } }
                });
                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bw_cannon",
                    ChapterId = "domain_1",
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "battle_cannon_1", MapId = 2, Position = new SCD_VEC3_INT { X = -710, Y = 130, Z = 200 } }
                });

                // Upgrade scene 2 -> Bandwidth MUST report Current=5, TravelPoleCurrent=1, BattleCurrent=1,
                // AND the moved sub-hub (now in scene 34) MUST NOT be upgraded by scene 2!
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv002_region_2" });
                var sc2BuyMsgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var sc2Mod = Assert.Single(sc2BuyMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_SCENE>());
                Assert.Equal(2, sc2Mod.SceneId);
                Assert.Equal(5, sc2Mod.Bandwidth.Current);
                Assert.Equal(1, sc2Mod.Bandwidth.TravelPoleCurrent);
                Assert.Equal(1, sc2Mod.Bandwidth.BattleCurrent);
                Assert.DoesNotContain(sc2BuyMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().SelectMany(m => m.Nodes), n => n.NodeId == movedSubHubId);

                // Upgrade scene 34 -> moved sub-hub IS updated live to Lv 2!
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = "map01_lv005_region_2" });
                var sc34BuyMsgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                var movedHubLive = Assert.Single(
                    sc34BuyMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().SelectMany(m => m.Nodes),
                    n => n.NodeId == movedSubHubId);
                Assert.Equal(2, Assert.Single(movedHubLive.Components, c => c.SubHub is not null).SubHub.Level);

                // --- P2-05: Paid pending construction materials are persisted and refunded on dismantle ---
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"] = 40;
                ch2.PendingBatches[5] = new FactoryPendingBatchRecord
                {
                    SlotId = 5,
                    PreCostItems = new Dictionary<string, int>(StringComparer.Ordinal) { ["item_iron_bottle"] = 6 },
                    Nodes = [new FactoryNodeRecord { TemplateId = "travel_pole_1", NodeType = 15, MapId = 85, PosX = 65, PosY = 0, PosZ = 65 }]
                };
                var subMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_paid_sub",
                    ChapterId = "domain_2",
                    SubmitItemToPendingData = new CSD_FACTORY_OP_SUBMIT_ITEM_TO_PENDING_DATA
                    {
                        SlotId = 5,
                        SubmitItems = { ["item_iron_bottle"] = 6 }
                    }
                });
                Assert.Equal(34, liveCtx.Player.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"]);
                paidPoleId = Assert.Single(subMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes, n => n.TemplateId == "travel_pole_1").NodeId;

                // --- P2-08: UD pipe component ID stays valid and distinct from FluidContainer after filling ---
                liveCtx.Player.ItemBag.GetOrAddFactoryDepot("domain_2")["item_fbottle_iron_water"] = 10;
                var udLoaderId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ud_loader",
                    ChapterId = "domain_2",
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "udpipe_loader_1", MapId = 85, Position = new SCD_VEC3_INT { X = 40, Y = 0, Z = 40 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
                var udUnloaderId = (await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ud_unloader",
                    ChapterId = "domain_2",
                    Place = new CSD_FACTORY_OP_PLACE { TemplateId = "udpipe_unloader_1", MapId = 85, Position = new SCD_VEC3_INT { X = 45, Y = 0, Z = 45 } }
                })).OfType<SC_FACTORY_OP_RET>().Single().Place.NodeId;
                var udLoader = ch2.Nodes.Single(n => n.NodeId == udLoaderId);
                var udUnloader = ch2.Nodes.Single(n => n.NodeId == udUnloaderId);

                await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ud_link",
                    ChapterId = "domain_2",
                    AddUdPipeConn = new CSD_FACTORY_OP_ADD_UD_PIPE_CONNECTION
                    {
                        FromComId = udLoader.PrimaryComponentId,
                        ToComId = udUnloader.PrimaryComponentId
                    }
                });
                var fillUdMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_ud_fill",
                    ChapterId = "domain_2",
                    FillingFluidComWithDepot = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_DEPOT
                    {
                        ComponentId = udLoader.PrimaryComponentId,
                        ItemId = "item_fbottle_iron_water"
                    }
                });
                var filledLoaderProto = fillUdMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes.Single(n => n.NodeId == udLoaderId);
                var loaderFluidCom = Assert.Single(filledLoaderProto.Components, c => c.FluidContainer is not null);
                var loaderUdCom = Assert.Single(filledLoaderProto.Components, c => c.UdPipe is not null);
                Assert.NotEqual(loaderFluidCom.ComponentId, loaderUdCom.ComponentId);
                Assert.Equal(loaderUdCom.ComponentId, FactoryHandlers.ResolveUdPipeComponentId(udLoader));
                Assert.Equal((ulong)loaderUdCom.ComponentId, udUnloader.UdPipeConnComId);

                // --- P2-09: BatchPlace explicit blueprint IDs do NOT fall back to positional indexing on invalid peer ID ---
                var badBpMsgs = await SendOpAndCollectAsync(client, new CS_FACTORY_OP
                {
                    Index = "r2_bp_invalid_peer",
                    ChapterId = "domain_2",
                    BatchPlace = new CSD_FACTORY_OP_BATCH_PLACE
                    {
                        MapId = 85,
                        Nodes =
                        {
                            new CSD_BATCH_PLACE_NODE
                            {
                                NodeId = 10,
                                TemplateId = "udpipe_loader_1",
                                Position = new SCD_VEC3_INT { X = 50, Y = 0, Z = 50 },
                                Coms =
                                {
                                    new CSD_BATCH_PLACE_COM
                                    {
                                        FluidUdPipe = new CSD_BATCH_PLACE_FLUID_UD_PIPE { PeerBlueprintNodeId = 1 } // Invalid ID, must NOT map to index 1 (NodeId=20)!
                                    }
                                }
                            },
                            new CSD_BATCH_PLACE_NODE
                            {
                                NodeId = 20,
                                TemplateId = "udpipe_unloader_1",
                                Position = new SCD_VEC3_INT { X = 55, Y = 0, Z = 55 }
                            }
                        }
                    }
                });
                var badBpNodes = badBpMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_NODES>().Single().Nodes;
                Assert.All(badBpNodes, n => Assert.Equal(0UL, Assert.Single(n.Components, c => c.UdPipe is not null).UdPipe.ConnComId));

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 4001 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect: verify Bandwidth (P2-07), PendingPlace clean (P2-05), dismantle refunds all 6 paid bottles (P2-05),
            // AND GM `factory unlockall` (P2-10) persists Lv 3 across a subsequent cold login!
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx2) && liveCtx2 is not null);

                var d1Sync2 = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_1");
                var scene2Sync = Assert.Single(d1Sync2.Scenes, s => s.SceneId == 2);
                Assert.Equal(5, scene2Sync.Bandwidth.Current);
                Assert.Equal(1, scene2Sync.Bandwidth.TravelPoleCurrent);
                Assert.Equal(1, scene2Sync.Bandwidth.BattleCurrent);

                var d2Sync2 = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
                Assert.Empty(d2Sync2.PendingPlace.PendingPlaceInfo); // Negative-key refund metadata must NOT leak to PendingPlace!

                // Dismantle the paid travel_pole_1 -> refunds all 6 item_iron_bottle (34 after submit + 10 empty from water fill = 44 -> 50)!
                var bottlesBeforeDismantle = liveCtx2.Player.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"];
                Assert.Equal(44, bottlesBeforeDismantle);
                var dismPaidRet = (await SendOpAndCollectAsync(client2, new CS_FACTORY_OP
                {
                    Index = "r2_dism_paid_pole",
                    ChapterId = "domain_2",
                    Dismantle = new CSD_FACTORY_OP_DISMANTLE { NodeId = paidPoleId, ItemBackToDepot = true }
                })).OfType<SC_FACTORY_OP_RET>().Single();
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, dismPaidRet.RetCode);
                Assert.Equal(bottlesBeforeDismantle + 6, liveCtx2.Player.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"]);

                // P2-10: Execute GM `factory unlockall` -> unlocks all 54 panel store goods + Lv 3 panels
                var gmRes = await gmService.ExecuteAsync(uid, "factory unlockall");
                Assert.True(gmRes.Ok, gmRes.Output);
                Assert.Equal(54, liveCtx2.Player.Factory.PurchasedPanelStoreGoods.Count);
                Assert.All(liveCtx2.Player.Factory.Chapters.Values.SelectMany(c => c.ScenePanelLevels.Values), lv => Assert.Equal(3, lv));
            }

            // Cold login #3 after `factory unlockall` -> Lv 3 panels & all 54 purchased goods MUST persist!
            await using (var client3 = new HeadlessClient())
            {
                await client3.ConnectAsync("127.0.0.1", gamePort);
                var sync3 = await client3.LoginAndCollectInitialSyncAsync(uid);
                var scope3 = sync3.OfType<SC_FACTORY_SYNC_SCOPE>().Single();
                Assert.Equal(54, scope3.PanelStore.Goods.Count);
                foreach (var chSync in sync3.OfType<SC_FACTORY_SYNC_CHAPTER>())
                {
                    foreach (var scene in chSync.Scenes)
                    {
                        foreach (var panel in scene.Panels)
                            Assert.Equal(3, panel.Level);
                    }
                }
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
