using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Endfield.Launcher.Core;

namespace Endfield.Launcher.Services;

public sealed class LauncherHostService : IAsyncDisposable
{
    private const int BridgeTcpPort = 10081;

    private readonly LauncherConfigStore _configStore;
    private readonly LauncherLogBuffer _logs = new(capacity: 600);
    private readonly Func<string?, string?, Task<string?>> _browseExeDialog;
    private readonly Func<string?, string?, Task<string?>> _browseFolderDialog;
    private readonly SemaphoreSlim _taskGate = new(1, 1);
    private readonly object _procLock = new();
    private readonly CancellationTokenSource _monitorCts = new();

    private Process? _serverProcess;
    private Process? _overlayProcess;
    private Task? _monitorTask;
    private volatile bool _busy;
    private volatile string? _busyTask;
    private volatile bool _disposed;

    public string WorkspaceRoot { get; }
    public event Action<BridgeEventMessage>? BridgeEvent;

    public LauncherHostService(
        string workspaceRoot,
        Func<string?, string?, Task<string?>> browseExeDialog,
        Func<string?, string?, Task<string?>> browseFolderDialog)
    {
        WorkspaceRoot = Path.GetFullPath(workspaceRoot);
        _configStore = new LauncherConfigStore(WorkspaceRoot);
        _browseExeDialog = browseExeDialog;
        _browseFolderDialog = browseFolderDialog;

        _logs.EntryAdded += entry => EmitEvent("log", entry);
        _logs.Append("launcher", "info", $"Endfield.Launcher ready (workspace: {WorkspaceRoot}).");
    }

    public static string DiscoverWorkspaceRoot()
    {
        var starts = new[]
        {
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory,
        };

        foreach (var start in starts)
        {
            var dir = new DirectoryInfo(Path.GetFullPath(start));
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ef-server", "ArknightsEndfield.sln")) ||
                    File.Exists(Path.Combine(dir.FullName, "scripts", "start-pc.ps1")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        return Path.GetFullPath(Directory.GetCurrentDirectory());
    }

    public void StartMonitoring()
    {
        if (_monitorTask is not null)
            return;

        _monitorTask = Task.Run(MonitorLoopAsync);
    }

    public async Task<object?> HandleActionAsync(string action, JsonElement payload)
    {
        return action switch
        {
            "getState" => await GetStateAsync(),
            "saveConfig" => await SaveConfigAsync(payload),
            "browseExe" => await BrowseExeAsync(payload),
            "browseEfmiDir" or "browseFolder" => await BrowseFolderAsync(payload),
            "cloneClient" => await CloneClientAsync(payload),
            "applyPatch" => await ApplyPatchAsync(payload),
            "restorePatch" => await RestorePatchAsync(payload),
            "rebuildAll" => await RebuildAllAsync(),
            "runPreflight" => await RunPreflightAsync(payload),
            "startAll" => await StartAllAsync(),
            "stopAll" => await StopAllAsync(),
            "startServerOnly" => await StartServerOnlyAsync(),
            "launchGameOnly" => await LaunchGameOnlyAsync(),
            "toggleOverlay" => await ToggleOverlayAsync(),
            "openWebGm" => OpenWebGm(),
            "openFolder" => OpenFolder(payload),
            "listMods" => ListModsInternal(),
            "toggleMod" => ToggleModInternal(payload),
            "clearLogs" => ClearLogsInternal(),
            _ => throw new InvalidOperationException($"Unknown launcher action: '{action}'."),
        };
    }

    public async Task ShutdownAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _monitorCts.Cancel();
            if (_monitorTask is not null)
                await Task.WhenAny(_monitorTask, Task.Delay(500));
        }
        catch
        {
            // Ignore shutdown monitor cancellation
        }

        await StopManagedOverlayAsync();
        await StopManagedServerAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await ShutdownAsync();
        _monitorCts.Dispose();
        _taskGate.Dispose();
    }

    private async Task<LauncherStatePayload> GetStateAsync()
    {
        var config = _configStore.Load();
        var processes = await CaptureProcessStatusAsync(config);
        var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        var workspace = CaptureWorkspaceBuild();

        return new LauncherStatePayload
        {
            Config = config,
            Processes = processes,
            Client = client,
            Workspace = workspace,
            RecentLogs = _logs.Snapshot(),
        };
    }

    private async Task<LauncherConfig> SaveConfigAsync(JsonElement payload)
    {
        var previous = _configStore.Load();
        var updated = _configStore.Update(payload);

        var efmiChanged = !string.Equals(previous.EfmiDir, updated.EfmiDir, StringComparison.OrdinalIgnoreCase) ||
                          !string.Equals(previous.ExePath, updated.ExePath, StringComparison.OrdinalIgnoreCase);

        if (!string.Equals(previous.RemoteConfUrl, updated.RemoteConfUrl, StringComparison.Ordinal))
        {
            var gameDir = TryGetGameDir(updated.ExePath);
            if (!string.IsNullOrEmpty(gameDir))
            {
                LaunchArgsBuilder.SyncLrcServerFile(gameDir, updated.RemoteConfUrl, removeWhenEmpty: true);
            }
        }

        await PushStatusAsync(updated);
        if (efmiChanged)
        {
            EmitEvent("mods", ListModsForConfig(updated));
        }

        return updated;
    }

    private async Task<object> BrowseExeAsync(JsonElement payload)
    {
        var config = _configStore.Load();
        var initialDir = GetOptionalString(payload, "initialDir");
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(config.ExePath);
        var title = GetOptionalString(payload, "title");

        var selected = await _browseExeDialog(initialDir, title);
        if (string.IsNullOrWhiteSpace(selected))
            return new { cancelled = true };

        return new { path = selected, cancelled = false };
    }

    private async Task<object> BrowseFolderAsync(JsonElement payload)
    {
        var config = _configStore.Load();
        var initialDir = GetOptionalString(payload, "initialDir");
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = !string.IsNullOrWhiteSpace(config.EfmiDir) ? config.EfmiDir : TryGetGameDir(config.ExePath);
        var title = GetOptionalString(payload, "title");

        var selected = await _browseFolderDialog(initialDir, title);
        if (string.IsNullOrWhiteSpace(selected))
            return new { cancelled = true };

        return new { path = selected, cancelled = false };
    }

    private Task<object> CloneClientAsync(JsonElement payload) =>
        RunSerializedTaskAsync("clone", async () =>
        {
            var sourceDir = GetOptionalString(payload, "sourceDir");
            var targetDir = GetOptionalString(payload, "targetDir");
            var junction = GetOptionalBool(payload, "junction", defaultValue: true);
            var force = GetOptionalBool(payload, "force", defaultValue: false);

            if (string.IsNullOrWhiteSpace(sourceDir))
                throw new ArgumentException("Source directory (sourceDir) is required.");
            if (string.IsNullOrWhiteSpace(targetDir))
                throw new ArgumentException("Target directory (targetDir) is required.");

            var scriptPath = Path.Combine(WorkspaceRoot, "scripts", "clone-client.ps1");
            var args = new List<string>
            {
                "-SourceDir", sourceDir.Trim(),
                "-TargetDir", targetDir.Trim(),
            };
            if (junction) args.Add("-Junction");
            if (force) args.Add("-Force");

            _logs.Append("patch", "info", $"Cloning client ({(junction ? "NTFS Junction" : "Full Copy")}): {sourceDir} -> {targetDir}");
            var exitCode = await RunPowerShellScriptAsync(scriptPath, args, "patch");
            if (exitCode != 0)
                throw new InvalidOperationException($"clone-client.ps1 exited with code {exitCode}.");

            var clonedExe = Path.Combine(Path.GetFullPath(targetDir.Trim()), "Endfield.exe");
            var config = _configStore.Load();
            if (File.Exists(clonedExe))
            {
                config.ExePath = clonedExe;
                _configStore.Save(config);
                _logs.Append("patch", "success", $"Switched active client to cloned executable: {clonedExe}");
            }

            await PushStatusAsync(config);
            return (object)new
            {
                ok = true,
                targetDir = Path.GetFullPath(targetDir.Trim()),
                exePath = File.Exists(clonedExe) ? clonedExe : "",
                client = ClientPatchInspector.Inspect(WorkspaceRoot, config),
            };
        });

    private Task<object> ApplyPatchAsync(JsonElement payload) =>
        RunSerializedTaskAsync("patch", async () =>
        {
            var config = _configStore.Load();
            var exePath = GetOptionalString(payload, "exePath");
            if (string.IsNullOrWhiteSpace(exePath))
                exePath = config.ExePath;
            var region = GetOptionalString(payload, "region");
            if (string.IsNullOrWhiteSpace(region))
                region = config.Region;
            var force = GetOptionalBool(payload, "force", defaultValue: false);

            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                throw new FileNotFoundException("Endfield.exe not found. Select a valid client path first.");

            await ApplyPatchCoreAsync(exePath, region, force);

            var updatedClient = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            await PushStatusAsync(config);
            return (object)new { client = updatedClient };
        });

    private Task<object> RestorePatchAsync(JsonElement payload) =>
        RunSerializedTaskAsync("restore", async () =>
        {
            var config = _configStore.Load();
            var exePath = GetOptionalString(payload, "exePath");
            if (string.IsNullOrWhiteSpace(exePath))
                exePath = config.ExePath;
            var region = GetOptionalString(payload, "region");
            if (string.IsNullOrWhiteSpace(region))
                region = config.Region;

            var scriptPath = Path.Combine(WorkspaceRoot, "scripts", "restore-pc.ps1");
            var args = new List<string> { "-Region", LauncherConfig.NormalizeRegion(region) };
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                args.Add("-ExePath");
                args.Add(exePath);
            }

            _logs.Append("patch", "info", "Restoring original client SDK DLL from verified .bak backup...");
            var exitCode = await RunPowerShellScriptAsync(scriptPath, args, "patch");
            if (exitCode != 0)
                throw new InvalidOperationException($"restore-pc.ps1 exited with code {exitCode}.");

            var updatedClient = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            await PushStatusAsync(config);
            return (object)new { client = updatedClient };
        });

    private Task<object> RebuildAllAsync() =>
        RunSerializedTaskAsync("rebuild", async () =>
        {
            var status = await CaptureProcessStatusAsync(_configStore.Load());
            if (status.ServerRunning || status.OverlayRunning)
            {
                _logs.Append("launcher", "info", "Stopping running server/overlay before rebuilding binaries...");
                await StopManagedOverlayAsync();
                await StopManagedServerAsync();
            }

            var setupScript = Path.Combine(WorkspaceRoot, "scripts", "setup.ps1");
            _logs.Append("launcher", "info", "Running scripts/setup.ps1 -Server New (patches + Endfield.Server + gfsdk.dll)...");
            var setupExit = await RunPowerShellScriptAsync(setupScript, ["-Server", "New"], "launcher");
            if (setupExit != 0)
                throw new InvalidOperationException($"setup.ps1 exited with code {setupExit}.");

            var overlayProj = GetOverlayProjectPath();
            if (File.Exists(overlayProj))
            {
                _logs.Append("launcher", "info", "Building Endfield.Overlay (Release)...");
                var overlayExit = await RunHiddenProcessAsync(
                    "dotnet",
                    ["build", overlayProj, "-c", "Release", "--nologo", "-v", "minimal"],
                    WorkspaceRoot,
                    "launcher");
                if (overlayExit != 0)
                    throw new InvalidOperationException($"Endfield.Overlay build failed with exit code {overlayExit}.");
            }

            var config = _configStore.Load();
            var workspace = CaptureWorkspaceBuild();
            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            await PushStatusAsync(config);
            _logs.Append("launcher", "success", "Rebuild complete (Endfield.Server, Endfield.Overlay, gfsdk.dll).");

            return (object)new { workspace, client };
        });

    private Task<object> RunPreflightAsync(JsonElement payload) =>
        RunSerializedTaskAsync("preflight", async () =>
        {
            var config = _configStore.Load();
            var clientDir = GetOptionalString(payload, "clientDir");
            if (string.IsNullOrWhiteSpace(clientDir))
                clientDir = TryGetGameDir(config.ExePath);

            if (string.IsNullOrWhiteSpace(clientDir) || !Directory.Exists(clientDir))
                throw new DirectoryNotFoundException("Client directory does not exist. Select Endfield.exe first.");

            var scriptPath = Path.Combine(WorkspaceRoot, "ef-server", "scripts", "inspect-client.py");
            if (!File.Exists(scriptPath))
                throw new FileNotFoundException($"Preflight script not found: {scriptPath}");

            var localDir = Path.Combine(WorkspaceRoot, ".local");
            Directory.CreateDirectory(localDir);
            var jsonOut = Path.Combine(localDir, "last_preflight.json");
            if (File.Exists(jsonOut))
            {
                try { File.Delete(jsonOut); } catch { }
            }

            _logs.Append("patch", "info", $"Running 5-check compatibility preflight on {clientDir}...");
            var exitCode = await RunHiddenProcessAsync(
                "python",
                [scriptPath, "--client-dir", clientDir, "--json-out", jsonOut],
                WorkspaceRoot,
                "patch");

            if (!File.Exists(jsonOut))
                throw new InvalidOperationException($"inspect-client.py failed (exit code {exitCode}) without producing JSON output.");

            var report = ParsePreflightJson(jsonOut);
            _logs.Append(
                "patch",
                report.FatalCount == 0 ? "success" : "warn",
                $"Preflight {report.Overall}: v{report.ClientVersion} ({report.Checks.Count - report.FatalCount}/{report.Checks.Count} checks non-fatal).");

            return (object)report;
        });

    private Task<object> StartAllAsync() =>
        RunSerializedTaskAsync("starting", async () =>
        {
            var config = _configStore.Load();
            if (string.IsNullOrWhiteSpace(config.ExePath) || !File.Exists(config.ExePath))
                throw new FileNotFoundException("Endfield.exe not configured or missing. Choose Endfield.exe in Client tab first.");

            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            if (client.PatchState is "unpatched" or "stale")
            {
                _logs.Append("patch", "info", $"Client patch state is '{client.PatchState}'; applying/refreshing LR/C patch automatically...");
                await ApplyPatchCoreAsync(config.ExePath, config.Region, force: false);
                client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            }
            else if (client.PatchState == "missing")
            {
                throw new InvalidOperationException("Could not locate hgsdk.dll or gfsdk.dll inside the selected game directory.");
            }

            if (!string.IsNullOrWhiteSpace(config.RemoteConfUrl) && !string.IsNullOrEmpty(client.GameDir))
            {
                LaunchArgsBuilder.SyncLrcServerFile(client.GameDir, config.RemoteConfUrl, removeWhenEmpty: false);
                _logs.Append("launcher", "info", $"Synced lrc_server.txt -> {config.RemoteConfUrl}");
            }

            await EnsureServerRunningAsync(config);
            LaunchGameCore(config, client);

            if (config.LaunchOverlay && !config.NoAdmin)
            {
                await EnsureOverlayRunningAsync(config);
            }

            if (config.AutoOpenGm && !config.NoAdmin)
            {
                OpenWebGmInternal(config);
            }

            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config);
            return (object)new { processes, client };
        });

    private Task<object> StopAllAsync() =>
        RunSerializedTaskAsync("stopping", async () =>
        {
            await StopManagedOverlayAsync();
            await StopManagedServerAsync();

            var config = _configStore.Load();
            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config);
            _logs.Append("launcher", "info", "Stopped managed server and overlay services.");
            return (object)new { processes };
        });

    private Task<object> StartServerOnlyAsync() =>
        RunSerializedTaskAsync("starting-server", async () =>
        {
            var config = _configStore.Load();
            await EnsureServerRunningAsync(config);

            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config);
            return (object)new { processes };
        });

    private Task<object> LaunchGameOnlyAsync() =>
        RunSerializedTaskAsync("launching-game", async () =>
        {
            var config = _configStore.Load();
            if (string.IsNullOrWhiteSpace(config.ExePath) || !File.Exists(config.ExePath))
                throw new FileNotFoundException("Endfield.exe not found. Configure a valid game path first.");

            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            if (!string.IsNullOrWhiteSpace(config.RemoteConfUrl) && !string.IsNullOrEmpty(client.GameDir))
                LaunchArgsBuilder.SyncLrcServerFile(client.GameDir, config.RemoteConfUrl, removeWhenEmpty: false);

            var plan = LaunchGameCore(config, client);
            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config);
            return (object)new
            {
                processes,
                effectiveRenderer = plan.EffectiveRenderer,
                args = plan.Args,
            };
        });

    private Task<object> ToggleOverlayAsync() =>
        RunSerializedTaskAsync("overlay", async () =>
        {
            var config = _configStore.Load();
            var existing = FindRunningOverlayProcess();
            if (existing is not null)
            {
                await StopManagedOverlayAsync();
                try
                {
                    if (!existing.HasExited)
                        existing.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore already exited
                }
                finally
                {
                    existing.Dispose();
                }
                _logs.Append("overlay", "info", "Stopped Endfield.Overlay.");
            }
            else
            {
                if (config.NoAdmin)
                    throw new InvalidOperationException("Overlay requires Web Admin API; disable 'noAdmin' first.");

                await EnsureOverlayRunningAsync(config);
            }

            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config);
            return (object)new
            {
                overlayRunning = processes.OverlayRunning,
                overlayPid = processes.OverlayPid,
                processes,
            };
        });

    private object OpenWebGm()
    {
        var config = _configStore.Load();
        var url = OpenWebGmInternal(config);
        return new { url };
    }

    private string OpenWebGmInternal(LauncherConfig config)
    {
        var url = LaunchArgsBuilder.BuildAdminHttpUrl(config.AdminAddr);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        _logs.Append("launcher", "info", $"Opened Web GM Console: {url}");
        return url;
    }

    private object OpenFolder(JsonElement payload)
    {
        var target = (GetOptionalString(payload, "target") ?? "workspace").Trim().ToLowerInvariant();
        var config = _configStore.Load();
        var gameDir = TryGetGameDir(config.ExePath);
        var efmi = EfmiModManager.InspectEfmi(config.EfmiDir, gameDir);

        string path = target switch
        {
            "game" => !string.IsNullOrEmpty(gameDir)
                ? gameDir
                : throw new DirectoryNotFoundException("Game directory is not configured yet."),
            "mods" => Directory.Exists(efmi.ModsDir)
                ? efmi.ModsDir
                : (!string.IsNullOrEmpty(efmi.EfmiDir) && Directory.Exists(efmi.EfmiDir))
                    ? efmi.EfmiDir
                    : throw new DirectoryNotFoundException("EFMI / Mods directory not found. Configure EFMI directory first."),
            "logs" => EnsureDirectory(Path.Combine(WorkspaceRoot, ".local", "logs")),
            "store" => EnsureDirectory(Path.Combine(WorkspaceRoot, "ef-server", "store")),
            "workspace" => WorkspaceRoot,
            _ => throw new ArgumentException($"Unsupported folder target: '{target}'."),
        };

        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"Directory not found: {path}");

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        return new { path };
    }

    private ModListResult ListModsInternal()
    {
        var config = _configStore.Load();
        return ListModsForConfig(config);
    }

    private ModListResult ListModsForConfig(LauncherConfig config)
    {
        var gameDir = TryGetGameDir(config.ExePath);
        var env = EfmiModManager.InspectEfmi(config.EfmiDir, gameDir);
        return EfmiModManager.ListMods(env.ModsDir, env);
    }

    private ModListResult ToggleModInternal(JsonElement payload)
    {
        var relativePath = GetOptionalString(payload, "relativePath");
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("relativePath is required.");

        if (!TryGetBool(payload, "enabled", out var enabled))
            throw new ArgumentException("enabled (boolean) is required.");

        var config = _configStore.Load();
        var gameDir = TryGetGameDir(config.ExePath);
        var env = EfmiModManager.InspectEfmi(config.EfmiDir, gameDir);
        if (string.IsNullOrWhiteSpace(env.ModsDir) || !Directory.Exists(env.ModsDir))
            throw new DirectoryNotFoundException("EFMI Mods directory does not exist.");

        var updatedRel = EfmiModManager.ToggleMod(env.ModsDir, relativePath, enabled);
        _logs.Append("mods", "info", $"{(enabled ? "Enabled" : "Disabled")} EFMI mod: {updatedRel}");

        var list = EfmiModManager.ListMods(env.ModsDir, env);
        EmitEvent("mods", list);
        return list;
    }

    private object ClearLogsInternal()
    {
        _logs.Clear();
        return new { cleared = true };
    }

    private async Task ApplyPatchCoreAsync(string exePath, string region, bool force)
    {
        var scriptPath = Path.Combine(WorkspaceRoot, "scripts", "setup-pc.ps1");
        var args = new List<string>
        {
            "-ExePath", exePath,
            "-Region", LauncherConfig.NormalizeRegion(region),
        };
        if (force)
            args.Add("-Force");

        _logs.Append("patch", "info", $"Deploying LR/C patch DLL to {exePath} (Region={region})...");
        var exitCode = await RunPowerShellScriptAsync(scriptPath, args, "patch");
        if (exitCode != 0)
            throw new InvalidOperationException($"setup-pc.ps1 exited with code {exitCode}.");
    }

    private async Task EnsureServerRunningAsync(LauncherConfig config)
    {
        var gameEp = LaunchArgsBuilder.ParseHostPort(config.GameAddr);
        var confEp = LaunchArgsBuilder.ParseHostPort(config.ConfAddr);

        lock (_procLock)
        {
            if (_serverProcess is { HasExited: false })
            {
                _logs.Append("server", "info", $"Endfield.Server is already running (PID {_serverProcess.Id}).");
                return;
            }
        }

        if (await IsTcpPortListeningAsync(gameEp.Host, gameEp.Port) &&
            await IsTcpPortListeningAsync(confEp.Host, confEp.Port))
        {
            _logs.Append("server", "warn", $"External server already listening on {config.ConfAddr} / {config.GameAddr}; reusing active instance.");
            return;
        }

        var serverDll = GetServerDllPath();
        if (!File.Exists(serverDll))
        {
            var serverProj = Path.Combine(WorkspaceRoot, "ef-server", "src", "Endfield.Server", "Endfield.Server.csproj");
            _logs.Append("launcher", "info", "Endfield.Server.dll not found; building Release binary...");
            var buildExit = await RunHiddenProcessAsync(
                "dotnet",
                ["build", serverProj, "-c", "Release", "--nologo", "-v", "minimal"],
                WorkspaceRoot,
                "launcher");
            if (buildExit != 0 || !File.Exists(serverDll))
                throw new InvalidOperationException($"Failed to build Endfield.Server (exit code {buildExit}).");
        }

        var assetsDir = Path.Combine(WorkspaceRoot, "ef-server", "assets");
        var storeDir = Path.Combine(WorkspaceRoot, "ef-server", "store");
        var serverArgs = LaunchArgsBuilder.BuildServerArgs(config, serverDll, assetsDir, storeDir);

        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.Combine(WorkspaceRoot, "ef-server"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in serverArgs)
            psi.ArgumentList.Add(arg);

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logs.Append("server", LauncherLogBuffer.InferLevelFromLine(e.Data, isStderr: false), e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logs.Append("server", LauncherLogBuffer.InferLevelFromLine(e.Data, isStderr: true), e.Data);
        };
        proc.Exited += (_, _) =>
        {
            int? exitCode = null;
            try { exitCode = proc.ExitCode; } catch { }
            _logs.Append("server", exitCode is 0 or null ? "info" : "warn", $"Endfield.Server exited (code {exitCode?.ToString() ?? "?"}).");
            _ = PushStatusAsync(_configStore.Load());
        };

        if (!proc.Start())
        {
            proc.Dispose();
            throw new InvalidOperationException("Failed to start dotnet Endfield.Server.dll.");
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        lock (_procLock)
        {
            _serverProcess = proc;
        }

        _logs.Append("server", "info", $"Started Endfield.Server (PID {proc.Id}); waiting for TCP {config.GameAddr}...");

        var deadline = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
                throw new InvalidOperationException($"Endfield.Server exited prematurely with code {proc.ExitCode}. Check Logs tab for details.");

            if (await IsTcpPortListeningAsync(gameEp.Host, gameEp.Port, timeoutMs: 250))
            {
                _logs.Append("server", "success", $"Endfield.Server ready on conf={config.ConfAddr}, game={config.GameAddr}.");
                return;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Timed out waiting for Endfield.Server TCP port {config.GameAddr} after 25s.");
    }

    private GameLaunchPlan LaunchGameCore(LauncherConfig config, ClientInspectionSnapshot client)
    {
        var plan = LaunchArgsBuilder.BuildGameArgs(config, client.EfmiDetected);
        var existing = Process.GetProcessesByName("Endfield");
        if (existing.Length > 0)
        {
            var pids = string.Join(", ", existing.Select(static p => p.Id));
            foreach (var p in existing) p.Dispose();
            _logs.Append("launcher", "warn", $"Endfield.exe is already running (PID: {pids}); skipped duplicate launch.");
            return plan;
        }

        var gameDir = Path.GetDirectoryName(Path.GetFullPath(config.ExePath))
            ?? throw new InvalidOperationException("Cannot determine game directory from exePath.");

        var psi = new ProcessStartInfo(config.ExePath)
        {
            WorkingDirectory = gameDir,
            UseShellExecute = false,
        };
        foreach (var arg in plan.Args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start Endfield.exe.");

        var argsSummary = plan.Args.Count == 0 ? "(default)" : string.Join(' ', plan.Args);
        _logs.Append("launcher", "success", $"Launched Endfield.exe (PID {proc.Id}) args={argsSummary} [{plan.Reason}]");
        return plan;
    }

    private async Task EnsureOverlayRunningAsync(LauncherConfig config)
    {
        lock (_procLock)
        {
            if (_overlayProcess is { HasExited: false })
            {
                _logs.Append("overlay", "info", $"Endfield.Overlay already running (PID {_overlayProcess.Id}).");
                return;
            }
        }

        var existing = FindRunningOverlayProcess();
        if (existing is not null)
        {
            var pid = existing.Id;
            existing.Dispose();
            _logs.Append("overlay", "info", $"Endfield.Overlay already running (PID {pid}).");
            return;
        }

        var overlayExe = GetOverlayExePath();
        if (!File.Exists(overlayExe))
        {
            var overlayProj = GetOverlayProjectPath();
            if (!File.Exists(overlayProj))
                throw new FileNotFoundException($"Endfield.Overlay project not found: {overlayProj}");

            _logs.Append("overlay", "info", "Endfield.Overlay.exe missing; building Release binary...");
            var buildExit = await RunHiddenProcessAsync(
                "dotnet",
                ["build", overlayProj, "-c", "Release", "--nologo", "-v", "minimal"],
                WorkspaceRoot,
                "overlay");
            if (buildExit != 0 || !File.Exists(overlayExe))
                throw new InvalidOperationException($"Failed to build Endfield.Overlay (exit code {buildExit}).");
        }

        var overlayArgs = LaunchArgsBuilder.BuildOverlayArgs(config);
        var psi = new ProcessStartInfo(overlayExe)
        {
            WorkingDirectory = Path.GetDirectoryName(overlayExe) ?? WorkspaceRoot,
            UseShellExecute = false,
        };
        foreach (var arg in overlayArgs)
            psi.ArgumentList.Add(arg);

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to launch Endfield.Overlay.exe.");

        lock (_procLock)
        {
            _overlayProcess = proc;
        }

        _logs.Append("overlay", "success", $"Started Endfield.Overlay (PID {proc.Id}, {string.Join(' ', overlayArgs)}).");
    }

    private async Task StopManagedServerAsync()
    {
        Process? proc;
        lock (_procLock)
        {
            proc = _serverProcess;
            _serverProcess = null;
        }

        await TerminateProcessSafelyAsync(proc);
    }

    private async Task StopManagedOverlayAsync()
    {
        Process? proc;
        lock (_procLock)
        {
            proc = _overlayProcess;
            _overlayProcess = null;
        }

        await TerminateProcessSafelyAsync(proc);
    }

    private static async Task TerminateProcessSafelyAsync(Process? proc)
    {
        if (proc is null)
            return;

        try
        {
            if (!proc.HasExited)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Process may have already exited
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    await proc.WaitForExitAsync(cts.Token);
                }
                catch
                {
                    // Timeout waiting for exit
                }
            }
        }
        finally
        {
            proc.Dispose();
        }
    }

    private async Task<T> RunSerializedTaskAsync<T>(string taskName, Func<Task<T>> work)
    {
        if (!await _taskGate.WaitAsync(0))
            throw new InvalidOperationException($"Another launcher operation is already running ({_busyTask ?? "busy"}).");

        _busy = true;
        _busyTask = taskName;
        await PushStatusAsync(_configStore.Load());
        try
        {
            return await work();
        }
        finally
        {
            _busy = false;
            _busyTask = null;
            _taskGate.Release();
            await PushStatusAsync(_configStore.Load());
        }
    }

    private Task<int> RunPowerShellScriptAsync(string scriptPath, IReadOnlyList<string> scriptArgs, string logSource)
    {
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException($"PowerShell script not found: {scriptPath}");

        var args = new List<string>
        {
            "-NoProfile",
            "-NonInteractive",
            "-ExecutionPolicy", "Bypass",
            "-File", scriptPath,
        };
        args.AddRange(scriptArgs);

        return RunHiddenProcessAsync("powershell.exe", args, WorkspaceRoot, logSource);
    }

    private async Task<int> RunHiddenProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        string logSource)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logs.Append(logSource, LauncherLogBuffer.InferLevelFromLine(e.Data, isStderr: false), e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logs.Append(logSource, LauncherLogBuffer.InferLevelFromLine(e.Data, isStderr: true), e.Data);
        };

        if (!proc.Start())
            throw new InvalidOperationException($"Failed to start process: {fileName}");

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        await proc.WaitForExitAsync();
        return proc.ExitCode;
    }

    private async Task MonitorLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
        try
        {
            while (await timer.WaitForNextTickAsync(_monitorCts.Token))
            {
                await PushStatusAsync(_configStore.Load());
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private async Task PushStatusAsync(LauncherConfig config)
    {
        if (_disposed)
            return;

        try
        {
            var processes = await CaptureProcessStatusAsync(config);
            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            var workspace = CaptureWorkspaceBuild();
            EmitEvent("status", new { processes, client, workspace });
        }
        catch
        {
            // Avoid crashing background monitor on transient I/O errors
        }
    }

    private async Task<ProcessStatusSnapshot> CaptureProcessStatusAsync(LauncherConfig config)
    {
        var (confHost, confPort) = TryParseEndpoint(config.ConfAddr, "127.0.0.1", 10001);
        var (gameHost, gamePort) = TryParseEndpoint(config.GameAddr, "127.0.0.1", 30000);
        var (adminHost, adminPort) = TryParseEndpoint(config.AdminAddr, "127.0.0.1", 10080);

        var confTask = IsTcpPortListeningAsync(confHost, confPort, 180);
        var gameTask = IsTcpPortListeningAsync(gameHost, gamePort, 180);
        var adminTask = config.NoAdmin
            ? Task.FromResult(false)
            : IsTcpPortListeningAsync(adminHost, adminPort, 180);
        var bridgeTask = IsTcpPortListeningAsync("127.0.0.1", BridgeTcpPort, 120);

        await Task.WhenAll(confTask, gameTask, adminTask, bridgeTask);

        int? serverPid = null;
        var serverRunning = false;
        lock (_procLock)
        {
            if (_serverProcess is { HasExited: false })
            {
                serverRunning = true;
                serverPid = _serverProcess.Id;
            }
        }
        if (!serverRunning && (confTask.Result || gameTask.Result))
            serverRunning = true;

        var gamePid = FindFirstProcessId("Endfield");
        int? overlayPid = null;
        lock (_procLock)
        {
            if (_overlayProcess is { HasExited: false })
                overlayPid = _overlayProcess.Id;
        }
        overlayPid ??= FindFirstProcessId("Endfield.Overlay");

        return new ProcessStatusSnapshot
        {
            ServerRunning = serverRunning,
            ServerPid = serverPid,
            ConfListening = confTask.Result,
            GameListening = gameTask.Result,
            AdminListening = adminTask.Result,
            ConfAddr = config.ConfAddr,
            GameAddr = config.GameAddr,
            AdminAddr = config.AdminAddr,
            AdminUrl = $"http://{LaunchArgsBuilder.ConvertToProbeHost(adminHost)}:{adminPort}",
            GameRunning = gamePid.HasValue,
            GamePid = gamePid,
            OverlayRunning = overlayPid.HasValue,
            OverlayPid = overlayPid,
            BridgeConnected = bridgeTask.Result,
            Busy = _busy,
            BusyTask = _busyTask,
        };
    }

    private WorkspaceBuildSnapshot CaptureWorkspaceBuild()
    {
        var serverDll = GetServerDllPath();
        var overlayExe = GetOverlayExePath();
        var patchDll = Path.Combine(WorkspaceRoot, "client", "zig-out", "bin", "gfsdk.dll");
        var charTable = Path.Combine(WorkspaceRoot, "ef-server", "assets", "tables", "CharacterTable.json");

        var serverExists = File.Exists(serverDll);
        string? serverBuiltUtc = null;
        string? serverVersion = null;
        if (serverExists)
        {
            try
            {
                serverBuiltUtc = File.GetLastWriteTimeUtc(serverDll).ToString("u");
                serverVersion = FileVersionInfo.GetVersionInfo(serverDll).ProductVersion;
            }
            catch
            {
                // Ignore version query failure
            }
        }

        var patchExists = File.Exists(patchDll);
        var patchSha = "";
        if (patchExists)
        {
            try { patchSha = ClientPatchInspector.ComputeFileSha256(patchDll); } catch { }
        }

        return new WorkspaceBuildSnapshot
        {
            RootDir = WorkspaceRoot,
            ServerDllExists = serverExists,
            ServerDllBuiltUtc = serverBuiltUtc,
            ServerDllVersion = serverVersion,
            OverlayExeExists = File.Exists(overlayExe),
            PatchDllExists = patchExists,
            PatchDllSha256 = patchSha,
            AssetsReady = File.Exists(charTable),
            LauncherVersion = "1.7.2",
        };
    }

    private static PreflightReportResult ParsePreflightJson(string jsonPath)
    {
        var raw = File.ReadAllText(jsonPath, Encoding.UTF8);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        var report = new PreflightReportResult();
        if (root.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.Object)
        {
            report.Overall = GetOptionalString(summary, "overall") ?? "PASS";
            report.FatalCount = GetOptionalInt(summary, "fatalCount");
            report.WarnCount = GetOptionalInt(summary, "warnCount");
            report.ElapsedSeconds = GetOptionalDouble(summary, "elapsedSeconds");
        }

        if (root.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            report.ClientVersion = GetOptionalString(meta, "clientVersion") ?? "";
            report.GameVersion = GetOptionalString(meta, "gameVersion") ?? "";
            report.UnityVersion = GetOptionalString(meta, "unityVersion") ?? "";
            report.ResVersion = GetOptionalString(meta, "resVersion") ?? "";
            report.Region = GetOptionalString(meta, "region") ?? "";
        }

        var checks = new List<PreflightCheckItem>();
        if (root.TryGetProperty("checks", out var checksEl) && checksEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in checksEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                checks.Add(new PreflightCheckItem
                {
                    Id = GetOptionalInt(item, "id"),
                    Name = GetOptionalString(item, "name") ?? "",
                    Status = GetOptionalString(item, "status") ?? "PASS",
                    Summary = GetOptionalString(item, "summary") ?? "",
                    ElapsedMs = GetOptionalDouble(item, "elapsed_ms"),
                    Warnings = ReadStringArray(item, "warnings"),
                    Errors = ReadStringArray(item, "errors"),
                });
            }
        }
        report.Checks = checks;
        return report;
    }

    private void EmitEvent(string type, object data)
    {
        BridgeEvent?.Invoke(new BridgeEventMessage { Type = type, Data = data });
    }

    private string GetServerDllPath() =>
        Path.Combine(WorkspaceRoot, "ef-server", "src", "Endfield.Server", "bin", "Release", "net9.0", "Endfield.Server.dll");

    private string GetOverlayProjectPath() =>
        Path.Combine(WorkspaceRoot, "ef-server", "src", "Endfield.Overlay", "Endfield.Overlay.csproj");

    private string GetOverlayExePath() =>
        Path.Combine(WorkspaceRoot, "ef-server", "src", "Endfield.Overlay", "bin", "Release", "net9.0-windows", "Endfield.Overlay.exe");

    private static string EnsureDirectory(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    private static string TryGetGameDir(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return "";
        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(exePath.Trim())) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static int? FindFirstProcessId(string processName)
    {
        var procs = Process.GetProcessesByName(processName);
        if (procs.Length == 0)
            return null;

        int? pid = null;
        foreach (var p in procs)
        {
            try
            {
                if (pid is null && !p.HasExited)
                    pid = p.Id;
            }
            catch
            {
                // Ignore process access errors
            }
            finally
            {
                p.Dispose();
            }
        }
        return pid;
    }

    private static Process? FindRunningOverlayProcess()
    {
        var procs = Process.GetProcessesByName("Endfield.Overlay");
        Process? first = null;
        foreach (var p in procs)
        {
            if (first is null)
            {
                first = p;
            }
            else
            {
                p.Dispose();
            }
        }
        return first;
    }

    private static (string Host, int Port) TryParseEndpoint(string? endpoint, string fallbackHost, int fallbackPort)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            return (fallbackHost, fallbackPort);
        try
        {
            return LaunchArgsBuilder.ParseHostPort(endpoint);
        }
        catch
        {
            return (fallbackHost, fallbackPort);
        }
    }

    private static async Task<bool> IsTcpPortListeningAsync(string host, int port, int timeoutMs = 200)
    {
        var probeHost = LaunchArgsBuilder.ConvertToProbeHost(host);
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await tcp.ConnectAsync(probeHost, port, cts.Token);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetOptionalString(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }
        return null;
    }

    private static bool GetOptionalBool(JsonElement obj, string name, bool defaultValue) =>
        TryGetBool(obj, name, out var val) ? val : defaultValue;

    private static bool TryGetBool(JsonElement obj, string name, out bool value)
    {
        value = false;
        if (obj.ValueKind != JsonValueKind.Object)
            return false;
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.True) { value = true; return true; }
                if (prop.Value.ValueKind == JsonValueKind.False) { value = false; return true; }
            }
        }
        return false;
    }

    private static int GetOptionalInt(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return 0;
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Number &&
                prop.Value.TryGetInt32(out var val))
            {
                return val;
            }
        }
        return 0;
    }

    private static double GetOptionalDouble(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return 0;
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Number &&
                prop.Value.TryGetDouble(out var val))
            {
                return val;
            }
        }
        return 0;
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return Array.Empty<string>();
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Array)
            {
                var list = new List<string>();
                foreach (var el in prop.Value.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String)
                        list.Add(el.GetString() ?? "");
                }
                return list;
            }
        }
        return Array.Empty<string>();
    }
}
