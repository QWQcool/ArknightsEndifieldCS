using System.Net.Sockets;
using Endfield.Proto;
using Endfield.Server.Network;
using Google.Protobuf;

namespace Endfield.Tests;

public sealed class HeadlessClient : IAsyncDisposable
{
    private readonly TcpClient _client = new();
    private NetworkStream? _stream;
    private ulong _upSeqId;
    private ulong _expectedDownSeqId;

    public List<(CSHead Head, IMessage Message)> ReceivedLog { get; } = [];
    public ulong LastSentUpSeqId => _upSeqId;
    public ulong LastReceivedDownSeqId => _expectedDownSeqId == 0 ? 0 : _expectedDownSeqId - 1;

    public void SetExpectedDownSeqId(ulong nextDownSeqId) => _expectedDownSeqId = nextDownSeqId;

    public async Task ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        await _client.ConnectAsync(host, port, ct);
        _client.NoDelay = true;
        _stream = _client.GetStream();
    }

    public async Task SendAsync<T>(T message, CancellationToken ct = default) where T : IMessage<T>
    {
        var msgId = MessageRegistry.GetCsMessageId<T>();
        _upSeqId++;
        var bytes = PacketFrameCodec.Encode(msgId, _upSeqId, downSeqId: 0, message);
        await _stream!.WriteAsync(bytes, ct);
        await _stream.FlushAsync(ct);
    }

    public async Task SendMergedAsync(params IMessage[] subMessages)
    {
        using var ms = new MemoryStream();
        foreach (var sub in subMessages)
        {
            _upSeqId++;
            var subId = MessageRegistry.GetCsMessageId(sub);
            var subBytes = PacketFrameCodec.Encode(subId, _upSeqId, downSeqId: 0, sub);
            ms.Write(subBytes);
        }

        var merge = new CS_MERGE_MSG { Msg = ByteString.CopyFrom(ms.ToArray()) };
        await SendAsync(merge);
    }

    public async Task SendRawAsync(byte[] rawBytes, CancellationToken ct = default)
    {
        await _stream!.WriteAsync(rawBytes, ct);
        await _stream.FlushAsync(ct);
    }

    public async Task<(CSHead Head, IMessage Message)?> ReadNextRawAsync(TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        var (frame, err) = await PacketFrameCodec.ReadAsync(_stream!, validateCsMessageId: false, cts.Token);
        if (err == FrameReadError.EndOfStream)
            return null;
        if (err != FrameReadError.None)
            throw new InvalidOperationException($"Client failed reading SC frame: {err}");

        if (!MessageRegistry.TryGetScEntry(frame.Head.Msgid, out var entry))
            throw new InvalidOperationException($"Unknown SC msgid {frame.Head.Msgid}.");

        var msg = entry.Parser.ParseFrom(frame.Body);
        ReceivedLog.Add((frame.Head, msg));
        return (frame.Head, msg);
    }

    public async Task<(CSHead Head, IMessage Message)?> ReadNextAsync(TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        var (frame, err) = await PacketFrameCodec.ReadAsync(_stream!, validateCsMessageId: false, cts.Token);
        if (err == FrameReadError.EndOfStream)
            return null;
        if (err != FrameReadError.None)
            throw new InvalidOperationException($"Client failed reading SC frame: {err}");

        if (frame.Head.DownSeqid != _expectedDownSeqId)
            throw new InvalidOperationException(
                $"SC down_seqid mismatch: expected {_expectedDownSeqId}, got {frame.Head.DownSeqid} (msgid={frame.Head.Msgid}).");
        _expectedDownSeqId++;

        if (!MessageRegistry.TryGetScEntry(frame.Head.Msgid, out var entry))
            throw new InvalidOperationException($"Unknown SC msgid {frame.Head.Msgid}.");

        var msg = entry.Parser.ParseFrom(frame.Body);
        ReceivedLog.Add((frame.Head, msg));
        return (frame.Head, msg);
    }

    public async Task<T> ExpectAsync<T>(TimeSpan? timeout = null) where T : class, IMessage<T>
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            var item = await ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(T).Name}.");
            if (item.Value.Message is T typed)
                return typed;
        }
        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
    }

    public async Task<List<IMessage>> LoginAndCollectInitialSyncAsync(string uid, string clientVersion = "1.7.2")
    {
        await SendAsync(new CS_LOGIN
        {
            Uid = uid,
            ClientVersion = clientVersion
        });

        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var item = await ReadNextAsync(deadline - DateTime.UtcNow);
            if (item is null)
                throw new InvalidOperationException("Disconnected during login sync.");
            collected.Add(item.Value.Message);
            if (item.Value.Message is SC_ENTER_SCENE_NOTIFY)
                return collected;
        }

        throw new TimeoutException("Timed out waiting for SC_ENTER_SCENE_NOTIFY.");
    }

    public ValueTask DisposeAsync()
    {
        _stream?.Dispose();
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}

public static class TestPaths
{
    public static string FindEfServerRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ArknightsEndfield.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate ef-server root (ArknightsEndfield.sln).");
    }

    public static string AssetsDir => Path.Combine(FindEfServerRoot(), "assets");

    public static string CreateTempDir(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"ef_server_test_{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    public static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var sub in Directory.EnumerateDirectories(sourceDir))
        {
            CopyDirectory(sub, Path.Combine(targetDir, Path.GetFileName(sub)));
        }
    }

    public static int ReserveFreePort()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }
}
