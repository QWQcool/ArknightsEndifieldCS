using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Endfield.Launcher.Bootstrap;

internal static class Program
{
    private const string LauncherProjectRelPath = @"ef-server\src\Endfield.Launcher\Endfield.Launcher.csproj";
    private const string LauncherDirRelPath = @"ef-server\src\Endfield.Launcher";
    private const string LauncherExeRelPath = @"ef-server\src\Endfield.Launcher\bin\Release\net9.0-windows\Endfield.Launcher.exe";

    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;
    private const int AttachParentProcess = -1;
    private const int ErrorCancelled = 1223;

    private static readonly HashSet<string> TrackedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs",
        ".xaml",
        ".csproj",
        ".manifest",
        ".ico",
        ".html",
        ".css",
        ".js",
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        var checkOnly = args.Any(static a =>
            string.Equals(a, "--check", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));

        if (checkOnly && !Console.IsOutputRedirected)
            AttachConsole(AttachParentProcess);

        var workspaceRoot = DiscoverWorkspaceRoot();
        if (workspaceRoot is null)
        {
            const string msg =
                "未能定位 ArknightsEndifieldCS 仓库根目录（未找到 ef-server\\src\\Endfield.Launcher\\Endfield.Launcher.csproj）。\n\n" +
                "请确保 ArknightsEndfieldCS.exe 位于仓库根目录中运行。";
            if (checkOnly)
            {
                Console.Error.WriteLine($"[ArknightsEndfieldCS] ERROR: {msg}");
                return 2;
            }

            ShowError(msg);
            return 1;
        }

        var projPath = Path.Combine(workspaceRoot, LauncherProjectRelPath);
        var srcDir = Path.Combine(workspaceRoot, LauncherDirRelPath);
        var launcherExe = Path.Combine(workspaceRoot, LauncherExeRelPath);
        var outDir = Path.GetDirectoryName(launcherExe)!;

        var (isFresh, reason) = CheckLauncherFreshness(srcDir, launcherExe);
        if (checkOnly)
        {
            Console.WriteLine($"WorkspaceRoot: {workspaceRoot}");
            Console.WriteLine($"LauncherExe:   {launcherExe}");
            Console.WriteLine($"Status:        {(isFresh ? "FRESH" : "NEEDS_BUILD")} ({reason})");
            return isFresh ? 0 : 3;
        }

        if (!isFresh)
        {
            var (ok, buildError) = BuildLauncherRelease(workspaceRoot, projPath);
            if (!ok || !File.Exists(launcherExe))
            {
                ShowError(buildError ?? "构建 Endfield.Launcher 失败，未生成 Release 可执行文件。");
                return 1;
            }
        }

        return LaunchDesktopApp(launcherExe, outDir, args);
    }

    private static string? DiscoverWorkspaceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, LauncherProjectRelPath)))
                return dir.FullName;
            dir = dir.Parent;
        }

        return null;
    }

    private static (bool IsFresh, string Reason) CheckLauncherFreshness(string srcDir, string launcherExe)
    {
        if (!File.Exists(launcherExe))
            return (false, "Endfield.Launcher.exe not found");

        var exeUtc = File.GetLastWriteTimeUtc(launcherExe);
        string? newerFile = null;
        DateTime newestUtc = DateTime.MinValue;

        var pending = new Stack<string>();
        pending.Push(srcDir);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                var name = Path.GetFileName(sub);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    continue;
                pending.Push(sub);
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                if (!TrackedExtensions.Contains(Path.GetExtension(file)))
                    continue;

                var utc = File.GetLastWriteTimeUtc(file);
                if (utc > exeUtc && utc > newestUtc)
                {
                    newestUtc = utc;
                    newerFile = Path.GetRelativePath(srcDir, file);
                }
            }
        }

        return newerFile is null
            ? (true, $"up-to-date ({exeUtc:yyyy-MM-dd HH:mm:ss}Z)")
            : (false, $"source newer: {newerFile}");
    }

    private static (bool Ok, string? ErrorMessage) BuildLauncherRelease(string workspaceRoot, string projPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"build \"{projPath}\" -c Release --nologo -v minimal",
            WorkingDirectory = workspaceRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, "无法启动 dotnet 构建进程，请确认已安装 .NET 9 SDK。");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            proc.WaitForExit();

            var stdout = stdoutTask.GetAwaiter().GetResult().Trim();
            var stderr = stderrTask.GetAwaiter().GetResult().Trim();

            if (proc.ExitCode == 0)
                return (true, null);

            var details = string.IsNullOrEmpty(stderr) ? stdout : $"{stderr}\n{stdout}".Trim();
            if (details.Length > 700)
                details = details[..700] + "...";

            return (false,
                "首次启动或源码变更后自动构建 Endfield.Launcher（Release）失败。\n\n" +
                "请确认已安装 .NET 9 SDK（可执行：winget install Microsoft.DotNet.SDK.9），或尝试运行 start-launcher.bat 查看完整日志。\n\n" +
                $"构建输出（Exit {proc.ExitCode}）：\n{details}");
        }
        catch (Win32Exception ex)
        {
            return (false,
                "未找到 dotnet 命令，无法自动编译 Endfield.Launcher。\n\n" +
                "请先安装 .NET 9 SDK：\nwinget install Microsoft.DotNet.SDK.9\n\n" +
                $"系统信息：{ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, $"构建 Endfield.Launcher 时发生异常：\n{ex.Message}");
        }
    }

    private static int LaunchDesktopApp(string launcherExe, string outDir, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = launcherExe,
                WorkingDirectory = outDir,
                UseShellExecute = true,
                Arguments = FormatArguments(args),
            };
            Process.Start(psi);
            return 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            // User declined the UAC elevation prompt on Endfield.Launcher.exe.
            return 0;
        }
        catch (Exception ex)
        {
            ShowError($"无法启动 Endfield.Launcher.exe：\n{ex.Message}");
            return 1;
        }
    }

    private static string FormatArguments(string[] args)
    {
        if (args.Length == 0)
            return string.Empty;

        var sb = new StringBuilder();
        for (var i = 0; i < args.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            var arg = args[i];
            if (arg.Length == 0 || arg.Any(static c => char.IsWhiteSpace(c) || c == '"'))
            {
                sb.Append('"');
                var backslashes = 0;
                foreach (var c in arg)
                {
                    if (c == '\\')
                    {
                        backslashes++;
                    }
                    else if (c == '"')
                    {
                        sb.Append('\\', backslashes * 2 + 1).Append('"');
                        backslashes = 0;
                    }
                    else
                    {
                        if (backslashes > 0)
                        {
                            sb.Append('\\', backslashes);
                            backslashes = 0;
                        }
                        sb.Append(c);
                    }
                }
                if (backslashes > 0)
                    sb.Append('\\', backslashes * 2);
                sb.Append('"');
            }
            else
            {
                sb.Append(arg);
            }
        }
        return sb.ToString();
    }

    private static void ShowError(string message)
        => MessageBoxW(nint.Zero, message, "ArknightsEndfieldCS 启动器错误", MbOk | MbIconError);
}
