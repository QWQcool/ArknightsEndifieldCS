using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Endfield.Launcher.Core;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Admin;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

public sealed class Batch6StabilityRegressionTests
{
    private static ulong _pingSeq = 600_000;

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

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(HeadlessClient client)
    {
        var token = Interlocked.Increment(ref _pingSeq);
        await client.SendAsync(new CS_PING { ClientTs = token });
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            var item = await client.ReadNextAsync(deadline - DateTime.UtcNow);
            if (item is null)
                throw new InvalidOperationException("Disconnected while draining packets.");
            collected.Add(item.Value.Message);
            if (item.Value.Message is SC_PING ping && ping.ClientTs == token)
                return collected;
        }
        throw new TimeoutException("Timed out waiting for SC_PING barrier.");
    }

    private static void CleanupDir(string dir)
    {
        if (!Directory.Exists(dir))
            return;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                // Safely remove reparse points (junctions) without recursing into targets.
                var stack = new Stack<string>();
                stack.Push(dir);
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    foreach (var sub in Directory.GetDirectories(cur))
                    {
                        var info = new DirectoryInfo(sub);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            Directory.Delete(sub, recursive: false);
                        }
                        else
                        {
                            stack.Push(sub);
                        }
                    }
                }

                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static bool TryCreateJunction(string linkPath, string targetPath)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc is null)
            return false;
        proc.WaitForExit(5000);
        return proc.ExitCode == 0 && Directory.Exists(linkPath);
    }

    // =========================================================================
    // 1. Chaos / Concurrency stress test (20Hz TCP + concurrent HTTP Trainer/Admin/GM)
    // =========================================================================

    [Fact]
    public async Task Chaos_Concurrent20HzTcpAndHttpTrainerAndGmWallet_ZeroErrorsAndExactPersistedTotals()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_chaos");
        const string uid = "b6chaos01";
        const int goldMutations = 25;
        const long goldDelta = 100L;
        const int diamondMutations = 15;
        const long diamondDelta = 50L;

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterScene = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            var walletBefore = sync.OfType<SC_SYNC_WALLET>().Single().MoneyList.ToDictionary(m => m.Id, m => m.Amount);
            var initialGold = walletBefore.GetValueOrDefault("item_gold");
            var initialDiamond = walletBefore.GetValueOrDefault("item_diamond");

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var sceneMsgs = await DrainWithPingBarrierAsync(client);
            var selfScene = sceneMsgs.OfType<SC_SELF_SCENE_INFO>().Last();
            var leaderId = selfScene.TeamInfo.CurLeaderId;

            // Prepare team 1 including leaderId so leaderId stays spawned across team 0 <-> team 1 switches.
            var teamChars = new[] { leaderId }
                .Concat(charBag.CharInfo.Select(c => c.Objid).Where(id => id != leaderId))
                .Take(Math.Min(4, charBag.CharInfo.Count))
                .ToList();
            Assert.NotEmpty(teamChars);
            var setTeam1 = new CS_CHAR_BAG_SET_TEAM { TeamIndex = 1, LeaderId = teamChars[0] };
            setTeam1.CharTeam.AddRange(teamChars);
            await client.SendAsync(setTeam1);
            await DrainWithPingBarrierAsync(client);

            var activeMissionId = sync.OfType<SC_SYNC_ALL_MISSION>().FirstOrDefault()?.Missions.Keys.FirstOrDefault() ?? "e1m1";

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };
            var errors = new ConcurrentQueue<string>();
            var http500Count = 0;
            var statePolls = 0;
            var espPolls = 0;
            var exportPolls = 0;
            var tcpSentFrames = 0;
            var tcpReadFrames = 0;

            using var chaosCts = new CancellationTokenSource();
            var finalPingToken = Interlocked.Increment(ref _pingSeq);
            var sawFinalFlush = false;
            var readerTask = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var item = await client.ReadNextAsync(TimeSpan.FromSeconds(10));
                        if (item is null)
                        {
                            errors.Enqueue("TCP client unexpectedly disconnected during chaos test.");
                            return;
                        }
                        Interlocked.Increment(ref tcpReadFrames);
                        if (item.Value.Message is SC_FLUSH_SYNC flush && flush.ClientTs == 999_111)
                            sawFinalFlush = true;
                        if (item.Value.Message is SC_PING ping && ping.ClientTs == finalPingToken)
                            return;
                    }
                }
                catch (Exception ex)
                {
                    errors.Enqueue($"TCP reader error: {ex.GetType().Name}: {ex.Message}");
                }
            });

            // Concurrent HTTP pollers: Trainer state, ESP entities, Admin details/export
            var statePollTask = Task.Run(async () =>
            {
                while (!chaosCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        using var resp = await http.GetAsync($"/api/admin/trainer/state?uid={uid}", chaosCts.Token);
                        var body = await resp.Content.ReadAsStringAsync(chaosCts.Token);
                        if ((int)resp.StatusCode >= 500 || !resp.IsSuccessStatusCode)
                        {
                            if ((int)resp.StatusCode >= 500) Interlocked.Increment(ref http500Count);
                            errors.Enqueue($"GET /trainer/state HTTP {(int)resp.StatusCode}: {body}");
                        }
                        else
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (!doc.RootElement.GetProperty("ok").GetBoolean())
                                errors.Enqueue($"GET /trainer/state ok=false: {body}");
                        }
                        Interlocked.Increment(ref statePolls);
                        await Task.Delay(30, chaosCts.Token);
                    }
                    catch (OperationCanceledException) when (chaosCts.Token.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        errors.Enqueue($"GET /trainer/state exception: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            });

            var espPollTask = Task.Run(async () =>
            {
                while (!chaosCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        using var resp = await http.GetAsync(
                            $"/api/admin/trainer/esp-entities?uid={uid}&categories=chest,enemy,teleport&detail=marks&limit=200",
                            chaosCts.Token);
                        var body = await resp.Content.ReadAsStringAsync(chaosCts.Token);
                        if ((int)resp.StatusCode >= 500 || !resp.IsSuccessStatusCode)
                        {
                            if ((int)resp.StatusCode >= 500) Interlocked.Increment(ref http500Count);
                            errors.Enqueue($"GET /trainer/esp-entities HTTP {(int)resp.StatusCode}: {body}");
                        }
                        else
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (!doc.RootElement.GetProperty("ok").GetBoolean())
                                errors.Enqueue($"GET /trainer/esp-entities ok=false: {body}");
                        }
                        Interlocked.Increment(ref espPolls);
                        await Task.Delay(35, chaosCts.Token);
                    }
                    catch (OperationCanceledException) when (chaosCts.Token.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        errors.Enqueue($"GET /trainer/esp-entities exception: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            });

            var adminExportTask = Task.Run(async () =>
            {
                while (!chaosCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        using var detailsResp = await http.GetAsync($"/api/admin/players/{uid}", chaosCts.Token);
                        if ((int)detailsResp.StatusCode >= 500 || !detailsResp.IsSuccessStatusCode)
                        {
                            if ((int)detailsResp.StatusCode >= 500) Interlocked.Increment(ref http500Count);
                            errors.Enqueue($"GET /players/{uid} HTTP {(int)detailsResp.StatusCode}");
                        }

                        using var exportResp = await http.GetAsync($"/api/admin/players/{uid}/export", chaosCts.Token);
                        if ((int)exportResp.StatusCode >= 500 || !exportResp.IsSuccessStatusCode)
                        {
                            if ((int)exportResp.StatusCode >= 500) Interlocked.Increment(ref http500Count);
                            errors.Enqueue($"GET /players/{uid}/export HTTP {(int)exportResp.StatusCode}");
                        }

                        Interlocked.Increment(ref exportPolls);
                        await Task.Delay(45, chaosCts.Token);
                    }
                    catch (OperationCanceledException) when (chaosCts.Token.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        errors.Enqueue($"GET /players/{uid} exception: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            });

            // Concurrent GM wallet writers (exact totals asserted after completion)
            var gmGoldTask = Task.Run(async () =>
            {
                for (var i = 0; i < goldMutations; i++)
                {
                    try
                    {
                        using var resp = await http.PostAsJsonAsync(
                            $"/api/admin/players/{uid}/gm",
                            new { command = $"money item_gold +{goldDelta}" });
                        var body = await resp.Content.ReadAsStringAsync();
                        if ((int)resp.StatusCode >= 500 || !resp.IsSuccessStatusCode)
                        {
                            if ((int)resp.StatusCode >= 500) Interlocked.Increment(ref http500Count);
                            errors.Enqueue($"GM gold #{i} HTTP {(int)resp.StatusCode}: {body}");
                        }
                        else
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (!doc.RootElement.GetProperty("ok").GetBoolean())
                                errors.Enqueue($"GM gold #{i} ok=false: {body}");
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Enqueue($"GM gold #{i} exception: {ex.GetType().Name}: {ex.Message}");
                    }
                    await Task.Delay(40);
                }
            });

            var gmDiamondTask = Task.Run(async () =>
            {
                for (var i = 0; i < diamondMutations; i++)
                {
                    try
                    {
                        using var resp = await http.PostAsJsonAsync(
                            $"/api/admin/players/{uid}/gm",
                            new { command = $"money item_diamond +{diamondDelta}" });
                        var body = await resp.Content.ReadAsStringAsync();
                        if ((int)resp.StatusCode >= 500 || !resp.IsSuccessStatusCode)
                        {
                            if ((int)resp.StatusCode >= 500) Interlocked.Increment(ref http500Count);
                            errors.Enqueue($"GM diamond #{i} HTTP {(int)resp.StatusCode}: {body}");
                        }
                        else
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (!doc.RootElement.GetProperty("ok").GetBoolean())
                                errors.Enqueue($"GM diamond #{i} ok=false: {body}");
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Enqueue($"GM diamond #{i} exception: {ex.GetType().Name}: {ex.Message}");
                    }
                    await Task.Delay(55);
                }
            });

            // 20Hz TCP writer: movement + battle HP/SP + team switch + mission track + client var
            float finalX = 0f, finalY = 0f, finalZ = 0f;
            var tcpWriterTask = Task.Run(async () =>
            {
                var battleSeq = 1;
                for (var tick = 1; tick <= 60; tick++)
                {
                    finalX = 10f + tick * 1.5f;
                    finalY = 8f;
                    finalZ = -20f - tick * 0.5f;

                    await client.SendAsync(new CS_MOVE_OBJECT_MOVE
                    {
                        MoveInfo =
                        {
                            new MOVE_OBJECT_MOVE_INFO
                            {
                                Objid = leaderId,
                                SceneNumId = enterScene.SceneNumId,
                                MotionInfo = new MOTION_INFO
                                {
                                    Position = new VECTOR { X = finalX, Y = finalY, Z = finalZ },
                                    Rotation = new VECTOR { X = 0f, Y = (tick * 15) % 360, Z = 0f },
                                    State = MOTION_STATE.MotionWalk
                                }
                            }
                        }
                    });
                    Interlocked.Increment(ref tcpSentFrames);

                    await client.SendAsync(new CS_BATTLE_OP
                    {
                        ClientData = new BATTLE_CLIENT_DATA
                        {
                            OpList =
                            {
                                new BATTLE_CLIENT_OP_DATA
                                {
                                    OwnerId = leaderId,
                                    OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                                    SeqId = battleSeq++,
                                    EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                                    {
                                        EntityInstId = leaderId,
                                        ModifyType = VALUE_MODIFY_TYPE.Hp,
                                        Value = 100.0 + (tick % 50)
                                    }
                                },
                                new BATTLE_CLIENT_OP_DATA
                                {
                                    OwnerId = leaderId,
                                    OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                                    SeqId = battleSeq++,
                                    EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                                    {
                                        EntityInstId = leaderId,
                                        ModifyType = VALUE_MODIFY_TYPE.Usp,
                                        Value = 25.0 + (tick % 60)
                                    }
                                }
                            }
                        }
                    });
                    Interlocked.Increment(ref tcpSentFrames);

                    if (tick % 6 == 0)
                    {
                        var nextTeamIdx = (tick / 6) % 2;
                        await client.SendAsync(new CS_CHAR_BAG_SET_CURR_TEAM_INDEX
                        {
                            TeamIndex = nextTeamIdx,
                            LeaderId = teamChars[0]
                        });
                        await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_NAME
                        {
                            TeamIndex = 1,
                            TeamName = $"T{tick}"
                        });
                        Interlocked.Add(ref tcpSentFrames, 2);
                    }

                    if (tick % 8 == 0)
                    {
                        if ((tick / 8) % 2 == 0)
                            await client.SendAsync(new CS_TRACK_MISSION { MissionId = activeMissionId });
                        else
                            await client.SendAsync(new CS_STOP_TRACKING_MISSION());
                        Interlocked.Increment(ref tcpSentFrames);
                    }

                    if (tick % 5 == 0)
                    {
                        await client.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR { Key = 80000 + tick, Value = tick * 10 });
                        Interlocked.Increment(ref tcpSentFrames);
                    }

                    await Task.Delay(50); // 20Hz
                }
            });

            await Task.WhenAll(tcpWriterTask, gmGoldTask, gmDiamondTask);
            chaosCts.Cancel();
            await Task.WhenAll(statePollTask, espPollTask, adminExportTask);

            // Prove exact same TCP session is still alive, flush final state, and stop reader cleanly on barrier.
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 999_111 });
            await client.SendAsync(new CS_PING { ClientTs = finalPingToken });
            await readerTask;
            Assert.True(sawFinalFlush, "Expected SC_FLUSH_SYNC response on live chaos session.");

            Assert.Equal(0, http500Count);
            Assert.True(errors.IsEmpty, $"Chaos errors ({errors.Count}):\n" + string.Join("\n", errors.Take(15)));
            Assert.True(statePolls >= 10, $"Expected >=10 trainer state polls, got {statePolls}");
            Assert.True(espPolls >= 10, $"Expected >=10 ESP polls, got {espPolls}");
            Assert.True(exportPolls >= 5, $"Expected >=5 admin detail/export polls, got {exportPolls}");
            Assert.True(tcpSentFrames >= 120, $"Expected >=120 TCP frames sent, got {tcpSentFrames}");
            Assert.True(tcpReadFrames > 0, "Expected TCP SC packets received during chaos run.");

            var persisted = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(persisted);
            Assert.Equal(initialGold + goldMutations * goldDelta, persisted!.Wallet.GetValueOrDefault("item_gold"));
            Assert.Equal(initialDiamond + diamondMutations * diamondDelta, persisted.Wallet.GetValueOrDefault("item_diamond"));
            Assert.Equal(finalX, persisted.Scene.Position[0], 2);
            Assert.Equal(finalY, persisted.Scene.Position[1], 2);
            Assert.Equal(finalZ, persisted.Scene.Position[2], 2);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    // =========================================================================
    // 2. Duplicate login handoff & graceful POST /api/admin/shutdown persistence
    // =========================================================================

    [Fact]
    public async Task DuplicateLoginSwap_AndGracefulAdminShutdown_PersistUnsavedThrottledProgress()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_duplogin_shutdown");
        const string uid = "b6handoff1";

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

            using var confHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{confPort}") };
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            // Port isolation check: Conf port must reject POST /api/admin/shutdown with 404.
            using var confShutdown = await confHttp.PostAsync("/api/admin/shutdown", content: null);
            Assert.Equal(HttpStatusCode.NotFound, confShutdown.StatusCode);

            // --- Part A: Duplicate login preserves unsaved throttled move + client GameVar ---
            await using var client1 = new HeadlessClient();
            await client1.ConnectAsync("127.0.0.1", gamePort);
            var sync1 = await client1.LoginAndCollectInitialSyncAsync(uid);
            var enter1 = sync1.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            await client1.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enter1.SceneNumId });
            var scene1 = await DrainWithPingBarrierAsync(client1);
            var leaderId = scene1.OfType<SC_SELF_SCENE_INFO>().Last().TeamInfo.CurLeaderId;

            // First walk triggers immediate disk save; subsequent rapid walks & client var are throttled (pending in memory).
            await client1.SendAsync(new CS_MOVE_OBJECT_MOVE
            {
                MoveInfo =
                {
                    new MOVE_OBJECT_MOVE_INFO
                    {
                        Objid = leaderId,
                        SceneNumId = enter1.SceneNumId,
                        MotionInfo = new MOTION_INFO
                        {
                            Position = new VECTOR { X = 11f, Y = 5f, Z = -11f },
                            Rotation = new VECTOR { X = 0f, Y = 0f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });
            await client1.SendAsync(new CS_MOVE_OBJECT_MOVE
            {
                MoveInfo =
                {
                    new MOVE_OBJECT_MOVE_INFO
                    {
                        Objid = leaderId,
                        SceneNumId = enter1.SceneNumId,
                        MotionInfo = new MOTION_INFO
                        {
                            Position = new VECTOR { X = 123.5f, Y = 14.25f, Z = -234.75f },
                            Rotation = new VECTOR { X = 0f, Y = 90f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });
            await client1.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR { Key = 900123, Value = 424242 });
            await DrainWithPingBarrierAsync(client1);

            Assert.True(sessions.TryGet(uid, out var ctx1) && ctx1 is not null);
            Assert.True(ctx1!.HasPendingMoveSave, "Expected unsaved throttled move/var before duplicate login swap.");

            // Immediately log in with a second client for the SAME UID (without flushing client1).
            await using var client2 = new HeadlessClient();
            await client2.ConnectAsync("127.0.0.1", gamePort);
            var sync2 = await client2.LoginAndCollectInitialSyncAsync(uid);
            var enter2 = sync2.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            var vars2 = sync2.OfType<SC_SYNC_ALL_GAME_VAR>().Single();
            Assert.Equal(424242, vars2.ClientVars[900123]);

            var afterSwap = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(afterSwap);
            Assert.Equal(123.5f, afterSwap!.Scene.Position[0], 2);
            Assert.Equal(14.25f, afterSwap.Scene.Position[1], 2);
            Assert.Equal(-234.75f, afterSwap.Scene.Position[2], 2);
            Assert.Equal(424242, afterSwap.GameVars.ClientVars[900123]);
            Assert.True(afterSwap.Social.LastLogoutTime > 0, "Expected previous session LastLogoutTime persisted during handoff.");

            // --- Part B: Graceful POST /api/admin/shutdown drains & saves active unsaved session ---
            await client2.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enter2.SceneNumId });
            var scene2 = await DrainWithPingBarrierAsync(client2);
            var leaderId2 = scene2.OfType<SC_SELF_SCENE_INFO>().Last().TeamInfo.CurLeaderId;

            // First move saves immediately, second rapid move + client var remain pending (throttled) in memory.
            await client2.SendAsync(new CS_MOVE_OBJECT_MOVE
            {
                MoveInfo =
                {
                    new MOVE_OBJECT_MOVE_INFO
                    {
                        Objid = leaderId2,
                        SceneNumId = enter2.SceneNumId,
                        MotionInfo = new MOTION_INFO
                        {
                            Position = new VECTOR { X = 200f, Y = 10f, Z = -200f },
                            Rotation = new VECTOR { X = 0f, Y = 0f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });
            await client2.SendAsync(new CS_MOVE_OBJECT_MOVE
            {
                MoveInfo =
                {
                    new MOVE_OBJECT_MOVE_INFO
                    {
                        Objid = leaderId2,
                        SceneNumId = enter2.SceneNumId,
                        MotionInfo = new MOTION_INFO
                        {
                            Position = new VECTOR { X = 333.5f, Y = 22.5f, Z = -444.25f },
                            Rotation = new VECTOR { X = 0f, Y = 180f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });
            await client2.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR { Key = 900124, Value = 777888 });
            await DrainWithPingBarrierAsync(client2);

            Assert.True(sessions.TryGet(uid, out var ctx2) && ctx2 is not null);
            Assert.True(ctx2!.HasPendingMoveSave, "Expected unsaved throttled move/var before graceful shutdown.");

            var stoppingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reg = lifetime.ApplicationStopping.Register(() => stoppingTcs.TrySetResult());

            using var shutdownResp = await adminHttp.PostAsync("/api/admin/shutdown", content: null);
            Assert.Equal(HttpStatusCode.OK, shutdownResp.StatusCode);
            using (var doc = JsonDocument.Parse(await shutdownResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            }

            // Verify StopApplication() was triggered promptly, then stop the host (draining GameTcpServer sessions).
            await stoppingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await app.StopAsync();

            // Reload from a brand-new JsonPlayerStore instance to confirm disk durability.
            var freshStore = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            var afterShutdown = await freshStore.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(afterShutdown);
            Assert.Equal(333.5f, afterShutdown!.Scene.Position[0], 2);
            Assert.Equal(22.5f, afterShutdown.Scene.Position[1], 2);
            Assert.Equal(-444.25f, afterShutdown.Scene.Position[2], 2);
            Assert.Equal(777888, afterShutdown.GameVars.ClientVars[900124]);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    // =========================================================================
    // 3. Hostile / corrupt data boundaries
    // =========================================================================

    [Fact]
    public async Task HostileData_NaNBattleOps_AndNullBoxImport_NeverCorruptSaveOrClearOnlineRoster()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_hostile_live");
        const string uid = "b6hostile1";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterScene = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var sceneMsgs = await DrainWithPingBarrierAsync(client);
            var leaderId = sceneMsgs.OfType<SC_SELF_SCENE_INFO>().Last().TeamInfo.CurLeaderId;

            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var initialRosterCount = liveCtx!.Player.CharBag.Chars.Count;
            Assert.True(initialRosterCount > 0);

            // 3a. Send hostile NaN & Infinity battle ops (HP, USP, background USP, DamageAction).
            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = leaderId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                            SeqId = 1,
                            EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                            {
                                EntityInstId = leaderId,
                                ModifyType = VALUE_MODIFY_TYPE.Hp,
                                Value = double.NaN,
                                DeltaValue = double.NegativeInfinity
                            }
                        },
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = leaderId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                            SeqId = 2,
                            EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                            {
                                EntityInstId = leaderId,
                                ModifyType = VALUE_MODIFY_TYPE.Usp,
                                Value = double.PositiveInfinity,
                                DeltaValue = double.NaN
                            }
                        },
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = leaderId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpSetBackgroundCharUsp,
                            SeqId = 3,
                            SetBackgroundCharUspOpData = new BATTLE_OP_SET_BACKGROUND_CHAR_USP_OP_DATA
                            {
                                CharId = leaderId,
                                UspValue = float.NaN
                            }
                        },
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = leaderId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpTriggerAction,
                            SeqId = 4,
                            TriggerActionOpData = new BATTLE_TRIGGER_ACTION_OP_DATA
                            {
                                OwnerId = leaderId,
                                Action = new BATTLE_ACTION_INST
                                {
                                    DamageAction = new BATTLE_DAMAGE_ACTION_RUNTIME
                                    {
                                        AttackerId = 999999UL,
                                        Details =
                                        {
                                            new BATTLE_DAMAGE_DETAIL
                                            {
                                                TargetId = leaderId,
                                                Value = double.NaN,
                                                CurHp = double.NaN
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            });

            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 123456 });
            var battleMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Contains(battleMsgs, m => m is SC_FLUSH_SYNC f && f.ClientTs == 123456);

            // Verify JSON save succeeded and reloaded vitals are strictly finite.
            var afterNan = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(afterNan);
            var leaderAfterNan = afterNan!.CharBag.FindByObjId(leaderId);
            Assert.NotNull(leaderAfterNan);
            Assert.True(double.IsFinite(leaderAfterNan!.Hp) && leaderAfterNan.Hp > 0.0);
            Assert.True(float.IsFinite(leaderAfterNan.UltimateSp));

            // 3b. Box import with ReplaceExistingRoster=true and null entries must return 400 and keep online roster intact.
            string[] badPayloads =
            [
                """{"replaceExistingRoster": true, "characters": [null]}""",
                """{"replaceExistingRoster": true, "extraWeapons": [null]}""",
                """{"replaceExistingRoster": true, "teams": [null]}"""
            ];

            foreach (var badJson in badPayloads)
            {
                using var content = new StringContent(badJson, Encoding.UTF8, "application/json");
                using var resp = await adminHttp.PostAsync($"/api/admin/players/{uid}/import-box", content);
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
                Assert.Equal(initialRosterCount, liveCtx.Player.CharBag.Chars.Count);
            }

            // Even after flushing/saving live session, persisted roster remains completely intact.
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 123457 });
            await DrainWithPingBarrierAsync(client);

            var afterBadImport = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(afterBadImport);
            Assert.Equal(initialRosterCount, afterBadImport!.CharBag.Chars.Count);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task HostileData_MismatchedInternalUid_ShareCodesTransientLock_AndOversizedGameVars()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_hostile_store");

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            var assets = new AssetManager(opts, NullLogger<AssetManager>.Instance);
            await assets.LoadAllAsync(enableHotReload: false);
            var store = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);

            // 3c. Mismatched internal uid inside spoofA.json must NEVER redirect SaveAsync to overwrite victimB.json.
            var victim = await store.LoadOrCreateAsync("victimB", assets);
            victim.Base.RoleName = "VictimIntact";
            await store.SaveAsync(victim);

            var spoofInit = await store.LoadOrCreateAsync("spoofA", assets);
            spoofInit.Base.RoleName = "SpoofInitial";
            await store.SaveAsync(spoofInit);

            var spoofPath = Path.Combine(storeDir, "players", "spoofA.json");
            var tamperedJson = (await File.ReadAllTextAsync(spoofPath, Encoding.UTF8))
                .Replace("\"uid\": \"spoofA\"", "\"uid\": \"victimB\"", StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"uid\": \"victimB\"", tamperedJson, StringComparison.OrdinalIgnoreCase);
            await File.WriteAllTextAsync(spoofPath, tamperedJson, Encoding.UTF8);

            var loadedSpoof = await store.LoadOrCreateAsync("spoofA", assets);
            Assert.Equal("spoofA", loadedSpoof.Uid);
            loadedSpoof.Base.RoleName = "SpoofModified";
            await store.SaveAsync(loadedSpoof);

            var reloadedVictim = await store.LoadIfExistsAsync("victimB", assets);
            Assert.NotNull(reloadedVictim);
            Assert.Equal("VictimIntact", reloadedVictim!.Base.RoleName);

            var reloadedSpoof = await store.LoadIfExistsAsync("spoofA", assets);
            Assert.NotNull(reloadedSpoof);
            Assert.Equal("spoofA", reloadedSpoof!.Uid);
            Assert.Equal("SpoofModified", reloadedSpoof.Base.RoleName);

            // 3d. share_codes.json transient read failure must NOT mark index loaded or overwrite existing codes.
            await store.RegisterShareCodeAsync(
                "EXIST-CODE-001",
                new SharedBlueprintIndexEntry("victimB", victim.Base.RoleId, 1001UL, "ExistingFactoryBP", "desc", ""));

            var shareCodesPath = Path.Combine(storeDir, "share_codes.json");
            Assert.True(File.Exists(shareCodesPath));

            var freshStore = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            using (new FileStream(shareCodesPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // Transient read lock: resolve returns null without flipping _shareCodesLoaded=true,
                // and register throws IOException instead of overwriting share_codes.json with an empty dict.
                var duringLock = await freshStore.ResolveShareCodeAsync("EXIST-CODE-001");
                Assert.Null(duringLock);
                await Assert.ThrowsAsync<IOException>(() => freshStore.RegisterShareCodeAsync(
                    "NEW-CODE-002",
                    new SharedBlueprintIndexEntry("spoofA", spoofInit.Base.RoleId, 2002UL, "BlockedWhileLocked", "", "")));
            }

            // Once lock clears, existing code resolves and registering a new code preserves both.
            var recoveredExisting = await freshStore.ResolveShareCodeAsync("EXIST-CODE-001");
            Assert.NotNull(recoveredExisting);
            Assert.Equal("ExistingFactoryBP", recoveredExisting!.Name);

            await freshStore.RegisterShareCodeAsync(
                "NEW-CODE-002",
                new SharedBlueprintIndexEntry("spoofA", spoofInit.Base.RoleId, 2002UL, "NewFactoryBP", "", ""));

            var verifyStore = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            Assert.NotNull(await verifyStore.ResolveShareCodeAsync("EXIST-CODE-001"));
            Assert.NotNull(await verifyStore.ResolveShareCodeAsync("NEW-CODE-002"));

            // 3e. Oversized GameVars (>64KB protobuf body) must not brick login.
            const string bigVarsUid = "b6bigvars";
            var bigVarsPlayer = await store.LoadOrCreateAsync(bigVarsUid, assets);
            for (var k = 1; k <= 8000; k++)
                bigVarsPlayer.GameVars.ClientVars[1_000_000 + k] = k * 13;
            await store.SaveAsync(bigVarsPlayer);

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(bigVarsUid);
            var gvSync = sync.OfType<SC_SYNC_ALL_GAME_VAR>().Single();
            Assert.True(
                gvSync.CalculateSize() <= LoginSyncService.MaxSafeFrameBodyBytes,
                $"SC_SYNC_ALL_GAME_VAR exceeded safe frame limit: {gvSync.CalculateSize()}");
            Assert.True(gvSync.ClientVars.Count > 0 && gvSync.ClientVars.Count < 8000);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task ServerBoundaries_AdminSamePortDifferentIpIsolation_AndActiveDungeonDisconnectHook()
    {
        // [S-P1-11] Same port on different IPs (127.0.0.2 vs 127.0.0.1) must isolate Admin routes from Conf listener.
        var sharedPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("batch6_server_boundaries");

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.2:{sharedPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AdminAddr = $"127.0.0.1:{sharedPort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            using var confHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.2:{sharedPort}") };
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{sharedPort}") };

            Assert.Equal(HttpStatusCode.OK, (await confHttp.GetAsync("/health")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await confHttp.GetAsync("/api/admin/status")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await confHttp.PostAsync("/api/admin/shutdown", content: null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminHttp.GetAsync("/api/admin/status")).StatusCode);

            // [S-P2-14] ActiveDungeonRegistry disconnect hook respects SessionGeneration.
            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var player = await store.LoadOrCreateAsync("b6dng01", assets);

            var ctxOld = new PlayerSessionContext(null!, player, assets, store);
            var ctxNew = new PlayerSessionContext(null!, player, assets, store);
            var registry = new ActiveDungeonRegistry();

            var newInst = new ActiveDungeonInstance
            {
                GameId = "dng_new",
                GameInstId = "inst_new",
                SessionGeneration = ctxNew.SessionGeneration
            };
            registry.Set(ctxNew.Uid, newInst);

            // Disconnecting the older generation must NOT remove the newer session's active dungeon.
            await registry.OnPlayerDisconnectedAsync(ctxOld);
            Assert.True(registry.TryGetForSession(ctxNew, out var stillPresent));
            Assert.Same(newInst, stillPresent);

            // Disconnecting the matching generation cleanly removes it.
            await registry.OnPlayerDisconnectedAsync(ctxNew);
            Assert.False(registry.TryGet(ctxNew.Uid, out _));

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    // =========================================================================
    // 4. Launcher & Windows script boundaries
    // =========================================================================

    [Fact]
    public async Task LauncherBoundaries_EfmiCircularJunction_CompletesPromptlyWithoutHang()
    {
        var root = TestPaths.CreateTempDir("batch6_efmi_cycle");
        try
        {
            var gameDir = Path.Combine(root, "Game");
            var modsDir = Path.Combine(gameDir, "Mods");
            var loopMod = Path.Combine(modsDir, "LoopMod");
            var subDir = Path.Combine(loopMod, "Sub");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(gameDir, "d3d11.dll"), "fake");
            File.WriteAllText(Path.Combine(gameDir, "d3dx.ini"), "[Loader]\n");
            File.WriteAllText(Path.Combine(loopMod, "skin.ini"), "[TextureOverride]\n");

            var backToMods = Path.Combine(subDir, "BackToMods");
            var backToSelf = Path.Combine(loopMod, "BackToSelf");
            Assert.True(TryCreateJunction(backToMods, modsDir), "Failed to create circular junction to Mods root.");
            Assert.True(TryCreateJunction(backToSelf, loopMod), "Failed to create circular junction to LoopMod.");

            var env = EfmiModManager.InspectEfmi(null, gameDir);
            var result = await Task.Run(() => EfmiModManager.ListMods(modsDir, env))
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(result.EfmiDetected);
            var mod = Assert.Single(result.Mods);
            Assert.Equal("LoopMod", mod.DisplayName);
            Assert.Equal(1, mod.IniCount);
        }
        finally
        {
            CleanupDir(root);
        }
    }

    [Fact]
    public async Task LauncherBoundaries_ConfigStoreAndLrcServer_RetryTransientLocksAndNeverOverwriteCorruptConfig()
    {
        var workspace = TestPaths.CreateTempDir("batch6_launcher_locks");
        try
        {
            var store = new LauncherConfigStore(workspace);
            var initial = store.Save(new LauncherConfig { ExePath = @"D:\Isolated\Endfield.exe", PublicHost = "10.0.0.9" });
            Assert.Equal("10.0.0.9", initial.PublicHost);

            // 1. Transient read lock during Save() retries and succeeds.
            var lockStream = new FileStream(store.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var releaseSaveLock = Task.Run(async () =>
            {
                await Task.Delay(90);
                lockStream.Dispose();
            });
            var savedAfterLock = store.Save(new LauncherConfig { ExePath = @"D:\Isolated\Endfield.exe", PublicHost = "10.0.0.10" });
            await releaseSaveLock;
            Assert.Equal("10.0.0.10", savedAfterLock.PublicHost);
            Assert.Equal("10.0.0.10", store.Load().PublicHost);

            // 2. Corrupt launcher_config.json throws InvalidDataException, TryLoadReadOnly returns false,
            //    and the original file on disk is NOT overwritten with defaults.
            const string corruptContent = "{ broken_launcher_json";
            await File.WriteAllTextAsync(store.ConfigPath, corruptContent, Encoding.UTF8);
            var freshStore = new LauncherConfigStore(workspace);
            Assert.Throws<InvalidDataException>(() => freshStore.Load());
            Assert.False(freshStore.TryLoadReadOnly(out var readOnlyCfg, out var readErr));
            Assert.Null(readOnlyCfg);
            Assert.IsType<InvalidDataException>(readErr);
            Assert.Equal(corruptContent, await File.ReadAllTextAsync(store.ConfigPath, Encoding.UTF8));

            // 3. LaunchArgsBuilder.SyncLrcServerFile retries transient lock on both update and delete.
            var gameDir = Path.Combine(workspace, "GameDir");
            Directory.CreateDirectory(gameDir);
            var lrcPath = Path.Combine(gameDir, "lrc_server.txt");
            LaunchArgsBuilder.SyncLrcServerFile(gameDir, "http://192.168.1.10:10001");
            Assert.Equal("http://192.168.1.10:10001", LaunchArgsBuilder.ReadLrcServerUrl(gameDir));

            var updateLock = new FileStream(lrcPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var releaseUpdateLock = Task.Run(async () =>
            {
                await Task.Delay(90);
                updateLock.Dispose();
            });
            LaunchArgsBuilder.SyncLrcServerFile(gameDir, "http://192.168.1.20:10001");
            await releaseUpdateLock;
            Assert.Equal("http://192.168.1.20:10001", LaunchArgsBuilder.ReadLrcServerUrl(gameDir));

            var deleteLock = new FileStream(lrcPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var releaseDeleteLock = Task.Run(async () =>
            {
                await Task.Delay(90);
                deleteLock.Dispose();
            });
            LaunchArgsBuilder.SyncLrcServerFile(gameDir, "", removeWhenEmpty: true);
            await releaseDeleteLock;
            Assert.False(File.Exists(lrcPath));
            Assert.Equal("", LaunchArgsBuilder.ReadLrcServerUrl(gameDir));
        }
        finally
        {
            CleanupDir(workspace);
        }
    }

    [Fact]
    public async Task ScriptsAndUiBoundaries_ReparsePrefixEscapeCheck_AndAppJsManualPatchNotHardcodedForce()
    {
        var workspaceRoot = Path.GetFullPath(Path.Combine(TestPaths.FindEfServerRoot(), ".."));
        var commonPs1 = Path.Combine(workspaceRoot, "scripts", "common.ps1");
        var appJsPath = Path.Combine(workspaceRoot, "ef-server", "src", "Endfield.Launcher", "Ui", "app.js");
        Assert.True(File.Exists(commonPs1), $"Missing {commonPs1}");
        Assert.True(File.Exists(appJsPath), $"Missing {appJsPath}");

        var root = TestPaths.CreateTempDir("batch6_reparse_prefix");
        try
        {
            var gameDir = Path.Combine(root, "Game");
            var gameOfficialDir = Path.Combine(root, "GameOfficial");
            var inRootSub = Path.Combine(gameDir, "Sub");
            Directory.CreateDirectory(inRootSub);
            Directory.CreateDirectory(gameOfficialDir);

            var inRootDll = Path.Combine(inRootSub, "hgsdk.dll");
            var samePrefixExternalDll = Path.Combine(gameOfficialDir, "hgsdk.dll");
            File.WriteAllText(inRootDll, "in-root");
            File.WriteAllText(samePrefixExternalDll, "official");

            var escapeJunction = Path.Combine(gameDir, "Endfield_Data");
            Assert.True(TryCreateJunction(escapeJunction, gameOfficialDir), "Failed to create escape junction.");
            var viaJunctionDll = Path.Combine(escapeJunction, "hgsdk.dll");

            // 1. C# ClientPatchInspector.PathEscapesRootViaReparse checks
            Assert.True(ClientPatchInspector.PathEscapesRootViaReparse(samePrefixExternalDll, gameDir));
            Assert.True(ClientPatchInspector.PathEscapesRootViaReparse(viaJunctionDll, gameDir));
            Assert.False(ClientPatchInspector.PathEscapesRootViaReparse(inRootDll, gameDir));
            Assert.True(ClientPatchInspector.PathEscapesRootViaReparse(@"D:\GameOfficial\hgsdk.dll", @"D:\Game"));

            // 2. PowerShell scripts/common.ps1 Test-PathEscapesRootViaReparse checks
            var psCmd =
                "$ErrorActionPreference = 'Stop'; " +
                ". $env:EF_COMMON_PS1; " +
                "$r1 = Test-PathEscapesRootViaReparse -TargetPath $env:EF_SAME_PREFIX -RootDir $env:EF_GAME_DIR; " +
                "$r2 = Test-PathEscapesRootViaReparse -TargetPath $env:EF_VIA_JUNCTION -RootDir $env:EF_GAME_DIR; " +
                "$r3 = Test-PathEscapesRootViaReparse -TargetPath $env:EF_IN_ROOT -RootDir $env:EF_GAME_DIR; " +
                "$r4 = Test-PathEscapesRootViaReparse -TargetPath 'D:\\GameOfficial\\hgsdk.dll' -RootDir 'D:\\Game'; " +
                "Write-Output \"$r1,$r2,$r3,$r4\"";

            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(psCmd);
            psi.Environment["EF_COMMON_PS1"] = commonPs1;
            psi.Environment["EF_GAME_DIR"] = gameDir;
            psi.Environment["EF_SAME_PREFIX"] = samePrefixExternalDll;
            psi.Environment["EF_VIA_JUNCTION"] = viaJunctionDll;
            psi.Environment["EF_IN_ROOT"] = inRootDll;

            using var proc = Process.Start(psi);
            Assert.NotNull(proc);
            var stdout = await proc!.StandardOutput.ReadToEndAsync();
            var stderr = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            Assert.True(proc.ExitCode == 0, $"PowerShell exited with {proc.ExitCode}: {stderr}");
            Assert.Equal("True,True,False,True", stdout.Trim());

            // 3. app.js manual patch click handler must NOT hardcode force: true unconditionally.
            var appJs = await File.ReadAllTextAsync(appJsPath, Encoding.UTF8);
            var applyBtnIdx = appJs.IndexOf("$(\"btn-apply-patch\")", StringComparison.Ordinal);
            Assert.True(applyBtnIdx >= 0, "Could not find btn-apply-patch handler in app.js.");
            var nextBtnIdx = appJs.IndexOf("$(\"btn-restore-patch\")", applyBtnIdx, StringComparison.Ordinal);
            Assert.True(nextBtnIdx > applyBtnIdx, "Could not bound btn-apply-patch handler in app.js.");
            var applyBlock = appJs[applyBtnIdx..nextBtnIdx];

            var firstInvokeMatch = Regex.Match(applyBlock, @"invokeHost\(\s*""applyPatch""\s*,\s*\{([^}]*)\}");
            Assert.True(firstInvokeMatch.Success, "Could not find initial invokeHost(\"applyPatch\", ...) call.");
            Assert.Contains("force: false", firstInvokeMatch.Groups[1].Value, StringComparison.Ordinal);
            Assert.DoesNotContain("force: true", firstInvokeMatch.Groups[1].Value, StringComparison.Ordinal);

            // Any subsequent force: true retry must appear strictly AFTER explicit window.confirm(...).
            var confirmIdx = applyBlock.IndexOf("window.confirm", StringComparison.Ordinal);
            var forceTrueIdx = applyBlock.IndexOf("force: true", StringComparison.Ordinal);
            Assert.True(confirmIdx >= 0, "Expected explicit window.confirm gate before forced patch overwrite.");
            Assert.True(forceTrueIdx > confirmIdx, "force: true must only execute after explicit user confirmation.");
        }
        finally
        {
            CleanupDir(root);
        }
    }

    // =========================================================================
    // 6. Seamless in-game reconnect (SC_RECONNECT_INCR + outbound replay buffer)
    // =========================================================================

    [Fact]
    public async Task SeamlessReconnect_AfterDisconnect_ReplaysMissedPackets_PreservesLevelState_AndHandlesHalfOpenAndInvalidTokens()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_seamless_reconnect");
        const string uid = "b6recon01";

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            // --- Phase 1: Cold login emits ReconnectToken + SC_SYNC_FULL_DATA_END and enters scene ---
            string token1;
            ulong client1LastUpSeq;
            ulong missedDownSeqId;
            ulong leaderId;
            int sceneNumId;

            await using (var client1 = new HeadlessClient())
            {
                await client1.ConnectAsync("127.0.0.1", gamePort);
                var sync1 = await client1.LoginAndCollectInitialSyncAsync(uid);
                var scLogin1 = sync1.OfType<SC_LOGIN>().Single();
                Assert.False(string.IsNullOrWhiteSpace(scLogin1.ReconnectToken));
                Assert.False(scLogin1.IsReconnect);
                Assert.False(scLogin1.IsClientReconnect);
                Assert.Contains(sync1, m => m is SC_SYNC_FULL_DATA_END);
                token1 = scLogin1.ReconnectToken;

                var enter1 = sync1.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                sceneNumId = enter1.SceneNumId;
                await client1.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = sceneNumId });
                var scene1 = await DrainWithPingBarrierAsync(client1);
                leaderId = scene1.OfType<SC_SELF_SCENE_INFO>().Last().TeamInfo.CurLeaderId;

                // Move leader to a distinct in-memory position and emit a replayable SC_UPDATE_GAME_VAR frame.
                await client1.SendAsync(new CS_MOVE_OBJECT_MOVE
                {
                    MoveInfo =
                    {
                        new MOVE_OBJECT_MOVE_INFO
                        {
                            Objid = leaderId,
                            SceneNumId = sceneNumId,
                            MotionInfo = new MOTION_INFO
                            {
                                Position = new VECTOR { X = 123.5f, Y = 4.25f, Z = -88.75f },
                                Rotation = new VECTOR { X = 0f, Y = 45f, Z = 0f },
                                State = MOTION_STATE.MotionWalk
                            }
                        }
                    }
                });
                await client1.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR { Key = 777001, Value = 1337 });
                await DrainWithPingBarrierAsync(client1);

                var varFrame = client1.ReceivedLog.Last(e => e.Message is SC_UPDATE_GAME_VAR);
                missedDownSeqId = varFrame.Head.DownSeqid;
                Assert.True(missedDownSeqId > 0);
                client1LastUpSeq = client1.LastSentUpSeqId;
            } // Abrupt TCP close without CS_LOGOUT

            // --- Phase 2: Seamless reconnect after disconnect with LastRecvDownSeqid = missedDownSeqId - 1 ---
            await using var client2 = new HeadlessClient();
            await client2.ConnectAsync("127.0.0.1", gamePort);
            await client2.SendAsync(new CS_LOGIN
            {
                Uid = uid,
                ClientVersion = "1.7.2",
                ReconnectToken = token1,
                LastRecvDownSeqid = missedDownSeqId - 1
            });

            var first2 = await client2.ReadNextRawAsync();
            Assert.NotNull(first2);
            var scLogin2 = Assert.IsType<SC_LOGIN>(first2!.Value.Message);
            Assert.Equal(0UL, first2.Value.Head.DownSeqid);
            Assert.True(scLogin2.IsReconnect);
            Assert.True(scLogin2.IsClientReconnect);
            Assert.Equal(client1LastUpSeq, scLogin2.LastRecvUpSeqid);
            Assert.False(string.IsNullOrWhiteSpace(scLogin2.ReconnectToken));
            Assert.NotEqual(token1, scLogin2.ReconnectToken);
            var token2 = scLogin2.ReconnectToken;

            var replayed2 = new List<(CSHead Head, IMessage Message)>();
            ulong lastDown2 = 0;
            while (true)
            {
                var item = await client2.ReadNextRawAsync();
                Assert.NotNull(item);
                lastDown2 = item!.Value.Head.DownSeqid;
                replayed2.Add(item.Value);
                if (item.Value.Message is SC_RECONNECT_INCR incr2)
                {
                    Assert.True(incr2.IsClientReconnect);
                    Assert.True(lastDown2 > missedDownSeqId);
                    break;
                }
            }

            // Missed SC_UPDATE_GAME_VAR must be replayed with its original DownSeqid, and NO cold-login sync emitted.
            var replayedVar = replayed2.Single(e => e.Message is SC_UPDATE_GAME_VAR);
            Assert.Equal(missedDownSeqId, replayedVar.Head.DownSeqid);
            var replayedVarMsg = (SC_UPDATE_GAME_VAR)replayedVar.Message;
            Assert.Equal(777001, replayedVarMsg.Key);
            Assert.Equal(1337, replayedVarMsg.Value);
            Assert.DoesNotContain(replayed2, e => e.Message is SC_SYNC_BASE_DATA or SC_ENTER_SCENE_NOTIFY);

            // Live LevelState must be preserved without re-sending CS_SCENE_LOAD_FINISH.
            Assert.True(sessions.TryGet(uid, out var liveCtx2) && liveCtx2 is not null);
            Assert.True(liveCtx2!.Level.TryGetPosition(leaderId, out var posAfterReconnect2, out _));
            Assert.Equal(123.5f, posAfterReconnect2.X, 2);
            Assert.Equal(4.25f, posAfterReconnect2.Y, 2);
            Assert.Equal(-88.75f, posAfterReconnect2.Z, 2);

            // Continue strict sequence verification on client2 and verify post-reconnect movement works immediately.
            client2.SetExpectedDownSeqId(lastDown2 + 1);
            await client2.SendAsync(new CS_MOVE_OBJECT_MOVE
            {
                MoveInfo =
                {
                    new MOVE_OBJECT_MOVE_INFO
                    {
                        Objid = leaderId,
                        SceneNumId = sceneNumId,
                        MotionInfo = new MOTION_INFO
                        {
                            Position = new VECTOR { X = 200.5f, Y = 6.0f, Z = -12.5f },
                            Rotation = new VECTOR { X = 0f, Y = 180f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });
            await DrainWithPingBarrierAsync(client2);
            Assert.True(liveCtx2.Level.TryGetPosition(leaderId, out var posAfterMove2, out _));
            Assert.Equal(200.5f, posAfterMove2.X, 2);
            Assert.Equal(6.0f, posAfterMove2.Y, 2);
            Assert.Equal(-12.5f, posAfterMove2.Z, 2);

            // --- Phase 3: Invalid/stale reconnect token is rejected and MUST NOT kick active client2 ---
            foreach (var badToken in new[] { token1, "bogus_reconnect_token_12345" })
            {
                await using var badClient = new HeadlessClient();
                await badClient.ConnectAsync("127.0.0.1", gamePort);
                await badClient.SendAsync(new CS_LOGIN
                {
                    Uid = uid,
                    ClientVersion = "1.7.2",
                    ReconnectToken = badToken,
                    LastRecvDownSeqid = client2.LastReceivedDownSeqId
                });
                var badResp = await badClient.ReadNextRawAsync();
                Assert.NotNull(badResp);
                var badLogin = Assert.IsType<SC_LOGIN>(badResp!.Value.Message);
                Assert.Equal(0UL, badResp.Value.Head.DownSeqid);
                Assert.False(badLogin.IsReconnect);
                Assert.True(badLogin.IsClientReconnect);
                Assert.Null(await badClient.ReadNextRawAsync(TimeSpan.FromSeconds(2)));
            }

            // Active client2 must remain completely unaffected.
            await DrainWithPingBarrierAsync(client2);

            // --- Phase 4: Half-open seamless reconnect while client2 is STILL connected ---
            await using var client3 = new HeadlessClient();
            await client3.ConnectAsync("127.0.0.1", gamePort);
            await client3.SendAsync(new CS_LOGIN
            {
                Uid = uid,
                ClientVersion = "1.7.2",
                ReconnectToken = token2,
                LastRecvDownSeqid = client2.LastReceivedDownSeqId
            });

            var first3 = await client3.ReadNextRawAsync();
            Assert.NotNull(first3);
            var scLogin3 = Assert.IsType<SC_LOGIN>(first3!.Value.Message);
            Assert.Equal(0UL, first3.Value.Head.DownSeqid);
            Assert.True(scLogin3.IsReconnect);
            Assert.True(scLogin3.IsClientReconnect);
            Assert.False(string.IsNullOrWhiteSpace(scLogin3.ReconnectToken));
            Assert.NotEqual(token2, scLogin3.ReconnectToken);
            var token3 = scLogin3.ReconnectToken;

            var incrFrame3 = await client3.ReadNextRawAsync();
            Assert.NotNull(incrFrame3);
            var incr3 = Assert.IsType<SC_RECONNECT_INCR>(incrFrame3!.Value.Message);
            Assert.True(incr3.IsClientReconnect);
            client3.SetExpectedDownSeqId(incrFrame3.Value.Head.DownSeqid + 1);

            // Old half-open client2 must be kicked cleanly.
            var client2Closed = false;
            try
            {
                var eof = await client2.ReadNextRawAsync(TimeSpan.FromSeconds(3));
                client2Closed = eof is null;
            }
            catch (IOException)
            {
                client2Closed = true;
            }
            catch (ObjectDisposedException)
            {
                client2Closed = true;
            }
            Assert.True(client2Closed, "Expected half-open client2 socket to be kicked after client3 seamless takeover.");

            // client3 inherits the live LevelState from client2 (position 200.5, 6.0, -12.5).
            Assert.True(sessions.TryGet(uid, out var liveCtx3) && liveCtx3 is not null);
            Assert.True(liveCtx3!.Level.TryGetPosition(leaderId, out var posAfterTakeover3, out _));
            Assert.Equal(200.5f, posAfterTakeover3.X, 2);
            Assert.Equal(6.0f, posAfterTakeover3.Y, 2);
            Assert.Equal(-12.5f, posAfterTakeover3.Z, 2);
            await DrainWithPingBarrierAsync(client3);

            // --- Phase 5: Explicit CS_LOGOUT invalidates reconnect ticket ---
            await client3.SendAsync(new CS_LOGOUT());
            await client3.DisposeAsync();

            var logoutDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uid, out _) && DateTime.UtcNow < logoutDeadline)
                await Task.Delay(25);
            Assert.False(sessions.TryGet(uid, out _));

            await using var client4 = new HeadlessClient();
            await client4.ConnectAsync("127.0.0.1", gamePort);
            await client4.SendAsync(new CS_LOGIN
            {
                Uid = uid,
                ClientVersion = "1.7.2",
                ReconnectToken = token3,
                LastRecvDownSeqid = client3.LastReceivedDownSeqId
            });
            var resp4 = await client4.ReadNextRawAsync();
            Assert.NotNull(resp4);
            var scLogin4 = Assert.IsType<SC_LOGIN>(resp4!.Value.Message);
            Assert.Equal(0UL, resp4.Value.Head.DownSeqid);
            Assert.False(scLogin4.IsReconnect);
            Assert.True(scLogin4.IsClientReconnect);
            Assert.Null(await client4.ReadNextRawAsync(TimeSpan.FromSeconds(2)));

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task SeamlessReconnect_RejectsExpiredTicket_AndTooFarBehindReplayWindow()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_reconnect_bounds");

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            // --- Part 1: Expired reconnect ticket is rejected ---
            const string uidExpired = "b6reexp1";
            sessions.ReconnectTtl = TimeSpan.FromMilliseconds(120);
            string expiredToken;
            ulong expiredDownSeq;
            await using (var c1 = new HeadlessClient())
            {
                await c1.ConnectAsync("127.0.0.1", gamePort);
                var sync = await c1.LoginAndCollectInitialSyncAsync(uidExpired);
                expiredToken = sync.OfType<SC_LOGIN>().Single().ReconnectToken;
                expiredDownSeq = c1.LastReceivedDownSeqId;
            }

            var waitDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uidExpired, out _) && DateTime.UtcNow < waitDeadline)
                await Task.Delay(20);
            await Task.Delay(200); // Exceed 120ms TTL

            await using (var c2 = new HeadlessClient())
            {
                await c2.ConnectAsync("127.0.0.1", gamePort);
                await c2.SendAsync(new CS_LOGIN
                {
                    Uid = uidExpired,
                    ClientVersion = "1.7.2",
                    ReconnectToken = expiredToken,
                    LastRecvDownSeqid = expiredDownSeq
                });
                var resp = await c2.ReadNextRawAsync();
                Assert.NotNull(resp);
                var scLogin = Assert.IsType<SC_LOGIN>(resp!.Value.Message);
                Assert.False(scLogin.IsReconnect);
                Assert.True(scLogin.IsClientReconnect);
                Assert.Null(await c2.ReadNextRawAsync(TimeSpan.FromSeconds(2)));
            }

            // --- Part 2: Client too far behind evicted replay buffer floor is safely rejected ---
            const string uidBehind = "b6rebeh1";
            sessions.ReconnectTtl = SessionRegistry.DefaultReconnectTtl;
            string behindToken;
            ulong oldDownSeq;
            await using (var c3 = new HeadlessClient())
            {
                await c3.ConnectAsync("127.0.0.1", gamePort);
                var sync = await c3.LoginAndCollectInitialSyncAsync(uidBehind);
                behindToken = sync.OfType<SC_LOGIN>().Single().ReconnectToken;
                oldDownSeq = c3.LastReceivedDownSeqId;

                // Emit 270 replayable SC_FLUSH_SYNC frames (> 256 replay window) so oldDownSeq + 1 gets evicted.
                for (ulong i = 1; i <= 270; i++)
                    await c3.SendAsync(new CS_FLUSH_SYNC { ClientTs = i });
                await DrainWithPingBarrierAsync(c3);
            }

            await using (var c4 = new HeadlessClient())
            {
                await c4.ConnectAsync("127.0.0.1", gamePort);
                await c4.SendAsync(new CS_LOGIN
                {
                    Uid = uidBehind,
                    ClientVersion = "1.7.2",
                    ReconnectToken = behindToken,
                    LastRecvDownSeqid = oldDownSeq
                });
                var resp = await c4.ReadNextRawAsync();
                Assert.NotNull(resp);
                var scLogin = Assert.IsType<SC_LOGIN>(resp!.Value.Message);
                Assert.Equal(0UL, resp.Value.Head.DownSeqid);
                Assert.False(scLogin.IsReconnect);
                Assert.True(scLogin.IsClientReconnect);
                Assert.Null(await c4.ReadNextRawAsync(TimeSpan.FromSeconds(2)));
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    // =========================================================================
    // 7. Zero-socket local port probe, non-enemy kill guard, max EXP cap & Dijiang NPC proxies
    // =========================================================================

    [Fact]
    public async Task LocalPortProbe_DoesNotOpenTcpConnections_AndDijiangSyncsNpcProxies_AndGuardsFakeKillsAndMaxExp()
    {
        // 1. Local TCP listener probe must detect listening ports without establishing any socket connection.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            Assert.True(LaunchArgsBuilder.IsLocalProbeHost("127.0.0.1"));
            Assert.True(LaunchArgsBuilder.IsLocalProbeHost("0.0.0.0"));
            Assert.True(LaunchArgsBuilder.IsLocalProbeHost("localhost"));
            Assert.False(LaunchArgsBuilder.IsLocalProbeHost("192.168.1.50"));

            var snapshot = LaunchArgsBuilder.GetActiveLocalTcpListeners();
            Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("127.0.0.1", boundPort, snapshot));
            Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("0.0.0.0", boundPort, snapshot));
            Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("localhost", boundPort, snapshot));
            Assert.False(listener.Pending(), "Local port check must NOT open a TCP connection to the target listener.");
        }
        finally
        {
            listener.Stop();
        }
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("127.0.0.1", boundPort));

        // 2. Live server E2E: Dijiang NPC proxy sync + non-enemy EntityDieOpData guard + max AdvLv EXP cap.
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_dijiang_and_battle_guards");
        const string uid = "b6dijiang1";

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var sceneService = app.Services.GetRequiredService<SceneService>();

            Assert.True(assets.SpaceshipNpcProxiesByMap.TryGetValue("base01_lv001", out var baseProxies));
            Assert.True(baseProxies!.Count >= 30, $"Expected >=30 base01_lv001 spaceship operator proxies, got {baseProxies.Count}.");
            Assert.Contains(25, baseProxies); // pelica_base01_lv001_default
            Assert.Contains(22, baseProxies); // aglina_base01_lv001_default
            Assert.Contains(29, baseProxies); // chen_base01_lv001_default

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterMap01 = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterMap01.SceneNumId });
            var map01LoadMsgs = await DrainWithPingBarrierAsync(client);

            // Real enemy kill in map01_lv001 pays out ONCE; duplicate EntityDieOpData on the same enemy is ignored.
            var realMonsterId = map01LoadMsgs
                .OfType<SC_OBJECT_ENTER_VIEW>()
                .SelectMany(v => v.Detail.MonsterList)
                .First()
                .CommonInfo.Id;
            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = realMonsterId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 1,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = realMonsterId,
                                SceneNumId = enterMap01.SceneNumId
                            }
                        }
                    }
                }
            });
            var firstKillMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Single(firstKillMsgs.OfType<SC_SCENE_DROP_CREATE>());

            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = realMonsterId,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 2,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = realMonsterId,
                                SceneNumId = enterMap01.SceneNumId
                            }
                        }
                    }
                }
            });
            var dupKillMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(dupKillMsgs.OfType<SC_SCENE_DROP_CREATE>());
            Assert.Empty(dupKillMsgs.OfType<SC_ADVENTURE_LEVEL_MODIFY>());

            // Teleport to O.M.V. Dijiang (base01_lv001, numId=98) -> must receive SC_NPC_ENTER_MAP_RESYNC before SC_ENTER_SCENE_NOTIFY.
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var dijiangLevelId = assets.LevelsByStrId["base01_lv001"].IdNum;
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx!, dijiangLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));

            var dijiangChangeMsgs = new List<IMessage>();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                var item = await client.ReadNextAsync(deadline - DateTime.UtcNow);
                Assert.NotNull(item);
                dijiangChangeMsgs.Add(item!.Value.Message);
                if (item.Value.Message is SC_ENTER_SCENE_NOTIFY)
                    break;
            }

            var npcResyncIdx = dijiangChangeMsgs.FindIndex(m => m is SC_NPC_ENTER_MAP_RESYNC);
            var enterDijiangIdx = dijiangChangeMsgs.FindIndex(m => m is SC_ENTER_SCENE_NOTIFY);
            Assert.True(npcResyncIdx >= 0 && npcResyncIdx < enterDijiangIdx,
                "Expected SC_NPC_ENTER_MAP_RESYNC to arrive before SC_ENTER_SCENE_NOTIFY when entering base01_lv001.");
            var npcResync = (SC_NPC_ENTER_MAP_RESYNC)dijiangChangeMsgs[npcResyncIdx];
            Assert.Equal("base01_lv001", npcResync.MapName);
            Assert.Equal(baseProxies.Count, npcResync.MapActiveNpcInfos.Count);
            Assert.All(npcResync.MapActiveNpcInfos, info => Assert.Equal(0, info.ActiveCondIndex));

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = dijiangLevelId });
            await DrainWithPingBarrierAsync(client);

            // Non-enemy EntityDieOpData (summon/projectile/ambient) in Dijiang MUST NOT spawn drops or grant EXP/gold.
            var killsBeforeFake = liveCtx!.Player.Dungeon.TotalEnemyKills;
            var expBeforeFake = liveCtx.Player.Adventure.Exp;
            await client.SendAsync(new CS_BATTLE_OP
            {
                ClientData = new BATTLE_CLIENT_DATA
                {
                    OpList =
                    {
                        new BATTLE_CLIENT_OP_DATA
                        {
                            OwnerId = 999_888_777UL,
                            OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                            SeqId = 3,
                            EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                            {
                                EntityInstId = 999_888_777UL,
                                SceneNumId = dijiangLevelId
                            }
                        }
                    }
                }
            });
            var fakeDieMsgs = await DrainWithPingBarrierAsync(client);
            Assert.Empty(fakeDieMsgs.OfType<SC_SCENE_DROP_CREATE>());
            Assert.Empty(fakeDieMsgs.OfType<SC_ADVENTURE_LEVEL_MODIFY>());
            Assert.Empty(fakeDieMsgs.OfType<SC_WALLET_SYNC_MONEY>());
            Assert.Equal(killsBeforeFake, liveCtx.Player.Dungeon.TotalEnemyKills);
            Assert.Equal(expBeforeFake, liveCtx.Player.Adventure.Exp);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    // =========================================================================
    // 8. Mid-dungeon seamless reconnect (ActiveDungeonInstance + room codes) & lenient null JSON load
    // =========================================================================

    [Fact]
    public async Task SeamlessReconnect_MidBossDungeon_PreservesActiveDungeonAndRoomCodes_AndAutoCompletesAfterSocketDrop()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_dungeon_reconnect");
        const string uid = "b6dungrec1";

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var activeDungeons = app.Services.GetRequiredService<ActiveDungeonRegistry>();
            var multiplayerRooms = app.Services.GetRequiredService<MultiplayerRoomHandlers>();

            string token1;
            string token2;
            string realMatchRoomCode;
            string realPlayRoomCode;
            ulong rodinEntityId;
            int dungeonSceneNumId;
            long originalGeneration;
            ulong client2LastDownSeq;

            // 1. Cold login, enter Boss Rush dungeon (Rodin Lv40), start challenge, and join real MatchRoom + PlayRoom + QuickMatch queue.
            var client1 = new HeadlessClient();
            try
            {
                await client1.ConnectAsync("127.0.0.1", gamePort);
                var sync1 = await client1.LoginAndCollectInitialSyncAsync(uid);
                token1 = sync1.OfType<SC_LOGIN>().Single().ReconnectToken;

                await client1.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
                var enterMsgs = new List<IMessage>();
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                while (DateTime.UtcNow < deadline)
                {
                    var item = await client1.ReadNextAsync(deadline - DateTime.UtcNow);
                    Assert.NotNull(item);
                    enterMsgs.Add(item!.Value.Message);
                    if (item.Value.Message is SC_ENTER_SCENE_NOTIFY)
                        break;
                }
                dungeonSceneNumId = enterMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;

                await client1.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = dungeonSceneNumId });
                var loadMsgs = await DrainWithPingBarrierAsync(client1);
                var rodin = Assert.Single(loadMsgs.OfType<SC_OBJECT_ENTER_VIEW>().SelectMany(v => v.Detail.MonsterList));
                rodinEntityId = rodin.CommonInfo.Id;

                await client1.SendAsync(new CS_GAME_MECHANICS_REQ_START { GameId = "dung01_bossrush01_01" });
                var startResp = await client1.ExpectAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_START>();
                Assert.Equal("dung01_bossrush01_01", startResp.GameId);

                // Create a real MatchRoom, a real PlayRoom, and enter the real QuickMatch queue via MultiplayerRoomHandlers!
                await client1.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                    OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.New
                });
                var matchCreateMsgs = await DrainWithPingBarrierAsync(client1);
                var matchOpRsp = matchCreateMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single();
                Assert.Equal(0, matchOpRsp.Errcode);
                realMatchRoomCode = matchOpRsp.RoomShareCode;
                Assert.False(string.IsNullOrWhiteSpace(realMatchRoomCode));
                Assert.True(multiplayerRooms.TryGetMatchRoomState(realMatchRoomCode, out var matchState1));
                Assert.Equal(MULTIPLAYER_MATCH_ROOM_STATE.Joinable, matchState1.State);

                await client1.SendAsync(new CS_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack
                });
                var playCreateMsgs = await DrainWithPingBarrierAsync(client1);
                var playStartRsp = playCreateMsgs.OfType<SC_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM>().Single();
                Assert.Equal(0, playStartRsp.Errcode);
                realPlayRoomCode = playStartRsp.RoomShareCode;
                Assert.False(string.IsNullOrWhiteSpace(realPlayRoomCode));

                await client1.SendAsync(new CS_QUICK_MATCH_START
                {
                    MatchGameType = MultiplayerRoomHandlers.MatchGameTypeBlackjack
                });
                await DrainWithPingBarrierAsync(client1);

                Assert.True(sessions.TryGet(uid, out var ctx1) && ctx1 is not null);
                Assert.True(ctx1!.IsFullSyncCompleted);
                originalGeneration = ctx1.SessionGeneration;
                Assert.Equal(realMatchRoomCode, ctx1.ActiveMatchRoomCode);
                Assert.Equal(realPlayRoomCode, ctx1.ActivePlayRoomCode);
                Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeBlackjack, ctx1.ActiveQuickMatchGameType);

                Assert.True(activeDungeons.TryGetForSession(ctx1, out var inst1) && inst1 is not null);
                Assert.Equal(originalGeneration, inst1!.SessionGeneration);

                // 2. Case 1 seamless reconnect (half-open live socket takeover while client1 is still connected).
                await using (var client2 = new HeadlessClient())
                {
                    await client2.ConnectAsync("127.0.0.1", gamePort);
                    await client2.SendAsync(new CS_LOGIN
                    {
                        Uid = uid,
                        ClientVersion = "1.7.2",
                        ReconnectToken = token1,
                        LastRecvDownSeqid = client1.LastReceivedDownSeqId
                    });

                    var first2 = await client2.ReadNextRawAsync();
                    Assert.NotNull(first2);
                    var scLogin2 = Assert.IsType<SC_LOGIN>(first2!.Value.Message);
                    Assert.True(scLogin2.IsReconnect);
                    token2 = scLogin2.ReconnectToken;

                    ulong lastDown2 = 0;
                    while (true)
                    {
                        var item = await client2.ReadNextRawAsync();
                        Assert.NotNull(item);
                        lastDown2 = item!.Value.Head.DownSeqid;
                        if (item.Value.Message is SC_RECONNECT_INCR)
                            break;
                    }
                    client2.SetExpectedDownSeqId(lastDown2 + 1);
                    await DrainWithPingBarrierAsync(client2);
                    client2LastDownSeq = client2.LastReceivedDownSeqId;

                    Assert.True(sessions.TryGet(uid, out var ctx2) && ctx2 is not null);
                    Assert.Equal(originalGeneration, ctx2!.SessionGeneration);
                    Assert.True(ctx2.IsFullSyncCompleted);
                    Assert.Equal(realMatchRoomCode, ctx2.ActiveMatchRoomCode);
                    Assert.Equal(realPlayRoomCode, ctx2.ActivePlayRoomCode);
                    Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeBlackjack, ctx2.ActiveQuickMatchGameType);
                    Assert.True(multiplayerRooms.TryGetMatchRoomState(realMatchRoomCode, out _));
                    Assert.True(activeDungeons.TryGetForSession(ctx2, out var inst2) && ReferenceEquals(inst1, inst2));
                } // Abrupt TCP close on client2 without CS_LOGOUT -> triggers Case 2 disconnect ticket & hooks
            }
            finally
            {
                await client1.DisposeAsync();
            }

            // Wait for client2 disconnect finalization and disconnect hooks to complete.
            var dropDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uid, out _) && DateTime.UtcNow < dropDeadline)
                await Task.Delay(20);
            Assert.False(sessions.TryGet(uid, out _));

            // Both ActiveDungeonInstance AND live MatchRoom/PlayRoom/QuickMatch memberships MUST survive transient Case 2 drop!
            Assert.True(activeDungeons.TryGet(uid, out var preservedDungeon) && preservedDungeon is not null);
            Assert.Equal(originalGeneration, preservedDungeon!.SessionGeneration);
            Assert.False(preservedDungeon.IsCompleted);
            Assert.True(multiplayerRooms.TryGetMatchRoomState(realMatchRoomCode, out var preservedMatchState));
            Assert.Equal(MULTIPLAYER_MATCH_ROOM_STATE.Joinable, preservedMatchState.State);

            // 3. Case 2 seamless reconnect from saved ticket -> inherits SessionGeneration & live room memberships and kills Boss!
            await using (var client3 = new HeadlessClient())
            {
                await client3.ConnectAsync("127.0.0.1", gamePort);
                await client3.SendAsync(new CS_LOGIN
                {
                    Uid = uid,
                    ClientVersion = "1.7.2",
                    ReconnectToken = token2,
                    LastRecvDownSeqid = client2LastDownSeq
                });

                var first3 = await client3.ReadNextRawAsync();
                Assert.NotNull(first3);
                var scLogin3 = Assert.IsType<SC_LOGIN>(first3!.Value.Message);
                Assert.True(scLogin3.IsReconnect);

                ulong lastDown3 = 0;
                while (true)
                {
                    var item = await client3.ReadNextRawAsync();
                    Assert.NotNull(item);
                    lastDown3 = item!.Value.Head.DownSeqid;
                    if (item.Value.Message is SC_RECONNECT_INCR)
                        break;
                }
                client3.SetExpectedDownSeqId(lastDown3 + 1);

                Assert.True(sessions.TryGet(uid, out var ctx3) && ctx3 is not null);
                Assert.Equal(originalGeneration, ctx3!.SessionGeneration);
                Assert.Equal(realMatchRoomCode, ctx3.ActiveMatchRoomCode);
                Assert.Equal(realPlayRoomCode, ctx3.ActivePlayRoomCode);
                Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeBlackjack, ctx3.ActiveQuickMatchGameType);
                Assert.True(activeDungeons.TryGetForSession(ctx3, out var inst3) && ReferenceEquals(preservedDungeon, inst3));

                // Verify live PlayRoom and QuickMatch queue remain functional using restored context fields (omitting RoomShareCode)!
                await client3.SendAsync(new CS_FULL_SYNC_MULTIPLAYER_PLAY_ROOM_INFO
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack
                });
                await client3.SendAsync(new CS_MATCH_QUERY_STATUS());
                var roomVerifyMsgs = await DrainWithPingBarrierAsync(client3);
                var playInfoSync = roomVerifyMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC>().Single();
                Assert.Equal(0, playInfoSync.Errcode);
                Assert.Equal(realPlayRoomCode, playInfoSync.RoomShareCode);
                var matchStatusRsp = roomVerifyMsgs.OfType<SC_MATCH_QUERY_STATUS_RSP>().Single();
                Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeBlackjack, matchStatusRsp.MatchGameType);
                Assert.Equal(1, matchStatusRsp.MemberNum);

                await client3.SendAsync(new CS_BATTLE_OP
                {
                    ClientData = new BATTLE_CLIENT_DATA
                    {
                        OpList =
                        {
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = rodinEntityId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                                SeqId = 10,
                                EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                                {
                                    EntityInstId = rodinEntityId,
                                    SceneNumId = dungeonSceneNumId
                                }
                            }
                        }
                    }
                });

                var killMsgs = await DrainWithPingBarrierAsync(client3);
                var completeMsg = Assert.Single(killMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>());
                Assert.Equal("dung01_bossrush01_01", completeMsg.GameId);
                Assert.True(completeMsg.IsPass);
                Assert.Single(killMsgs.OfType<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>());

                var savedAfterKill = await store.LoadIfExistsAsync(uid, assets);
                Assert.NotNull(savedAfterKill);
                Assert.Equal(1, savedAfterKill!.Dungeon.Records["dung01_bossrush01_01"].ClearCount);
            } // Abrupt TCP close on client3 -> saves another Case 2 ticket while realMatchRoomCode/realPlayRoomCode are still open

            var drop3Deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uid, out _) && DateTime.UtcNow < drop3Deadline)
                await Task.Delay(20);
            Assert.False(sessions.TryGet(uid, out _));
            Assert.True(multiplayerRooms.TryGetMatchRoomState(realMatchRoomCode, out _));

            // 4. Cold login instead of seamless reconnect -> invalidates abandoned ticket AND evicts stale MatchRoom/PlayRoom/QuickMatch!
            await using (var client4 = new HeadlessClient())
            {
                await client4.ConnectAsync("127.0.0.1", gamePort);
                await client4.LoginAndCollectInitialSyncAsync(uid);

                Assert.False(multiplayerRooms.TryGetMatchRoomState(realMatchRoomCode, out _));

                await client4.SendAsync(new CS_FULL_SYNC_MULTIPLAYER_PLAY_ROOM_INFO
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                    RoomShareCode = realPlayRoomCode
                });
                await client4.SendAsync(new CS_MATCH_QUERY_STATUS());
                var coldCheckMsgs = await DrainWithPingBarrierAsync(client4);
                var stalePlayRsp = coldCheckMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC>().Single();
                Assert.NotEqual(0, stalePlayRsp.Errcode);
                var coldMatchStatus = coldCheckMsgs.OfType<SC_MATCH_QUERY_STATUS_RSP>().Single();
                Assert.Equal(0, coldMatchStatus.MemberNum);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task JsonPlayerStore_LenientNullPrimitiveAndGachaCollections_HealsWithoutWipingSave()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_lenient_json");
        const string uid = "b6nulljson1";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();
            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            var initial = await store.LoadOrCreateAsync(uid, assets);
            initial.Base.RoleName = "SurvivingEndmin";
            initial.Wallet["item_gold"] = 777_888_999L;
            var stdPool = initial.Gacha.GetOrAddPool("standard");
            stdPool.TotalPullCount = 300;
            await store.SaveAsync(initial);

            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            Assert.True(File.Exists(savePath));

            // Inject null values into non-nullable primitive fields (int, uint, long, ulong, float, double, bool)
            // and null Gacha collections / dictionary entries.
            var rootNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(savePath))!.AsObject();
            rootNode["starterResourcesSeeded"] = null;
            rootNode["adventure"]!["level"] = null;
            rootNode["adventure"]!["exp"] = null;
            rootNode["adventure"]!["curStamina"] = null;

            var firstChar = rootNode["charBag"]!["chars"]!.AsArray()[0]!.AsObject();
            firstChar["level"] = null;
            firstChar["hp"] = null;
            firstChar["ultimateSp"] = null;
            firstChar["ownTime"] = null;
            firstChar["potentialLevel"] = null;
            firstChar["isDead"] = null;

            var firstWeapon = rootNode["itemBag"]!["weapons"]!.AsArray()[0]!.AsObject();
            firstWeapon["weaponLv"] = null;
            firstWeapon["exp"] = null;

            var gachaObj = rootNode["gacha"]!.AsObject();
            gachaObj["categories"] = null;
            var poolsObj = gachaObj["pools"]!.AsObject();
            poolsObj["corrupt_null_entry"] = null;
            poolsObj["standard"]!["choicePackGranted"] = null;
            poolsObj["standard"]!["cumulativeRewardList"] = null;

            await File.WriteAllTextAsync(savePath, rootNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var reloaded = await store.LoadOrCreateAsync(uid, assets);
            var corruptBackups = Directory.GetFiles(Path.Combine(storeDir, "players"), $"{uid}.json.corrupt.*");
            Assert.Empty(corruptBackups);

            Assert.Equal("SurvivingEndmin", reloaded.Base.RoleName);
            Assert.Equal(777_888_999L, reloaded.Wallet["item_gold"]);
            Assert.True(reloaded.Adventure.Level >= 1);
            Assert.True(reloaded.CharBag.Chars[0].Level >= 1);
            Assert.True(reloaded.ItemBag.Weapons[0].WeaponLv >= 1);
            Assert.NotNull(reloaded.Gacha.Categories);
            Assert.NotNull(reloaded.Gacha.Pools);
            Assert.False(reloaded.Gacha.Pools.ContainsKey("corrupt_null_entry"));
            Assert.Equal(300, reloaded.Gacha.Pools["standard"].TotalPullCount);
            Assert.NotNull(reloaded.Gacha.Pools["standard"].CumulativeRewardList);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task ExpiredReconnectTicket_PrunedByAnotherPlayerDisconnect_EvictsRoomsAndActiveDungeon_GenerationAware()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_expired_ticket_cleanup");
        const string uidA = "b6expA01";
        const string uidB = "b6expB01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var activeDungeons = app.Services.GetRequiredService<ActiveDungeonRegistry>();
            var multiplayerRooms = app.Services.GetRequiredService<MultiplayerRoomHandlers>();
            sessions.ReconnectTtl = TimeSpan.FromMilliseconds(150);

            string roomCodeA;
            long genA1;
            ulong roleIdA;

            // 1. Player A enters a Boss Rush dungeon AND creates a MatchRoom, then abruptly disconnects (Case 2 ticket saved).
            await using (var clientA = new HeadlessClient())
            {
                await clientA.ConnectAsync("127.0.0.1", gamePort);
                await clientA.LoginAndCollectInitialSyncAsync(uidA);

                await clientA.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                int dungeonScene = 0;
                while (DateTime.UtcNow < deadline)
                {
                    var item = await clientA.ReadNextAsync(deadline - DateTime.UtcNow);
                    Assert.NotNull(item);
                    if (item!.Value.Message is SC_ENTER_SCENE_NOTIFY enter)
                    {
                        dungeonScene = enter.SceneNumId;
                        break;
                    }
                }
                await clientA.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = dungeonScene });
                await DrainWithPingBarrierAsync(clientA);

                await clientA.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                    OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.New
                });
                var createMsgs = await DrainWithPingBarrierAsync(clientA);
                roomCodeA = createMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single().RoomShareCode;

                Assert.True(sessions.TryGet(uidA, out var ctxA) && ctxA is not null);
                genA1 = ctxA!.SessionGeneration;
                roleIdA = ctxA.Player.Base.RoleId;
                Assert.True(activeDungeons.TryGet(uidA, out _));
                Assert.True(multiplayerRooms.TryGetMatchRoomState(roomCodeA, out _));
            }

            var dropA = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uidA, out _) && DateTime.UtcNow < dropA)
                await Task.Delay(20);

            // Initially retained while ticket is unexpired.
            Assert.True(activeDungeons.TryGet(uidA, out _));
            Assert.True(multiplayerRooms.TryGetMatchRoomState(roomCodeA, out _));

            // 2. Wait for Player A's ticket to expire, then have Player B disconnect to trigger pruning!
            await Task.Delay(250);
            await using (var clientB = new HeadlessClient())
            {
                await clientB.ConnectAsync("127.0.0.1", gamePort);
                await clientB.LoginAndCollectInitialSyncAsync(uidB);
            }

            var dropB = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while ((sessions.TryGet(uidB, out _) ||
                    activeDungeons.TryGet(uidA, out _) ||
                    multiplayerRooms.TryGetMatchRoomState(roomCodeA, out _)) &&
                   DateTime.UtcNow < dropB)
            {
                await Task.Delay(20);
            }

            Assert.False(activeDungeons.TryGet(uidA, out _), "Expired ticket pruning must evict Player A's ActiveDungeonInstance.");
            Assert.False(multiplayerRooms.TryGetMatchRoomState(roomCodeA, out _), "Expired ticket pruning must evict Player A's MatchRoom.");

            // 3. Generation-aware safety: a late cleanup for old genA1 must NEVER evict a newer session's room or dungeon!
            sessions.ReconnectTtl = TimeSpan.FromMinutes(5);
            await using (var clientA2 = new HeadlessClient())
            {
                await clientA2.ConnectAsync("127.0.0.1", gamePort);
                await clientA2.LoginAndCollectInitialSyncAsync(uidA);

                await clientA2.SendAsync(new CS_ENTER_DUNGEON { DungeonId = "dung01_bossrush01_01", TeamIndex = 0 });
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                int dungeonScene = 0;
                while (DateTime.UtcNow < deadline)
                {
                    var item = await clientA2.ReadNextAsync(deadline - DateTime.UtcNow);
                    Assert.NotNull(item);
                    if (item!.Value.Message is SC_ENTER_SCENE_NOTIFY enter)
                    {
                        dungeonScene = enter.SceneNumId;
                        break;
                    }
                }
                await clientA2.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = dungeonScene });
                await DrainWithPingBarrierAsync(clientA2);

                await clientA2.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                    OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.New
                });
                var createMsgs2 = await DrainWithPingBarrierAsync(clientA2);
                var roomCodeA2 = createMsgs2.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single().RoomShareCode;

                // Seed an expired ticket for old genA1 and prune it via public API -> must NOT evict newer genA2 dungeon/room!
                sessions.SaveReconnectRecord(new ReconnectSessionRecord
                {
                    Uid = uidA,
                    ReconnectToken = "stale_gen_token_a1",
                    LastRecvUpSeqid = 1,
                    NextServerSeqId = 1,
                    Level = new LevelState(),
                    ReplayFrames = [],
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-10),
                    RoleId = roleIdA,
                    SessionGeneration = genA1
                });
                await sessions.PruneAndCleanupExpiredReconnectRecordsAsync();

                Assert.True(activeDungeons.TryGet(uidA, out var newInst) && newInst!.SessionGeneration != genA1);
                Assert.True(multiplayerRooms.TryGetMatchRoomState(roomCodeA2, out _));
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task OfflineMatchRoomToPlayRoomTransition_Case2Reconnect_ReconcilesRoomCodeAndAllowsCodelessReady()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_match_to_play_reconnect");
        const string hostUid = "b6host01";
        const string guestUid = "b6guest01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var host = new HeadlessClient();
            await host.ConnectAsync("127.0.0.1", gamePort);
            await host.LoginAndCollectInitialSyncAsync(hostUid);

            await host.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.New
            });
            var hostCreate = await DrainWithPingBarrierAsync(host);
            var matchRoomCode = hostCreate.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single().RoomShareCode;

            string guestToken;
            ulong guestLastDown;
            await using (var guest1 = new HeadlessClient())
            {
                await guest1.ConnectAsync("127.0.0.1", gamePort);
                var gSync = await guest1.LoginAndCollectInitialSyncAsync(guestUid);
                guestToken = gSync.OfType<SC_LOGIN>().Single().ReconnectToken;

                await guest1.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
                {
                    GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                    OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.Join,
                    RoomShareCode = matchRoomCode
                });
                var joinMsgs = await DrainWithPingBarrierAsync(guest1);
                Assert.Equal(0, joinMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single().Errcode);
                guestLastDown = guest1.LastReceivedDownSeqId;
            } // Abrupt disconnect by guest -> Case 2 ticket saved with ActiveMatchRoomCode = matchRoomCode, ActivePlayRoomCode = ""

            var dropGuest = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(guestUid, out _) && DateTime.UtcNow < dropGuest)
                await Task.Delay(20);
            Assert.False(sessions.TryGet(guestUid, out _));

            // Host starts play while guest is offline, transitioning MatchRoom -> PlayRoom, and reports ready.
            await host.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = MultiplayerRoomHandlers.GameIdBlackjack,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.StartPlay,
                RoomShareCode = matchRoomCode
            });
            var startMsgs = await DrainWithPingBarrierAsync(host);
            var enterPlayNotify = startMsgs.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>().Single();
            var playRoomCode = enterPlayNotify.RoomShareCode;
            Assert.False(string.IsNullOrWhiteSpace(playRoomCode));

            await host.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = MultiplayerRoomHandlers.GameIdBlackjack
            });
            var hostReadyMsgs = await DrainWithPingBarrierAsync(host);
            Assert.Equal(0, hostReadyMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_REPORT_READY>().Single().Errcode);

            // Guest seamlessly reconnects via Case 2 ticket -> must reconcile ActivePlayRoomCode & emit PlayRoom sync!
            await using var guest2 = new HeadlessClient();
            await guest2.ConnectAsync("127.0.0.1", gamePort);
            await guest2.SendAsync(new CS_LOGIN
            {
                Uid = guestUid,
                ClientVersion = "1.7.2",
                ReconnectToken = guestToken,
                LastRecvDownSeqid = guestLastDown
            });

            var gLoginFrame = await guest2.ReadNextRawAsync();
            Assert.NotNull(gLoginFrame);
            Assert.True(Assert.IsType<SC_LOGIN>(gLoginFrame!.Value.Message).IsReconnect);

            ulong lastDown = 0;
            while (true)
            {
                var item = await guest2.ReadNextRawAsync();
                Assert.NotNull(item);
                lastDown = item!.Value.Head.DownSeqid;
                if (item.Value.Message is SC_RECONNECT_INCR)
                    break;
            }
            guest2.SetExpectedDownSeqId(lastDown + 1);

            Assert.True(sessions.TryGet(guestUid, out var guestCtx) && guestCtx is not null);
            Assert.Equal("", guestCtx!.ActiveMatchRoomCode);
            Assert.Equal(playRoomCode, guestCtx.ActivePlayRoomCode);

            var postIncrMsgs = await DrainWithPingBarrierAsync(guest2);
            var guestEnterPlay = Assert.Single(postIncrMsgs.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>());
            Assert.Equal(playRoomCode, guestEnterPlay.RoomShareCode);
            var guestSyncPlay = Assert.Single(postIncrMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC>());
            Assert.Equal(playRoomCode, guestSyncPlay.RoomShareCode);

            // Code-less ready request from returning guest MUST succeed and transition the PlayRoom to Playing!
            await guest2.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = MultiplayerRoomHandlers.GameIdBlackjack
            });
            var guestReadyMsgs = await DrainWithPingBarrierAsync(guest2);
            var readyRsp = guestReadyMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_REPORT_READY>().Single();
            Assert.Equal(0, readyRsp.Errcode);
            Assert.Equal(playRoomCode, readyRsp.RoomShareCode);
            Assert.Contains(
                guestReadyMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY>(),
                s => s.RoomShareCode == playRoomCode && s.State == MULTIPLAYER_PLAY_ROOM_STATUS.Playing);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task QuickMatch_ValidReconnectWindowPreservesQueue_AndColdLoginCleanupRunsBeforeRegister()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_quickmatch_reconnect_and_cold");
        const string uidA = "b6qmA01";
        const string uidB = "b6qmB01";
        const string uidC = "b6qmC01";
        const string uidD = "b6qmD01";
        const string uidE = "b6qmE01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            // --- Part 1 (P2-8): Doudizhu 3-player queue preserves disconnected player with valid ticket ---
            string tokenA;
            ulong downA;
            await using (var clientA = new HeadlessClient())
            {
                await clientA.ConnectAsync("127.0.0.1", gamePort);
                tokenA = (await clientA.LoginAndCollectInitialSyncAsync(uidA)).OfType<SC_LOGIN>().Single().ReconnectToken;
                await clientA.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MultiplayerRoomHandlers.MatchGameTypeDoudizhu });
                await DrainWithPingBarrierAsync(clientA);
                downA = clientA.LastReceivedDownSeqId;
            }

            var waitA = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uidA, out _) && DateTime.UtcNow < waitA)
                await Task.Delay(20);
            Assert.True(sessions.HasActiveReconnectTicket(uidA));

            await using var clientB = new HeadlessClient();
            await clientB.ConnectAsync("127.0.0.1", gamePort);
            await clientB.LoginAndCollectInitialSyncAsync(uidB);
            await clientB.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MultiplayerRoomHandlers.MatchGameTypeDoudizhu });
            await DrainWithPingBarrierAsync(clientB);

            await using (var clientA2 = new HeadlessClient())
            {
                await clientA2.ConnectAsync("127.0.0.1", gamePort);
                await clientA2.SendAsync(new CS_LOGIN
                {
                    Uid = uidA,
                    ClientVersion = "1.7.2",
                    ReconnectToken = tokenA,
                    LastRecvDownSeqid = downA
                });
                Assert.True(Assert.IsType<SC_LOGIN>((await clientA2.ReadNextRawAsync())!.Value.Message).IsReconnect);
                ulong lastDownA2 = 0;
                while (true)
                {
                    var item = await clientA2.ReadNextRawAsync();
                    lastDownA2 = item!.Value.Head.DownSeqid;
                    if (item.Value.Message is SC_RECONNECT_INCR)
                        break;
                }
                clientA2.SetExpectedDownSeqId(lastDownA2 + 1);

                await clientA2.SendAsync(new CS_MATCH_QUERY_STATUS());
                var statusMsgs = await DrainWithPingBarrierAsync(clientA2);
                var status = statusMsgs.OfType<SC_MATCH_QUERY_STATUS_RSP>().Single();
                Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeDoudizhu, status.MatchGameType);
                Assert.Equal(2, status.MemberNum);

                await clientA2.SendAsync(new CS_QUICK_MATCH_CANCEL());
                await DrainWithPingBarrierAsync(clientA2);
            }
            await clientB.SendAsync(new CS_QUICK_MATCH_CANCEL());
            await DrainWithPingBarrierAsync(clientB);

            // --- Part 2 (P2-8 + P1-4): Blackjack 2-player queue matches offline player with valid ticket -> PlayRoom reconciled on reconnect ---
            string tokenC;
            ulong downC;
            await using (var clientC = new HeadlessClient())
            {
                await clientC.ConnectAsync("127.0.0.1", gamePort);
                tokenC = (await clientC.LoginAndCollectInitialSyncAsync(uidC)).OfType<SC_LOGIN>().Single().ReconnectToken;
                await clientC.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MultiplayerRoomHandlers.MatchGameTypeBlackjack });
                await DrainWithPingBarrierAsync(clientC);
                downC = clientC.LastReceivedDownSeqId;
            }

            var waitC = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uidC, out _) && DateTime.UtcNow < waitC)
                await Task.Delay(20);

            await using var clientD = new HeadlessClient();
            await clientD.ConnectAsync("127.0.0.1", gamePort);
            await clientD.LoginAndCollectInitialSyncAsync(uidD);
            await clientD.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MultiplayerRoomHandlers.MatchGameTypeBlackjack });
            var matchMsgsD = await DrainWithPingBarrierAsync(clientD);
            var matchedPlayCode = matchMsgsD.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>().Single().RoomShareCode;

            await using (var clientC2 = new HeadlessClient())
            {
                await clientC2.ConnectAsync("127.0.0.1", gamePort);
                await clientC2.SendAsync(new CS_LOGIN
                {
                    Uid = uidC,
                    ClientVersion = "1.7.2",
                    ReconnectToken = tokenC,
                    LastRecvDownSeqid = downC
                });
                Assert.True(Assert.IsType<SC_LOGIN>((await clientC2.ReadNextRawAsync())!.Value.Message).IsReconnect);
                ulong lastDownC2 = 0;
                while (true)
                {
                    var item = await clientC2.ReadNextRawAsync();
                    lastDownC2 = item!.Value.Head.DownSeqid;
                    if (item.Value.Message is SC_RECONNECT_INCR)
                        break;
                }
                clientC2.SetExpectedDownSeqId(lastDownC2 + 1);

                Assert.True(sessions.TryGet(uidC, out var ctxC2) && ctxC2 is not null);
                Assert.Equal(0, ctxC2!.ActiveQuickMatchGameType);
                Assert.Equal(matchedPlayCode, ctxC2.ActivePlayRoomCode);

                var postC2 = await DrainWithPingBarrierAsync(clientC2);
                Assert.Contains(postC2.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>(), m => m.RoomShareCode == matchedPlayCode);
                Assert.Contains(postC2.OfType<SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC>(), m => m.RoomShareCode == matchedPlayCode);
            }

            // --- Part 3 (P1-5): Cold-login abandoned cleanup MUST run BEFORE Register(ctx) ---
            await using (var clientE1 = new HeadlessClient())
            {
                await clientE1.ConnectAsync("127.0.0.1", gamePort);
                await clientE1.LoginAndCollectInitialSyncAsync(uidE);
                await clientE1.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MultiplayerRoomHandlers.MatchGameTypeDoudizhu });
                await DrainWithPingBarrierAsync(clientE1);
            }

            var waitE = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uidE, out _) && DateTime.UtcNow < waitE)
                await Task.Delay(20);

            bool? wasRegisteredDuringCleanup = null;
            sessions.RegisterAbandonedReconnectCleanupHook((cleanupUid, _, _) =>
            {
                if (string.Equals(cleanupUid, uidE, StringComparison.OrdinalIgnoreCase))
                    wasRegisteredDuringCleanup = sessions.TryGet(uidE, out _);
                return Task.CompletedTask;
            });

            await using (var clientE2 = new HeadlessClient())
            {
                await clientE2.ConnectAsync("127.0.0.1", gamePort);
                await clientE2.LoginAndCollectInitialSyncAsync(uidE);

                Assert.Equal(false, wasRegisteredDuringCleanup);
                await clientE2.SendAsync(new CS_MATCH_QUERY_STATUS());
                var eStatus = (await DrainWithPingBarrierAsync(clientE2)).OfType<SC_MATCH_QUERY_STATUS_RSP>().Single();
                Assert.Equal(0, eStatus.MatchGameType);
                Assert.Equal(0, eStatus.MemberNum);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task SeamlessReconnect_StalledSlowReader_BoundedByOverallReplayDeadline_UnblocksReplacementLogin()
    {
        var (confPort, gamePort, adminPort) = ReserveThreePorts();
        var storeDir = TestPaths.CreateTempDir("batch6_replay_deadline");
        const string uid = "b6rdeadl1";

        try
        {
            var opts = CreateOptions(confPort, gamePort, adminPort, storeDir);
            opts.SendTimeoutSeconds = 5;
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();
            sessions.ReconnectReplayDeadline = TimeSpan.FromMilliseconds(400);

            var player = await store.LoadOrCreateAsync(uid, assets);

            // Seed a ticket containing 220 large replay frames (~32KB each = ~7MB total) to fill OS loopback TCP buffers.
            const string seededToken = "stalled_reader_token_01";
            var bigPayload = new byte[32 * 1024];
            Array.Fill(bigPayload, (byte)0x5A);
            var replayFrames = new List<(ulong DownSeqId, byte[] FrameBytes)>(220);
            for (ulong seq = 10; seq < 230; seq++)
                replayFrames.Add((seq, bigPayload));

            sessions.SaveReconnectRecord(new ReconnectSessionRecord
            {
                Uid = uid,
                ReconnectToken = seededToken,
                LastRecvUpSeqid = 5,
                NextServerSeqId = 230,
                Level = new LevelState(),
                ReplayFrames = replayFrames,
                ReplayEvictedUpToDownSeqId = 0,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5),
                RoleId = player.Base.RoleId,
                SessionGeneration = 9001
            });

            using var stalledTcp = new TcpClient { ReceiveBufferSize = 1024, NoDelay = true };
            await stalledTcp.ConnectAsync("127.0.0.1", gamePort);
            var loginBytes = PacketFrameCodec.Encode(
                MessageRegistry.GetCsMessageId<CS_LOGIN>(),
                upSeqId: 1,
                downSeqId: 0,
                new CS_LOGIN
                {
                    Uid = uid,
                    ClientVersion = "1.7.2",
                    ReconnectToken = seededToken,
                    LastRecvDownSeqid = 9
                });
            await stalledTcp.GetStream().WriteAsync(loginBytes);
            await stalledTcp.GetStream().FlushAsync();

            // Give the server a moment to enter the replay loop, then issue a replacement cold login.
            await Task.Delay(80);
            var sw = Stopwatch.StartNew();
            await using var replacement = new HeadlessClient();
            await replacement.ConnectAsync("127.0.0.1", gamePort);
            var sync = await replacement.LoginAndCollectInitialSyncAsync(uid);
            sw.Stop();

            Assert.Contains(sync, m => m is SC_LOGIN);
            Assert.True(
                sw.Elapsed < TimeSpan.FromSeconds(5),
                $"Replacement login should unblock quickly via overall replay deadline (elapsed={sw.Elapsed.TotalMilliseconds:0}ms).");

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task JsonPlayerStore_Round2Hardening_QuotedRoleId_NullSchemaAndLists_KeyOverflow_AndNullDungeonRecords()
    {
        var storeDir = TestPaths.CreateTempDir("batch6_r2_json_hardening");
        try
        {
            var opts = new ServerOptions
            {
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };
            using var assets = new AssetManager(opts, NullLogger<AssetManager>.Instance);
            await assets.LoadAllAsync(enableHotReload: false);
            var store1 = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);

            // --- 1. Quoted roleId ("2") must be indexed identically to numeric roleId across restarts (P1-7) ---
            var p1 = await store1.LoadOrCreateAsync("r2role01", assets);
            Assert.Equal(1UL, p1.Base.RoleId);
            var p2 = await store1.LoadOrCreateAsync("r2role02", assets);
            Assert.Equal(2UL, p2.Base.RoleId);

            var p2Path = Path.Combine(storeDir, "players", "r2role02.json");
            var p2Node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(p2Path))!.AsObject();
            p2Node["base"]!["roleId"] = "2";
            await File.WriteAllTextAsync(p2Path, p2Node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var restartedStore = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            var p3 = await restartedStore.LoadOrCreateAsync("r2role03", assets);
            Assert.Equal(3UL, p3.Base.RoleId);
            var p2Reloaded = await restartedStore.LoadOrCreateAsync("r2role02", assets);
            Assert.Equal(2UL, p2Reloaded.Base.RoleId);

            // --- 2. schemaVersion: null, cumulativeRewardList: [null], and nested null Dungeon.Records (P2-10 & P2-12) ---
            var healUid = "r2heal01";
            var seeded = await restartedStore.LoadOrCreateAsync(healUid, assets);
            seeded.Adventure.Exp = 12345;
            seeded.Gacha.GetOrAddPool("beginner").TotalPullCount = 40;
            await restartedStore.SaveAsync(seeded);

            var healPath = Path.Combine(storeDir, "players", $"{healUid}.json");
            var healNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(healPath))!.AsObject();
            healNode["schemaVersion"] = null;
            healNode["gacha"]!["pools"]!["beginner"]!["cumulativeRewardList"] = new System.Text.Json.Nodes.JsonArray((System.Text.Json.Nodes.JsonNode?)null);
            healNode["dungeon"]!["records"] = new System.Text.Json.Nodes.JsonObject
            {
                ["dung01_bossrush01_01"] = null
            };
            healNode["dungeon"]!["racingRecords"] = new System.Text.Json.Nodes.JsonObject
            {
                ["race_null_test"] = null
            };
            healNode["charBag"]!["teams"]!.AsArray().Add(null);
            await File.WriteAllTextAsync(healPath, healNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var healed = await restartedStore.LoadOrCreateAsync(healUid, assets);
            Assert.Equal(PlayerSaveData.CurrentSchemaVersion, healed.SchemaVersion);
            Assert.Equal(12345, healed.Adventure.Exp);
            Assert.Empty(healed.Gacha.Pools["beginner"].CumulativeRewardList);
            Assert.False(healed.Dungeon.Records.ContainsKey("dung01_bossrush01_01"));
            Assert.False(healed.Dungeon.RacingRecords.ContainsKey("race_null_test"));
            Assert.All(healed.CharBag.Teams, t => Assert.NotNull(t));

            var playersDir = Path.Combine(storeDir, "players");
            Assert.NotEmpty(Directory.GetFiles(playersDir, $"{healUid}.json.healed.*.bak"));
            Assert.Empty(Directory.GetFiles(playersDir, $"{healUid}.json.corrupt.*"));

            // --- 3. Numeric dictionary key overflow (int32 & ulong) triggers JsonException corrupt backup recovery (P2-11) ---
            var ovfUid = "r2ovf01";
            var ovfSeed = await restartedStore.LoadOrCreateAsync(ovfUid, assets);
            ovfSeed.Base.RoleName = "BeforeOverflow";
            await restartedStore.SaveAsync(ovfSeed);

            var ovfPath = Path.Combine(storeDir, "players", $"{ovfUid}.json");
            var ovfNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(ovfPath))!.AsObject();
            ovfNode["bitset"] = new System.Text.Json.Nodes.JsonObject
            {
                ["2147483648"] = new System.Text.Json.Nodes.JsonArray(1)
            };
            await File.WriteAllTextAsync(ovfPath, ovfNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var recovered = await restartedStore.LoadOrCreateAsync(ovfUid, assets);
            Assert.NotNull(recovered);
            Assert.NotEmpty(recovered.CharBag.Chars);
            Assert.NotEmpty(Directory.GetFiles(playersDir, $"{ovfUid}.json.corrupt.*"));

            var ulongOvfUid = "r2ovf02";
            await restartedStore.LoadOrCreateAsync(ulongOvfUid, assets);
            var ulongOvfPath = Path.Combine(storeDir, "players", $"{ulongOvfUid}.json");
            var ulongNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(ulongOvfPath))!.AsObject();
            ulongNode["social"]!["friends"] = new System.Text.Json.Nodes.JsonObject
            {
                ["99999999999999999999999"] = new System.Text.Json.Nodes.JsonObject()
            };
            await File.WriteAllTextAsync(ulongOvfPath, ulongNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var recoveredUlong = await restartedStore.LoadOrCreateAsync(ulongOvfUid, assets);
            Assert.NotNull(recoveredUlong);
            Assert.NotEmpty(Directory.GetFiles(playersDir, $"{ulongOvfUid}.json.corrupt.*"));
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }
}
