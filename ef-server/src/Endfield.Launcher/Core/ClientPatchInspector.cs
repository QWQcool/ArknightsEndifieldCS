using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Endfield.Launcher.Core;

public enum PrebuiltMetaStatus
{
    Missing,
    Valid,
    Invalid,
}

public readonly record struct PrebuiltMetaInfo(
    PrebuiltMetaStatus Status,
    string Sha256,
    string ErrorReason = "");

public static class ClientPatchInspector
{
    public const string GitLfsPointerHeader = "version https://git-lfs.github.com/spec/v1";
    private const long MaxGitLfsPointerBytes = 1024;

    private static readonly Regex OfficialDirRegex = new(
        @"Hypergryph Launcher[\\/]+games[\\/]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsGitLfsPointerFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            var info = new FileInfo(filePath);
            if (info.Length <= 0 || info.Length > MaxGitLfsPointerBytes)
                return false;

            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var firstLine = reader.ReadLine();
            if (string.IsNullOrEmpty(firstLine))
                return false;

            return firstLine.TrimStart('\uFEFF').StartsWith(GitLfsPointerHeader, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static bool HasValidPeMzHeader(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        int[] retryDelaysMs = [40, 80, 150];
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                Span<byte> header = stackalloc byte[2];
                var read = stream.ReadAtLeast(header, minimumBytes: 2, throwOnEndOfStream: false);
                return read >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z';
            }
            catch (Exception ex) when (
                (ex is IOException and not FileNotFoundException and not DirectoryNotFoundException
                 || ex is UnauthorizedAccessException) &&
                attempt < retryDelaysMs.Length)
            {
                Thread.Sleep(retryDelaysMs[attempt]);
            }
            catch
            {
                return false;
            }
        }
    }

    private static bool IsValidSha256Hex(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 64)
            return false;

        foreach (var ch in value)
        {
            if (!((ch >= '0' && ch <= '9') ||
                  (ch >= 'a' && ch <= 'f') ||
                  (ch >= 'A' && ch <= 'F')))
            {
                return false;
            }
        }

        return true;
    }

    public static PrebuiltMetaInfo InspectPrebuiltMeta(string? workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
            return new PrebuiltMetaInfo(PrebuiltMetaStatus.Missing, "");

        var metaPath = Path.Combine(Path.GetFullPath(workspaceRoot), "prebuilt", "gfsdk.meta.json");
        if (!File.Exists(metaPath))
            return new PrebuiltMetaInfo(PrebuiltMetaStatus.Missing, "");

        try
        {
            var raw = File.ReadAllText(metaPath, Encoding.UTF8);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new PrebuiltMetaInfo(PrebuiltMetaStatus.Invalid, "", "prebuilt/gfsdk.meta.json root is not a JSON object");

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("sha256", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.String)
                        return new PrebuiltMetaInfo(PrebuiltMetaStatus.Invalid, "", "prebuilt/gfsdk.meta.json 'sha256' is not a string");

                    var sha = (prop.Value.GetString() ?? "").Trim();
                    if (!IsValidSha256Hex(sha))
                        return new PrebuiltMetaInfo(PrebuiltMetaStatus.Invalid, "", $"prebuilt/gfsdk.meta.json 'sha256' is not a valid 64-character hex SHA-256 ('{sha}')");

                    return new PrebuiltMetaInfo(PrebuiltMetaStatus.Valid, sha.ToUpperInvariant());
                }
            }

            return new PrebuiltMetaInfo(PrebuiltMetaStatus.Invalid, "", "prebuilt/gfsdk.meta.json is missing required 'sha256' field");
        }
        catch (Exception ex)
        {
            return new PrebuiltMetaInfo(PrebuiltMetaStatus.Invalid, "", $"prebuilt/gfsdk.meta.json could not be parsed: {ex.Message}");
        }
    }

    public static string ReadPrebuiltMetaSha256(string? workspaceRoot)
    {
        var meta = InspectPrebuiltMeta(workspaceRoot);
        return meta.Status == PrebuiltMetaStatus.Valid ? meta.Sha256 : "";
    }

    /// <summary>
    /// Returns the actual SHA-256 of any existing, non-LFS-pointer, PE 'MZ'-valid <c>prebuilt/gfsdk.dll</c>
    /// strictly for historical patch recognition (decoupled from deployment eligibility).
    /// Even when <c>prebuilt/gfsdk.dll</c> mismatches <c>gfsdk.meta.json</c> and cannot be deployed,
    /// its SHA-256 must still be recognized so Official launch never classifies an installed older patch as clean.
    /// </summary>
    public static string TryReadRecognizedPrebuiltSha256(string? workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
            return "";

        var prebuiltPath = Path.Combine(Path.GetFullPath(workspaceRoot), "prebuilt", "gfsdk.dll");
        if (!File.Exists(prebuiltPath) || IsGitLfsPointerFile(prebuiltPath) || !HasValidPeMzHeader(prebuiltPath))
            return "";

        return TryComputeFileSha256(prebuiltPath);
    }

    public static PatchDllResolution ResolvePatchDll(
        string? workspaceRoot,
        string? explicitBuiltPatchDllPath = null)
    {
        var root = string.IsNullOrWhiteSpace(workspaceRoot) ? "" : Path.GetFullPath(workspaceRoot);
        var builtPath = !string.IsNullOrWhiteSpace(explicitBuiltPatchDllPath)
            ? explicitBuiltPatchDllPath
            : string.IsNullOrEmpty(root) ? "" : Path.Combine(root, "client", "zig-out", "bin", "gfsdk.dll");
        var prebuiltPath = string.IsNullOrEmpty(root) ? "" : Path.Combine(root, "prebuilt", "gfsdk.dll");
        var prebuiltMeta = InspectPrebuiltMeta(root);
        var prebuiltMetaSha = prebuiltMeta.Status == PrebuiltMetaStatus.Valid ? prebuiltMeta.Sha256 : "";

        var builtExistsRaw = !string.IsNullOrEmpty(builtPath) && File.Exists(builtPath);
        var builtIsPointer = builtExistsRaw && IsGitLfsPointerFile(builtPath);

        var prebuiltExistsRaw = !string.IsNullOrEmpty(prebuiltPath) && File.Exists(prebuiltPath);
        var prebuiltIsPointer = prebuiltExistsRaw && IsGitLfsPointerFile(prebuiltPath);
        var prebuiltHasMz = prebuiltExistsRaw && !prebuiltIsPointer && HasValidPeMzHeader(prebuiltPath);
        var prebuiltRawSha = prebuiltHasMz ? TryComputeFileSha256(prebuiltPath) : "";
        var prebuiltShaMatchesMeta = !string.IsNullOrEmpty(prebuiltRawSha) && prebuiltMeta.Status switch
        {
            PrebuiltMetaStatus.Missing => true,
            PrebuiltMetaStatus.Valid => prebuiltRawSha.Equals(prebuiltMeta.Sha256, StringComparison.OrdinalIgnoreCase),
            _ => false, // gfsdk.meta.json exists on disk but is malformed/invalid -> reject deployment!
        };
        var prebuiltValid = prebuiltHasMz && prebuiltShaMatchesMeta;
        var prebuiltSha = prebuiltValid ? prebuiltRawSha : "";

        if (builtExistsRaw && !builtIsPointer)
        {
            return new PatchDllResolution
            {
                Source = "built",
                Path = builtPath,
                Sha256 = TryComputeFileSha256(builtPath),
                IsLfsPointer = false,
                PrebuiltExists = prebuiltValid,
                PrebuiltIsLfsPointer = prebuiltIsPointer,
                PrebuiltSha256 = prebuiltSha,
                PrebuiltMetaSha256 = prebuiltMetaSha,
            };
        }

        if (prebuiltValid)
        {
            return new PatchDllResolution
            {
                Source = "prebuilt",
                Path = prebuiltPath,
                Sha256 = prebuiltSha,
                IsLfsPointer = false,
                PrebuiltExists = true,
                PrebuiltIsLfsPointer = false,
                PrebuiltSha256 = prebuiltSha,
                PrebuiltMetaSha256 = prebuiltMetaSha,
            };
        }

        return new PatchDllResolution
        {
            Source = "missing",
            Path = prebuiltIsPointer ? prebuiltPath : (builtIsPointer ? builtPath : ""),
            Sha256 = "",
            IsLfsPointer = prebuiltIsPointer || builtIsPointer,
            PrebuiltExists = false,
            PrebuiltIsLfsPointer = prebuiltIsPointer,
            PrebuiltSha256 = "",
            PrebuiltMetaSha256 = prebuiltMetaSha,
        };
    }

    public static ClientInspectionSnapshot Inspect(
        string workspaceRoot,
        LauncherConfig config,
        string? builtPatchDllPath = null,
        string? clientStateJsonPath = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var root = string.IsNullOrWhiteSpace(workspaceRoot) ? "" : Path.GetFullPath(workspaceRoot);
        var patchRes = ResolvePatchDll(root, builtPatchDllPath);
        var statePath = !string.IsNullOrWhiteSpace(clientStateJsonPath)
            ? clientStateJsonPath
            : string.IsNullOrEmpty(root) ? "" : Path.Combine(root, ".local", "client_state.json");

        var (clientVer, resVer) = ReadClientVersionConfig(root);
        var builtSha = patchRes.Sha256;

        var exePath = (config.ExePath ?? "").Trim();
        var exeExists = !string.IsNullOrEmpty(exePath) && File.Exists(exePath);
        var gameDir = !string.IsNullOrEmpty(exePath)
            ? Path.GetDirectoryName(Path.GetFullPath(exePath)) ?? ""
            : "";

        var efmi = EfmiModManager.InspectEfmi(config.EfmiDir, gameDir);
        var launchPlan = LaunchArgsBuilder.BuildGameArgs(config, efmi.EfmiDetected);
        var officialPaths = OfficialLaunchGuard.ResolveOfficialPaths(config);
        var (stashActive, stashCount) = OfficialLaunchGuard.InspectCombinedStash(root, gameDir, officialPaths.OfficialGameDir);
        var detectedVersion = exeExists && !string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir)
            ? OfficialLaunchGuard.DetectGameVersion(gameDir)
            : "";
        var versionDrift = OfficialLaunchGuard.DetectVersionDrift(detectedVersion, clientVer);

        var snapshot = new ClientInspectionSnapshot
        {
            ExePath = exePath,
            ExeExists = exeExists,
            GameDir = gameDir,
            BuiltPatchSha256 = builtSha,
            PatchSource = patchRes.Source,
            PatchDllPath = patchRes.Path,
            PatchDllIsLfsPointer = patchRes.IsLfsPointer,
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
            DetectedGameVersion = detectedVersion,
            VersionDriftWarning = versionDrift,
            OfficialExePathResolved = officialPaths.OfficialExePathResolved,
            OfficialGameDir = officialPaths.OfficialGameDir,
            OfficialIsSharedDir = officialPaths.OfficialIsSharedDir,
            OfficialLauncherPathResolved = officialPaths.OfficialLauncherPathResolved,
            OfficialLauncherExists = officialPaths.OfficialLauncherExists,
            OfficialStashActive = stashActive,
            OfficialStashCount = stashCount,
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
        snapshot.TargetEscapesGameDir =
            PathEscapesRootViaReparse(snapshot.TargetDllPath, gameDir) ||
            PathEscapesRootViaReparse(snapshot.BackupDllPath, gameDir);
        snapshot.CurrentDllSha256 = TryComputeFileSha256(snapshot.TargetDllPath);

        var savedState = TryReadClientState(statePath);
        var savedMatchesTarget = savedState is not null &&
                                 string.Equals(savedState.TargetDllPath, snapshot.TargetDllPath, StringComparison.OrdinalIgnoreCase);

        if (snapshot.HasBackup)
        {
            snapshot.OriginalSha256 = TryComputeFileSha256(snapshot.BackupDllPath);
        }
        else if (savedMatchesTarget && savedState is not null)
        {
            snapshot.OriginalSha256 = savedState.OriginalSha256;
        }

        var extraKnownPatches = new List<string>();
        if (!string.IsNullOrWhiteSpace(patchRes.PrebuiltSha256))
            extraKnownPatches.Add(patchRes.PrebuiltSha256);
        var recognizedPrebuiltSha = TryReadRecognizedPrebuiltSha256(root);
        if (!string.IsNullOrWhiteSpace(recognizedPrebuiltSha) &&
            !extraKnownPatches.Contains(recognizedPrebuiltSha, StringComparer.OrdinalIgnoreCase))
        {
            extraKnownPatches.Add(recognizedPrebuiltSha);
        }
        if (!string.IsNullOrWhiteSpace(patchRes.PrebuiltMetaSha256) &&
            !extraKnownPatches.Contains(patchRes.PrebuiltMetaSha256, StringComparer.OrdinalIgnoreCase))
        {
            extraKnownPatches.Add(patchRes.PrebuiltMetaSha256);
        }
        if (savedMatchesTarget && savedState?.KnownPatchSha256s is not null)
        {
            foreach (var h in savedState.KnownPatchSha256s)
            {
                if (!string.IsNullOrWhiteSpace(h))
                    extraKnownPatches.Add(h.Trim());
            }
        }

        snapshot.PatchState = ClassifyPatchState(
            snapshot.CurrentDllSha256,
            snapshot.OriginalSha256,
            snapshot.BuiltPatchSha256,
            snapshot.HasBackup,
            savedMatchesTarget && savedState is not null ? savedState.PatchedSha256 : "",
            extraKnownPatches,
            targetDllExists: File.Exists(snapshot.TargetDllPath));

        return snapshot;
    }

    public static string ClassifyPatchState(
        string currentDllSha256,
        string originalSha256,
        string builtPatchSha256,
        bool hasBackup,
        string savedPatchedSha256 = "",
        IEnumerable<string>? additionalKnownPatchSha256s = null,
        bool targetDllExists = false)
    {
        if (string.IsNullOrWhiteSpace(currentDllSha256))
            return targetDllExists ? "unreadable" : "missing";

        var hasBuilt = !string.IsNullOrWhiteSpace(builtPatchSha256);
        var matchesBuilt = hasBuilt && currentDllSha256.Equals(builtPatchSha256, StringComparison.OrdinalIgnoreCase);

        if (matchesBuilt)
            return "patched";

        var matchesOriginal = !string.IsNullOrWhiteSpace(originalSha256) &&
                              currentDllSha256.Equals(originalSha256, StringComparison.OrdinalIgnoreCase);

        var matchesKnownPatch =
            !matchesOriginal && (
                (!string.IsNullOrWhiteSpace(savedPatchedSha256) &&
                 currentDllSha256.Equals(savedPatchedSha256, StringComparison.OrdinalIgnoreCase)) ||
                (additionalKnownPatchSha256s is not null &&
                 additionalKnownPatchSha256s.Any(h =>
                     !string.IsNullOrWhiteSpace(h) &&
                     currentDllSha256.Equals(h.Trim(), StringComparison.OrdinalIgnoreCase))));

        if (hasBackup)
        {
            if (matchesOriginal)
                return "unpatched";

            if (hasBuilt)
                return "stale";

            if (matchesKnownPatch)
                return "patched";

            return "stale";
        }

        if (matchesKnownPatch)
            return hasBuilt ? "stale" : "patched";

        return "unpatched";
    }

    public static bool IsOfficialGamePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        if (OfficialDirRegex.IsMatch(path))
            return true;
        try
        {
            var physical = ResolvePhysicalPath(path);
            return !string.IsNullOrWhiteSpace(physical) && OfficialDirRegex.IsMatch(physical);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsPathWithinRoot(string candidatePath, string rootDir)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(rootDir))
            return false;

        var rootNorm = NormalizeComparablePath(rootDir);
        var candNorm = NormalizeComparablePath(candidatePath);
        if (candNorm.Equals(rootNorm, StringComparison.OrdinalIgnoreCase))
            return true;

        var rootPrefix = rootNorm.EndsWith(Path.DirectorySeparatorChar)
            ? rootNorm
            : rootNorm + Path.DirectorySeparatorChar;
        return candNorm.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolvePhysicalPath(string path)
    {
        var current = Path.GetFullPath(path);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var hop = 0; hop < 32; hop++)
        {
            if (!visited.Add(current))
                break;

            var root = Path.GetPathRoot(current);
            if (string.IsNullOrEmpty(root))
                break;

            var remainder = current[root.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (remainder.Length == 0)
                break;

            var parts = remainder.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            var probe = root;
            var changed = false;

            for (var i = 0; i < parts.Length; i++)
            {
                probe = Path.Combine(probe, parts[i]);
                FileSystemInfo? fsi = null;
                if (Directory.Exists(probe))
                    fsi = new DirectoryInfo(probe);
                else if (File.Exists(probe))
                    fsi = new FileInfo(probe);
                else
                    break;

                if ((fsi.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    var target = fsi.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null)
                        break;

                    var next = Path.GetFullPath(target.FullName);
                    for (var j = i + 1; j < parts.Length; j++)
                        next = Path.Combine(next, parts[j]);
                    current = Path.GetFullPath(next);
                    changed = true;
                    break;
                }
            }

            if (!changed)
                break;
        }

        return Path.GetFullPath(current);
    }

    public static bool PathEscapesRootViaReparse(string targetPath, string rootDir)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(rootDir))
            return true;

        try
        {
            var rootFull = NormalizeComparablePath(rootDir);
            var canonicalRoot = NormalizeComparablePath(ResolvePhysicalPath(rootDir));
            var targetFull = NormalizeComparablePath(targetPath);

            if (!IsPathWithinRoot(targetFull, rootFull))
                return true;

            var cursor = targetFull;
            while (!string.IsNullOrEmpty(cursor) && !cursor.Equals(rootFull, StringComparison.OrdinalIgnoreCase))
            {
                if (!IsPathWithinRoot(cursor, rootFull))
                    return true;

                FileSystemInfo? fsi = null;
                if (Directory.Exists(cursor))
                    fsi = new DirectoryInfo(cursor);
                else if (File.Exists(cursor))
                    fsi = new FileInfo(cursor);

                if (fsi is not null && (fsi.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    var resolved = fsi.ResolveLinkTarget(returnFinalTarget: true);
                    if (resolved is null)
                        return true;

                    var resolvedPhysical = NormalizeComparablePath(ResolvePhysicalPath(resolved.FullName));
                    if (!IsPathWithinRoot(resolvedPhysical, canonicalRoot))
                        return true;
                }

                var parent = Path.GetDirectoryName(cursor);
                if (string.IsNullOrEmpty(parent) || parent.Equals(cursor, StringComparison.OrdinalIgnoreCase))
                    break;
                cursor = NormalizeComparablePath(parent);
            }

            var physicalTarget = NormalizeComparablePath(ResolvePhysicalPath(targetFull));
            return !IsPathWithinRoot(physicalTarget, canonicalRoot);
        }
        catch
        {
            return true;
        }
    }

    private static string NormalizeComparablePath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && full.Equals(root, StringComparison.OrdinalIgnoreCase))
            return root;
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string ComputeFileSha256(string filePath)
    {
        int[] retryDelaysMs = [40, 80, 150, 250];
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                var hash = SHA256.HashData(stream);
                return Convert.ToHexString(hash);
            }
            catch (Exception ex) when (
                (ex is IOException and not FileNotFoundException and not DirectoryNotFoundException
                 || ex is UnauthorizedAccessException) &&
                attempt < retryDelaysMs.Length)
            {
                Thread.Sleep(retryDelaysMs[attempt]);
            }
        }
    }

    public static string TryComputeFileSha256(string filePath)
    {
        try
        {
            return ComputeFileSha256(filePath);
        }
        catch
        {
            return "";
        }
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
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { NormalizeComparablePath(ResolvePhysicalPath(rootDir)) };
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
                {
                    var di = new DirectoryInfo(sub);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    var canonical = NormalizeComparablePath(ResolvePhysicalPath(sub));
                    if (visited.Add(canonical))
                        queue.Enqueue((sub, depth + 1));
                }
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
        public List<string>? KnownPatchSha256s { get; set; }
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
