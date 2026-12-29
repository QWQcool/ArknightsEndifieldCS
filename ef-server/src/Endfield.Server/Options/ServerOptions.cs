using System.Net;
using Endfield.Server.Assets;

namespace Endfield.Server.Options;

public sealed class ServerOptions
{
    public string ConfAddr { get; set; } = "127.0.0.1:10001";
    public string GameAddr { get; set; } = "127.0.0.1:30000";
    public string AdminAddr { get; set; } = "127.0.0.1:10088";
    public string? PublicHost { get; set; }
    public bool EnableAdminConsole { get; set; } = true;
    public string ClientVersion { get; set; } = "1.7.2";
    public bool ClientVersionExplicitlySet { get; set; }
    public string ServerName { get; set; } = "EndfieldCS";
    public string AssetsDir { get; set; } = "";
    public string StoreDir { get; set; } = "";
    public int FirstRequestTimeoutSeconds { get; set; } = 5;
    public int SubsequentRequestTimeoutSeconds { get; set; } = 30;
    public int SendTimeoutSeconds { get; set; } = 5;
    public bool EnableHotReload { get; set; } = true;

    public (IPAddress Address, int Port) ParseConfEndpoint() => ParseEndpoint(ConfAddr);
    public (IPAddress Address, int Port) ParseGameEndpoint() => ParseEndpoint(GameAddr);
    public (IPAddress Address, int Port) ParseAdminEndpoint() => ParseEndpoint(AdminAddr);

    public string ResolveClientVersion(ClientVersionConfig? cfg) =>
        ClientVersionExplicitlySet
            ? ClientVersion
            : !string.IsNullOrWhiteSpace(cfg?.ClientVersion)
                ? cfg.ClientVersion
                : ClientVersion;

    public string ResolveAssetsDir()
    {
        if (!string.IsNullOrWhiteSpace(AssetsDir))
            return Path.GetFullPath(AssetsDir);

        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "assets"),
            Path.Combine(AppContext.BaseDirectory, "assets"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets")),
        };

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(Path.Combine(candidate, "tables")) &&
                Directory.Exists(Path.Combine(candidate, "configs")))
            {
                return candidate;
            }
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "assets");
    }

    public string ResolveStoreDir()
    {
        if (!string.IsNullOrWhiteSpace(StoreDir))
            return Path.GetFullPath(StoreDir);

        return Path.Combine(Directory.GetCurrentDirectory(), "store");
    }

    public static ServerOptions ParseArgs(string[] args)
    {
        var opts = new ServerOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--no-hot-reload")
            {
                opts.EnableHotReload = false;
                continue;
            }
            if (arg == "--no-admin")
            {
                opts.EnableAdminConsole = false;
                continue;
            }
            if (i + 1 >= args.Length)
                continue;

            switch (arg)
            {
                case "--conf-addr":
                    opts.ConfAddr = args[++i];
                    break;
                case "--game-addr":
                    opts.GameAddr = args[++i];
                    break;
                case "--admin-addr":
                    opts.AdminAddr = args[++i];
                    break;
                case "--assets-dir":
                    opts.AssetsDir = args[++i];
                    break;
                case "--store-dir":
                    opts.StoreDir = args[++i];
                    break;
                case "--client-version":
                    opts.ClientVersion = args[++i];
                    opts.ClientVersionExplicitlySet = true;
                    break;
                case "--server-name":
                    opts.ServerName = args[++i];
                    break;
                case "--public-host":
                    opts.PublicHost = args[++i];
                    break;
            }
        }

        return opts;
    }

    public static (IPAddress Address, int Port) ParseEndpoint(string endpoint)
    {
        var idx = endpoint.LastIndexOf(':');
        if (idx <= 0 || idx == endpoint.Length - 1)
            throw new ArgumentException($"Invalid host:port endpoint '{endpoint}'.");

        var host = endpoint[..idx].Trim('[', ']');
        var port = int.Parse(endpoint[(idx + 1)..]);
        var address = host == "localhost" ? IPAddress.Loopback : IPAddress.Parse(host);
        return (address, port);
    }
}
