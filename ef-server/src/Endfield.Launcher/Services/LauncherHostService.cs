using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Endfield.Launcher.Core;

namespace Endfield.Launcher.Services;

public sealed class LauncherHostService : IAsyncDisposable
{
    private const int BridgeTcpPort = 10081;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly HttpClient ProbeHttp = new()
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private readonly LauncherConfigStore _configStore;
    private readonly LauncherLogBuffer _logs = new(capacity: 600);
    private readonly Func<string?, string?, Task<string?>> _browseExeDialog;
    private readonly Func<string?, string?, Task<string?>> _browseFolderDialog;
    private readonly Func<string, string?, string?, Task<string?>> _browseMediaDialog;
    private readonly Action _windowDrag;
    private readonly Action _windowMinimize;
    private readonly Action _windowClose;
    private readonly SemaphoreSlim _taskGate = new(1, 1);
    private readonly object _procLock = new();
    private readonly CancellationTokenSource _monitorCts = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly HashSet<Process> _activeHiddenProcesses = [];

    private Process? _serverProcess;
    private string? _managedServerAdminUrl;
    private Process? _overlayProcess;
    private Task? _monitorTask;
    private Task? _shutdownTask;
    private volatile bool _busy;
    private volatile string? _busyTask;
    private volatile bool _disposed;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    public string WorkspaceRoot { get; }
    public string UserMediaDir { get; }
    public event Action<BridgeEventMessage>? BridgeEvent;

    public LauncherHostService(
        string workspaceRoot,
        Func<string?, string?, Task<string?>> browseExeDialog,
        Func<string?, string?, Task<string?>> browseFolderDialog,
        Func<string, string?, string?, Task<string?>>? browseMediaDialog = null,
        Action? windowDrag = null,
        Action? windowMinimize = null,
        Action? windowClose = null)
    {
        WorkspaceRoot = Path.GetFullPath(workspaceRoot);
        UserMediaDir = Path.Combine(WorkspaceRoot, ".local", "launcher_media");
        _configStore = new LauncherConfigStore(WorkspaceRoot);
        _browseExeDialog = browseExeDialog;
        _browseFolderDialog = browseFolderDialog;
        _browseMediaDialog = browseMediaDialog ?? ((_, _, _) => Task.FromResult<string?>(null));
        _windowDrag = windowDrag ?? (() => { });
        _windowMinimize = windowMinimize ?? (() => { });
        _windowClose = windowClose ?? (() => { });

        _logs.EntryAdded += entry => EmitEvent("log", entry);
        _logs.Append("launcher", "info", $"Endfield.Launcher ready (workspace: {WorkspaceRoot}).");
    }

    public string ResolveUiDir()
    {
        var devUiDir = Path.Combine(WorkspaceRoot, "ef-server", "src", "Endfield.Launcher", "Ui");
        if (Directory.Exists(devUiDir) && File.Exists(Path.Combine(devUiDir, "index.html")))
            return devUiDir;

        var deployedUiDir = Path.Combine(AppContext.BaseDirectory, "Ui");
        if (Directory.Exists(deployedUiDir))
            return deployedUiDir;

        return devUiDir;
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

    public async Task<object?> HandleActionAsync(string action, JsonElement payload, string? droppedFilePath = null)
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
            "openWebGm" => await OpenWebGmAsync(),
            "openFolder" => OpenFolder(payload),
            "listMods" => ListModsInternal(),
            "toggleMod" => ToggleModInternal(payload),
            "clearLogs" => ClearLogsInternal(),
            "windowDrag" => HandleWindowDrag(),
            "windowMinimize" => HandleWindowMinimize(),
            "windowClose" => HandleWindowClose(),
            "getMediaCatalog" => GetMediaCatalogInternal(),
            "importCustomMedia" => await ImportCustomMediaAsync(payload, droppedFilePath),
            "resetCustomMedia" => ResetCustomMediaInternal(payload),
            "extractLocalMedia" => await ExtractLocalMediaAsync(payload),
            "previewOfficialLaunch" => await PreviewOfficialLaunchAsync(),
            "launchOfficial" => await LaunchOfficialAsync(payload),
            "restoreOfficialStash" => await RestoreOfficialStashAsync(),
            "pullGitLfs" => await PullGitLfsAsync(),
            "detectClient" => await DetectClientAsync(payload),
            "browseOfficialLauncher" => await BrowseOfficialLauncherAsync(payload),
            "browseOfficialExe" => await BrowseOfficialExeAsync(payload),
            _ => throw new InvalidOperationException($"Unknown launcher action: '{action}'."),
        };
    }

    public Task ShutdownAsync()
    {
        lock (_procLock)
        {
            _shutdownTask ??= ShutdownCoreAsync();
            return _shutdownTask;
        }
    }

    private async Task ShutdownCoreAsync()
    {
        _disposed = true;
        try
        {
            _monitorCts.Cancel();
            _shutdownCts.Cancel();
            if (_monitorTask is not null)
                await Task.WhenAny(_monitorTask, Task.Delay(500));
        }
        catch
        {
            // Ignore shutdown monitor cancellation
        }

        await TerminateTrackedHiddenProcessesAsync();
        await StopManagedOverlayAsync();
        await StopManagedServerAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await ShutdownAsync();
        _monitorCts.Dispose();
        _shutdownCts.Dispose();
        _taskGate.Dispose();
    }

    private async Task<LauncherStatePayload> GetStateAsync()
    {
        var config = _configStore.Load();
        var processes = await CaptureProcessStatusAsync(config);
        var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        var workspace = CaptureWorkspaceBuild(config);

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
        var candidate = previous.Clone();
        LauncherConfigStore.ApplyPatch(candidate, payload);

        var remoteUrlRequested = HasPropertyIgnoreCase(payload, "remoteConfUrl") ||
                                 !string.Equals(previous.RemoteConfUrl, candidate.RemoteConfUrl, StringComparison.Ordinal);
        if (remoteUrlRequested)
        {
            var gameDir = TryGetGameDir(candidate.ExePath);
            if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
            {
                // Synchronize lrc_server.txt BEFORE committing launcher_config.json so a locked/invalid file never leaves stale state
                LaunchArgsBuilder.SyncLrcServerFile(gameDir, candidate.RemoteConfUrl, removeWhenEmpty: true);

                // Also prune any stashed lrc_server.txt entry for this game directory so explicitly clearing or
                // updating remoteConfUrl while stashed in Official mode is never undone on the next Private launch.
                if (OfficialLaunchGuard.RemoveStashedFile(WorkspaceRoot, gameDir, "lrc_server.txt"))
                {
                    _logs.Append("launcher", "info",
                        "Removed stashed lrc_server.txt entry from official stash to match explicit remoteConfUrl update.");
                }
            }
        }

        var updated = _configStore.Update(payload);

        var efmiChanged = !string.Equals(previous.EfmiDir, updated.EfmiDir, StringComparison.OrdinalIgnoreCase) ||
                          !string.Equals(previous.ExePath, updated.ExePath, StringComparison.OrdinalIgnoreCase);

        await PushStatusAsync(updated, includeConfig: true);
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
            var runResult = await RunPowerShellScriptDetailedAsync(scriptPath, args, "patch");
            if (runResult.ExitCode != 0)
                throw new InvalidOperationException(FormatScriptFailure("clone-client.ps1", runResult));

            var fullSourceDir = Path.GetFullPath(sourceDir.Trim());
            var fullTargetDir = Path.GetFullPath(targetDir.Trim());
            var (sourceExe, clonedExe) = OfficialLaunchGuard.ResolveClonedExePaths(fullSourceDir, fullTargetDir);
            var config = _configStore.Load();
            if (!string.IsNullOrEmpty(clonedExe) && File.Exists(clonedExe))
            {
                if (string.IsNullOrWhiteSpace(config.OfficialExePath))
                {
                    if (!string.IsNullOrEmpty(sourceExe) && File.Exists(sourceExe))
                    {
                        config.OfficialExePath = sourceExe;
                        _logs.Append("patch", "info", $"Recorded source Endfield.exe as OfficialExePath: {sourceExe}");
                    }
                    else if (!string.IsNullOrWhiteSpace(config.ExePath))
                    {
                        string prevFull;
                        try { prevFull = Path.GetFullPath(config.ExePath.Trim()); }
                        catch { prevFull = config.ExePath.Trim(); }
                        if (!string.Equals(prevFull, clonedExe, StringComparison.OrdinalIgnoreCase))
                        {
                            config.OfficialExePath = config.ExePath;
                            _logs.Append("patch", "info", $"Recorded previous Endfield.exe as OfficialExePath: {config.ExePath}");
                        }
                    }
                }

                config.ExePath = clonedExe;
                config = _configStore.Save(config);
                _logs.Append("patch", "success", $"Switched active client to cloned executable: {clonedExe}");
                EmitEvent("mods", ListModsForConfig(config));
            }

            await PushStatusAsync(config, includeConfig: true);
            return (object)new
            {
                ok = true,
                targetDir = fullTargetDir,
                exePath = !string.IsNullOrEmpty(clonedExe) && File.Exists(clonedExe) ? clonedExe : "",
                config,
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
            var force = GetOptionalBool(payload, "force", defaultValue: false);

            if (!string.IsNullOrWhiteSpace(exePath))
            {
                var gameDir = TryGetGameDir(exePath);
                if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
                {
                    var sdk = ClientPatchInspector.FindSdkDll(gameDir, region);
                    if (sdk is not null)
                    {
                        var targetDll = sdk.Value.FullPath;
                        var backupDll = targetDll + ".bak";
                        if (ClientPatchInspector.PathEscapesRootViaReparse(targetDll, gameDir) ||
                            ClientPatchInspector.PathEscapesRootViaReparse(backupDll, gameDir))
                        {
                            throw new UnauthorizedAccessException(
                                $"Refusing to restore '{targetDll}': path escapes game directory '{gameDir}' via junction/symlink.");
                        }
                    }
                }
            }

            var scriptPath = Path.Combine(WorkspaceRoot, "scripts", "restore-pc.ps1");
            var args = new List<string> { "-Region", LauncherConfig.NormalizeRegion(region) };
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                args.Add("-ExePath");
                args.Add(exePath);
            }
            if (force)
            {
                args.Add("-Force");
            }

            _logs.Append("patch", "info", "Restoring original client SDK DLL from verified .bak backup...");
            var runResult = await RunPowerShellScriptDetailedAsync(scriptPath, args, "patch");
            if (runResult.ExitCode != 0)
                throw new InvalidOperationException(FormatScriptFailure("restore-pc.ps1", runResult));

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
            var workspace = CaptureWorkspaceBuild(config, forceRefreshTools: true);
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
            var (config, client) = await PreparePrivateClientForLaunchAsync(
                _configStore.Load(),
                "Endfield.exe not configured or missing. Choose Endfield.exe in Client tab first.");

            await EnsureServerRunningAsync(config);
            LaunchGameCore(config, client);

            if (config.LaunchOverlay && !config.NoAdmin)
            {
                await EnsureOverlayRunningAsync(config);
            }

            if (config.AutoOpenGm && !config.NoAdmin)
            {
                if (await IsServerServingAdminAsync(config, timeoutMs: 1000))
                {
                    OpenWebGmInternal(config);
                }
                else
                {
                    _logs.Append("launcher", "warn",
                        $"Skipped auto-opening Web GM Console: /api/admin/status verification failed on {config.AdminAddr}.");
                }
            }

            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config, includeConfig: true);
            return (object)new { config, processes, client };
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
            var currentConfig = _configStore.Load();
            if (string.Equals(LauncherConfig.NormalizeLaunchMode(currentConfig.LaunchMode), "official", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Launch Game Only is blocked while Official mode is selected (to prevent auto-patching a shared Official client). Switch to Private mode or use Launch Official with guardrails.");
            }

            var (config, client) = await PreparePrivateClientForLaunchAsync(
                currentConfig,
                "Endfield.exe not found. Configure a valid game path first.");

            var plan = LaunchGameCore(config, client);
            var processes = await CaptureProcessStatusAsync(config);
            await PushStatusAsync(config, includeConfig: true);
            return (object)new
            {
                config,
                processes,
                client,
                effectiveRenderer = plan.EffectiveRenderer,
                args = plan.Args,
            };
        });

    private async Task<(LauncherConfig Config, ClientInspectionSnapshot Client)> PreparePrivateClientForLaunchAsync(
        LauncherConfig config,
        string missingExeMessage)
    {
        if (string.Equals(LauncherConfig.NormalizeLaunchMode(config.LaunchMode), "official", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Private launch preparation is blocked while Official mode is selected (to prevent auto-patching a shared Official client). Switch to Private mode or use Launch Official with guardrails.");
        }

        if (string.IsNullOrWhiteSpace(config.ExePath) || !File.Exists(config.ExePath))
            throw new FileNotFoundException(missingExeMessage);

        var runningGames = Process.GetProcessesByName("Endfield");
        if (runningGames.Length > 0)
        {
            var pids = string.Join(", ", runningGames.Select(static p => TryGetProcessId(p)?.ToString() ?? "?"));
            foreach (var p in runningGames) p.Dispose();
            throw new InvalidOperationException(
                $"Endfield.exe is already running (PID: {pids}). Close the running game before launching Private mode.");
        }

        config = RestoreOfficialStashBeforePrivateLaunch(config);

        var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        LogVersionDriftWarningIfNeeded(client);

        if (client.PatchState is "unpatched" or "stale")
        {
            _logs.Append("patch", "info", $"Client patch state is '{client.PatchState}' (source: {client.PatchSource}); applying/refreshing LR/C patch automatically...");
            await ApplyPatchCoreAsync(config.ExePath, config.Region, force: false);
            client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        }

        if (client.PatchState == "missing")
        {
            throw new InvalidOperationException("Could not locate hgsdk.dll or gfsdk.dll inside the selected game directory.");
        }

        if (client.PatchState == "unreadable")
        {
            throw new InvalidOperationException(
                $"SDK DLL '{client.TargetDllPath}' exists on disk but could not be read (locked or access denied). Close any process locking the file and retry.");
        }

        config = ReconcileLrcServerFileBeforeLaunch(config, client.GameDir);
        client.CustomServerUrl = LaunchArgsBuilder.ReadLrcServerUrl(client.GameDir);
        return (config, client);
    }

    private Task<object> ToggleOverlayAsync() =>
        RunSerializedTaskAsync("overlay", async () =>
        {
            var config = _configStore.Load();
            var hasManaged = false;
            lock (_procLock)
            {
                hasManaged = IsProcessAlive(_overlayProcess);
            }

            var workspaceOverlays = FindWorkspaceOverlayProcesses();
            if (hasManaged || workspaceOverlays.Count > 0)
            {
                await StopManagedOverlayAsync();
                foreach (var proc in workspaceOverlays)
                {
                    await TerminateProcessSafelyAsync(proc);
                }

                // Verify workspace overlay instances actually exited before reporting success
                var survivors = FindWorkspaceOverlayProcesses();
                if (survivors.Count > 0)
                {
                    var pids = string.Join(", ", survivors.Select(p => TryGetProcessId(p)?.ToString() ?? "?"));
                    foreach (var s in survivors) s.Dispose();
                    throw new InvalidOperationException($"Failed to stop Endfield.Overlay (still running PID: {pids}).");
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

    private async Task<object> OpenWebGmAsync()
    {
        var config = _configStore.Load();
        if (config.NoAdmin)
            throw new InvalidOperationException("Web GM Console is disabled while NoAdmin is enabled.");

        if (await IsServerServingAdminAsync(config, timeoutMs: 1000))
        {
            var url = OpenWebGmInternal(config);
            return new { url, autoStartedServer = false };
        }

        return await RunSerializedTaskAsync("starting-server", async () =>
        {
            var freshConfig = _configStore.Load();
            if (freshConfig.NoAdmin)
                throw new InvalidOperationException("Web GM Console is disabled while NoAdmin is enabled.");

            if (await IsServerServingAdminAsync(freshConfig, timeoutMs: 1000))
            {
                var readyUrl = OpenWebGmInternal(freshConfig);
                var readyProcs = await CaptureProcessStatusAsync(freshConfig);
                await PushStatusAsync(freshConfig);
                return (object)new { url = readyUrl, autoStartedServer = false, processes = readyProcs };
            }

            bool managedAlive;
            lock (_procLock)
            {
                managedAlive = IsProcessAlive(_serverProcess);
            }
            if (managedAlive)
            {
                throw new InvalidOperationException(
                    $"Endfield.Server is already running but Web Admin at {freshConfig.AdminAddr} failed /api/admin/status verification. Restart the server or update AdminAddr in Network settings.");
            }

            _logs.Append("launcher", "info", "Endfield.Server is not running; auto-starting local server before opening Web GM Console...");
            await EnsureServerRunningAsync(freshConfig, requireVerifiedAdmin: true);

            var (adminHost, adminPort) = TryParseEndpoint(freshConfig.AdminAddr, "127.0.0.1", 10088);
            var (_, gamePort) = TryParseEndpoint(freshConfig.GameAddr, "127.0.0.1", 30000);
            var adminListening = await IsTcpPortListeningAsync(adminHost, adminPort, timeoutMs: 250);
            if (!adminListening)
            {
                throw new InvalidOperationException(
                    $"Endfield.Server is running on {freshConfig.ConfAddr}, but Web Admin is not listening on {freshConfig.AdminAddr}.");
            }

            var adminVerified = await ProbeEndfieldAdminStatusAsync(adminHost, adminPort, gamePort, timeoutMs: 1200);
            if (!adminVerified)
            {
                throw new InvalidOperationException(
                    $"Port {freshConfig.AdminAddr} is occupied, but /api/admin/status did not verify as the Endfield.Server Web Admin for game port {gamePort}. Refusing to open an unrelated service in the browser.");
            }

            var url = OpenWebGmInternal(freshConfig);
            var processes = await CaptureProcessStatusAsync(freshConfig);
            await PushStatusAsync(freshConfig);
            return (object)new { url, autoStartedServer = true, processes };
        });
    }

    private async Task<bool> IsServerServingAdminAsync(LauncherConfig config, int timeoutMs = 1000)
    {
        if (config.NoAdmin)
            return false;

        var (confHost, confPort) = TryParseEndpoint(config.ConfAddr, "127.0.0.1", 10001);
        var (gameHost, gamePort) = TryParseEndpoint(config.GameAddr, "127.0.0.1", 30000);
        var (adminHost, adminPort) = TryParseEndpoint(config.AdminAddr, "127.0.0.1", 10088);

        var localListeners = LaunchArgsBuilder.GetActiveLocalTcpListeners();
        var adminListening = await IsTcpPortListeningAsync(adminHost, adminPort, timeoutMs: 250, cachedLocalListeners: localListeners);
        if (!adminListening)
            return false;

        bool managedAlive;
        lock (_procLock)
        {
            managedAlive = IsProcessAlive(_serverProcess);
        }

        if (managedAlive)
        {
            return await ProbeEndfieldAdminStatusAsync(adminHost, adminPort, gamePort, timeoutMs);
        }

        var confListening = await IsTcpPortListeningAsync(confHost, confPort, timeoutMs: 250, cachedLocalListeners: localListeners);
        var gameListening = await IsTcpPortListeningAsync(gameHost, gamePort, timeoutMs: 250, cachedLocalListeners: localListeners);
        if (!confListening || !gameListening)
            return false;

        if (!await ProbeEndfieldServerHealthAsync(confHost, confPort, gamePort, timeoutMs: 500))
            return false;

        return await ProbeEndfieldAdminStatusAsync(adminHost, adminPort, gamePort, timeoutMs);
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
            "media" => EnsureDirectory(UserMediaDir),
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

    private object HandleWindowDrag()
    {
        _windowDrag();
        return new { ok = true };
    }

    private object HandleWindowMinimize()
    {
        _windowMinimize();
        return new { ok = true };
    }

    private object HandleWindowClose()
    {
        _windowClose();
        return new { closing = true };
    }

    private MediaCatalogResult GetMediaCatalogInternal()
    {
        var uiDir = ResolveUiDir();
        var catalogPath = Path.Combine(uiDir, "assets", "media", "catalog.json");
        if (!File.Exists(catalogPath))
        {
            var fallbackCatalog = Path.Combine(AppContext.BaseDirectory, "Ui", "assets", "media", "catalog.json");
            if (File.Exists(fallbackCatalog))
                catalogPath = fallbackCatalog;
        }

        var catalog = LauncherMediaStore.ReadCatalog(catalogPath, UserMediaDir);
        if (File.Exists(catalogPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(catalogPath, Encoding.UTF8));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var langs = ReadStringArray(doc.RootElement, "voiceLangs");
                    if (langs.Count > 0)
                        catalog.VoiceLangs = langs;
                }
            }
            catch
            {
                // Keep default empty VoiceLangs on parse failure
            }
        }
        return catalog;
    }

    private async Task<CustomMediaImportResult> ImportCustomMediaAsync(JsonElement payload, string? droppedFilePath)
    {
        var kind = LauncherMediaStore.NormalizeKind(GetOptionalString(payload, "kind"));
        var sourcePath = !string.IsNullOrWhiteSpace(droppedFilePath)
            ? droppedFilePath
            : GetOptionalString(payload, "sourcePath");
        var dataBase64 = GetOptionalString(payload, "dataBase64");

        CustomMediaImportResult imported;
        if (!string.IsNullOrWhiteSpace(sourcePath))
        {
            imported = LauncherMediaStore.ImportFromFile(UserMediaDir, kind, sourcePath);
        }
        else if (!string.IsNullOrWhiteSpace(dataBase64))
        {
            var fileName = GetOptionalString(payload, "fileName");
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("fileName is required when importing base64 media.");

            var rawBase64 = dataBase64.Trim();
            var commaIdx = rawBase64.IndexOf(',');
            if (rawBase64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx >= 0)
                rawBase64 = rawBase64[(commaIdx + 1)..];

            var maxBase64Chars = ((LauncherMediaStore.MaxMediaFileBytes * 4L) / 3L) + 16L;
            if (rawBase64.Length > maxBase64Chars)
                throw new InvalidOperationException("Media file exceeds the 200 MB limit.");

            var bytes = Convert.FromBase64String(rawBase64);
            imported = LauncherMediaStore.ImportFromBytes(UserMediaDir, kind, fileName, bytes);
        }
        else
        {
            var initialDir = GetOptionalString(payload, "initialDir");
            if (string.IsNullOrWhiteSpace(initialDir) || !Directory.Exists(initialDir))
                initialDir = Directory.Exists(UserMediaDir) ? UserMediaDir : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var title = GetOptionalString(payload, "title");

            var picked = await _browseMediaDialog(kind, initialDir, title);
            if (string.IsNullOrWhiteSpace(picked))
            {
                return new CustomMediaImportResult
                {
                    Kind = kind,
                    Cancelled = true,
                };
            }

            imported = LauncherMediaStore.ImportFromFile(UserMediaDir, kind, picked);
        }

        var config = _configStore.Load();
        if (imported.Kind == "hero")
        {
            config.CustomHeroUrl = imported.Url;
            config.HideHero = false;
        }
        else
        {
            config.CustomBgUrl = imported.Url;
            config.CustomBgIsVideo = imported.IsVideo;
        }
        _configStore.Save(config);

        _logs.Append("media", "success", $"Imported custom {imported.Kind} media: {imported.FileName}");
        EmitEvent("media", GetMediaCatalogInternal());
        return imported;
    }

    private object ResetCustomMediaInternal(JsonElement payload)
    {
        var rawKind = (GetOptionalString(payload, "kind") ?? "all").Trim().ToLowerInvariant();
        if (rawKind is not ("hero" or "bg" or "all"))
            throw new ArgumentException($"Unsupported reset kind '{rawKind}'. Expected 'hero', 'bg', or 'all'.");

        var config = _configStore.Load();
        if (rawKind is "hero" or "all")
        {
            config.CustomHeroUrl = "";
        }
        if (rawKind is "bg" or "all")
        {
            config.CustomBgUrl = "";
            config.CustomBgIsVideo = false;
        }
        var updated = _configStore.Save(config);
        var catalog = GetMediaCatalogInternal();

        _logs.Append("media", "info", $"Reset custom media ({rawKind}).");
        EmitEvent("media", catalog);
        return new { config = updated, catalog };
    }

    private Task<object> ExtractLocalMediaAsync(JsonElement payload) =>
        RunSerializedTaskAsync("extract-media", async () =>
        {
            var config = _configStore.Load();
            var clientDir = GetOptionalString(payload, "clientDir");
            if (string.IsNullOrWhiteSpace(clientDir))
                clientDir = TryGetGameDir(config.ExePath);

            if (string.IsNullOrWhiteSpace(clientDir) || !Directory.Exists(clientDir))
                throw new DirectoryNotFoundException("Client directory does not exist. Select Endfield.exe first.");

            var scriptPath = Path.Combine(WorkspaceRoot, "ef-server", "scripts", "extract-launcher-media.py");
            if (!File.Exists(scriptPath))
                throw new FileNotFoundException($"Media extraction script not found: {scriptPath}");

            _logs.Append("media", "info", $"Extracting local client media from {clientDir}...");
            var exitCode = await RunHiddenProcessAsync(
                "python",
                [scriptPath, "--client-dir", clientDir],
                WorkspaceRoot,
                "media");

            if (exitCode != 0)
                throw new InvalidOperationException($"extract-launcher-media.py exited with code {exitCode}.");

            var catalog = GetMediaCatalogInternal();
            EmitEvent("media", catalog);
            _logs.Append("media", "success", $"Local client media ready ({catalog.Characters.Count} characters, {catalog.Scenes.Count} scenes).");
            return (object)catalog;
        });

    private async Task<OfficialLaunchPlanSnapshot> PreviewOfficialLaunchAsync()
    {
        var config = _configStore.Load();
        var processes = await CaptureProcessStatusAsync(config);
        var privateClient = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        var officialClient = InspectOfficialClient(config, privateClient);
        return OfficialLaunchGuard.BuildPlan(WorkspaceRoot, config, privateClient, officialClient, processes);
    }

    private Task<object> LaunchOfficialAsync(JsonElement payload) =>
        RunSerializedTaskAsync("launching-official", async () =>
        {
            _ = GetOptionalBool(payload, "skipConfirm", defaultValue: false);
            var config = _configStore.Load();
            var processes = await CaptureProcessStatusAsync(config);
            var privateClient = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            var officialClient = InspectOfficialClient(config, privateClient);
            var plan = OfficialLaunchGuard.BuildPlan(WorkspaceRoot, config, privateClient, officialClient, processes);

            if (!plan.CanLaunch)
            {
                var reason = string.IsNullOrWhiteSpace(plan.BlockedReason)
                    ? "Official launch blocked by safety guardrails."
                    : plan.BlockedReason;
                _logs.Append("launcher", "error", $"Official launch blocked: {reason}");
                throw new InvalidOperationException(reason);
            }

            // 1. Stop Endfield.Overlay if enabled
            if (config.OfficialStopOverlay)
            {
                await StopAllWorkspaceOverlaysAsync();
            }

            // 2. Stop Endfield.Server if enabled
            if (config.OfficialStopServer)
            {
                if (processes.ServerManaged)
                {
                    await StopManagedServerAsync();
                }

                var afterStop = await CaptureProcessStatusAsync(config);
                if (afterStop.ServerExternal)
                {
                    _logs.Append("server", "warn",
                        $"External Endfield.Server is still listening on {afterStop.ConfAddr} / {afterStop.GameAddr} (unmanaged process left untouched).");
                }
            }

            // 3. Restore original SDK DLL if enabled and target official directory has patched/stale DLL or .bak
            if (config.OfficialRestoreSdk &&
                !string.IsNullOrWhiteSpace(officialClient.ExePath) &&
                officialClient.ExeExists &&
                (officialClient.PatchState is "patched" or "stale" || officialClient.HasBackup))
            {
                if (officialClient.TargetEscapesGameDir)
                {
                    throw new UnauthorizedAccessException(
                        $"Refusing to restore '{officialClient.TargetDllPath}': path escapes game directory '{officialClient.GameDir}' via junction/symlink.");
                }

                var restoreScript = Path.Combine(WorkspaceRoot, "scripts", "restore-pc.ps1");
                var restoreArgs = new List<string>
                {
                    "-Region", LauncherConfig.NormalizeRegion(config.Region),
                    "-ExePath", officialClient.ExePath,
                };
                _logs.Append("patch", "info", $"Official guardrail: restoring original SDK DLL for {officialClient.ExePath}...");
                var restoreResult = await RunPowerShellScriptDetailedAsync(restoreScript, restoreArgs, "patch");
                if (restoreResult.ExitCode != 0)
                    throw new InvalidOperationException(FormatScriptFailure("restore-pc.ps1", restoreResult));

                var verifiedOfficial = InspectOfficialClient(config, ClientPatchInspector.Inspect(WorkspaceRoot, config));
                if (verifiedOfficial.PatchState is "patched" or "stale" or "unreadable")
                {
                    throw new InvalidOperationException(
                        $"Official safety check failed: {verifiedOfficial.DllName} still reports '{verifiedOfficial.PatchState}' after restore. Aborting Official launch.");
                }
                _logs.Append("patch", "success", $"Official guardrail: original {verifiedOfficial.DllName} verified clean.");
            }

            // 4. Clean private residue & stash EFMI per policy
            var stashEfmi = LauncherConfig.NormalizeOfficialEfmiPolicy(config.OfficialEfmiPolicy) == "stash";
            var stashResult = new OfficialStashResult();
            if ((config.OfficialCleanResidue || stashEfmi) &&
                !string.IsNullOrWhiteSpace(officialClient.GameDir) &&
                Directory.Exists(officialClient.GameDir))
            {
                stashResult = OfficialLaunchGuard.StashFiles(
                    WorkspaceRoot,
                    officialClient.GameDir,
                    cleanResidue: config.OfficialCleanResidue,
                    stashEfmi: stashEfmi);

                if (stashResult.DeletedFiles.Count > 0)
                {
                    _logs.Append("launcher", "info",
                        $"Official guardrail: removed disposable residue ({string.Join(", ", stashResult.DeletedFiles)}).");
                }
                if (stashResult.StashedFiles.Count > 0)
                {
                    _logs.Append("launcher", "success",
                        $"Official guardrail: losslessly stashed {stashResult.StashedFiles.Count} file(s) ({string.Join(", ", stashResult.StashedFiles)}) -> .local/official_stash/{OfficialLaunchGuard.ComputeDirHash8(officialClient.GameDir)}/.");
                    EmitEvent("mods", ListModsForConfig(config));
                }
            }

            // 5. Launch Official target (Hypergryph Launcher.exe or Endfield.exe) UAC-aware
            if (string.IsNullOrWhiteSpace(plan.TargetPath) || !File.Exists(plan.TargetPath))
                throw new FileNotFoundException($"Official launch target not found: {plan.TargetPath}");

            var targetDisplay = plan.TargetKind == "launcher" ? "Launcher.exe" : "Endfield.exe";
            var targetPsi = LaunchArgsBuilder.BuildGameStartInfo(plan.TargetPath, Array.Empty<string>(), runAsAdmin: false);
            using (var proc = StartUacAwareProcess(
                targetPsi,
                retryFactory: () => LaunchArgsBuilder.BuildGameStartInfo(plan.TargetPath, Array.Empty<string>(), runAsAdmin: true),
                displayName: targetDisplay,
                logSource: "launcher",
                cancelledMessage: "已取消管理员授权，未启动官服"))
            {
                var pid = TryGetProcessId(proc);
                var pidText = pid.HasValue ? $"PID {pid.Value}" : "started";
                _logs.Append("launcher", "success", $"Launched Official ({plan.TargetKind}): {plan.TargetPath} ({pidText}).");
            }

            var updatedProcesses = await CaptureProcessStatusAsync(config);
            var updatedClient = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            await PushStatusAsync(config);

            return (object)new
            {
                launched = true,
                targetKind = plan.TargetKind,
                targetPath = plan.TargetPath,
                stashedCount = stashResult.StashedCount,
                processes = updatedProcesses,
                client = updatedClient,
            };
        });

    private Task<object> RestoreOfficialStashAsync() =>
        RunSerializedTaskAsync("restore-stash", async () =>
        {
            var config = _configStore.Load();
            var privateDir = TryGetGameDir(config.ExePath);
            var officialPaths = OfficialLaunchGuard.ResolveOfficialPaths(config);

            var restoredFiles = new List<string>();
            var visitedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var dir in new[] { privateDir, officialPaths.OfficialGameDir })
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    continue;
                string hash;
                try { hash = OfficialLaunchGuard.ComputeDirHash8(dir); }
                catch { continue; }
                if (!visitedHashes.Add(hash))
                    continue;

                var result = OfficialLaunchGuard.RestoreStash(WorkspaceRoot, dir);
                if (result.RestoredCount > 0)
                {
                    restoredFiles.AddRange(result.RestoredFiles);
                    if (!string.IsNullOrWhiteSpace(privateDir) &&
                        string.Equals(dir, privateDir, StringComparison.OrdinalIgnoreCase) &&
                        string.IsNullOrWhiteSpace(config.RemoteConfUrl) &&
                        result.RestoredFiles.Any(static f => string.Equals(f, "lrc_server.txt", StringComparison.OrdinalIgnoreCase)))
                    {
                        var restoredUrl = LaunchArgsBuilder.ReadLrcServerUrl(dir);
                        if (LaunchArgsBuilder.IsValidLrcServerUrl(restoredUrl))
                        {
                            config.RemoteConfUrl = restoredUrl;
                            config = _configStore.Save(config);
                            EmitEvent("config", config);
                            _logs.Append("launcher", "info", $"Adopted restored lrc_server.txt URL into remoteConfUrl: {restoredUrl}");
                        }
                    }
                }
            }

            if (restoredFiles.Count > 0)
            {
                _logs.Append("launcher", "success",
                    $"Restored {restoredFiles.Count} stashed file(s): {string.Join(", ", restoredFiles)}.");
                EmitEvent("mods", ListModsForConfig(config));
            }
            else
            {
                _logs.Append("launcher", "info", "No active official stash files found to restore.");
            }

            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            await PushStatusAsync(config, includeConfig: true);
            return (object)new
            {
                restoredCount = restoredFiles.Count,
                config,
                client,
            };
        });

    private Task<object> PullGitLfsAsync() =>
        RunSerializedTaskAsync("git-lfs", async () =>
        {
            _logs.Append("launcher", "info", "Running 'git lfs pull' to fetch prebuilt SDK and media assets...");
            var runResult = await RunHiddenProcessDetailedAsync("git", ["lfs", "pull"], WorkspaceRoot, "launcher");
            if (runResult.ExitCode != 0)
                throw new InvalidOperationException(FormatScriptFailure("git lfs pull", runResult));

            var config = _configStore.Load();
            var workspace = CaptureWorkspaceBuild(config, forceRefreshTools: true);
            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            var catalog = GetMediaCatalogInternal();

            EmitEvent("media", catalog);
            await PushStatusAsync(config);
            _logs.Append("launcher", "success", "Git LFS pull completed; workspace assets and media catalog refreshed.");

            return (object)new
            {
                workspace,
                client,
                catalog,
            };
        });

    private async Task<object> DetectClientAsync(JsonElement payload)
    {
        var apply = GetOptionalBool(payload, "apply", defaultValue: false);
        var (detectedExe, detectedLauncher) = OfficialLaunchGuard.DetectOfficialPaths(forceRefresh: true);
        var config = _configStore.Load();
        var exeChanged = false;
        var configChanged = false;

        if (apply)
        {
            if ((string.IsNullOrWhiteSpace(config.ExePath) || !File.Exists(config.ExePath)) &&
                !string.IsNullOrWhiteSpace(detectedExe))
            {
                config.ExePath = detectedExe;
                exeChanged = true;
                configChanged = true;
            }

            if ((string.IsNullOrWhiteSpace(config.OfficialLauncherPath) || !File.Exists(config.OfficialLauncherPath)) &&
                !string.IsNullOrWhiteSpace(detectedLauncher))
            {
                config.OfficialLauncherPath = detectedLauncher;
                configChanged = true;
            }

            if (configChanged)
            {
                config = _configStore.Save(config);
                _logs.Append("launcher", "success",
                    $"Auto-detected official paths applied (Endfield.exe: {(string.IsNullOrEmpty(detectedExe) ? "not found" : detectedExe)}, Launcher.exe: {(string.IsNullOrEmpty(detectedLauncher) ? "not found" : detectedLauncher)}).");
            }
        }

        var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        var workspace = CaptureWorkspaceBuild(config, forceRefreshTools: false);

        if (configChanged)
        {
            await PushStatusAsync(config, includeConfig: true);
            if (exeChanged)
                EmitEvent("mods", ListModsForConfig(config));
        }

        return new
        {
            exePath = detectedExe,
            officialLauncherPath = detectedLauncher,
            config,
            client,
            workspace,
        };
    }

    private async Task<object> BrowseOfficialLauncherAsync(JsonElement payload)
    {
        var config = _configStore.Load();
        var initialDir = GetOptionalString(payload, "initialDir");
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(config.OfficialLauncherPath);
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(OfficialLaunchGuard.DetectOfficialPaths().LauncherPath);
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(config.ExePath);
        var title = GetOptionalString(payload, "title") ?? "选择鹰角官方启动器 (Launcher.exe)";

        var selected = await _browseExeDialog(initialDir, title);
        if (string.IsNullOrWhiteSpace(selected))
            return new { cancelled = true };

        config.OfficialLauncherPath = selected.Trim();
        config = _configStore.Save(config);
        var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        await PushStatusAsync(config, includeConfig: true);
        _logs.Append("launcher", "info", $"Set Official Launcher path: {config.OfficialLauncherPath}");

        return new
        {
            path = config.OfficialLauncherPath,
            cancelled = false,
            config,
            client,
        };
    }

    private async Task<object> BrowseOfficialExeAsync(JsonElement payload)
    {
        var config = _configStore.Load();
        var initialDir = GetOptionalString(payload, "initialDir");
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(config.OfficialExePath);
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(OfficialLaunchGuard.DetectOfficialPaths().ExePath);
        if (string.IsNullOrWhiteSpace(initialDir))
            initialDir = TryGetGameDir(config.ExePath);
        var title = GetOptionalString(payload, "title") ?? "选择官服 Endfield.exe";

        var selected = await _browseExeDialog(initialDir, title);
        if (string.IsNullOrWhiteSpace(selected))
            return new { cancelled = true };

        config.OfficialExePath = selected.Trim();
        config = _configStore.Save(config);
        var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
        await PushStatusAsync(config, includeConfig: true);
        _logs.Append("launcher", "info", $"Set Official Endfield.exe path: {config.OfficialExePath}");

        return new
        {
            path = config.OfficialExePath,
            cancelled = false,
            config,
            client,
        };
    }

    private ClientInspectionSnapshot InspectOfficialClient(LauncherConfig config, ClientInspectionSnapshot privateClient)
    {
        if (privateClient.OfficialIsSharedDir || string.IsNullOrWhiteSpace(config.OfficialExePath))
            return privateClient;

        var officialCfg = config.Clone();
        officialCfg.ExePath = config.OfficialExePath;
        return ClientPatchInspector.Inspect(WorkspaceRoot, officialCfg);
    }

    private LauncherConfig RestoreOfficialStashBeforePrivateLaunch(LauncherConfig config)
    {
        var gameDir = TryGetGameDir(config.ExePath);
        if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            return config;

        var restored = OfficialLaunchGuard.RestoreStash(WorkspaceRoot, gameDir);
        if (restored.RestoredCount > 0)
        {
            _logs.Append("launcher", "success",
                $"Auto-restored {restored.RestoredCount} stashed private/EFMI file(s) before Private launch: {string.Join(", ", restored.RestoredFiles)}.");

            if (string.IsNullOrWhiteSpace(config.RemoteConfUrl) &&
                restored.RestoredFiles.Any(static f => string.Equals(f, "lrc_server.txt", StringComparison.OrdinalIgnoreCase)))
            {
                var restoredUrl = LaunchArgsBuilder.ReadLrcServerUrl(gameDir);
                if (LaunchArgsBuilder.IsValidLrcServerUrl(restoredUrl))
                {
                    config.RemoteConfUrl = restoredUrl;
                    config = _configStore.Save(config);
                    EmitEvent("config", config);
                    _logs.Append("launcher", "info", $"Adopted restored lrc_server.txt URL into remoteConfUrl: {restoredUrl}");
                }
            }

            EmitEvent("mods", ListModsForConfig(config));
        }

        return config;
    }

    private void LogVersionDriftWarningIfNeeded(ClientInspectionSnapshot client)
    {
        if (!string.IsNullOrWhiteSpace(client.VersionDriftWarning))
        {
            _logs.Append("patch", "warn", $"[VERSION DRIFT] {client.VersionDriftWarning}");
        }
    }

    private async Task StopAllWorkspaceOverlaysAsync()
    {
        var hadManaged = false;
        lock (_procLock)
        {
            hadManaged = IsProcessAlive(_overlayProcess);
        }

        var workspaceOverlays = FindWorkspaceOverlayProcesses();
        if (!hadManaged && workspaceOverlays.Count == 0)
            return;

        await StopManagedOverlayAsync();
        foreach (var proc in workspaceOverlays)
        {
            await TerminateProcessSafelyAsync(proc);
        }

        var survivors = FindWorkspaceOverlayProcesses();
        if (survivors.Count > 0)
        {
            var pids = string.Join(", ", survivors.Select(p => TryGetProcessId(p)?.ToString() ?? "?"));
            foreach (var s in survivors) s.Dispose();
            throw new InvalidOperationException($"Failed to stop Endfield.Overlay (still running PID: {pids}).");
        }

        _logs.Append("overlay", "info", "Official guardrail: stopped Endfield.Overlay.");
    }

    private LauncherConfig ReconcileLrcServerFileBeforeLaunch(LauncherConfig config, string? gameDir)
    {
        if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            return config;

        var desired = (config.RemoteConfUrl ?? "").Trim();
        var lrcPath = Path.Combine(gameDir, "lrc_server.txt");
        var readOk = LaunchArgsBuilder.TryReadLrcServerUrl(gameDir, out var actual, out var readFailed);

        if (!string.IsNullOrEmpty(desired))
        {
            if (!File.Exists(lrcPath) || readFailed || !string.Equals(actual, desired, StringComparison.Ordinal))
            {
                LaunchArgsBuilder.SyncLrcServerFile(gameDir, desired, removeWhenEmpty: false);
                _logs.Append("launcher", "info", $"Synced lrc_server.txt -> {desired}");
            }
        }
        else if (File.Exists(lrcPath))
        {
            if (readFailed)
            {
                _logs.Append("launcher", "warn",
                    $"Could not read existing lrc_server.txt at '{lrcPath}' (file locked or inaccessible); preserving file untouched.");
            }
            else if (readOk && LaunchArgsBuilder.IsValidLrcServerUrl(actual))
            {
                config.RemoteConfUrl = actual;
                config = _configStore.Save(config);
                EmitEvent("config", config);
                _logs.Append("launcher", "info", $"Preserved existing lrc_server.txt URL and adopted into remoteConfUrl: {actual}");
            }
            else if (readOk)
            {
                LaunchArgsBuilder.SyncLrcServerFile(gameDir, "", removeWhenEmpty: true);
                _logs.Append("launcher", "info", "Removed empty/invalid lrc_server.txt (remoteConfUrl is empty).");
            }
        }

        return config;
    }

    private async Task ApplyPatchCoreAsync(string exePath, string region, bool force)
    {
        var patchRes = ClientPatchInspector.ResolvePatchDll(WorkspaceRoot);
        if (!patchRes.Exists)
        {
            if (patchRes.IsLfsPointer)
            {
                throw new InvalidOperationException(
                    "prebuilt/gfsdk.dll is a Git LFS pointer (not pulled yet). Run 'git lfs pull' (or click Pull Git LFS in Onboarding) or build with scripts/setup.ps1.");
            }
            throw new FileNotFoundException(
                "No valid gfsdk.dll patch found (checked client/zig-out/bin/gfsdk.dll and prebuilt/gfsdk.dll with PE 'MZ' + gfsdk.meta.json SHA-256 verification). Pull Git LFS or run Rebuild All.");
        }

        var gameDir = TryGetGameDir(exePath);
        if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
        {
            var sdk = ClientPatchInspector.FindSdkDll(gameDir, region);
            if (sdk is not null)
            {
                var targetDll = sdk.Value.FullPath;
                var backupDll = targetDll + ".bak";
                if (ClientPatchInspector.PathEscapesRootViaReparse(targetDll, gameDir) ||
                    ClientPatchInspector.PathEscapesRootViaReparse(backupDll, gameDir))
                {
                    throw new UnauthorizedAccessException(
                        $"Refusing to patch '{targetDll}': path escapes game directory '{gameDir}' via junction/symlink.");
                }
            }
        }

        var scriptPath = Path.Combine(WorkspaceRoot, "scripts", "setup-pc.ps1");
        var args = new List<string>
        {
            "-ExePath", exePath,
            "-Region", LauncherConfig.NormalizeRegion(region),
        };
        if (force)
            args.Add("-Force");

        _logs.Append("patch", "info", $"Deploying LR/C patch DLL ({patchRes.Source}: {patchRes.Path}) to {exePath} (Region={region}, Force={force})...");
        var runResult = await RunPowerShellScriptDetailedAsync(scriptPath, args, "patch");
        if (runResult.ExitCode != 0)
            throw new InvalidOperationException(FormatScriptFailure("setup-pc.ps1", runResult));
    }

    private async Task EnsureServerRunningAsync(LauncherConfig config, bool requireVerifiedAdmin = false)
    {
        var gameEp = LaunchArgsBuilder.ParseHostPort(config.GameAddr);
        var confEp = LaunchArgsBuilder.ParseHostPort(config.ConfAddr);
        var adminEp = LaunchArgsBuilder.ParseHostPort(config.AdminAddr);

        lock (_procLock)
        {
            if (_serverProcess is { HasExited: false })
            {
                _logs.Append("server", "info", $"Endfield.Server is already running (PID {_serverProcess.Id}).");
                return;
            }
        }

        var confListening = await IsTcpPortListeningAsync(confEp.Host, confEp.Port, timeoutMs: 250);
        var gameListening = await IsTcpPortListeningAsync(gameEp.Host, gameEp.Port, timeoutMs: 250);
        var adminListening = !config.NoAdmin && await IsTcpPortListeningAsync(adminEp.Host, adminEp.Port, timeoutMs: 250);

        if (confListening && gameListening &&
            await ProbeEndfieldServerHealthAsync(confEp.Host, confEp.Port, gameEp.Port, timeoutMs: 500))
        {
            _logs.Append("server", "warn", $"Verified external Endfield.Server already listening on {config.ConfAddr} / {config.GameAddr}; reusing active instance.");
            if (!config.NoAdmin)
            {
                var adminServing = adminListening &&
                                   await ProbeEndfieldAdminStatusAsync(adminEp.Host, adminEp.Port, gameEp.Port, timeoutMs: 1000);
                if (!adminServing)
                {
                    var detail = adminListening
                        ? $"port {config.AdminAddr} is occupied, but /api/admin/status did not match the external Endfield.Server on game port {gameEp.Port}"
                        : $"configured AdminAddr ({config.AdminAddr}) is not listening";
                    _logs.Append(
                        "server",
                        "warn",
                        $"External Endfield.Server Admin port mismatch: {detail}. Update AdminAddr in Network settings (or restart external server without --no-admin) for Web GM Console and Overlay Trainer.");
                    if (requireVerifiedAdmin)
                    {
                        throw new InvalidOperationException(
                            $"External Endfield.Server Web Admin verification failed: {detail}. Refusing to open an unverified endpoint.");
                    }
                }
            }
            return;
        }

        if (confListening || gameListening || adminListening)
        {
            var occupied = new List<string>();
            if (confListening) occupied.Add($"Conf ({config.ConfAddr})");
            if (gameListening) occupied.Add($"Game ({config.GameAddr})");
            if (adminListening) occupied.Add($"Admin ({config.AdminAddr})");
            throw new InvalidOperationException(
                $"Port conflict detected on {string.Join(", ", occupied)} (not a healthy Endfield.Server). Free the port or update Network settings.");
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
            if (_configStore.TryLoadReadOnly(out var latestCfg, out _) && latestCfg is not null)
                _ = PushStatusAsync(latestCfg);
        };

        if (!proc.Start())
        {
            proc.Dispose();
            throw new InvalidOperationException("Failed to start dotnet Endfield.Server.dll.");
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        var adminUrl = config.NoAdmin ? null : LaunchArgsBuilder.BuildAdminHttpUrl(config.AdminAddr);
        lock (_procLock)
        {
            _serverProcess = proc;
            _managedServerAdminUrl = adminUrl;
        }

        _logs.Append("server", "info", $"Started Endfield.Server (PID {proc.Id}); waiting for HTTP /health ({config.ConfAddr}) & TCP ({config.GameAddr})...");

        var deadline = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < deadline)
        {
            if (_shutdownCts.IsCancellationRequested)
            {
                await StopManagedServerAsync();
                throw new OperationCanceledException("Launcher is shutting down.");
            }

            if (proc.HasExited)
            {
                lock (_procLock)
                {
                    if (ReferenceEquals(_serverProcess, proc))
                    {
                        _serverProcess = null;
                        _managedServerAdminUrl = null;
                    }
                }
                var exitCode = proc.ExitCode;
                proc.Dispose();
                throw new InvalidOperationException($"Endfield.Server exited prematurely with code {exitCode}. Check Logs tab for details.");
            }

            var gameUp = await IsTcpPortListeningAsync(gameEp.Host, gameEp.Port, timeoutMs: 250);
            var healthUp = gameUp && await ProbeEndfieldServerHealthAsync(confEp.Host, confEp.Port, gameEp.Port, timeoutMs: 350);
            var adminUp = config.NoAdmin || (healthUp && await ProbeEndfieldAdminStatusAsync(adminEp.Host, adminEp.Port, gameEp.Port, timeoutMs: 400));
            if (gameUp && healthUp && adminUp)
            {
                _logs.Append("server", "success", $"Endfield.Server ready on conf={config.ConfAddr}, game={config.GameAddr}.");
                return;
            }

            await Task.Delay(200);
        }

        _logs.Append("server", "error", $"Timed out waiting for Endfield.Server readiness after 25s; cleaning up started process (PID {TryGetProcessId(proc)?.ToString() ?? "?"}).");
        await StopManagedServerAsync();
        throw new TimeoutException($"Timed out waiting for Endfield.Server readiness on {config.ConfAddr} / {config.GameAddr} after 25s.");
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

        using var proc = StartGameProcess(config.ExePath, plan.Args);
        var pid = TryGetProcessId(proc);
        var pidText = pid.HasValue ? $"PID {pid.Value}" : "started";
        var argsSummary = plan.Args.Count == 0 ? "(default)" : string.Join(' ', plan.Args);
        _logs.Append("launcher", "success", $"Launched Endfield.exe ({pidText}) args={argsSummary} [{plan.Reason}]");
        return plan;
    }

    private Process StartGameProcess(string exePath, IReadOnlyList<string> effectiveArgs)
    {
        var psi = LaunchArgsBuilder.BuildGameStartInfo(exePath, effectiveArgs, runAsAdmin: false);
        return StartUacAwareProcess(
            psi,
            retryFactory: () => LaunchArgsBuilder.BuildGameStartInfo(exePath, effectiveArgs, runAsAdmin: true),
            displayName: "Endfield.exe",
            logSource: "launcher",
            cancelledMessage: LaunchArgsBuilder.GameUacCancelledMessage);
    }

    private Process StartUacAwareProcess(
        ProcessStartInfo initialPsi,
        Func<ProcessStartInfo> retryFactory,
        string displayName,
        string logSource,
        string cancelledMessage)
    {
        try
        {
            return Process.Start(initialPsi)
                ?? throw new InvalidOperationException($"Failed to start {displayName}.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == LaunchArgsBuilder.Win32ErrorElevationRequired)
        {
            _logs.Append(logSource, "info", $"{displayName} requires administrator elevation (Error 740); retrying via UAC runas...");
            try
            {
                var elevatedPsi = retryFactory();
                return Process.Start(elevatedPsi)
                    ?? throw new InvalidOperationException($"Failed to start elevated {displayName}.");
            }
            catch (Win32Exception ex2) when (ex2.NativeErrorCode == LaunchArgsBuilder.Win32ErrorCancelled)
            {
                _logs.Append(logSource, "warn", cancelledMessage);
                throw new OperationCanceledException(cancelledMessage, ex2);
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == LaunchArgsBuilder.Win32ErrorCancelled)
        {
            _logs.Append(logSource, "warn", cancelledMessage);
            throw new OperationCanceledException(cancelledMessage, ex);
        }
    }

    private async Task EnsureOverlayRunningAsync(LauncherConfig config)
    {
        lock (_procLock)
        {
            if (IsProcessAlive(_overlayProcess))
            {
                var runningPid = TryGetProcessId(_overlayProcess);
                _logs.Append("overlay", "info", $"Endfield.Overlay already running (PID {runningPid?.ToString() ?? "?"}).");
                return;
            }
        }

        var existing = FindWorkspaceOverlayProcesses();
        if (existing.Count > 0)
        {
            var pid = TryGetProcessId(existing[0]);
            foreach (var p in existing) p.Dispose();
            _logs.Append("overlay", "info", $"Endfield.Overlay already running (PID {pid?.ToString() ?? "?"}).");
            return;
        }

        var foreignOverlayCount = CountForeignOverlayProcesses();
        if (foreignOverlayCount > 0)
        {
            _logs.Append("overlay", "warn", $"Detected {foreignOverlayCount} external Endfield.Overlay process(es) from another directory; leaving them untouched.");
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
        var psi = LaunchArgsBuilder.BuildOverlayStartInfo(overlayExe, overlayArgs, runAsAdmin: false);
        var proc = StartUacAwareProcess(
            psi,
            retryFactory: () => LaunchArgsBuilder.BuildOverlayStartInfo(overlayExe, overlayArgs, runAsAdmin: true),
            displayName: "Endfield.Overlay.exe",
            logSource: "overlay",
            cancelledMessage: LaunchArgsBuilder.OverlayUacCancelledMessage);

        lock (_procLock)
        {
            _overlayProcess = proc;
        }

        var startedPid = TryGetProcessId(proc);
        _logs.Append("overlay", "success", $"Started Endfield.Overlay (PID {startedPid?.ToString() ?? "?"}, {string.Join(' ', overlayArgs)}).");
    }

    private async Task StopManagedServerAsync()
    {
        Process? proc;
        string? adminUrl;
        lock (_procLock)
        {
            proc = _serverProcess;
            adminUrl = _managedServerAdminUrl;
            _serverProcess = null;
            _managedServerAdminUrl = null;
        }

        if (proc is null)
            return;

        try
        {
            if (!proc.HasExited)
            {
                if (!string.IsNullOrWhiteSpace(adminUrl))
                {
                    var shutdownEndpoint = $"{adminUrl.TrimEnd('/')}/api/admin/shutdown";
                    _logs.Append("server", "info", $"Requesting graceful server shutdown via {shutdownEndpoint}...");
                    try
                    {
                        using var httpCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        using var req = new HttpRequestMessage(HttpMethod.Post, shutdownEndpoint);
                        using var resp = await ProbeHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, httpCts.Token);
                    }
                    catch
                    {
                        // Server may close the HTTP connection while shutting down, or Admin endpoint may not respond yet
                    }

                    using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try
                    {
                        await proc.WaitForExitAsync(exitCts.Token);
                    }
                    catch
                    {
                        // Fall through to check HasExited below
                    }

                    if (proc.HasExited)
                    {
                        _logs.Append("server", "success", "Endfield.Server stopped gracefully (online sessions saved).");
                        return;
                    }

                    _logs.Append("server", "warn", "Graceful server shutdown timed out after 3s; falling back to forced termination (unsaved session state may be lost).");
                }
                else
                {
                    _logs.Append("server", "warn", "Admin HTTP endpoint disabled (--no-admin); forcing Endfield.Server process tree termination.");
                }
            }

            await TerminateProcessSafelyAsync(proc);
            proc = null;
        }
        finally
        {
            proc?.Dispose();
        }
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

    private async Task TerminateTrackedHiddenProcessesAsync()
    {
        List<Process> snapshot;
        lock (_procLock)
        {
            snapshot = [.. _activeHiddenProcesses];
        }

        foreach (var proc in snapshot)
        {
            try
            {
                if (!proc.HasExited)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try { await proc.WaitForExitAsync(cts.Token); } catch { }
                }
            }
            catch
            {
                // Process may already have exited or been disposed
            }
        }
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
        if (_configStore.TryLoadReadOnly(out var startCfg, out _) && startCfg is not null)
            await PushStatusAsync(startCfg);
        try
        {
            return await work();
        }
        finally
        {
            _busy = false;
            _busyTask = null;
            _taskGate.Release();
            if (_configStore.TryLoadReadOnly(out var endCfg, out _) && endCfg is not null)
                await PushStatusAsync(endCfg);
        }
    }

    private readonly record struct ProcessRunResult(int ExitCode, string ErrorSummary);

    private static string FormatScriptFailure(string scriptName, ProcessRunResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.ErrorSummary))
            return result.ErrorSummary;
        return $"{scriptName} exited with code {result.ExitCode}.";
    }

    private async Task<int> RunPowerShellScriptAsync(string scriptPath, IReadOnlyList<string> scriptArgs, string logSource) =>
        (await RunPowerShellScriptDetailedAsync(scriptPath, scriptArgs, logSource)).ExitCode;

    private Task<ProcessRunResult> RunPowerShellScriptDetailedAsync(string scriptPath, IReadOnlyList<string> scriptArgs, string logSource)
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

        return RunHiddenProcessDetailedAsync("powershell.exe", args, WorkspaceRoot, logSource);
    }

    private async Task<int> RunHiddenProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        string logSource) =>
        (await RunHiddenProcessDetailedAsync(fileName, arguments, workingDirectory, logSource)).ExitCode;

    private async Task<ProcessRunResult> RunHiddenProcessDetailedAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        string logSource)
    {
        if (_disposed || _shutdownCts.IsCancellationRequested)
            throw new OperationCanceledException("Launcher is shutting down.");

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

        var errLines = new List<string>();
        var errLock = new object();

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logs.Append(logSource, LauncherLogBuffer.InferLevelFromLine(e.Data, isStderr: false), e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
            {
                _logs.Append(logSource, LauncherLogBuffer.InferLevelFromLine(e.Data, isStderr: true), e.Data);
                lock (errLock)
                {
                    if (errLines.Count < 8)
                        errLines.Add(e.Data.Trim());
                }
            }
        };

        if (!proc.Start())
            throw new InvalidOperationException($"Failed to start process: {fileName}");

        lock (_procLock)
        {
            _activeHiddenProcesses.Add(proc);
        }

        try
        {
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            await proc.WaitForExitAsync(_shutdownCts.Token);
            string summary;
            lock (errLock)
            {
                summary = string.Join(" ", errLines.Where(static l =>
                    !string.IsNullOrWhiteSpace(l) &&
                    !l.StartsWith("At ", StringComparison.OrdinalIgnoreCase) &&
                    !l.StartsWith("+ ", StringComparison.Ordinal) &&
                    !l.StartsWith("CategoryInfo", StringComparison.OrdinalIgnoreCase) &&
                    !l.StartsWith("FullyQualifiedErrorId", StringComparison.OrdinalIgnoreCase)));
                if (string.IsNullOrWhiteSpace(summary) && errLines.Count > 0)
                    summary = errLines[0];
            }
            return new ProcessRunResult(proc.ExitCode, summary);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { }
            using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { await proc.WaitForExitAsync(waitCts.Token); } catch { }
            throw;
        }
        finally
        {
            lock (_procLock)
            {
                _activeHiddenProcesses.Remove(proc);
            }
        }
    }

    private async Task MonitorLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
        try
        {
            while (await timer.WaitForNextTickAsync(_monitorCts.Token))
            {
                if (_configStore.TryLoadReadOnly(out var cfg, out _) && cfg is not null)
                    await PushStatusAsync(cfg);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private async Task PushStatusAsync(LauncherConfig config, bool includeConfig = false)
    {
        if (_disposed)
            return;

        try
        {
            var processes = await CaptureProcessStatusAsync(config);
            var client = ClientPatchInspector.Inspect(WorkspaceRoot, config);
            var workspace = CaptureWorkspaceBuild(config);
            if (includeConfig)
                EmitEvent("status", new { config, processes, client, workspace });
            else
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
        var (adminHost, adminPort) = TryParseEndpoint(config.AdminAddr, "127.0.0.1", 10088);

        var localListeners = LaunchArgsBuilder.GetActiveLocalTcpListeners();
        var confTask = IsTcpPortListeningAsync(confHost, confPort, 180, localListeners);
        var gameTask = IsTcpPortListeningAsync(gameHost, gamePort, 180, localListeners);
        var adminTask = config.NoAdmin
            ? Task.FromResult(false)
            : IsTcpPortListeningAsync(adminHost, adminPort, 180, localListeners);
        var bridgeTask = IsTcpPortListeningAsync("127.0.0.1", BridgeTcpPort, 120, localListeners);

        await Task.WhenAll(confTask, gameTask, adminTask, bridgeTask);

        int? serverPid = null;
        var serverManaged = false;
        var serverExternal = false;
        var portConflict = false;
        var portConflictDetail = "";

        lock (_procLock)
        {
            if (_serverProcess is { HasExited: false })
            {
                serverManaged = true;
                serverPid = _serverProcess.Id;
            }
        }

        if (!serverManaged)
        {
            if (confTask.Result && gameTask.Result &&
                await ProbeEndfieldServerHealthAsync(confHost, confPort, gamePort, timeoutMs: 350))
            {
                serverExternal = true;
            }
            else if (confTask.Result || gameTask.Result || (!config.NoAdmin && adminTask.Result))
            {
                portConflict = true;
                var occupied = new List<string>();
                if (confTask.Result) occupied.Add($"Conf {config.ConfAddr}");
                if (gameTask.Result) occupied.Add($"Game {config.GameAddr}");
                if (!config.NoAdmin && adminTask.Result) occupied.Add($"Admin {config.AdminAddr}");
                portConflictDetail = string.Join(", ", occupied);
            }
        }

        var serverRunning = serverManaged || serverExternal;

        var gamePid = FindFirstProcessId("Endfield");
        int? overlayPid = null;
        var overlayManaged = false;
        lock (_procLock)
        {
            if (IsProcessAlive(_overlayProcess))
            {
                overlayPid = TryGetProcessId(_overlayProcess);
                overlayManaged = overlayPid.HasValue;
            }
        }
        if (!overlayPid.HasValue)
        {
            var workspaceOverlays = FindWorkspaceOverlayProcesses();
            if (workspaceOverlays.Count > 0)
            {
                overlayPid = TryGetProcessId(workspaceOverlays[0]);
                foreach (var p in workspaceOverlays) p.Dispose();
            }
        }

        return new ProcessStatusSnapshot
        {
            ServerRunning = serverRunning,
            ServerManaged = serverManaged,
            ServerExternal = serverExternal,
            ServerPid = serverPid,
            ConfListening = confTask.Result,
            GameListening = gameTask.Result,
            AdminListening = adminTask.Result,
            PortConflict = portConflict,
            PortConflictDetail = portConflictDetail,
            ConfAddr = config.ConfAddr,
            GameAddr = config.GameAddr,
            AdminAddr = config.AdminAddr,
            AdminUrl = $"http://{LaunchArgsBuilder.FormatUrlHost(adminHost)}:{adminPort}",
            GameRunning = gamePid.HasValue,
            GamePid = gamePid,
            OverlayRunning = overlayPid.HasValue,
            OverlayManaged = overlayManaged,
            OverlayPid = overlayPid,
            BridgeConnected = bridgeTask.Result,
            Busy = _busy,
            BusyTask = _busyTask,
        };
    }

    private WorkspaceBuildSnapshot CaptureWorkspaceBuild(LauncherConfig? config = null, bool forceRefreshTools = false)
    {
        var serverDll = GetServerDllPath();
        var overlayExe = GetOverlayExePath();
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

        var patchRes = ClientPatchInspector.ResolvePatchDll(WorkspaceRoot);
        var assetsReady = File.Exists(charTable);
        var mediaLfsCount = OfficialLaunchGuard.ScanMediaLfsPointers(ResolveUiDir());
        var mediaHasLfs = mediaLfsCount > 0;
        var gitLfsAvailable = OfficialLaunchGuard.IsGitLfsAvailable(forceRefreshTools);
        var dotnetAvailable = OfficialLaunchGuard.IsDotnetAvailable(forceRefreshTools);
        var (detectedOfficialExe, detectedOfficialLauncher) = OfficialLaunchGuard.DetectOfficialPaths(forceRefreshTools);

        var exeExists = config is not null &&
                        !string.IsNullOrWhiteSpace(config.ExePath) &&
                        File.Exists(config.ExePath);
        var onboardingNeedsAttention =
            !exeExists ||
            !patchRes.Exists ||
            patchRes.PrebuiltIsLfsPointer ||
            !serverExists ||
            !assetsReady ||
            mediaHasLfs;

        return new WorkspaceBuildSnapshot
        {
            RootDir = WorkspaceRoot,
            ServerDllExists = serverExists,
            ServerDllBuiltUtc = serverBuiltUtc,
            ServerDllVersion = serverVersion,
            OverlayExeExists = File.Exists(overlayExe),
            PatchDllExists = patchRes.Exists,
            PatchDllSha256 = patchRes.Sha256,
            PatchDllSource = patchRes.Source,
            PrebuiltDllExists = patchRes.PrebuiltExists,
            PrebuiltDllIsLfsPointer = patchRes.PrebuiltIsLfsPointer,
            MediaHasLfsPointers = mediaHasLfs,
            MediaLfsPointerCount = mediaLfsCount,
            GitLfsAvailable = gitLfsAvailable,
            DotnetAvailable = dotnetAvailable,
            DetectedOfficialExePath = detectedOfficialExe,
            DetectedOfficialLauncherPath = detectedOfficialLauncher,
            OnboardingNeedsAttention = onboardingNeedsAttention,
            AssetsReady = assetsReady,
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

    private static bool IsProcessAlive(Process? proc)
    {
        if (proc is null)
            return false;
        try
        {
            return !proc.HasExited;
        }
        catch (Win32Exception)
        {
            // Elevated child queried from non-elevated host; check by PID existence
            var pid = TryGetProcessId(proc);
            if (!pid.HasValue)
                return false;
            try
            {
                using var probe = Process.GetProcessById(pid.Value);
                return true;
            }
            catch
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
    }

    private static int? TryGetProcessId(Process? proc)
    {
        if (proc is null)
            return null;
        try
        {
            return proc.Id;
        }
        catch
        {
            return null;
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

    private List<Process> FindWorkspaceOverlayProcesses()
    {
        var expectedPath = Path.GetFullPath(GetOverlayExePath());
        var matches = new List<Process>();
        foreach (var p in Process.GetProcessesByName("Endfield.Overlay"))
        {
            var matched = false;
            try
            {
                if (!p.HasExited)
                {
                    var exePath = TryGetProcessExecutablePath(p);
                    if (!string.IsNullOrWhiteSpace(exePath) &&
                        string.Equals(Path.GetFullPath(exePath), expectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(p);
                        matched = true;
                    }
                }
            }
            catch
            {
                // Ignore inaccessible or already-exited processes
            }
            finally
            {
                if (!matched)
                    p.Dispose();
            }
        }
        return matches;
    }

    private int CountForeignOverlayProcesses()
    {
        var expectedPath = Path.GetFullPath(GetOverlayExePath());
        var count = 0;
        foreach (var p in Process.GetProcessesByName("Endfield.Overlay"))
        {
            try
            {
                if (!p.HasExited)
                {
                    var exePath = TryGetProcessExecutablePath(p);
                    if (string.IsNullOrWhiteSpace(exePath) ||
                        !string.Equals(Path.GetFullPath(exePath), expectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        count++;
                    }
                }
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
        return count;
    }

    private static string? TryGetProcessExecutablePath(Process proc)
    {
        try
        {
            var handle = OpenProcess(ProcessQueryLimitedInformation, inheritHandle: false, proc.Id);
            if (handle != nint.Zero)
            {
                try
                {
                    var sb = new StringBuilder(1024);
                    var len = (uint)sb.Capacity;
                    if (QueryFullProcessImageNameW(handle, 0, sb, ref len) && len > 0)
                        return sb.ToString(0, (int)len);
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
        }
        catch
        {
            // Fall through to MainModule
        }

        try
        {
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> ProbeEndfieldServerHealthAsync(
        string confHost,
        int confPort,
        int expectedGamePort,
        int timeoutMs = 450)
    {
        var urlHost = LaunchArgsBuilder.FormatUrlHost(confHost);
        var url = $"http://{urlHost}:{confPort}/health";
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            using var resp = await ProbeHttp.GetAsync(url, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode)
                return false;

            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            var status = GetOptionalString(root, "status");
            var gameAddr = GetOptionalString(root, "game");
            var confAddr = GetOptionalString(root, "conf");
            if (!string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(gameAddr) ||
                string.IsNullOrWhiteSpace(confAddr))
            {
                return false;
            }

            if (expectedGamePort > 0)
            {
                try
                {
                    var (_, reportedGamePort) = LaunchArgsBuilder.ParseHostPort(gameAddr);
                    if (reportedGamePort != expectedGamePort)
                        return false;
                }
                catch
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> ProbeEndfieldAdminStatusAsync(
        string adminHost,
        int adminPort,
        int expectedGamePort = 0,
        int timeoutMs = 1000)
    {
        var urlHost = LaunchArgsBuilder.FormatUrlHost(adminHost);
        var url = $"http://{urlHost}:{adminPort}/api/admin/status";
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            using var resp = await ProbeHttp.GetAsync(url, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode)
                return false;

            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            return LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload(body, expectedGamePort);
        }
        catch
        {
            return false;
        }
    }

    private static bool HasPropertyIgnoreCase(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return false;
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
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

    private static Task<bool> IsTcpPortListeningAsync(
        string host,
        int port,
        int timeoutMs = 200,
        IPEndPoint[]? cachedLocalListeners = null) =>
        LaunchArgsBuilder.IsTcpPortListeningAsync(host, port, timeoutMs, cachedLocalListeners);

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
