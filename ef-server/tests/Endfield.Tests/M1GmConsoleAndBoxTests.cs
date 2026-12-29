using System.Net;
using System.Text;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Admin;
using Endfield.Server.Assets;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class M1GmConsoleAndBoxTests
{
    private static readonly JsonSerializerOptions ReadJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task AdminPortIsolation_ServesConsoleHtmlAndRealTableCounts_WhileConfPortReturns404()
    {
        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_admin_port");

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
            using var confHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{confPort}") };

            // 1. Admin port serves HTML GM Console at GET /
            var htmlResp = await adminHttp.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
            Assert.Equal("text/html", htmlResp.Content.Headers.ContentType?.MediaType);
            var html = await htmlResp.Content.ReadAsStringAsync();
            Assert.Contains("Endfield GM Console", html, StringComparison.OrdinalIgnoreCase);

            // 2. Admin port serves GET /api/admin/status with real 1.7.2 table counts
            var statusResp = await adminHttp.GetAsync("/api/admin/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            using (var doc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.Equal("1.7.2", root.GetProperty("version").GetString());
                var tables = root.GetProperty("tables");
                Assert.True(tables.GetProperty("extractedLoaded").GetBoolean());
                Assert.True(tables.GetProperty("items").GetInt32() > 3000,
                    $"Expected items > 3000, got {tables.GetProperty("items").GetInt32()}");
                Assert.True(tables.GetProperty("shops").GetInt32() > 30,
                    $"Expected shops > 30, got {tables.GetProperty("shops").GetInt32()}");
                Assert.True(tables.GetProperty("missions").GetInt32() > 500,
                    $"Expected missions > 500, got {tables.GetProperty("missions").GetInt32()}");
                Assert.True(tables.GetProperty("dungeons").GetInt32() > 400,
                    $"Expected dungeons > 400, got {tables.GetProperty("dungeons").GetInt32()}");
                Assert.True(tables.GetProperty("factoryBuildings").GetInt32() > 100,
                    $"Expected factoryBuildings > 100, got {tables.GetProperty("factoryBuildings").GetInt32()}");
                Assert.True(tables.GetProperty("characters").GetInt32() >= 30);
                Assert.True(tables.GetProperty("weapons").GetInt32() >= 50);
            }

            // 3. ConfSv port returns 404 on admin routes while still serving ConfSv routes
            var confAdminStatus = await confHttp.GetAsync("/api/admin/status");
            Assert.Equal(HttpStatusCode.NotFound, confAdminStatus.StatusCode);

            var confRoot = await confHttp.GetAsync("/");
            Assert.Equal(HttpStatusCode.NotFound, confRoot.StatusCode);

            var confLatest = await confHttp.GetAsync("/api/game/get_latest");
            Assert.Equal(HttpStatusCode.OK, confLatest.StatusCode);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task AdminCatalogSearch_ReturnsMatchingCharactersWeaponsAndItems()
    {
        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_admin_catalog");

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

            // Search character by ID fragment and verify localized CN/EN names
            var charResp = await adminHttp.GetAsync("/api/admin/catalog?q=lastrite");
            Assert.Equal(HttpStatusCode.OK, charResp.StatusCode);
            using (var doc = JsonDocument.Parse(await charResp.Content.ReadAsStringAsync()))
            {
                var chars = doc.RootElement.GetProperty("characters").EnumerateArray().ToList();
                var lastrite = Assert.Single(chars, c => c.GetProperty("id").GetString() == "chr_0026_lastrite");
                Assert.Equal("别礼", lastrite.GetProperty("name").GetString());
                Assert.Equal("Last Rite", lastrite.GetProperty("engName").GetString());
            }

            // Search character by Chinese name
            var charCnResp = await adminHttp.GetAsync("/api/admin/catalog?q=" + Uri.EscapeDataString("佩丽卡"));
            Assert.Equal(HttpStatusCode.OK, charCnResp.StatusCode);
            using (var doc = JsonDocument.Parse(await charCnResp.Content.ReadAsStringAsync()))
            {
                var chars = doc.RootElement.GetProperty("characters").EnumerateArray().ToList();
                var pelica = Assert.Single(chars, c => c.GetProperty("id").GetString() == "chr_0004_pelica");
                Assert.Equal("Perlica", pelica.GetProperty("engName").GetString());
            }

            // Search weapon by ID
            var wpnResp = await adminHttp.GetAsync("/api/admin/catalog?q=wpn_claym_0013");
            Assert.Equal(HttpStatusCode.OK, wpnResp.StatusCode);
            using (var doc = JsonDocument.Parse(await wpnResp.Content.ReadAsStringAsync()))
            {
                var wpns = doc.RootElement.GetProperty("weapons").EnumerateArray().ToList();
                Assert.Contains(wpns, w => w.GetProperty("id").GetString() == "wpn_claym_0013");
            }

            // Search weapon by Chinese name
            var wpnCnResp = await adminHttp.GetAsync("/api/admin/catalog?q=" + Uri.EscapeDataString("大雷斑"));
            Assert.Equal(HttpStatusCode.OK, wpnCnResp.StatusCode);
            using (var doc = JsonDocument.Parse(await wpnCnResp.Content.ReadAsStringAsync()))
            {
                var wpns = doc.RootElement.GetProperty("weapons").EnumerateArray().ToList();
                var thunder = Assert.Single(wpns, w => w.GetProperty("id").GetString() == "wpn_claym_0007");
                Assert.Equal("Thunderberge", thunder.GetProperty("engName").GetString());
            }

            // Search item by ID and verify table totals
            var itemResp = await adminHttp.GetAsync("/api/admin/catalog?q=item_diamond");
            Assert.Equal(HttpStatusCode.OK, itemResp.StatusCode);
            using (var doc = JsonDocument.Parse(await itemResp.Content.ReadAsStringAsync()))
            {
                var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
                Assert.Contains(items, i => i.GetProperty("id").GetString() == "item_diamond");
                Assert.True(doc.RootElement.GetProperty("totalItems").GetInt32() > 3000);
                Assert.True(doc.RootElement.GetProperty("shopsCount").GetInt32() > 30);
                Assert.True(doc.RootElement.GetProperty("missionsCount").GetInt32() > 500);
                Assert.True(doc.RootElement.GetProperty("totalFactoryBuildings").GetInt32() > 100);
            }

            // Verify limit parameter clamps item result count
            var limitedResp = await adminHttp.GetAsync("/api/admin/catalog?q=item_&limit=5");
            Assert.Equal(HttpStatusCode.OK, limitedResp.StatusCode);
            using (var doc = JsonDocument.Parse(await limitedResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(5, doc.RootElement.GetProperty("items").GetArrayLength());
            }

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task LiveGmPush_InGameAndWebHttpCommands_PushNotificationsToTcpClient()
    {
        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_live_gm");
        const string uid = "m1gm01";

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

            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var wallet = sync.OfType<SC_SYNC_WALLET>().Single().MoneyList.ToDictionary(m => m.Id, m => m.Amount);
            var initialDiamond = wallet["item_diamond"];
            var initialGold = wallet["item_gold"];

            // 1. In-game CS_GM_COMMAND: `status`
            await client.SendAsync(new CS_GM_COMMAND { Command = "status" });
            var statusGm = await client.ExpectAsync<SC_GM_COMMAND>();
            Assert.Contains($"UID: {uid} (ONLINE)", statusGm.Result);
            Assert.Contains("Wallet:", statusGm.Result);

            // 2. In-game CS_GM_COMMAND: `give item_diamond 5000`
            await client.SendAsync(new CS_GM_COMMAND { Command = "give item_diamond 5000" });
            var diamondPush = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var giveGm = await client.ExpectAsync<SC_GM_COMMAND>();
            Assert.Equal("item_diamond", diamondPush.Id);
            Assert.Equal(5000L, diamondPush.OpAmount);
            Assert.Equal(initialDiamond + 5000L, diamondPush.Amount);
            Assert.Contains("item_diamond", giveGm.Result);

            // Confirm player shows as online in GET /api/admin/players
            var playersResp = await adminHttp.GetAsync("/api/admin/players");
            Assert.Equal(HttpStatusCode.OK, playersResp.StatusCode);
            using (var doc = JsonDocument.Parse(await playersResp.Content.ReadAsStringAsync()))
            {
                var p = doc.RootElement.GetProperty("players").EnumerateArray()
                    .Single(x => x.GetProperty("uid").GetString() == uid);
                Assert.True(p.GetProperty("online").GetBoolean());
            }

            // 3. Web HTTP GM: `money item_gold +12345` -> live SC_WALLET_SYNC_MONEY pushed to TCP client
            var goldReadTask = client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var goldHttpResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/gm", new { command = "money item_gold +12345" });
            Assert.Equal(HttpStatusCode.OK, goldHttpResp.StatusCode);
            using (var doc = JsonDocument.Parse(await goldHttpResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Contains("+12345", doc.RootElement.GetProperty("output").GetString() ?? "");
            }
            var goldPush = await goldReadTask;
            Assert.Equal("item_gold", goldPush.Id);
            Assert.Equal(12345L, goldPush.OpAmount);
            Assert.Equal(initialGold + 12345L, goldPush.Amount);

            // 4. Web HTTP GM: `factory unlockall` -> live SC_FACTORY_SYNC pushed to TCP client
            var facReadTask = client.ExpectAsync<SC_FACTORY_SYNC>();
            var facHttpResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/gm", new { command = "factory unlockall" });
            Assert.Equal(HttpStatusCode.OK, facHttpResp.StatusCode);
            using (var doc = JsonDocument.Parse(await facHttpResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Contains("Factory unlocked:", doc.RootElement.GetProperty("output").GetString() ?? "");
            }
            var facPush = await facReadTask;
            Assert.Equal(assets.Extracted.FacSttNodes.Count, facPush.Stt.Nodes.Count);
            Assert.Equal(assets.Extracted.FacSttLayers.Count, facPush.Stt.Layers.Count);
            Assert.True(facPush.FormulaMan.Unlocked.Count > 0);

            // 5. Web HTTP GM: `tp <tpPosId>` -> live SC_CHANGE_SCENE_BEGIN_NOTIFY + SC_ENTER_SCENE_NOTIFY pushed to TCP client
            var tp = assets.TeleportValidations.Values.First(t =>
                !string.IsNullOrEmpty(t.SceneId) && assets.LevelsByStrId.ContainsKey(t.SceneId!));
            var targetLevelNumId = assets.LevelsByStrId[tp.SceneId!].IdNum;

            var tpReadTask = CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var tpHttpResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/gm", new { command = $"tp {tp.Id}" });
            Assert.Equal(HttpStatusCode.OK, tpHttpResp.StatusCode);
            using (var doc = JsonDocument.Parse(await tpHttpResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Contains($"Teleported UID {uid}", doc.RootElement.GetProperty("output").GetString() ?? "");
            }
            var tpPackets = await tpReadTask;
            var tpBegin = tpPackets.OfType<SC_CHANGE_SCENE_BEGIN_NOTIFY>().Single();
            var tpEnter = tpPackets.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(targetLevelNumId, tpBegin.SceneNumId);
            Assert.Equal(targetLevelNumId, tpEnter.SceneNumId);
            Assert.Equal(tp.Position.X, tpEnter.Position.X, 3);
            Assert.Equal(tp.Position.Z, tpEnter.Position.Z, 3);

            // Verify player JSON API reflects all live mutations
            var playerJsonResp = await adminHttp.GetAsync($"/api/admin/players/{uid}");
            Assert.Equal(HttpStatusCode.OK, playerJsonResp.StatusCode);
            var inspected = JsonSerializer.Deserialize<PlayerSaveData>(
                await playerJsonResp.Content.ReadAsStringAsync(), ReadJsonOpts);
            Assert.NotNull(inspected);
            Assert.Equal(initialDiamond + 5000L, inspected!.Wallet["item_diamond"]);
            Assert.Equal(initialGold + 12345L, inspected.Wallet["item_gold"]);
            Assert.Equal(targetLevelNumId, inspected.Scene.LevelId);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task BoxImporterAndFullSaveExportImport_MergeReplaceLiveSyncAndRoundTrip_WorkEndToEnd()
    {
        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_box_import");
        const string uid = "m1box01";
        const string roundTripUid = "m1box02";
        const string otherUid = "m1copy01";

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

            // Load real docs/box-import.example.json
            var exampleBoxPath = Path.Combine(TestPaths.FindEfServerRoot(), "docs", "box-import.example.json");
            Assert.True(File.Exists(exampleBoxPath), $"Missing example box JSON at {exampleBoxPath}");
            var exampleJson = await File.ReadAllTextAsync(exampleBoxPath);
            var box = JsonSerializer.Deserialize<BoxImportRequest>(exampleJson, ReadJsonOpts);
            Assert.NotNull(box);
            Assert.Equal(4, box!.Characters.Count);
            Assert.Equal(2, box.ExtraWeapons.Count);

            // Connect primary TCP client (starts with full >= 30 char roster)
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var initialCharCount = initialSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single().CharInfo.Count;
            Assert.True(initialCharCount >= 30);

            // 1. Import with replaceExistingRoster = false (upsert into existing roster + live push)
            box.ReplaceExistingRoster = false;
            var mergePushTask = CollectUntilAsync<SC_SELF_SCENE_INFO>(client);
            var mergeResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/import-box", box);
            Assert.Equal(HttpStatusCode.OK, mergeResp.StatusCode);

            using (var doc = JsonDocument.Parse(await mergeResp.Content.ReadAsStringAsync()))
            {
                var r = doc.RootElement;
                Assert.Equal(uid, r.GetProperty("uid").GetString());
                Assert.Equal(0, r.GetProperty("charsAdded").GetInt32());
                Assert.Equal(4, r.GetProperty("charsUpdated").GetInt32());
                Assert.True(r.GetProperty("weaponsCreated").GetInt32() >= 2);
                Assert.Equal(1, r.GetProperty("teamsUpdated").GetInt32());
                Assert.Equal(4, r.GetProperty("walletUpdated").GetInt32());
                Assert.Equal(3, r.GetProperty("itemsUpdated").GetInt32());
                Assert.Equal(0, r.GetProperty("warnings").GetArrayLength());
                Assert.True(r.GetProperty("syncedLive").GetBoolean());
            }

            var mergePushed = await mergePushTask;
            var mergeBase = mergePushed.OfType<SC_SYNC_BASE_DATA>().Single();
            var mergeBag = mergePushed.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
            var mergeChars = mergePushed.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            var mergeWallet = mergePushed.OfType<SC_SYNC_WALLET>().Single();
            var mergeScene = mergePushed.OfType<SC_SELF_SCENE_INFO>().Single();

            Assert.Equal(60u, mergeBase.Level);
            Assert.Equal(initialCharCount, mergeChars.CharInfo.Count); // existing roster preserved
            Assert.Equal("Alpha Squad", mergeChars.TeamInfo[0].TeamName);
            Assert.Equal(3u, mergeChars.CharInfo.Single(c => c.Templateid == "chr_0040_sweetpie").PotentialLevel);
            Assert.Equal(80, mergeChars.CharInfo.Single(c => c.Templateid == "chr_0036_jsspsi").Level);
            Assert.Equal(500_000L, mergeWallet.MoneyList.Single(m => m.Id == "item_diamond").Amount);
            Assert.Equal(500, mergeBag.Depot[4].StackableItems["item_expcard_stage1_high"]);
            Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrChangeTeam, mergeScene.SelfInfoReason);

            // 2. Import with replaceExistingRoster = true (replaces roster with exact 4 chars + 6 weapons + live push)
            box.ReplaceExistingRoster = true;
            box.RoleName = "AlphaCommander";
            var replacePushTask = CollectUntilAsync<SC_SELF_SCENE_INFO>(client);
            var replaceResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/import-box", box);
            Assert.Equal(HttpStatusCode.OK, replaceResp.StatusCode);

            using (var doc = JsonDocument.Parse(await replaceResp.Content.ReadAsStringAsync()))
            {
                var r = doc.RootElement;
                Assert.Equal(4, r.GetProperty("charsAdded").GetInt32());
                Assert.Equal(0, r.GetProperty("charsUpdated").GetInt32());
                Assert.Equal(6, r.GetProperty("weaponsCreated").GetInt32()); // 4 equipped + 2 extra
                Assert.Equal(0, r.GetProperty("warnings").GetArrayLength());
                Assert.True(r.GetProperty("syncedLive").GetBoolean());
            }

            var replacePushed = await replacePushTask;
            var repBase = replacePushed.OfType<SC_SYNC_BASE_DATA>().Single();
            var repBag = replacePushed.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
            var repChars = replacePushed.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            var repScene = replacePushed.OfType<SC_SELF_SCENE_INFO>().Single();

            Assert.Equal("AlphaCommander", repBase.RoleName);
            Assert.Equal(60u, repBase.Level);
            Assert.Equal(4, repChars.CharInfo.Count);
            Assert.Equal(6, repBag.Depot[1].InstList.Count);
            Assert.Equal(4, repScene.Detail.CharList.Count);

            // 3. GET /api/admin/players/{uid}/box round-trip symmetry
            var exportBoxResp = await adminHttp.GetAsync($"/api/admin/players/{uid}/box");
            Assert.Equal(HttpStatusCode.OK, exportBoxResp.StatusCode);
            var exportedBox = JsonSerializer.Deserialize<BoxImportRequest>(
                await exportBoxResp.Content.ReadAsStringAsync(), ReadJsonOpts);
            Assert.NotNull(exportedBox);
            Assert.Equal("endgame", exportedBox!.Preset);
            Assert.Equal("AlphaCommander", exportedBox.RoleName);
            Assert.Equal(60, exportedBox.AdventureLevel!.Value);
            Assert.Equal(7, exportedBox.WorldLevel!.Value);
            Assert.Equal(4, exportedBox.Characters.Count);
            Assert.Equal(2, exportedBox.ExtraWeapons.Count);
            Assert.Single(exportedBox.Teams);
            Assert.Equal("Alpha Squad", exportedBox.Teams[0].Name);
            Assert.Equal("chr_0026_lastrite", exportedBox.Teams[0].LeaderCharId);
            Assert.Equal(box.Teams[0].CharIds, exportedBox.Teams[0].CharIds);

            foreach (var expectedChar in box.Characters)
            {
                var actualChar = exportedBox.Characters.Single(c => c.CharId == expectedChar.CharId);
                Assert.Equal(expectedChar.Level, actualChar.Level);
                Assert.Equal(expectedChar.PotentialLevel, actualChar.PotentialLevel);
                var expectedBreak = expectedChar.BreakStage ?? (int)assets.BreakStageForLevel((uint)expectedChar.Level);
                Assert.Equal(expectedBreak, actualChar.BreakStage!.Value);
                Assert.NotNull(actualChar.SkillLevels);
                Assert.All(actualChar.SkillLevels!.Values, lv => Assert.Equal(expectedChar.AllSkillLevel!.Value, lv));

                Assert.NotNull(actualChar.Weapon);
                Assert.Equal(expectedChar.Weapon!.WeaponId, actualChar.Weapon!.WeaponId);
                Assert.Equal(expectedChar.Weapon.Level, actualChar.Weapon.Level);
                Assert.Equal(expectedChar.Weapon.RefineLv, actualChar.Weapon.RefineLv);
                Assert.Equal(expectedChar.Weapon.IsLocked, actualChar.Weapon.IsLocked);
                var expectedWpnBt = expectedChar.Weapon.BreakthroughLv ?? (int)GmCommandService.WeaponBreakForLevel(expectedChar.Weapon.Level);
                Assert.Equal(expectedWpnBt, actualChar.Weapon.BreakthroughLv!.Value);
            }

            foreach (var expectedExtra in box.ExtraWeapons)
            {
                var actualExtra = exportedBox.ExtraWeapons.Single(w => w.WeaponId == expectedExtra.WeaponId);
                Assert.Equal(expectedExtra.Level, actualExtra.Level);
                Assert.Equal(expectedExtra.BreakthroughLv, actualExtra.BreakthroughLv);
                Assert.Equal(expectedExtra.RefineLv, actualExtra.RefineLv);
                Assert.Equal(expectedExtra.IsLocked, actualExtra.IsLocked);
            }

            foreach (var (k, v) in box.Wallet!)
                Assert.Equal(v, exportedBox.Wallet![k]);
            foreach (var (k, v) in box.Items!)
                Assert.Equal(v, exportedBox.Items![k]);

            // Re-import exported box into a brand new UID and confirm second export matches symmetrically
            exportedBox.ReplaceExistingRoster = true;
            var reimportResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{roundTripUid}/import-box", exportedBox);
            Assert.Equal(HttpStatusCode.OK, reimportResp.StatusCode);

            var secondExportResp = await adminHttp.GetAsync($"/api/admin/players/{roundTripUid}/box");
            Assert.Equal(HttpStatusCode.OK, secondExportResp.StatusCode);
            var secondBox = JsonSerializer.Deserialize<BoxImportRequest>(
                await secondExportResp.Content.ReadAsStringAsync(), ReadJsonOpts);
            Assert.NotNull(secondBox);
            Assert.Equal(exportedBox.RoleName, secondBox!.RoleName);
            Assert.Equal(exportedBox.Characters.Select(c => c.CharId), secondBox.Characters.Select(c => c.CharId));
            Assert.Equal(exportedBox.ExtraWeapons.Select(w => w.WeaponId), secondBox.ExtraWeapons.Select(w => w.WeaponId));
            Assert.Equal(exportedBox.Teams[0].CharIds, secondBox.Teams[0].CharIds);

            // 4. Full Save Export & Import: GET /api/admin/players/{uid}/export -> POST /api/admin/players/{otherUid}/import
            var fullExportResp = await adminHttp.GetAsync($"/api/admin/players/{uid}/export");
            Assert.Equal(HttpStatusCode.OK, fullExportResp.StatusCode);
            Assert.Contains($"{uid}.save.json", fullExportResp.Content.Headers.ContentDisposition?.ToString() ?? "");
            var exportedSaveJson = await fullExportResp.Content.ReadAsStringAsync();

            // Connect a second live TCP client as otherUid so we verify live push on full save import too
            await using var otherClient = new HeadlessClient();
            await otherClient.ConnectAsync("127.0.0.1", gamePort);
            await otherClient.LoginAndCollectInitialSyncAsync(otherUid);

            var fullImportPushTask = CollectUntilAsync<SC_SELF_SCENE_INFO>(otherClient);
            using var rawContent = new StringContent(exportedSaveJson, Encoding.UTF8, "application/json");
            var fullImportResp = await adminHttp.PostAsync($"/api/admin/players/{otherUid}/import", rawContent);
            Assert.Equal(HttpStatusCode.OK, fullImportResp.StatusCode);

            using (var doc = JsonDocument.Parse(await fullImportResp.Content.ReadAsStringAsync()))
            {
                var r = doc.RootElement;
                Assert.True(r.GetProperty("ok").GetBoolean());
                Assert.Equal(otherUid, r.GetProperty("uid").GetString());
                Assert.True(r.GetProperty("syncedLive").GetBoolean());
                Assert.Equal(4, r.GetProperty("charCount").GetInt32());
                Assert.Equal(6, r.GetProperty("weaponCount").GetInt32());
            }

            var otherPushed = await fullImportPushTask;
            Assert.Equal("AlphaCommander", otherPushed.OfType<SC_SYNC_BASE_DATA>().Single().RoleName);
            Assert.Equal(4, otherPushed.OfType<SC_SYNC_CHAR_BAG_INFO>().Single().CharInfo.Count);
            Assert.Equal(6, otherPushed.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single().Depot[1].InstList.Count);
            Assert.Equal(500_000L, otherPushed.OfType<SC_SYNC_WALLET>().Single().MoneyList.Single(m => m.Id == "item_diamond").Amount);

            // Verify UID was cleanly rewritten to otherUid in storage
            var otherSaveResp = await adminHttp.GetAsync($"/api/admin/players/{otherUid}");
            Assert.Equal(HttpStatusCode.OK, otherSaveResp.StatusCode);
            var otherSave = JsonSerializer.Deserialize<PlayerSaveData>(
                await otherSaveResp.Content.ReadAsStringAsync(), ReadJsonOpts);
            Assert.NotNull(otherSave);
            Assert.Equal(otherUid, otherSave!.Uid);
            Assert.Equal("AlphaCommander", otherSave.Base.RoleName);
            Assert.Equal(4, otherSave.CharBag.Chars.Count);
            Assert.Equal(6, otherSave.ItemBag.Weapons.Count);

            // Negative check: empty roster import rejected with 400 BadRequest
            var invalidImportResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{otherUid}/import", new PlayerSaveData());
            Assert.Equal(HttpStatusCode.BadRequest, invalidImportResp.StatusCode);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task AdminGachaConfig_PostUpdatesDiskAndHotReloadsAssetManager()
    {
        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var tempAssets = TestPaths.CreateTempDir("m1_gacha_cfg_assets");
        var storeDir = TestPaths.CreateTempDir("m1_gacha_cfg_store");

        try
        {
            TestPaths.CopyDirectory(TestPaths.AssetsDir, tempAssets);

            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AdminAddr = $"127.0.0.1:{adminPort}",
                AssetsDir = tempAssets,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            Assert.True(assets.GachaConfig.Enabled);
            Assert.True(assets.GachaConfig.UnlockAllChars);
            Assert.Equal(80u, assets.GachaConfig.CharRates.Star6BaseRate);

            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            var patch = new GachaConfigPatch
            {
                Enabled = true,
                UnlockAllChars = false,
                CharRates = new GachaRatesConfig
                {
                    RateDenominator = 10000,
                    Star6BaseRate = 250,
                    Star5BaseRate = 1000,
                    FeaturedStar6WinNumerator = 1,
                    FeaturedStar6WinDenominator = 2,
                    FeaturedStar5WinNumerator = 1,
                    FeaturedStar5WinDenominator = 2,
                    Star6HardPity = 70,
                    Star6SoftPityStart = 55,
                    Star6SoftPityStep = 600,
                    Star5HardPity = 10,
                    FeaturedHardGuarantee = 100
                }
            };

            var postResp = await PostJsonAsync(adminHttp, "/api/admin/gacha-config", patch);
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);

            using (var doc = JsonDocument.Parse(await postResp.Content.ReadAsStringAsync()))
            {
                var r = doc.RootElement;
                Assert.True(r.GetProperty("ok").GetBoolean());
                Assert.True(r.GetProperty("enabled").GetBoolean());
                Assert.False(r.GetProperty("unlock_all_chars").GetBoolean());
                Assert.Equal(250u, r.GetProperty("char_rates").GetProperty("star6_base_rate").GetUInt32());
                Assert.Equal(70, r.GetProperty("char_rates").GetProperty("star6_hard_pity").GetInt32());
                Assert.True(r.GetProperty("pool_count").GetInt32() > 0);
            }

            // 1. AssetManager.GachaConfig hot-reloaded in memory immediately
            Assert.False(assets.GachaConfig.UnlockAllChars);
            Assert.Equal(250u, assets.GachaConfig.CharRates.Star6BaseRate);
            Assert.Equal(70, assets.GachaConfig.CharRates.Star6HardPity);
            Assert.True(assets.GachaConfig.Pools.Count > 0);

            // 2. GachaConfig.json on disk inside tempAssets was atomically persisted
            var diskPath = Path.Combine(tempAssets, "configs", "GachaConfig.json");
            var diskConfig = JsonSerializer.Deserialize<GachaConfigData>(
                await File.ReadAllTextAsync(diskPath), ReadJsonOpts);
            Assert.NotNull(diskConfig);
            Assert.False(diskConfig!.UnlockAllChars);
            Assert.Equal(250u, diskConfig.CharRates.Star6BaseRate);
            Assert.Equal(70, diskConfig.CharRates.Star6HardPity);

            // 3. New player login immediately observes unlock_all_chars=false (4 starter chars only)
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync("m1gacha01");
            var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            Assert.Equal(4, charBag.CharInfo.Count);

            // 4. GET /api/admin/status also reflects the updated gachaConfig
            var statusResp = await adminHttp.GetAsync("/api/admin/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            using (var doc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync()))
            {
                Assert.False(doc.RootElement.GetProperty("gachaConfig").GetProperty("unlock_all_chars").GetBoolean());
            }

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempAssets))
                Directory.Delete(tempAssets, recursive: true);
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    private static Task<HttpResponseMessage> PostJsonAsync<T>(HttpClient http, string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return http.PostAsync(path, content);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<TFinal>(HeadlessClient client, TimeSpan? timeout = null)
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

            collected.Add(item.Value.Message);
            if (item.Value.Message is TFinal)
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(TFinal).Name}.");
    }

    private static (int ConfPort, int GamePort, int AdminPort) ReserveDistinctPorts()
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
}
