using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;

namespace Endfield.Server.Network;

public sealed class GameTcpServer : BackgroundService
{
    private readonly ServerOptions _options;
    private readonly AssetManager _assets;
    private readonly IPlayerStore _store;
    private readonly LoginSyncService _loginSync;
    private readonly PacketDispatcher _dispatcher;
    private readonly SessionRegistry _registry;
    private readonly ILogger<GameTcpServer> _logger;
    private readonly ConcurrentDictionary<Guid, Task> _sessions = new();

    private TcpListener? _listener;
    public int ListeningPort { get; private set; }

    public GameTcpServer(
        ServerOptions options,
        AssetManager assets,
        IPlayerStore store,
        LoginSyncService loginSync,
        PacketDispatcher dispatcher,
        SessionRegistry registry,
        ILogger<GameTcpServer> logger)
    {
        _options = options;
        _assets = assets;
        _store = store;
        _loginSync = loginSync;
        _dispatcher = dispatcher;
        _registry = registry;
        _logger = logger;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await _assets.LoadAllAsync(_options.EnableHotReload, cancellationToken);

        var (ip, port) = _options.ParseGameEndpoint();
        _listener = new TcpListener(ip, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _listener.Start();
        ListeningPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

        _logger.LogInformation("Game TCP server listening on {Ip}:{Port}.", ip, ListeningPort);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_listener is null)
            return;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException ex) when (stoppingToken.IsCancellationRequested || ex.SocketErrorCode == SocketError.OperationAborted)
                {
                    break;
                }

                var sessionId = Guid.NewGuid();
                var task = Task.Run(async () =>
                {
                    await using var session = new GameSession(
                        client,
                        _options,
                        _assets,
                        _store,
                        _loginSync,
                        _dispatcher,
                        _registry,
                        _logger);
                    await session.RunAsync(stoppingToken);
                }, CancellationToken.None);

                _sessions[sessionId] = task;
                _ = task.ContinueWith(_ => _sessions.TryRemove(sessionId, out var _), TaskScheduler.Default);
            }
        }
        finally
        {
            _listener.Stop();
            if (!_sessions.IsEmpty)
            {
                await Task.WhenAny(Task.WhenAll(_sessions.Values), Task.Delay(TimeSpan.FromSeconds(3)));
            }
            _logger.LogInformation("Game TCP server stopped.");
        }
    }
}
