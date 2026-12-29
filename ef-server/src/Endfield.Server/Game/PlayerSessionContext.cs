using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game;

public sealed class PlayerSessionContext
{
    public GameSession Session { get; }
    public PlayerSaveData Player { get; }
    public LevelState Level { get; } = new();
    public AssetManager Assets { get; }
    public IPlayerStore Store { get; }
    public ulong LastClientTs { get; set; }
    public ulong ActiveVisitHostRoleId { get; set; }
    public bool ExternalRoleMoveEnabled { get; set; }
    public int ExternalRoleMoveReason { get; set; }
    public string ExternalRoleMoveRuleId { get; set; } = "";
    public string ActiveMatchRoomCode { get; set; } = "";
    public string ActivePlayRoomCode { get; set; } = "";
    public int ActiveQuickMatchGameType { get; set; }

    private static long _nextGeneration;
    public long SessionGeneration { get; } = Interlocked.Increment(ref _nextGeneration);

    private volatile bool _isSuperseded;
    public bool IsSuperseded
    {
        get => _isSuperseded;
        internal set => _isSuperseded = value;
    }

    private long _lastSaveTickMs = -1;
    private long _moveDirtyVersion;
    private long _moveSavedVersion;

    public bool HasPendingMoveSave => Volatile.Read(ref _moveDirtyVersion) > Volatile.Read(ref _moveSavedVersion);

    public void MarkMoveSavePending() => Interlocked.Increment(ref _moveDirtyVersion);

    public bool ShouldPersistMoveNow(long minIntervalMs)
    {
        var last = Volatile.Read(ref _lastSaveTickMs);
        return last < 0 || Environment.TickCount64 - last >= minIntervalMs;
    }

    public void DeferMoveSaveRetry() => Volatile.Write(ref _lastSaveTickMs, Environment.TickCount64);

    public PlayerSessionContext(
        GameSession session,
        PlayerSaveData player,
        AssetManager assets,
        IPlayerStore store)
    {
        Session = session;
        Player = player;
        Assets = assets;
        Store = store;
    }

    public string Uid => Player.Uid;

    public static ulong ServerTimeMs() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static long ServerTimeSec() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public ValueTask SendAsync(IMessage message, CancellationToken ct) =>
        Session.SendAsync(message, ct);

    public async Task SaveAsync(CancellationToken ct)
    {
        if (IsSuperseded)
            return;

        var capturedMoveVersion = Volatile.Read(ref _moveDirtyVersion);
        await Store.SaveAsync(Player, ct);
        Volatile.Write(ref _lastSaveTickMs, Environment.TickCount64);
        AdvanceSavedMoveVersion(capturedMoveVersion);
    }

    private void AdvanceSavedMoveVersion(long capturedVersion)
    {
        while (true)
        {
            var current = Volatile.Read(ref _moveSavedVersion);
            if (current >= capturedVersion)
                return;
            if (Interlocked.CompareExchange(ref _moveSavedVersion, capturedVersion, current) == current)
                return;
        }
    }
}
