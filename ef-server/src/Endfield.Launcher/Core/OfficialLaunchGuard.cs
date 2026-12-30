using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Endfield.Launcher.Core;

public static class OfficialLaunchGuard
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly byte[] GlobalOptionsSig =
    [
        0x0D, 0x00, 0x00, 0x00,
        (byte)'G', (byte)'l', (byte)'o', (byte)'b', (byte)'a', (byte)'l',
        (byte)'O', (byte)'p', (byte)'t', (byte)'i', (byte)'o', (byte)'n', (byte)'s',
        0x00, 0x00, 0x00,
    ];

    private static readonly Regex SemverPrefixRegex = new(@"^v?(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ConfigIniVersionRegex = new(
        @"^\s*(?:game_version|client_version|clientVersion|pkgVersion|version)\s*=\s*v?(\d+\.\d+(?:\.\d+)?)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly HashSet<string> MediaLfsExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".webp", ".webm", ".mp3",
    };

    public static readonly string[] DisposableResidueFiles = ["lrc.log"];
    public static readonly string[] StashableResidueFiles = ["lrc_server.txt", "ef-overlay.txt", "ef-overlay.dll"];
    public static readonly string[] EfmiStashFiles = ["d3d11.dll", "d3dx.ini"];

    private static readonly ConcurrentDictionary<string, CachedVersionEntry> VersionCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly object ToolCacheLock = new();
    private static DateTime _toolCacheUtc = DateTime.MinValue;
    private static bool _cachedGitLfsAvailable;
    private static bool _cachedDotnetAvailable;

    private static readonly object DetectCacheLock = new();
    private static DateTime _detectCacheUtc = DateTime.MinValue;
    private static (string ExePath, string LauncherPath) _cachedDetectedPaths = ("", "");

    private sealed record CachedVersionEntry(string Stamp, string Version);

    public readonly record struct ResolvedOfficialPaths(
        string OfficialExePathResolved,
        string OfficialGameDir,
        bool OfficialIsSharedDir,
        string OfficialLauncherPathResolved,
        bool OfficialLauncherExists);

    public static string ComputeDirHash8(string gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir))
            throw new ArgumentException("Game directory is required.", nameof(gameDir));

        var physical = NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(gameDir));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(physical.ToLowerInvariant()));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }

    public static string GetStashRootDir(string workspaceRoot) =>
        Path.Combine(Path.GetFullPath(workspaceRoot), ".local", "official_stash");

    public static string GetStashDir(string workspaceRoot, string gameDir) =>
        Path.Combine(GetStashRootDir(workspaceRoot), ComputeDirHash8(gameDir));

    public static string GetStashManifestPath(string workspaceRoot, string gameDir) =>
        Path.Combine(GetStashDir(workspaceRoot, gameDir), "manifest.json");

    public static (bool Active, int ValidCount, int UnresolvedCount, OfficialStashManifest? Manifest) InspectStashDetailed(string workspaceRoot, string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || string.IsNullOrWhiteSpace(gameDir))
            return (false, 0, 0, null);

        string manifestPath;
        string stashDir;
        try
        {
            stashDir = GetStashDir(workspaceRoot, gameDir);
            manifestPath = Path.Combine(stashDir, "manifest.json");
            if (!File.Exists(manifestPath))
                return (false, 0, 0, null);
        }
        catch
        {
            return (false, 0, 0, null);
        }

        try
        {
            var raw = File.ReadAllText(manifestPath, Encoding.UTF8);
            var manifest = JsonSerializer.Deserialize<OfficialStashManifest>(raw, LauncherConfigStore.JsonOptions);
            if (manifest is null || manifest.Entries is null)
                return (true, 0, 1, manifest);
            if (manifest.Entries.Count == 0)
                return (false, 0, 0, manifest);

            var validCount = 0;
            var unresolvedCount = 0;
            foreach (var entry in manifest.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.StashFileName) ||
                    entry.StashFileName != Path.GetFileName(entry.StashFileName) ||
                    LauncherMediaStore.ContainsTraversalSegment(entry.StashFileName))
                {
                    unresolvedCount++;
                    continue;
                }

                var stashedFile = Path.Combine(stashDir, entry.StashFileName);
                if (File.Exists(stashedFile))
                    validCount++;
                else
                    unresolvedCount++;
            }

            return (validCount > 0 || unresolvedCount > 0, validCount, unresolvedCount, manifest);
        }
        catch
        {
            // A present but unreadable/corrupt manifest still blocks RestoreStash on Private launch;
            // report Active=true with 0 valid files so the UI keeps recovery controls visible.
            return (File.Exists(manifestPath), 0, 1, null);
        }
    }

    public static (bool Active, int Count, OfficialStashManifest? Manifest) InspectStash(string workspaceRoot, string? gameDir)
    {
        var (active, validCount, _, manifest) = InspectStashDetailed(workspaceRoot, gameDir);
        return (active, validCount, manifest);
    }

    public static (bool Active, int Count) InspectCombinedStash(string workspaceRoot, string? privateGameDir, string? officialGameDir)
    {
        var checkedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anyActive = false;
        var total = 0;

        foreach (var dir in new[] { privateGameDir, officialGameDir })
        {
            if (string.IsNullOrWhiteSpace(dir))
                continue;
            string hash;
            try { hash = ComputeDirHash8(dir); }
            catch { continue; }

            if (!checkedHashes.Add(hash))
                continue;

            var (active, count, _) = InspectStash(workspaceRoot, dir);
            if (active)
                anyActive = true;
            total += count;
        }

        return (anyActive || total > 0, total);
    }

    public static OfficialStashResult StashFiles(
        string workspaceRoot,
        string gameDir,
        bool cleanResidue,
        bool stashEfmi)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
            throw new ArgumentException("Workspace root is required.", nameof(workspaceRoot));
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return new OfficialStashResult();

        var fullGameDir = Path.GetFullPath(gameDir);
        var deletedFiles = new List<string>();
        var stashedNow = new List<string>();

        if (cleanResidue)
        {
            foreach (var disposable in DisposableResidueFiles)
            {
                var candidate = Path.Combine(fullGameDir, disposable);
                if (!File.Exists(candidate))
                    continue;
                if (ClientPatchInspector.PathEscapesRootViaReparse(candidate, fullGameDir))
                    throw new UnauthorizedAccessException($"Refusing to delete '{candidate}': path escapes game directory '{fullGameDir}'.");

                TryDeleteFileWithRetry(candidate);
                deletedFiles.Add(disposable);
            }
        }

        var targets = new List<(string RelativePath, string Category)>();
        if (cleanResidue)
        {
            foreach (var f in StashableResidueFiles)
                targets.Add((f, "residue"));
        }
        if (stashEfmi)
        {
            foreach (var f in EfmiStashFiles)
                targets.Add((f, "efmi"));
        }

        var existingTargets = new List<(string RelativePath, string Category, string FullPath)>();
        foreach (var (rel, cat) in targets)
        {
            var fullPath = Path.Combine(fullGameDir, rel);
            if (!File.Exists(fullPath))
                continue;
            if (ClientPatchInspector.PathEscapesRootViaReparse(fullPath, fullGameDir))
                throw new UnauthorizedAccessException($"Refusing to stash '{fullPath}': path escapes game directory '{fullGameDir}'.");
            existingTargets.Add((rel, cat, fullPath));
        }

        var (_, existingCount, existingManifest) = InspectStash(workspaceRoot, fullGameDir);
        if (existingTargets.Count == 0)
        {
            return new OfficialStashResult
            {
                StashedCount = 0,
                DeletedResidueCount = deletedFiles.Count,
                TotalActiveStashCount = existingCount,
                DeletedFiles = deletedFiles,
            };
        }

        var stashDir = GetStashDir(workspaceRoot, fullGameDir);
        Directory.CreateDirectory(stashDir);

        var entriesByRel = new Dictionary<string, OfficialStashEntry>(StringComparer.OrdinalIgnoreCase);
        if (existingManifest?.Entries is not null)
        {
            foreach (var e in existingManifest.Entries)
            {
                if (!string.IsNullOrWhiteSpace(e.RelativePath) &&
                    !string.IsNullOrWhiteSpace(e.StashFileName) &&
                    string.Equals(e.StashFileName, Path.GetFileName(e.StashFileName), StringComparison.Ordinal) &&
                    !LauncherMediaStore.ContainsTraversalSegment(e.RelativePath))
                {
                    entriesByRel[e.RelativePath] = e;
                }
            }
        }

        var manifestPath = Path.Combine(stashDir, "manifest.json");
        var copiedPairs = new List<(string RelativePath, string SourcePath)>();
        var newlyCreatedStashFiles = new List<string>();
        var supersededStashFiles = new List<string>();
        var manifestCommitted = false;

        try
        {
            foreach (var (rel, cat, fullPath) in existingTargets)
            {
                var info = new FileInfo(fullPath);
                var srcSha = ClientPatchInspector.ComputeFileSha256(fullPath);
                var baseFileName = Path.GetFileName(rel);
                var baseDestPath = Path.Combine(stashDir, baseFileName);

                string stashFileName;
                string destPath;
                var needWritePayload = true;

                if (!File.Exists(baseDestPath))
                {
                    stashFileName = baseFileName;
                    destPath = baseDestPath;
                }
                else
                {
                    var existingDestSha = ClientPatchInspector.TryComputeFileSha256(baseDestPath);
                    if (!string.IsNullOrEmpty(existingDestSha) &&
                        string.Equals(existingDestSha, srcSha, StringComparison.OrdinalIgnoreCase))
                    {
                        stashFileName = baseFileName;
                        destPath = baseDestPath;
                        needWritePayload = false;
                    }
                    else
                    {
                        // Never overwrite an existing stashed file of different SHA before WriteManifestAtomic succeeds!
                        stashFileName = $"{srcSha[..12].ToLowerInvariant()}_{baseFileName}";
                        destPath = Path.Combine(stashDir, stashFileName);
                        if (File.Exists(destPath))
                        {
                            var existingPrefixedSha = ClientPatchInspector.TryComputeFileSha256(destPath);
                            if (!string.IsNullOrEmpty(existingPrefixedSha) &&
                                string.Equals(existingPrefixedSha, srcSha, StringComparison.OrdinalIgnoreCase))
                            {
                                needWritePayload = false;
                            }
                        }
                    }
                }

                if (needWritePayload)
                {
                    var tmpPath = Path.Combine(stashDir, $".tmp_{stashFileName}.{Guid.NewGuid():N}");
                    var existedBefore = File.Exists(destPath);
                    try
                    {
                        File.Copy(fullPath, tmpPath, overwrite: true);
                        var copiedSha = ClientPatchInspector.ComputeFileSha256(tmpPath);
                        if (!string.Equals(copiedSha, srcSha, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new IOException($"SHA256 verification failed while stashing '{rel}'. Original file left untouched.");
                        }

                        File.Move(tmpPath, destPath, overwrite: true);
                        if (!existedBefore)
                            newlyCreatedStashFiles.Add(destPath);
                    }
                    finally
                    {
                        if (File.Exists(tmpPath))
                        {
                            try { File.Delete(tmpPath); } catch { }
                        }
                    }
                }

                if (entriesByRel.TryGetValue(rel, out var prevEntry) &&
                    !string.IsNullOrWhiteSpace(prevEntry.StashFileName) &&
                    !string.Equals(prevEntry.StashFileName, stashFileName, StringComparison.OrdinalIgnoreCase))
                {
                    supersededStashFiles.Add(Path.Combine(stashDir, Path.GetFileName(prevEntry.StashFileName)));
                }

                entriesByRel[rel] = new OfficialStashEntry
                {
                    RelativePath = rel,
                    Category = cat,
                    StashFileName = stashFileName,
                    Sha256 = srcSha,
                    SizeBytes = info.Length,
                };
                copiedPairs.Add((rel, fullPath));
            }

            // Persist manifest atomically BEFORE deleting originals or superseded stash files so a crash is always lossless.
            var manifest = new OfficialStashManifest
            {
                Version = 1,
                GameDir = fullGameDir,
                StashedAtUtc = DateTime.UtcNow.ToString("O"),
                Entries = entriesByRel.Values.OrderBy(static e => e.RelativePath, StringComparer.OrdinalIgnoreCase).ToList(),
            };
            WriteManifestAtomic(manifestPath, manifest);
            manifestCommitted = true;

            var activeStashNames = new HashSet<string>(
                manifest.Entries.Select(static e => Path.GetFileName(e.StashFileName)),
                StringComparer.OrdinalIgnoreCase);
            foreach (var oldStashPath in supersededStashFiles)
            {
                if (!activeStashNames.Contains(Path.GetFileName(oldStashPath)))
                {
                    try { TryDeleteFileWithRetry(oldStashPath); } catch { }
                }
            }

            foreach (var (rel, sourcePath) in copiedPairs)
            {
                TryDeleteFileWithRetry(sourcePath);
                stashedNow.Add(rel);
            }

            return new OfficialStashResult
            {
                StashedCount = stashedNow.Count,
                DeletedResidueCount = deletedFiles.Count,
                TotalActiveStashCount = manifest.Entries.Count,
                StashedFiles = stashedNow,
                DeletedFiles = deletedFiles,
            };
        }
        catch
        {
            // NEVER delete committed stash payloads once WriteManifestAtomic succeeded:
            // some original files may already have been deleted, making the stash their only surviving copy.
            if (!manifestCommitted)
            {
                foreach (var created in newlyCreatedStashFiles)
                {
                    try
                    {
                        if (File.Exists(created))
                            File.Delete(created);
                    }
                    catch { }
                }
            }
            throw;
        }
    }

    public static OfficialRestoreResult RestoreStash(string workspaceRoot, string gameDir)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || string.IsNullOrWhiteSpace(gameDir))
            return new OfficialRestoreResult();

        var fullGameDir = Path.GetFullPath(gameDir);
        var stashDir = GetStashDir(workspaceRoot, fullGameDir);
        var manifestPath = Path.Combine(stashDir, "manifest.json");
        if (!File.Exists(manifestPath))
            return new OfficialRestoreResult();

        if (!Directory.Exists(fullGameDir))
            throw new DirectoryNotFoundException($"Target game directory does not exist: {fullGameDir}");

        var raw = File.ReadAllText(manifestPath, Encoding.UTF8);
        var manifest = JsonSerializer.Deserialize<OfficialStashManifest>(raw, LauncherConfigStore.JsonOptions);
        if (manifest is null || manifest.Entries is null)
            throw new InvalidDataException($"Corrupt official stash manifest: {manifestPath}");

        // Validate ALL entries upfront against path traversal and reparse-point escape before touching disk.
        var plan = new List<(OfficialStashEntry Entry, string StashFilePath, string DestPath)>();
        foreach (var entry in manifest.Entries)
        {
            ValidateRelativePathSafe(entry.RelativePath);
            ValidateStashFileNameSafe(entry.StashFileName);

            var stashFilePath = Path.GetFullPath(Path.Combine(stashDir, entry.StashFileName));
            if (!ClientPatchInspector.IsPathWithinRoot(stashFilePath, stashDir) ||
                ClientPatchInspector.PathEscapesRootViaReparse(stashFilePath, stashDir))
            {
                throw new UnauthorizedAccessException(
                    $"Refusing to read stashed file '{entry.StashFileName}': path escapes stash directory.");
            }

            var destPath = Path.GetFullPath(Path.Combine(fullGameDir, entry.RelativePath));
            if (!ClientPatchInspector.IsPathWithinRoot(destPath, fullGameDir) ||
                ClientPatchInspector.PathEscapesRootViaReparse(destPath, fullGameDir))
            {
                throw new UnauthorizedAccessException(
                    $"Refusing to restore '{entry.RelativePath}': destination escapes game directory '{fullGameDir}'.");
            }

            plan.Add((entry, stashFilePath, destPath));
        }

        var restoredFiles = new List<string>();
        var unresolvedEntries = new List<OfficialStashEntry>();

        foreach (var (entry, stashFilePath, destPath) in plan)
        {
            if (!File.Exists(stashFilePath))
            {
                var alreadyRestored = false;
                if (File.Exists(destPath))
                {
                    if (!string.IsNullOrWhiteSpace(entry.Sha256))
                    {
                        var destSha = ClientPatchInspector.TryComputeFileSha256(destPath);
                        alreadyRestored = !string.IsNullOrEmpty(destSha) &&
                                          string.Equals(destSha, entry.Sha256, StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        alreadyRestored = entry.SizeBytes <= 0 || new FileInfo(destPath).Length == entry.SizeBytes;
                    }
                }

                if (!alreadyRestored)
                    unresolvedEntries.Add(entry);
                continue;
            }

            var destParent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destParent))
            {
                if (!ClientPatchInspector.IsPathWithinRoot(destParent, fullGameDir) ||
                    ClientPatchInspector.PathEscapesRootViaReparse(destParent, fullGameDir))
                {
                    throw new UnauthorizedAccessException(
                        $"Refusing to restore '{entry.RelativePath}': parent directory escapes '{fullGameDir}'.");
                }
                Directory.CreateDirectory(destParent);
            }

            var expectedSha = !string.IsNullOrWhiteSpace(entry.Sha256)
                ? entry.Sha256
                : ClientPatchInspector.ComputeFileSha256(stashFilePath);
            var tmpDest = destPath + $".restore_{Guid.NewGuid():N}.tmp";

            try
            {
                File.Copy(stashFilePath, tmpDest, overwrite: true);
                var restoredSha = ClientPatchInspector.ComputeFileSha256(tmpDest);
                if (!string.Equals(restoredSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException(
                        $"SHA256 mismatch while restoring '{entry.RelativePath}' (expected {expectedSha}, got {restoredSha}).");
                }

                File.Move(tmpDest, destPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmpDest))
                {
                    try { File.Delete(tmpDest); } catch { }
                }
            }

            TryDeleteFileWithRetry(stashFilePath);
            restoredFiles.Add(entry.RelativePath);
        }

        if (unresolvedEntries.Count > 0)
        {
            var remainingManifest = new OfficialStashManifest
            {
                Version = manifest.Version,
                GameDir = manifest.GameDir,
                StashedAtUtc = manifest.StashedAtUtc,
                Entries = unresolvedEntries,
            };
            WriteManifestAtomic(manifestPath, remainingManifest);
            var missingList = string.Join(", ", unresolvedEntries.Select(static e => e.RelativePath));
            throw new IOException(
                $"Official stash restore incomplete: missing stashed payload for {missingList} (and destination file does not match expected SHA-256). Unresolved entries remain recorded in '{manifestPath}'.");
        }

        TryDeleteFileWithRetry(manifestPath);
        TryDeleteDirectoryIfEmpty(stashDir);

        return new OfficialRestoreResult
        {
            RestoredCount = restoredFiles.Count,
            RestoredFiles = restoredFiles,
        };
    }

    public static bool RemoveStashedFile(string workspaceRoot, string? gameDir, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) ||
            string.IsNullOrWhiteSpace(gameDir) ||
            string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        ValidateRelativePathSafe(relativePath);

        var fullGameDir = Path.GetFullPath(gameDir);
        var stashDir = GetStashDir(workspaceRoot, fullGameDir);
        var manifestPath = Path.Combine(stashDir, "manifest.json");
        if (!File.Exists(manifestPath))
            return false;

        var raw = File.ReadAllText(manifestPath, Encoding.UTF8);
        var manifest = JsonSerializer.Deserialize<OfficialStashManifest>(raw, LauncherConfigStore.JsonOptions);
        if (manifest is null || manifest.Entries is null || manifest.Entries.Count == 0)
            return false;

        var targetRel = relativePath.Trim().Replace('/', '\\');
        var removedEntries = new List<OfficialStashEntry>();
        var remainingEntries = new List<OfficialStashEntry>();

        foreach (var entry in manifest.Entries)
        {
            var entryRel = (entry.RelativePath ?? "").Trim().Replace('/', '\\');
            if (string.Equals(entryRel, targetRel, StringComparison.OrdinalIgnoreCase))
                removedEntries.Add(entry);
            else
                remainingEntries.Add(entry);
        }

        if (removedEntries.Count == 0)
            return false;

        // Commit updated manifest (or delete empty manifest) BEFORE deleting stash payloads.
        if (remainingEntries.Count > 0)
        {
            var updatedManifest = new OfficialStashManifest
            {
                Version = manifest.Version,
                GameDir = manifest.GameDir,
                StashedAtUtc = manifest.StashedAtUtc,
                Entries = remainingEntries,
            };
            WriteManifestAtomic(manifestPath, updatedManifest);
        }
        else
        {
            TryDeleteFileWithRetry(manifestPath);
        }

        var remainingStashNames = new HashSet<string>(
            remainingEntries
                .Where(static e => !string.IsNullOrWhiteSpace(e.StashFileName))
                .Select(static e => Path.GetFileName(e.StashFileName)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var removed in removedEntries)
        {
            if (string.IsNullOrWhiteSpace(removed.StashFileName))
                continue;
            try
            {
                ValidateStashFileNameSafe(removed.StashFileName);
                if (remainingStashNames.Contains(removed.StashFileName))
                    continue;
                var stashFilePath = Path.GetFullPath(Path.Combine(stashDir, removed.StashFileName));
                if (ClientPatchInspector.IsPathWithinRoot(stashFilePath, stashDir) &&
                    !ClientPatchInspector.PathEscapesRootViaReparse(stashFilePath, stashDir) &&
                    File.Exists(stashFilePath))
                {
                    TryDeleteFileWithRetry(stashFilePath);
                }
            }
            catch
            {
                // Manifest is already updated; ignore residual cleanup failure
            }
        }

        if (remainingEntries.Count == 0)
            TryDeleteDirectoryIfEmpty(stashDir);

        return true;
    }

    public static ResolvedOfficialPaths ResolveOfficialPaths(
        LauncherConfig config,
        string? detectedLauncherPath = null,
        bool allowAutoDetect = true)
    {
        ArgumentNullException.ThrowIfNull(config);

        var privateExe = (config.ExePath ?? "").Trim();
        var officialExe = !string.IsNullOrWhiteSpace(config.OfficialExePath)
            ? config.OfficialExePath.Trim()
            : privateExe;

        var privateDir = SafeGetDirectoryName(privateExe);
        var officialDir = SafeGetDirectoryName(officialExe);

        var isSharedDir = false;
        if (!string.IsNullOrEmpty(privateDir) && !string.IsNullOrEmpty(officialDir))
        {
            var pNorm = NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(privateDir));
            var oNorm = NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(officialDir));
            isSharedDir = string.Equals(pNorm, oNorm, StringComparison.OrdinalIgnoreCase);
        }
        else if (string.IsNullOrWhiteSpace(config.OfficialExePath) && !string.IsNullOrEmpty(privateDir))
        {
            isSharedDir = true;
        }

        var launcherPath = (config.OfficialLauncherPath ?? "").Trim();
        if (string.IsNullOrEmpty(launcherPath) && !string.IsNullOrEmpty(officialDir))
        {
            // Check standard Hypergryph layout: <LauncherRoot>\games\Arknights Endfield -> <LauncherRoot>\Launcher.exe
            var siblingLauncher = TryDeriveLauncherFromGameDir(officialDir);
            if (!string.IsNullOrEmpty(siblingLauncher))
                launcherPath = siblingLauncher;
        }

        if (string.IsNullOrEmpty(launcherPath))
        {
            if (!string.IsNullOrWhiteSpace(detectedLauncherPath))
            {
                launcherPath = detectedLauncherPath.Trim();
            }
            else if (allowAutoDetect)
            {
                launcherPath = DetectOfficialPaths(forceRefresh: false).LauncherPath;
            }
        }

        var launcherExists = !string.IsNullOrEmpty(launcherPath) && File.Exists(launcherPath);

        return new ResolvedOfficialPaths(
            OfficialExePathResolved: officialExe,
            OfficialGameDir: officialDir,
            OfficialIsSharedDir: isSharedDir,
            OfficialLauncherPathResolved: launcherPath,
            OfficialLauncherExists: launcherExists);
    }

    /// <summary>
    /// Locates <c>Endfield.exe</c> inside <paramref name="rootDir"/>, checking the root first,
    /// then the standard Hypergryph nested layout <c>games\Arknights Endfield\Endfield.exe</c>,
    /// then any subdirectory up to depth 2 (matching <c>scripts/clone-client.ps1</c>).
    /// </summary>
    public static string FindEndfieldExeInDir(string? rootDir)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            return "";

        var fullRoot = Path.GetFullPath(rootDir);
        var rootExe = Path.Combine(fullRoot, "Endfield.exe");
        if (File.Exists(rootExe))
            return rootExe;

        var standardNested = Path.Combine(fullRoot, "games", "Arknights Endfield", "Endfield.exe");
        if (File.Exists(standardNested))
            return standardNested;

        var queue = new Queue<(string Dir, int Depth)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(fullRoot)),
        };
        queue.Enqueue((fullRoot, 0));

        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth > 0)
            {
                var candidate = Path.Combine(dir, "Endfield.exe");
                if (File.Exists(candidate))
                    return candidate;
            }

            if (depth >= 2)
                continue;

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir).OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
                {
                    var phys = NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(sub));
                    if (visited.Add(phys))
                        queue.Enqueue((sub, depth + 1));
                }
            }
            catch
            {
                // Ignore inaccessible subdirectories
            }
        }

        return "";
    }

    public static (string SourceExe, string ClonedExe) ResolveClonedExePaths(string sourceDir, string targetDir)
    {
        var fullSource = Path.GetFullPath(sourceDir.Trim());
        var fullTarget = Path.GetFullPath(targetDir.Trim());
        var sourceExe = FindEndfieldExeInDir(fullSource);
        var clonedExe = "";

        if (!string.IsNullOrEmpty(sourceExe))
        {
            var relExe = Path.GetRelativePath(fullSource, sourceExe);
            if (!string.IsNullOrWhiteSpace(relExe) && !LauncherMediaStore.ContainsTraversalSegment(relExe))
            {
                var mirrorCandidate = Path.Combine(fullTarget, relExe);
                if (File.Exists(mirrorCandidate))
                    clonedExe = mirrorCandidate;
            }
        }

        if (string.IsNullOrEmpty(clonedExe))
            clonedExe = FindEndfieldExeInDir(fullTarget);

        return (sourceExe, clonedExe);
    }

    public static (string ExePath, string LauncherPath) DetectOfficialPaths(bool forceRefresh = false)
    {
        lock (DetectCacheLock)
        {
            if (!forceRefresh && (DateTime.UtcNow - _detectCacheUtc) < TimeSpan.FromSeconds(20))
                return _cachedDetectedPaths;
        }

        var detected = DetectOfficialPathsCore();

        lock (DetectCacheLock)
        {
            _cachedDetectedPaths = detected;
            _detectCacheUtc = DateTime.UtcNow;
        }

        return detected;
    }

    private static (string ExePath, string LauncherPath) DetectOfficialPathsCore()
    {
        var exeCandidates = new List<string>();
        var launcherCandidates = new List<string>();
        var seenExe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLauncher = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddExe(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            var full = TryGetFullPath(p);
            if (!string.IsNullOrEmpty(full) && seenExe.Add(full))
                exeCandidates.Add(full);
        }

        void AddLauncher(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            var full = TryGetFullPath(p);
            if (!string.IsNullOrEmpty(full) && seenLauncher.Add(full))
                launcherCandidates.Add(full);
        }

        // 1. Standard C: Program Files locations (highest priority)
        AddExe(@"C:\Program Files\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe");
        AddExe(@"C:\Program Files (x86)\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe");
        AddExe(@"C:\Program Files\GRYPHLINE Launcher\games\Arknights Endfield\Endfield.exe");
        AddLauncher(@"C:\Program Files\Hypergryph Launcher\Launcher.exe");
        AddLauncher(@"C:\Program Files (x86)\Hypergryph Launcher\Launcher.exe");
        AddLauncher(@"C:\Program Files\GRYPHLINE Launcher\Launcher.exe");

        // 2. Windows Registry uninstall entries (prefer entries whose install dir contains Endfield or Hypergryph Launcher)
        foreach (var (regExe, regLauncher) in EnumerateRegistryHypergryphPaths())
        {
            AddExe(regExe);
            AddLauncher(regLauncher);
        }

        // 3. Common paths across drives C..F
        foreach (var drive in new[] { "C", "D", "E", "F" })
        {
            AddExe($@"{drive}:\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe");
            AddExe($@"{drive}:\Program Files\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe");
            AddExe($@"{drive}:\Program Files (x86)\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe");
            AddExe($@"{drive}:\Games\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe");
            AddExe($@"{drive}:\Games\Arknights Endfield\Endfield.exe");
            AddExe($@"{drive}:\Arknights Endfield\Endfield.exe");
            AddExe($@"{drive}:\GRYPHLINE Launcher\games\Arknights Endfield\Endfield.exe");

            AddLauncher($@"{drive}:\Hypergryph Launcher\Launcher.exe");
            AddLauncher($@"{drive}:\Program Files\Hypergryph Launcher\Launcher.exe");
            AddLauncher($@"{drive}:\Program Files (x86)\Hypergryph Launcher\Launcher.exe");
            AddLauncher($@"{drive}:\Games\Hypergryph Launcher\Launcher.exe");
            AddLauncher($@"{drive}:\GRYPHLINE Launcher\Launcher.exe");
        }

        var foundExe = exeCandidates.FirstOrDefault(File.Exists) ?? "";
        var foundLauncher = "";

        if (!string.IsNullOrEmpty(foundExe))
        {
            var gameDir = SafeGetDirectoryName(foundExe);
            var derived = TryDeriveLauncherFromGameDir(gameDir);
            if (!string.IsNullOrEmpty(derived))
                foundLauncher = derived;
        }

        if (string.IsNullOrEmpty(foundLauncher))
            foundLauncher = launcherCandidates.FirstOrDefault(File.Exists) ?? "";

        return (foundExe, foundLauncher);
    }

    private static IEnumerable<(string? ExePath, string? LauncherPath)> EnumerateRegistryHypergryphPaths()
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<(string?, string?)>();

        var results = new List<(int Priority, string? ExePath, string? LauncherPath)>();
        var hives = new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        };

        foreach (var (hive, subKeyPath) in hives)
        {
            RegistryKey? root = null;
            try
            {
                root = hive.OpenSubKey(subKeyPath, writable: false);
                if (root is null)
                    continue;

                foreach (var name in root.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = root.OpenSubKey(name, writable: false);
                        if (sub is null)
                            continue;

                        var displayName = sub.GetValue("DisplayName") as string ?? "";
                        var installLoc = sub.GetValue("InstallLocation") as string ?? "";
                        var displayIcon = sub.GetValue("DisplayIcon") as string ?? "";
                        var uninstallStr = sub.GetValue("UninstallString") as string ?? "";

                        var combined = $"{displayName} {installLoc} {displayIcon} {uninstallStr}";
                        if (!combined.Contains("Hypergryph", StringComparison.OrdinalIgnoreCase) &&
                            !combined.Contains("Endfield", StringComparison.OrdinalIgnoreCase) &&
                            !combined.Contains("GRYPHLINE", StringComparison.OrdinalIgnoreCase) &&
                            !combined.Contains("鹰角", StringComparison.Ordinal) &&
                            !combined.Contains("终末地", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var dir = NormalizeRegistryDir(installLoc);
                        if (string.IsNullOrEmpty(dir))
                            dir = NormalizeRegistryDirFromExe(displayIcon);
                        if (string.IsNullOrEmpty(dir))
                            dir = NormalizeRegistryDirFromExe(uninstallStr);
                        if (string.IsNullOrEmpty(dir))
                            continue;

                        var endfieldSub = Path.Combine(dir, "games", "Arknights Endfield", "Endfield.exe");
                        var endfieldDirect = Path.Combine(dir, "Endfield.exe");
                        var launcherCandidate = Path.Combine(dir, "Launcher.exe");

                        string? exe = File.Exists(endfieldSub)
                            ? endfieldSub
                            : (File.Exists(endfieldDirect) ? endfieldDirect : null);
                        string? launcher = File.Exists(launcherCandidate) ? launcherCandidate : null;

                        if (exe is null && launcher is null)
                            continue;

                        var priority = exe is not null
                            ? 0
                            : (dir.Contains("Hypergryph Launcher", StringComparison.OrdinalIgnoreCase) ||
                               dir.Contains("GRYPHLINE", StringComparison.OrdinalIgnoreCase)
                                ? 1
                                : 2);
                        results.Add((priority, exe, launcher));
                    }
                    catch
                    {
                        // Ignore inaccessible uninstall entry
                    }
                }
            }
            catch
            {
                // Ignore registry access error
            }
            finally
            {
                root?.Dispose();
            }
        }

        return results.OrderBy(static r => r.Priority).Select(static r => (r.ExePath, r.LauncherPath));
    }

    public static string DetectGameVersion(string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return "";

        var fullDir = Path.GetFullPath(gameDir);
        var stamp = BuildVersionStamp(fullDir);
        if (VersionCache.TryGetValue(fullDir, out var cached) && cached.Stamp == stamp)
            return cached.Version;

        var version = DetectGameVersionCore(fullDir);
        VersionCache[fullDir] = new CachedVersionEntry(stamp, version);
        return version;
    }

    public static string DetectVersionDrift(string? detectedGameVersion, string? expectedClientVersion)
    {
        var detected = NormalizeVersionToken(detectedGameVersion);
        var expected = NormalizeVersionToken(expectedClientVersion);
        if (string.IsNullOrEmpty(detected) || string.IsNullOrEmpty(expected))
            return "";

        if (string.Equals(detected, expected, StringComparison.OrdinalIgnoreCase))
            return "";

        return $"检测到客户端版本漂移 (Version Drift): 当前客户端为 v{detected}，服务端配置为 v{expected}，建议先运行兼容性体检 (Preflight)。";
    }

    public static int ScanMediaLfsPointers(string? uiDir)
    {
        if (string.IsNullOrWhiteSpace(uiDir))
            return 0;

        var mediaDir = Path.Combine(uiDir, "assets", "media");
        if (!Directory.Exists(mediaDir))
            return 0;

        var count = 0;
        try
        {
            foreach (var file in new DirectoryInfo(mediaDir).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (!MediaLfsExtensions.Contains(file.Extension))
                    continue;
                if (file.Length <= 0 || file.Length > 1024)
                    continue;
                if (ClientPatchInspector.IsGitLfsPointerFile(file.FullName))
                    count++;
            }
        }
        catch
        {
            // Ignore transient enumeration errors
        }

        return count;
    }

    public static bool IsGitLfsAvailable(bool forceRefresh = false)
    {
        EnsureToolCache(forceRefresh);
        lock (ToolCacheLock)
            return _cachedGitLfsAvailable;
    }

    public static bool IsDotnetAvailable(bool forceRefresh = false)
    {
        EnsureToolCache(forceRefresh);
        lock (ToolCacheLock)
            return _cachedDotnetAvailable;
    }

    public static OfficialLaunchPlanSnapshot BuildPlan(
        string workspaceRoot,
        LauncherConfig config,
        ClientInspectionSnapshot privateClient,
        ClientInspectionSnapshot officialClient,
        ProcessStatusSnapshot processes)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(privateClient);
        ArgumentNullException.ThrowIfNull(officialClient);
        ArgumentNullException.ThrowIfNull(processes);

        var targetKind = LauncherConfig.NormalizeOfficialLaunchTarget(config.OfficialLaunchTarget);
        var isSharedDir = privateClient.OfficialIsSharedDir;
        var targetPath = targetKind == "launcher"
            ? (!string.IsNullOrWhiteSpace(officialClient.OfficialLauncherPathResolved)
                ? officialClient.OfficialLauncherPathResolved
                : privateClient.OfficialLauncherPathResolved)
            : (!string.IsNullOrWhiteSpace(officialClient.OfficialExePathResolved)
                ? officialClient.OfficialExePathResolved
                : privateClient.OfficialExePathResolved);

        var steps = new List<OfficialGuardStep>();
        var blockedReasons = new List<string>();
        var needsActions = false;

        void AddStep(string id, string severity, string titleZh, string titleEn, string detailZh, string detailEn)
        {
            steps.Add(new OfficialGuardStep
            {
                Id = id,
                Severity = severity,
                TitleZh = titleZh,
                TitleEn = titleEn,
                DetailZh = detailZh,
                DetailEn = detailEn,
            });
            if (severity == "block")
                blockedReasons.Add($"{titleZh} ({titleEn})");
            else if (severity == "action")
                needsActions = true;
        }

        // 1. Running Endfield.exe check
        if (processes.GameRunning)
        {
            var pidLabel = processes.GamePid.HasValue ? $"PID {processes.GamePid.Value}" : "running";
            AddStep(
                "game-running",
                "block",
                "游戏进程正在运行",
                "Endfield.exe is running",
                $"检测到 Endfield.exe ({pidLabel}) 仍在运行，请先完全关闭游戏再启动官服。",
                $"Endfield.exe ({pidLabel}) is currently running. Close the game before switching to Official.");
        }
        else
        {
            AddStep(
                "game-running",
                "ok",
                "游戏进程未占用",
                "Game process idle",
                "未检测到正在运行的 Endfield.exe 进程。",
                "No active Endfield.exe process detected.");
        }

        // 2. Target executable existence check
        if (targetKind == "launcher")
        {
            if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
            {
                AddStep(
                    "target-exe",
                    "block",
                    "未找到鹰角官方启动器 (Launcher.exe)",
                    "Hypergryph Launcher.exe not found",
                    "未检测到可用的鹰角官方启动器，请在「官服护栏」设置中自动探测/手动选择，或切换为直启 Endfield.exe。",
                    "Hypergryph Launcher.exe was not found. Auto-detect or browse in Official Guardrails settings, or switch target to Endfield.exe.");
            }
            else
            {
                AddStep(
                    "target-exe",
                    "ok",
                    "官服启动目标就绪",
                    "Official target ready",
                    $"将启动鹰角官方启动器：{targetPath}",
                    $"Will launch Hypergryph Launcher: {targetPath}");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
            {
                AddStep(
                    "target-exe",
                    "block",
                    "未找到官服 Endfield.exe",
                    "Official Endfield.exe not found",
                    "未找到有效的官服 Endfield.exe，请先在设置中配置客户端路径。",
                    "Valid Official Endfield.exe not found. Configure the client path in settings first.");
            }
            else
            {
                AddStep(
                    "target-exe",
                    "ok",
                    "官服启动目标就绪",
                    "Official target ready",
                    $"将直接启动官服客户端：{targetPath}",
                    $"Will launch Official client directly: {targetPath}");
            }
        }

        // 2b. Verify Hypergryph <Root>\Launcher.exe sibling <Root>\games\Arknights Endfield matches inspected OfficialGameDir
        var resolvedLauncherPath = !string.IsNullOrWhiteSpace(officialClient.OfficialLauncherPathResolved)
            ? officialClient.OfficialLauncherPathResolved
            : privateClient.OfficialLauncherPathResolved;
        if (!string.IsNullOrWhiteSpace(resolvedLauncherPath) && File.Exists(resolvedLauncherPath))
        {
            string physicalLauncherPath;
            try
            {
                physicalLauncherPath = ClientPatchInspector.ResolvePhysicalPath(resolvedLauncherPath);
            }
            catch
            {
                physicalLauncherPath = resolvedLauncherPath;
            }

            if (string.Equals(Path.GetFileName(physicalLauncherPath), "Launcher.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(resolvedLauncherPath), "Launcher.exe", StringComparison.OrdinalIgnoreCase))
            {
                var candidateRoots = new List<string>();
                var physicalRoot = SafeGetDirectoryName(physicalLauncherPath);
                if (!string.IsNullOrEmpty(physicalRoot))
                    candidateRoots.Add(physicalRoot);
                var logicalRoot = SafeGetDirectoryName(resolvedLauncherPath);
                if (!string.IsNullOrEmpty(logicalRoot) &&
                    !string.Equals(logicalRoot, physicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    candidateRoots.Add(logicalRoot);
                }

                var siblingOfficialDir = candidateRoots
                    .Select(static r => Path.Combine(r, "games", "Arknights Endfield"))
                    .FirstOrDefault(Directory.Exists) ?? "";
                if (!string.IsNullOrEmpty(siblingOfficialDir))
                {
                    var siblingPhys = NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(siblingOfficialDir));
                    var configuredOfficialPhys = string.IsNullOrWhiteSpace(officialClient.GameDir)
                        ? ""
                        : NormalizeDirKey(ClientPatchInspector.ResolvePhysicalPath(officialClient.GameDir));
                    if (!string.Equals(siblingPhys, configuredOfficialPhys, StringComparison.OrdinalIgnoreCase))
                    {
                        var mismatchSeverity = targetKind == "launcher" ? "block" : "warn";
                        var inspectedLabelZh = string.IsNullOrWhiteSpace(officialClient.GameDir) ? "(未配置)" : officialClient.GameDir;
                        var inspectedLabelEn = string.IsNullOrWhiteSpace(officialClient.GameDir) ? "(unconfigured)" : officialClient.GameDir;
                        AddStep(
                            "launcher-dir-mismatch",
                            mismatchSeverity,
                            "官方启动器游戏目录与当前官服校验目录不一致",
                            "Hypergryph Launcher game directory differs from OfficialGameDir",
                            $"官方启动器同级存在游戏目录 '{siblingOfficialDir}'，与当前官服护栏校验目录 '{inspectedLabelZh}' 不一致。请在「官服护栏」中将官服 Endfield.exe 指向真实官服目录。",
                            $"Hypergryph Launcher sibling game directory '{siblingOfficialDir}' differs from inspected OfficialGameDir '{inspectedLabelEn}'. Configure Official Endfield.exe to point to the actual official client.");
                    }
                }
            }
        }

        // 3. SDK Patch & Hard-Block Check (NEVER allow entering Official with a patched or unreadable SDK!)
        var officialGameDir = officialClient.GameDir;
        var isPatchedOrStale = officialClient.PatchState is "patched" or "stale";
        var dllLabel = string.IsNullOrWhiteSpace(officialClient.DllName) ? "hgsdk.dll" : officialClient.DllName;

        if (officialClient.ExeExists && officialClient.TargetEscapesGameDir)
        {
            AddStep(
                "sdk-restore",
                "block",
                "SDK 路径越界（符号链接/联接保护）",
                "SDK path escapes game directory",
                $"检测到 {dllLabel} 或其备份路径通过符号链接越出游戏目录，已阻止自动操作。",
                $"Detected {dllLabel} or its backup escaping the game directory via reparse point; operation blocked.");
        }
        else if (officialClient.PatchState == "unreadable")
        {
            AddStep(
                "sdk-restore",
                "block",
                "无法读取 SDK 文件（文件被占用或无权限）",
                "Hard Block: SDK DLL is unreadable or locked",
                $"目标目录中的 {dllLabel} 存在但无法读取校验 SHA-256（可能被其他进程锁定或权限不足），为确保官服安全已强制阻止启动。",
                $"{dllLabel} exists in the official game directory but could not be read/hashed (locked or access denied). Launch is hard-blocked because SDK cleanliness cannot be verified.");
        }
        else if (isPatchedOrStale && !officialClient.HasBackup)
        {
            AddStep(
                "sdk-restore",
                "block",
                "安全硬拦截：私服补丁缺少原版 .bak 备份",
                "Hard Block: Patched SDK missing .bak backup",
                $"目标目录中的 {dllLabel} 仍为私服补丁（状态：{officialClient.PatchState}），但缺少 {dllLabel}.bak 原版备份！为防止携带私服补丁进入官服，已强制阻止启动。请通过鹰角官方启动器校验/修复客户端文件。",
                $"{dllLabel} in the official game directory is patched ({officialClient.PatchState}) with no {dllLabel}.bak backup! Launch is hard-blocked to prevent entering Official with a patched SDK. Repair game files via the official launcher.");
        }
        else if ((isPatchedOrStale || officialClient.HasBackup) && config.OfficialRestoreSdk)
        {
            var detailZh = isPatchedOrStale
                ? $"将自动执行 restore-pc.ps1，从已校验的 {dllLabel}.bak 还原原版官服 SDK。"
                : $"原版 {dllLabel} 已就位，将清理残留的 {dllLabel}.bak 备份以保持官服目录干净。";
            var detailEn = isPatchedOrStale
                ? $"Will run restore-pc.ps1 to restore original {dllLabel} from verified {dllLabel}.bak."
                : $"Original {dllLabel} is intact; will verify and clean leftover {dllLabel}.bak backup.";
            AddStep(
                "sdk-restore",
                "action",
                "还原原版官服 SDK",
                "Restore original Official SDK",
                detailZh,
                detailEn);
        }
        else if (isPatchedOrStale && !config.OfficialRestoreSdk)
        {
            AddStep(
                "sdk-restore",
                "warn",
                "警告：SDK 仍为私服补丁且未开启自动还原",
                "Warning: Patched SDK with auto-restore disabled",
                $"目标目录中的 {dllLabel} 当前为私服补丁（{officialClient.PatchState}），强烈建议开启「启动前自动还原原版 SDK」护栏！",
                $"{dllLabel} is currently patched ({officialClient.PatchState}) and auto-restore is disabled. Strongly recommended to enable SDK restore guardrail!");
        }
        else if (!officialClient.ExeExists || string.IsNullOrWhiteSpace(officialGameDir))
        {
            AddStep(
                "sdk-restore",
                "warn",
                "未定位官服游戏目录",
                "Official game directory not configured",
                "未配置客户端目录，跳过本地 SDK 状态检查。",
                "Client directory not configured; skipping local SDK verification.");
        }
        else if (officialClient.PatchState == "missing")
        {
            AddStep(
                "sdk-restore",
                "warn",
                "未找到官服 SDK 动态库",
                "Official SDK DLL missing",
                $"官服目录中未检测到 {dllLabel}，请通过鹰角官方启动器校验并修复游戏文件。",
                $"{dllLabel} was not found in the official game directory. Repair game files via Hypergryph Launcher.");
        }
        else
        {
            var scopeZh = isSharedDir ? "（共用目录已还原为原版）" : "（独立官服目录原版完整）";
            var scopeEn = isSharedDir ? "(shared directory verified unpatched)" : "(separate official directory verified unpatched)";
            AddStep(
                "sdk-restore",
                "ok",
                "原版 SDK 状态安全",
                "Official SDK verified clean",
                $"目标目录 {dllLabel} 为原版未修改状态 {scopeZh}。",
                $"Target {dllLabel} is unpatched {scopeEn}.");
        }

        // 4. Overlay process guardrail
        if (processes.OverlayRunning)
        {
            var overlayPid = processes.OverlayPid.HasValue ? $"PID {processes.OverlayPid.Value}" : "running";
            if (config.OfficialStopOverlay)
            {
                AddStep(
                    "stop-overlay",
                    "action",
                    "关闭悬浮窗 (Endfield.Overlay)",
                    "Stop Endfield.Overlay",
                    $"将自动关闭运行中的 Endfield.Overlay ({overlayPid})，避免叠加层干扰官服。",
                    $"Will automatically stop Endfield.Overlay ({overlayPid}) before entering Official.");
            }
            else
            {
                AddStep(
                    "stop-overlay",
                    "warn",
                    "悬浮窗仍在运行",
                    "Endfield.Overlay is running",
                    $"检测到 Endfield.Overlay ({overlayPid}) 正在运行，当前护栏未开启自动关闭。",
                    $"Endfield.Overlay ({overlayPid}) is running while auto-stop guardrail is disabled.");
            }
        }
        else
        {
            AddStep(
                "stop-overlay",
                "ok",
                "悬浮窗未运行",
                "Overlay inactive",
                "未检测到运行中的 Endfield.Overlay。",
                "Endfield.Overlay is not running.");
        }

        // 5. Private server process guardrail
        if (processes.ServerManaged)
        {
            var srvPid = processes.ServerPid.HasValue ? $"PID {processes.ServerPid.Value}" : "running";
            if (config.OfficialStopServer)
            {
                AddStep(
                    "stop-server",
                    "action",
                    "优雅停止本地私服 (Endfield.Server)",
                    "Gracefully stop Endfield.Server",
                    $"将保存玩家存档并停止托管的 Endfield.Server ({srvPid})。",
                    $"Will save sessions and gracefully stop managed Endfield.Server ({srvPid}).");
            }
            else
            {
                AddStep(
                    "stop-server",
                    "warn",
                    "本地私服仍在运行",
                    "Managed Endfield.Server running",
                    $"托管的 Endfield.Server ({srvPid}) 仍在运行，当前护栏未开启自动停止。",
                    $"Managed Endfield.Server ({srvPid}) is running while auto-stop is disabled.");
            }
        }
        else if (processes.ServerExternal)
        {
            AddStep(
                "stop-server",
                "warn",
                "检测到外部私服实例",
                "External Endfield.Server detected",
                $"端口 {processes.ConfAddr} / {processes.GameAddr} 存在非启动器托管的私服进程，请按需手动关闭。",
                $"An unmanaged external Endfield.Server is listening on {processes.ConfAddr} / {processes.GameAddr}.");
        }
        else
        {
            AddStep(
                "stop-server",
                "ok",
                "本地私服未运行",
                "Local server inactive",
                "未检测到运行中的本地私服进程。",
                "No local Endfield.Server is running.");
        }

        // 6. Private-server residue check (lrc.log, lrc_server.txt, ef-overlay.txt, ef-overlay.dll)
        var foundDisposable = FindExistingFiles(officialGameDir, DisposableResidueFiles);
        var foundStashableResidue = FindExistingFiles(officialGameDir, StashableResidueFiles);
        if (foundDisposable.Count > 0 || foundStashableResidue.Count > 0)
        {
            var allResidue = foundDisposable.Concat(foundStashableResidue).ToList();
            var listStr = string.Join(", ", allResidue);
            if (config.OfficialCleanResidue)
            {
                var detailPartsZh = new List<string>();
                var detailPartsEn = new List<string>();
                if (foundDisposable.Count > 0)
                {
                    detailPartsZh.Add($"删除日志 {string.Join(", ", foundDisposable)}");
                    detailPartsEn.Add($"delete {string.Join(", ", foundDisposable)}");
                }
                if (foundStashableResidue.Count > 0)
                {
                    detailPartsZh.Add($"无损暂存 {string.Join(", ", foundStashableResidue)}（切回私服时自动还原）");
                    detailPartsEn.Add($"losslessly stash {string.Join(", ", foundStashableResidue)} (auto-restored on Private launch)");
                }
                AddStep(
                    "clean-residue",
                    "action",
                    "清理并暂存私服残留文件",
                    "Clean & stash private residue",
                    string.Join("；", detailPartsZh) + "。",
                    string.Join("; ", detailPartsEn) + ".");
            }
            else
            {
                AddStep(
                    "clean-residue",
                    "warn",
                    "存在私服残留文件",
                    "Private residue files present",
                    $"官服目录检测到 {listStr}，当前护栏未开启自动清理/暂存。",
                    $"Found {listStr} in official directory while residue cleanup is disabled.");
            }
        }
        else
        {
            AddStep(
                "clean-residue",
                "ok",
                "无私服残留文件",
                "No private residue",
                "未发现 lrc.log / lrc_server.txt / ef-overlay 残留。",
                "No lrc.log, lrc_server.txt, or ef-overlay files present.");
        }

        // 7. EFMI / 3DMigoto policy check
        var efmiPolicy = LauncherConfig.NormalizeOfficialEfmiPolicy(config.OfficialEfmiPolicy);
        var foundEfmi = FindExistingFiles(officialGameDir, EfmiStashFiles);
        if (foundEfmi.Count > 0)
        {
            var efmiList = string.Join(", ", foundEfmi);
            if (efmiPolicy == "stash")
            {
                AddStep(
                    "efmi-policy",
                    "action",
                    "无损暂存 EFMI (3DMigoto) 注入文件",
                    "Losslessly stash EFMI injector files",
                    $"将暂时移出 {efmiList} 至隔离暂存区（Mods 文件夹保留不动），切回私服启动时自动无损还原。",
                    $"Will move {efmiList} to isolated stash (Mods untouched) and auto-restore on next Private launch.");
            }
            else if (efmiPolicy == "warn")
            {
                AddStep(
                    "efmi-policy",
                    "warn",
                    "检测到 EFMI 注入文件（仅提示）",
                    "EFMI files detected (warn only)",
                    $"官服目录存在 {efmiList}，当前策略为「仅提示」，启动官服时不会移出。",
                    $"Found {efmiList} in official directory. Policy is 'warn' — files will remain in place.");
            }
            else
            {
                AddStep(
                    "efmi-policy",
                    "ok",
                    "保留 EFMI 注入文件（按设置不处理）",
                    "Keep EFMI files (per policy)",
                    $"官服目录存在 {efmiList}，已按「不处理」策略保留。",
                    $"Found {efmiList} in official directory; keeping per 'keep' policy.");
            }
        }
        else
        {
            AddStep(
                "efmi-policy",
                "ok",
                "未检测到 EFMI 注入文件",
                "No EFMI injector files",
                "官服目录中未发现 d3d11.dll / d3dx.ini。",
                "No d3d11.dll or d3dx.ini found in official directory.");
        }

        return new OfficialLaunchPlanSnapshot
        {
            CanLaunch = blockedReasons.Count == 0,
            BlockedReason = blockedReasons.Count == 0 ? "" : string.Join(" | ", blockedReasons),
            TargetKind = targetKind,
            TargetPath = targetPath ?? "",
            IsSharedDir = isSharedDir,
            NeedsActions = needsActions,
            Steps = steps,
        };
    }

    private static List<string> FindExistingFiles(string? dir, IReadOnlyList<string> names)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return list;

        foreach (var name in names)
        {
            if (File.Exists(Path.Combine(dir, name)))
                list.Add(name);
        }
        return list;
    }

    private static string DetectGameVersionCore(string gameDir)
    {
        // 1. Explicit ClientVersion.json or StreamingAssets JSON (fast, also used in custom/test layouts)
        var jsonCandidates = new[]
        {
            Path.Combine(gameDir, "ClientVersion.json"),
            Path.Combine(gameDir, "Endfield_Data", "StreamingAssets", "ClientVersion.json"),
            Path.Combine(gameDir, "Endfield_Data", "StreamingAssets", "version.json"),
        };
        foreach (var candidate in jsonCandidates)
        {
            var ver = TryReadVersionFromJson(candidate);
            if (!string.IsNullOrEmpty(ver))
                return ver;
        }

        // 2. Plain-text config.ini (skip encrypted/binary retail config.ini safely)
        var configIni = Path.Combine(gameDir, "config.ini");
        var iniVer = TryReadVersionFromPlainConfigIni(configIni);
        if (!string.IsNullOrEmpty(iniVer))
            return iniVer;

        // 3. Retail Unity Endfield_Data/resources.assets GlobalOptions MonoBehaviour
        var resAssets = Path.Combine(gameDir, "Endfield_Data", "resources.assets");
        var resVer = TryReadVersionFromResourcesAssets(resAssets);
        if (!string.IsNullOrEmpty(resVer))
            return resVer;

        return "";
    }

    private static string TryReadVersionFromJson(string path)
    {
        if (!File.Exists(path))
            return "";
        try
        {
            var fi = new FileInfo(path);
            if (fi.Length <= 0 || fi.Length > 256 * 1024)
                return "";

            var raw = File.ReadAllText(path, Encoding.UTF8);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return "";

            foreach (var propName in new[] { "clientVersion", "pkgVersion", "gameVersion", "version" })
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name.Equals(propName, StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var norm = NormalizeVersionToken(prop.Value.GetString());
                        if (!string.IsNullOrEmpty(norm))
                            return norm;
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed JSON
        }
        return "";
    }

    private static string TryReadVersionFromPlainConfigIni(string path)
    {
        if (!File.Exists(path))
            return "";
        try
        {
            var fi = new FileInfo(path);
            if (fi.Length <= 0 || fi.Length > 64 * 1024)
                return "";

            var bytes = File.ReadAllBytes(path);
            // Retail Hypergryph config.ini is encrypted binary; reject non-text payloads cleanly
            var nonTextCount = 0;
            foreach (var b in bytes)
            {
                if (b == 0)
                    return "";
                if (b < 0x09 || (b > 0x0D && b < 0x20))
                    nonTextCount++;
            }
            if (bytes.Length > 0 && (nonTextCount * 10) > bytes.Length)
                return "";

            var text = Encoding.UTF8.GetString(bytes);
            var match = ConfigIniVersionRegex.Match(text);
            if (match.Success)
                return match.Groups[1].Value;
        }
        catch
        {
            // Ignore unreadable config.ini
        }
        return "";
    }

    private static string TryReadVersionFromResourcesAssets(string path)
    {
        if (!File.Exists(path))
            return "";

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int chunkSize = 1024 * 1024;
            const int tailOverlap = 64;
            var buffer = new byte[chunkSize + tailOverlap];
            var carry = 0;

            while (true)
            {
                var read = fs.Read(buffer, carry, chunkSize);
                if (read <= 0)
                    break;

                var spanLen = carry + read;
                var idx = buffer.AsSpan(0, spanLen).IndexOf(GlobalOptionsSig);
                if (idx >= 0)
                {
                    var payloadOffset = (fs.Position - read - carry) + idx + GlobalOptionsSig.Length;
                    var payload = new byte[512];
                    fs.Position = payloadOffset;
                    var payloadRead = fs.Read(payload, 0, payload.Length);
                    return ParseGlobalOptionsVersion(payload.AsSpan(0, payloadRead));
                }

                if (spanLen >= tailOverlap)
                {
                    Buffer.BlockCopy(buffer, spanLen - tailOverlap, buffer, 0, tailOverlap);
                    carry = tailOverlap;
                }
                else
                {
                    carry = spanLen;
                }
            }
        }
        catch
        {
            // Ignore read errors
        }

        return "";
    }

    private static string ParseGlobalOptionsVersion(ReadOnlySpan<byte> payload)
    {
        // Order from Endfield GlobalOptions MonoBehaviour:
        // 0:_devVersion, 1:_branch, 2:_lastCL, 3:_lastEngineCL, 4:_resVersion, 5:_pkgVersion, 6:_gameVersion
        var fields = new string[7];
        var off = 0;
        for (var i = 0; i < fields.Length; i++)
        {
            if (off + 4 > payload.Length)
                break;
            var slen = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(off, 4));
            off += 4;
            if (slen > 256 || off + slen > payload.Length)
                break;
            fields[i] = Encoding.UTF8.GetString(payload.Slice(off, (int)slen));
            var aligned = (int)((slen + 3) & ~3u);
            off += aligned;
        }

        var pkgVer = NormalizeVersionToken(fields[5]);
        if (!string.IsNullOrEmpty(pkgVer))
            return pkgVer;

        var devVer = NormalizeVersionToken(fields[0]);
        if (!string.IsNullOrEmpty(devVer))
            return devVer;

        return NormalizeVersionToken(fields[6]);
    }

    private static string BuildVersionStamp(string gameDir)
    {
        var sb = new StringBuilder();
        foreach (var rel in new[]
                 {
                     "ClientVersion.json",
                     "config.ini",
                     Path.Combine("Endfield_Data", "StreamingAssets", "ClientVersion.json"),
                     Path.Combine("Endfield_Data", "StreamingAssets", "version.json"),
                     Path.Combine("Endfield_Data", "resources.assets"),
                 })
        {
            var p = Path.Combine(gameDir, rel);
            if (File.Exists(p))
            {
                try
                {
                    var fi = new FileInfo(p);
                    sb.Append(rel).Append(':').Append(fi.Length).Append(':').Append(fi.LastWriteTimeUtc.Ticks).Append('|');
                }
                catch { }
            }
        }
        return sb.ToString();
    }

    private static string NormalizeVersionToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";
        var match = SemverPrefixRegex.Match(raw.Trim());
        return match.Success ? match.Groups[1].Value : "";
    }

    private static void EnsureToolCache(bool forceRefresh)
    {
        lock (ToolCacheLock)
        {
            if (!forceRefresh && (DateTime.UtcNow - _toolCacheUtc) < TimeSpan.FromSeconds(60))
                return;
        }

        var dotnetAvailable = ProbeDotnetAvailable();
        var gitLfsAvailable = ProbeGitLfsAvailable();

        lock (ToolCacheLock)
        {
            _cachedDotnetAvailable = dotnetAvailable;
            _cachedGitLfsAvailable = gitLfsAvailable;
            _toolCacheUtc = DateTime.UtcNow;
        }
    }

    private static bool ProbeDotnetAvailable()
    {
        if (File.Exists(@"C:\Program Files\dotnet\dotnet.exe"))
            return true;
        if (FindExecutableOnPath("dotnet.exe") is not null)
            return true;
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot) && File.Exists(Path.Combine(dotnetRoot, "dotnet.exe")))
            return true;
        return false;
    }

    private static bool ProbeGitLfsAvailable()
    {
        if (FindExecutableOnPath("git-lfs.exe") is not null)
            return true;

        var common = new[]
        {
            @"C:\Program Files\Git\cmd\git-lfs.exe",
            @"C:\Program Files\Git\mingw64\bin\git-lfs.exe",
            @"C:\Program Files\Git LFS\git-lfs.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd", "git-lfs.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "mingw64", "bin", "git-lfs.exe"),
        };
        if (common.Any(File.Exists))
            return true;

        try
        {
            using var proc = Process.Start(new ProcessStartInfo("git", "lfs version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (proc is not null && proc.WaitForExit(2000))
                return proc.ExitCode == 0;
        }
        catch
        {
            // git or git-lfs not available
        }

        return false;
    }

    private static string? FindExecutableOnPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(rawDir.Trim().Trim('"'), exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Ignore invalid PATH segments
            }
        }
        return null;
    }

    private static string TryDeriveLauncherFromGameDir(string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir))
            return "";
        try
        {
            var cur = new DirectoryInfo(Path.GetFullPath(gameDir));
            for (var depth = 0; depth < 3 && cur is not null; depth++)
            {
                var candidate = Path.Combine(cur.FullName, "Launcher.exe");
                if (File.Exists(candidate))
                    return candidate;
                cur = cur.Parent;
            }
        }
        catch
        {
            // Ignore invalid paths
        }
        return "";
    }

    private static void ValidateRelativePathSafe(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new UnauthorizedAccessException("Stash entry has empty relativePath.");

        var trimmed = relativePath.Trim();
        if (Path.IsPathRooted(trimmed) ||
            trimmed.Contains(':') ||
            trimmed.Contains('\0') ||
            LauncherMediaStore.ContainsTraversalSegment(trimmed))
        {
            throw new UnauthorizedAccessException($"Unsafe relativePath in official stash manifest: '{relativePath}'.");
        }
    }

    private static void ValidateStashFileNameSafe(string? stashFileName)
    {
        if (string.IsNullOrWhiteSpace(stashFileName))
            throw new UnauthorizedAccessException("Stash entry has empty stashFileName.");

        if (stashFileName.Contains('/') ||
            stashFileName.Contains('\\') ||
            stashFileName.Contains(':') ||
            stashFileName.Contains('\0') ||
            stashFileName is "." or ".." ||
            !string.Equals(stashFileName, Path.GetFileName(stashFileName), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Unsafe stashFileName in official stash manifest: '{stashFileName}'.");
        }
    }

    private static void WriteManifestAtomic(string manifestPath, OfficialStashManifest manifest)
    {
        var dir = Path.GetDirectoryName(manifestPath) ?? throw new InvalidOperationException("Invalid manifest path.");
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(manifest, LauncherConfigStore.JsonOptions) + Environment.NewLine;
        var tmp = Path.Combine(dir, $".manifest.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmp, json, Utf8NoBom);
            File.Move(tmp, manifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch { }
            }
        }
    }

    private static void TryDeleteFileWithRetry(string path)
    {
        int[] delays = [40, 80, 150, 250];
        for (var i = 0; ; i++)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return;
            }
            catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && i < delays.Length)
            {
                Thread.Sleep(delays[i]);
            }
        }
    }

    private static void TryDeleteDirectoryIfEmpty(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir, recursive: false);
        }
        catch
        {
            // Ignore cleanup race
        }
    }

    private static string NormalizeDirKey(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && full.Equals(root, StringComparison.OrdinalIgnoreCase))
            return root;
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string SafeGetDirectoryName(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return "";
        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(filePath.Trim())) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string TryGetFullPath(string path)
    {
        try { return Path.GetFullPath(path.Trim()); }
        catch { return ""; }
    }

    private static string NormalizeRegistryDir(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";
        var cleaned = raw.Trim().Trim('"');
        return Directory.Exists(cleaned) ? cleaned : "";
    }

    private static string NormalizeRegistryDirFromExe(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";
        var cleaned = raw.Trim();
        if (cleaned.StartsWith('"'))
        {
            var endQuote = cleaned.IndexOf('"', 1);
            if (endQuote > 1)
                cleaned = cleaned[1..endQuote];
        }
        else
        {
            var comma = cleaned.IndexOf(',');
            if (comma > 0)
                cleaned = cleaned[..comma];
        }
        cleaned = cleaned.Trim().Trim('"');
        var dir = SafeGetDirectoryName(cleaned);
        return Directory.Exists(dir) ? dir : "";
    }
}
