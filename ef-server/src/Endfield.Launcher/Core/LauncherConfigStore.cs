using System.IO;
using System.Text;
using System.Text.Json;

namespace Endfield.Launcher.Core;

public sealed class LauncherConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly int[] TransientRetryDelaysMs = [30, 60, 120, 200, 300];
    private readonly object _sync = new();
    private LauncherConfig? _lastKnownGood;

    public string WorkspaceRoot { get; }
    public string LocalDir { get; }
    public string ConfigPath { get; }
    public string ClientStatePath { get; }

    public LauncherConfigStore(string workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
            throw new ArgumentException("Workspace root is required.", nameof(workspaceRoot));

        WorkspaceRoot = Path.GetFullPath(workspaceRoot);
        LocalDir = Path.Combine(WorkspaceRoot, ".local");
        ConfigPath = Path.Combine(LocalDir, "launcher_config.json");
        ClientStatePath = Path.Combine(LocalDir, "client_state.json");
    }

    public LauncherConfig Load()
    {
        lock (_sync)
        {
            LauncherConfig config;
            if (File.Exists(ConfigPath))
            {
                var raw = ReadAllTextWithRetry(ConfigPath);
                LauncherConfig? deserialized;
                try
                {
                    deserialized = JsonSerializer.Deserialize<LauncherConfig>(raw, JsonOptions);
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException(
                        $"Launcher configuration file '{ConfigPath}' contains invalid JSON and was not overwritten.",
                        ex);
                }

                if (deserialized is null)
                {
                    throw new InvalidDataException(
                        $"Launcher configuration file '{ConfigPath}' deserialized to null and was not overwritten.");
                }

                config = deserialized;
            }
            else
            {
                config = new LauncherConfig();
            }

            if (string.IsNullOrWhiteSpace(config.ExePath))
            {
                var fallbackExe = TryReadClientStateExePath();
                if (!string.IsNullOrWhiteSpace(fallbackExe))
                    config.ExePath = fallbackExe;
            }

            config.Normalize();
            _lastKnownGood = config.Clone();
            return config;
        }
    }

    public bool TryLoadReadOnly(out LauncherConfig? config, out Exception? error)
    {
        try
        {
            config = Load();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                config = _lastKnownGood?.Clone();
            }
            error = ex;
            return false;
        }
    }

    public LauncherConfig Save(LauncherConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        lock (_sync)
        {
            var normalized = config.Clone();
            normalized.Normalize();

            Directory.CreateDirectory(LocalDir);
            var json = JsonSerializer.Serialize(normalized, JsonOptions) + Environment.NewLine;
            var tmpPath = Path.Combine(LocalDir, $"launcher_config.{Guid.NewGuid():N}.tmp");
            try
            {
                ExecuteIoWithRetry(() => File.WriteAllText(tmpPath, json, Utf8NoBom));
                ExecuteIoWithRetry(() => File.Move(tmpPath, ConfigPath, overwrite: true));
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }

            _lastKnownGood = normalized.Clone();
            return normalized;
        }
    }

    public LauncherConfig Update(JsonElement patch)
    {
        lock (_sync)
        {
            var current = Load();
            if (patch.ValueKind == JsonValueKind.Object)
                ApplyPatch(current, patch);

            return Save(current);
        }
    }

    public static void ApplyPatch(LauncherConfig target, JsonElement patch)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (patch.ValueKind != JsonValueKind.Object)
            return;

        foreach (var prop in patch.EnumerateObject())
        {
            var key = prop.Name;
            var val = prop.Value;

            if (key.Equals("exePath", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var exePath))
                target.ExePath = exePath;
            else if (key.Equals("region", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var region))
                target.Region = region;
            else if (key.Equals("confAddr", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var confAddr))
                target.ConfAddr = confAddr;
            else if (key.Equals("gameAddr", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var gameAddr))
                target.GameAddr = gameAddr;
            else if (key.Equals("adminAddr", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var adminAddr))
                target.AdminAddr = adminAddr;
            else if (key.Equals("publicHost", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var publicHost))
                target.PublicHost = publicHost;
            else if (key.Equals("remoteConfUrl", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var remoteConfUrl))
                target.RemoteConfUrl = remoteConfUrl;
            else if (key.Equals("renderer", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var renderer))
                target.Renderer = renderer;
            else if (key.Equals("launchOverlay", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var launchOverlay))
                target.LaunchOverlay = launchOverlay;
            else if (key.Equals("enableEfmiMods", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var enableEfmiMods))
                target.EnableEfmiMods = enableEfmiMods;
            else if (key.Equals("efmiDir", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var efmiDir))
                target.EfmiDir = efmiDir;
            else if (key.Equals("noAdmin", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var noAdmin))
                target.NoAdmin = noAdmin;
            else if (key.Equals("autoOpenGm", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var autoOpenGm))
                target.AutoOpenGm = autoOpenGm;
            else if (key.Equals("theme", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var theme))
                target.Theme = theme;
            else if (key.Equals("lang", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var lang))
                target.Lang = lang;
            else if (key.Equals("selectedCharacterId", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var selectedCharacterId))
                target.SelectedCharacterId = selectedCharacterId;
            else if (key.Equals("selectedSceneId", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var selectedSceneId))
                target.SelectedSceneId = selectedSceneId;
            else if (key.Equals("glassTone", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var glassTone))
                target.GlassTone = glassTone;
            else if (key.Equals("heroPopout", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var heroPopout))
                target.HeroPopout = heroPopout;
            else if (key.Equals("heroParallax", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var heroParallax))
                target.HeroParallax = heroParallax;
            else if (key.Equals("particlesEnabled", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var particlesEnabled))
                target.ParticlesEnabled = particlesEnabled;
            else if (key.Equals("heroX", StringComparison.OrdinalIgnoreCase) && TryReadInt(val, out var heroX))
                target.HeroX = heroX;
            else if (key.Equals("heroY", StringComparison.OrdinalIgnoreCase) && TryReadInt(val, out var heroY))
                target.HeroY = heroY;
            else if (key.Equals("heroScale", StringComparison.OrdinalIgnoreCase) && TryReadInt(val, out var heroScale))
                target.HeroScale = heroScale;
            else if (key.Equals("bgBlur", StringComparison.OrdinalIgnoreCase) && TryReadInt(val, out var bgBlur))
                target.BgBlur = bgBlur;
            else if (key.Equals("bgBrightness", StringComparison.OrdinalIgnoreCase) && TryReadInt(val, out var bgBrightness))
                target.BgBrightness = bgBrightness;
            else if (key.Equals("hideHero", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var hideHero))
                target.HideHero = hideHero;
            else if (key.Equals("customHeroUrl", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var customHeroUrl))
                target.CustomHeroUrl = customHeroUrl;
            else if (key.Equals("customBgUrl", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var customBgUrl))
                target.CustomBgUrl = customBgUrl;
            else if (key.Equals("customBgIsVideo", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var customBgIsVideo))
                target.CustomBgIsVideo = customBgIsVideo;
            else if (key.Equals("voiceEnabled", StringComparison.OrdinalIgnoreCase) && TryReadBool(val, out var voiceEnabled))
                target.VoiceEnabled = voiceEnabled;
            else if (key.Equals("voiceLang", StringComparison.OrdinalIgnoreCase) && TryReadString(val, out var voiceLang))
                target.VoiceLang = voiceLang;
            else if (key.Equals("voiceVolume", StringComparison.OrdinalIgnoreCase) && TryReadInt(val, out var voiceVolume))
                target.VoiceVolume = voiceVolume;
        }

        target.Normalize();
    }

    public string? TryReadClientStateExePath()
    {
        if (!File.Exists(ClientStatePath))
            return null;

        try
        {
            var raw = ReadAllTextWithRetry(ClientStatePath);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("exePath", StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.String)
                {
                    var val = prop.Value.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                        return val;
                }
            }
        }
        catch
        {
            // Ignore malformed client_state.json
        }

        return null;
    }

    private static bool TryReadString(JsonElement el, out string value)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            value = el.GetString() ?? "";
            return true;
        }
        if (el.ValueKind == JsonValueKind.Null)
        {
            value = "";
            return true;
        }
        value = "";
        return false;
    }

    private static bool TryReadBool(JsonElement el, out bool value)
    {
        if (el.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }
        if (el.ValueKind == JsonValueKind.False)
        {
            value = false;
            return true;
        }
        value = false;
        return false;
    }

    private static bool TryReadInt(JsonElement el, out int value)
    {
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt32(out value))
                return true;
            if (el.TryGetDouble(out var dbl) && !double.IsNaN(dbl) && !double.IsInfinity(dbl))
            {
                value = (int)Math.Round(dbl);
                return true;
            }
        }
        value = 0;
        return false;
    }

    private static string ReadAllTextWithRetry(string path) =>
        ExecuteIoWithRetry(() =>
        {
            using var fs = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        });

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
