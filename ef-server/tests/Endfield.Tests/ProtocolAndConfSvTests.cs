using System.Net;
using System.Text;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.ConfSv;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Xunit;

namespace Endfield.Tests;

public sealed class ProtocolAndConfSvTests
{
    [Fact]
    public void Crc32_MatchesStandardIeeeVector()
    {
        var crc = Crc32Ieee.Compute(Encoding.ASCII.GetBytes("123456789"));
        Assert.Equal(0xCBF43926u, crc);
    }

    [Fact]
    public void MessageRegistry_MapsExpectedCsAndScCounts()
    {
        Assert.True(MessageRegistry.CsCount >= 400, $"Expected >= 400 CS messages, got {MessageRegistry.CsCount}");
        Assert.True(MessageRegistry.ScCount >= 650, $"Expected >= 650 SC messages, got {MessageRegistry.ScCount}");
        Assert.Equal((int)CSMessageID.CsLogin, MessageRegistry.GetCsMessageId<CS_LOGIN>());
        Assert.Equal((int)SCMessageID.ScLogin, MessageRegistry.GetScMessageId<SC_LOGIN>());
        Assert.Equal((int)SCMessageID.ScGachaSync, MessageRegistry.GetScMessageId<SC_GACHA_SYNC>());
    }

    [Fact]
    public void CanaryCrypto_RoundTripsCnAndGlobalKeys()
    {
        const string sample = "{\"enableHotUpdate\":true,\"mockLogin\":true}";

        var cnB64 = CanaryCrypto.EncryptToBase64(sample, CanaryCrypto.CnConfigKey);
        Assert.Equal(sample, CanaryCrypto.DecryptFromBase64(cnB64, CanaryCrypto.CnConfigKey));

        var globalB64 = CanaryCrypto.EncryptToBase64(sample, CanaryCrypto.GlobalConfigKey);
        Assert.Equal(sample, CanaryCrypto.DecryptFromBase64(globalB64, CanaryCrypto.GlobalConfigKey));
    }

    [Fact]
    public async Task ConfSv_AllFourRoutes_AndRealAesDecryption()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("confsv");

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

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{confPort}") };

            // 1. /api/game/get_latest
            var latestResp = await http.GetAsync("/api/game/get_latest");
            Assert.Equal(HttpStatusCode.OK, latestResp.StatusCode);
            using (var doc = JsonDocument.Parse(await latestResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("1.7.2", doc.RootElement.GetProperty("version").GetString());
                Assert.Equal("1.7.2", doc.RootElement.GetProperty("request_version").GetString());
            }

            // 2. /api/game/get_latest_resources
            var resResp = await http.GetAsync("/api/game/get_latest_resources");
            Assert.Equal(HttpStatusCode.OK, resResp.StatusCode);
            using (var doc = JsonDocument.Parse(await resResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("initial_12641590-7_main_12641590-7", doc.RootElement.GetProperty("res_version").GetString());
            }

            // 3. /get_server_list
            var listResp = await http.GetAsync("/get_server_list");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            using (var doc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
            {
                var first = doc.RootElement.GetProperty("servers")[0];
                Assert.Equal("127.0.0.1", first.GetProperty("addr").GetString());
                Assert.Equal(gamePort, first.GetProperty("port").GetInt32());
            }

            // 4. /api/remote_config/v2/canary (CN appId=3 & Global appId=1003)
            foreach (var (appId, key) in new[] { ("3", CanaryCrypto.CnConfigKey), ("1003", CanaryCrypto.GlobalConfigKey) })
            {
                var gameCfgResp = await http.GetAsync($"/api/remote_config/v2/canary?appId={appId}&configName=game_config");
                Assert.Equal(HttpStatusCode.OK, gameCfgResp.StatusCode);
                var decryptedGame = CanaryCrypto.DecryptFromBase64(await gameCfgResp.Content.ReadAsStringAsync(), key);
                using (var doc = JsonDocument.Parse(decryptedGame))
                {
                    Assert.True(doc.RootElement.GetProperty("enableHotUpdate").GetBoolean());
                    Assert.True(doc.RootElement.GetProperty("mockLogin").GetBoolean());
                }

                var netCfgResp = await http.GetAsync($"/api/remote_config/v2/canary?appId={appId}&configName=network_config");
                Assert.Equal(HttpStatusCode.OK, netCfgResp.StatusCode);
                var decryptedNet = CanaryCrypto.DecryptFromBase64(await netCfgResp.Content.ReadAsStringAsync(), key);
                using (var doc = JsonDocument.Parse(decryptedNet))
                {
                    Assert.Equal("https://launcher.gryphline.com", doc.RootElement.GetProperty("launcherurl").GetString());
                }
            }

            // Invalid canary parameters -> 400
            var badApp = await http.GetAsync("/api/remote_config/v2/canary?appId=999&configName=game_config");
            Assert.Equal(HttpStatusCode.BadRequest, badApp.StatusCode);

            var badCfg = await http.GetAsync("/api/remote_config/v2/canary?appId=3&configName=unknown");
            Assert.Equal(HttpStatusCode.BadRequest, badCfg.StatusCode);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }
}
