using System.Text.Json;
using System.Text.Json.Serialization;

namespace Endfield.Launcher.Core;

public sealed class LauncherConfig
{
    public string ExePath { get; set; } = "";
    public string Region { get; set; } = "Auto";
    public string ConfAddr { get; set; } = "127.0.0.1:10001";
    public string GameAddr { get; set; } = "127.0.0.1:30000";
    public string AdminAddr { get; set; } = "127.0.0.1:10088";
    public string PublicHost { get; set; } = "";
    public string RemoteConfUrl { get; set; } = "";
    public string Renderer { get; set; } = "auto";
    public bool LaunchOverlay { get; set; } = true;
    public bool EnableEfmiMods { get; set; } = false;
    public string EfmiDir { get; set; } = "";
    public bool NoAdmin { get; set; } = false;
    public bool AutoOpenGm { get; set; } = false;
    public string Theme { get; set; } = "light";
    public string Lang { get; set; } = "zh";

    // V2 Pop-Out Glass & Character Stage preferences
    public string SelectedCharacterId { get; set; } = "";
    public string SelectedSceneId { get; set; } = "";
    public string GlassTone { get; set; } = "dark";
    public bool HeroPopout { get; set; } = true;
    public bool HeroParallax { get; set; } = true;
    public bool ParticlesEnabled { get; set; } = true;
    public int HeroX { get; set; } = 0;
    public int HeroY { get; set; } = 0;
    public int HeroScale { get; set; } = 100;
    public int BgBlur { get; set; } = 0;
    public int BgBrightness { get; set; } = 96;
    public bool HideHero { get; set; } = false;
    public string CustomHeroUrl { get; set; } = "";
    public string CustomBgUrl { get; set; } = "";
    public bool CustomBgIsVideo { get; set; } = false;

    // V2.1 Operator Voice preferences
    public bool VoiceEnabled { get; set; } = true;
    public string VoiceLang { get; set; } = "auto";
    public int VoiceVolume { get; set; } = 85;

    // V2.2 Dual-Mode Official/Private Launch Guardrails & Onboarding
    public string LaunchMode { get; set; } = "private";
    public string OfficialExePath { get; set; } = "";
    public string OfficialLauncherPath { get; set; } = "";
    public string OfficialLaunchTarget { get; set; } = "launcher";
    public bool OfficialRestoreSdk { get; set; } = true;
    public bool OfficialStopOverlay { get; set; } = true;
    public bool OfficialStopServer { get; set; } = true;
    public bool OfficialCleanResidue { get; set; } = true;
    public string OfficialEfmiPolicy { get; set; } = "stash";
    public bool OfficialConfirmBeforeLaunch { get; set; } = true;
    public bool OnboardingDismissed { get; set; } = false;

    public LauncherConfig Clone() => new()
    {
        ExePath = ExePath,
        Region = Region,
        ConfAddr = ConfAddr,
        GameAddr = GameAddr,
        AdminAddr = AdminAddr,
        PublicHost = PublicHost,
        RemoteConfUrl = RemoteConfUrl,
        Renderer = Renderer,
        LaunchOverlay = LaunchOverlay,
        EnableEfmiMods = EnableEfmiMods,
        EfmiDir = EfmiDir,
        NoAdmin = NoAdmin,
        AutoOpenGm = AutoOpenGm,
        Theme = Theme,
        Lang = Lang,
        SelectedCharacterId = SelectedCharacterId,
        SelectedSceneId = SelectedSceneId,
        GlassTone = GlassTone,
        HeroPopout = HeroPopout,
        HeroParallax = HeroParallax,
        ParticlesEnabled = ParticlesEnabled,
        HeroX = HeroX,
        HeroY = HeroY,
        HeroScale = HeroScale,
        BgBlur = BgBlur,
        BgBrightness = BgBrightness,
        HideHero = HideHero,
        CustomHeroUrl = CustomHeroUrl,
        CustomBgUrl = CustomBgUrl,
        CustomBgIsVideo = CustomBgIsVideo,
        VoiceEnabled = VoiceEnabled,
        VoiceLang = VoiceLang,
        VoiceVolume = VoiceVolume,
        LaunchMode = LaunchMode,
        OfficialExePath = OfficialExePath,
        OfficialLauncherPath = OfficialLauncherPath,
        OfficialLaunchTarget = OfficialLaunchTarget,
        OfficialRestoreSdk = OfficialRestoreSdk,
        OfficialStopOverlay = OfficialStopOverlay,
        OfficialStopServer = OfficialStopServer,
        OfficialCleanResidue = OfficialCleanResidue,
        OfficialEfmiPolicy = OfficialEfmiPolicy,
        OfficialConfirmBeforeLaunch = OfficialConfirmBeforeLaunch,
        OnboardingDismissed = OnboardingDismissed,
    };

    public void Normalize()
    {
        ExePath = (ExePath ?? "").Trim();
        Region = NormalizeRegion(Region);
        ConfAddr = string.IsNullOrWhiteSpace(ConfAddr) ? "127.0.0.1:10001" : ConfAddr.Trim();
        GameAddr = string.IsNullOrWhiteSpace(GameAddr) ? "127.0.0.1:30000" : GameAddr.Trim();
        AdminAddr = string.IsNullOrWhiteSpace(AdminAddr) ? "127.0.0.1:10088" : AdminAddr.Trim();
        PublicHost = (PublicHost ?? "").Trim();
        RemoteConfUrl = (RemoteConfUrl ?? "").Trim();
        Renderer = NormalizeRenderer(Renderer);
        EfmiDir = (EfmiDir ?? "").Trim();
        Theme = string.Equals(Theme?.Trim(), "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
        Lang = string.Equals(Lang?.Trim(), "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";

        SelectedCharacterId = (SelectedCharacterId ?? "").Trim();
        SelectedSceneId = (SelectedSceneId ?? "").Trim();
        GlassTone = NormalizeGlassTone(GlassTone);
        HeroX = Math.Clamp(HeroX, -400, 400);
        HeroY = Math.Clamp(HeroY, -400, 400);
        HeroScale = HeroScale <= 0 ? 100 : Math.Clamp(HeroScale, 50, 180);
        BgBlur = Math.Clamp(BgBlur, 0, 32);
        BgBrightness = BgBrightness <= 0 ? 96 : Math.Clamp(BgBrightness, 30, 140);
        CustomHeroUrl = (CustomHeroUrl ?? "").Trim();
        CustomBgUrl = (CustomBgUrl ?? "").Trim();
        VoiceLang = NormalizeVoiceLang(VoiceLang);
        VoiceVolume = Math.Clamp(VoiceVolume, 0, 100);

        LaunchMode = NormalizeLaunchMode(LaunchMode);
        OfficialExePath = (OfficialExePath ?? "").Trim();
        OfficialLauncherPath = (OfficialLauncherPath ?? "").Trim();
        OfficialLaunchTarget = NormalizeOfficialLaunchTarget(OfficialLaunchTarget);
        OfficialEfmiPolicy = NormalizeOfficialEfmiPolicy(OfficialEfmiPolicy);
    }

    public static string NormalizeLaunchMode(string? value)
    {
        if (string.Equals(value?.Trim(), "official", StringComparison.OrdinalIgnoreCase))
            return "official";
        return "private";
    }

    public static string NormalizeOfficialLaunchTarget(string? value)
    {
        if (string.Equals(value?.Trim(), "exe", StringComparison.OrdinalIgnoreCase))
            return "exe";
        return "launcher";
    }

    public static string NormalizeOfficialEfmiPolicy(string? value)
    {
        var trimmed = (value ?? "").Trim().ToLowerInvariant();
        return trimmed switch
        {
            "warn" => "warn",
            "keep" => "keep",
            _ => "stash",
        };
    }

    public static string NormalizeVoiceLang(string? value)
    {
        var trimmed = (value ?? "").Trim().ToLowerInvariant();
        return trimmed switch
        {
            "cn" or "zh" or "zh-cn" => "cn",
            "jp" or "ja" or "ja-jp" => "jp",
            "en" or "en-us" => "en",
            "kr" or "ko" or "ko-kr" => "kr",
            _ => "auto",
        };
    }

    public static string NormalizeGlassTone(string? value)
    {
        if (string.Equals(value?.Trim(), "light", StringComparison.OrdinalIgnoreCase))
            return "light";
        if (string.Equals(value?.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            return "auto";
        return "dark";
    }

    public static string NormalizeRegion(string? value)
    {
        if (string.Equals(value?.Trim(), "CN", StringComparison.OrdinalIgnoreCase))
            return "CN";
        if (string.Equals(value?.Trim(), "Global", StringComparison.OrdinalIgnoreCase))
            return "Global";
        return "Auto";
    }

    public static string NormalizeRenderer(string? value)
    {
        if (string.Equals(value?.Trim(), "d3d11", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value?.Trim(), "dx11", StringComparison.OrdinalIgnoreCase))
            return "d3d11";
        if (string.Equals(value?.Trim(), "vulkan", StringComparison.OrdinalIgnoreCase))
            return "vulkan";
        return "auto";
    }
}

public sealed class ProcessStatusSnapshot
{
    public bool ServerRunning { get; set; }
    public bool ServerManaged { get; set; }
    public bool ServerExternal { get; set; }
    public int? ServerPid { get; set; }
    public bool ConfListening { get; set; }
    public bool GameListening { get; set; }
    public bool AdminListening { get; set; }
    public bool PortConflict { get; set; }
    public string PortConflictDetail { get; set; } = "";
    public string ConfAddr { get; set; } = "127.0.0.1:10001";
    public string GameAddr { get; set; } = "127.0.0.1:30000";
    public string AdminAddr { get; set; } = "127.0.0.1:10088";
    public string AdminUrl { get; set; } = "http://127.0.0.1:10088";
    public bool GameRunning { get; set; }
    public int? GamePid { get; set; }
    public bool OverlayRunning { get; set; }
    public bool OverlayManaged { get; set; }
    public int? OverlayPid { get; set; }
    public bool BridgeConnected { get; set; }
    public bool IsRunning => ServerManaged || ServerExternal;
    public bool Busy { get; set; }
    public string? BusyTask { get; set; }
}

public sealed class ClientInspectionSnapshot
{
    public string ExePath { get; set; } = "";
    public bool ExeExists { get; set; }
    public string GameDir { get; set; } = "";
    public string Region { get; set; } = "Unknown";
    public string DllName { get; set; } = "";
    public string TargetDllPath { get; set; } = "";
    public string BackupDllPath { get; set; } = "";
    public bool HasBackup { get; set; }
    public bool TargetEscapesGameDir { get; set; }
    public string PatchState { get; set; } = "missing";
    public string CurrentDllSha256 { get; set; } = "";
    public string OriginalSha256 { get; set; } = "";
    public string BuiltPatchSha256 { get; set; } = "";
    public bool IsOfficialDir { get; set; }
    public bool HasD3d11 { get; set; }
    public bool HasD3dxIni { get; set; }
    public bool EfmiDetected { get; set; }
    public string EfmiDir { get; set; } = "";
    public string EfmiModsDir { get; set; } = "";
    public string EffectiveRenderer { get; set; } = "default";
    public IReadOnlyList<string> EffectiveGameArgs { get; set; } = Array.Empty<string>();
    public string ClientVersion { get; set; } = "1.7.2";
    public string ResVersion { get; set; } = "";
    public string CustomServerUrl { get; set; } = "";

    // Block A/C/D additions
    public string PatchSource { get; set; } = "missing";
    public string PatchDllPath { get; set; } = "";
    public bool PatchDllIsLfsPointer { get; set; }
    public string DetectedGameVersion { get; set; } = "";
    public string VersionDriftWarning { get; set; } = "";
    public string OfficialExePathResolved { get; set; } = "";
    public string OfficialGameDir { get; set; } = "";
    public bool OfficialIsSharedDir { get; set; }
    public string OfficialLauncherPathResolved { get; set; } = "";
    public bool OfficialLauncherExists { get; set; }
    public bool OfficialStashActive { get; set; }
    public int OfficialStashCount { get; set; }
}

public sealed class WorkspaceBuildSnapshot
{
    public string RootDir { get; set; } = "";
    public bool ServerDllExists { get; set; }
    public string? ServerDllBuiltUtc { get; set; }
    public string? ServerDllVersion { get; set; }
    public bool OverlayExeExists { get; set; }
    public bool PatchDllExists { get; set; }
    public string PatchDllSha256 { get; set; } = "";
    public bool AssetsReady { get; set; }
    public string LauncherVersion { get; set; } = "1.7.2";

    // Block A/C/D additions
    public string PatchDllSource { get; set; } = "missing";
    public bool PrebuiltDllExists { get; set; }
    public bool PrebuiltDllIsLfsPointer { get; set; }
    public bool MediaHasLfsPointers { get; set; }
    public int MediaLfsPointerCount { get; set; }
    public bool GitLfsAvailable { get; set; }
    public bool DotnetAvailable { get; set; }
    public string DetectedOfficialExePath { get; set; } = "";
    public string DetectedOfficialLauncherPath { get; set; } = "";
    public bool OnboardingNeedsAttention { get; set; }
}

public sealed class PatchDllResolution
{
    public string Source { get; set; } = "missing"; // "built" | "prebuilt" | "missing"
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool Exists => !string.IsNullOrEmpty(Path) && Source is "built" or "prebuilt";
    public bool IsLfsPointer { get; set; }
    public bool PrebuiltExists { get; set; }
    public bool PrebuiltIsLfsPointer { get; set; }
    public string PrebuiltSha256 { get; set; } = "";
    public string PrebuiltMetaSha256 { get; set; } = "";
}

public sealed class OfficialGuardStep
{
    public string Id { get; set; } = "";
    public string Severity { get; set; } = "ok"; // "action" | "warn" | "ok" | "block"
    public string TitleZh { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string DetailZh { get; set; } = "";
    public string DetailEn { get; set; } = "";
}

public sealed class OfficialLaunchPlanSnapshot
{
    public bool CanLaunch { get; set; }
    public string BlockedReason { get; set; } = "";
    public string TargetKind { get; set; } = "launcher";
    public string TargetPath { get; set; } = "";
    public bool IsSharedDir { get; set; }
    public bool NeedsActions { get; set; }
    public List<OfficialGuardStep> Steps { get; set; } = [];
}

public sealed class OfficialStashEntry
{
    public string RelativePath { get; set; } = "";
    public string Category { get; set; } = ""; // "residue" | "efmi"
    public string StashFileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
}

public sealed class OfficialStashManifest
{
    public int Version { get; set; } = 1;
    public string GameDir { get; set; } = "";
    public string StashedAtUtc { get; set; } = "";
    public List<OfficialStashEntry> Entries { get; set; } = [];
}

public sealed class OfficialStashResult
{
    public int StashedCount { get; set; }
    public int DeletedResidueCount { get; set; }
    public int TotalActiveStashCount { get; set; }
    public IReadOnlyList<string> StashedFiles { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> DeletedFiles { get; set; } = Array.Empty<string>();
}

public sealed class OfficialRestoreResult
{
    public int RestoredCount { get; set; }
    public IReadOnlyList<string> RestoredFiles { get; set; } = Array.Empty<string>();
}

public sealed class EfmiEnvironmentInfo
{
    public string EfmiDir { get; set; } = "";
    public string ModsDir { get; set; } = "";
    public bool HasD3d11 { get; set; }
    public bool HasD3dxIni { get; set; }
    public bool EfmiDetected { get; set; }
}

public sealed class ModEntry
{
    public string Id { get; set; } = "";
    public string FolderName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool Enabled { get; set; }
    public string Category { get; set; } = "General";
    public int IniCount { get; set; }
    public int FileCount { get; set; }
    public long SizeBytes { get; set; }
    public string? PreviewDataUrl { get; set; }
    public string RelativePath { get; set; } = "";
}

public sealed class ModListResult
{
    public string ModsDir { get; set; } = "";
    public string EfmiDir { get; set; } = "";
    public bool EfmiDetected { get; set; }
    public bool HasD3d11 { get; set; }
    public bool HasD3dxIni { get; set; }
    public int EnabledCount { get; set; }
    public int TotalCount { get; set; }
    public IReadOnlyList<ModEntry> Mods { get; set; } = Array.Empty<ModEntry>();
}

public sealed class PreflightCheckItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Status { get; set; } = "PASS";
    public string Summary { get; set; } = "";
    public double ElapsedMs { get; set; }
    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; set; } = Array.Empty<string>();
}

public sealed class PreflightReportResult
{
    public string Overall { get; set; } = "PASS";
    public int FatalCount { get; set; }
    public int WarnCount { get; set; }
    public double ElapsedSeconds { get; set; }
    public string ClientVersion { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public string UnityVersion { get; set; } = "";
    public string ResVersion { get; set; } = "";
    public string Region { get; set; } = "";
    public IReadOnlyList<PreflightCheckItem> Checks { get; set; } = Array.Empty<PreflightCheckItem>();
}

public sealed class LogEntry
{
    public long Id { get; set; }
    public string Timestamp { get; set; } = "";
    public string Level { get; set; } = "info";
    public string Source { get; set; } = "launcher";
    public string Message { get; set; } = "";
}

public sealed class GameLaunchPlan
{
    public string EffectiveRenderer { get; init; } = "default";
    public IReadOnlyList<string> Args { get; init; } = Array.Empty<string>();
    public string Reason { get; init; } = "";
}

public sealed class LauncherStatePayload
{
    public LauncherConfig Config { get; set; } = new();
    public ProcessStatusSnapshot Processes { get; set; } = new();
    public ClientInspectionSnapshot Client { get; set; } = new();
    public WorkspaceBuildSnapshot Workspace { get; set; } = new();
    public IReadOnlyList<LogEntry> RecentLogs { get; set; } = Array.Empty<LogEntry>();
}

public sealed class BridgeReplyMessage
{
    public string Id { get; set; } = "";
    public bool Ok { get; set; }
    public object? Data { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; set; }
}

public sealed class BridgeEventMessage
{
    public string Type { get; set; } = "";
    public object? Data { get; set; }
}

public sealed class CustomMediaEntry
{
    public string FileName { get; set; } = "";
    public string Kind { get; set; } = "hero";
    public string Url { get; set; } = "";
    public bool IsVideo { get; set; }
    public long SizeBytes { get; set; }
    public string ModifiedUtc { get; set; } = "";
}

public sealed class CustomMediaInventory
{
    public string Directory { get; set; } = "";
    public IReadOnlyList<CustomMediaEntry> Hero { get; set; } = Array.Empty<CustomMediaEntry>();
    public IReadOnlyList<CustomMediaEntry> Bg { get; set; } = Array.Empty<CustomMediaEntry>();
}

public sealed class MediaCatalogResult
{
    public int Version { get; set; } = 1;
    public string DefaultCharacterId { get; set; } = "";
    public string DefaultSceneId { get; set; } = "";
    public IReadOnlyList<string> VoiceLangs { get; set; } = Array.Empty<string>();
    public IReadOnlyList<JsonElement> Characters { get; set; } = Array.Empty<JsonElement>();
    public IReadOnlyList<JsonElement> Scenes { get; set; } = Array.Empty<JsonElement>();
    public CustomMediaInventory CustomMedia { get; set; } = new();
}

public sealed class CustomMediaImportResult
{
    public string Url { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Kind { get; set; } = "hero";
    public bool IsVideo { get; set; }
    public bool Cancelled { get; set; }
}
