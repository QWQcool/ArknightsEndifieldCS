using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Network;

public sealed class SessionRegistry
{
    private readonly ConcurrentDictionary<string, PlayerSessionContext> _active = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<Func<PlayerSessionContext, Task>> _disconnectHooks = new();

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

    public void Unregister(PlayerSessionContext ctx)
    {
        if (_active.TryGetValue(ctx.Uid, out var current) && ReferenceEquals(current, ctx))
            _active.TryRemove(ctx.Uid, out _);
    }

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
}

public sealed class GameSession : IAsyncDisposable
{
    private const int MaxUidLength = 16;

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

    private ulong _clientSeqId;
    private ulong _serverSeqId;
    private CancellationTokenSource? _sessionCts;

    public string RemoteEndPoint { get; }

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

    public async ValueTask SendAsync(IMessage message, CancellationToken ct)
    {
        var msgId = MessageRegistry.GetScMessageId(message);

        await _sendLock.WaitAsync(ct);
        try
        {
            var packet = PacketFrameCodec.Encode(msgId, _clientSeqId, _serverSeqId, message);
            using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            sendCts.CancelAfter(TimeSpan.FromSeconds(_options.SendTimeoutSeconds));
            await _stream.WriteAsync(packet, sendCts.Token);
            await _stream.FlushAsync(sendCts.Token);
            _serverSeqId++;
        }
        finally
        {
            _sendLock.Release();
        }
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

            if (_registry.TryGet(loginReq.Uid, out var existingCtx) && existingCtx is not null)
            {
                existingCtx.IsSuperseded = true;
                try
                {
                    existingCtx.Player.Social ??= new PlayerSocialData();
                    existingCtx.Player.Social.LastLogoutTime = PlayerSessionContext.ServerTimeSec();
                    await existingCtx.SaveAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to save existing session for UID '{Uid}' before duplicate login swap.", loginReq.Uid);
                }

                existingCtx.Session?.Kick("Duplicate login");
            }

            var player = await _store.LoadOrCreateAsync(loginReq.Uid, _assets, sessionToken);
            var branchVersion = !string.IsNullOrWhiteSpace(loginReq.BranchVersion)
                ? loginReq.BranchVersion
                : expectedClientVersion;

            await SendAsync(new SC_LOGIN
            {
                Uid = loginReq.Uid,
                RoleId = player.Base.RoleId.ToString(CultureInfo.InvariantCulture),
                ServerTime = PlayerSessionContext.ServerTimeSec(),
                ServerTimeZone = 3,
                ServerAreaType = 1,
                BranchVersion = branchVersion
            }, sessionToken);

            player.Social ??= new PlayerSocialData();
            player.Social.LastLoginTime = PlayerSessionContext.ServerTimeSec();
            ctx = new PlayerSessionContext(this, player, _assets, _store);
            _registry.Register(ctx);

            _logger.LogInformation(
                "Client {Remote} logged in as UID '{Uid}' (roleId={RoleId}).",
                RemoteEndPoint,
                loginReq.Uid,
                player.Base.RoleId);
            await _loginSync.SyncOnLoginAsync(ctx, sessionToken);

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
            await TrySendErrorAsync(CODE.ErrServerClosed);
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
                var wasCurrent = _registry.IsCurrent(ctx);
                _registry.Unregister(ctx);

                if (!ctx.IsSuperseded && wasCurrent)
                {
                    try
                    {
                        ctx.Player.Social ??= new PlayerSocialData();
                        ctx.Player.Social.LastLogoutTime = PlayerSessionContext.ServerTimeSec();
                        await ctx.SaveAsync(CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to save player '{Uid}' on disconnect.", ctx.Uid);
                    }
                }

                await _registry.InvokeDisconnectHooksAsync(ctx, _logger);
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
                _clientSeqId = subFrame.Head.UpSeqid;
                if (!await _dispatcher.DispatchAsync(ctx, subFrame.Head.Msgid, subFrame.Body, ct))
                    return false;
            }
            return true;
        }

        _clientSeqId = frame.Head.UpSeqid;
        return await _dispatcher.DispatchAsync(ctx, frame.Head.Msgid, frame.Body, ct);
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

    private async Task TrySendErrorAsync(CODE code)
    {
        try
        {
            await SendAsync(new SC_NTF_ERROR_CODE { ErrorCode = (int)code }, CancellationToken.None);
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
