using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

public sealed class Batch5ScriptsAndP2Tests
{
    private static ServerOptions CreateOptions(int confPort, int gamePort, int adminPort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AdminAddr = $"127.0.0.1:{adminPort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = true
    };

    private static (int ConfPort, int GamePort, int AdminPort) ReserveThreePorts()
    {
        using var l1 = new TcpListener(IPAddress.Loopback, 0);
        using var l2 = new TcpListener(IPAddress.Loopback, 0);
        using var l3 = new TcpListener(IPAddress.Loopback, 0);
        l1.Start();
        l2.Start();
        l3.Start();
        return (
            ((IPEndPoint)l1.LocalEndpoint).Port,
            ((IPEndPoint)l2.LocalEndpoint).Port,
            ((IPEndPoint)l3.LocalEndpoint).Port);
    }

    private static void CleanupDir(string dir)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
        }
    }

    [Fact]
    public async Task P1_32_TrainerMutatingEndpoints_Return409WhenMultiplePlayersOnlineWithoutUid()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch5_p1_32");

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            await using var alice = new HeadlessClient();
            await alice.ConnectAsync("127.0.0.1", gamePort);
            _ = await alice.LoginAndCollectInitialSyncAsync("b5alice1");

            await using var bob = new HeadlessClient();
            await bob.ConnectAsync("127.0.0.1", gamePort);
            _ = await bob.LoginAndCollectInitialSyncAsync("b5bob01");

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };
            var postNoUid = await http.PostAsJsonAsync("/api/admin/trainer/state", new { godMode = true });
            Assert.Equal(HttpStatusCode.Conflict, postNoUid.StatusCode);

            var killNoUid = await http.PostAsJsonAsync("/api/admin/trainer/kill-nearby", new { radius = 20 });
            Assert.Equal(HttpStatusCode.Conflict, killNoUid.StatusCode);

            var postWithUid = await http.PostAsJsonAsync("/api/admin/trainer/state", new { uid = "b5alice1", godMode = true });
            Assert.Equal(HttpStatusCode.OK, postWithUid.StatusCode);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task P2_01_03_04_05_06_07_09_ShopPeriod_StatParam_InnPauseAndTopic_Tower_BusLine_MonthlyCard()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch5_p2_logic");
        const string uid = "b5logic1";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            // P2-01: Daily limit period key resets on new UTC day.
            var dailyGoods = new ShopGoodsEntry("daily_test", "shop", "item_gold", 10, 1.0, "rew", 1, 1, 1);
            var shop = new PlayerShopData
            {
                PurchasedCounts = new Dictionary<string, int> { ["daily_test"] = 1 },
                PurchasedPeriods = new Dictionary<string, string> { ["daily_test"] = "2020-01-01" }
            };
            Assert.Equal(0, ItemBagAndShopHandlers.GetEffectivePurchasedCount(shop, dailyGoods, DateTimeOffset.UtcNow));
            shop.PurchasedPeriods["daily_test"] = ItemBagAndShopHandlers.GetShopLimitPeriodKey(1, DateTimeOffset.UtcNow);
            Assert.Equal(1, ItemBagAndShopHandlers.GetEffectivePurchasedCount(shop, dailyGoods, DateTimeOffset.UtcNow));

            // P2-04: inn_management_topic_id resolves string topic ID to numeric ID.
            Assert.Equal(10, InnManagementHandlers.ResolveTopicNumId("inn_topic_1", assets));

            // P2-05: Inn paused duration is excluded from progress elapsed time.
            var innGame = new InnActiveGameState
            {
                InGame = true,
                StartTs = 1_000_000_000L,
                Paused = true,
                PausedAtMs = 1_000_000_000_000L + 5_000L,
                AccumulatedPausedMs = 2_000L
            };
            var prog = InnManagementHandlers.BuildProgressValue(innGame, 1_000_000_000_000L + 20_000L);
            Assert.Equal(3_000L, prog.V);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            _ = await client.LoginAndCollectInitialSyncAsync(uid);

            // P2-03: Stat (Type, Param) persists distinct values across sync.
            await client.SendAsync(new CS_STAT_REQ_SET_STAT { Type = 77, Param = 3, Value = 42 });
            _ = await client.ExpectAsync<SC_SYNC_STAT>();
            await client.SendAsync(new CS_STAT_REQ_SET_STAT { Type = 77, Param = 9, Value = 99 });
            _ = await client.ExpectAsync<SC_SYNC_STAT>();
            var statPlayer = await store.LoadIfExistsAsync(uid, assets);
            var statSync = ProfileSnsWikiAndSystemHandlers.BuildStatSync(statPlayer!);
            Assert.Contains(statSync.StatsInfo, s => s.Type == 77 && s.Param == 3 && s.Value == 42);
            Assert.Contains(statSync.StatsInfo, s => s.Type == 77 && s.Param == 9 && s.Value == 99);

            // P2-06: Season tower group record stores and syncs BestStars & CompleteTs.
            statPlayer!.Dungeon.SeasonTowerRecords["1:tower_grp_test"] = new SeasonTowerGroupRecord
            {
                SeasonId = 1,
                GroupId = "tower_grp_test",
                BestStars = 3,
                CompleteTs = 1_700_000_123L
            };
            var towerSync = SceneScriptsAndDungeonExtrasHandlers.BuildSeasonTowerSyncMessage(statPlayer);
            Assert.Contains(towerSync.AchieveInfos, a => a.GameGroupId == "tower_grp_test" && a.BestStars == 3 && a.PassTs == 1_700_000_123L);
            Assert.Equal(3, towerSync.SeasonBestStars);

            // P2-07: Factory panel store action 5114 unlocks bus line without rejecting.
            var busGood = assets.Extracted.FactoryPanelStores.Values.FirstOrDefault(g => g.Actions?.Contains(5114) == true);
            Assert.NotNull(busGood);
            var sessions = app.Services.GetRequiredService<Endfield.Server.Network.SessionRegistry>();
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            liveCtx!.Player.Factory.PurchasedPanelStoreGoods.Remove(busGood!.Id);
            if (!string.IsNullOrWhiteSpace(busGood.CurrencyType))
                liveCtx.Player.Wallet[busGood.CurrencyType] = Math.Max(liveCtx.Player.Wallet.GetValueOrDefault(busGood.CurrencyType), busGood.Cost + 10_000L);
            await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = busGood.Id });
            var panelMod = await client.ExpectAsync<SC_FACTORY_MODIFY_PANEL_STORE>();
            Assert.Contains(panelMod.Goods, g => g.Id == busGood.Id);
            var afterBus = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotEmpty(afterBus!.Factory.UnlockedBusLines);

            // P2-09: Monthly card confirm rejects forged unrecorded TargetRewardTs.
            var forgedTs = 1_999_999_999;
            await client.SendAsync(new CS_MONTHLYCARD_CONFIRM_REWARD { TargetRewardTs = forgedTs });
            var mcResp = await client.ExpectAsync<SC_MONTHLYCARD_SYNC>();
            Assert.DoesNotContain(mcResp.LastRewardRecords, r => r.RewardTs == forgedTs);
            Assert.NotEqual(forgedTs, mcResp.LastRewardTs);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }
}
