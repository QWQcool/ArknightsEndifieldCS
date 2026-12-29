using System.Net;
using System.Net.Sockets;
using System.Text;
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

public sealed class Batch3ConcurrencyTests
{
    private static ServerOptions CreateOptions(int confPort, int gamePort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = false
    };

    private static (int ConfPort, int GamePort) ReserveTwoPorts()
    {
        using var l1 = new TcpListener(IPAddress.Loopback, 0);
        using var l2 = new TcpListener(IPAddress.Loopback, 0);
        l1.Start();
        l2.Start();
        return (((IPEndPoint)l1.LocalEndpoint).Port, ((IPEndPoint)l2.LocalEndpoint).Port);
    }

    private static async Task<AssetManager> CreateLoadedAssetsAsync(string storeDir)
    {
        var assets = new AssetManager(CreateOptions(0, 0, storeDir), NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);
        return assets;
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
    public async Task P0_01_OversizedDepot_ChunksFramesSafely_AndOversizedBlueprintRejected()
    {
        var (confPort, gamePort) = ReserveTwoPorts();
        var storeDir = TestPaths.CreateTempDir("batch3_p0_01");
        const string uid = "b3chunk01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            // Pre-populate > 65KB worth of stackable items in depot 10 so initial sync exceeds u16 frame limit if unchunked.
            var player = await store.LoadOrCreateAsync(uid, assets);
            var depot10 = player.ItemBag.GetOrAddDepot(10);
            for (int i = 0; i < 2400; i++)
            {
                depot10[$"item_chunk_pad_{i:D4}_extra_length_padding_abcdef"] = i + 1;
            }
            await store.SaveAsync(player);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);

            Assert.Contains(sync, m => m is SC_ITEM_BAG_SCOPE_SYNC);
            var mods = sync.OfType<SC_ITEM_BAG_SCOPE_MODIFY>().ToList();
            Assert.NotEmpty(mods);
            foreach (var msg in sync.Where(m => m is SC_ITEM_BAG_SCOPE_SYNC or SC_ITEM_BAG_SCOPE_MODIFY))
            {
                Assert.True(msg.CalculateSize() <= LoginSyncService.MaxSafeFrameBodyBytes,
                    $"Frame {msg.GetType().Name} exceeded safe body size: {msg.CalculateSize()}");
            }

            int totalPadItems = mods
                .SelectMany(m => m.Depot.Values)
                .SelectMany(d => d.Items.Keys)
                .Concat(sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>()
                    .SelectMany(s => s.Depot.Values)
                    .SelectMany(d => d.StackableItems.Keys))
                .Where(k => k.StartsWith("item_chunk_pad_", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .Count();
            Assert.Equal(2400, totalPadItems);

            // Oversized blueprint (>50KB) must be rejected without crashing or locking out login.
            await client.SendAsync(new CS_FACTORY_SAVE_BLUE_PRINT
            {
                Index = "bp_big",
                BluePrintData = new CSD_FACTORY_BLUE_PRINT_DATA
                {
                    Name = new string('X', 55_000)
                }
            });
            var bpRsp = await client.ExpectAsync<SC_FACTORY_SAVE_BLUE_PRINT>();
            Assert.Equal("bp_big", bpRsp.Index);
            var reloaded = await store.LoadIfExistsAsync(uid, assets);
            Assert.DoesNotContain(reloaded!.Factory.Blueprints, bp => bp.Name.StartsWith("XXXX", StringComparison.Ordinal));

            // Login trim guard on pre-existing oversized blueprint list.
            reloaded.Factory.Blueprints.Add(new FactoryBlueprintRecord
            {
                BpUid = 9001,
                Name = new string('A', 35_000),
                RawProtoBase64 = Convert.ToBase64String(new CSD_FACTORY_BLUE_PRINT_DATA
                {
                    Name = new string('A', 35_000)
                }.ToByteArray())
            });
            reloaded.Factory.Blueprints.Add(new FactoryBlueprintRecord
            {
                BpUid = 9002,
                Name = new string('B', 35_000),
                RawProtoBase64 = Convert.ToBase64String(new CSD_FACTORY_BLUE_PRINT_DATA
                {
                    Name = new string('B', 35_000)
                }.ToByteArray())
            });
            var trimmedSync = FactoryAdvancedHandlers.BuildBluePrintMgrSync(reloaded);
            Assert.True(trimmedSync.CalculateSize() <= LoginSyncService.MaxSafeFrameBodyBytes);
            Assert.True(trimmedSync.BluePrintInfo.Count < 2);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task P0_02_CardEngines_ConvertSeatToNpc_FinishesWithoutDeadlock()
    {
        var storeDir = TestPaths.CreateTempDir("batch3_p0_02");
        try
        {
            var assets = await CreateLoadedAssetsAsync(storeDir);

        // Doudizhu: 3 humans -> convert all to NPC -> game completes cleanly.
        var ddz = new DoudizhuGameEngine(
        [
            new RoomEngineSeat(1, 1001, IsNpc: false, SeatId: 0),
            new RoomEngineSeat(2, 1002, IsNpc: false, SeatId: 1),
            new RoomEngineSeat(3, 1003, IsNpc: false, SeatId: 2)
        ], new Random(42));
        ddz.Start();
        Assert.True(ddz.ConvertSeatToNpc(1001));
        Assert.True(ddz.ConvertSeatToNpc(1002));
        Assert.True(ddz.ConvertSeatToNpc(1003));
        Assert.False(ddz.ConvertSeatToNpc(1003));
        var ddzEvents = ddz.AdvanceNpcTurns();
        Assert.NotEmpty(ddzEvents);
        Assert.True(ddz.IsFinished);

        // Blackjack: 2 humans -> convert both before first round -> game auto-advances and finishes.
        var bj = new BlackjackV1D7GameEngine(
        [
            new RoomEngineSeat(1, 2001, IsNpc: false, SeatId: 0),
            new RoomEngineSeat(2, 2002, IsNpc: false, SeatId: 1)
        ], assets, maxRounds: 1, new Random(7));
        bj.Start();
        _ = bj.ConvertSeatToNpc(2001);
        var bjEvents = bj.ConvertSeatToNpc(2002);
        Assert.NotEmpty(bjEvents);
        Assert.True(bj.IsFinished);

        // Demo: 2 humans -> convert both -> AdvanceNpcTurns finishes all rounds.
        var demo = new DemoGameEngine(
        [
            new RoomEngineSeat(1, 3001, IsNpc: false, SeatId: 0),
            new RoomEngineSeat(2, 3002, IsNpc: false, SeatId: 1)
        ], maxRounds: 2, new Random(13));
        demo.Start();
        Assert.True(demo.ConvertSeatToNpc(3001));
        Assert.True(demo.ConvertSeatToNpc(3002));
        var demoEvents = demo.AdvanceNpcTurns();
        Assert.NotEmpty(demoEvents);
        Assert.True(demo.IsFinished);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task P1_10_11_12_13_SessionUnregister_CaseInsensitiveUid_CorruptBackup_AndStoryPreset()
    {
        var storeDir = TestPaths.CreateTempDir("batch3_p1_store");
        try
        {
            var opts = CreateOptions(0, 0, storeDir);
            var assets = await CreateLoadedAssetsAsync(storeDir);
            var store = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);

            // P1-11: case-insensitive UID mapping in JsonPlayerStore.
            var first = await store.LoadOrCreateAsync("CaseUid1", assets);
            var second = await store.LoadOrCreateAsync("caseuid1", assets);
            Assert.Equal(first.Base.RoleId, second.Base.RoleId);
            Assert.Equal("CaseUid1", second.Uid);

            // P1-10: SessionRegistry atomic Unregister + superseded SaveAsync no-op + case-insensitive lookup.
            var registry = new SessionRegistry();
            var ctxOld = new PlayerSessionContext(null!, first, assets, store);
            var ctxNew = new PlayerSessionContext(null!, second, assets, store);
            registry.Register(ctxOld);
            Assert.True(registry.TryGet("CASEUID1", out var lookedUp) && ReferenceEquals(lookedUp, ctxOld));
            registry.Register(ctxNew);
            Assert.True(ctxOld.IsSuperseded);
            Assert.False(registry.Unregister(ctxOld));
            Assert.True(registry.IsCurrent(ctxNew));

            var markerName = "SupersededShouldNotSave";
            var originalName = first.Base.RoleName;
            first.Base.RoleName = markerName;
            await ctxOld.SaveAsync(CancellationToken.None);
            first.Base.RoleName = originalName;
            var afterSupersededSave = await store.LoadIfExistsAsync("CaseUid1", assets);
            Assert.NotEqual(markerName, afterSupersededSave!.Base.RoleName);

            Assert.True(registry.Unregister(ctxNew));
            Assert.False(registry.Unregister(ctxNew));

            // P1-12: Corrupt JSON creates unique .corrupt.<ts>.<guid> backup without overwriting earlier corrupt files.
            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            var corruptPath = Path.Combine(playersDir, "corrupt01.json");
            await File.WriteAllTextAsync(corruptPath, "{broken_json_1", Encoding.UTF8);
            _ = await store.LoadOrCreateAsync("corrupt01", assets);
            await File.WriteAllTextAsync(corruptPath, "{broken_json_2", Encoding.UTF8);
            _ = await store.LoadOrCreateAsync("corrupt01", assets);
            var backups = Directory.GetFiles(playersDir, "corrupt01.json.corrupt.*");
            Assert.Equal(2, backups.Length);

            // P1-13: Legacy schema v2 save with Preset = "story" preserves story preset on migration.
            var storySave = DefaultPlayerFactory.CreateDefault("story01", assets);
            storySave.SchemaVersion = 2;
            storySave.Preset = "story";
            storySave.Base.Level = 12;
            storySave.Adventure.Level = 12;
            DefaultPlayerFactory.EnsureSchemaDefaults(storySave, assets);
            Assert.Equal(PlayerSaveData.CurrentSchemaVersion, storySave.SchemaVersion);
            Assert.Equal("story", storySave.Preset);
            Assert.Equal(12u, storySave.Base.Level);
            Assert.Equal(12, storySave.Adventure.Level);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task P1_14_MutateTwoPlayersAsync_NoLostUpdatesUnderConcurrency()
    {
        var storeDir = TestPaths.CreateTempDir("batch3_p1_14");
        try
        {
            var opts = CreateOptions(0, 0, storeDir);
            var assets = await CreateLoadedAssetsAsync(storeDir);
            var store = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            var aInit = await store.LoadOrCreateAsync("chata01", assets);
            var bInit = await store.LoadOrCreateAsync("chatb01", assets);
            var peerA = aInit.Base.RoleId;
            var peerB = bInit.Base.RoleId;

            var tasks = Enumerable.Range(0, 20).Select(i =>
                i % 2 == 0
                    ? store.MutateTwoPlayersAsync("chata01", "chatb01", assets, null, null, (a, b) =>
                    {
                        if (!a.Social.ChatThreads.TryGetValue(peerB, out var ta))
                            a.Social.ChatThreads[peerB] = ta = new FriendChatThreadRecord { PeerRoleId = peerB };
                        if (!b.Social.ChatThreads.TryGetValue(peerA, out var tb))
                            b.Social.ChatThreads[peerA] = tb = new FriendChatThreadRecord { PeerRoleId = peerA };
                        uint idx = Math.Max(ta.NewestIndex, tb.NewestIndex) + 1;
                        ta.NewestIndex = idx;
                        tb.NewestIndex = idx;
                        ta.Messages.Add(new FriendChatMsgRecord { MsgIndex = idx, OwnerId = peerA });
                        tb.Messages.Add(new FriendChatMsgRecord { MsgIndex = idx, OwnerId = peerA });
                        return Task.FromResult(true);
                    })
                    : store.MutateTwoPlayersAsync("chatb01", "chata01", assets, null, null, (b, a) =>
                    {
                        if (!a.Social.ChatThreads.TryGetValue(peerB, out var ta))
                            a.Social.ChatThreads[peerB] = ta = new FriendChatThreadRecord { PeerRoleId = peerB };
                        if (!b.Social.ChatThreads.TryGetValue(peerA, out var tb))
                            b.Social.ChatThreads[peerA] = tb = new FriendChatThreadRecord { PeerRoleId = peerA };
                        uint idx = Math.Max(ta.NewestIndex, tb.NewestIndex) + 1;
                        ta.NewestIndex = idx;
                        tb.NewestIndex = idx;
                        ta.Messages.Add(new FriendChatMsgRecord { MsgIndex = idx, OwnerId = peerB });
                        tb.Messages.Add(new FriendChatMsgRecord { MsgIndex = idx, OwnerId = peerB });
                        return Task.FromResult(true);
                    }));

            await Task.WhenAll(tasks);

            var reloadedA = await store.LoadIfExistsAsync("chata01", assets);
            var reloadedB = await store.LoadIfExistsAsync("chatb01", assets);
            Assert.Equal(20, reloadedA!.Social.ChatThreads[peerB].Messages.Count);
            Assert.Equal(20, reloadedB!.Social.ChatThreads[peerA].Messages.Count);
            Assert.Equal(20u, reloadedA.Social.ChatThreads[peerB].NewestIndex);
            Assert.Equal(20u, reloadedB.Social.ChatThreads[peerA].NewestIndex);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public void P1_16_QuickMatchMapping_DemoAndBlackjackAreNotSwapped()
    {
        Assert.Equal(2, MultiplayerRoomHandlers.MatchGameTypeToRoomGameId(MultiplayerRoomHandlers.MatchGameTypeDemo));
        Assert.Equal(1, MultiplayerRoomHandlers.MatchGameTypeToRoomGameId(MultiplayerRoomHandlers.MatchGameTypeBlackjack));
        Assert.Equal(3, MultiplayerRoomHandlers.MatchGameTypeToRoomGameId(MultiplayerRoomHandlers.MatchGameTypeDoudizhu));
        Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeDemo, MultiplayerRoomHandlers.RoomGameIdToMatchGameType(2));
        Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeBlackjack, MultiplayerRoomHandlers.RoomGameIdToMatchGameType(1));
        Assert.Equal(MultiplayerRoomHandlers.MatchGameTypeDoudizhu, MultiplayerRoomHandlers.RoomGameIdToMatchGameType(3));
    }

    [Fact]
    public async Task P1_15_MailAttachment_IsIdempotentAcrossRepeatedClaims()
    {
        var (confPort, gamePort) = ReserveTwoPorts();
        var storeDir = TestPaths.CreateTempDir("batch3_p1_15");
        const string uid = "b3mail01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            var player = await store.LoadOrCreateAsync(uid, assets);
            var mailId = 999123UL;
            player.Mail.Mails.Add(new MailRecord
            {
                MailId = mailId,
                Title = "Idempotency Test",
                IsAttachmentGot = false,
                Attachments = [new MailAttachmentRecord { ItemId = "item_gold", Count = 5000 }]
            });
            await store.SaveAsync(player);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var goldBefore = sync.OfType<SC_SYNC_WALLET>().Single().MoneyList
                .FirstOrDefault(c => c.Id == "item_gold")?.Amount ?? 0L;

            await client.SendAsync(new CS_GET_MAIL_ATTACHMENT { MailId = mailId });
            _ = await client.ExpectAsync<SC_GET_MAIL_ATTACHMENT>();
            await client.SendAsync(new CS_GET_MAIL_ATTACHMENT { MailId = mailId });
            _ = await client.ExpectAsync<SC_GET_MAIL_ATTACHMENT>();

            var after = await store.LoadIfExistsAsync(uid, assets);
            var goldAfter = after!.Wallet.TryGetValue("item_gold", out var g) ? g : 0L;
            Assert.Equal(goldBefore + 5000L, goldAfter);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task JsonPlayerStore_SaveAsync_RetriesTransientExternalFileLock()
    {
        var storeDir = TestPaths.CreateTempDir("batch3_transient_lock");
        const string uid = "lock01";
        try
        {
            var opts = CreateOptions(0, 0, storeDir);
            var assets = await CreateLoadedAssetsAsync(storeDir);
            var store = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);

            var player = await store.LoadOrCreateAsync(uid, assets);
            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            Assert.True(File.Exists(savePath));

            // Simulate an external reader (e.g., AV scanner / Git / IDE watcher) opening the file without FileShare.Delete.
            var lockStream = new FileStream(savePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var releaseTask = Task.Run(async () =>
            {
                await Task.Delay(80);
                lockStream.Dispose();
            });

            player.Base.RoleName = "AfterTransientLock";
            await store.SaveAsync(player);
            await releaseTask;

            var reloaded = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(reloaded);
            Assert.Equal("AfterTransientLock", reloaded!.Base.RoleName);
            Assert.Empty(Directory.GetFiles(Path.Combine(storeDir, "players"), "*.tmp"));
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task SceneMove_ThrottlesRapidDiskSaves_AndSurvivesPersistentSaveFailure()
    {
        var storeDir = TestPaths.CreateTempDir("batch3_move_throttle");
        const string uid = "move01";
        try
        {
            var opts = CreateOptions(0, 0, storeDir);
            var assets = await CreateLoadedAssetsAsync(storeDir);
            var backing = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            var counting = new CountingFaultablePlayerStore(backing);
            var player = await backing.LoadOrCreateAsync(uid, assets);

            var sceneService = new SceneService(
                NullLogger<SceneService>.Instance,
                new TrainerStateStore(),
                new ActiveDungeonRegistry());
            var ctx = new PlayerSessionContext(null!, player, assets, counting);
            sceneService.RespawnCharTeam(ctx);

            var leaderId = player.CharBag.Teams[player.CharBag.CurrTeamIndex].LeaderObjId;
            var levelId = player.Scene.LevelId;

            // 1. 10 rapid walking packets should only trigger 1 immediate disk save, while updating memory every time.
            for (int i = 1; i <= 10; i++)
            {
                await sceneService.OnMoveObjectMoveAsync(ctx, new CS_MOVE_OBJECT_MOVE
                {
                    MoveInfo =
                    {
                        new MOVE_OBJECT_MOVE_INFO
                        {
                            Objid = leaderId,
                            SceneNumId = levelId,
                            MotionInfo = new MOTION_INFO
                            {
                                Position = new VECTOR { X = i * 2f, Y = 5f, Z = -i * 3f },
                                Rotation = new VECTOR { X = 0f, Y = 90f, Z = 0f },
                                State = MOTION_STATE.MotionWalk
                            }
                        }
                    }
                }, CancellationToken.None);
            }

            Assert.Equal(1, counting.SaveCount);
            Assert.True(ctx.HasPendingMoveSave);
            Assert.Equal(20f, ctx.Player.Scene.Position[0]);
            Assert.Equal(-30f, ctx.Player.Scene.Position[2]);

            // 2. Even if SaveAsync throws UnauthorizedAccessException on a fresh context, OnMoveObjectMoveAsync must not throw
            // and must back off retry rather than hammering disk on every subsequent move packet.
            counting.ThrowOnSave = new UnauthorizedAccessException("Simulated external file lock");
            var failingCtx = new PlayerSessionContext(null!, player, assets, counting);
            sceneService.RespawnCharTeam(failingCtx);
            int savesBeforeFailure = counting.SaveCount;

            for (int i = 1; i <= 5; i++)
            {
                await sceneService.OnMoveObjectMoveAsync(failingCtx, new CS_MOVE_OBJECT_MOVE
                {
                    MoveInfo =
                    {
                        new MOVE_OBJECT_MOVE_INFO
                        {
                            Objid = leaderId,
                            SceneNumId = levelId,
                            MotionInfo = new MOTION_INFO
                            {
                                Position = new VECTOR { X = 100f + i, Y = 5f, Z = -100f - i },
                                Rotation = new VECTOR { X = 0f, Y = 180f, Z = 0f },
                                State = MOTION_STATE.MotionWalk
                            }
                        }
                    }
                }, CancellationToken.None);
            }

            Assert.Equal(savesBeforeFailure + 1, counting.SaveCount);
            Assert.True(failingCtx.HasPendingMoveSave);
            Assert.Equal(105f, failingCtx.Player.Scene.Position[0]);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task Session_SurvivesSaveUnauthorizedAccess_AndFlushesPendingMoveOnFlushSync()
    {
        var (confPort, gamePort) = ReserveTwoPorts();
        var storeDir = TestPaths.CreateTempDir("batch3_session_lock_survive");
        const string uid = "locksess1";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var enterScene = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var selfScene = await client.ExpectAsync<SC_SELF_SCENE_INFO>();
            var leaderId = selfScene.TeamInfo.CurLeaderId;

            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            Assert.True(File.Exists(savePath));

            // Hold a persistent non-delete read handle across the entire retry window so File.Move fails with UnauthorizedAccessException.
            using (new FileStream(savePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                // Triggers SaveAsync inside CharBagHandlers (caught by PacketDispatcher without killing the session).
                await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_NAME { TeamIndex = 0, TeamName = "LockSurvive" });
                var teamResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM_NAME>(TimeSpan.FromSeconds(5));
                Assert.Equal("LockSurvive", teamResp.TeamName);

                // Triggers SaveAsync inside SceneService (caught by SceneService without killing the session).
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
                                Position = new VECTOR { X = 42.5f, Y = 10f, Z = -24.5f },
                                Rotation = new VECTOR { X = 0f, Y = 90f, Z = 0f },
                                State = MOTION_STATE.MotionWalk
                            }
                        }
                    }
                });

                // Wait for server to finish retry window and prove the exact same TCP session is still alive!
                await client.SendAsync(new CS_PING { ClientTs = 77777 });
                var pingResp = await client.ExpectAsync<SC_PING>(TimeSpan.FromSeconds(10));
                Assert.Equal(77777UL, pingResp.ClientTs);
            }

            // Lock released: send another rapid walk (throttled) and flush via CS_FLUSH_SYNC -> final position persists to disk.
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
                            Position = new VECTOR { X = 77.5f, Y = 12.25f, Z = -88.5f },
                            Rotation = new VECTOR { X = 0f, Y = 45f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 88888 });
            var flushResp = await client.ExpectAsync<SC_FLUSH_SYNC>(TimeSpan.FromSeconds(5));
            Assert.Equal(88888UL, flushResp.ClientTs);

            var persisted = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(persisted);
            Assert.Equal(77.5f, persisted!.Scene.Position[0], 3);
            Assert.Equal(12.25f, persisted.Scene.Position[1], 3);
            Assert.Equal(-88.5f, persisted.Scene.Position[2], 3);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    private sealed class CountingFaultablePlayerStore(IPlayerStore inner) : IPlayerStore
    {
        private int _saveCount;
        public int SaveCount => Volatile.Read(ref _saveCount);
        public Exception? ThrowOnSave { get; set; }

        public Task<PlayerSaveData> LoadOrCreateAsync(string uid, AssetManager assets, CancellationToken ct = default) =>
            inner.LoadOrCreateAsync(uid, assets, ct);

        public Task<PlayerSaveData?> LoadIfExistsAsync(string uid, AssetManager assets, CancellationToken ct = default) =>
            inner.LoadIfExistsAsync(uid, assets, ct);

        public Task<string?> FindUidByRoleIdAsync(ulong roleId, CancellationToken ct = default) =>
            inner.FindUidByRoleIdAsync(roleId, ct);

        public Task<PlayerSaveData?> LoadByRoleIdAsync(ulong roleId, AssetManager assets, CancellationToken ct = default) =>
            inner.LoadByRoleIdAsync(roleId, assets, ct);

        public Task<IReadOnlyList<PlayerSaveData>> ListAllPlayersAsync(AssetManager assets, CancellationToken ct = default) =>
            inner.ListAllPlayersAsync(assets, ct);

        public Task SaveAsync(PlayerSaveData player, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _saveCount);
            if (ThrowOnSave is not null)
                return Task.FromException(ThrowOnSave);
            return inner.SaveAsync(player, ct);
        }

        public Task<bool> MutatePlayerAsync(string uid, AssetManager assets, PlayerSaveData? livePlayer, Func<PlayerSaveData, Task<bool>> mutator, CancellationToken ct = default) =>
            inner.MutatePlayerAsync(uid, assets, livePlayer, mutator, ct);

        public Task<bool> MutateTwoPlayersAsync(string uidA, string uidB, AssetManager assets, PlayerSaveData? liveA, PlayerSaveData? liveB, Func<PlayerSaveData, PlayerSaveData, Task<bool>> mutator, CancellationToken ct = default) =>
            inner.MutateTwoPlayersAsync(uidA, uidB, assets, liveA, liveB, mutator, ct);

        public Task RegisterShareCodeAsync(string shareCode, SharedBlueprintIndexEntry entry, CancellationToken ct = default) =>
            inner.RegisterShareCodeAsync(shareCode, entry, ct);

        public Task<SharedBlueprintIndexEntry?> ResolveShareCodeAsync(string shareCode, CancellationToken ct = default) =>
            inner.ResolveShareCodeAsync(shareCode, ct);

        public Task<bool> ExistsAsync(string uid, CancellationToken ct = default) =>
            inner.ExistsAsync(uid, ct);

        public Task<IReadOnlyList<string>> ListUidsAsync(CancellationToken ct = default) =>
            inner.ListUidsAsync(ct);
    }
}
