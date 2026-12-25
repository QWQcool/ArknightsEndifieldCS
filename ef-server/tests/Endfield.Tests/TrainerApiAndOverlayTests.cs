using System.Net;
using System.Text;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Options;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class TrainerApiAndOverlayTests
{
    private static ulong _pingCounter = 120_000;

    [Fact]
    public async Task TrainerState_CombatHooks_GodModeOneHitKillDmgMultCritUltStamina_WorkLiveAndIsolatePort()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("trainer_combat");
        const string uid = "trn01";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AdminAddr = $"127.0.0.1:{adminPort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            using var confHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{confPort}") };
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            // Port isolation: trainer endpoints must NOT be exposed on the conf port.
            var confResp = await confHttp.GetAsync("/api/admin/trainer/state");
            Assert.Equal(HttpStatusCode.NotFound, confResp.StatusCode);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterScene = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            var advSync = initialSync.OfType<SC_ADVENTURE_SYNC_ALL>().Single();
            var walletSync = initialSync.OfType<SC_SYNC_WALLET>().Single();

            var worldLv = Math.Max(1, advSync.WorldLevel);
            var initialGold = walletSync.MoneyList.Single(m => m.Id == "item_gold").Amount;

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var sceneLoadMsgs = await DrainWithPingBarrierAsync(client);

            var baseSelfScene = sceneLoadMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
            var leaderId = baseSelfScene.TeamInfo.CurLeaderId;
            var baseLeader = baseSelfScene.Detail.CharList.Single(c => c.CommonInfo.Id == leaderId);
            var baseMaxHp = baseLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrMaxHp).Value;
            var baseAtk = baseLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrAtk).Value;
            Assert.True(baseMaxHp > 0.0, $"Expected positive baseline MaxHp, got {baseMaxHp}.");
            Assert.True(baseAtk > 0.0, $"Expected positive baseline Atk, got {baseAtk}.");

            // GET /api/admin/trainer/state without uid auto-selects the online player.
            var getResp = await adminHttp.GetAsync("/api/admin/trainer/state");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            using (var doc = JsonDocument.Parse(await getResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.True(root.GetProperty("online").GetBoolean());
                Assert.Equal(uid, root.GetProperty("uid").GetString());
                var onlineUids = root.GetProperty("onlineUids").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains(uid, onlineUids);

                var player = root.GetProperty("player");
                Assert.True(player.GetProperty("team").GetArrayLength() > 0);
            }

            // Enable combat hooks live via POST /api/admin/trainer/state.
            var enableResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/state", new
            {
                godMode = true,
                damageMultiplier = 10.0,
                critRate100 = true,
                infiniteUltimateSp = true,
                infiniteStamina = true,
                oneHitKill = true,
                dropMultiplier = 5,
                autoLootDrops = true
            });
            Assert.Equal(HttpStatusCode.OK, enableResp.StatusCode);
            using (var doc = JsonDocument.Parse(await enableResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(uid, root.GetProperty("uid").GetString());
                Assert.True(root.GetProperty("online").GetBoolean());
                Assert.True(root.GetProperty("syncedLive").GetBoolean());

                var trainer = root.GetProperty("trainer");
                Assert.True(trainer.GetProperty("godMode").GetBoolean());
                Assert.True(trainer.GetProperty("oneHitKill").GetBoolean());
                AssertApproxEqual(10.0, trainer.GetProperty("damageMultiplier").GetDouble());
                Assert.True(trainer.GetProperty("critRate100").GetBoolean());
                Assert.True(trainer.GetProperty("infiniteUltimateSp").GetBoolean());
                Assert.True(trainer.GetProperty("infiniteStamina").GetBoolean());
                Assert.Equal(5, trainer.GetProperty("dropMultiplier").GetInt32());
                Assert.True(trainer.GetProperty("autoLootDrops").GetBoolean());
            }

            var enableMsgs = await DrainWithPingBarrierAsync(client);
            var enableSelfScene = enableMsgs.OfType<SC_SELF_SCENE_INFO>().Last();
            var buffedLeader = enableSelfScene.Detail.CharList.Single(c => c.CommonInfo.Id == leaderId);

            var buffedAtk = buffedLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrAtk).Value;
            var buffedDef = buffedLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrDef).Value;
            var buffedCrit = buffedLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrCriticalRate).Value;
            var buffedUspGain = buffedLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrUltimateSpGainScalar).Value;

            Assert.True(buffedAtk >= baseAtk * 1000.0, $"Expected OneHitKill ATK >= {baseAtk * 1000.0:G}, got {buffedAtk:G}.");
            Assert.True(buffedDef >= 1_000_000.0, $"Expected GodMode DEF >= 1,000,000, got {buffedDef:G}.");
            AssertApproxEqual(1.0, buffedCrit);
            AssertApproxEqual(50.0, buffedUspGain);

            var ohkMonsters = enableMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .Where(v => v.Detail is not null)
                .SelectMany(v => v.Detail.MonsterList)
                .ToList();
            Assert.NotEmpty(ohkMonsters);
            Assert.Contains(ohkMonsters, m => m.Attrs.Any(a => a.AttrType == EndfieldConstants.AttrMaxHp));
            Assert.All(ohkMonsters, m =>
            {
                Assert.Equal(1.0, m.CommonInfo.Hp, 3);
                foreach (var maxHpAttr in m.Attrs.Where(a => a.AttrType == EndfieldConstants.AttrMaxHp))
                    Assert.Equal(1.0, maxHpAttr.Value, 3);
            });

            // GodMode blocks lethal BattleOpEntityDie targeting the leader.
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
                            SeqId = 1,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = leaderId,
                                SceneNumId = enterScene.SceneNumId
                            }
                        }
                    }
                }
            });
            var godDieMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client, s => s.LastMaxSeqId == 1);
            var godStatus = godDieMsgs.OfType<SC_CHAR_SYNC_STATUS>().Single(s => s.Objid == leaderId);
            Assert.False(godStatus.IsDead);
            Assert.NotNull(godStatus.BattleInfo);
            Assert.True(godStatus.BattleInfo.Hp > 0.0, $"Expected GodMode leader HP > 0, got {godStatus.BattleInfo.Hp}.");

            // OneHitKill + AutoLootDrops + DropMultiplier(5) on TriggerActionOpData (DamageAction, Value=1.0).
            var spawnedEnemyIds = ohkMonsters.Select(m => m.CommonInfo.Id).ToHashSet();
            var enemyId = assets.EnemiesByLevelId[enterScene.SceneNumId]
                .First(e => spawnedEnemyIds.Contains(e.EntityId))
                .EntityId;

            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = leaderId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpTriggerAction,
                            SeqId = 2,
                            TriggerActionOpData = new BATTLE_TRIGGER_ACTION_OP_DATA
                            {
                                OwnerId = leaderId,
                                Action = new BATTLE_ACTION_INST
                                {
                                    DamageAction = new BATTLE_DAMAGE_ACTION_RUNTIME
                                    {
                                        AttackerId = leaderId,
                                        Details =
                                        {
                                            new BATTLE_DAMAGE_DETAIL
                                            {
                                                TargetId = enemyId,
                                                Value = 1.0
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            });
            var ohkKillMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client, s => s.LastMaxSeqId == 2);

            var leaveViews = ohkKillMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().ToList();
            Assert.Contains(leaveViews.SelectMany(v => v.ObjList), o => o.ObjType == 3 && o.ObjId == enemyId);
            Assert.Empty(ohkKillMsgs.OfType<SC_SCENE_DROP_CREATE>());

            var goldSyncs = ohkKillMsgs
                .OfType<SC_WALLET_SYNC_MONEY>()
                .Where(m => m.Id == "item_gold")
                .ToList();
            var expectedKillGold = 50L * worldLv * 5L;
            var expectedAutoLootGold = 100L * worldLv * 5L;
            Assert.True(goldSyncs.Count >= 2, $"Expected kill gold + auto-loot drop gold syncs, got {goldSyncs.Count}.");
            Assert.Equal(expectedKillGold, goldSyncs[0].OpAmount);
            Assert.Equal(expectedAutoLootGold, goldSyncs[1].OpAmount);
            Assert.Equal(expectedKillGold + expectedAutoLootGold, goldSyncs.Sum(g => g.OpAmount));
            Assert.Equal(initialGold + expectedKillGold + expectedAutoLootGold, goldSyncs.Last().Amount);

            // Empty body and empty JSON object must both return 200 OK.
            var fullUltResp = await adminHttp.PostAsync("/api/admin/trainer/full-ultimate", content: null);
            Assert.Equal(HttpStatusCode.OK, fullUltResp.StatusCode);
            using (var doc = JsonDocument.Parse(await fullUltResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(uid, doc.RootElement.GetProperty("uid").GetString());
                Assert.True(doc.RootElement.GetProperty("refilledCount").GetInt32() > 0);
            }

            using var emptyJson = new StringContent("{}", Encoding.UTF8, "application/json");
            var healAllResp = await adminHttp.PostAsync("/api/admin/trainer/heal-all", emptyJson);
            Assert.Equal(HttpStatusCode.OK, healAllResp.StatusCode);
            using (var doc = JsonDocument.Parse(await healAllResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(uid, doc.RootElement.GetProperty("uid").GetString());
                Assert.True(doc.RootElement.GetProperty("healedCount").GetInt32() > 0);
            }
            await DrainWithPingBarrierAsync(client);

            // Reset trainer flags back to defaults and confirm live attrs/monsters restore.
            var resetResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/state", new
            {
                godMode = false,
                oneHitKill = false,
                damageMultiplier = 1.0,
                critRate100 = false,
                infiniteUltimateSp = false,
                infiniteStamina = false,
                dropMultiplier = 1,
                autoLootDrops = false
            });
            Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
            using (var doc = JsonDocument.Parse(await resetResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.True(root.GetProperty("syncedLive").GetBoolean());

                var trainer = root.GetProperty("trainer");
                Assert.False(trainer.GetProperty("godMode").GetBoolean());
                Assert.False(trainer.GetProperty("oneHitKill").GetBoolean());
                AssertApproxEqual(1.0, trainer.GetProperty("damageMultiplier").GetDouble());
                Assert.False(trainer.GetProperty("critRate100").GetBoolean());
                Assert.False(trainer.GetProperty("infiniteUltimateSp").GetBoolean());
                Assert.False(trainer.GetProperty("infiniteStamina").GetBoolean());
                Assert.Equal(1, trainer.GetProperty("dropMultiplier").GetInt32());
                Assert.False(trainer.GetProperty("autoLootDrops").GetBoolean());
            }

            var resetMsgs = await DrainWithPingBarrierAsync(client);
            var resetSelfScene = resetMsgs.OfType<SC_SELF_SCENE_INFO>().Last();
            var resetLeader = resetSelfScene.Detail.CharList.Single(c => c.CommonInfo.Id == leaderId);
            AssertApproxEqual(baseAtk, resetLeader.Attrs.Single(a => a.AttrType == EndfieldConstants.AttrAtk).Value);
            var resetDefAttr = resetLeader.Attrs.FirstOrDefault(a => a.AttrType == EndfieldConstants.AttrDef);
            if (resetDefAttr is not null)
                Assert.True(resetDefAttr.Value < 1_000_000.0, $"Expected reset DEF < 1,000,000, got {resetDefAttr.Value:G}.");

            var resetMonsters = resetMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .Where(v => v.Detail is not null)
                .SelectMany(v => v.Detail.MonsterList)
                .ToList();
            Assert.NotEmpty(resetMonsters);
            Assert.Contains(resetMonsters, m => m.CommonInfo.Hp > 1.0);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task TrainerEspEntities_Teleports_AndKillNearby_ReturnReal172DataAndUpdateLive()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("trainer_esp_tp");
        const string uid = "trn02";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AdminAddr = $"127.0.0.1:{adminPort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var initialEnter = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = initialEnter.SceneNumId });
            await DrainWithPingBarrierAsync(client);

            // Default map01_lv001 (101) has chests, campfires, and enemies in 1.7.2 assets.
            var espResp = await adminHttp.GetAsync($"/api/admin/trainer/esp-entities?uid={uid}&categories=all&detail=nodes&limit=1500");
            Assert.Equal(HttpStatusCode.OK, espResp.StatusCode);
            using (var doc = JsonDocument.Parse(await espResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(uid, root.GetProperty("uid").GetString());
                Assert.True(root.GetProperty("online").GetBoolean());

                var entities = root.GetProperty("entities").EnumerateArray().ToList();
                Assert.NotEmpty(entities);

                var counts = root.GetProperty("countsByCategory");
                Assert.True(counts.TryGetProperty("chest", out var chestCount) && chestCount.GetInt32() > 0);
                Assert.True(counts.TryGetProperty("teleport", out var tpCount) && tpCount.GetInt32() > 0);
                Assert.True(counts.TryGetProperty("enemy", out var enemyCount) && enemyCount.GetInt32() > 0);

                var campfires = entities
                    .Where(e => string.Equals(e.GetProperty("category").GetString(), "teleport", StringComparison.Ordinal) &&
                                string.Equals(e.GetProperty("templateId").GetString(), "mark_sp_campfire", StringComparison.Ordinal))
                    .ToList();
                Assert.NotEmpty(campfires);
                Assert.All(campfires, cf =>
                {
                    var tpPosId = cf.GetProperty("tpPosId").GetString();
                    Assert.False(string.IsNullOrEmpty(tpPosId), $"Expected non-empty tpPosId for campfire {cf}.");
                    Assert.StartsWith("TpForMap_ent_", tpPosId, StringComparison.Ordinal);
                });
            }

            // GET /api/admin/trainer/teleports returns >= 100 real 1.7.2 teleporters.
            string targetTpPosId;
            int targetSceneNumId;
            var tpListResp = await adminHttp.GetAsync($"/api/admin/trainer/teleports?uid={uid}");
            Assert.Equal(HttpStatusCode.OK, tpListResp.StatusCode);
            using (var doc = JsonDocument.Parse(await tpListResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());

                var teleports = root.GetProperty("teleports").EnumerateArray().ToList();
                Assert.True(teleports.Count >= 100, $"Expected >= 100 teleports, got {teleports.Count}.");

                // Choose a map02_lv002 teleporter with real enemies within the default 50m radius
                // so kill-nearby with radius: 0 (defaulting to 50m) deterministically hits live enemies.
                var bestTp = teleports
                    .Select(tp =>
                    {
                        var sceneId = tp.GetProperty("sceneId").GetString() ?? "";
                        var sceneNumId = tp.GetProperty("sceneNumId").GetInt32();
                        var tx = tp.GetProperty("x").GetSingle();
                        var ty = tp.GetProperty("y").GetSingle();
                        var tz = tp.GetProperty("z").GetSingle();
                        var nearbyCount = 0;
                        if (sceneNumId != initialEnter.SceneNumId &&
                            assets.EnemiesByLevelId.TryGetValue(sceneNumId, out var sceneEnemies))
                        {
                            nearbyCount = sceneEnemies.Count(e =>
                            {
                                var dx = e.Info.Position.X - tx;
                                var dy = e.Info.Position.Y - ty;
                                var dz = e.Info.Position.Z - tz;
                                return dx * dx + dy * dy + dz * dz <= 50f * 50f;
                            });
                        }

                        var isLv002 = string.Equals(sceneId, "map02_lv002", StringComparison.Ordinal);
                        return (TpPosId: tp.GetProperty("tpPosId").GetString() ?? "", SceneNumId: sceneNumId, IsLv002: isLv002, NearbyCount: nearbyCount);
                    })
                    .OrderByDescending(x => x.IsLv002 ? 1 : 0)
                    .ThenByDescending(x => x.NearbyCount)
                    .First();

                Assert.False(string.IsNullOrEmpty(bestTp.TpPosId));
                Assert.True(bestTp.NearbyCount >= 5, $"Expected a cross-scene teleporter with >= 5 enemies within 50m, found {bestTp.NearbyCount}.");
                targetTpPosId = bestTp.TpPosId;
                targetSceneNumId = bestTp.SceneNumId;
            }

            // POST /api/admin/trainer/teleport triggers live SC_ENTER_SCENE_NOTIFY to the new scene.
            var tpResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/teleport", new
            {
                uid,
                tpPosId = targetTpPosId
            });
            Assert.Equal(HttpStatusCode.OK, tpResp.StatusCode);
            using (var doc = JsonDocument.Parse(await tpResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            }

            var tpMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var newEnter = tpMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(targetSceneNumId, newEnter.SceneNumId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = targetSceneNumId });
            await DrainWithPingBarrierAsync(client);

            // Kill nearby enemies (radius: 0 defaults to 50m) and verify live leave-view + ESP removal.
            var killResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/kill-nearby", new
            {
                uid,
                radius = 0,
                maxCount = 5,
                grantDrops = true
            });
            Assert.Equal(HttpStatusCode.OK, killResp.StatusCode);
            List<ulong> killedIds;
            using (var doc = JsonDocument.Parse(await killResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(uid, root.GetProperty("uid").GetString());
                var killedCount = root.GetProperty("killedCount").GetInt32();
                Assert.True(killedCount > 0, $"Expected killedCount > 0, got {killedCount}.");
                Assert.True(killedCount <= 5);
                killedIds = root.GetProperty("killedIds").EnumerateArray().Select(e => e.GetUInt64()).ToList();
                Assert.Equal(killedCount, killedIds.Count);
                Assert.True(root.GetProperty("goldGranted").GetInt64() > 0L);
                Assert.True(root.GetProperty("advExpGranted").GetInt64() > 0L);
            }

            var killMsgs = await DrainWithPingBarrierAsync(client);
            var leftMonsterIds = killMsgs
                .OfType<SC_OBJECT_LEAVE_VIEW>()
                .SelectMany(v => v.ObjList)
                .Where(o => o.ObjType == 3)
                .Select(o => o.ObjId)
                .ToHashSet();
            Assert.NotEmpty(leftMonsterIds);
            Assert.All(killedIds, id => Assert.Contains(id, leftMonsterIds));

            var postEspResp = await adminHttp.GetAsync($"/api/admin/trainer/esp-entities?uid={uid}&categories=enemy&limit=1500");
            Assert.Equal(HttpStatusCode.OK, postEspResp.StatusCode);
            using (var doc = JsonDocument.Parse(await postEspResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                var remainingEnemyIds = new HashSet<ulong>();
                foreach (var entity in root.GetProperty("entities").EnumerateArray())
                {
                    if (entity.TryGetProperty("entityId", out var eidProp) && eidProp.ValueKind == JsonValueKind.Number)
                        remainingEnemyIds.Add(eidProp.GetUInt64());
                }

                Assert.All(killedIds, id => Assert.DoesNotContain(id, remainingEnemyIds));
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task TrainerSkipMission_QuestMissionAndAllActive_AdvanceAndCompleteCleanly()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("trainer_skip_mission");
        const string uid = "trn03";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AdminAddr = $"127.0.0.1:{adminPort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

            var initialMissions = initialSync.OfType<SC_SYNC_ALL_MISSION>().Single();
            Assert.True(initialMissions.Missions.TryGetValue("sm2l2m3", out var sm2) && sm2.MissionState == 2);
            Assert.True(initialMissions.Missions.TryGetValue("gm02m11", out var gm02) && gm02.MissionState == 2);

            // 1. mode: "mission" on sm2l2m3
            var missionResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/skip-mission", new
            {
                uid,
                missionId = "sm2l2m3",
                mode = "mission"
            });
            Assert.Equal(HttpStatusCode.OK, missionResp.StatusCode);
            using (var doc = JsonDocument.Parse(await missionResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(uid, root.GetProperty("uid").GetString());
                Assert.Equal("mission", root.GetProperty("mode").GetString());
                var completedMissions = root.GetProperty("completedMissions").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("sm2l2m3", completedMissions);
            }

            var missionMsgs = await DrainWithPingBarrierAsync(client);
            var stateUpdates = missionMsgs
                .OfType<SC_MISSION_STATE_UPDATE>()
                .Where(u => u.MissionId == "sm2l2m3")
                .ToList();
            Assert.NotEmpty(stateUpdates);
            Assert.Equal(3, stateUpdates.Last().MissionState);

            // 2. mode: "quest" on gm02m11
            var questResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/skip-mission", new
            {
                uid,
                missionId = "gm02m11",
                mode = "quest"
            });
            Assert.Equal(HttpStatusCode.OK, questResp.StatusCode);
            using (var doc = JsonDocument.Parse(await questResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal("quest", root.GetProperty("mode").GetString());
                Assert.True(root.GetProperty("completedQuests").GetArrayLength() > 0);
            }
            await DrainWithPingBarrierAsync(client);

            // 3. mode: "all_active" clears all remaining active missions
            var allResp = await PostJsonAsync(adminHttp, "/api/admin/trainer/skip-mission", new
            {
                uid,
                mode = "all_active"
            });
            Assert.Equal(HttpStatusCode.OK, allResp.StatusCode);
            using (var doc = JsonDocument.Parse(await allResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal("all_active", root.GetProperty("mode").GetString());
            }
            await DrainWithPingBarrierAsync(client);

            var stateResp = await adminHttp.GetAsync($"/api/admin/trainer/state?uid={uid}");
            Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
            using (var doc = JsonDocument.Parse(await stateResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(0, root.GetProperty("player").GetProperty("activeMissions").GetArrayLength());
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    private static Task<HttpResponseMessage> PostJsonAsync<T>(HttpClient http, string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return http.PostAsync(path, content);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<TFinal>(
        HeadlessClient client,
        Func<TFinal, bool>? predicate = null,
        TimeSpan? timeout = null)
        where TFinal : class, IMessage<TFinal>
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
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(TFinal).Name}.");

            var msg = item.Value.Message;
            collected.Add(msg);
            if (msg is TFinal finalMsg && (predicate is null || predicate(finalMsg)))
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(TFinal).Name}.");
    }

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(
        HeadlessClient client,
        TimeSpan? timeout = null)
    {
        var pingTs = Interlocked.Increment(ref _pingCounter);
        await client.SendAsync(new CS_PING { ClientTs = pingTs });
        return await CollectUntilAsync<SC_PING>(client, p => p.ClientTs == pingTs, timeout);
    }

    private static (int ConfPort, int GamePort, int AdminPort) ReserveThreeDistinctPorts()
    {
        var confPort = TestPaths.ReserveFreePort();
        int gamePort;
        do
        {
            gamePort = TestPaths.ReserveFreePort();
        }
        while (gamePort == confPort);

        int adminPort;
        do
        {
            adminPort = TestPaths.ReserveFreePort();
        }
        while (adminPort == confPort || adminPort == gamePort);

        return (confPort, gamePort, adminPort);
    }

    private static void AssertApproxEqual(double expected, double actual, double relativeTolerance = 1e-4)
    {
        var tol = Math.Max(0.01, Math.Abs(expected) * relativeTolerance);
        Assert.True(
            Math.Abs(expected - actual) <= tol,
            $"Expected ~{expected:G} (±{tol:G}), got {actual:G}.");
    }

    private static void DeleteTempDir(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
