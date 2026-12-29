using System.IO;

namespace Endfield.Launcher.Core;

public static class EfmiModManager
{
    public const int MaxPreviewBytes = 512 * 1024;
    public const int MaxScanDepth = 16;
    public const int MaxScannedDirectories = 2000;
    public const int MaxScannedFiles = 10000;
    private const string DisabledPrefix = "DISABLED_";
    private const string DisabledSpacePrefix = "DISABLED ";

    private static readonly (string Category, string[] Tokens)[] CategoryHints =
    [
        ("Endministrator", ["endministrator", "endmin", "admin", "管理员"]),
        ("Perlica", ["perlica", "佩丽卡"]),
        ("Chen", ["chen", "qianyu", "陈千语"]),
        ("Wulfgard", ["wulfgard", "狼卫"]),
        ("Ember", ["ember", "余烬"]),
        ("Avywenna", ["avywenna", "艾维文娜"]),
        ("Yvonne", ["yvonne", "伊冯"]),
        ("Laevatain", ["laevatain", "surtr", "莱万汀"]),
        ("Gilberta", ["gilberta", "angelina", "洁尔佩塔"]),
        ("Snowshine", ["snowshine", "aurora", "昼雪"]),
        ("Xaihi", ["xaihi", "赛希"]),
        ("Lifeng", ["lifeng", "黎风"]),
        ("Da Pan", ["dapan", "da pan", "da_pan", "大潘"]),
        ("Arclight", ["arclight", "弧光"]),
        ("Weapon", ["weapon", "sword", "gun", "staff", "武器"]),
        ("UI", ["ui", "hud", "menu", "icon", "界面"]),
        ("Shader", ["shader", "reshade", "bloom", "lighting", "光影", "滤镜"]),
    ];

    private static readonly string[] PreviewExtensions = [".png", ".jpg", ".jpeg", ".webp"];

    public static EfmiEnvironmentInfo InspectEfmi(string? efmiDir, string? gameDir)
    {
        var explicitDir = NormalizeDir(efmiDir);
        var normalizedGameDir = NormalizeDir(gameDir);

        string resolvedEfmiDir = "";
        string resolvedModsDir = "";

        if (!string.IsNullOrEmpty(explicitDir) && Directory.Exists(explicitDir))
        {
            var nestedMods = Path.Combine(explicitDir, "Mods");
            if (Directory.Exists(nestedMods))
            {
                resolvedEfmiDir = explicitDir;
                resolvedModsDir = nestedMods;
            }
            else if (string.Equals(Path.GetFileName(explicitDir), "Mods", StringComparison.OrdinalIgnoreCase))
            {
                resolvedModsDir = explicitDir;
                resolvedEfmiDir = Path.GetDirectoryName(explicitDir) ?? explicitDir;
            }
            else
            {
                resolvedEfmiDir = explicitDir;
                resolvedModsDir = nestedMods;
            }
        }
        else if (!string.IsNullOrEmpty(normalizedGameDir) && Directory.Exists(normalizedGameDir))
        {
            resolvedEfmiDir = normalizedGameDir;
            resolvedModsDir = Path.Combine(normalizedGameDir, "Mods");
        }

        var hasD3d11 = HasFileInEither(resolvedEfmiDir, normalizedGameDir, "d3d11.dll");
        var hasD3dxIni = HasFileInEither(resolvedEfmiDir, normalizedGameDir, "d3dx.ini");
        var modsDirExists = !string.IsNullOrEmpty(resolvedModsDir) && Directory.Exists(resolvedModsDir);

        var detected = (hasD3d11 && hasD3dxIni) ||
                       (hasD3d11 && modsDirExists) ||
                       (hasD3dxIni && modsDirExists);

        return new EfmiEnvironmentInfo
        {
            EfmiDir = resolvedEfmiDir,
            ModsDir = resolvedModsDir,
            HasD3d11 = hasD3d11,
            HasD3dxIni = hasD3dxIni,
            EfmiDetected = detected,
        };
    }

    public static ModListResult ListMods(string? modsDir, EfmiEnvironmentInfo? env = null)
    {
        var effectiveModsDir = !string.IsNullOrWhiteSpace(modsDir)
            ? NormalizeDir(modsDir)
            : env?.ModsDir ?? "";

        var result = new ModListResult
        {
            ModsDir = effectiveModsDir,
            EfmiDir = env?.EfmiDir ?? (string.IsNullOrEmpty(effectiveModsDir) ? "" : Path.GetDirectoryName(effectiveModsDir) ?? ""),
            EfmiDetected = env?.EfmiDetected ?? false,
            HasD3d11 = env?.HasD3d11 ?? false,
            HasD3dxIni = env?.HasD3dxIni ?? false,
        };

        if (string.IsNullOrEmpty(effectiveModsDir) || !Directory.Exists(effectiveModsDir))
            return result;

        var canonicalRoot = GetCanonicalDirectoryPath(effectiveModsDir);
        var entries = new List<ModEntry>();
        var seenRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var topDir in SafeGetDirectories(canonicalRoot))
        {
            var topName = Path.GetFileName(topDir);
            if (string.IsNullOrEmpty(topName) || topName.StartsWith('.'))
                continue;

            if (!IsPathContained(canonicalRoot, topDir))
                continue;

            var topDisabled = IsDisabledFolderName(topName);
            var hasDirectIni = HasDirectIniFile(topDir);

            if (hasDirectIni || topDisabled)
            {
                AddModEntry(entries, seenRelPaths, canonicalRoot, topDir, explicitCategory: null);
                continue;
            }

            // Check 1-level category subfolders (e.g. Mods/Perlica/Perlica_Maid/*.ini)
            var childMods = new List<string>();
            foreach (var subDir in SafeGetDirectories(topDir))
            {
                var subName = Path.GetFileName(subDir);
                if (string.IsNullOrEmpty(subName) || subName.StartsWith('.'))
                    continue;
                if (!IsPathContained(canonicalRoot, subDir))
                    continue;
                if (ContainsIniRecursive(canonicalRoot, subDir))
                    childMods.Add(subDir);
            }

            if (childMods.Count > 0)
            {
                foreach (var childDir in childMods)
                {
                    AddModEntry(entries, seenRelPaths, canonicalRoot, childDir, explicitCategory: topName);
                }
            }
            else
            {
                AddModEntry(entries, seenRelPaths, canonicalRoot, topDir, explicitCategory: null);
            }
        }

        entries.Sort(static (a, b) =>
        {
            var cmp = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase);
        });

        result.Mods = entries;
        result.TotalCount = entries.Count;
        result.EnabledCount = entries.Count(static m => m.Enabled);
        return result;
    }

    public static string ToggleMod(string modsDir, string relativePath, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(modsDir))
            throw new ArgumentException("Mods directory is required.", nameof(modsDir));
        if (!Directory.Exists(modsDir))
            throw new DirectoryNotFoundException($"Mods directory does not exist: {modsDir}");

        var (canonicalRoot, targetDir) = ResolveSafeModDirectory(modsDir, relativePath);
        if (!Directory.Exists(targetDir))
            throw new DirectoryNotFoundException($"Mod folder does not exist: {relativePath}");

        var parentDir = Path.GetDirectoryName(targetDir)
            ?? throw new InvalidOperationException("Cannot determine parent directory of mod folder.");
        var currentName = Path.GetFileName(targetDir);
        var currentlyEnabled = !IsDisabledFolderName(currentName);

        if (currentlyEnabled == enabled)
            return ToNormalizedRelativePath(canonicalRoot, targetDir);

        string newName;
        if (enabled)
        {
            newName = StripDisabledPrefix(currentName);
            if (string.IsNullOrWhiteSpace(newName))
                throw new InvalidOperationException($"Cannot enable mod folder '{currentName}': stripped name is empty.");
        }
        else
        {
            newName = DisabledPrefix + currentName;
        }

        var destinationDir = Path.GetFullPath(Path.Combine(parentDir, newName));
        if (!IsStrictSubPath(canonicalRoot, destinationDir))
            throw new UnauthorizedAccessException("Computed destination path escapes the Mods directory.");

        if (Directory.Exists(destinationDir) || File.Exists(destinationDir))
            throw new IOException($"Cannot rename '{currentName}' to '{newName}' because the destination already exists.");

        Directory.Move(targetDir, destinationDir);
        return ToNormalizedRelativePath(canonicalRoot, destinationDir);
    }

    public static bool IsDisabledFolderName(string folderName)
    {
        if (string.IsNullOrEmpty(folderName))
            return false;

        return folderName.StartsWith(DisabledPrefix, StringComparison.OrdinalIgnoreCase) ||
               folderName.StartsWith(DisabledSpacePrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static string StripDisabledPrefix(string folderName)
    {
        if (string.IsNullOrEmpty(folderName))
            return "";

        var result = folderName;
        while (true)
        {
            if (result.StartsWith(DisabledPrefix, StringComparison.OrdinalIgnoreCase))
                result = result[DisabledPrefix.Length..];
            else if (result.StartsWith(DisabledSpacePrefix, StringComparison.OrdinalIgnoreCase))
                result = result[DisabledSpacePrefix.Length..].TrimStart();
            else
                break;
        }

        return result.Trim();
    }

    public static (string CanonicalRoot, string CanonicalTarget) ResolveSafeModDirectory(string modsDir, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("Relative mod path is required.", nameof(relativePath));

        var trimmed = relativePath.Trim();
        if (trimmed.Contains('\0') || Path.IsPathRooted(trimmed) || trimmed.Contains(':'))
            throw new UnauthorizedAccessException($"Invalid relative mod path: '{relativePath}'.");

        var segments = trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            throw new UnauthorizedAccessException($"Invalid relative mod path: '{relativePath}'.");

        foreach (var seg in segments)
        {
            if (seg == "." || seg == "..")
                throw new UnauthorizedAccessException($"Path traversal is not allowed: '{relativePath}'.");
        }

        var canonicalRoot = GetCanonicalDirectoryPath(modsDir);
        var combined = canonicalRoot;
        foreach (var seg in segments)
        {
            combined = Path.Combine(combined, seg);
        }

        var fullTarget = Path.GetFullPath(combined);
        if (!IsStrictSubPath(canonicalRoot, fullTarget))
            throw new UnauthorizedAccessException($"Mod path escapes Mods directory: '{relativePath}'.");

        if (!IsPathContained(canonicalRoot, fullTarget))
            throw new UnauthorizedAccessException($"Mod path escapes Mods directory via symbolic link or junction: '{relativePath}'.");

        return (canonicalRoot, fullTarget);
    }

    private static void AddModEntry(
        List<ModEntry> entries,
        HashSet<string> seenRelPaths,
        string canonicalRoot,
        string modDir,
        string? explicitCategory)
    {
        var relPath = ToNormalizedRelativePath(canonicalRoot, modDir);
        if (!seenRelPaths.Add(relPath))
            return;

        var folderName = Path.GetFileName(modDir);
        var enabled = !IsDisabledFolderName(folderName);
        var stripped = StripDisabledPrefix(folderName);
        var displayName = string.IsNullOrWhiteSpace(stripped) ? folderName : stripped;

        var (iniCount, fileCount, sizeBytes, firstIniName) = ScanModMetrics(canonicalRoot, modDir);
        var previewDataUrl = TryLoadPreviewDataUrl(canonicalRoot, modDir);
        var category = !string.IsNullOrWhiteSpace(explicitCategory)
            ? explicitCategory
            : InferCategory(displayName, firstIniName);

        var parentRel = Path.GetDirectoryName(relPath)?.Replace('\\', '/') ?? "";
        var stableId = string.IsNullOrEmpty(parentRel)
            ? displayName.ToLowerInvariant()
            : $"{parentRel}/{displayName}".ToLowerInvariant();

        entries.Add(new ModEntry
        {
            Id = stableId,
            FolderName = folderName,
            DisplayName = displayName,
            Enabled = enabled,
            Category = category,
            IniCount = iniCount,
            FileCount = fileCount,
            SizeBytes = sizeBytes,
            PreviewDataUrl = previewDataUrl,
            RelativePath = relPath,
        });
    }

    private static (int IniCount, int FileCount, long SizeBytes, string? FirstIniName) ScanModMetrics(
        string canonicalRoot,
        string modDir)
    {
        var iniCount = 0;
        var fileCount = 0;
        long sizeBytes = 0;
        string? firstIniName = null;

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((modDir, 0));
        var visitedCanonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            canonicalRoot,
            GetCanonicalDirectoryPath(modDir),
        };
        var visitedDirs = 1;

        while (queue.Count > 0)
        {
            var (current, depth) = queue.Dequeue();

            foreach (var file in SafeGetFiles(current))
            {
                if (fileCount >= MaxScannedFiles)
                    break;

                try
                {
                    var fi = new FileInfo(file);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 && !IsFileContained(canonicalRoot, fi))
                        continue;

                    fileCount++;
                    sizeBytes += fi.Length;
                    if (fi.Extension.Equals(".ini", StringComparison.OrdinalIgnoreCase))
                    {
                        iniCount++;
                        firstIniName ??= Path.GetFileNameWithoutExtension(fi.Name);
                    }
                }
                catch
                {
                    // Skip unreadable files
                }
            }

            if (depth >= MaxScanDepth || visitedDirs >= MaxScannedDirectories || fileCount >= MaxScannedFiles)
                continue;

            foreach (var sub in SafeGetDirectories(current))
            {
                if (visitedDirs >= MaxScannedDirectories)
                    break;
                if (IsDirectoryReparsePoint(sub))
                    continue;
                if (!IsPathContained(canonicalRoot, sub))
                    continue;

                var canonicalSub = GetCanonicalDirectoryPath(sub);
                if (visitedCanonical.Add(canonicalSub))
                {
                    visitedDirs++;
                    queue.Enqueue((sub, depth + 1));
                }
            }
        }

        return (iniCount, fileCount, sizeBytes, firstIniName);
    }

    private static string? TryLoadPreviewDataUrl(string canonicalRoot, string modDir)
    {
        var candidates = new List<string>();
        candidates.AddRange(SafeGetFiles(modDir));
        foreach (var sub in SafeGetDirectories(modDir))
        {
            if (!IsDirectoryReparsePoint(sub) && IsPathContained(canonicalRoot, sub))
                candidates.AddRange(SafeGetFiles(sub));
        }

        var imageFiles = candidates
            .Where(static path => PreviewExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(static path => GetPreviewPriority(path))
            .ThenBy(static path => path, StringComparer.OrdinalIgnoreCase);

        foreach (var path in imageFiles)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxPreviewBytes)
                    continue;
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 && !IsFileContained(canonicalRoot, fi))
                    continue;

                var mime = fi.Extension.ToLowerInvariant() switch
                {
                    ".png" => "image/png",
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".webp" => "image/webp",
                    _ => null,
                };
                if (mime is null)
                    continue;

                var bytes = File.ReadAllBytes(fi.FullName);
                return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
            }
            catch
            {
                // Skip unreadable preview image
            }
        }

        return null;
    }

    private static int GetPreviewPriority(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        if (name.Contains("preview", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (name.Contains("thumb", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("cover", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (name.Contains("icon", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 3;
    }

    private static string InferCategory(string displayName, string? firstIniName)
    {
        var combined = $"{displayName} {firstIniName ?? ""}";
        foreach (var (category, tokens) in CategoryHints)
        {
            foreach (var token in tokens)
            {
                if (combined.Contains(token, StringComparison.OrdinalIgnoreCase))
                    return category;
            }
        }
        return "General";
    }

    private static bool HasDirectIniFile(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.ini", SearchOption.TopDirectoryOnly).Any();
        }
        catch
        {
            return false;
        }
    }

    private static bool ContainsIniRecursive(string canonicalRoot, string dir)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((dir, 0));
        var visitedCanonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            canonicalRoot,
            GetCanonicalDirectoryPath(dir),
        };
        var visitedDirs = 1;

        while (queue.Count > 0)
        {
            var (cur, depth) = queue.Dequeue();
            if (HasDirectIniFile(cur))
                return true;

            if (depth >= MaxScanDepth || visitedDirs >= MaxScannedDirectories)
                continue;

            foreach (var sub in SafeGetDirectories(cur))
            {
                if (visitedDirs >= MaxScannedDirectories)
                    break;
                if (IsDirectoryReparsePoint(sub))
                    continue;
                if (!IsPathContained(canonicalRoot, sub))
                    continue;

                var canonicalSub = GetCanonicalDirectoryPath(sub);
                if (visitedCanonical.Add(canonicalSub))
                {
                    visitedDirs++;
                    queue.Enqueue((sub, depth + 1));
                }
            }
        }
        return false;
    }

    private static bool IsDirectoryReparsePoint(string dir)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
    }

    private static bool HasFileInEither(string primaryDir, string secondaryDir, string fileName)
    {
        if (!string.IsNullOrEmpty(primaryDir) && File.Exists(Path.Combine(primaryDir, fileName)))
            return true;
        if (!string.IsNullOrEmpty(secondaryDir) && File.Exists(Path.Combine(secondaryDir, fileName)))
            return true;
        return false;
    }

    private static string NormalizeDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        try
        {
            return Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return "";
        }
    }

    private static string GetCanonicalDirectoryPath(string dir)
    {
        var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        try
        {
            var info = new DirectoryInfo(full);
            var resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is not null)
                return Path.GetFullPath(resolved.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            // Keep normalized path
        }
        return full;
    }

    private static bool IsStrictSubPath(string canonicalRoot, string candidatePath)
    {
        var root = canonicalRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(candidatePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPathContained(string canonicalRoot, string candidateDir)
    {
        var root = canonicalRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(candidateDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!IsStrictSubPath(root, full))
            return false;

        var cursor = full;
        while (!string.IsNullOrEmpty(cursor) && cursor.Length > root.Length)
        {
            try
            {
                var info = new DirectoryInfo(cursor);
                if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null)
                        return false;

                    var targetFull = Path.GetFullPath(target.FullName)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!IsStrictSubPath(root, targetFull))
                    {
                        return false;
                    }
                }
            }
            catch
            {
                return false;
            }

            var parent = Path.GetDirectoryName(cursor);
            if (string.IsNullOrEmpty(parent) || parent.Equals(cursor, StringComparison.OrdinalIgnoreCase))
                break;
            cursor = parent;
        }

        return true;
    }

    private static bool IsFileContained(string canonicalRoot, FileInfo fileInfo)
    {
        try
        {
            var target = fileInfo.ResolveLinkTarget(returnFinalTarget: true);
            if (target is null)
                return false;
            return IsStrictSubPath(canonicalRoot, target.FullName);
        }
        catch
        {
            return false;
        }
    }

    private static string ToNormalizedRelativePath(string root, string target) =>
        Path.GetRelativePath(root, target).Replace('\\', '/');

    private static IEnumerable<string> SafeGetDirectories(string dir)
    {
        try
        {
            return Directory.GetDirectories(dir);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeGetFiles(string dir)
    {
        try
        {
            return Directory.GetFiles(dir);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
