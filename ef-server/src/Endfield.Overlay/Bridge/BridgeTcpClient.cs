using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Endfield.Overlay.Bridge;

public sealed record BridgeClientState(
    bool IsConnected,
    string LastStatus,
    double LastLatencyMs,
    string LastError,
    DateTimeOffset LastUpdatedUtc,
    uint RemotePid = 0);

internal readonly record struct QueuedBridgeCommand(
    string Command,
    string? CoalesceKey,
    bool AllowRetry,
    bool IsWrite,
    long DeadlineTick,
    long Generation);

internal sealed class BridgeCommandQueue
{
    private readonly int _capacity;
    private readonly object _lock = new();
    private readonly LinkedList<QueuedBridgeCommand> _items = new();
    private readonly Dictionary<string, LinkedListNode<QueuedBridgeCommand>> _coalesceNodes = new(StringComparer.OrdinalIgnoreCase);
    private long _generation;

    public BridgeCommandQueue(int capacity = 32)
    {
        _capacity = Math.Max(1, capacity);
    }

    public long Generation
    {
        get
        {
            lock (_lock)
                return _generation;
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
                return _items.Count;
        }
    }

    public static bool TryExtractCoalesceKey(string command, out string key)
    {
        key = "";
        if (string.IsNullOrWhiteSpace(command))
            return false;

        var trimmed = command.Trim();
        if (trimmed.StartsWith("SET ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed.AsSpan(4).TrimStart();
            if (rest.IsEmpty)
                return false;

            var sep = rest.IndexOf(' ');
            var token = sep > 0 ? rest[..sep] : rest;
            if (token.IsEmpty)
                return false;

            key = "SET:" + token.ToString().ToLowerInvariant();
            return true;
        }

        if (trimmed.StartsWith("TP ", StringComparison.OrdinalIgnoreCase))
        {
            key = "TP";
            return true;
        }

        if (string.Equals(trimmed, "STATUS", StringComparison.OrdinalIgnoreCase))
        {
            key = "STATUS";
            return true;
        }

        return false;
    }

    public static bool IsResetCommand(string command) =>
        string.Equals(command.Trim(), "RESET", StringComparison.OrdinalIgnoreCase);

    public static bool IsWriteCommand(string command)
    {
        var trimmed = command.Trim();
        return !string.Equals(trimmed, "PING", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(trimmed, "STATUS", StringComparison.OrdinalIgnoreCase);
    }

    public bool Enqueue(string command, bool allowRetry, long nowTick, long deadlineMs)
    {
        if (string.IsNullOrWhiteSpace(command))
            return false;

        var trimmed = command.Trim();
        var isReset = IsResetCommand(trimmed);
        var isWrite = IsWriteCommand(trimmed);
        var hasKey = TryExtractCoalesceKey(trimmed, out var key);
        var deadlineTick = nowTick + Math.Max(50, deadlineMs);

        lock (_lock)
        {
            PurgeExpiredLocked(nowTick);

            if (isReset)
            {
                // RESET supersedes all earlier queued write commands.
                _items.Clear();
                _coalesceNodes.Clear();
            }
            else if (hasKey && _coalesceNodes.TryGetValue(key, out var existing))
            {
                _items.Remove(existing);
                _coalesceNodes.Remove(key);
            }

            while (_items.Count >= _capacity)
            {
                var oldest = _items.First!;
                _items.RemoveFirst();
                if (oldest.Value.CoalesceKey is not null &&
                    _coalesceNodes.TryGetValue(oldest.Value.CoalesceKey, out var mapped) &&
                    ReferenceEquals(mapped, oldest))
                {
                    _coalesceNodes.Remove(oldest.Value.CoalesceKey);
                }
            }

            var item = new QueuedBridgeCommand(
                trimmed,
                hasKey ? key : null,
                allowRetry,
                isWrite,
                deadlineTick,
                _generation);
            var node = _items.AddLast(item);
            if (hasKey)
                _coalesceNodes[key] = node;
            return true;
        }
    }

    public bool TryDequeueNext(long nowTick, out QueuedBridgeCommand item)
    {
        lock (_lock)
        {
            PurgeExpiredLocked(nowTick);
            if (_items.First is null)
            {
                item = default;
                return false;
            }

            var first = _items.First;
            _items.RemoveFirst();
            if (first.Value.CoalesceKey is not null &&
                _coalesceNodes.TryGetValue(first.Value.CoalesceKey, out var mapped) &&
                ReferenceEquals(mapped, first))
            {
                _coalesceNodes.Remove(first.Value.CoalesceKey);
            }

            item = first.Value;
            return true;
        }
    }

    public int ClearAndAdvanceGeneration()
    {
        lock (_lock)
        {
            var dropped = _items.Count;
            _items.Clear();
            _coalesceNodes.Clear();
            _generation++;
            return dropped;
        }
    }

    private void PurgeExpiredLocked(long nowTick)
    {
        var node = _items.First;
        while (node is not null)
        {
            var next = node.Next;
            if (nowTick >= node.Value.DeadlineTick)
            {
                _items.Remove(node);
                if (node.Value.CoalesceKey is not null &&
                    _coalesceNodes.TryGetValue(node.Value.CoalesceKey, out var mapped) &&
                    ReferenceEquals(mapped, node))
                {
                    _coalesceNodes.Remove(node.Value.CoalesceKey);
                }
            }
            node = next;
        }
    }
}

public sealed class BridgeTcpClient : IDisposable
{
    private static readonly TimeSpan IoTimeout = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ProbeIntervalDisconnected = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan ProbeIntervalConnected = TimeSpan.FromMilliseconds(2000);
    private const long DefaultCommandDeadlineMs = 1200;
    private const int CommandQueueCapacity = 32;

    private readonly int _port;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly SemaphoreSlim _queueSignal = new(0, 1);
    private readonly BridgeCommandQueue _commandQueue = new(CommandQueueCapacity);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _probeTask;
    private readonly Task _consumerTask;

    private TcpClient? _client;
    private NetworkStream? _stream;
    private uint _connectedRemotePid;
    private uint _expectedTargetPid;
    private volatile bool _writesAllowed;
    private BridgeClientState _state = new(false, "Disconnected", 0.0, "", DateTimeOffset.MinValue, 0);
    private bool _disposed;

    public BridgeTcpClient(int port = 10081)
    {
        _port = Math.Clamp(port, 1, 65535);
        _probeTask = Task.Run(() => ProbeLoopAsync(_cts.Token));
        _consumerTask = Task.Run(() => CommandConsumerLoopAsync(_cts.Token));
    }

    public int Port => _port;

    public BridgeClientState State => Volatile.Read(ref _state);

    public uint ExpectedTargetPid => Volatile.Read(ref _expectedTargetPid);

    public bool WritesAllowed => _writesAllowed;

    public static uint ParsePidFromStatus(string? statusResponse)
    {
        if (string.IsNullOrWhiteSpace(statusResponse))
            return 0;

        var span = statusResponse.AsSpan();
        var i = 0;
        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i]))
                i++;
            if (i >= span.Length)
                break;

            var start = i;
            while (i < span.Length && !char.IsWhiteSpace(span[i]))
                i++;

            var token = span[start..i];
            if (token.StartsWith("pid=".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(token[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                return pid;
            }
        }

        return 0;
    }

    public void SetTargetGuard(uint expectedTargetPid, bool writesAllowed)
    {
        var prevPid = Interlocked.Exchange(ref _expectedTargetPid, expectedTargetPid);
        var prevAllowed = _writesAllowed;
        _writesAllowed = writesAllowed;

        var targetLostOrChanged = (prevPid != 0 && prevPid != expectedTargetPid);
        if (targetLostOrChanged || (prevAllowed && !writesAllowed))
        {
            _commandQueue.ClearAndAdvanceGeneration();
        }

        if (targetLostOrChanged)
        {
            ResetConnectionAsyncSafe("Target game exited or PID changed");
        }
    }

    public void ResetConnectionAndQueue(string reason = "Target reset")
    {
        _commandQueue.ClearAndAdvanceGeneration();
        ResetConnectionAsyncSafe(reason);
    }

    private void ResetConnectionAsyncSafe(string reason)
    {
        if (_disposed)
            return;

        if (_ioLock.Wait(0))
        {
            try
            {
                CloseSocket();
                Volatile.Write(
                    ref _state,
                    new BridgeClientState(false, "Disconnected", 0.0, reason, DateTimeOffset.UtcNow, 0));
            }
            finally
            {
                try
                {
                    _ioLock.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
        else
        {
            // Force-close underlying socket to unblock any hung read/write immediately.
            CloseSocket();
            Volatile.Write(
                ref _state,
                new BridgeClientState(false, "Disconnected", 0.0, reason, DateTimeOffset.UtcNow, 0));
        }
    }

    public Task<string?> PingAsync() => SendCommandAsync("PING", allowRetry: true);

    public Task<string?> StatusAsync() => SendCommandAsync("STATUS", allowRetry: true);

    public Task<string?> SetFlyAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET fly 1" : "SET fly 0", allowRetry: true);

    public Task<string?> SetFlySpeedAsync(float speed) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"SET fly_speed {speed:0.##}"), allowRetry: true);

    public Task<string?> SetSpeedMultAsync(float mult) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"SET speed {mult:0.##}"), allowRetry: true);

    public Task<string?> SetDamageMultAsync(float mult) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"SET damage_mult {mult:0.##}"), allowRetry: true);

    public Task<string?> SetInfDashAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET inf_dash 1" : "SET inf_dash 0", allowRetry: true);

    public Task<string?> SetNoCdAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET no_cd 1" : "SET no_cd 0", allowRetry: true);

    public Task<string?> SetNoCostAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET no_cost 1" : "SET no_cost 0", allowRetry: true);

    public Task<string?> SetInfUltAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET inf_ult 1" : "SET inf_ult 0", allowRetry: true);

    public Task<string?> SetInfAtbAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET inf_atb 1" : "SET inf_atb 0", allowRetry: true);

    public Task<string?> FillUltAsync() =>
        SendCommandAsync("FILL_ULT", allowRetry: true);

    public Task<string?> SetCamSensAsync(float sens) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"SET cam_sens {sens:0.##}"), allowRetry: true);

    public Task<string?> SetNoDitherAsync(bool enabled) =>
        SendCommandAsync(enabled ? "SET no_dither 1" : "SET no_dither 0", allowRetry: true);

    public Task<string?> SetTimeScaleAsync(float scale) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"SET timescale {scale:0.##}"), allowRetry: true);

    public Task<string?> SetFovAsync(float fov) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"SET fov {fov:0.##}"), allowRetry: true);

    public Task<string?> TeleportLocalAsync(float x, float y, float z) =>
        SendCommandAsync(string.Create(CultureInfo.InvariantCulture, $"TP {x:0.###} {y:0.###} {z:0.###}"), allowRetry: false);

    public Task<string?> ResetAsync() => SendCommandAsync("RESET", allowRetry: true);

    public void SendCommandFireAndForget(string command, bool allowRetry = true)
    {
        if (_disposed || _cts.IsCancellationRequested || string.IsNullOrWhiteSpace(command))
            return;

        if (BridgeCommandQueue.IsWriteCommand(command) && !_writesAllowed)
            return;

        if (_commandQueue.Enqueue(command, allowRetry, Environment.TickCount64, DefaultCommandDeadlineMs))
        {
            try
            {
                _queueSignal.Release();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (SemaphoreFullException)
            {
            }
        }
    }

    public Task<string?> SendCommandAsync(string command, bool allowRetry = true) =>
        SendCommandInternalAsync(
            command,
            allowRetry,
            Environment.TickCount64 + DefaultCommandDeadlineMs,
            expectedQueueGeneration: null);

    private async Task CommandConsumerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _queueSignal.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            while (!ct.IsCancellationRequested &&
                   _commandQueue.TryDequeueNext(Environment.TickCount64, out var item))
            {
                if (item.IsWrite && !_writesAllowed)
                    continue;

                if (Environment.TickCount64 >= item.DeadlineTick)
                    continue;

                await SendCommandInternalAsync(
                    item.Command,
                    item.AllowRetry,
                    item.DeadlineTick,
                    item.Generation).ConfigureAwait(false);
            }
        }
    }

    private async Task<string?> SendCommandInternalAsync(
        string command,
        bool allowRetry,
        long deadlineTick,
        long? expectedQueueGeneration)
    {
        if (_disposed || _cts.IsCancellationRequested)
            return null;

        var isWrite = BridgeCommandQueue.IsWriteCommand(command);
        if (isWrite && !_writesAllowed)
            return null;

        var acquired = false;
        try
        {
            var waitRemainingMs = deadlineTick - Environment.TickCount64;
            if (waitRemainingMs <= 0)
                return null;

            acquired = await _ioLock.WaitAsync((int)Math.Min(waitRemainingMs, int.MaxValue), _cts.Token)
                .ConfigureAwait(false);
            if (!acquired)
                return null;

            if (expectedQueueGeneration.HasValue && _commandQueue.Generation != expectedQueueGeneration.Value)
                return null;

            if (isWrite && !_writesAllowed)
                return null;

            var maxAttempts = allowRetry ? 2 : 1;
            Exception? lastEx = null;

            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                if (expectedQueueGeneration.HasValue && _commandQueue.Generation != expectedQueueGeneration.Value)
                    return null;

                var remainingMs = deadlineTick - Environment.TickCount64;
                if (remainingMs <= 0)
                    return null;

                var sw = Stopwatch.StartNew();
                try
                {
                    using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                    var attemptTimeoutMs = (int)Math.Clamp(Math.Min(remainingMs, (long)IoTimeout.TotalMilliseconds), 25, (long)IoTimeout.TotalMilliseconds);
                    opCts.CancelAfter(attemptTimeoutMs);

                    await EnsureConnectedAsync(opCts.Token).ConfigureAwait(false);
                    var stream = _stream!;

                    // Verify bridge host PID on a fresh connection before executing any write command.
                    if (isWrite && _connectedRemotePid == 0)
                    {
                        var statusResp = await ExchangeLineAsync(stream, "STATUS", opCts.Token).ConfigureAwait(false);
                        var parsed = ParsePidFromStatus(statusResp);
                        if (parsed != 0)
                            _connectedRemotePid = parsed;
                    }

                    var expectedPid = Volatile.Read(ref _expectedTargetPid);
                    if (isWrite && expectedPid != 0 && _connectedRemotePid != expectedPid)
                    {
                        _commandQueue.ClearAndAdvanceGeneration();
                        Volatile.Write(
                            ref _state,
                            new BridgeClientState(
                                true,
                                State.LastStatus,
                                State.LastLatencyMs,
                                $"Bridge PID ({_connectedRemotePid}) != target PID ({expectedPid}); write blocked",
                                DateTimeOffset.UtcNow,
                                _connectedRemotePid));
                        return null;
                    }

                    var response = await ExchangeLineAsync(stream, command, opCts.Token).ConfigureAwait(false);
                    sw.Stop();

                    var status = string.IsNullOrWhiteSpace(response) ? "OK" : response.Trim();
                    if (string.Equals(command.Trim(), "STATUS", StringComparison.OrdinalIgnoreCase))
                    {
                        var parsedPid = ParsePidFromStatus(status);
                        if (parsedPid != 0)
                            _connectedRemotePid = parsedPid;
                    }

                    Volatile.Write(
                        ref _state,
                        new BridgeClientState(true, status, sw.Elapsed.TotalMilliseconds, "", DateTimeOffset.UtcNow, _connectedRemotePid));
                    return status;
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    return null;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    CloseSocket();
                    if (attempt == maxAttempts - 1)
                        _commandQueue.ClearAndAdvanceGeneration();
                }
            }

            _commandQueue.ClearAndAdvanceGeneration();
            var errMsg = lastEx?.Message ?? "Bridge unreachable";
            Volatile.Write(
                ref _state,
                new BridgeClientState(false, "Offline", 0.0, errMsg, DateTimeOffset.UtcNow, 0));
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _ioLock.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private static async Task<string> ExchangeLineAsync(NetworkStream stream, string command, CancellationToken ct)
    {
        var payload = Encoding.ASCII.GetBytes(command + "\n");
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        return await ReadLineAsync(stream, ct).ConfigureAwait(false);
    }

    private async Task ProbeLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SendCommandInternalAsync(
                    "STATUS",
                    allowRetry: false,
                    Environment.TickCount64 + (long)IoTimeout.TotalMilliseconds + 200,
                    expectedQueueGeneration: null).ConfigureAwait(false);
                var delay = State.IsConnected ? ProbeIntervalConnected : ProbeIntervalDisconnected;
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try
                {
                    await Task.Delay(ProbeIntervalDisconnected, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken ct)
    {
        if (_client is { Connected: true } && _stream is not null)
            return;

        CloseSocket();
        var client = new TcpClient
        {
            NoDelay = true,
            SendTimeout = (int)IoTimeout.TotalMilliseconds,
            ReceiveTimeout = (int)IoTimeout.TotalMilliseconds,
        };

        try
        {
            await client.ConnectAsync(IPAddress.Loopback, _port, ct).ConfigureAwait(false);
            _client = client;
            _stream = client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<string> ReadLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[1];
        var bytes = new List<byte>(128);
        while (bytes.Count < 4096)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (read == 0)
            {
                if (bytes.Count == 0)
                    throw new IOException("Bridge closed connection.");
                break;
            }

            var b = buffer[0];
            if (b == (byte)'\n')
                break;
            if (b != (byte)'\r')
                bytes.Add(b);
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private void CloseSocket()
    {
        Volatile.Write(ref _connectedRemotePid, 0u);
        var stream = Interlocked.Exchange(ref _stream, null);
        try
        {
            stream?.Dispose();
        }
        catch
        {
        }

        var client = Interlocked.Exchange(ref _client, null);
        try
        {
            client?.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _commandQueue.ClearAndAdvanceGeneration();
        _cts.Cancel();
        CloseSocket();
        try
        {
            Task.WhenAll(_probeTask, _consumerTask).Wait(TimeSpan.FromMilliseconds(400));
        }
        catch
        {
        }
        _cts.Dispose();
        _queueSignal.Dispose();
        _ioLock.Dispose();
    }
}
