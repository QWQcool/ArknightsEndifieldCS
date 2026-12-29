using System.IO;
using System.Text;

namespace Endfield.Launcher.Core;

public static class LaunchArgsBuilder
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static GameLaunchPlan BuildGameArgs(LauncherConfig config, bool efmiDetected)
    {
        ArgumentNullException.ThrowIfNull(config);
        var renderer = LauncherConfig.NormalizeRenderer(config.Renderer);

        if (renderer == "d3d11")
        {
            return new GameLaunchPlan
            {
                EffectiveRenderer = "d3d11",
                Args = ["-force-d3d11"],
                Reason = "Explicit DX11 renderer selected.",
            };
        }

        if (config.EnableEfmiMods)
        {
            return new GameLaunchPlan
            {
                EffectiveRenderer = "d3d11",
                Args = ["-force-d3d11"],
                Reason = "EFMI skin mod compatibility enabled.",
            };
        }

        if (renderer == "auto" && efmiDetected)
        {
            return new GameLaunchPlan
            {
                EffectiveRenderer = "d3d11",
                Args = ["-force-d3d11"],
                Reason = "Auto-enabled DX11 because EFMI/3DMigoto was detected.",
            };
        }

        if (renderer == "vulkan")
        {
            return new GameLaunchPlan
            {
                EffectiveRenderer = "vulkan",
                Args = ["-force-vulkan"],
                Reason = "Explicit Vulkan renderer selected.",
            };
        }

        return new GameLaunchPlan
        {
            EffectiveRenderer = "default",
            Args = Array.Empty<string>(),
            Reason = "Using game default renderer.",
        };
    }

    public static IReadOnlyList<string> BuildServerArgs(
        LauncherConfig config,
        string serverDllPath,
        string assetsDir,
        string storeDir)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(serverDllPath))
            throw new ArgumentException("Server DLL path is required.", nameof(serverDllPath));

        var confAddr = string.IsNullOrWhiteSpace(config.ConfAddr) ? "127.0.0.1:10001" : config.ConfAddr.Trim();
        var gameAddr = string.IsNullOrWhiteSpace(config.GameAddr) ? "127.0.0.1:30000" : config.GameAddr.Trim();
        var adminAddr = string.IsNullOrWhiteSpace(config.AdminAddr) ? "127.0.0.1:10080" : config.AdminAddr.Trim();

        var args = new List<string>
        {
            serverDllPath,
            "--conf-addr", confAddr,
            "--game-addr", gameAddr,
            "--assets-dir", assetsDir,
            "--store-dir", storeDir,
        };

        if (!string.IsNullOrWhiteSpace(config.PublicHost))
        {
            args.Add("--public-host");
            args.Add(config.PublicHost.Trim());
        }

        if (config.NoAdmin)
        {
            args.Add("--no-admin");
        }
        else
        {
            args.Add("--admin-addr");
            args.Add(adminAddr);
        }

        return args;
    }

    public static IReadOnlyList<string> BuildOverlayArgs(LauncherConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var adminUrl = BuildAdminHttpUrl(config.AdminAddr);
        return ["--admin-url", adminUrl];
    }

    public static string BuildAdminHttpUrl(string? adminAddr)
    {
        var ep = ParseHostPort(string.IsNullOrWhiteSpace(adminAddr) ? "127.0.0.1:10080" : adminAddr);
        return $"http://{ConvertToProbeHost(ep.Host)}:{ep.Port}";
    }

    public static (string Host, int Port) ParseHostPort(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new ArgumentException("Endpoint cannot be empty.", nameof(endpoint));

        var trimmed = endpoint.Trim();
        var idx = trimmed.LastIndexOf(':');
        if (idx <= 0 || idx >= trimmed.Length - 1)
            throw new ArgumentException($"Invalid host:port endpoint '{endpoint}'.", nameof(endpoint));

        var host = trimmed[..idx].Trim('[', ']');
        var portStr = trimmed[(idx + 1)..];
        if (!int.TryParse(portStr, out var port) || port < 1 || port > 65535)
            throw new ArgumentException($"Invalid port in endpoint '{endpoint}'.", nameof(endpoint));

        return (host, port);
    }

    public static string ConvertToProbeHost(string host)
    {
        var trimmed = (host ?? "").Trim().Trim('[', ']');
        return trimmed switch
        {
            "" or "0.0.0.0" or "::" or "*" => "127.0.0.1",
            _ => trimmed,
        };
    }

    public static string ReadLrcServerUrl(string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return "";

        var filePath = Path.Combine(gameDir, "lrc_server.txt");
        if (!File.Exists(filePath))
            return "";

        try
        {
            foreach (var rawLine in File.ReadLines(filePath, Encoding.UTF8))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                    continue;
                return line;
            }
        }
        catch
        {
            // Ignore read failure
        }

        return "";
    }

    public static void SyncLrcServerFile(string gameDir, string? customServerUrl, bool removeWhenEmpty = false)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            throw new DirectoryNotFoundException($"Game directory does not exist: {gameDir}");

        var filePath = Path.Combine(gameDir, "lrc_server.txt");
        var trimmed = (customServerUrl ?? "").Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            if (removeWhenEmpty && File.Exists(filePath))
                File.Delete(filePath);
            return;
        }

        var hasHttpScheme = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!hasHttpScheme || trimmed.Any(char.IsWhiteSpace))
            throw new ArgumentException($"Invalid lrc_server.txt URL '{trimmed}'. Expected http:// or https:// without whitespace.");

        var tmpPath = Path.Combine(gameDir, $"lrc_server.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmpPath, trimmed + "\n", Utf8NoBom);
            File.Move(tmpPath, filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }
    }
}
