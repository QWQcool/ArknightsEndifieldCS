using System.IO;
using System.Text;
using System.Text.Json;

namespace Endfield.Launcher.Core;

public static class LauncherMediaStore
{
    public const string UiVirtualHost = "launcher.endfield.local";
    public const string UserMediaVirtualHost = "user-media.endfield.local";
    public const string UiEntryUrl = $"https://{UiVirtualHost}/index.html";
    public const string UserMediaBaseUrl = $"https://{UserMediaVirtualHost}/";

    public const long MaxMediaFileBytes = 200L * 1024 * 1024; // 200 MB

    private static readonly HashSet<string> AllowedHeroExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".webp", ".jpg", ".jpeg", ".gif",
    };

    private static readonly HashSet<string> AllowedBgExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".mp4", ".webm",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm",
    };

    public static bool IsAllowedInternalNavigationUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return false;

        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
            return false;

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!parsed.IsDefaultPort || !string.IsNullOrEmpty(parsed.UserInfo))
            return false;

        return parsed.Host.Equals(UiVirtualHost, StringComparison.OrdinalIgnoreCase) ||
               parsed.Host.Equals(UserMediaVirtualHost, StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeKind(string? kind)
    {
        var trimmed = (kind ?? "").Trim().ToLowerInvariant();
        return trimmed switch
        {
            "hero" or "character" or "portrait" => "hero",
            "bg" or "background" or "scene" => "bg",
            _ => throw new ArgumentException($"Unsupported media kind '{kind}'. Expected 'hero' or 'bg'."),
        };
    }

    public static bool IsAllowedExtension(string normalizedKind, string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return false;

        var ext = extension.StartsWith('.') ? extension : "." + extension;
        return normalizedKind == "hero"
            ? AllowedHeroExtensions.Contains(ext)
            : AllowedBgExtensions.Contains(ext);
    }

    public static bool IsVideoExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return false;
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        return VideoExtensions.Contains(ext);
    }

    public static bool ContainsTraversalSegment(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        if (path.Contains('\0'))
            return true;

        var segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            if (seg == "..")
                return true;
        }
        return false;
    }

    public static string SanitizeFileStem(string? rawName)
    {
        var baseName = string.IsNullOrWhiteSpace(rawName)
            ? "media"
            : Path.GetFileNameWithoutExtension(rawName.Replace('\\', '/'));

        var sb = new StringBuilder(Math.Min(baseName.Length, 40));
        var lastUnderscore = false;
        foreach (var ch in baseName)
        {
            if (sb.Length >= 40)
                break;

            if ((ch >= 'a' && ch <= 'z') ||
                (ch >= 'A' && ch <= 'Z') ||
                (ch >= '0' && ch <= '9') ||
                ch == '-')
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastUnderscore = false;
            }
            else if (!lastUnderscore && sb.Length > 0)
            {
                sb.Append('_');
                lastUnderscore = true;
            }
        }

        var cleaned = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(cleaned) ? "media" : cleaned;
    }

    public static string ValidateSourceFilePath(string sourcePath, string normalizedKind)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Media source path is required.", nameof(sourcePath));

        var trimmed = sourcePath.Trim();
        if (ContainsTraversalSegment(trimmed))
            throw new UnauthorizedAccessException($"Path traversal is not permitted in media path: '{sourcePath}'.");

        if (!Path.IsPathRooted(trimmed))
            throw new UnauthorizedAccessException($"Media source path must be an absolute path: '{sourcePath}'.");

        var fullPath = Path.GetFullPath(trimmed);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Media file does not exist: {fullPath}", fullPath);

        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        if (!IsAllowedExtension(normalizedKind, ext))
        {
            var expected = normalizedKind == "hero"
                ? "PNG / WebP / JPG / GIF"
                : "PNG / JPG / WebP / GIF / MP4 / WebM";
            throw new ArgumentException($"Unsupported file extension '{ext}' for {normalizedKind}. Allowed: {expected}.");
        }

        var info = new FileInfo(fullPath);
        ValidateFileSize(info.Length);

        return fullPath;
    }

    public static void ValidateFileSize(long sizeBytes)
    {
        if (sizeBytes <= 0)
            throw new InvalidOperationException("Media file is empty (0 bytes).");
        if (sizeBytes > MaxMediaFileBytes)
            throw new InvalidOperationException($"Media file exceeds the 200 MB limit ({sizeBytes / (1024 * 1024)} MB).");
    }

    public static CustomMediaImportResult ImportFromFile(
        string userMediaDir,
        string kind,
        string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(userMediaDir))
            throw new ArgumentException("User media directory is required.", nameof(userMediaDir));

        var normalizedKind = NormalizeKind(kind);
        var fullSource = ValidateSourceFilePath(sourcePath, normalizedKind);
        var ext = Path.GetExtension(fullSource).ToLowerInvariant();
        var destDir = Path.GetFullPath(userMediaDir);
        Directory.CreateDirectory(destDir);

        var destFileName = BuildUniqueFileName(normalizedKind, Path.GetFileName(fullSource), ext);
        var destPath = ResolveSafeDestinationPath(destDir, destFileName);
        var tmpPath = ResolveSafeDestinationPath(destDir, $".tmp_{Guid.NewGuid():N}{ext}");

        try
        {
            File.Copy(fullSource, tmpPath, overwrite: true);
            File.Move(tmpPath, destPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }

        return new CustomMediaImportResult
        {
            Url = UserMediaBaseUrl + Uri.EscapeDataString(destFileName),
            FileName = destFileName,
            Kind = normalizedKind,
            IsVideo = IsVideoExtension(ext),
            Cancelled = false,
        };
    }

    public static CustomMediaImportResult ImportFromBytes(
        string userMediaDir,
        string kind,
        string originalFileName,
        byte[] data)
    {
        if (string.IsNullOrWhiteSpace(userMediaDir))
            throw new ArgumentException("User media directory is required.", nameof(userMediaDir));
        ArgumentNullException.ThrowIfNull(data);

        var normalizedKind = NormalizeKind(kind);
        if (string.IsNullOrWhiteSpace(originalFileName) || ContainsTraversalSegment(originalFileName))
            throw new UnauthorizedAccessException($"Invalid media file name: '{originalFileName}'.");

        var ext = Path.GetExtension(originalFileName).ToLowerInvariant();
        if (!IsAllowedExtension(normalizedKind, ext))
        {
            var expected = normalizedKind == "hero"
                ? "PNG / WebP / JPG / GIF"
                : "PNG / JPG / WebP / GIF / MP4 / WebM";
            throw new ArgumentException($"Unsupported file extension '{ext}' for {normalizedKind}. Allowed: {expected}.");
        }

        ValidateFileSize(data.Length);

        var destDir = Path.GetFullPath(userMediaDir);
        Directory.CreateDirectory(destDir);

        var destFileName = BuildUniqueFileName(normalizedKind, originalFileName, ext);
        var destPath = ResolveSafeDestinationPath(destDir, destFileName);
        var tmpPath = ResolveSafeDestinationPath(destDir, $".tmp_{Guid.NewGuid():N}{ext}");

        try
        {
            File.WriteAllBytes(tmpPath, data);
            File.Move(tmpPath, destPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }

        return new CustomMediaImportResult
        {
            Url = UserMediaBaseUrl + Uri.EscapeDataString(destFileName),
            FileName = destFileName,
            Kind = normalizedKind,
            IsVideo = IsVideoExtension(ext),
            Cancelled = false,
        };
    }

    public static CustomMediaInventory ScanUserMedia(string userMediaDir)
    {
        var fullDir = string.IsNullOrWhiteSpace(userMediaDir) ? "" : Path.GetFullPath(userMediaDir);
        var heroList = new List<CustomMediaEntry>();
        var bgList = new List<CustomMediaEntry>();

        if (!string.IsNullOrEmpty(fullDir) && Directory.Exists(fullDir))
        {
            try
            {
                var files = new DirectoryInfo(fullDir)
                    .EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                    .OrderByDescending(static f => f.LastWriteTimeUtc);

                foreach (var file in files)
                {
                    if (file.Name.StartsWith('.'))
                        continue;

                    var ext = file.Extension.ToLowerInvariant();
                    if (file.Name.StartsWith("hero_", StringComparison.OrdinalIgnoreCase) &&
                        AllowedHeroExtensions.Contains(ext))
                    {
                        heroList.Add(new CustomMediaEntry
                        {
                            FileName = file.Name,
                            Kind = "hero",
                            Url = UserMediaBaseUrl + Uri.EscapeDataString(file.Name),
                            IsVideo = false,
                            SizeBytes = file.Length,
                            ModifiedUtc = file.LastWriteTimeUtc.ToString("u"),
                        });
                    }
                    else if (file.Name.StartsWith("bg_", StringComparison.OrdinalIgnoreCase) &&
                             AllowedBgExtensions.Contains(ext))
                    {
                        bgList.Add(new CustomMediaEntry
                        {
                            FileName = file.Name,
                            Kind = "bg",
                            Url = UserMediaBaseUrl + Uri.EscapeDataString(file.Name),
                            IsVideo = IsVideoExtension(ext),
                            SizeBytes = file.Length,
                            ModifiedUtc = file.LastWriteTimeUtc.ToString("u"),
                        });
                    }
                }
            }
            catch
            {
                // Ignore transient scan errors
            }
        }

        return new CustomMediaInventory
        {
            Directory = fullDir,
            Hero = heroList,
            Bg = bgList,
        };
    }

    public static MediaCatalogResult ReadCatalog(string? catalogJsonPath, string userMediaDir)
    {
        var result = new MediaCatalogResult
        {
            Version = 1,
            CustomMedia = ScanUserMedia(userMediaDir),
        };

        if (string.IsNullOrWhiteSpace(catalogJsonPath) || !File.Exists(catalogJsonPath))
            return result;

        try
        {
            var raw = File.ReadAllText(catalogJsonPath, Encoding.UTF8);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return result;

            if (TryGetPropertyIgnoreCase(root, "version", out var verEl) &&
                verEl.ValueKind == JsonValueKind.Number &&
                verEl.TryGetInt32(out var ver))
            {
                result.Version = ver;
            }

            if (TryGetPropertyIgnoreCase(root, "defaultCharacterId", out var defCharEl) &&
                defCharEl.ValueKind == JsonValueKind.String)
            {
                result.DefaultCharacterId = defCharEl.GetString() ?? "";
            }

            if (TryGetPropertyIgnoreCase(root, "defaultSceneId", out var defSceneEl) &&
                defSceneEl.ValueKind == JsonValueKind.String)
            {
                result.DefaultSceneId = defSceneEl.GetString() ?? "";
            }

            if (TryGetPropertyIgnoreCase(root, "characters", out var charsEl) &&
                charsEl.ValueKind == JsonValueKind.Array)
            {
                var list = new List<JsonElement>();
                foreach (var item in charsEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                        list.Add(item.Clone());
                }
                result.Characters = list;
            }

            if (TryGetPropertyIgnoreCase(root, "scenes", out var scenesEl) &&
                scenesEl.ValueKind == JsonValueKind.Array)
            {
                var list = new List<JsonElement>();
                foreach (var item in scenesEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                        list.Add(item.Clone());
                }
                result.Scenes = list;
            }
        }
        catch
        {
            // Return safe empty catalog on parse error
        }

        return result;
    }

    private static string BuildUniqueFileName(string normalizedKind, string rawFileName, string lowerExt)
    {
        var stem = SanitizeFileStem(rawFileName);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var nonce = Guid.NewGuid().ToString("N")[..8];
        return $"{normalizedKind}_{stamp}_{nonce}_{stem}{lowerExt}";
    }

    private static string ResolveSafeDestinationPath(string canonicalDestDir, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName.Contains('/') ||
            fileName.Contains('\\') ||
            fileName.Contains(".."))
        {
            throw new UnauthorizedAccessException($"Unsafe destination file name: '{fileName}'.");
        }

        var fullDest = Path.GetFullPath(Path.Combine(canonicalDestDir, fileName));
        var dirWithSep = canonicalDestDir.EndsWith(Path.DirectorySeparatorChar)
            ? canonicalDestDir
            : canonicalDestDir + Path.DirectorySeparatorChar;

        if (!fullDest.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Computed destination path escapes the user media directory.");

        return fullDest;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
