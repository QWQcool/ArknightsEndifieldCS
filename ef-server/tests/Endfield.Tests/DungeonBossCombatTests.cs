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
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

public sealed class DungeonBossCombatTests
{
    private static ulong _pingCounter = 90_000;

    [Fact]
    public async Task AssetManager_LoadsScriptEnemiesAndDungeonEnemyLevels_Cleanly()
    {
        using var assets = new AssetManager(
            new ServerOptions { AssetsDir = TestPaths.AssetsDir },
            NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);

        // Verify dung01_bdg001 (level 210) script enemies loaded from m_scriptEntityIdList + m_scriptEntityBriefInfo.
        Assert.True(assets.ScriptEnemiesByLevelId.TryGetValue(210, out var bdg001Scripts));
        Assert.NotNull(bdg001Scripts);
        Assert.Equal(4, bdg001Scripts!.Count);
        Assert.All(bdg001Scripts, s =>
        {
            Assert.Equal(210, s.LevelId);
            Assert.Equal("eny_0051_rodin", s.DetailId);
            Assert.Equal(-854.51f, s.Position.X, 2);
            Assert.Equal(142.931f, s.Position.Y, 2);
            Assert.Equal(185.38f, s.Position.Z, 2);
            Assert.Equal(181.57f, s.Rotation.Y, 1);
        });

        // Verify DungeonTableEntry exposes EnemyIds and EnemyLevels for all 4 Rodin difficulties.
        var expectedLevels = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["dung01_bossrush01_01"] = 40,
            ["dung01_bossrush01_02"] = 60,
            ["dung01_bossrush01_03"] = 80,
            ["dung01_bossrush01_04"] = 90
        };
        foreach (var (dungeonId, expectedLv) in expectedLevels)
        {
            Assert.True(assets.Extracted.Dungeons.TryGetValue(dungeonId, out var entry));
            Assert.NotNull(entry);
            Assert.NotNull(entry!.EnemyIds);
            Assert.Equal(["eny_0051_rodin"], entry.EnemyIds);
            Assert.NotNull(entry.EnemyLevels);
            Assert.Equal([expectedLv], entry.EnemyLevels);
        }

        // Every enemyId referenced across DungeonTable must resolve an attribute template (via direct or EnemyTable lookup).
        foreach (var dungeon in assets.Extracted.Dungeons.Values)
        {
            if (dungeon.EnemyIds is null) continue;
            foreach (var enemyId in dungeon.EnemyIds)
            {
                if (string.IsNullOrWhiteSpace(enemyId)) continue;
                Assert.True(
                    assets.TryResolveEnemyAttributeTemplate(enemyId, out var tpl) && tpl is not null,
                    $"Expected attribute template resolution for dungeon '{dungeon.DungeonId}' enemy '{enemyId}'.");
            }
        }
    }

    [Fact]
    public async Task BossRush_RodinSpawnsExactlyOneBoss_ScalesByDifficulty_AndHandlesZeroScriptFallbacks()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("boss_spawn");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateServerOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync("bossspawn01");

            // 1. Enter dung01_bossrush01_01 (Rodin Lv40) -> MUST spawn exactly 1 eny_0051_rodin (NOT 4 duplicates!)
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
            var enter40 = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var scene40 = enter40.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(210, scene40.SceneNumId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = scene40.SceneNumId });
            var load40 = await DrainWithPingBarrierAsync(client);

            var self40 = load40.OfType<SC_SELF_SCENE_INFO>().Single();
            Assert.Equal(SC_SELF_SCENE_INFO.SceneImplOneofCase.Dungeon, self40.SceneImplCase);
            Assert.Equal("dung01_bossrush01_01", self40.Dungeon.DungeonId);

            var monsters40 = load40
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.MonsterList)
                .ToList();
            var rodin40 = Assert.Single(monsters40);
            // Must carry Endfield's dynamic entity ID flag (bit 62/63, > 10^13) with 0 script/slot IDs so
            // Unity's BaseEntityData.SetupInLevelDataIfNeeded skips static LevelData lookup cleanly.
            Assert.True((rodin40.CommonInfo.Id & 0xC000_0000_0000_0000UL) != 0,
                $"Expected dynamic entity ID mask on Rodin, got 0x{rodin40.CommonInfo.Id:X16}");
            Assert.True(rodin40.CommonInfo.Id > 10_000_000_000_000UL);
            Assert.Equal(0UL, rodin40.CommonInfo.BelongLevelScriptId);
            Assert.Equal(0u, rodin40.CommonInfo.BelongScriptSlotId);
            Assert.Equal("eny_0051_rodin", rodin40.CommonInfo.Templateid);
            Assert.Equal(40, rodin40.Level);
            Assert.Equal(210, rodin40.CommonInfo.SceneNumId);
            Assert.Equal(-854.51f, rodin40.CommonInfo.Position.X, 2);
            Assert.Equal(142.931f, rodin40.CommonInfo.Position.Y, 2);
            Assert.Equal(185.38f, rodin40.CommonInfo.Position.Z, 2);
            Assert.True(rodin40.CommonInfo.Hp > 100_000.0, $"Expected Lv40 Rodin HP > 100k, got {rodin40.CommonInfo.Hp}");
            Assert.NotEmpty(rodin40.Attrs);
            Assert.Contains(rodin40.Attrs, a => a.AttrType == EndfieldConstants.AttrMaxHp && a.Value > 100_000.0);

            // 2. Enter dung01_bossrush01_04 (Rodin Lv90) -> spawns exactly 1 Lv90 Rodin with much higher HP
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_04", TeamIndex = 0 });
            var enter90 = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var scene90 = enter90.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = scene90.SceneNumId });
            var load90 = await DrainWithPingBarrierAsync(client);

            var monsters90 = load90
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.MonsterList)
                .ToList();
            var rodin90 = Assert.Single(monsters90);
            Assert.Equal("eny_0051_rodin", rodin90.CommonInfo.Templateid);
            Assert.Equal(90, rodin90.Level);
            Assert.True(rodin90.CommonInfo.Hp > rodin40.CommonInfo.Hp * 5.0);
            Assert.NotEqual(rodin40.CommonInfo.Id, rodin90.CommonInfo.Id);

            // 3. Enter dung01_bossrush03_01 (白垩界卫, dung01_bdg003, level 175 — 0 script entries!)
            //    Must spawn exactly 1 Lv60 eny_0052_palesent (NOT 6 duplicate static bosses!) at valid arena coordinates ahead of PlayerInitPos.
            Assert.False(assets.ScriptEnemiesByLevelId.ContainsKey(175));
            var bdg003Cfg = assets.LevelsByNumId[175];

            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush03_01", TeamIndex = 0 });
            var enterPale = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var scenePale = enterPale.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(175, scenePale.SceneNumId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = scenePale.SceneNumId });
            var loadPale = await DrainWithPingBarrierAsync(client);

            var paleMonsters = loadPale
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.MonsterList)
                .ToList();
            var palesent = Assert.Single(paleMonsters);
            Assert.Equal("eny_0052_palesent", palesent.CommonInfo.Templateid);
            Assert.Equal(60, palesent.Level);
            Assert.True(palesent.CommonInfo.Hp > 500_000.0);

            // Confirm spawned position lies cleanly ahead of PlayerInitPos along PlayerInitRot.Y.
            var yawRad = bdg003Cfg.PlayerInitRot.Y * (MathF.PI / 180f);
            var fwdX = MathF.Sin(yawRad);
            var fwdZ = MathF.Cos(yawRad);
            var dx = palesent.CommonInfo.Position.X - bdg003Cfg.PlayerInitPos.X;
            var dz = palesent.CommonInfo.Position.Z - bdg003Cfg.PlayerInitPos.Z;
            var forwardProj = dx * fwdX + dz * fwdZ;
            Assert.True(forwardProj > 15f, $"Expected boss ahead of PlayerInitPos, got forwardProj={forwardProj}");

            // 4. Enter indie_hard001 (indie_hdg001, level 283 — 0 script AND 0 static entries!)
            //    Must trigger geometric fallback (~22m ahead of PlayerInitPos along PlayerInitRot.Y, facing back toward player).
            Assert.False(assets.ScriptEnemiesByLevelId.ContainsKey(283));
            Assert.False(assets.EnemiesByLevelId.ContainsKey(283));
            var hdg001Cfg = assets.LevelsByNumId[283];

            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "indie_hard001", TeamIndex = 0 });
            var enterHard = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var sceneHard = enterHard.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(283, sceneHard.SceneNumId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = sceneHard.SceneNumId });
            var loadHard = await DrainWithPingBarrierAsync(client);

            var hardMonsters = loadHard
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.MonsterList)
                .ToList();
            var hardBoss = Assert.Single(hardMonsters);
            Assert.Equal("eny_0023_aghornb_hdg001", hardBoss.CommonInfo.Templateid);
            Assert.Equal(60, hardBoss.Level);
            Assert.True(hardBoss.CommonInfo.Hp > 100_000.0);

            var hYawRad = hdg001Cfg.PlayerInitRot.Y * (MathF.PI / 180f);
            var expectedX = hdg001Cfg.PlayerInitPos.X + MathF.Sin(hYawRad) * 22f;
            var expectedZ = hdg001Cfg.PlayerInitPos.Z + MathF.Cos(hYawRad) * 22f;
            var expectedFacing = ((hdg001Cfg.PlayerInitRot.Y + 180f) % 360f + 360f) % 360f;
            Assert.Equal(expectedX, hardBoss.CommonInfo.Position.X, 2);
            Assert.Equal(hdg001Cfg.PlayerInitPos.Y, hardBoss.CommonInfo.Position.Y, 2);
            Assert.Equal(expectedZ, hardBoss.CommonInfo.Position.Z, 2);
            Assert.Equal(expectedFacing, hardBoss.CommonInfo.Rotation.Y, 2);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task BossKill_AutoCompletesWithIdempotentRewards_AndReentryRespawnsFreshBoss()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("boss_kill_complete");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateServerOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var battleHandlers = app.Services.GetRequiredService<BattleAndDungeonHandlers>();
            const string uid = "bosskill01";

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);

            // 1. Enter dung01_bossrush01_01 (Rodin Lv40) and load scene
            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
            var enterMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var enterScene = enterMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            var enterModRec = enterMsgs.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>().Single();
            Assert.Contains(enterModRec.GameRecords, r => r.GameId == "dung01_bossrush01_01" && r.LastEnterGameTs > 0);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var loadMsgs = await DrainWithPingBarrierAsync(client);
            var firstRodin = Assert.Single(loadMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));

            // 1b. Start challenge (CS_GAME_MECHANICS_REQ_START) -> MUST preserve SpawnedEnemies!
            await client.SendAsync(new CS_GAME_MECHANICS_REQ_START { GameId = "dung01_bossrush01_01" });
            var startResp = await client.ExpectAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_START>();
            Assert.Equal("dung01_bossrush01_01", startResp.GameId);

            // 2. Kill Rodin via CS_BATTLE_OP (BattleOpEntityDie)
            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = firstRodin.CommonInfo.Id,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 10,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = firstRodin.CommonInfo.Id,
                                SceneNumId = enterScene.SceneNumId
                            }
                        }
                    }
                }
            });
            var killMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);

            var leaveView = killMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().Single();
            Assert.Contains(leaveView.ObjList, o => o.ObjType == 3 && o.ObjId == firstRodin.CommonInfo.Id);

            var challengeComplete = killMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single();
            Assert.Equal("dung01_bossrush01_01", challengeComplete.GameId);
            Assert.True(challengeComplete.IsPass);
            Assert.True(challengeComplete.PassTime >= 1_000, $"Expected PassTime in ms (>=1000), got {challengeComplete.PassTime}");

            var rewardSync = killMsgs.OfType<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>().Single();
            Assert.Equal("dung01_bossrush01_01", rewardSync.GameId);
            Assert.True(rewardSync.IsPass);

            // First-pass reward toast must use RewardSourceType.DungeonFirstPass (66) and arrive before settlement trigger.
            var toastBegins = killMsgs.OfType<SC_REWARD_TOAST_BEGIN>().ToList();
            var toastEnds = killMsgs.OfType<SC_REWARD_TOAST_END>().ToList();
            Assert.NotEmpty(toastBegins);
            Assert.Contains(
                toastBegins,
                b => b.RewardSourceType == SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonFirstPass);
            Assert.NotEmpty(toastEnds);
            Assert.Contains(toastEnds, t => t.RewardVirtualList.Count > 0);
            Assert.True(killMsgs.IndexOf(toastEnds.Last()) < killMsgs.IndexOf(rewardSync));

            var modRec = killMsgs.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>().Single();
            Assert.True(killMsgs.IndexOf(modRec) < killMsgs.IndexOf(challengeComplete));
            var recProto = Assert.Single(modRec.GameRecords, r => r.GameId == "dung01_bossrush01_01");
            Assert.True(recProto.IsPass);
            Assert.True(recProto.IsChallenged);
            Assert.True(recProto.OnceRewardGot);
            Assert.True(recProto.BestPassTime >= 1_000);
            Assert.True(recProto.BestPassTs >= recProto.LastEnterGameTs);
            Assert.Contains(SceneScriptsAndDungeonExtrasHandlers.DungeonRewardTypeFirstPass, recProto.RewardedIdList);

            var savedAfterFirstKill = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(savedAfterFirstKill);
            Assert.Equal(1, savedAfterFirstKill!.Dungeon.Records["dung01_bossrush01_01"].ClearCount);
            var goldAfterFirstKill = savedAfterFirstKill.Wallet.GetValueOrDefault("item_gold");
            var diamondAfterFirstKill = savedAfterFirstKill.Wallet.GetValueOrDefault("item_diamond");

            // 3. Subsequent CS_GAME_MECHANICS_REQ_DO_COMPLETION and CS_GAME_MECHANICS_REQ_REWARD must be idempotent (NO double clear/rewards!)
            await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
            {
                GameId = "dung01_bossrush01_01",
                IsPass = true
            });
            var dupCompMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);
            Assert.DoesNotContain(dupCompMsgs, m => m is SC_REWARD_TOAST_BEGIN);

            await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
            {
                GameId = "dung01_bossrush01_01",
                RewardMultiplier = 1
            });
            var dupRewMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>(client);
            Assert.DoesNotContain(dupRewMsgs, m => m is SC_REWARD_TOAST_BEGIN);

            var savedAfterDup = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(1, savedAfterDup!.Dungeon.Records["dung01_bossrush01_01"].ClearCount);
            Assert.Equal(goldAfterFirstKill, savedAfterDup.Wallet.GetValueOrDefault("item_gold"));
            Assert.Equal(diamondAfterFirstKill, savedAfterDup.Wallet.GetValueOrDefault("item_diamond"));

            // 4. Leave dungeon, then RE-ENTER the same dungeon -> MUST spawn a fresh alive Rodin!
            await client.SendAsync(new CS_LEAVE_DUNGEON
            {
                DungeonId = "dung01_bossrush01_01",
                LeaveType = DUNGEON_LEAVE_TYPE.Default
            });
            await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

            await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
            var reenterMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var reenterScene = reenterMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = reenterScene.SceneNumId });
            var reloadMsgs = await DrainWithPingBarrierAsync(client);
            var secondRodin = Assert.Single(reloadMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));
            Assert.Equal("eny_0051_rodin", secondRodin.CommonInfo.Templateid);
            Assert.Equal(40, secondRodin.Level);
            Assert.NotEqual(firstRodin.CommonInfo.Id, secondRodin.CommonInfo.Id);

            // 5. Kill the respawned Boss via Trainer KillNearbyEnemiesAsync -> MUST auto-complete and NOT re-grant FirstPass reward!
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var (killedCount, killedIds, _, _) = await battleHandlers.KillNearbyEnemiesAsync(
                liveCtx!, radius: 0f, maxCount: 50, grantDrops: false, CancellationToken.None);
            Assert.Equal(1, killedCount);
            Assert.Equal([secondRodin.CommonInfo.Id], killedIds);

            var trainerKillMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Contains(
                trainerKillMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().SelectMany(v => v.ObjList),
                o => o.ObjType == 3 && o.ObjId == secondRodin.CommonInfo.Id);
            Assert.Contains(
                trainerKillMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(),
                c => c.GameId == "dung01_bossrush01_01" && c.IsPass);
            Assert.DoesNotContain(trainerKillMsgs, m => m is SC_REWARD_TOAST_BEGIN);

            var savedAfterSecondKill = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(2, savedAfterSecondKill!.Dungeon.Records["dung01_bossrush01_01"].ClearCount);

            // 6. Restart dungeon (CS_RESTART_DUNGEON) -> MUST respawn a fresh alive Boss!
            await client.SendAsync(new CS_RESTART_DUNGEON
            {
                DungeonId = "dung01_bossrush01_01",
                CompletionStatus = DUNGEON_COMPLETION_STATUS.DcStatusAfterReward
            });
            var restartMsgs = await DrainWithPingBarrierAsync(client);
            var restartedRodin = Assert.Single(restartMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));
            Assert.Equal("eny_0051_rodin", restartedRodin.CommonInfo.Templateid);
            Assert.Equal(40, restartedRodin.Level);
            Assert.NotEqual(secondRodin.CommonInfo.Id, restartedRodin.CommonInfo.Id);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task TeleportOutOfActiveDungeon_ClearsDungeonStateAndSendsEmptySceneImpl()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("boss_tp_exit");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateServerOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var activeDungeons = app.Services.GetRequiredService<ActiveDungeonRegistry>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            const string uid = "bosstpexit01";

            var overworldTp = assets.TeleportValidations.Values
                .First(tp => string.Equals(tp.SceneId, "map01_lv002", StringComparison.Ordinal));
            var overworldLevelNum = assets.LevelsByStrId["map01_lv002"].IdNum;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // Enter boss dungeon first
                await client.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
                var enterMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
                var dungeonScene = enterMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                Assert.Equal(210, dungeonScene.SceneNumId);

                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = dungeonScene.SceneNumId });
                var dungeonLoad = await DrainWithPingBarrierAsync(client);
                var dungeonSelf = dungeonLoad.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal(SC_SELF_SCENE_INFO.SceneImplOneofCase.Dungeon, dungeonSelf.SceneImplCase);
                Assert.Equal("dung01_bossrush01_01", dungeonSelf.Dungeon.DungeonId);
                Assert.True(activeDungeons.TryGet(uid, out _));

                // Teleport directly out to overworld map01_lv002 via CS_SCENE_TELEPORT (without clicking Leave Dungeon!)
                await client.SendAsync(new CS_SCENE_TELEPORT
                {
                    TpPosId = overworldTp.Id,
                    SceneNumId = overworldLevelNum
                });
                var tpMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

                var leaveInst = tpMsgs.OfType<SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST>().Single();
                Assert.Equal("dung01_bossrush01_01", leaveInst.GameId);

                var overworldNotify = tpMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                Assert.Equal(overworldLevelNum, overworldNotify.SceneNumId);

                // Load overworld scene -> SC_SELF_SCENE_INFO MUST have Empty (NOT Dungeon) so no stuck 撤离 button!
                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = overworldLevelNum });
                var overworldLoad = await DrainWithPingBarrierAsync(client);
                var overworldSelf = overworldLoad.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal(SC_SELF_SCENE_INFO.SceneImplOneofCase.Empty, overworldSelf.SceneImplCase);
                Assert.Null(overworldSelf.Dungeon);

                Assert.False(activeDungeons.TryGet(uid, out _));

                var saved = await store.LoadIfExistsAsync(uid, assets);
                Assert.NotNull(saved);
                Assert.Equal("", saved!.Dungeon.ActiveDungeonId);
                Assert.Equal(overworldLevelNum, saved.Scene.LevelId);
            }

            // Reconnect and confirm Empty scene_impl persists cleanly.
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var enterNotify = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                Assert.Equal(overworldLevelNum, enterNotify.SceneNumId);

                await reconnect.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = overworldLevelNum });
                var reconnectLoad = await DrainWithPingBarrierAsync(reconnect);
                var reconnectSelf = reconnectLoad.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal(SC_SELF_SCENE_INFO.SceneImplOneofCase.Empty, reconnectSelf.SceneImplCase);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task DungeonEntranceTouch_SendsBitsetAdd27_AndLoginMigratesTouchedBitsetAndLegacyPassTimeAsync()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("ef_dung_touch");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateServerOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            const string uid = "dungtouch01";
            const string seriesId = "dung01_group_bossrush01";
            var expectedBit = -1;
            Assert.True(
                assets.StrIdNumCategories.TryGetValue("dungeon_series_id", out var seriesMap) &&
                seriesMap.TryGetValue(seriesId, out expectedBit) &&
                expectedBit >= 0,
                $"Expected '{seriesId}' in StrIdNumCategories[\"dungeon_series_id\"].");

            // 1. Live CS_DUNGEON_TOUCH_ENTRANCE must persist Bitset[27] and reply with SC_BITSET_ADD(27, [expectedBit]).
            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                await client.SendAsync(new CS_DUNGEON_TOUCH_ENTRANCE { DungeonSeriesId = seriesId });
                var bitsetAdd = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(SceneScriptsAndDungeonExtrasHandlers.BitsetDungeonEntranceTouched, bitsetAdd.Type);
                Assert.Contains((uint)expectedBit, bitsetAdd.Value);

                // Re-sending CS_DUNGEON_TOUCH_ENTRANCE must still reply with SC_BITSET_ADD so client UI always opens.
                await client.SendAsync(new CS_DUNGEON_TOUCH_ENTRANCE { DungeonSeriesId = seriesId });
                var bitsetAddRepeat = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(SceneScriptsAndDungeonExtrasHandlers.BitsetDungeonEntranceTouched, bitsetAddRepeat.Type);
                Assert.Contains((uint)expectedBit, bitsetAddRepeat.Value);
            }

            var saved = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(saved);
            Assert.Contains(seriesId, saved!.WorldPois.TouchedDungeonEntrances);
            Assert.True(saved.Bitset.TryGetValue(SceneScriptsAndDungeonExtrasHandlers.BitsetDungeonEntranceTouched, out var savedBits));
            Assert.Contains(expectedBit, savedBits!);

            // 2. Simulate a legacy save with TouchedDungeonEntrances set, Bitset[27] missing, and legacy second-based BestPassTime = 165.
            saved.Bitset.Remove(SceneScriptsAndDungeonExtrasHandlers.BitsetDungeonEntranceTouched);
            saved.Dungeon.Records["dung01_bossrush01_02"] = new DungeonClearRecord
            {
                DungeonId = "dung01_bossrush01_02",
                IsPass = true,
                OnceRewardGot = true,
                ClearCount = 1,
                BestPassTime = 165,
                BestPassTs = 0,
                LastEnterTs = 1798646458L,
                RewardedIds = []
            };
            await store.SaveAsync(saved);

            // Reconnect: EnsureSchemaDefaults must auto-migrate Bitset[27], BestPassTime (165 -> 165_000), BestPassTs, and RewardedIds ([3]).
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);

                var allBitset = sync.OfType<SC_SYNC_ALL_BITSET>().Single();
                var touchedData = Assert.Single(
                    allBitset.Bitset,
                    b => b.Type == SceneScriptsAndDungeonExtrasHandlers.BitsetDungeonEntranceTouched);
                var wordIndex = expectedBit >> 6;
                var bitMask = 1UL << (expectedBit & 63);
                Assert.True(wordIndex < touchedData.Value.Count);
                Assert.NotEqual(0UL, touchedData.Value[wordIndex] & bitMask);

                var gmSync = sync.OfType<SC_GAME_MECHANICS_SYNC>().Single();
                var migratedRec = Assert.Single(gmSync.GameRecords, r => r.GameId == "dung01_bossrush01_02");
                Assert.Equal(165_000, migratedRec.BestPassTime);
                Assert.Equal(1798646458L, migratedRec.BestPassTs);
                Assert.Contains(SceneScriptsAndDungeonExtrasHandlers.DungeonRewardTypeFirstPass, migratedRec.RewardedIdList);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    private static ServerOptions CreateServerOptions(int confPort, int gamePort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = false
    };

    private static void CleanupDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<TTerminal>(
        HeadlessClient client,
        Func<TTerminal, bool>? predicate = null,
        TimeSpan? timeout = null)
        where TTerminal : class, IMessage
    {
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));

        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;

            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(TTerminal).Name}.");

            var msg = item.Value.Message;
            collected.Add(msg);
            if (msg is TTerminal terminal && (predicate is null || predicate(terminal)))
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(TTerminal).Name}.");
    }

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(
        HeadlessClient client,
        TimeSpan? timeout = null)
    {
        var pingTs = Interlocked.Increment(ref _pingCounter);
        await client.SendAsync(new CS_PING { ClientTs = pingTs });
        return await CollectUntilAsync<SC_PING>(client, p => p.ClientTs == pingTs, timeout);
    }
}
