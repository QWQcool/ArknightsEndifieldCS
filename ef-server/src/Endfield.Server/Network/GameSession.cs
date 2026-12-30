using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Network;

public sealed class ReconnectSessionRecord
{
    public required string Uid { get; init; }
    public required string ReconnectToken { get; init; }
    public required ulong LastRecvUpSeqid { get; init; }
    public required ulong NextServerSeqId { get; init; }
    public required LevelState Level { get; init; }
    public required IReadOnlyList<(ulong DownSeqId, byte[] FrameBytes)> ReplayFrames { get; init; }
    public ulong ReplayEvictedUpToDownSeqId { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public ulong RoleId { get; init; }
    public long SessionGeneration { get; init; }
    public ulong LastClientTs { get; init; }
    public ulong ActiveVisitHostRoleId { get; init; }
    public bool ExternalRoleMoveEnabled { get; init; }
    public int ExternalRoleMoveReason { get; init; }
    public string ExternalRoleMoveRuleId { get; init; } = "";
    public string ActiveMatchRoomCode { get; init; } = "";
    public string ActivePlayRoomCode { get; init; } = "";
    public int ActiveQuickMatchGameType { get; init; }
    public (ulong UpSeqId, int MsgId)? InterruptedCommittedRequest { get; init; }
}

public sealed class SessionRegistry
{
    public static readonly TimeSpan DefaultReconnectTtl = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, PlayerSessionContext> _active = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _loginLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _playerLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ReconnectSessionRecord> _reconnectTickets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<Func<PlayerSessionContext, Task>> _disconnectHooks = new();
    private readonly ConcurrentQueue<Func<string, ulong, long, Task>> _abandonedReconnectCleanupHooks = new();
    private readonly ConcurrentQueue<Func<PlayerSessionContext, IReadOnlyList<IMessage>>> _reconnectReconcileHooks = new();

    public TimeSpan ReconnectTtl { get; set; } = DefaultReconnectTtl;
    public TimeSpan? ReconnectReplayDeadline { get; set; }

    public void SaveReconnectRecord(ReconnectSessionRecord record)
    {
        var expired = SaveReconnectRecordAndCollectExpired(record);
        if (expired.Count > 0)
            ScheduleAbandonedReconnectCleanup(expired);
    }

    internal IReadOnlyList<ReconnectSessionRecord> SaveReconnectRecordAndCollectExpired(ReconnectSessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.Uid) || string.IsNullOrWhiteSpace(record.ReconnectToken))
            return [];

        var expired = PruneExpiredReconnectRecords();
        _reconnectTickets[record.Uid] = record;
        return expired;
    }

    public bool HasActiveReconnectTicket(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return false;

        if (!_reconnectTickets.TryGetValue(uid, out var existing) || existing is null)
            return false;

        if (existing.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            if (((ICollection<KeyValuePair<string, ReconnectSessionRecord>>)_reconnectTickets)
                .Remove(new KeyValuePair<string, ReconnectSessionRecord>(uid, existing)))
            {
                ScheduleAbandonedReconnectCleanup([existing]);
            }
            return false;
        }

        return true;
    }

    public bool HasActiveReconnectTicketForRole(ulong roleId)
    {
        if (roleId == 0)
            return false;

        var now = DateTimeOffset.UtcNow;
        List<ReconnectSessionRecord>? expired = null;
        var foundActive = false;

        foreach (var kv in _reconnectTickets)
        {
            var rec = kv.Value;
            if (rec.ExpiresAtUtc <= now)
            {
                if (((ICollection<KeyValuePair<string, ReconnectSessionRecord>>)_reconnectTickets).Remove(kv))
                {
                    expired ??= [];
                    expired.Add(rec);
                }
                continue;
            }

            if (rec.RoleId == roleId)
                foundActive = true;
        }

        if (expired is not null)
            ScheduleAbandonedReconnectCleanup(expired);

        return foundActive;
    }

    public bool TryTakeReconnectRecord(string uid, string reconnectToken, out ReconnectSessionRecord? record) =>
        TryTakeReconnectRecord(uid, reconnectToken, out record, out _);

    internal bool TryTakeReconnectRecord(
        string uid,
        string reconnectToken,
        out ReconnectSessionRecord? record,
        out ReconnectSessionRecord? expiredRemovedRecord)
    {
        record = null;
        expiredRemovedRecord = null;
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(reconnectToken))
            return false;

        if (!_reconnectTickets.TryGetValue(uid, out var existing) || existing is null)
            return false;

        if (existing.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            if (((ICollection<KeyValuePair<string, ReconnectSessionRecord>>)_reconnectTickets)
                .Remove(new KeyValuePair<string, ReconnectSessionRecord>(uid, existing)))
            {
                expiredRemovedRecord = existing;
            }
            return false;
        }

        if (!FixedTimeEqualsUtf8(existing.ReconnectToken, reconnectToken))
            return false;

        if (((ICollection<KeyValuePair<string, ReconnectSessionRecord>>)_reconnectTickets)
            .Remove(new KeyValuePair<string, ReconnectSessionRecord>(uid, existing)))
        {
            record = existing;
            return true;
        }

        return false;
    }

    public void InvalidateReconnectRecord(string uid) =>
        TryRemoveReconnectRecord(uid, out _);

    internal bool TryRemoveReconnectRecord(string uid, out ReconnectSessionRecord? removed)
    {
        removed = null;
        return !string.IsNullOrWhiteSpace(uid) && _reconnectTickets.TryRemove(uid, out removed);
    }

    internal static bool FixedTimeEqualsUtf8(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            return false;
        var aBytes = Encoding.UTF8.GetBytes(a);
        var bBytes = Encoding.UTF8.GetBytes(b);
        return aBytes.Length == bBytes.Length && CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
    }

    internal List<ReconnectSessionRecord> PruneExpiredReconnectRecords()
    {
        var now = DateTimeOffset.UtcNow;
        List<ReconnectSessionRecord>? expired = null;
        foreach (var kv in _reconnectTickets)
        {
            if (kv.Value.ExpiresAtUtc <= now &&
                ((ICollection<KeyValuePair<string, ReconnectSessionRecord>>)_reconnectTickets).Remove(kv))
            {
                expired ??= [];
                expired.Add(kv.Value);
            }
        }
        return expired ?? [];
    }

    public async Task<int> PruneAndCleanupExpiredReconnectRecordsAsync(ILogger? logger = null)
    {
        var expired = PruneExpiredReconnectRecords();
        if (expired.Count > 0)
            await CleanupExpiredReconnectRecordsAsync(expired, logger);
        return expired.Count;
    }

    internal async Task CleanupExpiredReconnectRecordsAsync(
        IReadOnlyList<ReconnectSessionRecord> expiredRecords,
        ILogger? logger = null)
    {
        foreach (var rec in expiredRecords)
        {
            await InvokeAbandonedReconnectCleanupAsync(rec.Uid, rec.RoleId, rec.SessionGeneration, logger);
        }
    }

    private void ScheduleAbandonedReconnectCleanup(IReadOnlyList<ReconnectSessionRecord> expiredRecords)
    {
        if (expiredRecords.Count == 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await CleanupExpiredReconnectRecordsAsync(expiredRecords, logger: null);
            }
            catch
            {
                // Individual hook exceptions are caught inside InvokeAbandonedReconnectCleanupAsync.
            }
        });
    }

    public SemaphoreSlim GetLoginLock(string uid) =>
        _loginLocks.GetOrAdd(uid, static _ => new SemaphoreSlim(1, 1));

    public SemaphoreSlim GetPlayerLock(string uid) =>
        _playerLocks.GetOrAdd(uid, static _ => new SemaphoreSlim(1, 1));

    public async Task RunWithPlayerLockAsync(string uid, Func<Task> action, CancellationToken ct = default)
    {
        var gate = GetPlayerLock(uid);
        await gate.WaitAsync(ct);
        try
        {
            await action();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<T> RunWithPlayerLockAsync<T>(string uid, Func<Task<T>> action, CancellationToken ct = default)
    {
        var gate = GetPlayerLock(uid);
        await gate.WaitAsync(ct);
        try
        {
            return await action();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<T> RunWithPlayerLockAsync<T>(string uid, Func<T> action, CancellationToken ct = default)
    {
        var gate = GetPlayerLock(uid);
        await gate.WaitAsync(ct);
        try
        {
            return action();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RunWithTwoPlayerLocksAsync(
        string uidA,
        string uidB,
        Func<Task> action,
        CancellationToken ct = default)
    {
        if (string.Equals(uidA, uidB, StringComparison.OrdinalIgnoreCase))
        {
            await RunWithPlayerLockAsync(uidA, action, ct);
            return;
        }

        var firstFirst = StringComparer.OrdinalIgnoreCase.Compare(uidA, uidB) <= 0;
        var gate1 = GetPlayerLock(firstFirst ? uidA : uidB);
        var gate2 = GetPlayerLock(firstFirst ? uidB : uidA);

        await gate1.WaitAsync(ct);
        try
        {
            await gate2.WaitAsync(ct);
            try
            {
                await action();
            }
            finally
            {
                gate2.Release();
            }
        }
        finally
        {
            gate1.Release();
        }
    }

    public async Task<T> RunWithTwoPlayerLocksAsync<T>(
        string uidA,
        string uidB,
        Func<Task<T>> action,
        CancellationToken ct = default)
    {
        if (string.Equals(uidA, uidB, StringComparison.OrdinalIgnoreCase))
            return await RunWithPlayerLockAsync(uidA, action, ct);

        var firstFirst = StringComparer.OrdinalIgnoreCase.Compare(uidA, uidB) <= 0;
        var gate1 = GetPlayerLock(firstFirst ? uidA : uidB);
        var gate2 = GetPlayerLock(firstFirst ? uidB : uidA);

        await gate1.WaitAsync(ct);
        try
        {
            await gate2.WaitAsync(ct);
            try
            {
                return await action();
            }
            finally
            {
                gate2.Release();
            }
        }
        finally
        {
            gate1.Release();
        }
    }

    public void Register(PlayerSessionContext ctx)
    {
        PlayerSessionContext? previous = null;
        _active.AddOrUpdate(
            ctx.Uid,
            ctx,
            (_, existing) =>
            {
                previous = existing;
                return ctx;
            });

        if (previous is not null && !ReferenceEquals(previous, ctx))
        {
            previous.IsSuperseded = true;
            previous.Session?.Kick("Duplicate login");
        }
    }

    public bool Unregister(PlayerSessionContext ctx) =>
        ((ICollection<KeyValuePair<string, PlayerSessionContext>>)_active)
            .Remove(new KeyValuePair<string, PlayerSessionContext>(ctx.Uid, ctx));

    public bool IsCurrent(PlayerSessionContext ctx) =>
        _active.TryGetValue(ctx.Uid, out var current) && ReferenceEquals(current, ctx);

    public bool TryGet(string uid, out PlayerSessionContext? ctx) => _active.TryGetValue(uid, out ctx);

    public bool TryGetByRoleId(ulong roleId, out PlayerSessionContext? ctx)
    {
        if (roleId != 0)
        {
            foreach (var session in _active.Values)
            {
                if (session.Player.Base.RoleId == roleId)
                {
                    ctx = session;
                    return true;
                }
            }
        }

        ctx = null;
        return false;
    }

    public IReadOnlyCollection<string> OnlineUids => _active.Keys.ToList();
    public IReadOnlyList<PlayerSessionContext> OnlineSessions => _active.Values.ToList();

    public void RegisterDisconnectHook(Func<PlayerSessionContext, Task> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _disconnectHooks.Enqueue(hook);
    }

    internal Task InvokeDisconnectHooksAsync(PlayerSessionContext ctx) =>
        InvokeDisconnectHooksAsync(ctx, logger: null);

    internal async Task InvokeDisconnectHooksAsync(PlayerSessionContext ctx, ILogger? logger)
    {
        foreach (var hook in _disconnectHooks)
        {
            try
            {
                await hook(ctx);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Disconnect hook failed for UID '{Uid}'.", ctx.Uid);
            }
        }
    }

    public void RegisterAbandonedReconnectCleanupHook(Func<string, ulong, Task> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _abandonedReconnectCleanupHooks.Enqueue((uid, roleId, _) => hook(uid, roleId));
    }

    public void RegisterAbandonedReconnectCleanupHook(Func<string, ulong, long, Task> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _abandonedReconnectCleanupHooks.Enqueue(hook);
    }

    internal Task InvokeAbandonedReconnectCleanupAsync(string uid, ulong roleId, ILogger? logger = null) =>
        InvokeAbandonedReconnectCleanupAsync(uid, roleId, abandonedGeneration: 0, logger);

    internal async Task InvokeAbandonedReconnectCleanupAsync(
        string uid,
        ulong roleId,
        long abandonedGeneration,
        ILogger? logger = null)
    {
        if (roleId == 0 && string.IsNullOrWhiteSpace(uid))
            return;

        foreach (var hook in _abandonedReconnectCleanupHooks)
        {
            try
            {
                await hook(uid, roleId, abandonedGeneration);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(
                    ex,
                    "Abandoned reconnect cleanup hook failed for UID '{Uid}' (roleId={RoleId}, gen={SessionGeneration}).",
                    uid,
                    roleId,
                    abandonedGeneration);
            }
        }
    }

    public void RegisterReconnectReconcileHook(Func<PlayerSessionContext, IReadOnlyList<IMessage>> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _reconnectReconcileHooks.Enqueue(hook);
    }

    internal List<IMessage> InvokeReconnectReconcileHooks(PlayerSessionContext ctx, ILogger? logger = null)
    {
        var messages = new List<IMessage>();
        foreach (var hook in _reconnectReconcileHooks)
        {
            try
            {
                var emitted = hook(ctx);
                if (emitted is { Count: > 0 })
                    messages.AddRange(emitted);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Reconnect reconcile hook failed for UID '{Uid}'.", ctx.Uid);
            }
        }
        return messages;
    }
}

public sealed class GameSession : IAsyncDisposable
{
    private const int MaxUidLength = 16;
    private const int MaxReplayFrames = 256;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly ServerOptions _options;
    private readonly AssetManager _assets;
    private readonly IPlayerStore _store;
    private readonly LoginSyncService _loginSync;
    private readonly PacketDispatcher _dispatcher;
    private readonly SessionRegistry _registry;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _replayLock = new();
    private readonly Queue<(ulong DownSeqId, byte[] FrameBytes)> _replayBuffer = new(MaxReplayFrames);
    private ulong _evictedUpToDownSeqId;

    private ulong _clientSeqId;
    private int _currentClientMsgId;
    private ulong _lastProcessedClientSeqId;
    private ulong _serverSeqId;
    private (ulong UpSeqId, int MsgId)? _pendingCommittedRequest;
    private (ulong UpSeqId, int MsgId)? _interruptedCommittedRequest;
    private CancellationTokenSource? _sessionCts;

    public string RemoteEndPoint { get; }
    internal ulong LastProcessedClientSeqId => Volatile.Read(ref _lastProcessedClientSeqId);
    internal ulong NextServerSeqId => Volatile.Read(ref _serverSeqId);
    internal Action<int>? OnBeforeBatchFrameWriteForTest { get; set; }

    public GameSession(
        TcpClient client,
        ServerOptions options,
        AssetManager assets,
        IPlayerStore store,
        LoginSyncService loginSync,
        PacketDispatcher dispatcher,
        SessionRegistry registry,
        ILogger logger)
    {
        _client = client;
        _client.NoDelay = true;
        _stream = client.GetStream();
        _options = options;
        _assets = assets;
        _store = store;
        _loginSync = loginSync;
        _dispatcher = dispatcher;
        _registry = registry;
        _logger = logger;
        RemoteEndPoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
    }

    private enum ReconnectRejectReason
    {
        None = 0,
        UnknownOrExpiredToken = 1,
        BehindReplayFloor = 2
    }

    public ValueTask SendAsync(IMessage message, CancellationToken ct) =>
        SendInternalAsync(message, ct, useZeroDownSeqId: false);

    public async ValueTask SendCommittedBatchAsync(IReadOnlyList<IMessage> messages, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(messages);

        await _sendLock.WaitAsync(ct);
        try
        {
            var committedUpSeq = _clientSeqId;
            var committedMsgId = _currentClientMsgId;
            var encodedFrames = new byte[messages.Count][];

            for (var i = 0; i < messages.Count; i++)
            {
                var message = messages[i];
                var msgId = MessageRegistry.GetScMessageId(message);
                var downSeqId = _serverSeqId;
                Volatile.Write(ref _serverSeqId, downSeqId + 1);

                var packet = PacketFrameCodec.Encode(msgId, committedUpSeq, downSeqId, message);
                if (IsReplayableScMessage(msgId))
                    EnqueueReplayFrame(downSeqId, packet);

                encodedFrames[i] = packet;
            }

            // Record the committed request sequence and complete replay batch BEFORE socket I/O
            // so a mid-outbox drop replays every frame and prevents duplicate execution on reconnect.
            if (committedUpSeq > 0)
            {
                RecordProcessedClientSeqId(committedUpSeq);
                if (committedMsgId != 0)
                {
                    lock (_replayLock)
                        _pendingCommittedRequest = (committedUpSeq, committedMsgId);
                }
            }

            try
            {
                for (var i = 0; i < encodedFrames.Length; i++)
                {
                    OnBeforeBatchFrameWriteForTest?.Invoke(i);
                    using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    sendCts.CancelAfter(TimeSpan.FromSeconds(_options.SendTimeoutSeconds));
                    await _stream.WriteAsync(encodedFrames[i], sendCts.Token);
                    await _stream.FlushAsync(sendCts.Token);
                }

                lock (_replayLock)
                    _pendingCommittedRequest = null;
            }
            catch
            {
                if (committedUpSeq > 0 && committedMsgId != 0)
                {
                    lock (_replayLock)
                    {
                        _interruptedCommittedRequest = (committedUpSeq, committedMsgId);
                        _pendingCommittedRequest = null;
                    }
                }
                throw;
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async ValueTask SendInternalAsync(IMessage message, CancellationToken ct, bool useZeroDownSeqId)
    {
        var msgId = MessageRegistry.GetScMessageId(message);

        await _sendLock.WaitAsync(ct);
        try
        {
            await SendInternalLockedCoreAsync(msgId, message, ct, useZeroDownSeqId);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private ValueTask SendInternalLockedAsync(IMessage message, CancellationToken ct, bool useZeroDownSeqId)
    {
        var msgId = MessageRegistry.GetScMessageId(message);
        return SendInternalLockedCoreAsync(msgId, message, ct, useZeroDownSeqId);
    }

    private async ValueTask SendInternalLockedCoreAsync(int msgId, IMessage message, CancellationToken ct, bool useZeroDownSeqId)
    {
        ulong downSeqId;
        if (useZeroDownSeqId)
        {
            downSeqId = 0;
        }
        else
        {
            downSeqId = _serverSeqId;
            Volatile.Write(ref _serverSeqId, downSeqId + 1);
        }

        var packet = PacketFrameCodec.Encode(msgId, _clientSeqId, downSeqId, message);
        if (!useZeroDownSeqId && IsReplayableScMessage(msgId))
            EnqueueReplayFrame(downSeqId, packet);

        using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        sendCts.CancelAfter(TimeSpan.FromSeconds(_options.SendTimeoutSeconds));
        await _stream.WriteAsync(packet, sendCts.Token);
        await _stream.FlushAsync(sendCts.Token);
    }

    private async ValueTask SendRawFrameLockedAsync(ReadOnlyMemory<byte> encodedFrame, CancellationToken ct)
    {
        using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        sendCts.CancelAfter(TimeSpan.FromSeconds(_options.SendTimeoutSeconds));
        await _stream.WriteAsync(encodedFrame, sendCts.Token);
        await _stream.FlushAsync(sendCts.Token);
    }

    private static bool IsReplayableScMessage(int msgId) =>
        msgId != (int)SCMessageID.ScLogin &&
        msgId != (int)SCMessageID.ScNtfErrorCode &&
        msgId != (int)SCMessageID.ScPing &&
        msgId != (int)SCMessageID.ScReconnectIncr &&
        msgId != (int)SCMessageID.ScReconnectFull;

    private void EnqueueReplayFrame(ulong downSeqId, byte[] packet)
    {
        lock (_replayLock)
        {
            while (_replayBuffer.Count >= MaxReplayFrames)
            {
                var evicted = _replayBuffer.Dequeue();
                if (evicted.DownSeqId > _evictedUpToDownSeqId)
                    _evictedUpToDownSeqId = evicted.DownSeqId;
            }
            _replayBuffer.Enqueue((downSeqId, packet));
        }
    }

    private void SeedReplayBuffer(IEnumerable<(ulong DownSeqId, byte[] FrameBytes)> frames, ulong evictedUpToDownSeqId)
    {
        lock (_replayLock)
        {
            _replayBuffer.Clear();
            _evictedUpToDownSeqId = evictedUpToDownSeqId;
            foreach (var f in frames)
            {
                while (_replayBuffer.Count >= MaxReplayFrames)
                {
                    var evicted = _replayBuffer.Dequeue();
                    if (evicted.DownSeqId > _evictedUpToDownSeqId)
                        _evictedUpToDownSeqId = evicted.DownSeqId;
                }
                _replayBuffer.Enqueue(f);
            }
        }
    }

    internal (IReadOnlyList<(ulong DownSeqId, byte[] FrameBytes)> Frames, ulong EvictedUpToDownSeqId) SnapshotReplayState()
    {
        lock (_replayLock)
        {
            var frames = _replayBuffer.Count == 0 ? [] : _replayBuffer.ToArray();
            return (frames, _evictedUpToDownSeqId);
        }
    }

    private void RecordProcessedClientSeqId(ulong upSeqId)
    {
        while (true)
        {
            var current = Volatile.Read(ref _lastProcessedClientSeqId);
            if (upSeqId <= current)
                return;
            if (Interlocked.CompareExchange(ref _lastProcessedClientSeqId, upSeqId, current) == current)
                return;
        }
    }

    private bool TryConsumeInterruptedCommittedDuplicate(ulong upSeqId, int msgId)
    {
        lock (_replayLock)
        {
            if (_interruptedCommittedRequest is not { } interrupted)
                return false;

            if (upSeqId > 0 && upSeqId == interrupted.UpSeqId && msgId == interrupted.MsgId)
                return true;

            if (msgId != (int)CSMessageID.CsPing)
                _interruptedCommittedRequest = null;
            return false;
        }
    }

    private ReconnectSessionRecord BuildReconnectRecord(PlayerSessionContext ctx)
    {
        IReadOnlyList<(ulong DownSeqId, byte[] FrameBytes)> frames;
        ulong evictedUpTo;
        (ulong UpSeqId, int MsgId)? interruptedCommitted;
        lock (_replayLock)
        {
            frames = _replayBuffer.Count == 0 ? [] : _replayBuffer.ToArray();
            evictedUpTo = _evictedUpToDownSeqId;
            interruptedCommitted = _interruptedCommittedRequest ?? _pendingCommittedRequest;
        }

        return new ReconnectSessionRecord
        {
            Uid = ctx.Uid,
            ReconnectToken = ctx.ReconnectToken,
            LastRecvUpSeqid = LastProcessedClientSeqId,
            NextServerSeqId = NextServerSeqId,
            Level = ctx.Level,
            ReplayFrames = frames,
            ReplayEvictedUpToDownSeqId = evictedUpTo,
            ExpiresAtUtc = DateTimeOffset.UtcNow + _registry.ReconnectTtl,
            RoleId = ctx.Player.Base.RoleId,
            SessionGeneration = ctx.SessionGeneration,
            LastClientTs = ctx.LastClientTs,
            ActiveVisitHostRoleId = ctx.ActiveVisitHostRoleId,
            ExternalRoleMoveEnabled = ctx.ExternalRoleMoveEnabled,
            ExternalRoleMoveReason = ctx.ExternalRoleMoveReason,
            ExternalRoleMoveRuleId = ctx.ExternalRoleMoveRuleId,
            ActiveMatchRoomCode = ctx.ActiveMatchRoomCode,
            ActivePlayRoomCode = ctx.ActivePlayRoomCode,
            ActiveQuickMatchGameType = ctx.ActiveQuickMatchGameType,
            InterruptedCommittedRequest = interruptedCommitted,
        };
    }

    public void Kick(string reason)
    {
        _logger.LogInformation("Kicking session {Remote}: {Reason}.", RemoteEndPoint, reason);
        var cts = _sessionCts;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Session already disposed
            }
        }

        try
        {
            _client.Close();
        }
        catch
        {
            // Best effort close
        }
    }

    public async Task RunAsync(CancellationToken serverShutdownToken)
    {
        _logger.LogDebug("TCP client connected from {Remote}.", RemoteEndPoint);
        PlayerSessionContext? ctx = null;
        var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(serverShutdownToken);
        _sessionCts = sessionCts;
        var sessionToken = sessionCts.Token;

        try
        {
            // 1. Receive first request (must be CS_LOGIN within FirstRequestTimeoutSeconds)
            var (firstFrame, firstErr) = await ReadWithTimeoutAsync(
                TimeSpan.FromSeconds(_options.FirstRequestTimeoutSeconds),
                sessionToken);

            if (firstErr != FrameReadError.None)
            {
                if (firstErr != FrameReadError.EndOfStream)
                    _logger.LogWarning("Initial frame error from {Remote}: {Error}.", RemoteEndPoint, firstErr);
                return;
            }

            if (firstFrame.Head.Msgid != (int)CSMessageID.CsLogin)
            {
                _logger.LogWarning("Unexpected first message {MsgId} from {Remote}; disconnecting.", firstFrame.Head.Msgid, RemoteEndPoint);
                return;
            }

            _clientSeqId = firstFrame.Head.UpSeqid;

            CS_LOGIN loginReq;
            try
            {
                loginReq = CS_LOGIN.Parser.ParseFrom(firstFrame.Body);
            }
            catch (InvalidProtocolBufferException)
            {
                await TrySendErrorAsync(CODE.ErrLoginMsgFormatInvalid);
                return;
            }

            if (!IsValidUid(loginReq.Uid))
            {
                _logger.LogWarning("Invalid UID '{Uid}' from {Remote}.", loginReq.Uid, RemoteEndPoint);
                await TrySendErrorAsync(CODE.ErrLoginFirstPackage);
                return;
            }

            var expectedClientVersion = _options.ResolveClientVersion(_assets.ClientVersion);
            if (!string.Equals(loginReq.ClientVersion, expectedClientVersion, StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "Invalid client version '{Got}' (expected '{Expected}') from {Remote}.",
                    loginReq.ClientVersion,
                    expectedClientVersion,
                    RemoteEndPoint);
                await TrySendErrorAsync(CODE.ErrCommonClientVersionNotEqual);
                return;
            }

            var isClientReconnectRequest = !string.IsNullOrWhiteSpace(loginReq.ReconnectToken);
            var isSeamlessReconnected = false;
            var replayFramesToSend = Array.Empty<(ulong DownSeqId, byte[] FrameBytes)>();
            var branchVersion = !string.IsNullOrWhiteSpace(loginReq.BranchVersion)
                ? loginReq.BranchVersion
                : expectedClientVersion;

            var loginGate = _registry.GetLoginLock(loginReq.Uid);
            await loginGate.WaitAsync(sessionToken);
            try
            {
                if (isClientReconnectRequest)
                {
                    var rejectReason = ReconnectRejectReason.None;
                    ulong rejectedReplayFloor = 0;
                    ReconnectSessionRecord? abandonedTicketRecord = null;
                    IReadOnlyList<ReconnectSessionRecord> fallbackExpiredRecords = [];
                    PlayerSessionContext? incompleteSupersededCtx = null;
                    var claimedIncompleteFinalize = false;

                    // Pre-kick a half-open live session with a matching token outside PlayerLock so any in-flight
                    // socket send holding PlayerLock unblocks immediately before we take over state atomically.
                    if (_registry.TryGet(loginReq.Uid, out var preExistingCtx) &&
                        preExistingCtx is not null &&
                        SessionRegistry.FixedTimeEqualsUtf8(preExistingCtx.ReconnectToken, loginReq.ReconnectToken))
                    {
                        preExistingCtx.Session?.Kick("Client seamless reconnect");
                    }

                    // Atomically resolve Case 1 (live half-open takeover) or Case 2 (disconnected ticket),
                    // load disk save if needed, register ctx, and send SC_LOGIN + replayFrames + SC_RECONNECT_INCR
                    // under PlayerLock + _sendLock so no offline GM/social save can race between LoadOrCreateAsync
                    // and Register(ctx), and no room broadcast can interleave a fresh DownSeqId ahead of replay.
                    await _registry.RunWithPlayerLockAsync(loginReq.Uid, async () =>
                    {
                        ReconnectSessionRecord? matchedRecord = null;
                        PlayerSaveData? livePlayer = null;
                        var carryPendingSave = false;
                        var takenFromTicketCache = false;

                        if (_registry.TryGet(loginReq.Uid, out var existingCtx) &&
                            existingCtx is not null &&
                            SessionRegistry.FixedTimeEqualsUtf8(existingCtx.ReconnectToken, loginReq.ReconnectToken))
                        {
                            existingCtx.Session?.Kick("Client seamless reconnect");
                            if (existingCtx.IsFullSyncCompleted)
                            {
                                var handoffSaved = false;
                                if (existingCtx.TryClaimFinalize())
                                {
                                    try
                                    {
                                        await existingCtx.SaveForFinalizeAsync(CancellationToken.None);
                                        handoffSaved = true;
                                    }
                                    catch (Exception ex)
                                    {
                                        _logger.LogWarning(
                                            ex,
                                            "Failed to save existing session for UID '{Uid}' before seamless reconnect handoff; continuing with in-memory state.",
                                            loginReq.Uid);
                                    }
                                    finally
                                    {
                                        existingCtx.MarkFinalizeCompleted();
                                    }
                                }

                                matchedRecord = existingCtx.Session?.BuildReconnectRecord(existingCtx);
                                livePlayer = existingCtx.Player;
                                carryPendingSave = !handoffSaved || existingCtx.HasPendingDeferredSave;
                            }
                            else
                            {
                                incompleteSupersededCtx = existingCtx;
                                if (existingCtx.TryClaimFinalize())
                                {
                                    claimedIncompleteFinalize = true;
                                    try
                                    {
                                        await existingCtx.SaveForFinalizeAsync(CancellationToken.None);
                                    }
                                    catch (Exception ex)
                                    {
                                        _logger.LogWarning(
                                            ex,
                                            "Failed to save incomplete existing session for UID '{Uid}' during reconnect rejection.",
                                            loginReq.Uid);
                                    }
                                }
                            }

                            existingCtx.IsSuperseded = true;
                            _registry.Unregister(existingCtx);
                        }
                        else if (_registry.TryTakeReconnectRecord(
                                     loginReq.Uid,
                                     loginReq.ReconnectToken,
                                     out var cachedRecord,
                                     out var expiredRecord) &&
                                 cachedRecord is not null)
                        {
                            matchedRecord = cachedRecord;
                            takenFromTicketCache = true;
                        }
                        else if (expiredRecord is not null && !_registry.TryGet(loginReq.Uid, out _))
                        {
                            abandonedTicketRecord = expiredRecord;
                        }

                        if (matchedRecord is null)
                        {
                            rejectReason = ReconnectRejectReason.UnknownOrExpiredToken;
                            return;
                        }

                        if (loginReq.LastRecvDownSeqid < matchedRecord.ReplayEvictedUpToDownSeqId)
                        {
                            rejectReason = ReconnectRejectReason.BehindReplayFloor;
                            rejectedReplayFloor = matchedRecord.ReplayEvictedUpToDownSeqId;
                            if (takenFromTicketCache && !_registry.TryGet(loginReq.Uid, out _))
                                abandonedTicketRecord = matchedRecord;
                            return;
                        }

                        PlayerSaveData player;
                        try
                        {
                            player = livePlayer ?? await _store.LoadOrCreateAsync(loginReq.Uid, _assets, sessionToken);
                        }
                        catch
                        {
                            if (takenFromTicketCache)
                                fallbackExpiredRecords = _registry.SaveReconnectRecordAndCollectExpired(matchedRecord);
                            throw;
                        }

                        var rotatedToken = Guid.NewGuid().ToString("N");

                        // Restore sequence continuity from prior session (do not overwrite with reconnect CS_LOGIN's UpSeqid=1).
                        _clientSeqId = matchedRecord.LastRecvUpSeqid;
                        Volatile.Write(ref _lastProcessedClientSeqId, matchedRecord.LastRecvUpSeqid);
                        var resumedServerSeq = Math.Max(matchedRecord.NextServerSeqId, loginReq.LastRecvDownSeqid + 1);
                        Volatile.Write(ref _serverSeqId, resumedServerSeq);

                        replayFramesToSend = matchedRecord.ReplayFrames
                            .Where(f => f.DownSeqId > loginReq.LastRecvDownSeqid)
                            .OrderBy(f => f.DownSeqId)
                            .ToArray();
                        SeedReplayBuffer(matchedRecord.ReplayFrames, matchedRecord.ReplayEvictedUpToDownSeqId);
                        lock (_replayLock)
                            _interruptedCommittedRequest = matchedRecord.InterruptedCommittedRequest;

                        // Keep matchedRecord.ReconnectToken on ctx until SC_LOGIN is flushed so if SC_LOGIN throws,
                        // RunAsync.finally re-saves a ticket matching the token the client still holds.
                        ctx = new PlayerSessionContext(
                            this,
                            player,
                            _assets,
                            _store,
                            _registry.GetPlayerLock(player.Uid),
                            matchedRecord.Level)
                        {
                            ReconnectToken = matchedRecord.ReconnectToken,
                            SessionGeneration = matchedRecord.SessionGeneration > 0
                                ? matchedRecord.SessionGeneration
                                : PlayerSessionContext.NextSessionGeneration(),
                            IsFullSyncCompleted = true,
                            LastClientTs = matchedRecord.LastClientTs,
                            ActiveVisitHostRoleId = matchedRecord.ActiveVisitHostRoleId,
                            ExternalRoleMoveEnabled = matchedRecord.ExternalRoleMoveEnabled,
                            ExternalRoleMoveReason = matchedRecord.ExternalRoleMoveReason,
                            ExternalRoleMoveRuleId = matchedRecord.ExternalRoleMoveRuleId,
                            ActiveMatchRoomCode = matchedRecord.ActiveMatchRoomCode,
                            ActivePlayRoomCode = matchedRecord.ActivePlayRoomCode,
                            ActiveQuickMatchGameType = matchedRecord.ActiveQuickMatchGameType,
                        };
                        if (carryPendingSave)
                            ctx.MarkDeferredSavePending();

                        // Reconcile restored room/queue state against live registries before publishing ctx and sending SC_RECONNECT_INCR.
                        var reconcileMessages = _registry.InvokeReconnectReconcileHooks(ctx, _logger);

                        var replayDeadline = _registry.ReconnectReplayDeadline ??
                                             TimeSpan.FromSeconds(Math.Max(10, _options.SendTimeoutSeconds * 3));
                        using var replayDeadlineCts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
                        replayDeadlineCts.CancelAfter(replayDeadline);
                        var replayToken = replayDeadlineCts.Token;

                        await _sendLock.WaitAsync(CancellationToken.None);
                        try
                        {
                            _registry.Register(ctx);

                            try
                            {
                                await SendInternalLockedAsync(new SC_LOGIN
                                {
                                    Uid = player.Uid,
                                    ReconnectToken = rotatedToken,
                                    IsReconnect = true,
                                    IsClientReconnect = true,
                                    LastRecvUpSeqid = matchedRecord.LastRecvUpSeqid,
                                    RoleId = player.Base.RoleId.ToString(CultureInfo.InvariantCulture),
                                    ServerTime = PlayerSessionContext.ServerTimeSec(),
                                    ServerTimeZone = 3,
                                    ServerAreaType = 1,
                                    BranchVersion = branchVersion
                                }, replayToken, useZeroDownSeqId: true);

                                ctx.ReconnectToken = rotatedToken;

                                foreach (var (_, frameBytes) in replayFramesToSend)
                                    await SendRawFrameLockedAsync(frameBytes, replayToken);

                                await SendInternalLockedAsync(
                                    new SC_RECONNECT_INCR { IsClientReconnect = true },
                                    replayToken,
                                    useZeroDownSeqId: false);

                                foreach (var reconcileMsg in reconcileMessages)
                                {
                                    await SendInternalLockedAsync(
                                        reconcileMsg,
                                        replayToken,
                                        useZeroDownSeqId: false);
                                }
                            }
                            catch (OperationCanceledException) when (replayDeadlineCts.IsCancellationRequested && !sessionToken.IsCancellationRequested)
                            {
                                throw new TimeoutException($"Seamless reconnect replay exceeded overall deadline ({replayDeadline.TotalSeconds:0.##}s).");
                            }
                        }
                        finally
                        {
                            _sendLock.Release();
                        }

                        isSeamlessReconnected = true;
                    }, CancellationToken.None);

                    if (fallbackExpiredRecords.Count > 0)
                        await _registry.CleanupExpiredReconnectRecordsAsync(fallbackExpiredRecords, _logger);

                    if (incompleteSupersededCtx is not null)
                    {
                        if (claimedIncompleteFinalize)
                        {
                            try
                            {
                                await _registry.InvokeDisconnectHooksAsync(incompleteSupersededCtx, _logger);
                            }
                            finally
                            {
                                incompleteSupersededCtx.MarkFinalizeCompleted();
                            }
                        }
                        else
                        {
                            await incompleteSupersededCtx.WaitForFinalizeCompletedAsync();
                        }
                    }

                    if (abandonedTicketRecord is not null)
                    {
                        await _registry.InvokeAbandonedReconnectCleanupAsync(
                            abandonedTicketRecord.Uid,
                            abandonedTicketRecord.RoleId,
                            abandonedTicketRecord.SessionGeneration,
                            _logger);
                    }

                    if (rejectReason != ReconnectRejectReason.None)
                    {
                        if (rejectReason == ReconnectRejectReason.UnknownOrExpiredToken)
                        {
                            _logger.LogInformation(
                                "Client {Remote} reconnect rejected for UID '{Uid}' (unknown or expired reconnect token).",
                                RemoteEndPoint,
                                loginReq.Uid);
                        }
                        else
                        {
                            _logger.LogInformation(
                                "Client {Remote} reconnect rejected for UID '{Uid}' (client down_seqid {ClientDownSeq} behind replay floor {ReplayFloor}).",
                                RemoteEndPoint,
                                loginReq.Uid,
                                loginReq.LastRecvDownSeqid,
                                rejectedReplayFloor);
                        }

                        await SendInternalAsync(new SC_LOGIN
                        {
                            Uid = loginReq.Uid,
                            IsReconnect = false,
                            IsClientReconnect = true,
                            ServerTime = PlayerSessionContext.ServerTimeSec(),
                            ServerTimeZone = 3,
                            ServerAreaType = 1,
                            BranchVersion = branchVersion
                        }, sessionToken, useZeroDownSeqId: true);
                        return;
                    }
                }
                else
                {
                    // Normal cold login: pre-kick any live session outside PlayerLock so an in-flight
                    // socket write holding PlayerLock unblocks immediately before we acquire PlayerLock.
                    if (_registry.TryGet(loginReq.Uid, out var preExistingCtx) && preExistingCtx is not null)
                        preExistingCtx.Session?.Kick("Duplicate login");

                    PlayerSessionContext? supersededCtx = null;
                    ReconnectSessionRecord? invalidatedTicket = null;
                    var claimedFinalize = false;

                    // Serialize against any in-flight disconnect finalization (SaveForFinalizeAsync + Unregister)
                    // and reconnect-ticket writes under PlayerLock before loading from disk.
                    await _registry.RunWithPlayerLockAsync(loginReq.Uid, async () =>
                    {
                        _registry.TryRemoveReconnectRecord(loginReq.Uid, out invalidatedTicket);
                        RecordProcessedClientSeqId(firstFrame.Head.UpSeqid);

                        if (_registry.TryGet(loginReq.Uid, out var existingCtx) && existingCtx is not null)
                        {
                            supersededCtx = existingCtx;
                            existingCtx.Session?.Kick("Duplicate login");

                            if (existingCtx.TryClaimFinalize())
                            {
                                claimedFinalize = true;
                                try
                                {
                                    existingCtx.Player.Social ??= new PlayerSocialData();
                                    existingCtx.Player.Social.LastLogoutTime = PlayerSessionContext.ServerTimeSec();
                                    await existingCtx.SaveForFinalizeAsync(CancellationToken.None);
                                }
                                catch (Exception ex)
                                {
                                    _logger.LogWarning(
                                        ex,
                                        "Failed to save existing session for UID '{Uid}' before duplicate login swap.",
                                        loginReq.Uid);
                                }
                            }

                            existingCtx.IsSuperseded = true;
                            _registry.Unregister(existingCtx);
                        }
                    }, CancellationToken.None);

                    if (supersededCtx is not null)
                    {
                        if (claimedFinalize)
                        {
                            try
                            {
                                await _registry.InvokeDisconnectHooksAsync(supersededCtx, _logger);
                            }
                            finally
                            {
                                supersededCtx.MarkFinalizeCompleted();
                            }
                        }
                        else
                        {
                            await supersededCtx.WaitForFinalizeCompletedAsync();
                        }
                    }
                    else
                    {
                        // Complete abandoned room/queue/dungeon cleanup BEFORE publishing the replacement context
                        // so cold-login cleanup can never evict memberships created after Register(ctx).
                        await _registry.InvokeAbandonedReconnectCleanupAsync(
                            loginReq.Uid,
                            invalidatedTicket?.RoleId ?? 0,
                            abandonedGeneration: 0,
                            _logger);
                    }

                    await _registry.RunWithPlayerLockAsync(loginReq.Uid, async () =>
                    {
                        var player = await _store.LoadOrCreateAsync(loginReq.Uid, _assets, sessionToken);
                        var reconnectToken = Guid.NewGuid().ToString("N");

                        player.Social ??= new PlayerSocialData();
                        player.Social.LastLoginTime = PlayerSessionContext.ServerTimeSec();
                        ctx = new PlayerSessionContext(this, player, _assets, _store, _registry.GetPlayerLock(player.Uid))
                        {
                            ReconnectToken = reconnectToken
                        };

                        await _sendLock.WaitAsync(CancellationToken.None);
                        try
                        {
                            _registry.Register(ctx);

                            await SendInternalLockedAsync(new SC_LOGIN
                            {
                                Uid = player.Uid,
                                ReconnectToken = reconnectToken,
                                RoleId = player.Base.RoleId.ToString(CultureInfo.InvariantCulture),
                                ServerTime = PlayerSessionContext.ServerTimeSec(),
                                ServerTimeZone = 3,
                                ServerAreaType = 1,
                                BranchVersion = branchVersion
                            }, sessionToken, useZeroDownSeqId: false);
                        }
                        finally
                        {
                            _sendLock.Release();
                        }
                    }, sessionToken);
                }
            }
            finally
            {
                loginGate.Release();
            }

            if (isSeamlessReconnected)
            {
                _logger.LogInformation(
                    "Client {Remote} seamlessly reconnected as UID '{Uid}' (roleId={RoleId}, lastClientSeq={ClientSeq}, replayed={ReplayedCount}).",
                    RemoteEndPoint,
                    ctx!.Uid,
                    ctx.Player.Base.RoleId,
                    LastProcessedClientSeqId,
                    replayFramesToSend.Length);
            }
            else
            {
                _logger.LogInformation(
                    "Client {Remote} logged in as UID '{Uid}' (roleId={RoleId}).",
                    RemoteEndPoint,
                    ctx!.Uid,
                    ctx.Player.Base.RoleId);

                await _registry.RunWithPlayerLockAsync(
                    ctx.Uid,
                    async () =>
                    {
                        await _loginSync.SyncOnLoginAsync(ctx, sessionToken);
                        ctx.IsFullSyncCompleted = true;
                    },
                    sessionToken);
            }

            // 2. Main packet receive loop
            var idleTimeout = TimeSpan.FromSeconds(_options.SubsequentRequestTimeoutSeconds);
            while (!sessionToken.IsCancellationRequested)
            {
                var (frame, err) = await ReadWithTimeoutAsync(idleTimeout, sessionToken);
                if (err != FrameReadError.None)
                {
                    if (err != FrameReadError.EndOfStream)
                        _logger.LogWarning("Frame error for UID '{Uid}' ({Remote}): {Error}.", ctx.Uid, RemoteEndPoint, err);
                    break;
                }

                if (!await ProcessFrameAsync(ctx, frame, sessionToken))
                    break;
            }
        }
        catch (OperationCanceledException) when (serverShutdownToken.IsCancellationRequested)
        {
            await TrySendErrorAsync(CODE.ErrServerClosed, TimeSpan.FromMilliseconds(500));
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
        {
            _logger.LogDebug("Session from {Remote} cancelled.", RemoteEndPoint);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Session from {Remote} timed out.", RemoteEndPoint);
        }
        catch (ObjectDisposedException)
        {
            // Normal close triggered by Kick or shutdown
        }
        catch (IOException)
        {
            // Normal client disconnect
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error in session from {Remote}.", RemoteEndPoint);
        }
        finally
        {
            if (ctx is not null)
            {
                var claimedFinalize = false;
                IReadOnlyList<ReconnectSessionRecord> prunedExpiredRecords = [];
                await _registry.RunWithPlayerLockAsync(ctx.Uid, async () =>
                {
                    try
                    {
                        var isCurrent = _registry.IsCurrent(ctx);
                        if (ctx.TryClaimFinalize())
                        {
                            claimedFinalize = true;
                            if (isCurrent && !ctx.IsSuperseded)
                            {
                                var finalizeSaveSucceeded = false;
                                try
                                {
                                    ctx.Player.Social ??= new PlayerSocialData();
                                    ctx.Player.Social.LastLogoutTime = PlayerSessionContext.ServerTimeSec();
                                    await ctx.SaveForFinalizeAsync(CancellationToken.None);
                                    finalizeSaveSucceeded = true;
                                }
                                catch (Exception ex)
                                {
                                    _logger.LogWarning(ex, "Failed to save player '{Uid}' on disconnect.", ctx.Uid);
                                }

                                if (!ctx.IsExplicitLogout &&
                                    !serverShutdownToken.IsCancellationRequested &&
                                    !string.IsNullOrWhiteSpace(ctx.ReconnectToken) &&
                                    ctx.IsFullSyncCompleted &&
                                    finalizeSaveSucceeded)
                                {
                                    prunedExpiredRecords = _registry.SaveReconnectRecordAndCollectExpired(BuildReconnectRecord(ctx));
                                    ctx.HasReconnectTicketSaved = true;
                                }
                                else
                                {
                                    _registry.InvalidateReconnectRecord(ctx.Uid);
                                    prunedExpiredRecords = _registry.PruneExpiredReconnectRecords();
                                }
                            }
                        }
                    }
                    finally
                    {
                        _registry.Unregister(ctx);
                    }
                }, CancellationToken.None);

                if (prunedExpiredRecords.Count > 0)
                    await _registry.CleanupExpiredReconnectRecordsAsync(prunedExpiredRecords, _logger);

                if (claimedFinalize)
                {
                    try
                    {
                        await _registry.InvokeDisconnectHooksAsync(ctx, _logger);
                    }
                    finally
                    {
                        ctx.MarkFinalizeCompleted();
                    }
                }
            }

            _sessionCts = null;
            sessionCts.Dispose();
            _logger.LogDebug("TCP client disconnected from {Remote}.", RemoteEndPoint);
        }
    }

    private async Task<bool> ProcessFrameAsync(PlayerSessionContext ctx, PacketFrame frame, CancellationToken ct)
    {
        if (frame.Head.Msgid == (int)CSMessageID.CsMergeMsg)
        {
            CS_MERGE_MSG merge;
            try
            {
                merge = CS_MERGE_MSG.Parser.ParseFrom(frame.Body);
            }
            catch (InvalidProtocolBufferException)
            {
                return false;
            }

            var bytes = merge.Msg.Memory;
            var offset = 0;
            while (offset < bytes.Length)
            {
                var (subFrame, subErr, consumed) = PacketFrameCodec.ReadFromSpan(bytes.Span[offset..], validateCsMessageId: true);
                if (subErr == FrameReadError.EndOfStream)
                    break;
                if (subErr != FrameReadError.None)
                    return false;

                offset += consumed;
                if (TryConsumeInterruptedCommittedDuplicate(subFrame.Head.UpSeqid, subFrame.Head.Msgid))
                {
                    _logger.LogDebug(
                        "UID {Uid}: ignoring duplicate retry of already-committed merged request (upSeq={UpSeq}, msgId={MsgId}).",
                        ctx.Uid,
                        subFrame.Head.UpSeqid,
                        subFrame.Head.Msgid);
                    RecordProcessedClientSeqId(subFrame.Head.UpSeqid);
                    continue;
                }

                _clientSeqId = subFrame.Head.UpSeqid;
                _currentClientMsgId = subFrame.Head.Msgid;
                if (!await _dispatcher.DispatchAsync(ctx, subFrame.Head.Msgid, subFrame.Body, ct))
                    return false;
                RecordProcessedClientSeqId(subFrame.Head.UpSeqid);
            }
            RecordProcessedClientSeqId(frame.Head.UpSeqid);
            return true;
        }

        if (TryConsumeInterruptedCommittedDuplicate(frame.Head.UpSeqid, frame.Head.Msgid))
        {
            _logger.LogDebug(
                "UID {Uid}: ignoring duplicate retry of already-committed request (upSeq={UpSeq}, msgId={MsgId}).",
                ctx.Uid,
                frame.Head.UpSeqid,
                frame.Head.Msgid);
            RecordProcessedClientSeqId(frame.Head.UpSeqid);
            return true;
        }

        _clientSeqId = frame.Head.UpSeqid;
        _currentClientMsgId = frame.Head.Msgid;
        var ok = await _dispatcher.DispatchAsync(ctx, frame.Head.Msgid, frame.Body, ct);
        if (ok)
            RecordProcessedClientSeqId(frame.Head.UpSeqid);
        return ok;
    }

    private async ValueTask<(PacketFrame Frame, FrameReadError Error)> ReadWithTimeoutAsync(
        TimeSpan timeout,
        CancellationToken serverShutdownToken)
    {
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(serverShutdownToken, timeoutCts.Token);
        try
        {
            return await PacketFrameCodec.ReadAsync(_stream, validateCsMessageId: true, linked.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !serverShutdownToken.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    private async Task TrySendErrorAsync(CODE code, TimeSpan? timeout = null)
    {
        try
        {
            if (timeout.HasValue)
            {
                using var cts = new CancellationTokenSource(timeout.Value);
                await SendAsync(new SC_NTF_ERROR_CODE { ErrorCode = (int)code }, cts.Token);
            }
            else
            {
                await SendAsync(new SC_NTF_ERROR_CODE { ErrorCode = (int)code }, CancellationToken.None);
            }
        }
        catch
        {
            // Ignore write errors while closing
        }
    }

    private static bool IsValidUid(string? uid)
    {
        if (string.IsNullOrEmpty(uid) || uid.Length > MaxUidLength)
            return false;
        foreach (var ch in uid)
        {
            if (!char.IsAsciiLetterOrDigit(ch))
                return false;
        }
        return true;
    }

    public ValueTask DisposeAsync()
    {
        _sendLock.Dispose();
        _stream.Dispose();
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}
