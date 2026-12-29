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
    DateTimeOffset LastUpdatedUtc);

public sealed class BridgeTcpClient : IDisposable
{
    private static readonly TimeSpan IoTimeout = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ProbeIntervalDisconnected = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan ProbeIntervalConnected = TimeSpan.FromMilliseconds(2000);

    private readonly int _port;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _probeTask;

    private TcpClient? _client;
    private NetworkStream? _stream;
    private BridgeClientState _state = new(false, "Disconnected", 0.0, "", DateTimeOffset.MinValue);
    private bool _disposed;

    public BridgeTcpClient(int port = 10081)
    {
        _port = Math.Clamp(port, 1, 65535);
        _probeTask = Task.Run(() => ProbeLoopAsync(_cts.Token));
    }

    public int Port => _port;

    public BridgeClientState State => Volatile.Read(ref _state);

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
        if (_disposed || _cts.IsCancellationRequested)
            return;

        _ = Task.Run(() => SendCommandAsync(command, allowRetry));
    }

    public async Task<string?> SendCommandAsync(string command, bool allowRetry = true)
    {
        if (_disposed || _cts.IsCancellationRequested)
            return null;

        var acquired = false;
        try
        {
            await _ioLock.WaitAsync(_cts.Token).ConfigureAwait(false);
            acquired = true;

            var maxAttempts = allowRetry ? 2 : 1;
            Exception? lastEx = null;

            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                    opCts.CancelAfter(IoTimeout);

                    await EnsureConnectedAsync(opCts.Token).ConfigureAwait(false);
                    var stream = _stream!;

                    var payload = Encoding.ASCII.GetBytes(command + "\n");
                    await stream.WriteAsync(payload, opCts.Token).ConfigureAwait(false);
                    await stream.FlushAsync(opCts.Token).ConfigureAwait(false);

                    var response = await ReadLineAsync(stream, opCts.Token).ConfigureAwait(false);
                    sw.Stop();

                    var status = string.IsNullOrWhiteSpace(response) ? "OK" : response.Trim();
                    Volatile.Write(
                        ref _state,
                        new BridgeClientState(true, status, sw.Elapsed.TotalMilliseconds, "", DateTimeOffset.UtcNow));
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
                }
            }

            var errMsg = lastEx?.Message ?? "Bridge unreachable";
            Volatile.Write(
                ref _state,
                new BridgeClientState(false, "Offline", 0.0, errMsg, DateTimeOffset.UtcNow));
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

    private async Task ProbeLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SendCommandAsync("PING", allowRetry: false).ConfigureAwait(false);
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
        try
        {
            _stream?.Dispose();
        }
        catch
        {
        }
        _stream = null;

        try
        {
            _client?.Dispose();
        }
        catch
        {
        }
        _client = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts.Cancel();
        CloseSocket();
        try
        {
            _probeTask.Wait(TimeSpan.FromMilliseconds(300));
        }
        catch
        {
        }
        _cts.Dispose();
        _ioLock.Dispose();
    }
}
