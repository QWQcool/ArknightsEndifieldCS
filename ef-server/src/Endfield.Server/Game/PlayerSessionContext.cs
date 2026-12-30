using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game;

public sealed class PlayerSessionContext
{
    public const long DefaultThrottledSaveIntervalMs = 3000;

    public GameSession Session { get; }
    public PlayerSaveData Player { get; }
    public LevelState Level { get; }
    public AssetManager Assets { get; }
    public IPlayerStore Store { get; }
    public SemaphoreSlim StateLock { get; }
    public string ReconnectToken { get; internal set; } = "";
    public bool IsExplicitLogout { get; set; }
    public ulong LastClientTs { get; set; }
    public ulong ActiveVisitHostRoleId { get; set; }
    public bool ExternalRoleMoveEnabled { get; set; }
    public int ExternalRoleMoveReason { get; set; }
    public string ExternalRoleMoveRuleId { get; set; } = "";
    public string ActiveMatchRoomCode { get; set; } = "";
    public string ActivePlayRoomCode { get; set; } = "";
    public int ActiveQuickMatchGameType { get; set; }
    public bool IsFullSyncCompleted { get; internal set; }
    public bool HasReconnectTicketSaved { get; internal set; }

    private static long _nextGeneration;
    internal static long NextSessionGeneration() => Interlocked.Increment(ref _nextGeneration);
    public long SessionGeneration { get; init; } = NextSessionGeneration();

    private volatile bool _isSuperseded;
    public bool IsSuperseded
    {
        get => _isSuperseded;
        internal set => _isSuperseded = value;
    }

    private int _finalizeClaimed;
    private readonly TaskCompletionSource _finalizeCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private long _lastSaveTickMs = -1;
    private long _moveDirtyVersion;
    private long _moveSavedVersion;

    public bool HasPendingMoveSave => Volatile.Read(ref _moveDirtyVersion) > Volatile.Read(ref _moveSavedVersion);
    public bool HasPendingDeferredSave => HasPendingMoveSave;

    public void MarkMoveSavePending() => Interlocked.Increment(ref _moveDirtyVersion);
    public void MarkDeferredSavePending() => MarkMoveSavePending();

    public bool ShouldPersistMoveNow(long minIntervalMs)
    {
        var last = Volatile.Read(ref _lastSaveTickMs);
        return last < 0 || Environment.TickCount64 - last >= minIntervalMs;
    }

    public bool ShouldPersistDeferredNow(long minIntervalMs = DefaultThrottledSaveIntervalMs) =>
        ShouldPersistMoveNow(minIntervalMs);

    public void DeferMoveSaveRetry() => Volatile.Write(ref _lastSaveTickMs, Environment.TickCount64);
    public void DeferSaveRetry() => DeferMoveSaveRetry();

    internal bool TryClaimFinalize() => Interlocked.CompareExchange(ref _finalizeClaimed, 1, 0) == 0;
    internal void MarkFinalizeCompleted() => _finalizeCompleted.TrySetResult();
    internal Task WaitForFinalizeCompletedAsync() => _finalizeCompleted.Task;

    public PlayerSessionContext(
        GameSession session,
        PlayerSaveData player,
        AssetManager assets,
        IPlayerStore store,
        SemaphoreSlim? stateLock = null,
        LevelState? existingLevel = null)
    {
        Session = session;
        Player = player;
        Level = existingLevel ?? new LevelState();
        Assets = assets;
        Store = store;
        StateLock = stateLock ?? new SemaphoreSlim(1, 1);
    }

    public string Uid => Player.Uid;

    public static ulong ServerTimeMs() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static long ServerTimeSec() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public ValueTask SendAsync(IMessage message, CancellationToken ct) =>
        Session.SendAsync(message, ct);

    public ValueTask SendCommittedBatchAsync(IReadOnlyList<IMessage> messages, CancellationToken ct) =>
        Session.SendCommittedBatchAsync(messages, ct);

    public async Task SaveAsync(CancellationToken ct)
    {
        if (IsSuperseded)
            return;

        await SaveCoreAsync(ct);
    }

    /// <summary>
    /// Explicit final save used during disconnect or duplicate-login handoff BEFORE marking the session superseded.
    /// </summary>
    internal Task SaveForFinalizeAsync(CancellationToken ct) => SaveCoreAsync(ct);

    public async Task SaveThrottledAsync(
        CancellationToken ct,
        long minIntervalMs = DefaultThrottledSaveIntervalMs,
        ILogger? logger = null,
        string? reason = null)
    {
        if (IsSuperseded)
            return;

        MarkDeferredSavePending();
        if (!ShouldPersistDeferredNow(minIntervalMs))
            return;

        try
        {
            await SaveAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DeferSaveRetry();
            logger?.LogWarning(
                ex,
                "UID {Uid}: transient throttled save failure ({Reason}); keeping session alive and retrying later.",
                Uid,
                reason ?? "state");
        }
    }

    internal void NotifySavedExternally(long capturedVersion)
    {
        Volatile.Write(ref _lastSaveTickMs, Environment.TickCount64);
        AdvanceSavedMoveVersion(capturedVersion);
    }

    internal long CaptureDirtyVersion() => Volatile.Read(ref _moveDirtyVersion);

    private async Task SaveCoreAsync(CancellationToken ct)
    {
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
