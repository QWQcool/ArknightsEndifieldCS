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
            var spcstoneDoodad = spawnedInteractives.First(i => i.CommonInfo.Templateid.StartsWith("int_doodad_spcstone_", StringComparison.Ordinal));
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
            await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = spcstoneDoodad.CommonInfo.Id,
                OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak
            });
            await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
            Assert.Equal(origBeforeSpc + 1, inventory.GetItemCount(liveCtx.Player, "item_originium_ore"));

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
            var preAckMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
            var preComplete = preAckMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single();
            Assert.True(preComplete.IsPass);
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
            var lateDoCompMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
            Assert.Empty(lateDoCompMsgs.OfType<SC_REWARD_TOAST_BEGIN>());

            await client.SendAsync(new CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK
            {
                GameId = "dung01_bossrush01_02"
            });
            var latePreAckMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
            Assert.Empty(latePreAckMsgs.OfType<SC_REWARD_TOAST_BEGIN>());

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_bossrush01_02",
                RewardMultiplier = 1
            });
            var lateReqRewardMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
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
            var failCompMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
            Assert.False(failCompMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single().IsPass);

            await client.SendAsync(new CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK
            {
                GameId = "dung01_bossrush01_03"
            });
            var postFailAckMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(client);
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

            // Clear specific checkpoint 8102 via CS_SCENE_CLEAR_CHECKPOINT -> next revival lands at checkpoint 8101!
            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = sceneNumId,
                SourceUniqueId = 8102UL
            });
            await DrainWithPingBarrierAsync(client);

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

            await client.SendAsync(new CS_SCENE_CLEAR_CHECKPOINT
            {
                SceneNumId = curSceneId,
                SourceUniqueId = 777_777UL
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
