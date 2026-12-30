using System.Net;
using System.Text;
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

public sealed class WorldMinesAndDungeonAuditTests
{
    private static ulong _pingCounter = 770_000;

    [Fact]
    public async Task OverworldSceneLoad_SpawnsMineCoresOreClustersChestsAndCollectibles_FiltersConsumed_AndHandBreakingOreGrantsDrops()
    {
        var storeDir = TestPaths.CreateTempDir("track3_world_mines");
        const string uid = "trk3mines01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var inventory = app.Services.GetRequiredService<InventoryService>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var sceneService = app.Services.GetRequiredService<SceneService>();

            // 1. Validate server-authoritative interactive index covers all mine vein cores, ore clusters, chests & collectibles.
            var interactivesByLevel = SceneService.GetServerInteractivesByLevel(assets);
            var allIndexed = interactivesByLevel.Values.SelectMany(x => x).ToList();

            var solidMineCores = allIndexed.Count(x =>
                x.Info.DetailId!.StartsWith("int_doodad_core_mine_", StringComparison.Ordinal) ||
                x.Info.DetailId.StartsWith("int_doodad_core_spcstone", StringComparison.Ordinal));
            var gasMineCores = allIndexed.Count(x =>
                x.Info.DetailId!.StartsWith("int_factory_gas_", StringComparison.Ordinal) &&
                x.Info.DetailId.EndsWith("_core", StringComparison.Ordinal));
            var oreClusters = allIndexed.Count(x =>
                x.Info.DetailId!.StartsWith("int_doodad_ore_cluster_", StringComparison.Ordinal));
            var chests = allIndexed.Count(x =>
                x.Info.DetailId!.StartsWith("int_trchest_", StringComparison.Ordinal));
            var collectibles = allIndexed.Count(x =>
                x.Info.DetailId!.StartsWith("int_collection_", StringComparison.Ordinal));

            Assert.True(solidMineCores >= 204, $"Expected >=204 solid mine cores, got {solidMineCores}.");
            Assert.True(solidMineCores + gasMineCores >= 211, $"Expected >=211 total mine/gas cores, got {solidMineCores + gasMineCores}.");
            Assert.Equal(1344, oreClusters);
            Assert.True(chests >= 1500, $"Expected >=1500 treasure chests, got {chests}.");
            Assert.True(collectibles >= 2000, $"Expected >=2000 collectibles, got {collectibles}.");

            // 2. Login on map01_lv001 (level 21) and finish scene load -> verify MonsterList + batched InteractiveList.
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterScene = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            var map01Lv001Id = assets.LevelsByStrId["map01_lv001"].IdNum;
            Assert.Equal(map01Lv001Id, enterScene.SceneNumId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var loadMsgs = await DrainWithPingBarrierAsync(client);

            var enterViews = loadMsgs.OfType<SC_OBJECT_ENTER_VIEW>().ToList();
            Assert.NotEmpty(enterViews);
            Assert.True(enterViews[0].Detail.MonsterList.Count > 0, "First SC_OBJECT_ENTER_VIEW on map01_lv001 must carry monsters.");

            var interactiveBatches = enterViews.Where(v => v.Detail.InteractiveList.Count > 0).ToList();
            Assert.True(interactiveBatches.Count >= 4, $"Expected multiple batched interactive packets, got {interactiveBatches.Count}.");
            Assert.All(interactiveBatches, b => Assert.InRange(b.Detail.InteractiveList.Count, 1, 128));

            var spawnedInteractives = interactiveBatches.SelectMany(b => b.Detail.InteractiveList).ToList();
            Assert.All(spawnedInteractives, item =>
            {
                Assert.NotNull(item.CommonInfo);
                Assert.Equal(SceneService.InteractiveObjType, item.CommonInfo.Type);
                Assert.Equal((int)MOVE_OBJECT_TYPE.Interactive, item.CommonInfo.Type);
                Assert.Equal(item.CommonInfo.Id, item.OriginId);
                Assert.Equal(map01Lv001Id, item.CommonInfo.SceneNumId);
                Assert.Equal(100.0, item.CommonInfo.Hp);
                Assert.False(string.IsNullOrWhiteSpace(item.CommonInfo.Templateid));
            });

            var originiumCores = spawnedInteractives
                .Where(i => i.CommonInfo.Templateid == "int_doodad_core_mine_originium")
                .ToList();
            Assert.Equal(17, originiumCores.Count);

            var originiumCluster = spawnedInteractives.First(i => i.CommonInfo.Templateid == "int_doodad_ore_cluster_originium");
            var quartzCluster = spawnedInteractives.First(i => i.CommonInfo.Templateid == "int_doodad_ore_cluster_quartz");
            var ironCluster = spawnedInteractives.First(i => i.CommonInfo.Templateid == "int_doodad_ore_cluster_iron");
            var spcstoneDoodad = spawnedInteractives.Single(i => i.CommonInfo.Id == 2100030457UL);
            Assert.Equal("int_doodad_spcstone_1_1", spcstoneDoodad.CommonInfo.Templateid);
            var sampleChest = spawnedInteractives.First(i => i.CommonInfo.Templateid.StartsWith("int_trchest_", StringComparison.Ordinal));
            Assert.Contains(spawnedInteractives, i => i.CommonInfo.Templateid.StartsWith("int_collection_", StringComparison.Ordinal));

            // 3. Hand-break ore clusters with empty req.ItemId -> grants matching ore items + sends SC_OBJECT_LEAVE_VIEW.
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var origBefore = inventory.GetItemCount(liveCtx!.Player, "item_originium_ore");
            var quartzBefore = inventory.GetItemCount(liveCtx.Player, "item_quartz_sand");
            var ironBefore = inventory.GetItemCount(liveCtx.Player, "item_iron_ore");

            // Intermediate damage hit (NewHpRatio > 0) must NOT break or grant ore prematurely.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = originiumCluster.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 5000UL
            });
            var hitMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(hitMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBefore, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            // Final break (NewHpRatio == 0, empty ItemId) -> grants item_originium_ore (+2) and despawns cluster.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = originiumCluster.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            var breakOrigMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            var leaveOrig = breakOrigMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().Single();
            Assert.Contains(leaveOrig.ObjList, o => o.ObjType == (int)MOVE_OBJECT_TYPE.Interactive && o.ObjId == originiumCluster.CommonInfo.Id);
            Assert.Equal(origBefore + 2, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            // Duplicate break packet for the same cluster in the same visit must NOT double-grant.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = originiumCluster.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            var dupBreakMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(dupBreakMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBefore + 2, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            // Break quartz, iron, and spcstone clusters.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = quartzCluster.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Equal(quartzBefore + 2, inventory.GetItemCount(liveCtx.Player, "item_quartz_sand"));

            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = ironCluster.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Equal(ironBefore + 2, inventory.GetItemCount(liveCtx.Player, "item_iron_ore"));

            var origBeforeSpc = inventory.GetItemCount(liveCtx.Player, "item_originium_ore");
            var spcBefore = inventory.GetItemCount(liveCtx.Player, "item_plant_spcstone_1_1");
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = spcstoneDoodad.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak
            });
            await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Equal(spcBefore + 1, inventory.GetItemCount(liveCtx.Player, "item_plant_spcstone_1_1"));
            Assert.Equal(origBeforeSpc, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            // 4. Mark sampleChest opened via ClientMeta = 1, teleport to a 0-enemy scene (base01_lv001 -> campfires still spawn!),
            //    then teleport back to map01_lv001 -> chest stays filtered out while mine cores & broken ore clusters respawn!
            await client.SendAsync(new CS_SCENE_SET_INTERACTIVE_CLIENT_META
            {
                ObjId = sampleChest.CommonInfo.Id,
                ClientMeta = 1
            });
            await CollectUntilAsync<SC_SCENE_UPDATE_INTERACTIVE_CLIENT_META>(client);

            var baseLevelId = assets.LevelsByStrId["base01_lv001"].IdNum;
            Assert.False(assets.EnemiesByLevelId.ContainsKey(baseLevelId));
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx, baseLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = baseLevelId });
            var baseLoadMsgs = await DrainWithPingBarrierAsync(client);
            var baseInteractives = baseLoadMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.InteractiveList)
                .ToList();
            Assert.Contains(baseInteractives, i => i.CommonInfo.Templateid.StartsWith("int_campfire_", StringComparison.Ordinal));

            var map01Cfg = assets.LevelsByNumId[map01Lv001Id];
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx,
                    map01Lv001Id,
                    map01Cfg.PlayerInitPos.X,
                    map01Cfg.PlayerInitPos.Y,
                    map01Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv001Id });
            var reloadMsgs = await DrainWithPingBarrierAsync(client);
            var reloadedInteractives = reloadMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.InteractiveList)
                .ToList();

            Assert.DoesNotContain(reloadedInteractives, i => i.CommonInfo.Id == sampleChest.CommonInfo.Id);
            Assert.Contains(reloadedInteractives, i => i.CommonInfo.Id == originiumCluster.CommonInfo.Id);
            Assert.Equal(17, reloadedInteractives.Count(i => i.CommonInfo.Templateid == "int_doodad_core_mine_originium"));

            var saved = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(saved);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task DungeonAudit_SingleAdventureExpPayout_EarlyPreCompletionAck_PostLeaveIdempotency_AndBossEnemyValidation()
    {
        var storeDir = TestPaths.CreateTempDir("track3_dungeon_audit");
        const string uid = "trk3dung01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // --- 1. P1-4: Single Adventure EXP payout (no 2x item_adventureexp double-grant) on Boss clear ---
            var totalAdvExpBefore1 = ComputeCumulativeAdventureExp(assets, liveCtx!.Player.Adventure);
            var diamondBefore1 = liveCtx.Player.Wallet.GetValueOrDefault("item_diamond");

            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
            var enter1 = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var scene1 = enter1.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = scene1.SceneNumId });
            var load1 = await DrainWithPingBarrierAsync(client);
            var rodin1 = Assert.Single(load1.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));

            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = rodin1.CommonInfo.Id,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 1,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = rodin1.CommonInfo.Id,
                                SceneNumId = scene1.SceneNumId
                            }
                        }
                    }
                }
            });
            await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);

            var totalAdvExpAfter1 = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);
            // 20 (BaseEnemyKillAdventureExp) + 200 (1x item_adventureexp in reward_dung01_bossrush01_01_firstpass) = 220 (NOT 420!)
            Assert.Equal(220L, totalAdvExpAfter1 - totalAdvExpBefore1);
            Assert.Equal(diamondBefore1 + 50L, liveCtx.Player.Wallet.GetValueOrDefault("item_diamond"));

            // --- 2. P2-7: Summon (800B+) and stale pre-restart Boss ID (700B+) cannot farm enemy kill drops ---
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_02", TeamIndex = 0 });
            var enter2 = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var scene2 = enter2.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = scene2.SceneNumId });
            var load2 = await DrainWithPingBarrierAsync(client);
            var staleRodin2 = Assert.Single(load2.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));

            await client.SendAsync(new CS_SCENE_SPAWN_SUMMON
            {
                SummonId = "sum_test_turret",
                SkillId = "sk_test"
            });
            var summonMsgs = await CollectUntilAsync<SC_OBJECT_ENTER_VIEW>(client);
            var spawnedSummon = Assert.Single(summonMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.SummonList));
            Assert.True(spawnedSummon.CommonInfo.Id >= 800_000_000_000UL);

            await client.SendAsync(new CS_RESTART_DUNGEON
            {
                DungeonId = "dung01_bossrush01_02",
                CompletionStatus = DUNGEON_COMPLETION_STATUS.DcStatusBeforeReward
            });
            var restartMsgs = await DrainWithPingBarrierAsync(client);
            var liveRodin2 = Assert.Single(restartMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));
            Assert.NotEqual(staleRodin2.CommonInfo.Id, liveRodin2.CommonInfo.Id);

            var killsBeforeFake = liveCtx.Player.Dungeon.TotalEnemyKills;
            var goldBeforeFake = liveCtx.Player.Wallet.GetValueOrDefault("item_gold");
            var advExpBeforeFake = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = spawnedSummon.CommonInfo.Id,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 2,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = spawnedSummon.CommonInfo.Id,
                                SceneNumId = scene2.SceneNumId
                            }
                        },
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = staleRodin2.CommonInfo.Id,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 3,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = staleRodin2.CommonInfo.Id,
                                SceneNumId = scene2.SceneNumId
                            }
                        }
                    }
                }
            });
            var fakeKillMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(fakeKillMsgs.OfType<SC_SCENE_DROP_CREATE>());
            Assert.Equal(killsBeforeFake, liveCtx.Player.Dungeon.TotalEnemyKills);
            Assert.Equal(goldBeforeFake, liveCtx.Player.Wallet.GetValueOrDefault("item_gold"));
            Assert.Equal(advExpBeforeFake, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure));

            // --- 3. P1-5 Part A: Early PreCompletionAck BEFORE Boss kill still delivers clear rewards once on Boss death ---
            var diamondBefore2 = liveCtx.Player.Wallet.GetValueOrDefault("item_diamond");
            var totalAdvExpBefore2 = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            await client.SendAsync(new CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK
            {
                GameId = "dung01_bossrush01_02"
            });
            var preAckMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);
            var preComplete = preAckMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single();
            Assert.True(preComplete.IsPass);
            Assert.True(preComplete.PassTime >= 1_000);
            Assert.Single(preAckMsgs.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>());
            Assert.Empty(preAckMsgs.OfType<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>());
            Assert.Equal(1, liveCtx.Player.Dungeon.Records["dung01_bossrush01_02"].ClearCount);
            Assert.Equal(diamondBefore2, liveCtx.Player.Wallet.GetValueOrDefault("item_diamond"));

            // Now kill the live Lv60 Rodin -> must deliver reward_dung01_bossrush01_02_firstpass (+50 diamond, +220 total EXP) without ClearCount++!
            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = liveRodin2.CommonInfo.Id,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 4,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = liveRodin2.CommonInfo.Id,
                                SceneNumId = scene2.SceneNumId
                            }
                        }
                    }
                }
            });
            var deferredKillMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);
            var deferredRewardSync = deferredKillMsgs.OfType<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>().Single();
            Assert.Equal("dung01_bossrush01_02", deferredRewardSync.GameId);
            Assert.True(deferredRewardSync.IsPass);
            Assert.Equal(1, liveCtx.Player.Dungeon.Records["dung01_bossrush01_02"].ClearCount);
            Assert.Equal(diamondBefore2 + 50L, liveCtx.Player.Wallet.GetValueOrDefault("item_diamond"));
            Assert.Equal(220L, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure) - totalAdvExpBefore2);

            // --- 4. P1-5 Part B: ConfirmLeaveGameInst removes session; late DoCompletion, PreCompletionAck & ReqReward are 100% idempotent ---
            var goldAfterClear2 = liveCtx.Player.Wallet.GetValueOrDefault("item_gold");
            var diamondAfterClear2 = liveCtx.Player.Wallet.GetValueOrDefault("item_diamond");
            var advExpAfterClear2 = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            await client.SendAsync(new CS_GAME_MECHANICS_CONFIRM_LEAVE_GAME_INST
            {
                GameId = "dung01_bossrush01_02"
            });
            var leaveInst = await client.ExpectAsync<SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST>();
            Assert.Equal("dung01_bossrush01_02", leaveInst.GameId);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
            {
                GameId = "dung01_bossrush01_02",
                IsPass = true
            });
            var lateDoCompMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);
            Assert.Empty(lateDoCompMsgs.OfType<SC_REWARD_TOAST_BEGIN>());

            await client.SendAsync(new CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK
            {
                GameId = "dung01_bossrush01_02"
            });
            var latePreAckMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);
            Assert.Empty(latePreAckMsgs.OfType<SC_REWARD_TOAST_BEGIN>());

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_bossrush01_02",
                RewardMultiplier = 1
            });
            var lateReqRewardMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>(client);
            Assert.Empty(lateReqRewardMsgs.OfType<SC_REWARD_TOAST_BEGIN>());

            Assert.Equal(1, liveCtx.Player.Dungeon.Records["dung01_bossrush01_02"].ClearCount);
            Assert.Equal(goldAfterClear2, liveCtx.Player.Wallet.GetValueOrDefault("item_gold"));
            Assert.Equal(diamondAfterClear2, liveCtx.Player.Wallet.GetValueOrDefault("item_diamond"));
            Assert.Equal(advExpAfterClear2, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure));

            // --- 5. Failed run followed by PreCompletionAck must echo IsPass = false (not force true!) ---
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_03", TeamIndex = 0 });
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
            {
                GameId = "dung01_bossrush01_03",
                IsPass = false
            });
            var failCompMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);
            Assert.False(failCompMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single().IsPass);

            await client.SendAsync(new CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK
            {
                GameId = "dung01_bossrush01_03"
            });
            var postFailAckMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);
            Assert.False(postFailAckMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single().IsPass);
            Assert.Equal(0, liveCtx.Player.Dungeon.Records["dung01_bossrush01_03"].ClearCount);
            Assert.False(liveCtx.Player.Dungeon.Records["dung01_bossrush01_03"].IsPass);

            var saved = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(saved);
            Assert.Equal(1, saved!.Dungeon.Records["dung01_bossrush01_02"].ClearCount);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task SpInteractiveAudit_BoundsCapsBatchResultAccuracy_AndCheckpointRevivalAndClear()
    {
        var storeDir = TestPaths.CreateTempDir("track3_sp_checkpoint_audit");
        const string uid = "trk3spcp01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterScene = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            var sceneNumId = enterScene.SceneNumId;

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = sceneNumId });
            var loadMsgs = await DrainWithPingBarrierAsync(client);
            var selfScene = loadMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
            var leaderId = selfScene.TeamInfo.CurLeaderId;

            // 1. Batch CS_SCENE_INTERACT_SP_INTERACTIVE_LIST: verify exact per-element InteractResult + negative MapVars rejection + no empty record leaks.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE_LIST
            {
                InteractList =
                {
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 7101UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetState,
                        State = 2
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 0UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetState,
                        State = 2
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 7102UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.ModifyMapVarByIndex,
                        ModifyMapVarByIndex = new SP_INTERACTIVE_OP_ARG_MODIFY_MAP_VAR_BY_INDEX
                        {
                            Index = { -1, 4096 },
                            Value = { 10L, 20L }
                        }
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 7103UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.ModifyMapVarByIndex,
                        ModifyMapVarByIndex = new SP_INTERACTIVE_OP_ARG_MODIFY_MAP_VAR_BY_INDEX
                        {
                            Index = { 7, -5, 5000 },
                            Value = { 777L, 888L, 999L }
                        }
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 7104UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.UpdateAvailableList,
                        AvailableList = new SP_INTERACTIVE_OP_ARG_UPDATE_AVAILABLE_LIST()
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 7105UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetBitmapBit,
                        SetBitmapBit = new SP_INTERACTIVE_OP_ARG_SET_BITMAP_BIT
                        {
                            BitIndex = { -3, 9999 }
                        }
                    }
                }
            });
            var batchMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>(client);
            var batchResp = batchMsgs.OfType<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>().Single();
            Assert.Equal([true, false, false, true, false, false], batchResp.InteractResult);

            var mapVarUpdate = Assert.Single(batchMsgs.OfType<SC_SCENE_UPDATE_MAP_VAR>());
            Assert.Single(mapVarUpdate.MapVars);
            Assert.Equal(777L, mapVarUpdate.MapVars[7]);

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            Assert.True(liveCtx!.Player.WorldPois.SpInteractives.ContainsKey($"{sceneNumId}:7101"));
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{sceneNumId}:0"));
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{sceneNumId}:7104"));
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{sceneNumId}:7105"));

            // 2. Checkpoint A -> Checkpoint B -> Death -> Revival at latest Checkpoint B -> Clear Checkpoint B -> Revival at Checkpoint A -> Clear All -> Revival at PlayerInitPos!
            await MoveLeaderAsync(client, leaderId, sceneNumId, 110.5f, 45.0f, -210.25f);
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 8101UL,
                OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
            });
            await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>();

            await MoveLeaderAsync(client, leaderId, sceneNumId, 325.75f, 80.5f, -415.0f);
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 8102UL,
                OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
            });
            await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>();

            await MoveLeaderAsync(client, leaderId, sceneNumId, 600.0f, 12.0f, -700.0f);
            await KillLeaderAndReviveAsync(client, leaderId, sceneNumId, seqId: 10);
            Assert.Equal(325.75f, liveCtx.Player.Scene.Position[0], 2);
            Assert.Equal(80.5f, liveCtx.Player.Scene.Position[1], 2);
            Assert.Equal(-415.0f, liveCtx.Player.Scene.Position[2], 2);

            // Clear specific checkpoint 8102 TWICE via CS_SCENE_CLEAR_CHECKPOINT -> replay must NOT wipe checkpoint 8101,
            // so next revival still lands at checkpoint 8101!
            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = sceneNumId,
                SourceUniqueId = 8102UL
            });
            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = sceneNumId,
                SourceUniqueId = 8102UL
            });
            await DrainWithPingBarrierAsync(client);

            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{sceneNumId}:8101"));
            await KillLeaderAndReviveAsync(client, leaderId, sceneNumId, seqId: 11);
            Assert.Equal(110.5f, liveCtx.Player.Scene.Position[0], 2);
            Assert.Equal(45.0f, liveCtx.Player.Scene.Position[1], 2);
            Assert.Equal(-210.25f, liveCtx.Player.Scene.Position[2], 2);

            // Clear remaining scene checkpoints (SourceUniqueId = 0) -> next revival falls back to level PlayerInitPos!
            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = sceneNumId,
                SourceUniqueId = 0UL
            });
            await DrainWithPingBarrierAsync(client);

            var levelCfg = assets.LevelsByNumId[sceneNumId];
            await KillLeaderAndReviveAsync(client, leaderId, sceneNumId, seqId: 12);
            Assert.Equal(levelCfg.PlayerInitPos.X, liveCtx.Player.Scene.Position[0], 2);
            Assert.Equal(levelCfg.PlayerInitPos.Y, liveCtx.Player.Scene.Position[1], 2);
            Assert.Equal(levelCfg.PlayerInitPos.Z, liveCtx.Player.Scene.Position[2], 2);

            var saved = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(saved);
            Assert.Empty(saved!.WorldPois.SpCheckpoints);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task StaminaDungeonAndSpCaps_SingleMultipliedExp_PostLeaveStaminaProtection_AndDictionaryCaps()
    {
        var storeDir = TestPaths.CreateTempDir("track3_stamina_caps_audit");
        const string uid = "trk3caps01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var inventory = app.Services.GetRequiredService<InventoryService>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var sceneNumId = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = sceneNumId });
            await DrainWithPingBarrierAsync(client);

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // 1. Stamina dungeon (dung01_charbreak01, CostStamina=40, reward_dung01_charbreak01 has 240 item_adventureexp + 8 item_char_break_stage_1_2)
            //    RewardMultiplier=2 -> must grant 480 Adventure EXP (NOT 960!), cost 80 stamina once, and reject post-leave ReqReward replay!
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_charbreak01", TeamIndex = 0 });
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

            var staminaBefore = liveCtx!.Player.Adventure.CurStamina;
            var advExpBefore = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);
            var matBefore = inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2");

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
            {
                GameId = "dung01_charbreak01",
                IsPass = true
            });
            await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 2
            });
            await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);

            Assert.Equal(staminaBefore - 80u, liveCtx.Player.Adventure.CurStamina);
            Assert.Equal(480L, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure) - advExpBefore);
            Assert.Equal(matBefore + 16L, inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2"));

            // Confirm leave, then replay ReqReward -> must NOT deduct stamina or grant materials/EXP again!
            await client.SendAsync(new CS_GAME_MECHANICS_CONFIRM_LEAVE_GAME_INST
            {
                GameId = "dung01_charbreak01"
            });
            await client.ExpectAsync<SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST>();

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 2
            });
            var replayMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
            Assert.Empty(replayMsgs.OfType<SC_SYNC_STAMINA>());
            Assert.Empty(replayMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Equal(staminaBefore - 80u, liveCtx.Player.Adventure.CurStamina);
            Assert.Equal(480L, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure) - advExpBefore);
            Assert.Equal(matBefore + 16L, inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2"));

            // 2. Enforce 256 RelatedTargetStates cap & 256 SpCheckpoints cap + fallback clear of current scene without touching other scenes.
            var curSceneId = liveCtx.Player.Scene.LevelId;
            var fullRelated = new SP_INTERACTIVE_OP_ARG_SET_RELATED_TARGET_STATE_BY_INDEX();
            for (var i = 0; i < 256; i++)
            {
                fullRelated.Index.Add(i);
                fullRelated.Value.Add(i + 1);
            }
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE_LIST
            {
                InteractList =
                {
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 9201UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetRelatedTargetStateByIndex,
                        PushRelatedTargetStateByIndex = fullRelated
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 9201UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetRelatedTargetStateByIndex,
                        PushRelatedTargetStateByIndex = new SP_INTERACTIVE_OP_ARG_SET_RELATED_TARGET_STATE_BY_INDEX
                        {
                            Index = { 256 },
                            Value = { 999 }
                        }
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 9201UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetRelatedTargetStateByIndex,
                        PushRelatedTargetStateByIndex = new SP_INTERACTIVE_OP_ARG_SET_RELATED_TARGET_STATE_BY_INDEX
                        {
                            Index = { 5 },
                            Value = { 555 }
                        }
                    }
                }
            });
            var relResp = (await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>(client))
                .OfType<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>()
                .Single();
            Assert.Equal([true, false, true], relResp.InteractResult);
            Assert.Equal(256, liveCtx.Player.WorldPois.SpInteractives[$"{curSceneId}:9201"].RelatedTargetStates!.Count);
            Assert.Equal(555, liveCtx.Player.WorldPois.SpInteractives[$"{curSceneId}:9201"].RelatedTargetStates![5]);

            // Seed 1 checkpoint in another scene + 255 in current scene (= 256 cap), verify 257th rejected,
            // and verify CS_SCENE_CLEAR_CHECKPOINT with unmatched SourceUniqueId clears ONLY current scene checkpoints!
            await sessions.RunWithPlayerLockAsync(uid, () =>
            {
                var cps = liveCtx.Player.WorldPois.SpCheckpoints;
                cps.Clear();
                cps["999:1"] = new SpCheckpointRecord { SceneNumId = 999, ObjId = 1, Pos = [1f, 2f, 3f], ModifyTime = 1 };
                for (ulong i = 1; i <= 255; i++)
                {
                    cps[$"{curSceneId}:{i}"] = new SpCheckpointRecord
                    {
                        SceneNumId = curSceneId,
                        ObjId = i,
                        Pos = [10f, 20f, 30f],
                        ModifyTime = i
                    };
                }
                return Task.CompletedTask;
            });

            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE_LIST
            {
                InteractList =
                {
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 9999UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                        SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
                    }
                }
            });
            var cpCapResp = (await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>(client))
                .OfType<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>()
                .Single();
            Assert.Equal([false], cpCapResp.InteractResult);
            Assert.Equal(256, liveCtx.Player.WorldPois.SpCheckpoints.Count);

            // Unmatched nonzero SourceUniqueId must NOT wipe the scene's checkpoints!
            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = curSceneId,
                SourceUniqueId = 777_777UL
            });
            await DrainWithPingBarrierAsync(client);

            Assert.Equal(256, liveCtx.Player.WorldPois.SpCheckpoints.Count);
            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{curSceneId}:1"));
            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey("999:1"));

            // SourceUniqueId = 0 explicitly clears ONLY current scene checkpoints without touching scene 999!
            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = curSceneId,
                SourceUniqueId = 0UL
            });
            await DrainWithPingBarrierAsync(client);

            Assert.Single(liveCtx.Player.WorldPois.SpCheckpoints);
            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey("999:1"));

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task Round2P1AndP2_DungeonRewardReplay_InterruptSafety_TrainerKillSave_DungeonCheckpoints_AndCacheLifecycle()
    {
        var storeDir = TestPaths.CreateTempDir("track3_r2_dungeon_fixes");
        const string uid = "trk3r2dng1";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var inventory = app.Services.GetRequiredService<InventoryService>();
            var sceneService = app.Services.GetRequiredService<SceneService>();
            var battleHandlers = app.Services.GetRequiredService<BattleAndDungeonHandlers>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var overworldSceneId = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = overworldSceneId });
            var initLoad = await DrainWithPingBarrierAsync(client);
            var leaderId = initLoad.OfType<SC_SELF_SCENE_INFO>().Single().TeamInfo.CurLeaderId;

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // --- P1-1 Part A: Forged ReqReward without an active completed session or settled run must be rejected ---
            var staminaInit = liveCtx!.Player.Adventure.CurStamina;
            var matInit = inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2");
            var expInit = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 1
            });
            var forgedMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(forgedMsgs.OfType<SC_SYNC_STAMINA>());
            Assert.Empty(forgedMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Empty(forgedMsgs.OfType<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>());
            Assert.Equal(staminaInit, liveCtx.Player.Adventure.CurStamina);
            Assert.Equal(matInit, inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2"));
            Assert.Equal(expInit, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure));
            Assert.False(liveCtx.Player.Dungeon.Records.ContainsKey("dung01_charbreak01"));

            // --- P1-1 Part B: Complete & claim dung01_charbreak01, enter ANOTHER dungeon, then replay ReqReward for dung01_charbreak01 ---
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_charbreak01", TeamIndex = 0 });
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
            {
                GameId = "dung01_charbreak01",
                IsPass = true
            });
            await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 1
            });
            await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);

            var staminaAfterClaim1 = liveCtx.Player.Adventure.CurStamina;
            var matAfterClaim1 = inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2");
            var expAfterClaim1 = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);
            Assert.Equal(staminaInit - 40u, staminaAfterClaim1);
            Assert.Equal(matInit + 8, matAfterClaim1);
            Assert.Equal(expInit + 240L, expAfterClaim1);

            // Transition directly to another dungeon (dung01_bossrush01_01) and replay delayed ReqReward for dung01_charbreak01.
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
            var bossEnterMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var bossSceneId = bossEnterMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 1
            });
            var crossReplayMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
            Assert.Empty(crossReplayMsgs.OfType<SC_SYNC_STAMINA>());
            Assert.Empty(crossReplayMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Equal(staminaAfterClaim1, liveCtx.Player.Adventure.CurStamina);
            Assert.Equal(matAfterClaim1, inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2"));
            Assert.Equal(expAfterClaim1, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure));

            // --- P2-12: Checkpoint saved in dung01_bossrush01_01 must NOT bleed into dung01_bossrush01_02 on same scene 210 ---
            // First seed an overworld checkpoint on overworldSceneId to prove overworld checkpoints are preserved.
            await sessions.RunWithPlayerLockAsync(uid, () =>
            {
                liveCtx.Player.WorldPois.SpCheckpoints[$"{overworldSceneId}:8500"] = new SpCheckpointRecord
                {
                    SceneNumId = overworldSceneId,
                    ObjId = 8500UL,
                    Pos = [12f, 34f, -56f],
                    Rot = [0f, 0f, 0f],
                    ModifyTime = 1UL
                };
                return Task.CompletedTask;
            });

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = bossSceneId });
            await DrainWithPingBarrierAsync(client);

            await MoveLeaderAsync(client, leaderId, bossSceneId, 42.5f, 9.0f, -33.25f);
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 8501UL,
                OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
            });
            await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>();
            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{bossSceneId}:8501"));

            // Enter dung01_bossrush01_02 (also scene 210) -> checkpoint 8501 must be cleared while overworld 8500 stays intact!
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_02", TeamIndex = 0 });
            var boss2Enter = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var boss2SceneId = boss2Enter.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            Assert.Equal(bossSceneId, boss2SceneId);
            Assert.False(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{bossSceneId}:8501"));
            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{overworldSceneId}:8500"));

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = boss2SceneId });
            await DrainWithPingBarrierAsync(client);

            await MoveLeaderAsync(client, leaderId, boss2SceneId, 77.0f, 11.0f, -88.0f);
            await KillLeaderAndReviveAsync(client, leaderId, boss2SceneId, seqId: 20);
            var boss2Cfg = assets.LevelsByNumId[boss2SceneId];
            Assert.Equal(boss2Cfg.PlayerInitPos.X, liveCtx.Player.Scene.Position[0], 2);
            Assert.Equal(boss2Cfg.PlayerInitPos.Y, liveCtx.Player.Scene.Position[1], 2);
            Assert.Equal(boss2Cfg.PlayerInitPos.Z, liveCtx.Player.Scene.Position[2], 2);

            // Set checkpoint in _02 then CS_RESTART_DUNGEON -> restart must also clear dungeon checkpoints!
            await MoveLeaderAsync(client, leaderId, boss2SceneId, 55.0f, 12.0f, -66.0f);
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 8502UL,
                OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
            });
            await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>();
            Assert.True(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{boss2SceneId}:8502"));

            await client.SendAsync(new CS_RESTART_DUNGEON
            {
                DungeonId = "dung01_bossrush01_02",
                CompletionStatus = DUNGEON_COMPLETION_STATUS.DcStatusBeforeReward
            });
            await DrainWithPingBarrierAsync(client);
            Assert.False(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{boss2SceneId}:8502"));

            // --- P1-1 Part C: Re-entering dung01_charbreak01 creates an INCOMPLETE session; ReqReward before completion must be rejected ---
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_charbreak01", TeamIndex = 0 });
            var charBreakEnter = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var charBreakSceneId = charBreakEnter.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = charBreakSceneId });
            await DrainWithPingBarrierAsync(client);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 1
            });
            var incompleteMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(incompleteMsgs.OfType<SC_SYNC_STAMINA>());
            Assert.Empty(incompleteMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Equal(staminaAfterClaim1, liveCtx.Player.Adventure.CurStamina);
            Assert.Equal(matAfterClaim1, inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2"));

            // --- P2-10: Early DoCompletion on stamina dungeon + Trainer KillNearbyEnemiesAsync MUST persist kill EXP/gold/count ---
            await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
            {
                GameId = "dung01_charbreak01",
                IsPass = true
            });
            await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);

            var killsBeforeTrainer = liveCtx.Player.Dungeon.TotalEnemyKills;
            var goldBeforeTrainer = liveCtx.Player.Wallet.GetValueOrDefault("item_gold");
            var expBeforeTrainer = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            var (trainerKilledCount, _, trainerGold, trainerExp) = await sessions.RunWithPlayerLockAsync(uid, () =>
                battleHandlers.KillNearbyEnemiesAsync(liveCtx, radius: 0f, maxCount: 50, grantDrops: false, CancellationToken.None));
            await DrainWithPingBarrierAsync(client);

            Assert.True(trainerKilledCount >= 1);
            Assert.True(trainerGold > 0);
            Assert.True(trainerExp > 0);

            var persistedAfterTrainerKill = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(persistedAfterTrainerKill);
            Assert.Equal(killsBeforeTrainer + trainerKilledCount, persistedAfterTrainerKill!.Dungeon.TotalEnemyKills);
            Assert.Equal(goldBeforeTrainer + trainerGold, persistedAfterTrainerKill.Wallet.GetValueOrDefault("item_gold"));
            Assert.Equal(expBeforeTrainer + trainerExp, ComputeCumulativeAdventureExp(assets, persistedAfterTrainerKill.Adventure));

            // --- P1-2: Leave stamina dungeon WITHOUT claiming yet, verify interrupt-safe post-leave claim ---
            await client.SendAsync(new CS_GAME_MECHANICS_CONFIRM_LEAVE_GAME_INST
            {
                GameId = "dung01_charbreak01"
            });
            await client.ExpectAsync<SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST>();

            Assert.True(sceneService.TryGetSettledDungeonRun(uid, "dung01_charbreak01", out var preClaimSettled));
            Assert.True(preClaimSettled.IsPass);
            Assert.False(preClaimSettled.RewardsGranted);

            var staminaBeforePostLeave = liveCtx.Player.Adventure.CurStamina;
            var matBeforePostLeave = inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2");
            var expBeforePostLeave = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            // Part A: Cancelled connection before claim must NOT mutate stamina/rewards OR mark settledRun.RewardsGranted!
            using (var cancelledCts = new CancellationTokenSource())
            {
                cancelledCts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    sessions.RunWithPlayerLockAsync(uid, () =>
                        battleHandlers.OnGameMechanicsReqRewardAsync(
                            liveCtx,
                            new CS_GAME_MECHANICS_REQ_REWARD { GameId = "dung01_charbreak01", RewardMultiplier = 1 },
                            cancelledCts.Token)));
            }

            Assert.Equal(staminaBeforePostLeave, liveCtx.Player.Adventure.CurStamina);
            Assert.Equal(matBeforePostLeave, inventory.GetItemCount(liveCtx.Player, "item_char_break_stage_1_2"));
            Assert.True(sceneService.TryGetSettledDungeonRun(uid, "dung01_charbreak01", out var stillUnclaimed));
            Assert.False(stillUnclaimed.RewardsGranted);

            // Part B: Send post-leave ReqReward, receive SC_SYNC_STAMINA -> immediately verify disk save ALREADY committed
            // BOTH stamina deduction AND full rewards atomically BEFORE SC_SYNC_STAMINA was even emitted!
            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_charbreak01",
                RewardMultiplier = 1
            });
            var staminaSyncMsg = await client.ExpectAsync<SC_SYNC_STAMINA>();
            Assert.Equal(-40, staminaSyncMsg.Delta);

            var diskAtStaminaSync = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(diskAtStaminaSync);
            Assert.Equal(staminaBeforePostLeave - 40u, diskAtStaminaSync!.Adventure.CurStamina);
            Assert.Equal(matBeforePostLeave + 8, inventory.GetItemCount(diskAtStaminaSync, "item_char_break_stage_1_2"));
            Assert.Equal(expBeforePostLeave + 240L, ComputeCumulativeAdventureExp(assets, diskAtStaminaSync.Adventure));

            await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);

            // --- P2-14: SettledDungeonRun TTL expiry + disconnect cleanup via DI-injected SessionRegistry ---
            var expiredNow = PlayerSessionContext.ServerTimeSec();
            sceneService.RecordSettledDungeonRun(
                uid,
                "dung_expired_ttl_test",
                gameUniqueId: 999_001L,
                isPass: true,
                passTime: 10,
                rewardsGranted: false,
                settledAtSec: expiredNow - sceneService.SettledDungeonTtlSec - 5L,
                sessionGeneration: liveCtx.SessionGeneration);
            Assert.False(sceneService.TryGetSettledDungeonRun(uid, "dung_expired_ttl_test", out _));

            // Explicitly disconnect without reconnect ticket -> DI-registered disconnect hook must clear all per-UID caches!
            Assert.True(sceneService.HasCachedStateForUid(uid));
            liveCtx.IsExplicitLogout = true;
            await client.DisposeAsync();

            var cleanupDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (sceneService.HasCachedStateForUid(uid) && DateTime.UtcNow < cleanupDeadline)
                await Task.Delay(25);

            Assert.False(sceneService.HasCachedStateForUid(uid));

            // Abandoned reconnect path: disconnect WITH reconnect ticket retains cache for seamless reconnect,
            // then a cold login abandons the ticket and clears stale-generation caches!
            await using (var clientReconnectable = new HeadlessClient())
            {
                await clientReconnectable.ConnectAsync("127.0.0.1", gamePort);
                await clientReconnectable.LoginAndCollectInitialSyncAsync(uid);
                Assert.True(sessions.TryGet(uid, out var reconCtx) && reconCtx is not null);

                sceneService.RecordSettledDungeonRun(
                    uid,
                    "dung_abandoned_recon_test",
                    gameUniqueId: 999_002L,
                    isPass: true,
                    passTime: 12,
                    rewardsGranted: false,
                    settledAtSec: PlayerSessionContext.ServerTimeSec(),
                    sessionGeneration: reconCtx!.SessionGeneration);
                Assert.True(sceneService.TryGetSettledDungeonRun(uid, "dung_abandoned_recon_test", out _));
            }

            // Wait for disconnect finalization; reconnect ticket is saved so cache must still be preserved!
            var ticketDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (sessions.TryGet(uid, out _) && DateTime.UtcNow < ticketDeadline)
                await Task.Delay(25);
            Assert.True(sceneService.TryGetSettledDungeonRun(uid, "dung_abandoned_recon_test", out _));

            // Fresh cold login abandons the saved reconnect ticket -> InvokeAbandonedReconnectCleanupAsync clears stale cache!
            await using (var coldClient = new HeadlessClient())
            {
                await coldClient.ConnectAsync("127.0.0.1", gamePort);
                await coldClient.LoginAndCollectInitialSyncAsync(uid);
                Assert.False(sceneService.TryGetSettledDungeonRun(uid, "dung_abandoned_recon_test", out _));

                if (sessions.TryGet(uid, out var coldCtx) && coldCtx is not null)
                    coldCtx.IsExplicitLogout = true;
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task Round2P1AndP2_DoodadValidation_ExplicitIdempotency_GroupUnlock_DuplicateLoad_PartialDamage_BossStaticEnemy_AndBatchOpValidation()
    {
        var storeDir = TestPaths.CreateTempDir("track3_r2_world_fixes");
        const string uid = "trk3r2wld1";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            opts.EnableAdminConsole = true;

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var inventory = app.Services.GetRequiredService<InventoryService>();
            var sceneService = app.Services.GetRequiredService<SceneService>();

            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var map01Lv001Id = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            Assert.Equal(21, map01Lv001Id);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // --- P1-6: Doodad group unlock filtering at domain development level 1 (group 2100030082 -> 4 of 5 unlocked; 2100030769 locked) ---
            var domain1 = assets.ResolveDomainForLevel(map01Lv001Id);
            await sessions.RunWithPlayerLockAsync(uid, () =>
            {
                liveCtx!.Player.DomainDevLevels[domain1] = 1u;
                liveCtx.Player.Adventure.WorldLevel = 1;
                return Task.CompletedTask;
            });

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv001Id });
            var lv1LoadMsgs = await DrainWithPingBarrierAsync(client);
            var lv1Interactives = lv1LoadMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.InteractiveList)
                .Select(i => i.CommonInfo.Id)
                .ToHashSet();

            Assert.Contains(2100030765UL, lv1Interactives);
            Assert.Contains(2100030766UL, lv1Interactives);
            Assert.Contains(2100030767UL, lv1Interactives);
            Assert.Contains(2100030768UL, lv1Interactives);
            Assert.DoesNotContain(2100030769UL, lv1Interactives);

            // Breaking locked child 2100030769 at Lv 1 must be rejected cleanly (0 ore, no leave-view, no SP state).
            var origBeforeLocked = inventory.GetItemCount(liveCtx!.Player, "item_originium_ore");
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100030769UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            var lockedBreakMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(lockedBreakMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBeforeLocked, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{map01Lv001Id}:2100030769"));

            // --- P2-8: Stale SceneNumId load-finish, duplicate load-finish, and trainer oneHitKill toggle must NOT resend interactives ---
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = 98 });
            var staleLoadMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(staleLoadMsgs.OfType<SC_SELF_SCENE_INFO>());
            Assert.Empty(staleLoadMsgs.OfType<SC_OBJECT_ENTER_VIEW>());

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv001Id });
            var dupLoadMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Single(dupLoadMsgs.OfType<SC_SELF_SCENE_INFO>());
            Assert.Empty(dupLoadMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList));

            var ohkResp = await adminHttp.PostAsync(
                "/api/admin/trainer/state",
                new StringContent(JsonSerializer.Serialize(new { uid, oneHitKill = true }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, ohkResp.StatusCode);
            var ohkMsgs = await DrainWithPingBarrierAsync(client);
            Assert.NotEmpty(ohkMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));
            Assert.Empty(ohkMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList));

            // Raise DomainDevLevel to 6 -> RefreshVisibleObjectsAsync spawns newly unlocked 2100030769 WITHOUT resending old ones!
            await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                liveCtx.Player.DomainDevLevels[domain1] = 6u;
                await sceneService.RefreshVisibleObjectsAsync(liveCtx, CancellationToken.None);
            });
            var unlockRefreshMsgs = await DrainWithPingBarrierAsync(client);
            var newlySpawnedIds = unlockRefreshMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.InteractiveList)
                .Select(i => i.CommonInfo.Id)
                .ToList();
            Assert.Contains(2100030769UL, newlySpawnedIds);
            Assert.DoesNotContain(2100030765UL, newlySpawnedIds);

            // --- P1-3 & P1-4: Non-breakable chest rejection, foreign-scene rejection, and explicit ItemId break idempotency ---
            // Chest 2100010036 (int_trchest_common) must NOT be breakable and must NOT become consumed!
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100010036UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            var chestBreakMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(chestBreakMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{map01Lv001Id}:2100010036"));

            // Empty-ItemId break on 2100020577 grants 2 ore; following it with explicit ItemId must grant 0 ore!
            var origBeforeCluster = inventory.GetItemCount(liveCtx.Player, "item_originium_ore");
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100020577UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            var firstBreakMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Single(firstBreakMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBeforeCluster + 2, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100020577UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                ItemId = "item_originium_ore"
            });
            var explicitAfterEmptyMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(explicitAfterEmptyMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBeforeCluster + 2, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            // Explicit ItemId break on fresh cluster 2100030765 grants 1 ore once; replaying explicit ItemId grants 0!
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100030765UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                ItemId = "item_originium_ore"
            });
            var explicitFirstMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Single(explicitFirstMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBeforeCluster + 3, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100030765UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                ItemId = "item_originium_ore"
            });
            var explicitReplayMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(explicitReplayMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBeforeCluster + 3, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

            // --- P2-13: Batch OpType vs DataCase mismatch must NOT execute mismatched oneof and must return InteractResult=false ---
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE_LIST
            {
                InteractList =
                {
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 9801UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetState,
                        SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
                    },
                    new CS_SCENE_INTERACT_SP_INTERACTIVE
                    {
                        ObjId = 9802UL,
                        OpType = SP_INTERACTIVE_OP_TYPE.SetState,
                        State = 4
                    }
                }
            });
            var mismatchBatchResp = (await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>(client))
                .OfType<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>()
                .Single();
            Assert.Equal([false, true], mismatchBatchResp.InteractResult);
            Assert.False(liveCtx.Player.WorldPois.SpCheckpoints.ContainsKey($"{map01Lv001Id}:9801"));
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{map01Lv001Id}:9801"));
            Assert.Equal(4, liveCtx.Player.WorldPois.SpInteractives[$"{map01Lv001Id}:9802"].State);

            // Teleport to level 98 -> delayed break for level-21 ore 2100020577 must be rejected!
            var baseLevelId = assets.LevelsByStrId["base01_lv001"].IdNum;
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx, baseLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = baseLevelId });
            await DrainWithPingBarrierAsync(client);

            var origBeforeForeign = inventory.GetItemCount(liveCtx.Player, "item_originium_ore");
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 2100020577UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            var foreignBreakMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(foreignBreakMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(origBeforeForeign, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));
            Assert.False(liveCtx.Player.WorldPois.SpInteractives.ContainsKey($"{baseLevelId}:2100020577"));

            // --- P2-9: Partial damage (NewHpRatio=5000) on _once doodad 3400021133 must NOT permanently suppress it on reload ---
            const int map01Lv005Id = 34;
            var lv34Cfg = assets.LevelsByNumId[map01Lv005Id];
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx,
                    map01Lv005Id,
                    lv34Cfg.PlayerInitPos.X,
                    lv34Cfg.PlayerInitPos.Y,
                    lv34Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv005Id });
            var lv34Load1 = await DrainWithPingBarrierAsync(client);
            Assert.Contains(
                lv34Load1.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList),
                i => i.CommonInfo.Id == 3400021133UL);

            // Apply partial damage (5000 > 0) to _once doodad 3400021133.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 3400021133UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 5000UL
            });
            var partialOnceMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(partialOnceMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(5000UL, liveCtx.Player.WorldPois.SpInteractives[$"{map01Lv005Id}:3400021133"].HpRatio);

            // Leave scene 34 and return -> 3400021133 MUST still spawn because HpRatio > 0!
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx, baseLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx,
                    map01Lv005Id,
                    lv34Cfg.PlayerInitPos.X,
                    lv34Cfg.PlayerInitPos.Y,
                    lv34Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv005Id });
            var lv34Load2 = await DrainWithPingBarrierAsync(client);
            Assert.Contains(
                lv34Load2.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList),
                i => i.CommonInfo.Id == 3400021133UL);

            // Now break 3400021133 fully (NewHpRatio=0) -> on reload it MUST be permanently filtered out!
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = 3400021133UL,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                NewHpRatio = 0UL
            });
            await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);

            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx, baseLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx,
                    map01Lv005Id,
                    lv34Cfg.PlayerInitPos.X,
                    lv34Cfg.PlayerInitPos.Y,
                    lv34Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map01Lv005Id });
            var lv34Load3 = await DrainWithPingBarrierAsync(client);
            Assert.DoesNotContain(
                lv34Load3.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.InteractiveList),
                i => i.CommonInfo.Id == 3400021133UL);

            // --- P2-7: Boss-scene unspawned static enemy 41100000008 in dung02_bossrush02_01 must be rejected ---
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung02_bossrush02_01", TeamIndex = 0 });
            var bossRush2Enter = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var bossRush2SceneId = bossRush2Enter.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            Assert.Equal(411, bossRush2SceneId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = bossRush2SceneId });
            var bossRush2Load = await DrainWithPingBarrierAsync(client);
            var syntheticBoss = Assert.Single(bossRush2Load.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));
            Assert.True(syntheticBoss.CommonInfo.Id >= ActiveDungeonRegistry.DungeonEnemyEntityIdBase);

            var killsBeforeStatic = liveCtx.Player.Dungeon.TotalEnemyKills;
            var goldBeforeStatic = liveCtx.Player.Wallet.GetValueOrDefault("item_gold");
            var expBeforeStatic = ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure);

            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = 41100000008UL,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 50,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = 41100000008UL,
                                SceneNumId = bossRush2SceneId
                            }
                        }
                    }
                }
            });
            var staticKillMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(staticKillMsgs.OfType<SC_SCENE_DROP_CREATE>());
            Assert.Empty(staticKillMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(killsBeforeStatic, liveCtx.Player.Dungeon.TotalEnemyKills);
            Assert.Equal(goldBeforeStatic, liveCtx.Player.Wallet.GetValueOrDefault("item_gold"));
            Assert.Equal(expBeforeStatic, ComputeCumulativeAdventureExp(assets, liveCtx.Player.Adventure));

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    private static long ComputeCumulativeAdventureExp(AssetManager assets, PlayerAdventureData adv)
    {
        long total = adv.Exp;
        for (var lv = 1; lv < adv.Level; lv++)
        {
            long reqExp = 1000L * Math.Max(1, lv);
            if (assets.Extracted.AdventureLevels.TryGetValue(lv, out var entry) && entry.NextLevelUpExp > 0)
            {
                reqExp = entry.NextLevelUpExp > entry.LevelUpExp
                    ? entry.NextLevelUpExp - entry.LevelUpExp
                    : entry.NextLevelUpExp;
            }
            total += reqExp;
        }
        return total;
    }

    private static Task MoveLeaderAsync(
        HeadlessClient client,
        ulong leaderId,
        int sceneNumId,
        float x,
        float y,
        float z) =>
        client.SendAsync(new CS_MOVE_OBJECT_MOVE
        {
            MoveInfo =
            {
                new MOVE_OBJECT_MOVE_INFO
                {
                    Objid = leaderId,
                    SceneNumId = sceneNumId,
                    MotionInfo = new MOTION_INFO
                    {
                        Position = new VECTOR { X = x, Y = y, Z = z },
                        Rotation = new VECTOR { X = 0f, Y = 90f, Z = 0f },
                        State = MOTION_STATE.MotionWalk
                    }
                }
            }
        });

    private static async Task KillLeaderAndReviveAsync(
        HeadlessClient client,
        ulong leaderId,
        int sceneNumId,
        int seqId)
    {
        await client.SendAsync(new CS_BATTLE_OP
        {
            ClientData = new BATTLE_CLIENT_DATA
            {
                OpList =
                {
                    new BATTLE_CLIENT_OP_DATA
                    {
                        OwnerId = leaderId,
                        OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                        SeqId = seqId,
                        EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                        {
                            EntityInstId = leaderId,
                            SceneNumId = sceneNumId
                        }
                    }
                }
            }
        });
        await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);

        await client.SendAsync(new CS_SCENE_REVIVAL());
        var revivalMsgs = await CollectUntilAsync<SC_SELF_SCENE_INFO>(client);
        Assert.Single(revivalMsgs.OfType<SC_SCENE_REVIVAL>());
    }

    [Fact]
    public async Task DefaultInteract_EtherCoinAndWildPlantGathering_WorkEndToEndAsync()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("default_interact_pick");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var sceneService = app.Services.GetRequiredService<SceneService>();
            var inventory = app.Services.GetRequiredService<InventoryService>();
            const string uid = "pickgather01";

            // 1. Verify EVERY non-core int_doodad_* template in 1.7.2 WorldEntityRegistry resolves to >= 1 valid item!
            var allNonCoreDoodads = assets.WorldEntities.Values
                .Where(e => e.EntityType == SceneService.WorldEntityTypeInteractive &&
                            !string.IsNullOrEmpty(e.DetailId) &&
                            e.DetailId.StartsWith("int_doodad_", StringComparison.Ordinal) &&
                            !e.DetailId.StartsWith("int_doodad_core_", StringComparison.Ordinal))
                .Select(e => e.DetailId!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            Assert.NotEmpty(allNonCoreDoodads);
            foreach (var tmpl in allNonCoreDoodads)
            {
                var drops = BattleAndDungeonHandlers.ResolveBrokenDoodadDrops(assets, tmpl);
                Assert.True(
                    drops.Count > 0 && drops.All(d => !string.IsNullOrWhiteSpace(d.ItemId) && d.Count >= 1),
                    $"Expected non-empty positive drops for '{tmpl}', got {drops.Count}.");
            }

            // 2. Enter map01_lv002 and collect both an int_collection_coin (ether) and an int_doodad_flower_1 (荞花)
            //    via CS_SCENE_INTERACT_SP_INTERACTIVE { OpType = DefaultInteract, Data = None }.
            var lv002Cfg = assets.LevelsByStrId["map01_lv002"];
            var lv002Id = lv002Cfg.IdNum;

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var initSceneNum = initSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = initSceneNum });
            await DrainWithPingBarrierAsync(client);

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // Teleport to map01_lv002
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx!,
                    lv002Id,
                    lv002Cfg.PlayerInitPos.X,
                    lv002Cfg.PlayerInitPos.Y,
                    lv002Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            var enterLv2 = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            Assert.Equal(lv002Id, enterLv2.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = lv002Id });
            var lv2LoadMsgs = await DrainWithPingBarrierAsync(client);
            var lv2Interactives = lv2LoadMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.InteractiveList)
                .ToList();

            var etherCoin = lv2Interactives.First(i => i.CommonInfo.Templateid == "int_collection_coin");
            var flower = lv2Interactives.First(i => i.CommonInfo.Templateid == "int_doodad_flower_1");

            // 2a. Collect ether coin via DefaultInteract -> +1 item_collection_ether + toast(1) + SC_SCENE_COLLECTION_MODIFY + LEAVE_VIEW
            var etherBefore = inventory.GetItemCount(liveCtx!.Player, "item_collection_ether");
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = etherCoin.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DefaultInteract
            });
            var etherMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            var etherToastBegin = Assert.Single(etherMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Equal(1, etherToastBegin.RewardSourceType);
            var etherToastEnd = Assert.Single(etherMsgs.OfType<SC_REWARD_TOAST_END>());
            Assert.Contains(etherToastEnd.RewardVirtualList, r => r.Id == "item_collection_ether" && r.Count == 1);
            var colMod = Assert.Single(etherMsgs.OfType<SC_SCENE_COLLECTION_MODIFY>());
            Assert.Equal(etherCoin.CommonInfo.Id, colMod.NewDetailObjId);
            var etherLeave = Assert.Single(etherMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Contains(etherLeave.ObjList, o => o.ObjType == (int)MOVE_OBJECT_TYPE.Interactive && o.ObjId == etherCoin.CommonInfo.Id);
            Assert.Equal(etherBefore + 1, inventory.GetItemCount(liveCtx.Player, "item_collection_ether"));

            // Duplicate ether coin touch must be idempotent (no double grant, no second leave-view).
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = etherCoin.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DefaultInteract
            });
            var dupEtherMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(dupEtherMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(etherBefore + 1, inventory.GetItemCount(liveCtx.Player, "item_collection_ether"));

            // 2b. Gather 荞花 (int_doodad_flower_1) via DefaultInteract -> +1 item_plant_moss_1 + toast(1) + LEAVE_VIEW
            var mossBefore = inventory.GetItemCount(liveCtx.Player, "item_plant_moss_1");
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = flower.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DefaultInteract
            });
            var flowerMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            var flowerToastBegin = Assert.Single(flowerMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Equal(1, flowerToastBegin.RewardSourceType);
            var flowerToastEnd = Assert.Single(flowerMsgs.OfType<SC_REWARD_TOAST_END>());
            Assert.Contains(flowerToastEnd.RewardVirtualList, r => r.Id == "item_plant_moss_1" && r.Count == 1);
            var flowerLeave = Assert.Single(flowerMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Contains(flowerLeave.ObjList, o => o.ObjType == (int)MOVE_OBJECT_TYPE.Interactive && o.ObjId == flower.CommonInfo.Id);
            Assert.Equal(mossBefore + 1, inventory.GetItemCount(liveCtx.Player, "item_plant_moss_1"));

            // Duplicate gather in same visit must be idempotent.
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = flower.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DefaultInteract
            });
            var dupFlowerMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Empty(dupFlowerMsgs.OfType<SC_OBJECT_LEAVE_VIEW>());
            Assert.Equal(mossBefore + 1, inventory.GetItemCount(liveCtx.Player, "item_plant_moss_1"));

            // 3. Teleport away and back to map01_lv002 -> ether coin stays permanently collected, while 荞花 respawns!
            var baseLevelId = assets.LevelsByStrId["base01_lv001"].IdNum;
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx!, baseLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = baseLevelId });
            await DrainWithPingBarrierAsync(client);

            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx!,
                    lv002Id,
                    lv002Cfg.PlayerInitPos.X,
                    lv002Cfg.PlayerInitPos.Y,
                    lv002Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = lv002Id });
            var revisitMsgs = await DrainWithPingBarrierAsync(client);
            var revisitIds = revisitMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.InteractiveList)
                .Select(i => i.CommonInfo.Id)
                .ToHashSet();

            Assert.DoesNotContain(etherCoin.CommonInfo.Id, revisitIds);
            Assert.Contains(flower.CommonInfo.Id, revisitIds);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task RiverDrowningRepatriate_ForwardsPassThroughDataAndUsesSafeZonePriorityAsync()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("river_repatriate");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var sceneService = app.Services.GetRequiredService<SceneService>();
            const string uid = "repat01";

            Assert.True(assets.LevelsByStrId.TryGetValue("map01_lv002", out var lv002Cfg));
            var lv002Id = lv002Cfg.IdNum;

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var initSceneNum = initSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = initSceneNum });
            await DrainWithPingBarrierAsync(client);

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(
                    liveCtx!,
                    lv002Id,
                    lv002Cfg.PlayerInitPos.X,
                    lv002Cfg.PlayerInitPos.Y,
                    lv002Cfg.PlayerInitPos.Z,
                    CancellationToken.None));
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = lv002Id });
            await DrainWithPingBarrierAsync(client);

            // 1. River fall without a safe zone: must send SC_SCENE_REPATRIATE then SC_SCENE_TELEPORT
            //    with PassThroughData echoed verbatim so client LoadFinishStep invokes _OnRepatriateTpCallback
            //    and fades out the black screen (instead of leaving it stuck black forever).
            var waterPt1 = new PASS_THROUGH_DATA
            {
                IntArgs = { 3, 0, 42, 7 },
                StrArgs = { "water" },
                CtxCurrentType = 2,
                CtxCurrentVal = "cb1"
            };
            await client.SendAsync(new CS_SCENE_REPATRIATE
            {
                SceneNumId = lv002Id,
                RepatriateSource = 3, // RepatriateSource.Water
                PassThroughData = waterPt1
            });

            var repMsgs1 = await CollectUntilAsync<SC_SCENE_TELEPORT>(client);
            Assert.DoesNotContain(repMsgs1, m => m is SC_CHANGE_SCENE_BEGIN_NOTIFY or SC_ENTER_SCENE_NOTIFY);
            var repNotify1 = Assert.Single(repMsgs1.OfType<SC_SCENE_REPATRIATE>());
            var repTp1 = Assert.Single(repMsgs1.OfType<SC_SCENE_TELEPORT>());
            Assert.True(repMsgs1.IndexOf(repNotify1) < repMsgs1.IndexOf(repTp1));

            Assert.Equal(lv002Id, repNotify1.SceneNumId);
            Assert.Equal(3, repNotify1.RepatriateSource);
            Assert.Equal(SCENE_CHECKPOINT_TYPE.LevelStartPoint, repNotify1.UsingPointType);

            Assert.Equal(lv002Id, repTp1.SceneNumId);
            Assert.Equal(SceneService.TeleportReasonServerRepatriate, repTp1.TeleportReason);
            Assert.True(repTp1.TpUuid > 0);
            Assert.NotEmpty(repTp1.ObjIdList);
            Assert.NotNull(repTp1.Position);
            Assert.NotNull(repTp1.Rotation);
            Assert.Equal(lv002Cfg.PlayerInitPos.X, repTp1.Position.X, 3);
            Assert.Equal(lv002Cfg.PlayerInitPos.Y, repTp1.Position.Y, 3);
            Assert.Equal(lv002Cfg.PlayerInitPos.Z, repTp1.Position.Z, 3);
            Assert.Equal(new long[] { 3, 0, 42, 7 }, repTp1.PassThroughData.IntArgs);
            Assert.Equal(new[] { "water" }, repTp1.PassThroughData.StrArgs);
            Assert.Equal(2, repTp1.PassThroughData.CtxCurrentType);
            Assert.Equal("cb1", repTp1.PassThroughData.CtxCurrentVal);

            await client.SendAsync(new CS_SCENE_TELEPORT_FINISH { TpUuid = repTp1.TpUuid });
            await DrainWithPingBarrierAsync(client);

            // 2. Record riverbank safe zone -> river fall must rescue back to the riverbank (LastSafeZonePoint)
            await client.SendAsync(new CS_SCENE_SET_LAST_SAFE_ZONE
            {
                SceneNumId = lv002Id,
                Position = new VECTOR { X = -650f, Y = 119.5f, Z = -120f },
                Rotation = new VECTOR { X = 0f, Y = 135f, Z = 0f }
            });
            await DrainWithPingBarrierAsync(client);

            var waterPt2 = new PASS_THROUGH_DATA { IntArgs = { 3, 0, 99, 2 } };
            await client.SendAsync(new CS_SCENE_REPATRIATE
            {
                SceneNumId = lv002Id,
                RepatriateSource = 3,
                PassThroughData = waterPt2
            });

            var repMsgs2 = await CollectUntilAsync<SC_SCENE_TELEPORT>(client);
            var repNotify2 = Assert.Single(repMsgs2.OfType<SC_SCENE_REPATRIATE>());
            var repTp2 = Assert.Single(repMsgs2.OfType<SC_SCENE_TELEPORT>());
            Assert.Equal(SCENE_CHECKPOINT_TYPE.LastSafeZonePoint, repNotify2.UsingPointType);
            Assert.True(repTp2.TpUuid > repTp1.TpUuid);
            Assert.Equal(-650f, repTp2.Position.X, 3);
            Assert.Equal(119.5f, repTp2.Position.Y, 3);
            Assert.Equal(-120f, repTp2.Position.Z, 3);
            Assert.Equal(135f, repTp2.Rotation.Y, 3);
            Assert.Equal(new long[] { 3, 0, 99, 2 }, repTp2.PassThroughData.IntArgs);

            var liveLeaderPos = SceneService.GetLiveLeaderPosition(liveCtx);
            Assert.Equal(-650f, liveLeaderPos.X, 3);
            Assert.Equal(119.5f, liveLeaderPos.Y, 3);
            Assert.Equal(-120f, liveLeaderPos.Z, 3);

            await client.SendAsync(new CS_SCENE_TELEPORT_FINISH { TpUuid = repTp2.TpUuid });
            await DrainWithPingBarrierAsync(client);

            // 3. GetUnstuck must skip LastSafeZonePos so stuck players actually escape to checkpoint/start
            await client.SendAsync(new CS_SCENE_GET_UNSTUCK_REQ { SceneNumId = lv002Id });
            var unstuckMsgs = await CollectUntilAsync<SC_SCENE_TELEPORT>(client);
            Assert.Single(unstuckMsgs.OfType<SC_SCENE_GET_UNSTUCK_RSP>());
            var unstuckNotify = Assert.Single(unstuckMsgs.OfType<SC_SCENE_REPATRIATE>());
            var unstuckTp = Assert.Single(unstuckMsgs.OfType<SC_SCENE_TELEPORT>());
            Assert.Equal(SCENE_CHECKPOINT_TYPE.LevelStartPoint, unstuckNotify.UsingPointType);
            Assert.Equal(SceneService.TeleportReasonServerGetUnstuck, unstuckTp.TeleportReason);
            Assert.Equal(lv002Cfg.PlayerInitPos.X, unstuckTp.Position.X, 3);
            Assert.Equal(lv002Cfg.PlayerInitPos.Z, unstuckTp.Position.Z, 3);

            // 4. Clearing LastSafeZone falls back cleanly to LevelStartPoint on next river fall
            await client.SendAsync(new CS_SCENE_CLEAR_LAST_SAFE_ZONE { SceneNumId = lv002Id });
            await DrainWithPingBarrierAsync(client);

            await client.SendAsync(new CS_SCENE_REPATRIATE
            {
                SceneNumId = lv002Id,
                RepatriateSource = 3,
                PassThroughData = new PASS_THROUGH_DATA { IntArgs = { 3, 0, 105, 3 } }
            });
            var repMsgs3 = await CollectUntilAsync<SC_SCENE_TELEPORT>(client);
            Assert.Equal(SCENE_CHECKPOINT_TYPE.LevelStartPoint, Assert.Single(repMsgs3.OfType<SC_SCENE_REPATRIATE>()).UsingPointType);
            Assert.Equal(new long[] { 3, 0, 105, 3 }, Assert.Single(repMsgs3.OfType<SC_SCENE_TELEPORT>()).PassThroughData.IntArgs);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    private static ServerOptions CreateOptions(int confPort, int gamePort, int adminPort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AdminAddr = $"127.0.0.1:{adminPort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = false
    };

    private static (int ConfPort, int GamePort, int AdminPort) ReserveThreeDistinctPorts()
    {
        var used = new HashSet<int>();
        while (used.Count < 3)
            used.Add(TestPaths.ReserveFreePort());
        var arr = used.ToArray();
        return (arr[0], arr[1], arr[2]);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<T>(HeadlessClient client, int timeoutSeconds = 10)
        where T : class, IMessage<T>
    {
        var list = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            var rem = deadline - DateTime.UtcNow;
            if (rem <= TimeSpan.Zero)
                break;

            var item = await client.ReadNextAsync(rem);
            if (item is null)
                throw new InvalidOperationException($"Connection closed before receiving {typeof(T).Name}.");

            list.Add(item.Value.Message);
            if (item.Value.Message is T)
                return list;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
    }

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(HeadlessClient client)
    {
        var token = Interlocked.Increment(ref _pingCounter);
        await client.SendAsync(new CS_PING { ClientTs = token });

        var list = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var rem = deadline - DateTime.UtcNow;
            if (rem <= TimeSpan.Zero)
                break;

            var item = await client.ReadNextAsync(rem);
            if (item is null)
                throw new InvalidOperationException("Connection closed while draining to SC_PING barrier.");

            if (item.Value.Message is SC_PING ping && ping.ClientTs == token)
                return list;

            list.Add(item.Value.Message);
        }

        throw new TimeoutException("Timed out waiting for SC_PING barrier.");
    }

    private static void CleanupDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }
}
