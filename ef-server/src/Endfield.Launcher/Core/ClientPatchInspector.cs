using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Endfield.Launcher.Core;

public static class ClientPatchInspector
{
    private static readonly Regex OfficialDirRegex = new(
        @"Hypergryph Launcher[\\/]+games[\\/]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static ClientInspectionSnapshot Inspect(
        string workspaceRoot,
        LauncherConfig config,
        string? builtPatchDllPath = null,
        string? clientStateJsonPath = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var root = string.IsNullOrWhiteSpace(workspaceRoot) ? "" : Path.GetFullPath(workspaceRoot);
        var patchDll = !string.IsNullOrWhiteSpace(builtPatchDllPath)
            ? builtPatchDllPath
            : string.IsNullOrEmpty(root) ? "" : Path.Combine(root, "client", "zig-out", "bin", "gfsdk.dll");
        var statePath = !string.IsNullOrWhiteSpace(clientStateJsonPath)
            ? clientStateJsonPath
            : string.IsNullOrEmpty(root) ? "" : Path.Combine(root, ".local", "client_state.json");

        var (clientVer, resVer) = ReadClientVersionConfig(root);
        var builtSha = !string.IsNullOrEmpty(patchDll) && File.Exists(patchDll)
            ? ComputeFileSha256(patchDll)
            : "";

        var exePath = (config.ExePath ?? "").Trim();
        var exeExists = !string.IsNullOrEmpty(exePath) && File.Exists(exePath);
        var gameDir = !string.IsNullOrEmpty(exePath)
            ? Path.GetDirectoryName(Path.GetFullPath(exePath)) ?? ""
            : "";

        var efmi = EfmiModManager.InspectEfmi(config.EfmiDir, gameDir);
        var launchPlan = LaunchArgsBuilder.BuildGameArgs(config, efmi.EfmiDetected);

        var snapshot = new ClientInspectionSnapshot
        {
            ExePath = exePath,
            ExeExists = exeExists,
            GameDir = gameDir,
            BuiltPatchSha256 = builtSha,
            IsOfficialDir = !string.IsNullOrEmpty(exePath) && IsOfficialGamePath(exePath),
            HasD3d11 = efmi.HasD3d11,
            HasD3dxIni = efmi.HasD3dxIni,
            EfmiDetected = efmi.EfmiDetected,
            EfmiDir = efmi.EfmiDir,
            EfmiModsDir = efmi.ModsDir,
            EffectiveRenderer = launchPlan.EffectiveRenderer,
            EffectiveGameArgs = launchPlan.Args,
            ClientVersion = clientVer,
            ResVersion = resVer,
            CustomServerUrl = LaunchArgsBuilder.ReadLrcServerUrl(gameDir),
            PatchState = "missing",
        };

        if (!exeExists || string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            return snapshot;

        var sdk = FindSdkDll(gameDir, config.Region);
        if (sdk is null)
            return snapshot;

        snapshot.Region = sdk.Value.Region;
        snapshot.DllName = sdk.Value.DllName;
        snapshot.TargetDllPath = sdk.Value.FullPath;
        snapshot.BackupDllPath = sdk.Value.FullPath + ".bak";
        snapshot.HasBackup = File.Exists(snapshot.BackupDllPath);
        snapshot.CurrentDllSha256 = ComputeFileSha256(snapshot.TargetDllPath);

        var savedState = TryReadClientState(statePath);
        if (snapshot.HasBackup)
        {
            snapshot.OriginalSha256 = ComputeFileSha256(snapshot.BackupDllPath);
        }
        else if (savedState is not null &&
                 string.Equals(savedState.TargetDllPath, snapshot.TargetDllPath, StringComparison.OrdinalIgnoreCase))
        {
            snapshot.OriginalSha256 = savedState.OriginalSha256;
        }

        snapshot.PatchState = ClassifyPatchState(
            snapshot.CurrentDllSha256,
            snapshot.OriginalSha256,
            snapshot.BuiltPatchSha256,
            snapshot.HasBackup,
            savedState is not null &&
            string.Equals(savedState.TargetDllPath, snapshot.TargetDllPath, StringComparison.OrdinalIgnoreCase)
                ? savedState.PatchedSha256
                : "");

        return snapshot;
    }

    public static string ClassifyPatchState(
        string currentDllSha256,
        string originalSha256,
        string builtPatchSha256,
        bool hasBackup,
        string savedPatchedSha256 = "")
    {
        if (string.IsNullOrWhiteSpace(currentDllSha256))
            return "missing";

        var hasBuilt = !string.IsNullOrWhiteSpace(builtPatchSha256);
        var matchesBuilt = hasBuilt && currentDllSha256.Equals(builtPatchSha256, StringComparison.OrdinalIgnoreCase);

        if (matchesBuilt)
            return "patched";

        if (hasBackup)
        {
            var matchesOriginal = !string.IsNullOrWhiteSpace(originalSha256) &&
                                  currentDllSha256.Equals(originalSha256, StringComparison.OrdinalIgnoreCase);
            if (matchesOriginal)
                return "unpatched";

            if (hasBuilt)
                return "stale";

            if (!string.IsNullOrWhiteSpace(savedPatchedSha256) &&
                currentDllSha256.Equals(savedPatchedSha256, StringComparison.OrdinalIgnoreCase))
            {
                return "patched";
            }

            return "stale";
        }

        return "unpatched";
    }

    public static bool IsOfficialGamePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && OfficialDirRegex.IsMatch(path);

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }

    public static (string Region, string DllName, string FullPath)? FindSdkDll(string gameDir, string? preferredRegion = "Auto")
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return null;

        var region = LauncherConfig.NormalizeRegion(preferredRegion);
        var targets = region switch
        {
            "CN" => new[] { "hgsdk.dll" },
            "Global" => new[] { "gfsdk.dll" },
            _ => new[] { "hgsdk.dll", "gfsdk.dll" },
        };

        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddIfExists(string candidate)
        {
            if (File.Exists(candidate))
            {
                var full = Path.GetFullPath(candidate);
                if (seen.Add(full))
                    found.Add(full);
            }
        }

        // 1. Top-level game directory
        foreach (var name in targets)
            AddIfExists(Path.Combine(gameDir, name));

        // 2. Standard Unity *_Data\Plugins\x86_64
        try
        {
            foreach (var dataDir in Directory.EnumerateDirectories(gameDir, "*_Data", SearchOption.TopDirectoryOnly))
            {
                foreach (var name in targets)
                    AddIfExists(Path.Combine(dataDir, "Plugins", "x86_64", name));
            }
        }
        catch
        {
            // Ignore enumeration issues
        }

        // 3. Fallback search up to depth 4
        if (found.Count == 0)
        {
            SearchRecursiveLimited(gameDir, targets, maxDepth: 4, AddIfExists);
        }

        if (found.Count == 0)
            return null;

        var cn = found.FirstOrDefault(static p => Path.GetFileName(p).Equals("hgsdk.dll", StringComparison.OrdinalIgnoreCase));
        var global = found.FirstOrDefault(static p => Path.GetFileName(p).Equals("gfsdk.dll", StringComparison.OrdinalIgnoreCase));

        if (region == "CN")
            return cn is null ? null : ("CN", "hgsdk.dll", cn);
        if (region == "Global")
            return global is null ? null : ("Global", "gfsdk.dll", global);

        if (cn is not null)
            return ("CN", "hgsdk.dll", cn);
        if (global is not null)
            return ("Global", "gfsdk.dll", global);
        return null;
    }

    private static void SearchRecursiveLimited(string rootDir, string[] fileNames, int maxDepth, Action<string> onMatch)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));

        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            foreach (var name in fileNames)
                onMatch(Path.Combine(dir, name));

            if (depth >= maxDepth)
                continue;

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    queue.Enqueue((sub, depth + 1));
            }
            catch
            {
                // Ignore inaccessible dirs
            }
        }
    }

    private static (string ClientVersion, string ResVersion) ReadClientVersionConfig(string workspaceRoot)
    {
        if (string.IsNullOrEmpty(workspaceRoot))
            return ("1.7.2", "");

        var path = Path.Combine(workspaceRoot, "ef-server", "assets", "configs", "ClientVersion.json");
        if (!File.Exists(path))
            return ("1.7.2", "");

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = doc.RootElement;
            var cv = root.TryGetProperty("clientVersion", out var cvEl) && cvEl.ValueKind == JsonValueKind.String
                ? cvEl.GetString() ?? "1.7.2"
                : "1.7.2";
            var rv = root.TryGetProperty("resVersion", out var rvEl) && rvEl.ValueKind == JsonValueKind.String
                ? rvEl.GetString() ?? ""
                : "";
            return (cv, rv);
        }
        catch
        {
            return ("1.7.2", "");
        }
    }

    private sealed class SavedClientState
    {
        public string TargetDllPath { get; set; } = "";
        public string OriginalSha256 { get; set; } = "";
        public string PatchedSha256 { get; set; } = "";
    }

    private static SavedClientState? TryReadClientState(string statePath)
    {
        if (string.IsNullOrWhiteSpace(statePath) || !File.Exists(statePath))
            return null;

        try
        {
            return JsonSerializer.Deserialize<SavedClientState>(
                File.ReadAllText(statePath, Encoding.UTF8),
                LauncherConfigStore.JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
