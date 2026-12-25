using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server.Storage;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Spawns a REAL separate Endfield.Server child OS process, performs full gameplay mutations,
/// terminates the process completely, spawns a brand new process against the same --store-dir,
/// and verifies every mutated field is restored accurately from readable JSON storage.
/// </summary>
public sealed class RealProcessRestartTests
{
    [Fact]
    public async Task RealProcessRestart_PersistsTeamsSceneAndDualPoolGachaState()
    {
        var efRoot = TestPaths.FindEfServerRoot();
#if DEBUG
        var preferredConfig = "Debug";
        var fallbackConfig = "Release";
#else
        var preferredConfig = "Release";
        var fallbackConfig = "Debug";
#endif
        var serverDll = Path.Combine(efRoot, "src", "Endfield.Server", "bin", preferredConfig, "net9.0", "Endfield.Server.dll");
        if (!File.Exists(serverDll))
            serverDll = Path.Combine(efRoot, "src", "Endfield.Server", "bin", fallbackConfig, "net9.0", "Endfield.Server.dll");
        Assert.True(File.Exists(serverDll), $"Endfield.Server.dll not found at {serverDll}");

        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("restart_proc");
        const string uid = "persist777";

        try
        {
            List<ulong> expectedTeam2Chars;
            ulong expectedTeam2Leader;
            string expectedTeam2Name;
            int expectedLevelId;
            float expectedPosX, expectedPosZ;
            string charPoolId, wpnPoolId;
            int expectedCharPulls, expectedCharSoftPity, expectedCharHardPity, expectedCharStar6, expectedCharUp;
            int expectedWpnPulls, expectedWpnSoftPity, expectedWpnHardPity, expectedWpnStar6, expectedWpnUp;
            int expectedWeaponCount;

            // --- Phase 1: Start Process #1, mutate state, stop Process #1 ---
            using (var proc1 = StartServerProcess(serverDll, confPort, gamePort, storeDir))
            {
                try
                {
                    await WaitForPortAsync("127.0.0.1", gamePort, proc1, TimeSpan.FromSeconds(15));
                    await WaitForPortAsync("127.0.0.1", confPort, proc1, TimeSpan.FromSeconds(10));

                    await using var c1 = new HeadlessClient();
                    await c1.ConnectAsync("127.0.0.1", gamePort);
                    var sync1 = await c1.LoginAndCollectInitialSyncAsync(uid);

                    var bag1 = sync1.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                    var item1 = sync1.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                    var gacha1 = sync1.OfType<SC_GACHA_SYNC>().Single();
                    var initialWeaponCount = item1.Depot[1].InstList.Count;

                    // Pick 4 distinct characters for Team 3 (index 2)
                    expectedTeam2Chars = bag1.CharInfo.Skip(4).Take(4).Select(c => c.Objid).ToList();
                    expectedTeam2Leader = expectedTeam2Chars[2];

                    var setTeam = new CS_CHAR_BAG_SET_TEAM { TeamIndex = 2, LeaderId = expectedTeam2Leader };
                    setTeam.CharTeam.AddRange(expectedTeam2Chars);
                    await c1.SendAsync(setTeam);
                    await c1.ExpectAsync<SC_CHAR_BAG_SET_TEAM>();

                    await c1.SendAsync(new CS_CHAR_BAG_SET_TEAM_NAME { TeamIndex = 2, TeamName = "测试三队Alpha" });
                    var renamed = await c1.ExpectAsync<SC_CHAR_BAG_SET_TEAM_NAME>();
                    expectedTeam2Name = renamed.TeamName;

                    await c1.SendAsync(new CS_CHAR_BAG_SET_CURR_TEAM_INDEX { TeamIndex = 2, LeaderId = expectedTeam2Leader });
                    await c1.ExpectAsync<SC_CHAR_BAG_SET_CURR_TEAM_INDEX>();
                    var selfScene = await c1.ExpectAsync<SC_SELF_SCENE_INFO>();
                    expectedLevelId = selfScene.SceneNumId;

                    // Move leader to specific coordinates
                    expectedPosX = 111.25f;
                    expectedPosZ = -222.75f;
                    await c1.SendAsync(new CS_MOVE_OBJECT_MOVE
                    {
                        MoveInfo =
                        {
                            new MOVE_OBJECT_MOVE_INFO
                            {
                                Objid = expectedTeam2Leader,
                                SceneNumId = expectedLevelId,
                                MotionInfo = new MOTION_INFO
                                {
                                    Position = new VECTOR { X = expectedPosX, Y = 55.5f, Z = expectedPosZ },
                                    Rotation = new VECTOR { X = 0f, Y = 45f, Z = 0f },
                                    State = MOTION_STATE.MotionWalk
                                }
                            }
                        }
                    });

                    // Pull 10x char + 10x weapon
                    charPoolId = gacha1.CharGachaPool.GachaPoolInfos[0].GachaPoolId;
                    wpnPoolId = gacha1.WeaponGachaPool.GachaPoolInfos[0].GachaPoolId;

                    await c1.SendAsync(new CS_GACHA_TEN_PULL_REQ { GachaType = 0, GachaPoolId = charPoolId });
                    await c1.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var charRole = (await c1.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>()).GachaPoolRoleData;
                    expectedCharPulls = charRole.TotalPullCount;
                    expectedCharSoftPity = charRole.SoftGuaranteeProgress;
                    expectedCharHardPity = charRole.HardGuaranteeProgress;
                    expectedCharStar6 = charRole.Star6GotCount;
                    expectedCharUp = charRole.UpGotCount;

                    await c1.SendAsync(new CS_GACHA_TEN_PULL_REQ { GachaType = 1, GachaPoolId = wpnPoolId });
                    await c1.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var wpnRole = (await c1.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>()).GachaPoolRoleData;
                    expectedWpnPulls = wpnRole.TotalPullCount;
                    expectedWpnSoftPity = wpnRole.SoftGuaranteeProgress;
                    expectedWpnHardPity = wpnRole.HardGuaranteeProgress;
                    expectedWpnStar6 = wpnRole.Star6GotCount;
                    expectedWpnUp = wpnRole.UpGotCount;

                    expectedWeaponCount = initialWeaponCount + 10;

                    // Sync flush to ensure all server saves completed before killing process
                    await c1.SendAsync(new CS_FLUSH_SYNC { ClientTs = 99999 });
                    await c1.ExpectAsync<SC_FLUSH_SYNC>();
                }
                finally
                {
                    StopProcess(proc1);
                }
            }

            // Verify readable JSON save exists on disk
            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            Assert.True(File.Exists(savePath), $"Expected save file at {savePath}");
            using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(savePath)))
            {
                Assert.Equal(PlayerSaveData.CurrentSchemaVersion, doc.RootElement.GetProperty("schemaVersion").GetInt32());
                Assert.Equal(uid, doc.RootElement.GetProperty("uid").GetString());
            }

            // --- Phase 2: Start Process #2 against same --store-dir and verify full restoration ---
            using (var proc2 = StartServerProcess(serverDll, confPort, gamePort, storeDir))
            {
                try
                {
                    await WaitForPortAsync("127.0.0.1", gamePort, proc2, TimeSpan.FromSeconds(15));

                    await using var c2 = new HeadlessClient();
                    await c2.ConnectAsync("127.0.0.1", gamePort);
                    var sync2 = await c2.LoginAndCollectInitialSyncAsync(uid);

                    var bag2 = sync2.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                    Assert.Equal(2, bag2.CurrTeamIndex);
                    Assert.Equal(7, bag2.TeamInfo.Count);
                    Assert.Equal(expectedTeam2Name, bag2.TeamInfo[2].TeamName);
                    Assert.Equal(expectedTeam2Leader, bag2.TeamInfo[2].Leaderid);
                    Assert.Equal(expectedTeam2Chars, bag2.TeamInfo[2].CharTeam.ToList());

                    var enter2 = sync2.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                    Assert.Equal(expectedLevelId, enter2.SceneNumId);
                    Assert.Equal(expectedPosX, enter2.Position.X, 3);
                    Assert.Equal(expectedPosZ, enter2.Position.Z, 3);

                    var item2 = sync2.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                    Assert.Equal(expectedWeaponCount, item2.Depot[1].InstList.Count);

                    var gacha2 = sync2.OfType<SC_GACHA_SYNC>().Single();
                    var restoredChar = gacha2.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == charPoolId);
                    Assert.Equal(expectedCharPulls, restoredChar.TotalPullCount);
                    Assert.Equal(expectedCharSoftPity, restoredChar.SoftGuaranteeProgress);
                    Assert.Equal(expectedCharHardPity, restoredChar.HardGuaranteeProgress);
                    Assert.Equal(expectedCharStar6, restoredChar.Star6GotCount);
                    Assert.Equal(expectedCharUp, restoredChar.UpGotCount);

                    var restoredWpn = gacha2.WeaponGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == wpnPoolId);
                    Assert.Equal(expectedWpnPulls, restoredWpn.TotalPullCount);
                    Assert.Equal(expectedWpnSoftPity, restoredWpn.SoftGuaranteeProgress);
                    Assert.Equal(expectedWpnHardPity, restoredWpn.HardGuaranteeProgress);
                    Assert.Equal(expectedWpnStar6, restoredWpn.Star6GotCount);
                    Assert.Equal(expectedWpnUp, restoredWpn.UpGotCount);
                }
                finally
                {
                    StopProcess(proc2);
                }
            }
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    private static Process StartServerProcess(string serverDll, int confPort, int gamePort, string storeDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{serverDll}\" --conf-addr 127.0.0.1:{confPort} --game-addr 127.0.0.1:{gamePort} --assets-dir \"{TestPaths.AssetsDir}\" --store-dir \"{storeDir}\" --no-hot-reload --no-admin",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Endfield.Server process.");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return proc;
    }

    private static void StopProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private static async Task WaitForPortAsync(string host, int port, Process proc, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
                throw new InvalidOperationException($"Server process exited early with code {proc.ExitCode}.");

            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(host, port);
                return;
            }
            catch
            {
                await Task.Delay(100);
            }
        }
        throw new TimeoutException($"Timed out waiting for {host}:{port}.");
    }
}
