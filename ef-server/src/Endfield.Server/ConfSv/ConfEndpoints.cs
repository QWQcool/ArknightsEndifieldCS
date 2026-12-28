using System.Net;
using System.Text;
using System.Text.Json;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Options;

namespace Endfield.Server.ConfSv;

public static class ConfEndpoints
{
    private static readonly string[] SupportedMethods = ["GET", "POST"];

    public static void MapConfEndpoints(this WebApplication app, ServerOptions options)
    {
        var (gameIp, gamePort) = options.ParseGameEndpoint();

        app.MapMethods("/api/game/get_latest", SupportedMethods, (AssetManager assets) =>
        {
            var cfg = assets.ClientVersion;
            var clientVersion = options.ResolveClientVersion(cfg);
            var payload = new
            {
                action = 0,
                version = clientVersion,
                request_version = clientVersion,
                pkg = new
                {
                    packs = Array.Empty<object>(),
                    total_size = 0UL,
                    file_path = cfg.UpdateFilePath,
                    url = "",
                    md5 = "",
                    package_size = "0",
                    file_id = "0",
                    sub_channel = cfg.SubChannel,
                    game_files_md5 = cfg.GameFilesMd5
                },
                patch = (object?)null,
                state = 0U,
                launcher_action = 0U
            };
            return Results.Json(payload);
        });

        app.MapMethods("/api/game/get_latest_resources", SupportedMethods, (AssetManager assets) =>
        {
            var cfg = assets.ClientVersion;
            var resourceKeys = (cfg.ResourceKeys ?? [])
                .Select(rk => new { key = rk.Key, value = rk.Value })
                .ToArray();
            var payload = new
            {
                resources = new[]
                {
                    new
                    {
                        name = "main",
                        version = cfg.MainResVersion,
                        path = cfg.MainResPath
                    },
                    new
                    {
                        name = "initial",
                        version = cfg.InitialResVersion,
                        path = cfg.InitialResPath
                    }
                },
                configs = cfg.Configs,
                res_version = cfg.EffectiveResVersion,
                patch_index_path = cfg.PatchIndexPath,
                domain = cfg.Domain,
                resource_keys = resourceKeys
            };
            return Results.Json(payload);
        });

        app.MapMethods("/get_server_list", SupportedMethods, (HttpContext http, GameTcpServer tcpServer) =>
        {
            var effectivePort = tcpServer.ListeningPort > 0 ? tcpServer.ListeningPort : gamePort;
            var advertisedHost = ResolveAdvertisedHost(options, gameIp, http);
            var payload = new
            {
                servers = new[]
                {
                    new
                    {
                        name = options.ServerName,
                        addr = advertisedHost,
                        port = effectivePort
                    }
                }
            };
            return Results.Json(payload);
        });

        app.MapMethods("/api/remote_config/v2/canary", SupportedMethods, (HttpRequest req, AssetManager assets) =>
        {
            var appId = req.Query["appId"].ToString();
            var configName = req.Query["configName"].ToString();
            var cfg = assets.ClientVersion;

            if (!CanaryCrypto.TryGetKeyForAppId(appId, cfg.CanaryKeys, out var key))
                return Results.BadRequest();

            string? jsonContent = configName switch
            {
                "game_config" => JsonSerializer.Serialize(new
                {
                    enableHotUpdate = true,
                    mockLogin = true
                }),
                "network_config" => JsonSerializer.Serialize(new
                {
                    u8root = "",
                    netlogurl = "",
                    launcherurl = cfg.LauncherUrl
                }),
                _ => null
            };

            if (jsonContent is null)
                return Results.BadRequest();

            var base64 = CanaryCrypto.EncryptToBase64(jsonContent, key);
            return Results.Text(base64, "text/plain", Encoding.UTF8);
        });

        app.MapGet("/health", (AssetManager assets) =>
        {
            var cfg = assets.ClientVersion;
            return Results.Json(new
            {
                status = "ok",
                server = options.ServerName,
                version = options.ResolveClientVersion(cfg),
                resVersion = cfg.EffectiveResVersion,
                region = cfg.Region,
                conf = options.ConfAddr,
                game = options.GameAddr
            });
        });
    }

    private static string ResolveAdvertisedHost(ServerOptions options, IPAddress gameIp, HttpContext http)
    {
        if (!string.IsNullOrWhiteSpace(options.PublicHost))
            return options.PublicHost.Trim();

        if (!gameIp.Equals(IPAddress.Any) && !gameIp.Equals(IPAddress.IPv6Any))
            return gameIp.ToString();

        var reqHost = http.Request.Host.Host;
        if (!string.IsNullOrWhiteSpace(reqHost) && reqHost is not ("0.0.0.0" or "::" or "[::]"))
            return reqHost;

        return "127.0.0.1";
    }
}
