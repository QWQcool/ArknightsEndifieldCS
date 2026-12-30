using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Endfield.Launcher.Core;

public static class LaunchArgsBuilder
{
    public const int Win32ErrorElevationRequired = 740;
    public const int Win32ErrorCancelled = 1223;
    public const string GameUacCancelledMessage = "已取消管理员授权，未启动游戏";
    public const string OverlayUacCancelledMessage = "已取消管理员授权，未启动悬浮窗";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly int[] TransientRetryDelaysMs = [40, 80, 150, 250, 400];

    /// <summary>
    /// Ports blocked by Chromium/Edge/Firefox under the WHATWG Fetch Standard bad-port list
    /// (ERR_UNSAFE_PORT), notably 10080 (Amanda / NAT Slipstreaming).
    /// </summary>
    private static readonly HashSet<int> BrowserUnsafePorts =
    [
        1, 7, 9, 11, 13, 15, 17, 19, 20, 21, 22, 23, 25, 37, 42, 43, 53, 69, 77, 79,
        87, 95, 101, 102, 103, 104, 109, 110, 111, 113, 115, 117, 119, 123, 135, 137,
        139, 143, 161, 179, 389, 427, 465, 512, 513, 514, 515, 526, 530, 531, 532, 540,
        548, 554, 556, 563, 587, 601, 636, 989, 990, 993, 995, 1719, 1720, 1723, 2049,
        3659, 4045, 4190, 5060, 5061, 6000, 6566, 6665, 6666, 6667, 6668, 6669, 6697,
        10080,
    ];

    public static bool IsBrowserUnsafePort(int port) => BrowserUnsafePorts.Contains(port);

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
        var adminAddr = string.IsNullOrWhiteSpace(config.AdminAddr) ? "127.0.0.1:10088" : config.AdminAddr.Trim();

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

    /// <summary>
    /// Builds a UAC-safe ProcessStartInfo for Endfield.exe using UseShellExecute = true
    /// so executables with requireAdministrator manifest or compatibility flags trigger
    /// Windows UAC cleanly instead of failing with Win32 Error 740.
    /// </summary>
    public static ProcessStartInfo BuildGameStartInfo(
        string exePath,
        IReadOnlyList<string> args,
        bool runAsAdmin = false)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            throw new ArgumentException("Endfield.exe path is required.", nameof(exePath));

        var fullExePath = Path.GetFullPath(exePath.Trim());
        var gameDir = Path.GetDirectoryName(fullExePath)
            ?? throw new InvalidOperationException("Cannot determine game directory from exePath.");

        var psi = new ProcessStartInfo
        {
            FileName = fullExePath,
            WorkingDirectory = gameDir,
            Arguments = FormatWindowsCommandLine(args),
            UseShellExecute = true,
        };
        if (runAsAdmin)
            psi.Verb = "runas";

        return psi;
    }

    /// <summary>
    /// Builds a UAC-safe ProcessStartInfo for Endfield.Overlay.exe using UseShellExecute = true.
    /// </summary>
    public static ProcessStartInfo BuildOverlayStartInfo(
        string overlayExePath,
        IReadOnlyList<string> args,
        bool runAsAdmin = false)
    {
        if (string.IsNullOrWhiteSpace(overlayExePath))
            throw new ArgumentException("Endfield.Overlay.exe path is required.", nameof(overlayExePath));

        var fullExePath = Path.GetFullPath(overlayExePath.Trim());
        var workDir = Path.GetDirectoryName(fullExePath)
            ?? throw new InvalidOperationException("Cannot determine directory from overlayExePath.");

        var psi = new ProcessStartInfo
        {
            FileName = fullExePath,
            WorkingDirectory = workDir,
            Arguments = FormatWindowsCommandLine(args),
            UseShellExecute = true,
        };
        if (runAsAdmin)
            psi.Verb = "runas";

        return psi;
    }

    public static string FormatWindowsCommandLine(IReadOnlyList<string>? args)
    {
        if (args is null || args.Count == 0)
            return "";

        var sb = new StringBuilder();
        for (var i = 0; i < args.Count; i++)
        {
            if (i > 0)
                sb.Append(' ');
            AppendQuotedWindowsArg(sb, args[i] ?? "");
        }
        return sb.ToString();
    }

    private static void AppendQuotedWindowsArg(StringBuilder sb, string arg)
    {
        if (arg.Length > 0 && !arg.Any(static c => char.IsWhiteSpace(c) || c == '"'))
        {
            sb.Append(arg);
            return;
        }

        sb.Append('"');
        var backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(ch);
            }
        }
        if (backslashes > 0)
            sb.Append('\\', backslashes * 2);
        sb.Append('"');
    }

    public static string BuildAdminHttpUrl(string? adminAddr)
    {
        var ep = ParseHostPort(string.IsNullOrWhiteSpace(adminAddr) ? "127.0.0.1:10088" : adminAddr);
        return $"http://{FormatUrlHost(ep.Host)}:{ep.Port}";
    }

    public static string FormatUrlHost(string host)
    {
        var probe = ConvertToProbeHost(host);
        return probe.Contains(':') ? $"[{probe}]" : probe;
    }

    public static (string Host, int Port) ParseHostPort(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new ArgumentException("Endpoint cannot be empty.", nameof(endpoint));

        var trimmed = endpoint.Trim();
        var idx = trimmed.LastIndexOf(':');
        if (idx <= 0 || idx >= trimmed.Length - 1)
            throw new ArgumentException($"Invalid host:port endpoint '{endpoint}'.", nameof(endpoint));

        if (trimmed.StartsWith('['))
        {
            var closeBracket = trimmed.IndexOf(']');
            if (closeBracket <= 1 || closeBracket + 1 != idx)
                throw new ArgumentException($"Invalid bracketed IPv6 endpoint '{endpoint}'.", nameof(endpoint));
        }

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
            "" or "0.0.0.0" or "*" => "127.0.0.1",
            "::" => "::1",
            _ => trimmed,
        };
    }

    public static bool IsLocalProbeHost(string? host)
    {
        var trimmed = (host ?? "").Trim().Trim('[', ']');
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed is "0.0.0.0" or "::" or "*" ||
            trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out var ip) &&
               (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any));
    }

    public static IPEndPoint[] GetActiveLocalTcpListeners()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        }
        catch
        {
            return [];
        }
    }

    public static bool IsLocalTcpPortListening(string? host, int port, IPEndPoint[]? activeListeners = null)
    {
        if (port is < 1 or > 65535)
            return false;

        var listeners = activeListeners ?? GetActiveLocalTcpListeners();
        if (listeners.Length == 0)
            return false;

        var trimmed = (host ?? "").Trim().Trim('[', ']');
        var isAnyWildcard = string.IsNullOrEmpty(trimmed) || trimmed == "*";
        var isIpv4Wildcard = trimmed == "0.0.0.0";
        var isIpv6Wildcard = trimmed == "::";
        var isLocalhostName = trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase);

        IPAddress? targetIp = null;
        if (!isAnyWildcard && !isIpv4Wildcard && !isIpv6Wildcard && !isLocalhostName &&
            IPAddress.TryParse(trimmed, out var parsedIp))
        {
            targetIp = parsedIp.IsIPv4MappedToIPv6 ? parsedIp.MapToIPv4() : parsedIp;
        }

        foreach (var ep in listeners)
        {
            if (ep.Port != port)
                continue;

            var epAddr = ep.Address.IsIPv4MappedToIPv6 ? ep.Address.MapToIPv4() : ep.Address;

            if (isAnyWildcard)
                return true;

            if (isIpv4Wildcard)
            {
                // 0.0.0.0 matches IPv4 listeners or dual-stack IPv6Any ([::])
                if (epAddr.AddressFamily == AddressFamily.InterNetwork || epAddr.Equals(IPAddress.IPv6Any))
                    return true;
                continue;
            }

            if (isIpv6Wildcard)
            {
                // :: matches IPv6 listeners ([::1] / [::] / local IPv6)
                if (epAddr.AddressFamily == AddressFamily.InterNetworkV6)
                    return true;
                continue;
            }

            if (isLocalhostName)
            {
                if ((epAddr.AddressFamily == AddressFamily.InterNetwork &&
                     (IPAddress.IsLoopback(epAddr) || epAddr.Equals(IPAddress.Any))) ||
                    (epAddr.AddressFamily == AddressFamily.InterNetworkV6 &&
                     (IPAddress.IsLoopback(epAddr) || epAddr.Equals(IPAddress.IPv6Any))))
                {
                    return true;
                }
                continue;
            }

            if (targetIp is not null)
            {
                if (targetIp.AddressFamily == AddressFamily.InterNetwork)
                {
                    if (epAddr.AddressFamily == AddressFamily.InterNetwork &&
                        (epAddr.Equals(targetIp) || epAddr.Equals(IPAddress.Any)))
                    {
                        return true;
                    }
                }
                else if (targetIp.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    if (epAddr.AddressFamily == AddressFamily.InterNetworkV6 &&
                        (epAddr.Equals(targetIp) || epAddr.Equals(IPAddress.IPv6Any)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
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
            var content = ExecuteIoWithRetry(() =>
            {
                using var fs = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return reader.ReadToEnd();
            });

            using var lineReader = new StringReader(content);
            while (lineReader.ReadLine() is { } rawLine)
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

    public static bool IsValidLrcServerUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        var trimmed = url.Trim();
        var hasHttpScheme = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        return hasHttpScheme &&
               !trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)) &&
               Uri.TryCreate(trimmed, UriKind.Absolute, out _);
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
            {
                ExecuteIoWithRetry(() =>
                {
                    if (File.Exists(filePath))
                        File.Delete(filePath);
                });
                if (File.Exists(filePath))
                    throw new IOException($"Failed to remove lrc_server.txt at '{filePath}'.");
            }
            return;
        }

        if (!IsValidLrcServerUrl(trimmed))
        {
            throw new ArgumentException($"Invalid lrc_server.txt URL '{trimmed}'. Expected http:// or https:// without whitespace.");
        }

        var tmpPath = Path.Combine(gameDir, $"lrc_server.{Guid.NewGuid():N}.tmp");
        try
        {
            ExecuteIoWithRetry(() => File.WriteAllText(tmpPath, trimmed + "\n", Utf8NoBom));
            ExecuteIoWithRetry(() => File.Move(tmpPath, filePath, overwrite: true));
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }
    }

    private static void ExecuteIoWithRetry(Action action)
    {
        ExecuteIoWithRetry<int>(() =>
        {
            action();
            return 0;
        });
    }

    private static T ExecuteIoWithRetry<T>(Func<T> func)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return func();
            }
            catch (Exception ex) when (IsTransientFileLockException(ex) && attempt < TransientRetryDelaysMs.Length)
            {
                Thread.Sleep(TransientRetryDelaysMs[attempt]);
            }
        }
    }

    private static bool IsTransientFileLockException(Exception ex) =>
        ex is IOException and not FileNotFoundException and not DirectoryNotFoundException
        || ex is UnauthorizedAccessException;
}
