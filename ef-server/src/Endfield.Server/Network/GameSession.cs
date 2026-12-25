using System.Collections.Concurrent;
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

    public void Register(PlayerSessionContext ctx) => _active[ctx.Uid] = ctx;

    public void Unregister(PlayerSessionContext ctx)
    {
        if (_active.TryGetValue(ctx.Uid, out var current) && ReferenceEquals(current, ctx))
            _active.TryRemove(ctx.Uid, out _);
    }

    public bool TryGet(string uid, out PlayerSessionContext? ctx) => _active.TryGetValue(uid, out ctx);
    public IReadOnlyCollection<string> OnlineUids => _active.Keys.ToList();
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

    public async Task RunAsync(CancellationToken serverShutdownToken)
    {
        _logger.LogDebug("TCP client connected from {Remote}.", RemoteEndPoint);
        PlayerSessionContext? ctx = null;

        try
        {
            // 1. Receive first request (must be CS_LOGIN within FirstRequestTimeoutSeconds)
            var (firstFrame, firstErr) = await ReadWithTimeoutAsync(
                TimeSpan.FromSeconds(_options.FirstRequestTimeoutSeconds),
                serverShutdownToken);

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

            await SendAsync(new SC_LOGIN
            {
                Uid = loginReq.Uid,
                ServerTime = PlayerSessionContext.ServerTimeSec(),
                ServerTimeZone = 3
            }, serverShutdownToken);

            var player = await _store.LoadOrCreateAsync(loginReq.Uid, _assets, serverShutdownToken);
            ctx = new PlayerSessionContext(this, player, _assets, _store);
            _registry.Register(ctx);

            _logger.LogInformation("Client {Remote} logged in as UID '{Uid}'.", RemoteEndPoint, loginReq.Uid);
            await _loginSync.SyncOnLoginAsync(ctx, serverShutdownToken);

            // 2. Main packet receive loop
            var idleTimeout = TimeSpan.FromSeconds(_options.SubsequentRequestTimeoutSeconds);
            while (!serverShutdownToken.IsCancellationRequested)
            {
                var (frame, err) = await ReadWithTimeoutAsync(idleTimeout, serverShutdownToken);
                if (err != FrameReadError.None)
                {
                    if (err != FrameReadError.EndOfStream)
                        _logger.LogWarning("Frame error for UID '{Uid}' ({Remote}): {Error}.", ctx.Uid, RemoteEndPoint, err);
                    break;
                }

                if (!await ProcessFrameAsync(ctx, frame, serverShutdownToken))
                    break;
            }
        }
        catch (OperationCanceledException) when (serverShutdownToken.IsCancellationRequested)
        {
            await TrySendErrorAsync(CODE.ErrServerClosed);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Session from {Remote} timed out.", RemoteEndPoint);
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
                _registry.Unregister(ctx);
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
