using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Comprehensive headless E2E tests for M2 Factory / AIC systems:
/// STT tech tree nodes &amp; layers, CS_FACTORY_OP full building/power/wiring/cache lifecycle,
/// deterministic TickProductionAsync simulation (powered vs stalled), manual &amp; hub crafting,
/// and quickbar / pinboard / bookmark / power backup / statistics protocol helpers.
/// </summary>
public sealed class M2FactoryAicTests
{
    [Fact]
    public async Task SttTechTree_UnlockNodeAndLayer_SendsExpectedProtocolAndPersists()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m2_fac_stt");

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            Assert.True(assets.Extracted.FacSttNodes.Count > 0, "Expected 1.7.2 FacSTTNodeTable entries.");
            Assert.True(assets.Extracted.FacSttLayers.Count > 0, "Expected 1.7.2 FacSTTLayerTable entries.");

            var targetNode = assets.Extracted.FacSttNodes.Values.FirstOrDefault(n => !n.AlreadyUnlock)
                             ?? assets.Extracted.FacSttNodes.Values.First();
            var targetLayer = assets.Extracted.FacSttLayers.Values.First();
            const string uid = "facstt01";

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // Default players start in Endgame preset with all STT nodes/layers unlocked;
                // switch to Story preset first so we verify unlocking a locked node & layer.
                await client.SendAsync(new CS_GM_COMMAND { Command = "preset story" });
                var storyMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                var initialFacSync = storyMsgs.OfType<SC_FACTORY_SYNC>().Single();
                if (!targetNode.AlreadyUnlock)
                    Assert.DoesNotContain(initialFacSync.Stt.Nodes, n => n.Id == targetNode.TechId);
                Assert.DoesNotContain(initialFacSync.Stt.Layers, l => l.Id == targetLayer.LayerId);

                // 1. Unlock real STT tech node -> SC_FACTORY_MODIFY_STT (Beyond.Gameplay.TechState.Unlocked = 1)
                await client.SendAsync(new CS_FACTORY_STT_UNLOCK_NODE { NodeId = targetNode.TechId });
                var nodeMod = await client.ExpectAsync<SC_FACTORY_MODIFY_STT>();
                var unlockedNode = Assert.Single(nodeMod.Nodes, n => n.Id == targetNode.TechId);
                Assert.Equal(1, unlockedNode.State);

                // 2. Unlock real STT tech layer -> BEGIN, SC_FACTORY_MODIFY_STT, END
                await client.SendAsync(new CS_FACTORY_STT_UNLOCK_LAYER { LayerId = targetLayer.LayerId });
                await client.ExpectAsync<SC_FACTORY_UNLOCK_STT_LAYERS_BEGIN>();
                var layerMod = await client.ExpectAsync<SC_FACTORY_MODIFY_STT>();
                var unlockedLayer = Assert.Single(layerMod.Layers, l => l.Id == targetLayer.LayerId);
                Assert.Equal(1, unlockedLayer.State);
                await client.ExpectAsync<SC_FACTORY_UNLOCK_STT_LAYERS_END>();

                // 3. Unknown STT node/layer IDs -> ErrFactorySttcanNotUnlock
                await client.SendAsync(new CS_FACTORY_STT_UNLOCK_NODE { NodeId = "invalid_stt_node_999" });
                var nodeErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrFactorySttcanNotUnlock, nodeErr.ErrorCode);

                await client.SendAsync(new CS_FACTORY_STT_UNLOCK_LAYER { LayerId = "invalid_stt_layer_999" });
                var layerErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrFactorySttcanNotUnlock, layerErr.ErrorCode);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 101 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and verify unlocked STT node & layer persist in SC_FACTORY_SYNC
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var facSync2 = sync2.OfType<SC_FACTORY_SYNC>().Single();
                Assert.Contains(facSync2.Stt.Nodes, n => n.Id == targetNode.TechId && n.State == 1);
                Assert.Contains(facSync2.Stt.Layers, l => l.Id == targetLayer.LayerId && l.State == 1);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task FactoryOp_FullLifecycleInDomain2_PlacePowerMoveEnableFormulaWireCacheAndDismantle()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m2_fac_op");

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var (machineFormula, consumerBld, ingredients, _) = SelectPoweredMachineFormula(assets);
            var cacheItemId = ingredients.Keys.FirstOrDefault(k =>
                                  !k.Contains("_liquid_", StringComparison.Ordinal) &&
                                  !k.Contains("_gas_", StringComparison.Ordinal))
                              ?? ingredients.Keys.First();

            const string uid = "facop01";
            const string chapterId = "domain_2";

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);

            // 1. Place real power hub (sp_hub_1, generates 200W)
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_place_hub",
                OpType = FACTORY_OP_TYPE.Place,
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "sp_hub_1",
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 10, Y = 0, Z = 20 },
                    Direction = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }
                }
            });

            var hubNodesMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            Assert.Equal(chapterId, hubNodesMsg.ChapterId);
            var hubProto = Assert.Single(hubNodesMsg.Nodes);
            Assert.Equal("sp_hub_1", hubProto.TemplateId);
            Assert.True(hubProto.NodeId > 0);
            Assert.True(hubProto.Power.InPower);
            var hubStablePower = Assert.Single(hubProto.Components, c => c.StablePower is not null);
            Assert.True(hubStablePower.StablePower.PowerGenPerSec >= 200);
            var hubComId = hubStablePower.ComponentId;

            var hubHs = await client.ExpectAsync<SC_FACTORY_HS>();
            Assert.Equal(chapterId, hubHs.ChapterId);
            Assert.True(hubHs.Blackboard.Power.PowerGenLastSec >= 200);
            Assert.Equal(0L, hubHs.Blackboard.Power.PowerCostSum);
            Assert.False(hubHs.Blackboard.Power.IsStopByPower);

            var hubRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal("op_place_hub", hubRet.Index);
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, hubRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.Place, hubRet.OpType);
            Assert.NotNull(hubRet.Place);
            Assert.True(hubRet.Place.NodeId > 0);
            Assert.Equal(hubProto.NodeId, hubRet.Place.NodeId);
            var hubNodeId = hubRet.Place.NodeId;

            // 2. Place a real consumer building (PowerConsume > 0) -> verify PowerCostSum > 0
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_place_consumer",
                OpType = FACTORY_OP_TYPE.Place,
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = consumerBld.Id,
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 25, Y = 0, Z = 30 },
                    Direction = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }
                }
            });

            var consNodesMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var consProto = Assert.Single(consNodesMsg.Nodes);
            Assert.Equal(consumerBld.Id, consProto.TemplateId);
            Assert.Equal(consumerBld.PowerConsume, consProto.Power.PowerCost);
            Assert.True(consProto.Power.NeedInPower);
            Assert.True(consProto.Power.InPower);

            var consHs = await client.ExpectAsync<SC_FACTORY_HS>();
            Assert.True(consHs.Blackboard.Power.PowerGenLastSec >= 200);
            Assert.True(consHs.Blackboard.Power.PowerCostSum > 0);
            Assert.Equal(consumerBld.PowerConsume, consHs.Blackboard.Power.PowerCostSum);
            Assert.False(consHs.Blackboard.Power.IsStopByPower);

            var consRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, consRet.RetCode);
            Assert.True(consRet.Place.NodeId > 0);
            Assert.NotEqual(hubNodeId, consRet.Place.NodeId);
            var consumerNodeId = consRet.Place.NodeId;

            // 3. MoveNode -> updated Transform
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_move",
                OpType = FACTORY_OP_TYPE.MoveNode,
                ChapterId = chapterId,
                MoveNode = new CSD_FACTORY_OP_MOVE_NODE
                {
                    NodeId = consumerNodeId,
                    Position = new SCD_VEC3_INT { X = 55, Y = 4, Z = 88 },
                    Direction = new SCD_VEC3_INT { X = 0, Y = 90, Z = 0 }
                }
            });

            var moveNodesMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var movedNode = Assert.Single(moveNodesMsg.Nodes, n => n.NodeId == consumerNodeId);
            Assert.Equal(55, movedNode.Transform.Position.X);
            Assert.Equal(4, movedNode.Transform.Position.Y);
            Assert.Equal(88, movedNode.Transform.Position.Z);
            Assert.Equal(90, movedNode.Transform.Direction.Y);

            var moveRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, moveRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.MoveNode, moveRet.OpType);

            // 4. EnableNode(false) -> PowerCostSum drops; then EnableNode(true) -> restored
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_disable",
                OpType = FACTORY_OP_TYPE.EnableNode,
                ChapterId = chapterId,
                EnableNode = new CSD_FACTORY_OP_ENABLE_NODE
                {
                    NodeId = consumerNodeId,
                    Enable = false
                }
            });

            var disabledNodesMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var disabledNode = Assert.Single(disabledNodesMsg.Nodes, n => n.NodeId == consumerNodeId);
            Assert.True(disabledNode.IsDeactive);
            Assert.False(disabledNode.Power.InPower);

            var disabledHs = await client.ExpectAsync<SC_FACTORY_HS>();
            Assert.Equal(0L, disabledHs.Blackboard.Power.PowerCostSum);

            var disableRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, disableRet.RetCode);
            Assert.False(disableRet.EnableNode.ToEnable);

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_enable",
                OpType = FACTORY_OP_TYPE.EnableNode,
                ChapterId = chapterId,
                EnableNode = new CSD_FACTORY_OP_ENABLE_NODE
                {
                    NodeId = consumerNodeId,
                    Enable = true
                }
            });

            var enabledNodesMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var enabledNode = Assert.Single(enabledNodesMsg.Nodes, n => n.NodeId == consumerNodeId);
            Assert.False(enabledNode.IsDeactive);
            Assert.True(enabledNode.Power.InPower);

            var enabledHs = await client.ExpectAsync<SC_FACTORY_HS>();
            Assert.Equal(consumerBld.PowerConsume, enabledHs.Blackboard.Power.PowerCostSum);

            var enableRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, enableRet.RetCode);
            Assert.True(enableRet.EnableNode.ToEnable);

            // 5. ChangeProducerMode -> assign real FactoryMachineCraftTable formula ID
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_formula",
                OpType = FACTORY_OP_TYPE.ChangeProducerMode,
                ChapterId = chapterId,
                ChangeProducerMode = new CSD_FACTORY_OP_CHANGE_PRODUCER_MODE
                {
                    NodeId = consumerNodeId,
                    ToMode = machineFormula.Id
                }
            });

            var formulaNodesMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var formulaNode = Assert.Single(formulaNodesMsg.Nodes, n => n.NodeId == consumerNodeId);
            var producerCom = Assert.Single(formulaNode.Components, c => c.Producer is not null);
            Assert.Equal(machineFormula.Id, producerCom.Producer.FormulaId);
            Assert.True(producerCom.Producer.InProduce);
            var consumerComId = producerCom.ComponentId;

            var formulaRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, formulaRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.ChangeProducerMode, formulaRet.OpType);

            // 6. AddConnection & DelConnection -> SC_FACTORY_MODIFY_CHAPTER_MAP
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_wire_add",
                OpType = FACTORY_OP_TYPE.AddConnection,
                ChapterId = chapterId,
                AddConnection = new CSD_FACTORY_OP_ADD_CONNECTION
                {
                    MapId = 1,
                    FromComId = hubComId,
                    ToComId = consumerComId
                }
            });

            var addMapMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_MAP>();
            Assert.Equal(chapterId, addMapMsg.ChapterId);
            Assert.Equal(1, addMapMsg.MapId);
            var addedWire = Assert.Single(addMapMsg.Wires);
            Assert.True(addedWire.Index > 0);
            Assert.Equal((ulong)hubComId, addedWire.FromComId);
            Assert.Equal((ulong)consumerComId, addedWire.ToComId);

            await client.ExpectAsync<SC_FACTORY_HS>();
            var addWireRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, addWireRet.RetCode);
            Assert.Equal(addedWire.Index, addWireRet.AddConnection.Index);

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_wire_del",
                OpType = FACTORY_OP_TYPE.DelConnection,
                ChapterId = chapterId,
                DelConnection = new CSD_FACTORY_OP_DEL_CONNECTION
                {
                    MapId = 1,
                    Index = addedWire.Index
                }
            });

            var delMapMsg = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_MAP>();
            Assert.Equal(chapterId, delMapMsg.ChapterId);
            Assert.Equal(1, delMapMsg.MapId);
            Assert.Contains(addedWire.Index, delMapMsg.RemoveWires);

            await client.ExpectAsync<SC_FACTORY_HS>();
            var delWireRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, delWireRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.DelConnection, delWireRet.OpType);

            // 7. MoveItemDepotToCache & MoveItemCacheToDepot
            await client.SendAsync(new CS_GM_COMMAND { Command = $"factory item {cacheItemId} 25 {chapterId}" });
            await client.ExpectAsync<SC_GM_COMMAND>();

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_depot_to_cache",
                OpType = FACTORY_OP_TYPE.MoveItemDepotToCache,
                ChapterId = chapterId,
                MoveItemDepotToCache = new CSD_FACTORY_OP_MOVE_ITEM_DEPOT_TO_CACHE
                {
                    ItemId = cacheItemId,
                    ComponentId = consumerComId,
                    CacheGridIndex = 0,
                    Mode = ITEM_MOVE_MODE.BatchItemId
                }
            });

            var depotDecMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            Assert.Equal(0, depotDecMod.FactoryDepot[chapterId].Items[cacheItemId]);

            var cacheInNodes = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var cacheInNode = Assert.Single(cacheInNodes.Nodes, n => n.NodeId == consumerNodeId);
            Assert.True(cacheInNode.ComponentPos.TryGetValue(41, out var inputSlotComId));
            Assert.Equal(consumerComId + 2u, inputSlotComId);
            var cacheCom = Assert.Single(cacheInNode.Components, c => c.ComponentId == inputSlotComId);
            Assert.Equal(5, cacheCom.ComponentType);
            Assert.NotNull(cacheCom.Cache);
            Assert.Contains(cacheCom.Cache.Items, it => it.Id == cacheItemId && it.Count == 25);

            var toCacheRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, toCacheRet.RetCode);
            Assert.Equal(inputSlotComId, toCacheRet.MoveItemDepotToCache.ToComponentId);
            Assert.Equal(0, toCacheRet.MoveItemDepotToCache.ToGridIndex);

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_cache_to_depot",
                OpType = FACTORY_OP_TYPE.MoveItemCacheToDepot,
                ChapterId = chapterId,
                MoveItemCacheToDepot = new CSD_FACTORY_OP_MOVE_ITEM_CACHE_TO_DEPOT
                {
                    ComponentId = inputSlotComId,
                    ItemId = cacheItemId,
                    All = true,
                    CacheGridIndex = 0,
                    Mode = ITEM_MOVE_MODE.Normal
                }
            });

            var depotIncMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            Assert.Equal(25, depotIncMod.FactoryDepot[chapterId].Items[cacheItemId]);

            var cacheOutNodes = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var cacheOutNode = Assert.Single(cacheOutNodes.Nodes, n => n.NodeId == consumerNodeId);
            Assert.Contains(cacheOutNode.Components, c => c.Cache is not null);
            Assert.DoesNotContain(
                cacheOutNode.Components.Where(c => c.Cache is not null).SelectMany(c => c.Cache.Items),
                it => it.Count > 0);

            var toDepotRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, toDepotRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.MoveItemCacheToDepot, toDepotRet.OpType);

            // 8. Dismantle consumer building -> RemoveNodes + PowerCostSum returns to 0 + Ok
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_dismantle",
                OpType = FACTORY_OP_TYPE.Dismantle,
                ChapterId = chapterId,
                Dismantle = new CSD_FACTORY_OP_DISMANTLE
                {
                    NodeId = consumerNodeId,
                    ItemBackToDepot = true
                }
            });

            var dismantleNodes = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            Assert.Equal(chapterId, dismantleNodes.ChapterId);
            Assert.Contains(consumerNodeId, dismantleNodes.RemoveNodes);

            var dismantleHs = await client.ExpectAsync<SC_FACTORY_HS>();
            Assert.Equal(0L, dismantleHs.Blackboard.Power.PowerCostSum);
            Assert.True(dismantleHs.Blackboard.Power.PowerGenLastSec >= 200);
            Assert.False(dismantleHs.Blackboard.Power.IsStopByPower);

            var dismantleRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, dismantleRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.Dismantle, dismantleRet.OpType);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task TickProductionAsync_PoweredProduces3Rounds_StalledProducesZeroRounds()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m2_fac_tick");

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var factoryHandlers = app.Services.GetRequiredService<FactoryHandlers>();
            var inventory = app.Services.GetRequiredService<InventoryService>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            var (machineFormula, consumerBld, reqIngredients, expOutcomes) = SelectPoweredMachineFormula(assets);
            const string uid = "factick01";

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // --- Part 1: Powered domain_2 (sp_hub_1 + producer machine) -> 3 rounds ---
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "tick_hub",
                OpType = FACTORY_OP_TYPE.Place,
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "sp_hub_1",
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, (await client.ExpectAsync<SC_FACTORY_OP_RET>()).RetCode);

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "tick_machine",
                OpType = FACTORY_OP_TYPE.Place,
                ChapterId = "domain_2",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = consumerBld.Id,
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 12, Y = 0, Z = 12 },
                    ToProducerMode = machineFormula.Id
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, (await client.ExpectAsync<SC_FACTORY_OP_RET>()).RetCode);

            // Seed 5 rounds' worth of ingredients into domain_2 FactoryDepot
            var ingBefore = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (itemId, perRound) in reqIngredients)
            {
                await inventory.AddFactoryDepotItemAsync(liveCtx.Player, liveCtx, "domain_2", itemId, perRound * 5);
                await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                ingBefore[itemId] = inventory.GetFactoryDepotCount(liveCtx.Player, "domain_2", itemId);
            }

            var outBefore = expOutcomes.Keys.ToDictionary(
                id => id,
                id => inventory.GetFactoryDepotCount(liveCtx.Player, "domain_2", id),
                StringComparer.Ordinal);

            var completed = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx, assets, "domain_2", rounds: 3);
            Assert.Equal(3, completed);

            var tickHs = await client.ExpectAsync<SC_FACTORY_HS>();
            Assert.Equal("domain_2", tickHs.ChapterId);
            Assert.False(tickHs.Blackboard.Power.IsStopByPower);

            foreach (var (itemId, perRound) in reqIngredients)
            {
                var actual = inventory.GetFactoryDepotCount(liveCtx.Player, "domain_2", itemId);
                Assert.Equal(ingBefore[itemId] - perRound * 3, actual);
            }

            foreach (var (itemId, perRound) in expOutcomes)
            {
                var actual = inventory.GetFactoryDepotCount(liveCtx.Player, "domain_2", itemId);
                Assert.Equal(outBefore[itemId] + perRound * 3, actual);
            }

            // --- Part 2: Stalled chapter domain_1 (zero power gen & zero powerSave -> IsStopByPower == true) ---
            // Clear pre-seeded Endgame default hubs in domain_1 so the chapter genuinely has 0 power generation.
            var domain1 = liveCtx.Player.Factory.GetOrAddChapter("domain_1");
            domain1.Nodes.Clear();
            domain1.PowerSaveCurrent = 0;

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "stalled_machine",
                OpType = FACTORY_OP_TYPE.Place,
                ChapterId = "domain_1",
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = consumerBld.Id,
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 8, Y = 0, Z = 8 },
                    ToProducerMode = machineFormula.Id
                }
            });
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, (await client.ExpectAsync<SC_FACTORY_OP_RET>()).RetCode);

            var (stalledGen, stalledCost, isStoppedByPower) = LoginSyncService.ComputeChapterPower(domain1);
            Assert.Equal(0L, stalledGen);
            Assert.True(stalledCost > 0);
            Assert.True(isStoppedByPower);

            var stalledIngBefore = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (itemId, perRound) in reqIngredients)
            {
                await inventory.AddFactoryDepotItemAsync(liveCtx.Player, liveCtx, "domain_1", itemId, perRound * 5);
                await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                stalledIngBefore[itemId] = inventory.GetFactoryDepotCount(liveCtx.Player, "domain_1", itemId);
            }

            var stalledOutBefore = expOutcomes.Keys.ToDictionary(
                id => id,
                id => inventory.GetFactoryDepotCount(liveCtx.Player, "domain_1", id),
                StringComparer.Ordinal);

            var stalledRounds = await factoryHandlers.TickProductionAsync(liveCtx.Player, liveCtx, assets, "domain_1", rounds: 3);
            Assert.Equal(0, stalledRounds);

            foreach (var (itemId, _) in reqIngredients)
                Assert.Equal(stalledIngBefore[itemId], inventory.GetFactoryDepotCount(liveCtx.Player, "domain_1", itemId));
            foreach (var (itemId, _) in expOutcomes)
                Assert.Equal(stalledOutBefore[itemId], inventory.GetFactoryDepotCount(liveCtx.Player, "domain_1", itemId));

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task CraftingAndUiHelpers_ManualCraftHubWorkshopQuickbarPinBookmarkPowerBackupAndStats()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m2_fac_craft_ui");

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var inventory = app.Services.GetRequiredService<InventoryService>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            var manualFormula = SelectStandardManualCraft(assets);
            var hubFormula = SelectStandardHubCraft(assets);
            var consumerBld = assets.Extracted.FactoryBuildings.Values.First(b => b.PowerConsume > 0);
            var bmItem1 = AggregateEntries(manualFormula.Outcomes!).Keys.First();
            var bmItem2 = AggregateEntries(hubFormula.Outcomes!).Keys.First();
            if (string.Equals(bmItem1, bmItem2, StringComparison.Ordinal))
                bmItem2 = AggregateEntries(manualFormula.Ingredients!).Keys.First();

            const string uid = "faccraft01";
            const string chapterId = "domain_1";

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

                // 1. CS_FACTORY_MANUALLY_WORK_EXEC: insufficient -> error; seeded -> outcomes granted
                await client.SendAsync(new CS_FACTORY_MANUALLY_WORK_EXEC
                {
                    ScopeName = 1,
                    FormulaId = manualFormula.Id,
                    Count = 1
                });
                var lackErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrItemBagItemNotEnough, lackErr.ErrorCode);

                const int manualCount = 2;
                var manualIngAgg = AggregateEntries(manualFormula.Ingredients!);
                var manualOutAgg = AggregateEntries(manualFormula.Outcomes!);
                var manualIngBefore = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (id, qty) in manualIngAgg)
                {
                    await client.SendAsync(new CS_GM_COMMAND { Command = $"give {id} {qty * manualCount}" });
                    await client.ExpectAsync<SC_GM_COMMAND>();
                    manualIngBefore[id] = inventory.GetItemCount(liveCtx.Player, id);
                }

                var manualOutBefore = manualOutAgg.Keys.ToDictionary(
                    id => id,
                    id => inventory.GetItemCount(liveCtx.Player, id),
                    StringComparer.Ordinal);

                await client.SendAsync(new CS_FACTORY_MANUALLY_WORK_EXEC
                {
                    ScopeName = 1,
                    FormulaId = manualFormula.Id,
                    Count = manualCount
                });
                var manualResp = await client.ExpectAsync<SC_FACTORY_MANUALLY_WORK_EXEC>();
                Assert.Equal(1, manualResp.ScopeName);
                Assert.Equal(manualFormula.Id, manualResp.FormulaId);
                Assert.Equal(manualCount, manualResp.Count);

                foreach (var (id, qty) in manualIngAgg)
                    Assert.Equal(manualIngBefore[id] - qty * manualCount, inventory.GetItemCount(liveCtx.Player, id));
                foreach (var (id, qty) in manualOutAgg)
                    Assert.Equal(manualOutBefore[id] + qty * manualCount, inventory.GetItemCount(liveCtx.Player, id));

                // 2. CS_FACTORY_HUB_WORKSHOP_MAKE: insufficient -> Success=false; seeded -> Success=true + outcomes
                await client.SendAsync(new CS_FACTORY_HUB_WORKSHOP_MAKE
                {
                    ScopeName = 1,
                    FormulaId = hubFormula.Id,
                    Multi = 1
                });
                var hubFailResp = await client.ExpectAsync<SC_FACTORY_HUB_WORKSHOP_MAKE>();
                Assert.False(hubFailResp.Success);

                const int hubMulti = 3;
                var hubIngAgg = AggregateEntries(hubFormula.Ingredients!);
                var hubOutAgg = AggregateEntries(hubFormula.Outcomes!);
                var hubIngBefore = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (id, qty) in hubIngAgg)
                {
                    await client.SendAsync(new CS_GM_COMMAND { Command = $"factory item {id} {qty * hubMulti} {chapterId}" });
                    await client.ExpectAsync<SC_GM_COMMAND>();
                    hubIngBefore[id] = inventory.GetFactoryDepotCount(liveCtx.Player, chapterId, id);
                }

                var hubOutBefore = hubOutAgg.Keys.ToDictionary(
                    id => id,
                    id => inventory.GetFactoryDepotCount(liveCtx.Player, chapterId, id),
                    StringComparer.Ordinal);

                await client.SendAsync(new CS_FACTORY_HUB_WORKSHOP_MAKE
                {
                    ScopeName = 1,
                    FormulaId = hubFormula.Id,
                    Multi = hubMulti
                });
                var hubOkResp = await client.ExpectAsync<SC_FACTORY_HUB_WORKSHOP_MAKE>();
                Assert.True(hubOkResp.Success);

                foreach (var (id, qty) in hubIngAgg)
                    Assert.Equal(hubIngBefore[id] - qty * hubMulti, inventory.GetFactoryDepotCount(liveCtx.Player, chapterId, id));
                foreach (var (id, qty) in hubOutAgg)
                    Assert.Equal(hubOutBefore[id] + qty * hubMulti, inventory.GetFactoryDepotCount(liveCtx.Player, chapterId, id));

                // 3. Quickbar set & move
                await client.SendAsync(new CS_FACTORY_QUICKBAR_SET_ONE
                {
                    ChapterId = chapterId,
                    Type = 1,
                    Index = 0,
                    ItemId = "sp_hub_1"
                });
                var qbSet0 = await client.ExpectAsync<SC_FACTORY_MODIFY_QUICKBAR>();
                Assert.Equal(chapterId, qbSet0.ChapterId);
                Assert.Equal("sp_hub_1", qbSet0.Quickbars[0].List[0]);

                await client.SendAsync(new CS_FACTORY_QUICKBAR_SET_ONE
                {
                    ChapterId = chapterId,
                    Type = 1,
                    Index = 2,
                    ItemId = consumerBld.Id
                });
                var qbSet2 = await client.ExpectAsync<SC_FACTORY_MODIFY_QUICKBAR>();
                Assert.Equal(consumerBld.Id, qbSet2.Quickbars[0].List[2]);

                await client.SendAsync(new CS_FACTORY_QUICKBAR_MOVE_ONE
                {
                    ChapterId = chapterId,
                    Type = 1,
                    FromIndex = 0,
                    ToIndex = 2
                });
                var qbMoved = await client.ExpectAsync<SC_FACTORY_MODIFY_QUICKBAR>();
                Assert.Equal(consumerBld.Id, qbMoved.Quickbars[0].List[0]);
                Assert.Equal("sp_hub_1", qbMoved.Quickbars[0].List[2]);

                // 4. Pinboard set & release & re-pin
                await client.SendAsync(new CS_FACTORY_PIN_SET
                {
                    ScopeName = 1,
                    Pos = 1,
                    StrId = hubFormula.Id,
                    NumId = 42,
                    Release = false
                });
                var pinAdded = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_PIN_BOARD>();
                Assert.Equal(chapterId, pinAdded.ChapterId);
                var pinCard1 = Assert.Single(pinAdded.Modified);
                Assert.Equal(1, pinCard1.Pos);
                Assert.Equal(hubFormula.Id, pinCard1.StrId);
                Assert.Equal(42UL, pinCard1.NumId);

                await client.SendAsync(new CS_FACTORY_PIN_SET
                {
                    ScopeName = 1,
                    Pos = 1,
                    Release = true
                });
                var pinReleased = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_PIN_BOARD>();
                Assert.Contains(1, pinReleased.ReleasePos);

                await client.SendAsync(new CS_FACTORY_PIN_SET
                {
                    ScopeName = 1,
                    Pos = 2,
                    StrId = manualFormula.Id,
                    NumId = 99,
                    Release = false
                });
                var pinAdded2 = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_PIN_BOARD>();
                Assert.Contains(pinAdded2.Modified, p => p.Pos == 2 && p.StrId == manualFormula.Id && p.NumId == 99UL);

                // 5. Statistic bookmarks add & remove
                await client.SendAsync(new CS_FACTORY_STATISTIC_SET_BOOKMARK_ITEM_IDS
                {
                    ScopeName = 1,
                    ChapterId = chapterId,
                    IsRemove = false,
                    ItemIds = { bmItem1, bmItem2 }
                });
                var bmAdded = await client.ExpectAsync<SC_FACTORY_MODIFY_STATISTIC_BOOKMARK>();
                Assert.Equal(chapterId, bmAdded.ChapterId);
                Assert.Contains(bmItem1, bmAdded.BookMark.BookmarkItemIds);
                Assert.Contains(bmItem2, bmAdded.BookMark.BookmarkItemIds);

                await client.SendAsync(new CS_FACTORY_STATISTIC_SET_BOOKMARK_ITEM_IDS
                {
                    ScopeName = 1,
                    ChapterId = chapterId,
                    IsRemove = true,
                    ItemIds = { bmItem1 }
                });
                var bmRemoved = await client.ExpectAsync<SC_FACTORY_MODIFY_STATISTIC_BOOKMARK>();
                Assert.DoesNotContain(bmItem1, bmRemoved.BookMark.BookmarkItemIds);
                Assert.Contains(bmItem2, bmRemoved.BookMark.BookmarkItemIds);

                // 6. Place hub, lower battery save, then CS_FACTORY_USE_POWER_BACKUP
                await client.SendAsync(new CS_FACTORY_OP
                {
                    Index = "op_stats_hub",
                    OpType = FACTORY_OP_TYPE.Place,
                    ChapterId = chapterId,
                    Place = new CSD_FACTORY_OP_PLACE
                    {
                        TemplateId = "sp_hub_1",
                        MapId = 1,
                        Position = new SCD_VEC3_INT { X = 1, Y = 0, Z = 1 }
                    }
                });
                Assert.Equal(FACTORY_OP_RET_CODE.Ok, (await client.ExpectAsync<SC_FACTORY_OP_RET>()).RetCode);

                liveCtx.Player.Factory.GetOrAddChapter(chapterId).PowerSaveCurrent = 12_345;
                await client.SendAsync(new CS_FACTORY_USE_POWER_BACKUP { ChapterId = chapterId });
                var backupHs = await client.ExpectAsync<SC_FACTORY_HS>();
                Assert.Equal(chapterId, backupHs.ChapterId);
                Assert.Equal(FactoryHandlers.PowerSaveMax, backupHs.Blackboard.Power.PowerSaveCurrent);
                Assert.True(backupHs.Blackboard.Power.BackupLastStartTs > 0);

                // 7. CS_FACTORY_STATISTIC_REQUIRE -> Chapter == "domain_1"
                await client.SendAsync(new CS_FACTORY_STATISTIC_REQUIRE
                {
                    ChapterId = chapterId,
                    RankPower = 1,
                    RankProductivity = 2,
                    AllProductivity = true
                });
                var statsResp = await client.ExpectAsync<SC_FACTORY_STATISTIC_REQUIRE>();
                Assert.Equal(chapterId, statsResp.Chapter);
                Assert.Equal(1, statsResp.Power.Rank);
                Assert.True(statsResp.Power.TheoreticalGen >= 200);
                Assert.NotEmpty(statsResp.Power.PointsGen);
                Assert.True(statsResp.Productivity.ContainsKey(bmItem2));
                Assert.Equal(2, statsResp.Productivity[bmItem2].Rank);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 202 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // Reconnect and verify quickbar & pinboard persistence
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
                var domain2Sync = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == chapterId);
                var qb = Assert.Single(domain2Sync.Quickbars, q => q.Type == 1);
                Assert.Equal(consumerBld.Id, qb.List[0]);
                Assert.Equal("sp_hub_1", qb.List[2]);
                Assert.Contains(domain2Sync.PinBoard.Cards, p => p.Pos == 2 && p.StrId == manualFormula.Id && p.NumId == 99UL);
                Assert.Equal(FactoryHandlers.PowerSaveMax, domain2Sync.Blackboard.Power.PowerSaveCurrent);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers for selecting verified 1.7.2 table entries
    // -------------------------------------------------------------------------

    private static (
        FactoryMachineCraftEntry Formula,
        FactoryBuildingEntry Building,
        Dictionary<string, int> Ingredients,
        Dictionary<string, int> Outcomes)
        SelectPoweredMachineFormula(AssetManager assets)
    {
        foreach (var formula in assets.Extracted.FactoryMachineCrafts.Values)
        {
            if (string.IsNullOrWhiteSpace(formula.MachineId))
                continue;
            if (!assets.Extracted.FactoryBuildings.TryGetValue(formula.MachineId, out var bld))
                continue;
            if (bld.PowerConsume <= 0 || bld.PowerConsume > 150)
                continue;

            var ing = AggregateMachineGroups(formula.Ingredients);
            var outcomes = AggregateMachineGroups(formula.Outcomes);
            if (ing.Count == 0 || outcomes.Count == 0)
                continue;
            if (ing.Keys.Any(k => outcomes.ContainsKey(k)))
                continue;

            return (formula, bld, ing, outcomes);
        }

        throw new InvalidOperationException("No suitable powered FactoryMachineCraftTable formula found in 1.7.2 assets.");
    }

    private static FactoryManualCraftEntry SelectStandardManualCraft(AssetManager assets)
    {
        foreach (var formula in assets.Extracted.FactoryManualCrafts.Values)
        {
            if (formula.Ingredients is not { Count: > 0 } || formula.Outcomes is not { Count: > 0 })
                continue;

            var ing = AggregateEntries(formula.Ingredients);
            var outcomes = AggregateEntries(formula.Outcomes);
            if (ing.Count == 0 || outcomes.Count == 0)
                continue;
            if (ing.Keys.Any(k => outcomes.ContainsKey(k)))
                continue;
            if (ing.Keys.Any(k => !IsNormalStackableItem(k, assets)))
                continue;
            if (outcomes.Keys.Any(k => !IsNormalStackableItem(k, assets)))
                continue;

            return formula;
        }

        throw new InvalidOperationException("No suitable FactoryManualCraftTable formula found in 1.7.2 assets.");
    }

    private static FactoryHubCraftEntry SelectStandardHubCraft(AssetManager assets)
    {
        foreach (var formula in assets.Extracted.FactoryHubCrafts.Values)
        {
            if (formula.Ingredients is not { Count: > 0 } || formula.Outcomes is not { Count: > 0 })
                continue;

            var ing = AggregateEntries(formula.Ingredients);
            var outcomes = AggregateEntries(formula.Outcomes);
            if (ing.Count == 0 || outcomes.Count == 0)
                continue;
            if (ing.Keys.Any(k => outcomes.ContainsKey(k)))
                continue;
            if (ing.Keys.Any(k => !IsNormalStackableItem(k, assets)))
                continue;
            if (outcomes.Keys.Any(k => !IsNormalStackableItem(k, assets)))
                continue;

            return formula;
        }

        throw new InvalidOperationException("No suitable FactoryHubCraftTable formula found in 1.7.2 assets.");
    }

    private static bool IsNormalStackableItem(string itemId, AssetManager assets) =>
        itemId is not ("item_adventureexp" or "item_adventure_exp" or "item_player_exp") &&
        !InventoryService.IsWalletCurrency(itemId, assets) &&
        !assets.Weapons.ContainsKey(itemId) &&
        !assets.Characters.ContainsKey(itemId) &&
        !assets.Extracted.CharExpItems.ContainsKey(itemId) &&
        !assets.Extracted.WeaponExpItemsById.ContainsKey(itemId) &&
        !assets.SpecialTicketItemIds.Contains(itemId);

    private static Dictionary<string, int> AggregateEntries(List<ItemCountEntry> entries)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || entry.Count <= 0)
                continue;
            map[entry.Id] = map.GetValueOrDefault(entry.Id) + entry.Count;
        }
        return map;
    }

    private static Dictionary<string, int> AggregateMachineGroups(List<FactoryMachineCraftGroup>? groups)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (groups is null)
            return map;
        foreach (var grp in groups)
        {
            if (grp.Group is null)
                continue;
            foreach (var entry in grp.Group)
            {
                if (string.IsNullOrWhiteSpace(entry.Id) || entry.Count <= 0)
                    continue;
                map[entry.Id] = map.GetValueOrDefault(entry.Id) + entry.Count;
            }
        }
        return map;
    }

    private static async Task<List<IMessage>> CollectUntilAsync<T>(HeadlessClient client, TimeSpan? timeout = null)
        where T : class, IMessage<T>
    {
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Disconnected while waiting for {typeof(T).Name}.");

            collected.Add(item.Value.Message);
            if (item.Value.Message is T)
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
    }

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
