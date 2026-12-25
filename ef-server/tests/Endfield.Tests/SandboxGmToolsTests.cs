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

public sealed class SandboxGmToolsTests
{
    private static ulong _pingCounter = 90_000;

    [Fact]
    public async Task SandboxCombatMultiplier_MonsterLevelOverride_Revive_ClearMonsters_AndDungeonClear_WorkLiveAndPersist()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("sandbox_gm_combat");
        const string uid = "sbgm01";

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
            var dungeonId = assets.Extracted.Dungeons.Keys.First();
            Assert.False(string.IsNullOrWhiteSpace(dungeonId));

            ulong leaderId;
            double baseMaxHp;
            double baseAtk;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
                var enterScene = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

                // Complete CS_SCENE_LOAD_FINISH and drain initial SC_SELF_SCENE_INFO + SC_OBJECT_ENTER_VIEW chunks
                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
                var sceneLoadMsgs = await DrainWithPingBarrierAsync(client);

                var baseSelfScene = sceneLoadMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrEnterScene, baseSelfScene.SelfInfoReason);
                leaderId = baseSelfScene.TeamInfo.CurLeaderId;

                var baseLeader = baseSelfScene.Detail.CharList.Single(c => c.CommonInfo.Id == leaderId);
                baseMaxHp = baseLeader.Attrs.Single(a => a.AttrType == 1).Value;
                baseAtk = baseLeader.Attrs.Single(a => a.AttrType == 2).Value;
                Assert.True(baseMaxHp > 0.0, $"Expected positive baseline MaxHp, got {baseMaxHp}.");
                Assert.True(baseAtk > 0.0, $"Expected positive baseline Atk, got {baseAtk}.");

                // 1. `sandbox mult 10` -> SC_SELF_SCENE_INFO with leader MaxHp & Atk scaled 10x + SC_GM_COMMAND success
                await client.SendAsync(new CS_GM_COMMAND { Command = "sandbox mult 10" });
                var multMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(multMsgs.OfType<SC_GM_COMMAND>().Single(), "sandbox mult 10");

                var multSelfScenes = multMsgs.OfType<SC_SELF_SCENE_INFO>().ToList();
                Assert.NotEmpty(multSelfScenes);
                var scaledLeader = multSelfScenes.Last().Detail.CharList.Single(c => c.CommonInfo.Id == leaderId);
                AssertApproxEqual(baseMaxHp * 10.0, scaledLeader.Attrs.Single(a => a.AttrType == 1).Value);
                AssertApproxEqual(baseAtk * 10.0, scaledLeader.Attrs.Single(a => a.AttrType == 2).Value);

                // 2. `sandbox monsterlv 5` -> SC_OBJECT_ENTER_VIEW spawns Lv 5 monsters
                await client.SendAsync(new CS_GM_COMMAND { Command = "sandbox monsterlv 5" });
                var monsterLvMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(monsterLvMsgs.OfType<SC_GM_COMMAND>().Single(), "sandbox monsterlv 5");

                var spawnedMonsters = monsterLvMsgs
                    .OfType<SC_OBJECT_ENTER_VIEW>()
                    .Where(v => v.Detail is not null)
                    .SelectMany(v => v.Detail.MonsterList)
                    .ToList();
                Assert.NotEmpty(spawnedMonsters);
                Assert.All(spawnedMonsters, m => Assert.Equal(5, m.Level));

                // 3. `battle revive` -> SC_CHAR_SYNC_STATUS (IsDead=false, Hp>0) & SC_SELF_SCENE_INFO (SlrReviveDead)
                await client.SendAsync(new CS_GM_COMMAND { Command = "battle revive" });
                var reviveMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(reviveMsgs.OfType<SC_GM_COMMAND>().Single(), "battle revive");

                var reviveStatuses = reviveMsgs.OfType<SC_CHAR_SYNC_STATUS>().ToList();
                Assert.NotEmpty(reviveStatuses);
                Assert.Contains(reviveStatuses, s => s.Objid == leaderId);
                Assert.All(reviveStatuses, s =>
                {
                    Assert.False(s.IsDead);
                    Assert.NotNull(s.BattleInfo);
                    Assert.True(s.BattleInfo.Hp > 0.0, $"Expected positive revived HP for char {s.Objid}.");
                });

                var reviveSelfScenes = reviveMsgs.OfType<SC_SELF_SCENE_INFO>().ToList();
                Assert.NotEmpty(reviveSelfScenes);
                var reviveSelfScene = reviveSelfScenes.Last();
                Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrReviveDead, reviveSelfScene.SelfInfoReason);
                Assert.All(reviveSelfScene.Detail.CharList, c => Assert.True(c.CommonInfo.Hp > 0.0));

                // 4. `battle clearmonsters 10` -> SC_OBJECT_LEAVE_VIEW (ObjType == 3) + SC_WALLET_SYNC_MONEY (item_gold > 0)
                await client.SendAsync(new CS_GM_COMMAND { Command = "battle clearmonsters 10" });
                var clearMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(clearMsgs.OfType<SC_GM_COMMAND>().Single(), "battle clearmonsters 10");

                var leaveViews = clearMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().ToList();
                Assert.NotEmpty(leaveViews);
                var leftObjects = leaveViews.SelectMany(v => v.ObjList).ToList();
                Assert.NotEmpty(leftObjects);
                Assert.All(leftObjects, o => Assert.Equal(3, o.ObjType));

                var goldSyncs = clearMsgs
                    .OfType<SC_WALLET_SYNC_MONEY>()
                    .Where(m => m.Id == "item_gold")
                    .ToList();
                Assert.NotEmpty(goldSyncs);
                Assert.Contains(goldSyncs, g => g.OpAmount > 0L);

                // 5. `dungeon clear <dungeonId>` -> SC_GAME_MECHANICS_SYNC with GameId == dungeonId && IsPass
                await client.SendAsync(new CS_GM_COMMAND { Command = $"dungeon clear {dungeonId}" });
                var dungeonMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(dungeonMsgs.OfType<SC_GM_COMMAND>().Single(), $"dungeon clear {dungeonId}");

                var mechanicsSyncs = dungeonMsgs.OfType<SC_GAME_MECHANICS_SYNC>().ToList();
                Assert.NotEmpty(mechanicsSyncs);
                Assert.Contains(mechanicsSyncs.Last().GameRecords, r => r.GameId == dungeonId && r.IsPass);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 901 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // 6. Reconnect fresh client and verify sandbox multiplier, monster level override, and dungeon clear persisted
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var resync = await reconnect.LoginAndCollectInitialSyncAsync(uid);

                var reMechanics = resync.OfType<SC_GAME_MECHANICS_SYNC>().Single();
                Assert.Contains(reMechanics.GameRecords, r => r.GameId == dungeonId && r.IsPass);

                var reEnterScene = resync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                await reconnect.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = reEnterScene.SceneNumId });
                var reSceneMsgs = await DrainWithPingBarrierAsync(reconnect);

                var reSelfScene = reSceneMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
                var reLeader = reSelfScene.Detail.CharList.Single(c => c.CommonInfo.Id == reSelfScene.TeamInfo.CurLeaderId);
                AssertApproxEqual(baseMaxHp * 10.0, reLeader.Attrs.Single(a => a.AttrType == 1).Value);
                AssertApproxEqual(baseAtk * 10.0, reLeader.Attrs.Single(a => a.AttrType == 2).Value);

                var reMonsters = reSceneMsgs
                    .OfType<SC_OBJECT_ENTER_VIEW>()
                    .Where(v => v.Detail is not null)
                    .SelectMany(v => v.Detail.MonsterList)
                    .ToList();
                Assert.NotEmpty(reMonsters);
                Assert.All(reMonsters, m => Assert.Equal(5, m.Level));
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task WorldExplorerApi_ArbitraryTeleport_AndBookmarksCrud_WorkOverHttpAndTcp()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("sandbox_world_explorer");
        const string uid = "sbworld01";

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
            await client.LoginAndCollectInitialSyncAsync(uid);

            // 1. World Explorer: doodads
            var doodadResp = await adminHttp.GetAsync("/api/admin/world/entities?type=doodad&limit=20");
            Assert.Equal(HttpStatusCode.OK, doodadResp.StatusCode);
            using (var doc = JsonDocument.Parse(await doodadResp.Content.ReadAsStringAsync()))
            {
                var doodads = doc.RootElement.GetProperty("doodads").EnumerateArray().ToList();
                Assert.NotEmpty(doodads);
                Assert.True(doodads.Count <= 20, $"Expected <= 20 doodads, got {doodads.Count}.");
                Assert.All(doodads, d => Assert.True(TryReadPositiveUInt64(d, "groupId", out _), $"Expected valid groupId in {d}."));

                var withPos = doodads
                    .Where(d => d.TryGetProperty("hasPos", out var hp) && hp.ValueKind == JsonValueKind.True)
                    .ToList();
                Assert.NotEmpty(withPos);
                Assert.All(withPos, d =>
                {
                    Assert.True(TryReadFiniteFloat(d, "x", out _), $"Expected finite x in {d}.");
                    Assert.True(TryReadFiniteFloat(d, "y", out _), $"Expected finite y in {d}.");
                    Assert.True(TryReadFiniteFloat(d, "z", out _), $"Expected finite z in {d}.");
                });
            }

            // 2. World Explorer: teleports filtered by map02_lv002
            var tpQueryResp = await adminHttp.GetAsync("/api/admin/world/entities?type=teleport&q=map02_lv002&limit=10");
            Assert.Equal(HttpStatusCode.OK, tpQueryResp.StatusCode);
            using (var doc = JsonDocument.Parse(await tpQueryResp.Content.ReadAsStringAsync()))
            {
                var teleports = doc.RootElement.GetProperty("teleports").EnumerateArray().ToList();
                Assert.NotEmpty(teleports);
                Assert.True(teleports.Count <= 10, $"Expected <= 10 teleports, got {teleports.Count}.");
            }

            // 3. World Explorer: dungeons
            var dungeonQueryResp = await adminHttp.GetAsync("/api/admin/world/entities?type=dungeon&limit=10");
            Assert.Equal(HttpStatusCode.OK, dungeonQueryResp.StatusCode);
            using (var doc = JsonDocument.Parse(await dungeonQueryResp.Content.ReadAsStringAsync()))
            {
                var dungeons = doc.RootElement.GetProperty("dungeons").EnumerateArray().ToList();
                Assert.NotEmpty(dungeons);
                Assert.True(dungeons.Count <= 10, $"Expected <= 10 dungeons, got {dungeons.Count}.");
            }

            // 4. Arbitrary cross-domain HTTP teleport to map02_lv002 (SceneNumId 228, domain_2)
            var tpResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/teleport", new
            {
                levelId = "map02_lv002",
                x = -1200.5f,
                y = 266.5f,
                z = 55.5f
            });
            Assert.Equal(HttpStatusCode.OK, tpResp.StatusCode);
            using (var doc = JsonDocument.Parse(await tpResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            }

            var tpMsgs = await DrainWithPingBarrierAsync(client);
            var modScopes = tpMsgs.OfType<SC_FACTORY_MODIFY_SCOPE>().ToList();
            Assert.NotEmpty(modScopes);
            Assert.Equal("domain_2", modScopes.Last().CurrentChapterId);

            var enterNotify = tpMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(228, enterNotify.SceneNumId);
            Assert.NotNull(enterNotify.Position);
            AssertApproxEqual(-1200.5, enterNotify.Position.X);
            AssertApproxEqual(266.5, enterNotify.Position.Y);
            AssertApproxEqual(55.5, enterNotify.Position.Z);

            // 5. Create bookmark capturing current position
            var createBmResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/bookmarks", new
            {
                name = "WulingCore"
            });
            Assert.Equal(HttpStatusCode.OK, createBmResp.StatusCode);
            using (var doc = JsonDocument.Parse(await createBmResp.Content.ReadAsStringAsync()))
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("ok", out var okEl))
                {
                    Assert.True(okEl.GetBoolean());
                }

                Assert.True(
                    TryFindBookmark(doc.RootElement, "WulingCore", out var createdBm),
                    $"Expected created bookmark 'WulingCore' in response: {doc.RootElement}");
                Assert.Equal(228, ReadInt32Property(createdBm, "levelId"));
                AssertApproxEqual(-1200.5, ReadDoubleProperty(createdBm, "x"));
            }

            // 6. List bookmarks via GET
            var listBmResp = await adminHttp.GetAsync($"/api/admin/players/{uid}/bookmarks");
            Assert.Equal(HttpStatusCode.OK, listBmResp.StatusCode);
            using (var doc = JsonDocument.Parse(await listBmResp.Content.ReadAsStringAsync()))
            {
                Assert.True(
                    TryFindBookmark(doc.RootElement, "WulingCore", out var listedBm),
                    $"Expected bookmark 'WulingCore' in GET /bookmarks response: {doc.RootElement}");
                Assert.Equal(228, ReadInt32Property(listedBm, "levelId"));
                AssertApproxEqual(-1200.5, ReadDoubleProperty(listedBm, "x"));
            }

            // 7. Teleport back to map01_lv001 via GM, then return via `bookmark tp WulingCore`
            await client.SendAsync(new CS_GM_COMMAND { Command = "tp map01_lv001" });
            var backMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
            AssertGmSucceeded(backMsgs.OfType<SC_GM_COMMAND>().Single(), "tp map01_lv001");
            var backEnter = backMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.NotEqual(228, backEnter.SceneNumId);

            await client.SendAsync(new CS_GM_COMMAND { Command = "bookmark tp WulingCore" });
            var bmTpMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
            AssertGmSucceeded(bmTpMsgs.OfType<SC_GM_COMMAND>().Single(), "bookmark tp WulingCore");
            var bmEnter = bmTpMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(228, bmEnter.SceneNumId);
            Assert.NotNull(bmEnter.Position);
            AssertApproxEqual(-1200.5, bmEnter.Position.X);
            AssertApproxEqual(266.5, bmEnter.Position.Y);
            AssertApproxEqual(55.5, bmEnter.Position.Z);

            // 8. Delete bookmark via DELETE and verify removal
            var deleteBmResp = await adminHttp.DeleteAsync($"/api/admin/players/{uid}/bookmarks/WulingCore");
            Assert.Equal(HttpStatusCode.OK, deleteBmResp.StatusCode);
            var deleteBody = await deleteBmResp.Content.ReadAsStringAsync();
            if (!string.IsNullOrWhiteSpace(deleteBody))
            {
                using var delDoc = JsonDocument.Parse(deleteBody);
                if (delDoc.RootElement.ValueKind == JsonValueKind.Object &&
                    delDoc.RootElement.TryGetProperty("ok", out var delOk))
                {
                    Assert.True(delOk.GetBoolean());
                }
            }

            var afterDelResp = await adminHttp.GetAsync($"/api/admin/players/{uid}/bookmarks");
            Assert.Equal(HttpStatusCode.OK, afterDelResp.StatusCode);
            using (var doc = JsonDocument.Parse(await afterDelResp.Content.ReadAsStringAsync()))
            {
                Assert.False(
                    TryFindBookmark(doc.RootElement, "WulingCore", out _),
                    $"Expected bookmark 'WulingCore' to be removed after DELETE, but got: {doc.RootElement}");
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task MissionSkip_CompleteCurrent_DoodadRefill_AndSupplyAll_WorkLiveAndPersist()
    {
        var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("sandbox_mission_supply");
        const string uid = "sbsup01";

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

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var initialMissions = initialSync.OfType<SC_SYNC_ALL_MISSION>().Single();
                Assert.True(initialMissions.Missions.TryGetValue("sm2l2m3", out var initialSm2));
                Assert.Equal(2, initialSm2.MissionState);
                Assert.True(initialMissions.CurQuests.ContainsKey("sm2l2m3_q#1"));

                // 1. `mission skip sm2l2m3` -> SC_MISSION_STATE_UPDATE (State 3) + SC_SYNC_ALL_MISSION (State 3, quest removed)
                await client.SendAsync(new CS_GM_COMMAND { Command = "mission skip sm2l2m3" });
                var skipMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(skipMsgs.OfType<SC_GM_COMMAND>().Single(), "mission skip sm2l2m3");

                var stateUpdates = skipMsgs
                    .OfType<SC_MISSION_STATE_UPDATE>()
                    .Where(u => u.MissionId == "sm2l2m3")
                    .ToList();
                Assert.NotEmpty(stateUpdates);
                Assert.Equal(3, stateUpdates.Last().MissionState);

                var afterSkipSyncs = skipMsgs.OfType<SC_SYNC_ALL_MISSION>().ToList();
                Assert.NotEmpty(afterSkipSyncs);
                var afterSkip = afterSkipSyncs.Last();
                Assert.True(afterSkip.Missions.TryGetValue("sm2l2m3", out var skippedSm2));
                Assert.Equal(3, skippedSm2.MissionState);
                Assert.False(afterSkip.CurQuests.ContainsKey("sm2l2m3_q#1"));

                // 2. `mission completecurrent` -> SC_SYNC_ALL_MISSION with CurQuests empty
                await client.SendAsync(new CS_GM_COMMAND { Command = "mission completecurrent" });
                var completeCurrentMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(completeCurrentMsgs.OfType<SC_GM_COMMAND>().Single(), "mission completecurrent");

                var afterCompleteSyncs = completeCurrentMsgs.OfType<SC_SYNC_ALL_MISSION>().ToList();
                Assert.NotEmpty(afterCompleteSyncs);
                Assert.Empty(afterCompleteSyncs.Last().CurQuests);

                // 3. `doodad refill` -> SC_DOODAD_GROUP_MODIFY with 358 entries all at CurCount == MaxCount
                await client.SendAsync(new CS_GM_COMMAND { Command = "doodad refill" });
                var doodadMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(doodadMsgs.OfType<SC_GM_COMMAND>().Single(), "doodad refill");

                var doodadMods = doodadMsgs.OfType<SC_DOODAD_GROUP_MODIFY>().ToList();
                Assert.NotEmpty(doodadMods);
                var doodadMod = doodadMods.Last();
                Assert.Equal(358, doodadMod.DoodadGroupInfoList.Count);
                Assert.All(doodadMod.DoodadGroupInfoList, d => Assert.Equal(d.MaxCount, d.CurCount));

                // 4. `supply all` -> SC_ITEM_BAG_SCOPE_SYNC (non-empty FactoryDepot["domain_1"] & Depot[4]) + SC_SYNC_WALLET
                await client.SendAsync(new CS_GM_COMMAND { Command = "supply all" });
                var supplyMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                AssertGmSucceeded(supplyMsgs.OfType<SC_GM_COMMAND>().Single(), "supply all");

                var bagSyncs = supplyMsgs.OfType<SC_ITEM_BAG_SCOPE_SYNC>().ToList();
                Assert.NotEmpty(bagSyncs);
                var bagSync = bagSyncs.Last();
                Assert.True(bagSync.FactoryDepot.TryGetValue("domain_1", out var domain1Depot),
                    "Expected FactoryDepot[\"domain_1\"] after 'supply all'.");
                Assert.NotEmpty(domain1Depot.StackableItems);
                Assert.True(bagSync.Depot.TryGetValue(4, out var depot4),
                    "Expected Depot[4] after 'supply all'.");
                Assert.NotEmpty(depot4.StackableItems);

                var walletSyncs = supplyMsgs.OfType<SC_SYNC_WALLET>().ToList();
                Assert.NotEmpty(walletSyncs);
                Assert.NotEmpty(walletSyncs.Last().MoneyList);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 903 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // 5. Reconnect and confirm skipped missions, refilled doodads, and supplies persisted
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var resync = await reconnect.LoginAndCollectInitialSyncAsync(uid);

                var reMission = resync.OfType<SC_SYNC_ALL_MISSION>().Single();
                Assert.True(reMission.Missions.TryGetValue("sm2l2m3", out var persistedSm2));
                Assert.Equal(3, persistedSm2.MissionState);
                Assert.False(reMission.CurQuests.ContainsKey("sm2l2m3_q#1"));
                Assert.Empty(reMission.CurQuests);

                var reDoodads = resync.OfType<SC_SYNC_ALL_DOODAD_GROUP>().Single();
                Assert.Equal(358, reDoodads.DoodadGroupInfoList.Count);
                Assert.All(reDoodads.DoodadGroupInfoList, d => Assert.Equal(d.MaxCount, d.CurCount));

                var reBag = resync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                Assert.True(reBag.FactoryDepot.TryGetValue("domain_1", out var persistedDomain1));
                Assert.NotEmpty(persistedDomain1.StackableItems);
                Assert.True(reBag.Depot.TryGetValue(4, out var persistedDepot4));
                Assert.NotEmpty(persistedDepot4.StackableItems);

                var reWallet = resync.OfType<SC_SYNC_WALLET>().Single();
                Assert.NotEmpty(reWallet.MoneyList);
            }

            // 6. Verify Admin Console HTML exposes the new Sandbox & World Explorer controls
            var htmlResp = await adminHttp.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
            Assert.Equal("text/html", htmlResp.Content.Headers.ContentType?.MediaType);
            var html = await htmlResp.Content.ReadAsStringAsync();
            Assert.Contains("World Explorer", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("sandbox mult", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("doodad refill", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("supply all", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("battle revive", html, StringComparison.OrdinalIgnoreCase);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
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

    private static void AssertGmSucceeded(SC_GM_COMMAND gm, string context)
    {
        Assert.False(string.IsNullOrWhiteSpace(gm.Result), $"Expected non-empty GM result for '{context}'.");
        Assert.DoesNotContain("Unknown command", gm.Result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Command error:", gm.Result, StringComparison.OrdinalIgnoreCase);
        Assert.False(gm.Result.StartsWith("Usage:", StringComparison.OrdinalIgnoreCase),
            $"GM '{context}' returned usage error: {gm.Result}");
        Assert.False(gm.Result.StartsWith("Invalid ", StringComparison.OrdinalIgnoreCase),
            $"GM '{context}' returned invalid argument error: {gm.Result}");
    }

    private static void AssertApproxEqual(double expected, double actual, double relativeTolerance = 1e-4)
    {
        var tol = Math.Max(0.01, Math.Abs(expected) * relativeTolerance);
        Assert.True(
            Math.Abs(expected - actual) <= tol,
            $"Expected ~{expected:G} (±{tol:G}), got {actual:G}.");
    }

    private static bool TryReadPositiveUInt64(JsonElement obj, string propName, out ulong value)
    {
        value = 0UL;
        if (!obj.TryGetProperty(propName, out var prop))
            return false;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetUInt64(out value))
            return value > 0UL;
        if (prop.ValueKind == JsonValueKind.String && ulong.TryParse(prop.GetString(), out value))
            return value > 0UL;
        return false;
    }

    private static bool TryReadFiniteFloat(JsonElement obj, string propName, out float value)
    {
        value = 0f;
        if (!obj.TryGetProperty(propName, out var prop))
            return false;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetSingle(out value))
            return float.IsFinite(value);
        return false;
    }

    private static bool TryFindBookmark(JsonElement root, string name, out JsonElement bookmark)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (IsMatchingBookmark(item, name))
                {
                    bookmark = item;
                    return true;
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("bookmark", out var single) && IsMatchingBookmark(single, name))
            {
                bookmark = single;
                return true;
            }

            if (root.TryGetProperty("bookmarks", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (IsMatchingBookmark(item, name))
                    {
                        bookmark = item;
                        return true;
                    }
                }
            }

            if (IsMatchingBookmark(root, name))
            {
                bookmark = root;
                return true;
            }
        }

        bookmark = default;
        return false;
    }

    private static bool IsMatchingBookmark(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object &&
        el.TryGetProperty("name", out var nameProp) &&
        string.Equals(nameProp.GetString(), name, StringComparison.OrdinalIgnoreCase);

    private static int ReadInt32Property(JsonElement obj, string propName)
    {
        Assert.True(obj.TryGetProperty(propName, out var prop), $"Missing JSON property '{propName}' in {obj}.");
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var num))
            return num;
        if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out var parsed))
            return parsed;
        throw new InvalidOperationException($"Property '{propName}' was not an Int32: {prop}");
    }

    private static double ReadDoubleProperty(JsonElement obj, string propName)
    {
        Assert.True(obj.TryGetProperty(propName, out var prop), $"Missing JSON property '{propName}' in {obj}.");
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var num))
            return num;
        throw new InvalidOperationException($"Property '{propName}' was not a number: {prop}");
    }

    private static void CleanupDirectory(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
