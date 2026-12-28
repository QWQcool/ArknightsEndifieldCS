using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Admin;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

public sealed class ActivityScheduleAndConfigTests
{
    private static readonly JsonSerializerOptions ReadJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<AssetManager> LoadReadOnlyAssetsAsync()
    {
        var opts = new ServerOptions
        {
            AssetsDir = TestPaths.AssetsDir,
            EnableHotReload = false
        };
        var assets = new AssetManager(opts, NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);
        return assets;
    }

    [Fact]
    public async Task TimeRangeTable_AndDefaultActivityConfig_LoadCleanly()
    {
        using var assets = await LoadReadOnlyAssetsAsync();

        Assert.True(assets.Extracted.TimeRanges.Count >= 400,
            $"Expected >= 400 TimeRangeTable entries, got {assets.Extracted.TimeRanges.Count}.");
        Assert.Equal(29, assets.Extracted.CheckInRewards.Count);

        // Permanent newbie check-in
        var checkin1Act = assets.Extracted.Activities["activity_checkin_1"];
        Assert.Equal("唤醒签到", checkin1Act.Name?.Text);
        Assert.Equal("time_activity_checkin_1", checkin1Act.TimeId);
        var checkin1Range = assets.Extracted.TimeRanges["time_activity_checkin_1"];
        Assert.NotNull(checkin1Range.TimeRangeList);
        Assert.NotEmpty(checkin1Range.TimeRangeList!);
        Assert.Equal("2025/12/9 4:00:00", checkin1Range.TimeRangeList![0].OpenTime);
        Assert.Equal("", checkin1Range.TimeRangeList![0].CloseTime);

        // Broken-prefab calendar check-in (expired v1.2 window)
        var pristineAct = assets.Extracted.Activities["activity_pristine_access_v1d2"];
        Assert.Equal(ActivityScheduleEvaluator.BrokenPrefabPanelId, pristineAct.PopUpPanelId);
        Assert.Equal("time_activity_pristine_access", pristineAct.TimeId);
        var pristineRange = assets.Extracted.TimeRanges["time_activity_pristine_access"];
        Assert.NotNull(pristineRange.TimeRangeList);
        Assert.Equal("2026/4/17 7:00:00", pristineRange.TimeRangeList![0].OpenTime);
        Assert.Equal("2026/5/18 4:00:00", pristineRange.TimeRangeList![0].CloseTime);
        Assert.True(ActivityScheduleEvaluator.TryParseCnTimestamp(pristineRange.TimeRangeList![0].CloseTime, out var pristineClose));
        Assert.True(pristineClose < new DateTimeOffset(2026, 12, 28, 18, 0, 0, ActivityScheduleEvaluator.CnUtcOffset));

        // Default ActivityConfig.json
        var cfg = assets.ActivityConfig;
        Assert.Equal(ActivityConfigData.ModeOfficial, cfg.Mode);
        Assert.False(cfg.DisableCheckinPopups);
        Assert.Equal(30, cfg.MockDurationDays);
        Assert.Contains("activity_pristine_access_v1d2", cfg.BlockedBrokenPrefabIds);
    }

    [Fact]
    public async Task Evaluator_Official_Version17_Custom_Overrides_AndHardBlock_WithFixedAndRealClocks()
    {
        using var assets = await LoadReadOnlyAssetsAsync();

        var cn = ActivityScheduleEvaluator.CnUtcOffset;
        var clockAfterV17 = new DateTimeOffset(2026, 12, 28, 18, 15, 0, cn).ToUniversalTime();
        var clockDuringV17 = new DateTimeOffset(2026, 12, 10, 12, 0, 0, cn).ToUniversalTime();
        var clockDuringPristine = new DateTimeOffset(2026, 5, 1, 12, 0, 0, cn).ToUniversalTime();

        // 1. Official mode after v1.7 sweetpie close (2026-12-28): only permanent activity_checkin_1 active.
        var officialCfg = new ActivityConfigData { Mode = ActivityConfigData.ModeOfficial }.NormalizeInPlace();
        var officialResp = AdminEndpoints.BuildActivityConfigResponse(assets, officialCfg, clockAfterV17, pushedOnlineCount: null);
        Assert.Equal(29, officialResp.Summary.Total);
        Assert.Equal(1, officialResp.Summary.Active);
        Assert.Equal(1, officialResp.Summary.Permanent);
        Assert.Equal(25, officialResp.Summary.Expired);
        Assert.Equal(1, officialResp.Summary.Blocked);
        Assert.Equal(2, officialResp.Summary.Reflow);
        Assert.Equal("2026-12-28 18:15:00", officialResp.ServerTimeUtc8);
        Assert.Equal("activity_checkin_1", officialResp.Activities[0].Id);
        Assert.Equal("activity_checkin_sweetpie", officialResp.Activities[1].Id);

        var d1 = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_1", assets, officialCfg, clockAfterV17);
        Assert.True(d1.EffectiveActive);
        Assert.True(d1.IsPermanent);
        Assert.Equal("permanent", d1.EffectiveReason);
        Assert.Equal(clockAfterV17.ToUnixTimeSeconds() + 86_400L * 365, d1.EndTimeSec);

        var dSweetAfter = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_sweetpie", assets, officialCfg, clockAfterV17);
        Assert.False(dSweetAfter.EffectiveActive);
        Assert.True(dSweetAfter.IsV17);
        Assert.Equal("expired", dSweetAfter.EffectiveReason);

        // v1.6 activities closing at 2026/11/25 6:00:00 must NOT be misclassified as v1.7.
        Assert.False(ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_v1d6_end", assets, officialCfg, clockAfterV17).IsV17);
        Assert.False(ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_minghe", assets, officialCfg, clockAfterV17).IsV17);

        // 2. Official mode during v1.7 sweetpie real window (2026-12-10): sweetpie active with REAL Start/End!
        var dSweetLive = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_sweetpie", assets, officialCfg, clockDuringV17);
        Assert.True(dSweetLive.EffectiveActive);
        Assert.Equal("official_active", dSweetLive.EffectiveReason);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 7, 0, 0, cn).ToUnixTimeSeconds(), dSweetLive.StartTimeSec);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 12, 0, 0, cn).ToUnixTimeSeconds(), dSweetLive.EndTimeSec);

        // 3. version_1_7 mode after sweetpie closed: permanent + sweetpie active with mock_duration_days window!
        var v17Cfg = new ActivityConfigData { Mode = ActivityConfigData.ModeVersion17, MockDurationDays = 21 }.NormalizeInPlace();
        var dSweetV17After = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_sweetpie", assets, v17Cfg, clockAfterV17);
        Assert.True(dSweetV17After.EffectiveActive);
        Assert.Equal("version_1_7", dSweetV17After.EffectiveReason);
        Assert.Equal(clockAfterV17.ToUnixTimeSeconds() - 86_400L, dSweetV17After.StartTimeSec);
        Assert.Equal(clockAfterV17.ToUnixTimeSeconds() + 86_400L * 21, dSweetV17After.EndTimeSec);

        var dSweetV17Live = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_sweetpie", assets, v17Cfg, clockDuringV17);
        Assert.True(dSweetV17Live.EffectiveActive);
        Assert.Equal("version_1_7", dSweetV17Live.EffectiveReason);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 12, 0, 0, cn).ToUnixTimeSeconds(), dSweetV17Live.EndTimeSec);

        Assert.False(ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_lizhiyan", assets, v17Cfg, clockAfterV17).EffectiveActive);

        // 4. custom mode: nothing active unless force-enabled.
        var customCfg = new ActivityConfigData
        {
            Mode = ActivityConfigData.ModeCustom,
            MockDurationDays = 10,
            ForceEnabledIds = ["activity_checkin_lizhiyan"]
        }.NormalizeInPlace();
        Assert.Equal("custom_excluded", ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_1", assets, customCfg, clockAfterV17).EffectiveReason);
        Assert.False(ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_1", assets, customCfg, clockAfterV17).EffectiveActive);
        var dForced = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_lizhiyan", assets, customCfg, clockAfterV17);
        Assert.True(dForced.EffectiveActive);
        Assert.Equal("force_enabled", dForced.EffectiveReason);
        Assert.Equal("force_enabled", dForced.Override);
        Assert.Equal(clockAfterV17.ToUnixTimeSeconds() + 86_400L * 10, dForced.EndTimeSec);

        // 5. force_disabled and disable_checkin_popups
        var disabledCfg = new ActivityConfigData
        {
            Mode = ActivityConfigData.ModeOfficial,
            ForceDisabledIds = ["activity_checkin_1"]
        }.NormalizeInPlace();
        var dForceDisabled = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_1", assets, disabledCfg, clockAfterV17);
        Assert.False(dForceDisabled.EffectiveActive);
        Assert.Equal("force_disabled", dForceDisabled.EffectiveReason);
        Assert.Equal("force_disabled", dForceDisabled.Override);

        var noPopupsCfg = new ActivityConfigData
        {
            Mode = ActivityConfigData.ModeOfficial,
            DisableCheckinPopups = true,
            ForceEnabledIds = ["activity_checkin_agline"]
        }.NormalizeInPlace();
        var dNoPopup = ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_1", assets, noPopupsCfg, clockAfterV17);
        Assert.False(dNoPopup.EffectiveActive);
        Assert.Equal("popups_disabled", dNoPopup.EffectiveReason);
        Assert.True(ActivityScheduleEvaluator.EvaluateCheckIn("activity_checkin_agline", assets, noPopupsCfg, clockAfterV17).EffectiveActive);

        // 6. Hard-block invariant: activity_pristine_access_v1d2 is NEVER active, even during its real window,
        //    even if omitted from BlockedBrokenPrefabIds, even if placed in ForceEnabledIds, and even with saved state!
        var hostileCfg = new ActivityConfigData
        {
            Mode = ActivityConfigData.ModeOfficial,
            ForceEnabledIds = ["activity_pristine_access_v1d2"],
            BlockedBrokenPrefabIds = []
        };
        var dBlocked = ActivityScheduleEvaluator.EvaluateCheckIn("activity_pristine_access_v1d2", assets, hostileCfg, clockDuringPristine);
        Assert.False(dBlocked.EffectiveActive);
        Assert.True(dBlocked.IsBrokenPrefab);
        Assert.Equal("broken_prefab", dBlocked.EffectiveReason);

        var playerWithBrokenSave = DefaultPlayerFactory.CreateDefault("broken01", assets);
        playerWithBrokenSave.ProfileExtras.CalendarCheckInCounts["activity_pristine_access_v1d2"] = 5;
        playerWithBrokenSave.ProfileExtras.ActivityTakenMilestones["activity_pristine_access_v1d2"] = ["ms_1"];
        playerWithBrokenSave.GameplayModes.Activities.BaseMultiStageClaimed["activity_pristine_access_v1d2"] = ["1"];

        var syncMsg = WorldEnergySettlementAndProfileHandlers.BuildActivitySyncMessage(playerWithBrokenSave, assets);
        RanchRaidGamblingAndActivityHandlers.AppendActivitySyncInfos(syncMsg, playerWithBrokenSave, assets);
        Assert.Contains(syncMsg.Info, i => i.Id == "activity_checkin_1");
        Assert.DoesNotContain(syncMsg.Info, i => i.Id == "activity_pristine_access_v1d2");
        Assert.DoesNotContain(syncMsg.Info, i => i.Id == "activity_checkin_lizhiyan");

        // Real clock check: no 10-year 86_400 * 3_650 durations emitted.
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.All(syncMsg.Info, i => Assert.True(i.EndTime <= nowSec + 86_400L * 400,
            $"Activity '{i.Id}' emitted unexpectedly far EndTime={i.EndTime} (now={nowSec})."));
    }

    [Fact]
    public async Task AdminActivityConfigApi_HotReload_LivePush_AndGmCommands()
    {
        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var tempAssets = TestPaths.CreateTempDir("act_cfg_assets");
        var storeDir = TestPaths.CreateTempDir("act_cfg_store");
        const string uid = "actlive01";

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
                EnableHotReload = true,
                EnableAdminConsole = true
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            // 1. Connect an online headless client and check initial SC_ACTIVITY_SYNC
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var initialActSync = initialSync.OfType<SC_ACTIVITY_SYNC>().Single();
            Assert.Contains(initialActSync.Info, i => i.Id == "activity_checkin_1");
            Assert.DoesNotContain(initialActSync.Info, i => i.Id == "activity_pristine_access_v1d2");

            // 2. GET /api/admin/activity-config returns exact schema
            var getResp = await adminHttp.GetAsync("/api/admin/activity-config");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            using (var doc = JsonDocument.Parse(await getResp.Content.ReadAsStringAsync()))
            {
                var r = doc.RootElement;
                Assert.Equal("official", r.GetProperty("mode").GetString());
                Assert.False(r.GetProperty("disable_checkin_popups").GetBoolean());
                Assert.Equal(30, r.GetProperty("mock_duration_days").GetInt32());
                Assert.True(r.GetProperty("time_range_count").GetInt32() >= 400);
                Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("server_time_utc8").GetString()));
                Assert.False(r.TryGetProperty("pushed_online_count", out _));

                var summary = r.GetProperty("summary");
                Assert.Equal(29, summary.GetProperty("total").GetInt32());
                Assert.Equal(1, summary.GetProperty("permanent").GetInt32());
                Assert.Equal(1, summary.GetProperty("blocked").GetInt32());
                Assert.Equal(2, summary.GetProperty("reflow").GetInt32());

                var activities = r.GetProperty("activities");
                Assert.Equal(29, activities.GetArrayLength());
                var first = activities[0];
                Assert.Equal("activity_checkin_1", first.GetProperty("id").GetString());
                Assert.Equal("唤醒签到", first.GetProperty("name").GetString());
                Assert.Equal(2, first.GetProperty("type").GetInt32());
                Assert.Equal(14, first.GetProperty("stages").GetInt32());
                Assert.Equal("time_activity_checkin_1", first.GetProperty("time_id").GetString());
                Assert.Equal("2025/12/9 4:00:00", first.GetProperty("open_time").GetString());
                Assert.Equal("", first.GetProperty("close_time").GetString());
                Assert.Equal("ActivityRewardRegistrationPopup", first.GetProperty("popup_panel_id").GetString());
                Assert.True(first.GetProperty("is_permanent").GetBoolean());
                Assert.False(first.GetProperty("is_v17").GetBoolean());
                Assert.False(first.GetProperty("is_broken_prefab").GetBoolean());
                Assert.True(first.GetProperty("effective_active").GetBoolean());
                Assert.Equal("permanent", first.GetProperty("effective_reason").GetString());
                Assert.Equal("auto", first.GetProperty("override").GetString());
            }

            // 3. POST /api/admin/activity-config switching to version_1_7 pushes live SC_ACTIVITY_SYNC!
            var postV17 = await PostJsonAsync(adminHttp, "/api/admin/activity-config", new
            {
                mode = "version_1_7",
                mock_duration_days = 14
            });
            Assert.Equal(HttpStatusCode.OK, postV17.StatusCode);
            using (var doc = JsonDocument.Parse(await postV17.Content.ReadAsStringAsync()))
            {
                var r = doc.RootElement;
                Assert.Equal("version_1_7", r.GetProperty("mode").GetString());
                Assert.Equal(14, r.GetProperty("mock_duration_days").GetInt32());
                Assert.Equal(1, r.GetProperty("pushed_online_count").GetInt32());
                Assert.Equal(2, r.GetProperty("summary").GetProperty("active").GetInt32());
            }

            var pushedV17 = await client.ExpectAsync<SC_ACTIVITY_SYNC>();
            Assert.Contains(pushedV17.Info, i => i.Id == "activity_checkin_1");
            Assert.Contains(pushedV17.Info, i => i.Id == "activity_checkin_sweetpie");
            Assert.DoesNotContain(pushedV17.Info, i => i.Id == "activity_pristine_access_v1d2");

            // Disk persistence inside tempAssets
            var diskPath = Path.Combine(tempAssets, "configs", "ActivityConfig.json");
            var diskCfg = JsonSerializer.Deserialize<ActivityConfigData>(await File.ReadAllTextAsync(diskPath), ReadJsonOpts);
            Assert.NotNull(diskCfg);
            Assert.Equal("version_1_7", diskCfg!.Mode);
            Assert.Equal(14, diskCfg.MockDurationDays);

            // 4. POST with disable_checkin_popups=true suppresses type=2 check-ins live
            var postNoPopup = await PostJsonAsync(adminHttp, "/api/admin/activity-config", new
            {
                disable_checkin_popups = true
            });
            Assert.Equal(HttpStatusCode.OK, postNoPopup.StatusCode);
            var pushedNoPopup = await client.ExpectAsync<SC_ACTIVITY_SYNC>();
            Assert.DoesNotContain(pushedNoPopup.Info, i => i.Typ == WorldEnergySettlementAndProfileHandlers.ActivityTypeCheckin);

            // 5. Invalid mode returns 400 BadRequest
            var badResp = await PostJsonAsync(adminHttp, "/api/admin/activity-config", new { mode = "bogus_mode" });
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

            // 6. FileSystemWatcher hot-reload from direct disk edit
            var watcherPayload = JsonSerializer.Serialize(new ActivityConfigData
            {
                Mode = ActivityConfigData.ModeCustom,
                DisableCheckinPopups = false,
                MockDurationDays = 20,
                ForceEnabledIds = ["activity_checkin_1"],
                ForceDisabledIds = [],
                BlockedBrokenPrefabIds = ["activity_pristine_access_v1d2"]
            }, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(diskPath, watcherPayload);

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (assets.ActivityConfig.Mode != ActivityConfigData.ModeCustom && DateTime.UtcNow < deadline)
                await Task.Delay(50);
            Assert.Equal(ActivityConfigData.ModeCustom, assets.ActivityConfig.Mode);
            Assert.Equal(20, assets.ActivityConfig.MockDurationDays);

            // 7. POST empty {} reloads from disk & pushes SC_ACTIVITY_SYNC to online client
            var emptyPost = await PostRawJsonAsync(adminHttp, "/api/admin/activity-config", "{}");
            Assert.Equal(HttpStatusCode.OK, emptyPost.StatusCode);
            using (var doc = JsonDocument.Parse(await emptyPost.Content.ReadAsStringAsync()))
            {
                Assert.Equal(1, doc.RootElement.GetProperty("pushed_online_count").GetInt32());
                Assert.Equal("custom", doc.RootElement.GetProperty("mode").GetString());
            }
            var pushedAfterReload = await client.ExpectAsync<SC_ACTIVITY_SYNC>();
            Assert.Contains(pushedAfterReload.Info, i => i.Id == "activity_checkin_1");

            // 8. GM terminal commands: mode, enable, broken-prefab refusal, disable, auto, reload, help
            var gmMode = await ExecGmAsync(adminHttp, uid, "activity mode official");
            Assert.True(gmMode.Ok);
            _ = await client.ExpectAsync<SC_ACTIVITY_SYNC>();

            var gmEnable = await ExecGmAsync(adminHttp, uid, "activity enable activity_checkin_lizhiyan");
            Assert.True(gmEnable.Ok);
            var pushedEnable = await client.ExpectAsync<SC_ACTIVITY_SYNC>();
            Assert.Contains(pushedEnable.Info, i => i.Id == "activity_checkin_lizhiyan");

            var gmEnableBroken = await ExecGmAsync(adminHttp, uid, "activity enable activity_pristine_access_v1d2");
            Assert.False(gmEnableBroken.Ok);
            Assert.Contains("broken_prefab", gmEnableBroken.Output, StringComparison.OrdinalIgnoreCase);

            var gmDisable = await ExecGmAsync(adminHttp, uid, "activity disable activity_checkin_1");
            Assert.True(gmDisable.Ok);
            var pushedDisable = await client.ExpectAsync<SC_ACTIVITY_SYNC>();
            Assert.DoesNotContain(pushedDisable.Info, i => i.Id == "activity_checkin_1");

            var gmAuto = await ExecGmAsync(adminHttp, uid, "activity auto activity_checkin_1");
            Assert.True(gmAuto.Ok);
            var pushedAuto = await client.ExpectAsync<SC_ACTIVITY_SYNC>();
            Assert.Contains(pushedAuto.Info, i => i.Id == "activity_checkin_1");

            var gmReload = await ExecGmAsync(adminHttp, uid, "activity reload");
            Assert.True(gmReload.Ok);
            _ = await client.ExpectAsync<SC_ACTIVITY_SYNC>();

            var gmHelp = await ExecGmAsync(adminHttp, uid, "help");
            Assert.True(gmHelp.Ok);
            Assert.Contains("activity mode", gmHelp.Output, StringComparison.Ordinal);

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

    private static async Task<GmCommandResult> ExecGmAsync(HttpClient adminHttp, string uid, string command)
    {
        var resp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/gm", new { command });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return new GmCommandResult(
            doc.RootElement.GetProperty("ok").GetBoolean(),
            doc.RootElement.GetProperty("output").GetString() ?? "");
    }

    private static Task<HttpResponseMessage> PostJsonAsync<T>(HttpClient http, string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return http.PostAsync(path, content);
    }

    private static Task<HttpResponseMessage> PostRawJsonAsync(HttpClient http, string path, string rawJson)
    {
        var content = new StringContent(rawJson, Encoding.UTF8, "application/json");
        return http.PostAsync(path, content);
    }

    private static (int ConfPort, int GamePort, int AdminPort) ReserveDistinctPorts()
    {
        static int NextFreePort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }

        var p1 = NextFreePort();
        int p2;
        do { p2 = NextFreePort(); } while (p2 == p1);
        int p3;
        do { p3 = NextFreePort(); } while (p3 == p1 || p3 == p2);
        return (p1, p2, p3);
    }
}
