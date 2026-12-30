using System.Net;
using System.Text;
using System.Text.Json;
using Endfield.Launcher.Core;
using Xunit;

namespace Endfield.Tests;

public sealed class LauncherServicesTests
{
    private static string CreateTempDir(string label)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ef_launcher_test_{label}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDeleteDir(string dir)
    {
        if (!Directory.Exists(dir))
            return;
        try
        {
            // Remove reparse points safely before recursive delete
            foreach (var sub in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var info = new DirectoryInfo(sub);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        Directory.Delete(sub, recursive: false);
                }
                catch { }
            }
            Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    [Fact]
    public void EfmiModManager_Discovery_HandlesTopLevelCategoriesDisabledAndPreviews()
    {
        var root = CreateTempDir("efmi_list");
        try
        {
            var gameDir = Path.Combine(root, "Game");
            var modsDir = Path.Combine(gameDir, "Mods");
            Directory.CreateDirectory(modsDir);
            File.WriteAllText(Path.Combine(gameDir, "d3d11.dll"), "fake-d3d11");
            File.WriteAllText(Path.Combine(gameDir, "d3dx.ini"), "[Loader]\n");

            // 1. Top-level enabled mod with nested subfolder (must NOT duplicate child folder!)
            var topMod = Path.Combine(modsDir, "Perlica_Tactical");
            var topModSub = Path.Combine(topMod, "Textures");
            Directory.CreateDirectory(topModSub);
            File.WriteAllText(Path.Combine(topMod, "perlica.ini"), "[TextureOverride]\n");
            File.WriteAllText(Path.Combine(topModSub, "nested.ini"), "[Resource]\n");
            var tinyPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01 };
            File.WriteAllBytes(Path.Combine(topMod, "preview.png"), tinyPng);

            // 2. Top-level disabled mod (case-insensitive DISABLED_ prefix) with oversized preview (> 512KB skipped)
            var disabledMod = Path.Combine(modsDir, "disabled_Chen_Streetwear");
            Directory.CreateDirectory(disabledMod);
            File.WriteAllText(Path.Combine(disabledMod, "chen.ini"), "[TextureOverride]\n");
            File.WriteAllBytes(Path.Combine(disabledMod, "preview.jpg"), new byte[EfmiModManager.MaxPreviewBytes + 16]);

            // 3. 1-level category folder with 2 child mods (one enabled, one with "DISABLED " space prefix)
            var catDir = Path.Combine(modsDir, "Endministrator");
            var catMod1 = Path.Combine(catDir, "Endmin_WhiteCoat");
            var catMod2 = Path.Combine(catDir, "DISABLED Endmin_DarkArmor");
            Directory.CreateDirectory(catMod1);
            Directory.CreateDirectory(catMod2);
            File.WriteAllText(Path.Combine(catMod1, "mod.ini"), "[Constants]\n");
            File.WriteAllText(Path.Combine(catMod2, "armor.ini"), "[Constants]\n");

            var env = EfmiModManager.InspectEfmi(null, gameDir);
            Assert.True(env.HasD3d11);
            Assert.True(env.HasD3dxIni);
            Assert.True(env.EfmiDetected);
            Assert.Equal(Path.GetFullPath(modsDir), env.ModsDir);

            var list = EfmiModManager.ListMods(env.ModsDir, env);
            Assert.True(list.EfmiDetected);
            Assert.Equal(4, list.TotalCount);
            Assert.Equal(2, list.EnabledCount);

            var perlica = Assert.Single(list.Mods, m => m.DisplayName == "Perlica_Tactical");
            Assert.True(perlica.Enabled);
            Assert.Equal("Perlica", perlica.Category);
            Assert.Equal(2, perlica.IniCount);
            Assert.Equal(3, perlica.FileCount);
            Assert.StartsWith("data:image/png;base64,", perlica.PreviewDataUrl);

            var chen = Assert.Single(list.Mods, m => m.DisplayName == "Chen_Streetwear");
            Assert.False(chen.Enabled);
            Assert.Equal("Chen", chen.Category);
            Assert.Null(chen.PreviewDataUrl); // Oversized preview ignored

            var whiteCoat = Assert.Single(list.Mods, m => m.DisplayName == "Endmin_WhiteCoat");
            Assert.True(whiteCoat.Enabled);
            Assert.Equal("Endministrator", whiteCoat.Category);
            Assert.Equal("Endministrator/Endmin_WhiteCoat", whiteCoat.RelativePath);

            var darkArmor = Assert.Single(list.Mods, m => m.DisplayName == "Endmin_DarkArmor");
            Assert.False(darkArmor.Enabled);
            Assert.Equal("Endministrator", darkArmor.Category);
            Assert.Equal("Endministrator/DISABLED Endmin_DarkArmor", darkArmor.RelativePath);
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public void EfmiModManager_ToggleMod_RoundTripAndConflictGuard()
    {
        var root = CreateTempDir("efmi_toggle");
        try
        {
            var modsDir = Path.Combine(root, "Mods");
            var catMod = Path.Combine(modsDir, "Skins", "Laevatain_Summer");
            Directory.CreateDirectory(catMod);
            File.WriteAllText(Path.Combine(catMod, "mod.ini"), "[Constants]\n");

            // Disable -> adds DISABLED_
            var disabledRel = EfmiModManager.ToggleMod(modsDir, "Skins/Laevatain_Summer", enabled: false);
            Assert.Equal("Skins/DISABLED_Laevatain_Summer", disabledRel);
            Assert.False(Directory.Exists(catMod));
            Assert.True(Directory.Exists(Path.Combine(modsDir, "Skins", "DISABLED_Laevatain_Summer")));

            // Idempotent disable -> no-op
            var stillDisabled = EfmiModManager.ToggleMod(modsDir, disabledRel, enabled: false);
            Assert.Equal("Skins/DISABLED_Laevatain_Summer", stillDisabled);

            // Re-enable -> removes DISABLED_
            var enabledRel = EfmiModManager.ToggleMod(modsDir, disabledRel, enabled: true);
            Assert.Equal("Skins/Laevatain_Summer", enabledRel);
            Assert.True(Directory.Exists(catMod));

            // Conflict guard: if target name already exists, throw IOException without overwriting
            var conflictDir = Path.Combine(modsDir, "Skins", "DISABLED_Laevatain_Summer");
            Directory.CreateDirectory(conflictDir);
            Assert.Throws<IOException>(() => EfmiModManager.ToggleMod(modsDir, enabledRel, enabled: false));
            Assert.True(Directory.Exists(catMod));
            Assert.True(Directory.Exists(conflictDir));
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public void EfmiModManager_ToggleMod_RejectsPathTraversalAndEscapeAttempts()
    {
        var root = CreateTempDir("efmi_sec");
        try
        {
            var modsDir = Path.Combine(root, "Mods");
            var outsideDir = Path.Combine(root, "OutsideVictim");
            Directory.CreateDirectory(modsDir);
            Directory.CreateDirectory(outsideDir);

            Assert.Throws<UnauthorizedAccessException>(() => EfmiModManager.ToggleMod(modsDir, "../OutsideVictim", false));
            Assert.Throws<UnauthorizedAccessException>(() => EfmiModManager.ToggleMod(modsDir, @"..\OutsideVictim", false));
            Assert.Throws<UnauthorizedAccessException>(() => EfmiModManager.ToggleMod(modsDir, "Sub/../../OutsideVictim", false));
            Assert.Throws<UnauthorizedAccessException>(() => EfmiModManager.ToggleMod(modsDir, outsideDir, false));
            Assert.Throws<UnauthorizedAccessException>(() => EfmiModManager.ToggleMod(modsDir, ".", false));
            Assert.Throws<ArgumentException>(() => EfmiModManager.ToggleMod(modsDir, "   ", false));

            // Junction escape test on Windows (mklink /J works without elevation)
            var junctionPath = Path.Combine(modsDir, "EscapeLink");
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{outsideDir}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (var proc = System.Diagnostics.Process.Start(psi))
            {
                proc?.WaitForExit(3000);
            }

            if (Directory.Exists(junctionPath))
            {
                Assert.Throws<UnauthorizedAccessException>(() => EfmiModManager.ToggleMod(modsDir, "EscapeLink", false));
                Assert.True(Directory.Exists(outsideDir));
            }
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public void LaunchArgsBuilder_RendererEfmiServerOverlayAndLrcServerRules()
    {
        // Auto without EFMI -> default (no extra flags)
        var autoClean = LaunchArgsBuilder.BuildGameArgs(new LauncherConfig { Renderer = "auto", EnableEfmiMods = false }, efmiDetected: false);
        Assert.Equal("default", autoClean.EffectiveRenderer);
        Assert.Empty(autoClean.Args);

        // Auto with EFMI detected -> -force-d3d11
        var autoEfmi = LaunchArgsBuilder.BuildGameArgs(new LauncherConfig { Renderer = "auto", EnableEfmiMods = false }, efmiDetected: true);
        Assert.Equal("d3d11", autoEfmi.EffectiveRenderer);
        Assert.Equal(["-force-d3d11"], autoEfmi.Args);

        // Explicit d3d11 -> -force-d3d11
        var explicitDx11 = LaunchArgsBuilder.BuildGameArgs(new LauncherConfig { Renderer = "d3d11", EnableEfmiMods = false }, efmiDetected: false);
        Assert.Equal("d3d11", explicitDx11.EffectiveRenderer);
        Assert.Equal(["-force-d3d11"], explicitDx11.Args);

        // Explicit vulkan without EFMI switch -> -force-vulkan
        var explicitVulkan = LaunchArgsBuilder.BuildGameArgs(new LauncherConfig { Renderer = "vulkan", EnableEfmiMods = false }, efmiDetected: true);
        Assert.Equal("vulkan", explicitVulkan.EffectiveRenderer);
        Assert.Equal(["-force-vulkan"], explicitVulkan.Args);

        // EnableEfmiMods=true forces -force-d3d11 even when renderer=vulkan
        var efmiOverride = LaunchArgsBuilder.BuildGameArgs(new LauncherConfig { Renderer = "vulkan", EnableEfmiMods = true }, efmiDetected: false);
        Assert.Equal("d3d11", efmiOverride.EffectiveRenderer);
        Assert.Equal(["-force-d3d11"], efmiOverride.Args);

        // Server CLI args
        var cfg = new LauncherConfig
        {
            ConfAddr = "0.0.0.0:10001",
            GameAddr = "0.0.0.0:30000",
            AdminAddr = "0.0.0.0:10088",
            PublicHost = "192.168.1.50",
            NoAdmin = false,
        };
        var serverArgs = LaunchArgsBuilder.BuildServerArgs(cfg, "Endfield.Server.dll", "assets", "store");
        Assert.Contains("--public-host", serverArgs);
        Assert.Contains("192.168.1.50", serverArgs);
        Assert.Contains("--admin-addr", serverArgs);
        Assert.DoesNotContain("--no-admin", serverArgs);

        cfg.NoAdmin = true;
        var noAdminArgs = LaunchArgsBuilder.BuildServerArgs(cfg, "Endfield.Server.dll", "assets", "store");
        Assert.Contains("--no-admin", noAdminArgs);
        Assert.DoesNotContain("--admin-addr", noAdminArgs);

        // Overlay args convert wildcard 0.0.0.0 -> 127.0.0.1
        var overlayArgs = LaunchArgsBuilder.BuildOverlayArgs(cfg);
        Assert.Equal(["--admin-url", "http://127.0.0.1:10088"], overlayArgs);

        // lrc_server.txt read/write/clear
        var tempGameDir = CreateTempDir("lrc_server");
        try
        {
            Assert.Equal("", LaunchArgsBuilder.ReadLrcServerUrl(tempGameDir));
            LaunchArgsBuilder.SyncLrcServerFile(tempGameDir, "http://192.168.1.50:10001");
            Assert.Equal("http://192.168.1.50:10001", LaunchArgsBuilder.ReadLrcServerUrl(tempGameDir));

            Assert.Throws<ArgumentException>(() => LaunchArgsBuilder.SyncLrcServerFile(tempGameDir, "ftp://bad-scheme"));
            Assert.Throws<ArgumentException>(() => LaunchArgsBuilder.SyncLrcServerFile(tempGameDir, "http://bad host:10001"));

            LaunchArgsBuilder.SyncLrcServerFile(tempGameDir, "", removeWhenEmpty: true);
            Assert.Equal("", LaunchArgsBuilder.ReadLrcServerUrl(tempGameDir));
            Assert.False(File.Exists(Path.Combine(tempGameDir, "lrc_server.txt")));
        }
        finally
        {
            TryDeleteDir(tempGameDir);
        }
    }

    [Fact]
    public void LauncherConfigStore_FallbackFromClientStateAndAtomicPersistence()
    {
        var workspace = CreateTempDir("cfg_store");
        try
        {
            var localDir = Path.Combine(workspace, ".local");
            Directory.CreateDirectory(localDir);
            File.WriteAllText(
                Path.Combine(localDir, "client_state.json"),
                """{"exePath": "D:\\Isolated\\Endfield.exe", "region": "CN"}""",
                Encoding.UTF8);

            var store = new LauncherConfigStore(workspace);

            // First run inherits exePath from client_state.json
            var first = store.Load();
            Assert.Equal(@"D:\Isolated\Endfield.exe", first.ExePath);
            Assert.Equal("light", first.Theme);
            Assert.Equal("zh", first.Lang);
            Assert.Equal("auto", first.Renderer);
            Assert.True(first.LaunchOverlay);

            // Partial patch updates only supplied fields and normalizes enums
            using var patchDoc = JsonDocument.Parse("""
                {
                  "renderer": "DX11",
                  "enableEfmiMods": true,
                  "theme": "DARK",
                  "lang": "EN",
                  "region": "global",
                  "publicHost": " 10.0.0.5 "
                }
                """);
            var saved = store.Update(patchDoc.RootElement);
            Assert.Equal(@"D:\Isolated\Endfield.exe", saved.ExePath);
            Assert.Equal("d3d11", saved.Renderer);
            Assert.True(saved.EnableEfmiMods);
            Assert.Equal("dark", saved.Theme);
            Assert.Equal("en", saved.Lang);
            Assert.Equal("Global", saved.Region);
            Assert.Equal("10.0.0.5", saved.PublicHost);

            // Re-load from disk confirms atomic persistence
            var reloaded = store.Load();
            Assert.Equal("d3d11", reloaded.Renderer);
            Assert.Equal("dark", reloaded.Theme);
            Assert.Equal("en", reloaded.Lang);
            Assert.Equal("Global", reloaded.Region);
            Assert.Equal("10.0.0.5", reloaded.PublicHost);
            Assert.True(File.Exists(store.ConfigPath));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void ClientPatchInspector_ClassifiesMissingUnpatchedPatchedAndStaleStates()
    {
        var workspace = CreateTempDir("patch_inspect");
        try
        {
            var builtDir = Path.Combine(workspace, "client", "zig-out", "bin");
            Directory.CreateDirectory(builtDir);
            var builtDll = Path.Combine(builtDir, "gfsdk.dll");
            File.WriteAllText(builtDll, "LRC_PATCH_V2_BINARY");

            var gameDir = Path.Combine(workspace, "ClientClone");
            Directory.CreateDirectory(gameDir);
            var exePath = Path.Combine(gameDir, "Endfield.exe");
            File.WriteAllText(exePath, "MZ");

            var config = new LauncherConfig { ExePath = exePath, Region = "Auto" };

            // 1. Missing SDK DLL -> "missing"
            var sMissing = ClientPatchInspector.Inspect(workspace, config);
            Assert.True(sMissing.ExeExists);
            Assert.Equal("missing", sMissing.PatchState);

            // 2. Original SDK DLL only (no .bak) -> "unpatched"
            var targetDll = Path.Combine(gameDir, "hgsdk.dll");
            File.WriteAllText(targetDll, "OFFICIAL_HGSDK_ORIGINAL");
            var sUnpatched = ClientPatchInspector.Inspect(workspace, config);
            Assert.Equal("CN", sUnpatched.Region);
            Assert.Equal("hgsdk.dll", sUnpatched.DllName);
            Assert.False(sUnpatched.HasBackup);
            Assert.Equal("unpatched", sUnpatched.PatchState);

            // 3. Patched with .bak matching built gfsdk.dll -> "patched"
            var backupDll = targetDll + ".bak";
            File.Copy(targetDll, backupDll, overwrite: true);
            File.Copy(builtDll, targetDll, overwrite: true);
            var sPatched = ClientPatchInspector.Inspect(workspace, config);
            Assert.True(sPatched.HasBackup);
            Assert.Equal("patched", sPatched.PatchState);
            Assert.Equal(sPatched.BuiltPatchSha256, sPatched.CurrentDllSha256);

            // 4. Built gfsdk.dll updated -> installed patch becomes "stale"
            File.WriteAllText(builtDll, "LRC_PATCH_V3_NEWER_BINARY");
            var sStale = ClientPatchInspector.Inspect(workspace, config);
            Assert.Equal("stale", sStale.PatchState);
            Assert.NotEqual(sStale.BuiltPatchSha256, sStale.CurrentDllSha256);

            // 5. EFMI files added -> efmiDetected=true and effectiveGameArgs includes -force-d3d11
            File.WriteAllText(Path.Combine(gameDir, "d3d11.dll"), "efmi");
            File.WriteAllText(Path.Combine(gameDir, "d3dx.ini"), "[Loader]");
            var sEfmi = ClientPatchInspector.Inspect(workspace, config);
            Assert.True(sEfmi.HasD3d11);
            Assert.True(sEfmi.HasD3dxIni);
            Assert.True(sEfmi.EfmiDetected);
            Assert.Equal("d3d11", sEfmi.EffectiveRenderer);
            Assert.Equal(["-force-d3d11"], sEfmi.EffectiveGameArgs);
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LaunchArgsBuilder_UacStartInfo_AndLauncherManifest_AreConfigured()
    {
        var gamePsi = LaunchArgsBuilder.BuildGameStartInfo(@"D:\Game\Endfield.exe", ["-force-d3d11"], runAsAdmin: false);
        Assert.True(gamePsi.UseShellExecute);
        Assert.Equal("", gamePsi.Verb);
        Assert.Equal(@"D:\Game", gamePsi.WorkingDirectory);
        Assert.Equal("-force-d3d11", gamePsi.Arguments);

        var gameElevatedPsi = LaunchArgsBuilder.BuildGameStartInfo(@"D:\Game\Endfield.exe", ["-force-d3d11", "arg with spaces"], runAsAdmin: true);
        Assert.True(gameElevatedPsi.UseShellExecute);
        Assert.Equal("runas", gameElevatedPsi.Verb);
        Assert.Equal("-force-d3d11 \"arg with spaces\"", gameElevatedPsi.Arguments);

        var overlayPsi = LaunchArgsBuilder.BuildOverlayStartInfo(@"D:\Overlay\Endfield.Overlay.exe", ["--admin-url", "http://127.0.0.1:10088"], runAsAdmin: true);
        Assert.True(overlayPsi.UseShellExecute);
        Assert.Equal("runas", overlayPsi.Verb);
        Assert.Equal("--admin-url http://127.0.0.1:10088", overlayPsi.Arguments);
        Assert.Equal(740, LaunchArgsBuilder.Win32ErrorElevationRequired);
        Assert.Equal(1223, LaunchArgsBuilder.Win32ErrorCancelled);

        var manifestPath = Path.GetFullPath(Path.Combine(TestPaths.FindEfServerRoot(), "src", "Endfield.Launcher", "app.manifest"));
        Assert.True(File.Exists(manifestPath), $"Missing launcher UAC manifest at {manifestPath}");
        var manifestXml = File.ReadAllText(manifestPath, Encoding.UTF8);
        Assert.Contains("level=\"requireAdministrator\"", manifestXml, StringComparison.Ordinal);
    }

    [Fact]
    public void LauncherConfigStore_V2VisualFields_DefaultsRoundTripAndClamping()
    {
        var workspace = CreateTempDir("cfg_v2");
        try
        {
            var store = new LauncherConfigStore(workspace);

            // V2 defaults
            var defaults = store.Load();
            Assert.Equal("dark", defaults.GlassTone);
            Assert.True(defaults.HeroPopout);
            Assert.True(defaults.HeroParallax);
            Assert.True(defaults.ParticlesEnabled);
            Assert.Equal(0, defaults.HeroX);
            Assert.Equal(0, defaults.HeroY);
            Assert.Equal(100, defaults.HeroScale);
            Assert.Equal(0, defaults.BgBlur);
            Assert.Equal(96, defaults.BgBrightness);
            Assert.False(defaults.HideHero);
            Assert.Equal("", defaults.SelectedCharacterId);
            Assert.Equal("", defaults.SelectedSceneId);
            Assert.Equal("", defaults.CustomHeroUrl);
            Assert.Equal("", defaults.CustomBgUrl);
            Assert.False(defaults.CustomBgIsVideo);
            Assert.Equal("zh", defaults.Lang);

            // Update visual preferences + out-of-range clamping + normalization
            using var patchDoc = JsonDocument.Parse("""
                {
                  "selectedCharacterId": " pelica ",
                  "selectedSceneId": " dijiang_orbit ",
                  "glassTone": "LIGHT",
                  "heroPopout": false,
                  "heroParallax": false,
                  "particlesEnabled": false,
                  "heroX": 999,
                  "heroY": -999,
                  "heroScale": 250,
                  "bgBlur": 99,
                  "bgBrightness": 15,
                  "hideHero": true,
                  "customHeroUrl": "https://user-media.endfield.local/hero_test.png",
                  "customBgUrl": "https://user-media.endfield.local/bg_test.webm",
                  "customBgIsVideo": true
                }
                """);
            var saved = store.Update(patchDoc.RootElement);
            Assert.Equal("pelica", saved.SelectedCharacterId);
            Assert.Equal("dijiang_orbit", saved.SelectedSceneId);
            Assert.Equal("light", saved.GlassTone);
            Assert.False(saved.HeroPopout);
            Assert.False(saved.HeroParallax);
            Assert.False(saved.ParticlesEnabled);
            Assert.Equal(400, saved.HeroX);
            Assert.Equal(-400, saved.HeroY);
            Assert.Equal(180, saved.HeroScale);
            Assert.Equal(32, saved.BgBlur);
            Assert.Equal(30, saved.BgBrightness);
            Assert.True(saved.HideHero);
            Assert.Equal("https://user-media.endfield.local/hero_test.png", saved.CustomHeroUrl);
            Assert.Equal("https://user-media.endfield.local/bg_test.webm", saved.CustomBgUrl);
            Assert.True(saved.CustomBgIsVideo);

            // Reload from disk verifies atomic persistence round-trip
            var reloaded = store.Load();
            Assert.Equal("pelica", reloaded.SelectedCharacterId);
            Assert.Equal("dijiang_orbit", reloaded.SelectedSceneId);
            Assert.Equal("light", reloaded.GlassTone);
            Assert.Equal(400, reloaded.HeroX);
            Assert.Equal(-400, reloaded.HeroY);
            Assert.Equal(180, reloaded.HeroScale);
            Assert.Equal(32, reloaded.BgBlur);
            Assert.Equal(30, reloaded.BgBrightness);
            Assert.True(reloaded.HideHero);
            Assert.True(reloaded.CustomBgIsVideo);

            // Auto & unknown glassTone normalization
            Assert.Equal("auto", LauncherConfig.NormalizeGlassTone("AUTO"));
            Assert.Equal("dark", LauncherConfig.NormalizeGlassTone("unknown"));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LauncherConfigStore_V21VoiceFields_DefaultsNormalizationClampingAndPersistence()
    {
        var workspace = CreateTempDir("cfg_v21_voice");
        try
        {
            var store = new LauncherConfigStore(workspace);

            // V2.1 defaults
            var defaults = store.Load();
            Assert.True(defaults.VoiceEnabled);
            Assert.Equal("auto", defaults.VoiceLang);
            Assert.Equal(85, defaults.VoiceVolume);

            // Patch voice settings + normalization + upper clamping
            using var patchDoc = JsonDocument.Parse("""
                {
                  "voiceEnabled": false,
                  "voiceLang": "JA",
                  "voiceVolume": 145
                }
                """);
            var saved = store.Update(patchDoc.RootElement);
            Assert.False(saved.VoiceEnabled);
            Assert.Equal("jp", saved.VoiceLang);
            Assert.Equal(100, saved.VoiceVolume);

            // Atomic reload from disk
            var reloaded = store.Load();
            Assert.False(reloaded.VoiceEnabled);
            Assert.Equal("jp", reloaded.VoiceLang);
            Assert.Equal(100, reloaded.VoiceVolume);

            // Explicit mute volume = 0 preserved, negative clamped to 0, alias normalization
            using var zeroPatch = JsonDocument.Parse("""
                {
                  "voiceEnabled": true,
                  "voiceLang": "ZH-CN",
                  "voiceVolume": -12
                }
                """);
            var clamped = store.Update(zeroPatch.RootElement);
            Assert.True(clamped.VoiceEnabled);
            Assert.Equal("cn", clamped.VoiceLang);
            Assert.Equal(0, clamped.VoiceVolume);

            Assert.Equal("jp", LauncherConfig.NormalizeVoiceLang("jp"));
            Assert.Equal("cn", LauncherConfig.NormalizeVoiceLang("zh"));
            Assert.Equal("en", LauncherConfig.NormalizeVoiceLang("en-US"));
            Assert.Equal("kr", LauncherConfig.NormalizeVoiceLang("ko"));
            Assert.Equal("auto", LauncherConfig.NormalizeVoiceLang("unknown"));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LaunchArgsBuilder_StartInfo_QuotingAndUacCancellationContract()
    {
        var tempGameDir = CreateTempDir("uac_startinfo");
        try
        {
            var exePath = Path.Combine(tempGameDir, "Endfield.exe");
            var gamePsi = LaunchArgsBuilder.BuildGameStartInfo(exePath, ["-force-d3d11"]);
            Assert.True(gamePsi.UseShellExecute);
            Assert.Equal(Path.GetFullPath(exePath), gamePsi.FileName);
            Assert.Equal(Path.GetFullPath(tempGameDir), gamePsi.WorkingDirectory);
            Assert.Equal("-force-d3d11", gamePsi.Arguments);
            Assert.Empty(gamePsi.ArgumentList);

            Assert.Equal("-a \"path with spaces\" \"quote\\\"inside\"",
                LaunchArgsBuilder.FormatWindowsCommandLine(["-a", "path with spaces", "quote\"inside"]));
            Assert.Equal("已取消管理员授权，未启动游戏", LaunchArgsBuilder.GameUacCancelledMessage);
        }
        finally
        {
            TryDeleteDir(tempGameDir);
        }
    }

    [Fact]
    public void LauncherMediaStore_ImportValidation_CatalogScanAndNavigationAllowlist()
    {
        var root = CreateTempDir("media_store");
        try
        {
            var srcDir = Path.Combine(root, "Source");
            var mediaDir = Path.Combine(root, ".local", "launcher_media");
            var uiMediaDir = Path.Combine(root, "Ui", "assets", "media");
            Directory.CreateDirectory(srcDir);
            Directory.CreateDirectory(uiMediaDir);

            // Valid hero PNG + valid bg WebM + disallowed exe + empty png
            var heroPng = Path.Combine(srcDir, "My Perlica (Final)!.PNG");
            File.WriteAllBytes(heroPng, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var bgWebm = Path.Combine(srcDir, "Dijiang Orbit.webm");
            File.WriteAllBytes(bgWebm, [0x1A, 0x45, 0xDF, 0xA3, 0x01, 0x02]);
            var badExe = Path.Combine(srcDir, "evil.exe");
            File.WriteAllBytes(badExe, [0x4D, 0x5A]);
            var emptyPng = Path.Combine(srcDir, "empty.png");
            File.WriteAllBytes(emptyPng, []);

            // 1. Valid imports
            var importedHero = LauncherMediaStore.ImportFromFile(mediaDir, "hero", heroPng);
            Assert.False(importedHero.Cancelled);
            Assert.Equal("hero", importedHero.Kind);
            Assert.False(importedHero.IsVideo);
            Assert.StartsWith("hero_", importedHero.FileName);
            Assert.EndsWith(".png", importedHero.FileName);
            Assert.StartsWith("https://user-media.endfield.local/hero_", importedHero.Url);
            Assert.True(File.Exists(Path.Combine(mediaDir, importedHero.FileName)));

            var importedBg = LauncherMediaStore.ImportFromFile(mediaDir, "bg", bgWebm);
            Assert.False(importedBg.Cancelled);
            Assert.Equal("bg", importedBg.Kind);
            Assert.True(importedBg.IsVideo);
            Assert.StartsWith("bg_", importedBg.FileName);
            Assert.EndsWith(".webm", importedBg.FileName);
            Assert.StartsWith("https://user-media.endfield.local/bg_", importedBg.Url);
            Assert.True(File.Exists(Path.Combine(mediaDir, importedBg.FileName)));

            // 2. Disallowed extensions (and video rejected for hero)
            Assert.Throws<ArgumentException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "hero", badExe));
            Assert.Throws<ArgumentException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "bg", badExe));
            Assert.Throws<ArgumentException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "hero", bgWebm));
            Assert.Throws<ArgumentException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "invalid", heroPng));

            // 3. Size validation (0 bytes & > 200 MB)
            Assert.Throws<InvalidOperationException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "hero", emptyPng));
            Assert.Throws<InvalidOperationException>(() => LauncherMediaStore.ValidateFileSize(0));
            Assert.Throws<InvalidOperationException>(() => LauncherMediaStore.ValidateFileSize(LauncherMediaStore.MaxMediaFileBytes + 1));
            LauncherMediaStore.ValidateFileSize(LauncherMediaStore.MaxMediaFileBytes);

            // 4. Path traversal / relative path rejection
            Assert.Throws<UnauthorizedAccessException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "hero", "../escape.png"));
            Assert.Throws<UnauthorizedAccessException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "hero", Path.Combine(srcDir, "..", "Source", "My Perlica (Final)!.PNG")));
            Assert.Throws<UnauthorizedAccessException>(() => LauncherMediaStore.ImportFromFile(mediaDir, "hero", "relative.png"));
            Assert.Throws<UnauthorizedAccessException>(() => LauncherMediaStore.ImportFromBytes(mediaDir, "hero", "../evil.png", [1, 2, 3]));

            // 5. Catalog reading + user media inventory scan
            var catalogPath = Path.Combine(uiMediaDir, "catalog.json");
            File.WriteAllText(catalogPath, """
                {
                  "version": 1,
                  "defaultCharacterId": "pelica",
                  "defaultSceneId": "dijiang_orbit",
                  "characters": [
                    { "id": "pelica", "name": "佩丽卡", "portrait": "assets/media/characters/pelica.webp" }
                  ],
                  "scenes": [
                    { "id": "dijiang_orbit", "name": "帝江号", "type": "video", "src": "assets/media/videos/bp_intro.webm" }
                  ]
                }
                """, Encoding.UTF8);

            var catalog = LauncherMediaStore.ReadCatalog(catalogPath, mediaDir);
            Assert.Equal(1, catalog.Version);
            Assert.Equal("pelica", catalog.DefaultCharacterId);
            Assert.Equal("dijiang_orbit", catalog.DefaultSceneId);
            Assert.Single(catalog.Characters);
            Assert.Single(catalog.Scenes);
            Assert.Single(catalog.CustomMedia.Hero);
            Assert.Single(catalog.CustomMedia.Bg);
            Assert.Equal(importedHero.Url, catalog.CustomMedia.Hero[0].Url);
            Assert.Equal(importedBg.Url, catalog.CustomMedia.Bg[0].Url);

            // Missing catalog gracefully returns empty defaults + scanned custom media
            var missingCatalog = LauncherMediaStore.ReadCatalog(Path.Combine(uiMediaDir, "missing.json"), mediaDir);
            Assert.Empty(missingCatalog.Characters);
            Assert.Empty(missingCatalog.Scenes);
            Assert.Single(missingCatalog.CustomMedia.Hero);

            // 6. Virtual host navigation allowlist security
            Assert.True(LauncherMediaStore.IsAllowedInternalNavigationUri("https://launcher.endfield.local/index.html"));
            Assert.True(LauncherMediaStore.IsAllowedInternalNavigationUri("https://user-media.endfield.local/hero_test.png"));
            Assert.False(LauncherMediaStore.IsAllowedInternalNavigationUri("http://launcher.endfield.local/index.html"));
            Assert.False(LauncherMediaStore.IsAllowedInternalNavigationUri("https://launcher.endfield.local.evil.com/index.html"));
            Assert.False(LauncherMediaStore.IsAllowedInternalNavigationUri("https://launcher.endfield.local@evil.com/index.html"));
            Assert.False(LauncherMediaStore.IsAllowedInternalNavigationUri("https://endfield.hypergryph.com/"));
            Assert.False(LauncherMediaStore.IsAllowedInternalNavigationUri("file:///C:/Windows/win.ini"));
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public void ClientPatchInspector_ResolvePatchDll_PriorityLfsPointerAndMetaShaRecognition()
    {
        var workspace = CreateTempDir("patch_resolve");
        try
        {
            const string lfsPointerContent =
                "version https://git-lfs.github.com/spec/v1\n" +
                "oid sha256:50b6c5031fffaae7adbd50f31e5b59f3e3cf41aad8fde258cb42fcf755b0805d\n" +
                "size 1103360\n";

            // 1. Neither built nor prebuilt -> missing
            var rMissing = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("missing", rMissing.Source);
            Assert.False(rMissing.Exists);
            Assert.False(rMissing.IsLfsPointer);
            Assert.False(rMissing.PrebuiltExists);
            Assert.False(rMissing.PrebuiltIsLfsPointer);

            // 2. Prebuilt exists as Git LFS pointer -> missing + IsLfsPointer=true
            var prebuiltDir = Path.Combine(workspace, "prebuilt");
            Directory.CreateDirectory(prebuiltDir);
            var prebuiltDll = Path.Combine(prebuiltDir, "gfsdk.dll");
            File.WriteAllText(prebuiltDll, lfsPointerContent, new UTF8Encoding(false));

            Assert.True(ClientPatchInspector.IsGitLfsPointerFile(prebuiltDll));
            var rPointer = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("missing", rPointer.Source);
            Assert.False(rPointer.Exists);
            Assert.True(rPointer.IsLfsPointer);
            Assert.False(rPointer.PrebuiltExists);
            Assert.True(rPointer.PrebuiltIsLfsPointer);

            // 3. Real prebuilt binary + gfsdk.meta.json -> prebuilt fallback works without Zig build!
            var prebuiltPayload = new byte[4096];
            Array.Fill(prebuiltPayload, (byte)0x5A);
            prebuiltPayload[0] = (byte)'M';
            prebuiltPayload[1] = (byte)'Z';
            File.WriteAllBytes(prebuiltDll, prebuiltPayload);
            var prebuiltSha = ClientPatchInspector.ComputeFileSha256(prebuiltDll);
            File.WriteAllText(
                Path.Combine(prebuiltDir, "gfsdk.meta.json"),
                $$"""{"clientVersion":"1.7.2","dllName":"gfsdk.dll","sha256":"{{prebuiltSha}}"}""",
                Encoding.UTF8);

            Assert.False(ClientPatchInspector.IsGitLfsPointerFile(prebuiltDll));
            var rPrebuilt = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("prebuilt", rPrebuilt.Source);
            Assert.True(rPrebuilt.Exists);
            Assert.Equal(prebuiltDll, rPrebuilt.Path);
            Assert.Equal(prebuiltSha, rPrebuilt.Sha256);
            Assert.False(rPrebuilt.IsLfsPointer);
            Assert.True(rPrebuilt.PrebuiltExists);
            Assert.False(rPrebuilt.PrebuiltIsLfsPointer);
            Assert.Equal(prebuiltSha, rPrebuilt.PrebuiltMetaSha256);

            // 4. Built gfsdk.dll present -> takes priority over prebuilt
            var builtDir = Path.Combine(workspace, "client", "zig-out", "bin");
            Directory.CreateDirectory(builtDir);
            var builtDll = Path.Combine(builtDir, "gfsdk.dll");
            var builtPayload = new byte[4096];
            Array.Fill(builtPayload, (byte)0x3C);
            File.WriteAllBytes(builtDll, builtPayload);
            var builtSha = ClientPatchInspector.ComputeFileSha256(builtDll);

            var rBuilt = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("built", rBuilt.Source);
            Assert.True(rBuilt.Exists);
            Assert.Equal(builtDll, rBuilt.Path);
            Assert.Equal(builtSha, rBuilt.Sha256);
            Assert.True(rBuilt.PrebuiltExists);
            Assert.Equal(prebuiltSha, rBuilt.PrebuiltMetaSha256);

            // 5. Client patched with prebuilt DLL and NO .bak (even after built DLL differs)
            //    must still be classified as stale/patched (NEVER unpatched!) via prebuilt/meta SHA256.
            var gameDir = Path.Combine(workspace, "GameDir");
            Directory.CreateDirectory(gameDir);
            var exePath = Path.Combine(gameDir, "Endfield.exe");
            File.WriteAllText(exePath, "MZ");
            File.Copy(prebuiltDll, Path.Combine(gameDir, "hgsdk.dll"), overwrite: true);

            var inspectWithBuilt = ClientPatchInspector.Inspect(workspace, new LauncherConfig { ExePath = exePath });
            Assert.Equal("built", inspectWithBuilt.PatchSource);
            Assert.Equal("stale", inspectWithBuilt.PatchState);
            Assert.False(inspectWithBuilt.HasBackup);

            // If built & prebuilt binaries are absent, prebuilt/gfsdk.meta.json SHA256 still flags patched!
            File.Delete(builtDll);
            File.WriteAllText(prebuiltDll, lfsPointerContent, new UTF8Encoding(false));
            var inspectMetaOnly = ClientPatchInspector.Inspect(workspace, new LauncherConfig { ExePath = exePath });
            Assert.Equal("missing", inspectMetaOnly.PatchSource);
            Assert.True(inspectMetaOnly.PatchDllIsLfsPointer);
            Assert.Equal("patched", inspectMetaOnly.PatchState);

            // 6. Media LFS pointer scanner counts webp/webm/mp3 pointers and ignores real media
            var uiDir = Path.Combine(workspace, "Ui");
            var charDir = Path.Combine(uiDir, "assets", "media", "characters");
            var voiceDir = Path.Combine(uiDir, "assets", "media", "voices", "pelica");
            var videoDir = Path.Combine(uiDir, "assets", "media", "videos");
            Directory.CreateDirectory(charDir);
            Directory.CreateDirectory(voiceDir);
            Directory.CreateDirectory(videoDir);

            File.WriteAllText(Path.Combine(charDir, "pelica.webp"), lfsPointerContent, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(voiceDir, "greet_cn.mp3"), lfsPointerContent, new UTF8Encoding(true)); // with BOM
            File.WriteAllBytes(Path.Combine(videoDir, "bp_intro.webm"), new byte[2048]); // real media (>1024B)
            File.WriteAllText(Path.Combine(charDir, "readme.txt"), lfsPointerContent, new UTF8Encoding(false)); // ignored ext

            Assert.Equal(2, OfficialLaunchGuard.ScanMediaLfsPointers(uiDir));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LauncherConfigStore_BlockCDFields_DefaultsNormalizationCloneAndRoundTrip()
    {
        var workspace = CreateTempDir("cfg_block_cd");
        try
        {
            var store = new LauncherConfigStore(workspace);

            // Verify defaults
            var defaults = store.Load();
            Assert.Equal("private", defaults.LaunchMode);
            Assert.Equal("", defaults.OfficialExePath);
            Assert.Equal("", defaults.OfficialLauncherPath);
            Assert.Equal("launcher", defaults.OfficialLaunchTarget);
            Assert.True(defaults.OfficialRestoreSdk);
            Assert.True(defaults.OfficialStopOverlay);
            Assert.True(defaults.OfficialStopServer);
            Assert.True(defaults.OfficialCleanResidue);
            Assert.Equal("stash", defaults.OfficialEfmiPolicy);
            Assert.True(defaults.OfficialConfirmBeforeLaunch);
            Assert.False(defaults.OnboardingDismissed);

            // Patch all 11 fields with mixed casing / whitespace
            using var patchDoc = JsonDocument.Parse("""
                {
                  "launchMode": "OFFICIAL",
                  "officialExePath": " D:\\Official\\Endfield.exe ",
                  "officialLauncherPath": " C:\\Program Files\\Hypergryph Launcher\\Launcher.exe ",
                  "officialLaunchTarget": "EXE",
                  "officialRestoreSdk": false,
                  "officialStopOverlay": false,
                  "officialStopServer": false,
                  "officialCleanResidue": false,
                  "officialEfmiPolicy": "WARN",
                  "officialConfirmBeforeLaunch": false,
                  "onboardingDismissed": true
                }
                """);
            var saved = store.Update(patchDoc.RootElement);
            Assert.Equal("official", saved.LaunchMode);
            Assert.Equal(@"D:\Official\Endfield.exe", saved.OfficialExePath);
            Assert.Equal(@"C:\Program Files\Hypergryph Launcher\Launcher.exe", saved.OfficialLauncherPath);
            Assert.Equal("exe", saved.OfficialLaunchTarget);
            Assert.False(saved.OfficialRestoreSdk);
            Assert.False(saved.OfficialStopOverlay);
            Assert.False(saved.OfficialStopServer);
            Assert.False(saved.OfficialCleanResidue);
            Assert.Equal("warn", saved.OfficialEfmiPolicy);
            Assert.False(saved.OfficialConfirmBeforeLaunch);
            Assert.True(saved.OnboardingDismissed);

            // Clone preserves all fields
            var cloned = saved.Clone();
            Assert.Equal(saved.LaunchMode, cloned.LaunchMode);
            Assert.Equal(saved.OfficialExePath, cloned.OfficialExePath);
            Assert.Equal(saved.OfficialLauncherPath, cloned.OfficialLauncherPath);
            Assert.Equal(saved.OfficialLaunchTarget, cloned.OfficialLaunchTarget);
            Assert.Equal(saved.OfficialRestoreSdk, cloned.OfficialRestoreSdk);
            Assert.Equal(saved.OfficialStopOverlay, cloned.OfficialStopOverlay);
            Assert.Equal(saved.OfficialStopServer, cloned.OfficialStopServer);
            Assert.Equal(saved.OfficialCleanResidue, cloned.OfficialCleanResidue);
            Assert.Equal(saved.OfficialEfmiPolicy, cloned.OfficialEfmiPolicy);
            Assert.Equal(saved.OfficialConfirmBeforeLaunch, cloned.OfficialConfirmBeforeLaunch);
            Assert.Equal(saved.OnboardingDismissed, cloned.OnboardingDismissed);

            // Reload from disk verifies JSON roundtrip
            var reloaded = store.Load();
            Assert.Equal("official", reloaded.LaunchMode);
            Assert.Equal(@"D:\Official\Endfield.exe", reloaded.OfficialExePath);
            Assert.Equal(@"C:\Program Files\Hypergryph Launcher\Launcher.exe", reloaded.OfficialLauncherPath);
            Assert.Equal("exe", reloaded.OfficialLaunchTarget);
            Assert.False(reloaded.OfficialRestoreSdk);
            Assert.False(reloaded.OfficialStopOverlay);
            Assert.False(reloaded.OfficialStopServer);
            Assert.False(reloaded.OfficialCleanResidue);
            Assert.Equal("warn", reloaded.OfficialEfmiPolicy);
            Assert.False(reloaded.OfficialConfirmBeforeLaunch);
            Assert.True(reloaded.OnboardingDismissed);

            // Normalization fallback checks
            Assert.Equal("private", LauncherConfig.NormalizeLaunchMode("invalid"));
            Assert.Equal("launcher", LauncherConfig.NormalizeOfficialLaunchTarget("unknown"));
            Assert.Equal("keep", LauncherConfig.NormalizeOfficialEfmiPolicy("KEEP"));
            Assert.Equal("stash", LauncherConfig.NormalizeOfficialEfmiPolicy("bad-value"));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_BuildPlan_HardBlockSharedVsDualDirAndEfmiPolicies()
    {
        var workspace = CreateTempDir("official_plan");
        try
        {
            var prebuiltDir = Path.Combine(workspace, "prebuilt");
            Directory.CreateDirectory(prebuiltDir);
            var patchBytes = new byte[2048];
            Array.Fill(patchBytes, (byte)0x77);
            patchBytes[0] = (byte)'M';
            patchBytes[1] = (byte)'Z';
            File.WriteAllBytes(Path.Combine(prebuiltDir, "gfsdk.dll"), patchBytes);

            var sharedDir = Path.Combine(workspace, "SharedGame");
            Directory.CreateDirectory(sharedDir);
            var sharedExe = Path.Combine(sharedDir, "Endfield.exe");
            File.WriteAllText(sharedExe, "MZ");
            var sharedSdk = Path.Combine(sharedDir, "hgsdk.dll");
            File.WriteAllBytes(sharedSdk, patchBytes); // patched!

            var fakeLauncher = Path.Combine(workspace, "Hypergryph", "Launcher.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(fakeLauncher)!);
            File.WriteAllText(fakeLauncher, "MZ-LAUNCHER");

            var idleProcs = new ProcessStatusSnapshot();

            // 1. HARD BLOCK: patched SDK without .bak -> CanLaunch MUST be false
            var cfgHardBlock = new LauncherConfig
            {
                ExePath = sharedExe,
                OfficialLauncherPath = fakeLauncher,
                OfficialLaunchTarget = "launcher",
                OfficialRestoreSdk = true,
            };
            var clientNoBak = ClientPatchInspector.Inspect(workspace, cfgHardBlock);
            Assert.Equal("patched", clientNoBak.PatchState);
            Assert.False(clientNoBak.HasBackup);
            Assert.True(clientNoBak.OfficialIsSharedDir);

            var hardBlockPlan = OfficialLaunchGuard.BuildPlan(workspace, cfgHardBlock, clientNoBak, clientNoBak, idleProcs);
            Assert.False(hardBlockPlan.CanLaunch);
            Assert.NotEmpty(hardBlockPlan.BlockedReason);
            Assert.Contains(hardBlockPlan.Steps, s => s.Id == "sdk-restore" && s.Severity == "block");

            // 2. Shared-dir WITH .bak + residue + EFMI + running overlay/server -> CanLaunch=true, NeedsActions=true
            File.WriteAllText(sharedSdk + ".bak", "ORIGINAL_OFFICIAL_HGSDK");
            File.WriteAllText(Path.Combine(sharedDir, "lrc.log"), "log");
            File.WriteAllText(Path.Combine(sharedDir, "lrc_server.txt"), "http://127.0.0.1:10001");
            File.WriteAllText(Path.Combine(sharedDir, "d3d11.dll"), "efmi-dll");
            File.WriteAllText(Path.Combine(sharedDir, "d3dx.ini"), "[Loader]");

            var busyProcs = new ProcessStatusSnapshot
            {
                OverlayRunning = true,
                OverlayPid = 4201,
                ServerRunning = true,
                ServerManaged = true,
                ServerPid = 4202,
            };
            var clientWithBak = ClientPatchInspector.Inspect(workspace, cfgHardBlock);
            var sharedPlan = OfficialLaunchGuard.BuildPlan(workspace, cfgHardBlock, clientWithBak, clientWithBak, busyProcs);
            Assert.True(sharedPlan.CanLaunch);
            Assert.True(sharedPlan.IsSharedDir);
            Assert.True(sharedPlan.NeedsActions);
            Assert.Equal("launcher", sharedPlan.TargetKind);
            Assert.Equal(fakeLauncher, sharedPlan.TargetPath);
            Assert.Contains(sharedPlan.Steps, s => s.Id == "sdk-restore" && s.Severity == "action");
            Assert.Contains(sharedPlan.Steps, s => s.Id == "stop-overlay" && s.Severity == "action");
            Assert.Contains(sharedPlan.Steps, s => s.Id == "stop-server" && s.Severity == "action");
            Assert.Contains(sharedPlan.Steps, s => s.Id == "clean-residue" && s.Severity == "action");
            Assert.Contains(sharedPlan.Steps, s => s.Id == "efmi-policy" && s.Severity == "action");

            // 3. Running Endfield.exe -> blocked
            var gameRunningProcs = new ProcessStatusSnapshot { GameRunning = true, GamePid = 9001 };
            var runningBlockPlan = OfficialLaunchGuard.BuildPlan(workspace, cfgHardBlock, clientWithBak, clientWithBak, gameRunningProcs);
            Assert.False(runningBlockPlan.CanLaunch);
            Assert.Contains(runningBlockPlan.Steps, s => s.Id == "game-running" && s.Severity == "block");

            // 4. EFMI policy variants: stash vs warn vs keep (on clean unpatched dir)
            var efmiOnlyDir = Path.Combine(workspace, "EfmiPolicyGame");
            Directory.CreateDirectory(efmiOnlyDir);
            var efmiExe = Path.Combine(efmiOnlyDir, "Endfield.exe");
            File.WriteAllText(efmiExe, "MZ");
            File.WriteAllText(Path.Combine(efmiOnlyDir, "hgsdk.dll"), "ORIGINAL_SDK");
            File.WriteAllText(Path.Combine(efmiOnlyDir, "d3d11.dll"), "efmi");
            File.WriteAllText(Path.Combine(efmiOnlyDir, "d3dx.ini"), "[Loader]");

            foreach (var (policy, expectedSeverity, expectedNeedsActions) in new[]
                     {
                         ("stash", "action", true),
                         ("warn", "warn", false),
                         ("keep", "ok", false),
                     })
            {
                var cfgPolicy = new LauncherConfig
                {
                    ExePath = efmiExe,
                    OfficialLauncherPath = fakeLauncher,
                    OfficialLaunchTarget = "exe",
                    OfficialEfmiPolicy = policy,
                };
                var c = ClientPatchInspector.Inspect(workspace, cfgPolicy);
                var p = OfficialLaunchGuard.BuildPlan(workspace, cfgPolicy, c, c, idleProcs);
                Assert.True(p.CanLaunch);
                Assert.Equal(expectedNeedsActions, p.NeedsActions);
                Assert.Contains(p.Steps, s => s.Id == "efmi-policy" && s.Severity == expectedSeverity);
            }

            // 5. Dual-dir: private dir is patched (even without .bak!), separate official dir is clean unpatched
            var separateOfficialDir = Path.Combine(workspace, "SeparateOfficial");
            Directory.CreateDirectory(separateOfficialDir);
            var officialExe = Path.Combine(separateOfficialDir, "Endfield.exe");
            File.WriteAllText(officialExe, "MZ");
            File.WriteAllText(Path.Combine(separateOfficialDir, "hgsdk.dll"), "ORIGINAL_OFFICIAL_HGSDK");

            var dualCfg = new LauncherConfig
            {
                ExePath = sharedExe,
                OfficialExePath = officialExe,
                OfficialLauncherPath = fakeLauncher,
                OfficialLaunchTarget = "exe",
            };
            var privateInspected = ClientPatchInspector.Inspect(workspace, dualCfg);
            var officialOnlyCfg = dualCfg.Clone();
            officialOnlyCfg.ExePath = officialExe;
            var officialInspected = ClientPatchInspector.Inspect(workspace, officialOnlyCfg);

            Assert.False(privateInspected.OfficialIsSharedDir);
            var dualPlan = OfficialLaunchGuard.BuildPlan(workspace, dualCfg, privateInspected, officialInspected, idleProcs);
            Assert.True(dualPlan.CanLaunch);
            Assert.False(dualPlan.IsSharedDir);
            Assert.False(dualPlan.NeedsActions);
            Assert.Equal(officialExe, dualPlan.TargetPath);
            Assert.Contains(dualPlan.Steps, s => s.Id == "sdk-restore" && s.Severity == "ok");
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_StashAndRestore_LosslessRoundTripAndTraversalGuard()
    {
        var workspace = CreateTempDir("official_stash");
        try
        {
            var gameDir = Path.Combine(workspace, "GameDir");
            var modsDir = Path.Combine(gameDir, "Mods", "PerlicaSkin");
            Directory.CreateDirectory(modsDir);
            File.WriteAllText(Path.Combine(gameDir, "Endfield.exe"), "MZ");

            var modIniPath = Path.Combine(modsDir, "skin.ini");
            File.WriteAllText(modIniPath, "[TextureOverride]\n");

            var lrcLogPath = Path.Combine(gameDir, "lrc.log");
            var lrcServerPath = Path.Combine(gameDir, "lrc_server.txt");
            var overlayTxtPath = Path.Combine(gameDir, "ef-overlay.txt");
            var overlayDllPath = Path.Combine(gameDir, "ef-overlay.dll");
            var d3d11Path = Path.Combine(gameDir, "d3d11.dll");
            var d3dxIniPath = Path.Combine(gameDir, "d3dx.ini");

            File.WriteAllText(lrcLogPath, "disposable log content");
            File.WriteAllText(lrcServerPath, "http://192.168.1.99:10001\n");
            File.WriteAllText(overlayTxtPath, "overlay-config-v1");
            var overlayDllBytes = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x11, 0x22, 0x33 };
            var d3d11Bytes = new byte[] { 0x4D, 0x5A, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE };
            File.WriteAllBytes(overlayDllPath, overlayDllBytes);
            File.WriteAllBytes(d3d11Path, d3d11Bytes);
            File.WriteAllText(d3dxIniPath, "[Loader]\ntarget = Endfield.exe\n");

            // 1. Stash residue + EFMI
            var stashed = OfficialLaunchGuard.StashFiles(workspace, gameDir, cleanResidue: true, stashEfmi: true);
            Assert.Equal(1, stashed.DeletedResidueCount);
            Assert.Equal(5, stashed.StashedCount);
            Assert.Equal(5, stashed.TotalActiveStashCount);

            Assert.False(File.Exists(lrcLogPath));
            Assert.False(File.Exists(lrcServerPath));
            Assert.False(File.Exists(overlayTxtPath));
            Assert.False(File.Exists(overlayDllPath));
            Assert.False(File.Exists(d3d11Path));
            Assert.False(File.Exists(d3dxIniPath));
            Assert.True(File.Exists(modIniPath)); // Mods directory untouched!

            var stashDir = OfficialLaunchGuard.GetStashDir(workspace, gameDir);
            Assert.True(Directory.Exists(stashDir));
            Assert.True(File.Exists(Path.Combine(stashDir, "manifest.json")));

            var (activeBefore, countBefore, _) = OfficialLaunchGuard.InspectStash(workspace, gameDir);
            Assert.True(activeBefore);
            Assert.Equal(5, countBefore);

            var inspectedStashed = ClientPatchInspector.Inspect(workspace, new LauncherConfig { ExePath = Path.Combine(gameDir, "Endfield.exe") });
            Assert.True(inspectedStashed.OfficialStashActive);
            Assert.Equal(5, inspectedStashed.OfficialStashCount);

            // 2. Restore stash -> lossless exact contents + empty stash dir removed
            var restored = OfficialLaunchGuard.RestoreStash(workspace, gameDir);
            Assert.Equal(5, restored.RestoredCount);

            Assert.False(File.Exists(lrcLogPath)); // disposable stayed deleted
            Assert.Equal("http://192.168.1.99:10001\n", File.ReadAllText(lrcServerPath));
            Assert.Equal("overlay-config-v1", File.ReadAllText(overlayTxtPath));
            Assert.Equal(overlayDllBytes, File.ReadAllBytes(overlayDllPath));
            Assert.Equal(d3d11Bytes, File.ReadAllBytes(d3d11Path));
            Assert.Equal("[Loader]\ntarget = Endfield.exe\n", File.ReadAllText(d3dxIniPath));
            Assert.False(Directory.Exists(stashDir));

            var (activeAfter, countAfter, _) = OfficialLaunchGuard.InspectStash(workspace, gameDir);
            Assert.False(activeAfter);
            Assert.Equal(0, countAfter);

            // 3. Security guard: manifest with path traversal must throw UnauthorizedAccessException
            Directory.CreateDirectory(stashDir);
            File.WriteAllText(Path.Combine(stashDir, "evil.txt"), "pwn");
            File.WriteAllText(
                Path.Combine(stashDir, "manifest.json"),
                """
                {
                  "version": 1,
                  "gameDir": "C:\\Fake",
                  "entries": [
                    { "relativePath": "../escaped.txt", "category": "residue", "stashFileName": "evil.txt", "sha256": "", "sizeBytes": 3 }
                  ]
                }
                """,
                Encoding.UTF8);

            Assert.Throws<UnauthorizedAccessException>(() => OfficialLaunchGuard.RestoreStash(workspace, gameDir));
            Assert.False(File.Exists(Path.Combine(workspace, "escaped.txt")));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_DetectVersionAndVersionDrift()
    {
        var workspace = CreateTempDir("version_drift");
        try
        {
            // Unit tests for DetectVersionDrift string logic
            Assert.Equal("", OfficialLaunchGuard.DetectVersionDrift("1.7.2", "1.7.2"));
            Assert.Equal("", OfficialLaunchGuard.DetectVersionDrift("v1.7.2", "1.7.2"));
            Assert.Equal("", OfficialLaunchGuard.DetectVersionDrift("", "1.7.2"));
            var drift = OfficialLaunchGuard.DetectVersionDrift("1.8.0", "1.7.2");
            Assert.NotEmpty(drift);
            Assert.Contains("1.8.0", drift);
            Assert.Contains("1.7.2", drift);

            // Workspace server ClientVersion.json = 1.7.2
            var cfgDir = Path.Combine(workspace, "ef-server", "assets", "configs");
            Directory.CreateDirectory(cfgDir);
            File.WriteAllText(Path.Combine(cfgDir, "ClientVersion.json"), """{"clientVersion":"1.7.2","resVersion":"r1"}""", Encoding.UTF8);

            // 1. Plain-text config.ini version detection
            var gameIniDir = Path.Combine(workspace, "GameIni");
            Directory.CreateDirectory(gameIniDir);
            var exeIni = Path.Combine(gameIniDir, "Endfield.exe");
            File.WriteAllText(exeIni, "MZ");
            File.WriteAllText(Path.Combine(gameIniDir, "config.ini"), "[General]\ngame_version=1.8.1\n", Encoding.UTF8);

            var snapIni = ClientPatchInspector.Inspect(workspace, new LauncherConfig { ExePath = exeIni });
            Assert.Equal("1.8.1", snapIni.DetectedGameVersion);
            Assert.NotEmpty(snapIni.VersionDriftWarning);
            Assert.Contains("1.8.1", snapIni.VersionDriftWarning);

            // 2. Binary/encrypted config.ini ignored, GlobalOptions in Endfield_Data/resources.assets parsed
            var gameResDir = Path.Combine(workspace, "GameRes");
            var dataDir = Path.Combine(gameResDir, "Endfield_Data");
            Directory.CreateDirectory(dataDir);
            var exeRes = Path.Combine(gameResDir, "Endfield.exe");
            File.WriteAllText(exeRes, "MZ");
            File.WriteAllBytes(Path.Combine(gameResDir, "config.ini"), [0x00, 0xFF, 0x01, 0x02, 0x80, 0x99]); // binary

            using (var ms = new MemoryStream())
            {
                ms.Write(new byte[32]); // header noise
                ms.Write([0x0D, 0x00, 0x00, 0x00]);
                ms.Write(Encoding.ASCII.GetBytes("GlobalOptions"));
                ms.Write([0x00, 0x00, 0x00]);
                void WriteUnityStr(string s)
                {
                    var b = Encoding.UTF8.GetBytes(s);
                    ms.Write(BitConverter.GetBytes((uint)b.Length));
                    ms.Write(b);
                    var pad = (4 - (b.Length % 4)) % 4;
                    if (pad > 0) ms.Write(new byte[pad]);
                }
                WriteUnityStr("1.7.2-11793826-1-Release"); // _devVersion
                WriteUnityStr("Release_v1d7");             // _branch
                WriteUnityStr("11793826");                 // _lastCL
                WriteUnityStr("");                         // _lastEngineCL
                WriteUnityStr("11793826-1");               // _resVersion
                WriteUnityStr("1.7.2");                    // _pkgVersion
                WriteUnityStr("1.7");                      // _gameVersion
                File.WriteAllBytes(Path.Combine(dataDir, "resources.assets"), ms.ToArray());
            }

            var snapRes = ClientPatchInspector.Inspect(workspace, new LauncherConfig { ExePath = exeRes });
            Assert.Equal("1.7.2", snapRes.DetectedGameVersion);
            Assert.Equal("", snapRes.VersionDriftWarning);
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void WebAdminPort10088_DefaultsUnsafePortGuardAndLegacyConfigAutoMigration()
    {
        // 1. Default admin port is 10088 across launcher & server models
        var defaultConfig = new LauncherConfig();
        Assert.Equal("127.0.0.1:10088", defaultConfig.AdminAddr);
        defaultConfig.AdminAddr = "   ";
        defaultConfig.Normalize();
        Assert.Equal("127.0.0.1:10088", defaultConfig.AdminAddr);

        var defaultStatus = new ProcessStatusSnapshot();
        Assert.Equal("127.0.0.1:10088", defaultStatus.AdminAddr);
        Assert.Equal("http://127.0.0.1:10088", defaultStatus.AdminUrl);
        Assert.Equal("http://127.0.0.1:10088", LaunchArgsBuilder.BuildAdminHttpUrl(""));
        Assert.Equal("127.0.0.1:10088", new Endfield.Server.Options.ServerOptions().AdminAddr);

        // 2. WHATWG browser unsafe port guard flags 10080 and allows 10088
        Assert.True(LaunchArgsBuilder.IsBrowserUnsafePort(10080));
        Assert.True(LaunchArgsBuilder.IsBrowserUnsafePort(6000));
        Assert.False(LaunchArgsBuilder.IsBrowserUnsafePort(10088));
        Assert.False(LaunchArgsBuilder.IsBrowserUnsafePort(10001));
        Assert.False(LaunchArgsBuilder.IsBrowserUnsafePort(30000));

        // 3. LauncherConfigStore.Load() auto-migrates legacy :10080 endpoints and persists cleanly
        var cases = new (string LegacyAddr, string ExpectedAddr)[]
        {
            ("127.0.0.1:10080", "127.0.0.1:10088"),
            ("LOCALHOST:10080", "localhost:10088"),
            ("0.0.0.0:10080", "0.0.0.0:10088"),
            (":10080", "127.0.0.1:10088"),
        };

        foreach (var (legacyAddr, expectedAddr) in cases)
        {
            var workspace = CreateTempDir("cfg_migrate_10080");
            try
            {
                var store = new LauncherConfigStore(workspace);
                Directory.CreateDirectory(store.LocalDir);
                File.WriteAllText(
                    store.ConfigPath,
                    $$"""
                    {
                      "adminAddr": "{{legacyAddr}}",
                      "heroX": 71,
                      "lang": "en",
                      "officialLaunchTarget": "exe"
                    }
                    """,
                    Encoding.UTF8);

                var loaded = store.Load();
                Assert.Equal(expectedAddr, loaded.AdminAddr);
                Assert.Equal(71, loaded.HeroX);
                Assert.Equal("en", loaded.Lang);
                Assert.Equal("exe", loaded.OfficialLaunchTarget);

                // Verify persisted on disk with migrated port and preserved user preferences
                var persistedJson = File.ReadAllText(store.ConfigPath, Encoding.UTF8);
                Assert.Contains($"\"adminAddr\": \"{expectedAddr}\"", persistedJson, StringComparison.Ordinal);
                Assert.DoesNotContain(":10080", persistedJson, StringComparison.Ordinal);
                Assert.Contains("\"heroX\": 71", persistedJson, StringComparison.Ordinal);
            }
            finally
            {
                TryDeleteDir(workspace);
            }
        }

        // 4. Custom non-10080 admin ports are left untouched
        var customWorkspace = CreateTempDir("cfg_custom_port");
        try
        {
            var store = new LauncherConfigStore(customWorkspace);
            Directory.CreateDirectory(store.LocalDir);
            File.WriteAllText(store.ConfigPath, """{"adminAddr": "127.0.0.1:18088"}""", Encoding.UTF8);

            var loaded = store.Load();
            Assert.Equal("127.0.0.1:18088", loaded.AdminAddr);
        }
        finally
        {
            TryDeleteDir(customWorkspace);
        }
    }

    [Fact]
    public void ClientPatchInspector_PrebuiltMzMetaValidation_UnreadableSdkBlock_AndLauncherSiblingMismatch()
    {
        var workspace = CreateTempDir("p1_13_14_guard");
        try
        {
            var prebuiltDir = Path.Combine(workspace, "prebuilt");
            Directory.CreateDirectory(prebuiltDir);
            var prebuiltDll = Path.Combine(prebuiltDir, "gfsdk.dll");
            var metaPath = Path.Combine(prebuiltDir, "gfsdk.meta.json");

            // 1. Prebuilt DLL without 'MZ' header must be rejected as corrupt/missing
            File.WriteAllBytes(prebuiltDll, [0x00, 0x11, 0x22, 0x33, 0x44]);
            var rNoMz = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("missing", rNoMz.Source);
            Assert.False(rNoMz.Exists);
            Assert.False(rNoMz.PrebuiltExists);

            // 2. Prebuilt DLL with 'MZ' header but mismatched gfsdk.meta.json sha256 must be rejected
            var validMz = new byte[512];
            validMz[0] = (byte)'M';
            validMz[1] = (byte)'Z';
            validMz[2] = 0xAA;
            File.WriteAllBytes(prebuiltDll, validMz);
            File.WriteAllText(
                metaPath,
                """{"clientVersion":"1.7.2","dllName":"gfsdk.dll","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}""",
                Encoding.UTF8);
            var rBadSha = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("missing", rBadSha.Source);
            Assert.False(rBadSha.Exists);
            Assert.False(rBadSha.PrebuiltExists);

            // Matching meta sha256 -> accepted
            var actualSha = ClientPatchInspector.ComputeFileSha256(prebuiltDll);
            File.WriteAllText(
                metaPath,
                $$"""{"clientVersion":"1.7.2","dllName":"gfsdk.dll","sha256":"{{actualSha}}"}""",
                Encoding.UTF8);
            var rGood = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("prebuilt", rGood.Source);
            Assert.True(rGood.Exists);

            // 3. Exclusively locked hgsdk.dll -> PatchState = "unreadable", OfficialLaunchGuard.BuildPlan hard-blocks!
            var gameDir = Path.Combine(workspace, "LockedGame");
            Directory.CreateDirectory(gameDir);
            var exePath = Path.Combine(gameDir, "Endfield.exe");
            var sdkPath = Path.Combine(gameDir, "hgsdk.dll");
            File.WriteAllText(exePath, "MZ");
            File.WriteAllText(sdkPath, "ORIGINAL_SDK_BYTES");

            var launcherRoot = Path.Combine(workspace, "Hypergryph Launcher");
            Directory.CreateDirectory(launcherRoot);
            var launcherExe = Path.Combine(launcherRoot, "Launcher.exe");
            File.WriteAllText(launcherExe, "MZ");

            var cfg = new LauncherConfig
            {
                ExePath = exePath,
                OfficialLauncherPath = launcherExe,
                OfficialLaunchTarget = "launcher",
            };

            using (var exclusiveLock = new FileStream(sdkPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var snapLocked = ClientPatchInspector.Inspect(workspace, cfg);
                Assert.Equal("unreadable", snapLocked.PatchState);

                var lockedPlan = OfficialLaunchGuard.BuildPlan(workspace, cfg, snapLocked, snapLocked, new ProcessStatusSnapshot());
                Assert.False(lockedPlan.CanLaunch);
                Assert.Contains(lockedPlan.Steps, s => s.Id == "sdk-restore" && s.Severity == "block");
                Assert.DoesNotContain(lockedPlan.Steps, s => s.Id == "sdk-restore" && s.Severity == "ok");
            }

            // 4. Launcher.exe with existing sibling <Root>\games\Arknights Endfield differing from OfficialGameDir
            var siblingOfficialDir = Path.Combine(launcherRoot, "games", "Arknights Endfield");
            Directory.CreateDirectory(siblingOfficialDir);
            File.WriteAllText(Path.Combine(siblingOfficialDir, "Endfield.exe"), "MZ");

            var snapClean = ClientPatchInspector.Inspect(workspace, cfg);
            Assert.Equal("unpatched", snapClean.PatchState);

            // Target = "launcher" -> blocks because Launcher.exe would launch uninspected sibling game dir
            var mismatchLauncherPlan = OfficialLaunchGuard.BuildPlan(workspace, cfg, snapClean, snapClean, new ProcessStatusSnapshot());
            Assert.False(mismatchLauncherPlan.CanLaunch);
            Assert.Contains(mismatchLauncherPlan.Steps, s => s.Id == "launcher-dir-mismatch" && s.Severity == "block");

            // Target = "exe" -> warns (direct exe target WAS inspected) while remaining launchable
            cfg.OfficialLaunchTarget = "exe";
            var mismatchExePlan = OfficialLaunchGuard.BuildPlan(workspace, cfg, snapClean, snapClean, new ProcessStatusSnapshot());
            Assert.True(mismatchExePlan.CanLaunch);
            Assert.Contains(mismatchExePlan.Steps, s => s.Id == "launcher-dir-mismatch" && s.Severity == "warn");
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_StashAndRestore_NonOverwritingUpdateAndMissingPayloadPreservesManifest()
    {
        var workspace = CreateTempDir("stash_safety");
        try
        {
            var gameDir = Path.Combine(workspace, "GameDir");
            Directory.CreateDirectory(gameDir);
            File.WriteAllText(Path.Combine(gameDir, "Endfield.exe"), "MZ");

            var lrcPath = Path.Combine(gameDir, "lrc_server.txt");
            var d3d11Path = Path.Combine(gameDir, "d3d11.dll");

            // 1. Stash v1 of lrc_server.txt, then create v2 with different SHA and stash again
            File.WriteAllText(lrcPath, "http://10.0.0.1:10001\n");
            OfficialLaunchGuard.StashFiles(workspace, gameDir, cleanResidue: true, stashEfmi: false);
            Assert.False(File.Exists(lrcPath));

            File.WriteAllText(lrcPath, "http://10.0.0.2:10001\n");
            File.WriteAllBytes(d3d11Path, [(byte)'M', (byte)'Z', 0x01, 0x02, 0x03]);
            var d3d11Sha = ClientPatchInspector.ComputeFileSha256(d3d11Path);
            var secondStash = OfficialLaunchGuard.StashFiles(workspace, gameDir, cleanResidue: true, stashEfmi: true);
            Assert.Equal(2, secondStash.TotalActiveStashCount);

            // 2. Simulate missing stashed payload (e.g. quarantined d3d11.dll) -> RestoreStash restores healthy files,
            //    throws IOException, and keeps unresolved entry in manifest.json instead of deleting manifest.json!
            var stashDir = OfficialLaunchGuard.GetStashDir(workspace, gameDir);
            var manifestPath = OfficialLaunchGuard.GetStashManifestPath(workspace, gameDir);
            File.Delete(Path.Combine(stashDir, "d3d11.dll"));

            Assert.Throws<IOException>(() => OfficialLaunchGuard.RestoreStash(workspace, gameDir));
            Assert.Equal("http://10.0.0.2:10001\n", File.ReadAllText(lrcPath)); // healthy entry was restored!
            Assert.True(File.Exists(manifestPath)); // manifest preserved!

            var remainingRaw = File.ReadAllText(manifestPath, Encoding.UTF8);
            var remainingManifest = JsonSerializer.Deserialize<OfficialStashManifest>(remainingRaw, LauncherConfigStore.JsonOptions);
            Assert.NotNull(remainingManifest);
            var singleRemaining = Assert.Single(remainingManifest!.Entries);
            Assert.Equal("d3d11.dll", singleRemaining.RelativePath);
            Assert.Equal(d3d11Sha, singleRemaining.Sha256);

            // P2-13: Unresolved manifest (missing payload) MUST still report Active=true (with Count=0, UnresolvedCount=1)
            // so the UI surfaces recovery warnings and keeps restore controls visible while Private launch stays blocked.
            var (detailedActive, detailedValid, detailedUnresolved, detailedManifest) = OfficialLaunchGuard.InspectStashDetailed(workspace, gameDir);
            Assert.True(detailedActive);
            Assert.Equal(0, detailedValid);
            Assert.Equal(1, detailedUnresolved);
            Assert.NotNull(detailedManifest);

            var (inspectActive, inspectCount, _) = OfficialLaunchGuard.InspectStash(workspace, gameDir);
            Assert.True(inspectActive);
            Assert.Equal(0, inspectCount);

            var (combinedActive, combinedCount) = OfficialLaunchGuard.InspectCombinedStash(workspace, gameDir, gameDir);
            Assert.True(combinedActive);
            Assert.Equal(0, combinedCount);

            var inspectedUnresolved = ClientPatchInspector.Inspect(workspace, new LauncherConfig { ExePath = Path.Combine(gameDir, "Endfield.exe") });
            Assert.True(inspectedUnresolved.OfficialStashActive);
            Assert.Equal(0, inspectedUnresolved.OfficialStashCount);

            // 3. Once destPath already exists matching entry.Sha256, RestoreStash recognizes it and cleans up manifest.json!
            File.WriteAllBytes(d3d11Path, [(byte)'M', (byte)'Z', 0x01, 0x02, 0x03]);
            var recovery = OfficialLaunchGuard.RestoreStash(workspace, gameDir);
            Assert.Equal(0, recovery.RestoredCount);
            Assert.False(File.Exists(manifestPath));
            Assert.False(Directory.Exists(stashDir));
            var (afterActive, afterCount, _) = OfficialLaunchGuard.InspectStash(workspace, gameDir);
            Assert.False(afterActive);
            Assert.Equal(0, afterCount);
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LaunchArgsBuilder_Ipv6BracketFormatting_AndAddressFamilyPortListening()
    {
        Assert.Equal("127.0.0.1", LaunchArgsBuilder.ConvertToProbeHost("0.0.0.0"));
        Assert.Equal("::1", LaunchArgsBuilder.ConvertToProbeHost("::"));
        Assert.Equal("::1", LaunchArgsBuilder.ConvertToProbeHost("[::1]"));
        Assert.Equal("[::1]", LaunchArgsBuilder.FormatUrlHost("::"));
        Assert.Equal("[::1]", LaunchArgsBuilder.FormatUrlHost("[::1]"));
        Assert.Equal("127.0.0.1", LaunchArgsBuilder.FormatUrlHost("0.0.0.0"));

        Assert.Equal("http://[::1]:10088", LaunchArgsBuilder.BuildAdminHttpUrl("[::1]:10088"));
        Assert.Equal("http://[::1]:10088", LaunchArgsBuilder.BuildAdminHttpUrl("[::]:10088"));
        Assert.Equal(["--admin-url", "http://[::1]:10088"],
            LaunchArgsBuilder.BuildOverlayArgs(new LauncherConfig { AdminAddr = "[::1]:10088" }));
        Assert.Throws<ArgumentException>(() => LaunchArgsBuilder.ParseHostPort("[::1]"));

        // Address-family isolation checks
        var ipv4LoopbackOnly = new[] { new IPEndPoint(IPAddress.Loopback, 10001) };
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("127.0.0.1", 10001, ipv4LoopbackOnly));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("0.0.0.0", 10001, ipv4LoopbackOnly));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("localhost", 10001, ipv4LoopbackOnly));
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("[::1]", 10001, ipv4LoopbackOnly));
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("::", 10001, ipv4LoopbackOnly));

        var ipv4AnyOnly = new[] { new IPEndPoint(IPAddress.Any, 10001) };
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("127.0.0.1", 10001, ipv4AnyOnly));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("0.0.0.0", 10001, ipv4AnyOnly));
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("[::1]", 10001, ipv4AnyOnly));

        var ipv6LoopbackOnly = new[] { new IPEndPoint(IPAddress.IPv6Loopback, 10001) };
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("[::1]", 10001, ipv6LoopbackOnly));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("::", 10001, ipv6LoopbackOnly));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("localhost", 10001, ipv6LoopbackOnly));
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("127.0.0.1", 10001, ipv6LoopbackOnly));
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("0.0.0.0", 10001, ipv6LoopbackOnly));

        var ipv6AnyDualOrV6 = new[] { new IPEndPoint(IPAddress.IPv6Any, 10001) };
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("[::1]", 10001, ipv6AnyDualOrV6));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("::", 10001, ipv6AnyDualOrV6));
        Assert.True(LaunchArgsBuilder.IsLocalTcpPortListening("localhost", 10001, ipv6AnyDualOrV6));
        // Consistent strict address-family table matching: IPv6Any alone does not prove IPv4 acceptance
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("0.0.0.0", 10001, ipv6AnyDualOrV6));
        Assert.False(LaunchArgsBuilder.IsLocalTcpPortListening("127.0.0.1", 10001, ipv6AnyDualOrV6));
        // Ambiguous dual-stack detector flags both IPv4 forms so IsTcpPortListeningAsync can run a targeted IPv4 probe
        Assert.True(LaunchArgsBuilder.HasAmbiguousDualStackListener("127.0.0.1", 10001, ipv6AnyDualOrV6));
        Assert.True(LaunchArgsBuilder.HasAmbiguousDualStackListener("0.0.0.0", 10001, ipv6AnyDualOrV6));
        Assert.False(LaunchArgsBuilder.HasAmbiguousDualStackListener("[::1]", 10001, ipv6AnyDualOrV6));
        Assert.False(LaunchArgsBuilder.HasAmbiguousDualStackListener("127.0.0.1", 10001, ipv4LoopbackOnly));
    }

    [Fact]
    public async Task LaunchArgsBuilder_DualStackVsIpv6OnlyLiveSockets_IsTcpPortListeningAsync()
    {
        // Dual-mode [::] listener accepts IPv4 (127.0.0.1 / 0.0.0.0) and IPv6 ([::1] / ::)
        using var dualListener = new System.Net.Sockets.TcpListener(IPAddress.IPv6Any, 0);
        dualListener.Server.DualMode = true;
        dualListener.Start();
        var dualPort = ((IPEndPoint)dualListener.LocalEndpoint).Port;

        // IPv6-only [::] listener accepts IPv6 ([::1] / ::) but rejects IPv4 (127.0.0.1 / 0.0.0.0)
        using var v6OnlyListener = new System.Net.Sockets.TcpListener(IPAddress.IPv6Any, 0);
        v6OnlyListener.Server.DualMode = false;
        v6OnlyListener.Start();
        var v6OnlyPort = ((IPEndPoint)v6OnlyListener.LocalEndpoint).Port;

        try
        {
            var dualOnlyTable = new[] { new IPEndPoint(IPAddress.IPv6Any, dualPort) };
            Assert.True(await LaunchArgsBuilder.IsTcpPortListeningAsync("127.0.0.1", dualPort, timeoutMs: 500, cachedLocalListeners: dualOnlyTable));
            Assert.True(await LaunchArgsBuilder.IsTcpPortListeningAsync("0.0.0.0", dualPort, timeoutMs: 500, cachedLocalListeners: dualOnlyTable));
            Assert.True(await LaunchArgsBuilder.IsTcpPortListeningAsync("[::1]", dualPort, timeoutMs: 500, cachedLocalListeners: dualOnlyTable));
            Assert.True(await LaunchArgsBuilder.IsTcpPortListeningAsync("::", dualPort, timeoutMs: 500, cachedLocalListeners: dualOnlyTable));

            var v6OnlyTable = new[] { new IPEndPoint(IPAddress.IPv6Any, v6OnlyPort) };
            Assert.False(await LaunchArgsBuilder.IsTcpPortListeningAsync("127.0.0.1", v6OnlyPort, timeoutMs: 500, cachedLocalListeners: v6OnlyTable));
            Assert.False(await LaunchArgsBuilder.IsTcpPortListeningAsync("0.0.0.0", v6OnlyPort, timeoutMs: 500, cachedLocalListeners: v6OnlyTable));
            Assert.True(await LaunchArgsBuilder.IsTcpPortListeningAsync("[::1]", v6OnlyPort, timeoutMs: 500, cachedLocalListeners: v6OnlyTable));
            Assert.True(await LaunchArgsBuilder.IsTcpPortListeningAsync("::", v6OnlyPort, timeoutMs: 500, cachedLocalListeners: v6OnlyTable));
        }
        finally
        {
            dualListener.Stop();
            v6OnlyListener.Stop();
        }
    }

    [Fact]
    public void OfficialLaunchGuard_StashFiles_LockedSecondFilePreservesCommittedStashOfFirstDeletedFile()
    {
        var workspace = CreateTempDir("p0_1_stash_rollback");
        try
        {
            var gameDir = Path.Combine(workspace, "GameDir");
            Directory.CreateDirectory(gameDir);

            var lrcPath = Path.Combine(gameDir, "lrc_server.txt");
            var d3d11Path = Path.Combine(gameDir, "d3d11.dll");
            File.WriteAllText(lrcPath, "http://10.1.2.3:10001\n", Encoding.UTF8);
            File.WriteAllBytes(d3d11Path, [(byte)'M', (byte)'Z', 0x42, 0x43]);

            // Hold d3d11.dll readable (FileShare.Read) so copying & hashing succeed and manifest commits,
            // while FileShare excludes Delete so deleting original d3d11.dll fails AFTER lrc_server.txt was deleted!
            using (var deleteLock = new FileStream(d3d11Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.ThrowsAny<IOException>(() =>
                    OfficialLaunchGuard.StashFiles(workspace, gameDir, cleanResidue: true, stashEfmi: true));
            }

            // Original lrc_server.txt was deleted, so its committed stash copy and manifest MUST survive!
            Assert.False(File.Exists(lrcPath));
            var stashDir = OfficialLaunchGuard.GetStashDir(workspace, gameDir);
            Assert.True(File.Exists(Path.Combine(stashDir, "manifest.json")));
            Assert.True(File.Exists(Path.Combine(stashDir, "lrc_server.txt")));
            Assert.True(File.Exists(Path.Combine(stashDir, "d3d11.dll")));

            // Restore recovers the deleted lrc_server.txt losslessly
            var restored = OfficialLaunchGuard.RestoreStash(workspace, gameDir);
            Assert.Equal(2, restored.RestoredCount);
            Assert.Equal("http://10.1.2.3:10001\n", File.ReadAllText(lrcPath, Encoding.UTF8));

            // Pre-commit failure (exclusive read lock on second file before WriteManifestAtomic) MUST still roll back uncommitted payloads
            var gameDir2 = Path.Combine(workspace, "GameDirPreCommit");
            Directory.CreateDirectory(gameDir2);
            var lrcPath2 = Path.Combine(gameDir2, "lrc_server.txt");
            var d3d11Path2 = Path.Combine(gameDir2, "d3d11.dll");
            File.WriteAllText(lrcPath2, "http://10.9.9.9:10001\n", Encoding.UTF8);
            File.WriteAllBytes(d3d11Path2, [(byte)'M', (byte)'Z', 0x55]);

            using (var readLock = new FileStream(d3d11Path2, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.ThrowsAny<IOException>(() =>
                    OfficialLaunchGuard.StashFiles(workspace, gameDir2, cleanResidue: true, stashEfmi: true));
            }

            // Originals untouched and uncommitted stash file cleaned up
            Assert.True(File.Exists(lrcPath2));
            var stashDir2 = OfficialLaunchGuard.GetStashDir(workspace, gameDir2);
            Assert.False(File.Exists(Path.Combine(stashDir2, "manifest.json")));
            Assert.False(File.Exists(Path.Combine(stashDir2, "lrc_server.txt")));
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void ClientPatchInspector_RejectedPrebuiltDll_NotDeployedYetStillRecognizedForOfficialGuardrail()
    {
        var workspace = CreateTempDir("p0_2_prebuilt_recognition");
        try
        {
            var prebuiltDir = Path.Combine(workspace, "prebuilt");
            Directory.CreateDirectory(prebuiltDir);
            var prebuiltDll = Path.Combine(prebuiltDir, "gfsdk.dll");
            var metaPath = Path.Combine(prebuiltDir, "gfsdk.meta.json");

            // Older MZ-valid prebuilt DLL remains on disk while gfsdk.meta.json has advanced to a newer hash
            var oldPrebuiltBytes = new byte[256];
            oldPrebuiltBytes[0] = (byte)'M';
            oldPrebuiltBytes[1] = (byte)'Z';
            oldPrebuiltBytes[2] = 0x77;
            File.WriteAllBytes(prebuiltDll, oldPrebuiltBytes);
            var oldPrebuiltSha = ClientPatchInspector.ComputeFileSha256(prebuiltDll);

            var newerMetaSha = new string('A', 64);
            File.WriteAllText(metaPath, $$"""{"clientVersion":"1.7.2","dllName":"gfsdk.dll","sha256":"{{newerMetaSha}}"}""", Encoding.UTF8);

            // 1. Deployment eligibility MUST reject the mismatched prebuilt binary
            var res = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("missing", res.Source);
            Assert.False(res.Exists);
            Assert.False(res.PrebuiltExists);
            Assert.Equal("", res.PrebuiltSha256);
            Assert.Equal(newerMetaSha, res.PrebuiltMetaSha256);
            Assert.Equal(oldPrebuiltSha, ClientPatchInspector.TryReadRecognizedPrebuiltSha256(workspace));

            // 2. Installed older prebuilt DLL in game directory WITHOUT .bak or client_state.json
            //    MUST STILL be classified as patched (NEVER unpatched!) and hard-blocked for Official launch.
            var gameDir = Path.Combine(workspace, "OfficialGame");
            Directory.CreateDirectory(gameDir);
            var exePath = Path.Combine(gameDir, "Endfield.exe");
            File.WriteAllText(exePath, "MZ");
            File.Copy(prebuiltDll, Path.Combine(gameDir, "hgsdk.dll"), overwrite: true);

            var cfg = new LauncherConfig { ExePath = exePath, OfficialLaunchTarget = "exe" };
            var snap = ClientPatchInspector.Inspect(workspace, cfg);
            Assert.Equal("patched", snap.PatchState);
            Assert.False(snap.HasBackup);

            var plan = OfficialLaunchGuard.BuildPlan(workspace, cfg, snap, snap, new ProcessStatusSnapshot());
            Assert.False(plan.CanLaunch);
            Assert.Contains(plan.Steps, s => s.Id == "sdk-restore" && s.Severity == "block");
            Assert.DoesNotContain(plan.Steps, s => s.Id == "sdk-restore" && s.Severity == "ok");
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void ClientPatchInspector_MalformedOrInvalidPrebuiltMeta_RejectsPrebuiltDeployment()
    {
        var workspace = CreateTempDir("p1_9_meta_validation");
        try
        {
            var prebuiltDir = Path.Combine(workspace, "prebuilt");
            Directory.CreateDirectory(prebuiltDir);
            var prebuiltDll = Path.Combine(prebuiltDir, "gfsdk.dll");
            var metaPath = Path.Combine(prebuiltDir, "gfsdk.meta.json");

            var validMz = new byte[128];
            validMz[0] = (byte)'M';
            validMz[1] = (byte)'Z';
            validMz[2] = 0x33;
            File.WriteAllBytes(prebuiltDll, validMz);
            var actualSha = ClientPatchInspector.ComputeFileSha256(prebuiltDll);

            // 1. Missing gfsdk.meta.json -> allowed (Status=Missing)
            Assert.Equal(PrebuiltMetaStatus.Missing, ClientPatchInspector.InspectPrebuiltMeta(workspace).Status);
            var rNoMeta = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("prebuilt", rNoMeta.Source);
            Assert.True(rNoMeta.PrebuiltExists);

            // 2. Malformed / truncated / non-object / missing sha256 / short or non-hex sha256 -> REJECTED!
            string[] invalidMetas =
            [
                "",
                "{\"sha256\":",
                "[]",
                "{\"clientVersion\":\"1.7.2\"}",
                "{\"sha256\": 12345}",
                "{\"sha256\": \"bad\"}",
                "{\"sha256\": \"" + new string('Z', 64) + "\"}",
            ];
            foreach (var badMeta in invalidMetas)
            {
                File.WriteAllText(metaPath, badMeta, Encoding.UTF8);
                var info = ClientPatchInspector.InspectPrebuiltMeta(workspace);
                Assert.Equal(PrebuiltMetaStatus.Invalid, info.Status);
                Assert.Equal("", ClientPatchInspector.ReadPrebuiltMetaSha256(workspace));

                var rBad = ClientPatchInspector.ResolvePatchDll(workspace);
                Assert.Equal("missing", rBad.Source);
                Assert.False(rBad.Exists);
                Assert.False(rBad.PrebuiltExists);
                Assert.Equal("", rBad.PrebuiltSha256);
                Assert.Equal("", rBad.PrebuiltMetaSha256);
                // Historical recognition still works even when meta is corrupt
                Assert.Equal(actualSha, ClientPatchInspector.TryReadRecognizedPrebuiltSha256(workspace));
            }

            // 3. Valid lowercase 64-hex matching SHA -> accepted
            File.WriteAllText(metaPath, $$"""{"sha256":"{{actualSha.ToLowerInvariant()}}"}""", Encoding.UTF8);
            var validInfo = ClientPatchInspector.InspectPrebuiltMeta(workspace);
            Assert.Equal(PrebuiltMetaStatus.Valid, validInfo.Status);
            Assert.Equal(actualSha, validInfo.Sha256);
            var rValid = ClientPatchInspector.ResolvePatchDll(workspace);
            Assert.Equal("prebuilt", rValid.Source);
            Assert.True(rValid.PrebuiltExists);
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LaunchArgsBuilder_TryReadLrcServerUrl_SkipsSemicolonAndHashComments_AndDetectsReadFailure()
    {
        var tempGameDir = CreateTempDir("p0_3_lrc_comments_and_lock");
        try
        {
            // Missing file -> false, readFailed=false
            Assert.False(LaunchArgsBuilder.TryReadLrcServerUrl(tempGameDir, out var missingUrl, out var missingFailed));
            Assert.Equal("", missingUrl);
            Assert.False(missingFailed);

            // Both ';' and '#' comment lines skipped (matching patches/apply_patches.py:4166)
            var lrcPath = Path.Combine(tempGameDir, "lrc_server.txt");
            File.WriteAllText(lrcPath, "\n  ; semicolon comment\n# hash comment\n  http://192.168.10.20:10001  \n", Encoding.UTF8);
            Assert.True(LaunchArgsBuilder.TryReadLrcServerUrl(tempGameDir, out var parsedUrl, out var parsedFailed));
            Assert.Equal("http://192.168.10.20:10001", parsedUrl);
            Assert.False(parsedFailed);
            Assert.Equal("http://192.168.10.20:10001", LaunchArgsBuilder.ReadLrcServerUrl(tempGameDir));

            // Exclusively locked file -> returns false with readFailed=true so caller preserves the file
            using (var exclusive = new FileStream(lrcPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.False(LaunchArgsBuilder.TryReadLrcServerUrl(tempGameDir, out var lockedUrl, out var lockedFailed));
                Assert.Equal("", lockedUrl);
                Assert.True(lockedFailed);
            }
        }
        finally
        {
            TryDeleteDir(tempGameDir);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_RemoveStashedFile_PrunesClearedLrcServerWithoutAffectingOtherEntries()
    {
        var workspace = CreateTempDir("p1_5_remove_stashed");
        try
        {
            var gameDir = Path.Combine(workspace, "GameDir");
            Directory.CreateDirectory(gameDir);
            var lrcPath = Path.Combine(gameDir, "lrc_server.txt");
            var d3d11Path = Path.Combine(gameDir, "d3d11.dll");
            File.WriteAllText(lrcPath, "http://10.0.0.5:10001\n", Encoding.UTF8);
            File.WriteAllBytes(d3d11Path, [(byte)'M', (byte)'Z', 0x09]);

            OfficialLaunchGuard.StashFiles(workspace, gameDir, cleanResidue: true, stashEfmi: true);
            Assert.False(File.Exists(lrcPath));
            Assert.False(File.Exists(d3d11Path));

            // User explicitly clears remoteConfUrl while stashed in Official mode -> prune lrc_server.txt from stash
            Assert.True(OfficialLaunchGuard.RemoveStashedFile(workspace, gameDir, "lrc_server.txt"));
            Assert.False(OfficialLaunchGuard.RemoveStashedFile(workspace, gameDir, "lrc_server.txt")); // idempotent

            var (activeAfterPrune, countAfterPrune, _) = OfficialLaunchGuard.InspectStash(workspace, gameDir);
            Assert.True(activeAfterPrune);
            Assert.Equal(1, countAfterPrune);

            // Switching back to Private mode restores d3d11.dll ONLY; cleared lrc_server.txt is NOT resurrected
            var restored = OfficialLaunchGuard.RestoreStash(workspace, gameDir);
            Assert.Equal(1, restored.RestoredCount);
            Assert.True(File.Exists(d3d11Path));
            Assert.False(File.Exists(lrcPath));

            // Removing the last remaining stashed file cleans up manifest.json and stash directory completely
            File.WriteAllText(lrcPath, "http://10.0.0.6:10001\n", Encoding.UTF8);
            OfficialLaunchGuard.StashFiles(workspace, gameDir, cleanResidue: true, stashEfmi: false);
            Assert.True(OfficialLaunchGuard.RemoveStashedFile(workspace, gameDir, "lrc_server.txt"));
            var (emptyActive, emptyCount, emptyManifest) = OfficialLaunchGuard.InspectStash(workspace, gameDir);
            Assert.False(emptyActive);
            Assert.Equal(0, emptyCount);
            Assert.Null(emptyManifest);
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_ResolveClonedExePaths_SupportsFlatAndNestedHypergryphLayouts()
    {
        var workspace = CreateTempDir("p1_7_nested_clone");
        try
        {
            // Nested Hypergryph layout: <Root>\games\Arknights Endfield\Endfield.exe
            var srcNested = Path.Combine(workspace, "SrcLauncherRoot");
            var dstNested = Path.Combine(workspace, "DstCloneRoot");
            var srcNestedExe = Path.Combine(srcNested, "games", "Arknights Endfield", "Endfield.exe");
            var dstNestedExe = Path.Combine(dstNested, "games", "Arknights Endfield", "Endfield.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(srcNestedExe)!);
            Directory.CreateDirectory(Path.GetDirectoryName(dstNestedExe)!);
            File.WriteAllText(srcNestedExe, "MZ");
            File.WriteAllText(dstNestedExe, "MZ");

            var (resolvedSrcNested, resolvedDstNested) = OfficialLaunchGuard.ResolveClonedExePaths(srcNested, dstNested);
            Assert.Equal(Path.GetFullPath(srcNestedExe), resolvedSrcNested);
            Assert.Equal(Path.GetFullPath(dstNestedExe), resolvedDstNested);

            // Flat layout: <Root>\Endfield.exe
            var srcFlat = Path.Combine(workspace, "SrcFlat");
            var dstFlat = Path.Combine(workspace, "DstFlat");
            Directory.CreateDirectory(srcFlat);
            Directory.CreateDirectory(dstFlat);
            var srcFlatExe = Path.Combine(srcFlat, "Endfield.exe");
            var dstFlatExe = Path.Combine(dstFlat, "Endfield.exe");
            File.WriteAllText(srcFlatExe, "MZ");
            File.WriteAllText(dstFlatExe, "MZ");

            var (resolvedSrcFlat, resolvedDstFlat) = OfficialLaunchGuard.ResolveClonedExePaths(srcFlat, dstFlat);
            Assert.Equal(Path.GetFullPath(srcFlatExe), resolvedSrcFlat);
            Assert.Equal(Path.GetFullPath(dstFlatExe), resolvedDstFlat);
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void OfficialLaunchGuard_BuildPlan_LauncherSymlinkResolvesPhysicalSiblingMismatch()
    {
        var workspace = CreateTempDir("p1_8_launcher_symlink");
        try
        {
            var realLauncherRoot = Path.Combine(workspace, "RealHG");
            var realSiblingGameDir = Path.Combine(realLauncherRoot, "games", "Arknights Endfield");
            Directory.CreateDirectory(realSiblingGameDir);
            var realLauncherExe = Path.Combine(realLauncherRoot, "Launcher.exe");
            File.WriteAllText(realLauncherExe, "MZ");
            File.WriteAllText(Path.Combine(realSiblingGameDir, "Endfield.exe"), "MZ");

            var configuredGameDir = Path.Combine(workspace, "OtherGameDir");
            Directory.CreateDirectory(configuredGameDir);
            var configuredExe = Path.Combine(configuredGameDir, "Endfield.exe");
            File.WriteAllText(configuredExe, "MZ");
            File.WriteAllText(Path.Combine(configuredGameDir, "hgsdk.dll"), "CLEAN_SDK");

            // 1. Test file symlink (C:\Links\Launcher.exe -> RealHG\Launcher.exe) when permitted by OS
            var linksDir = Path.Combine(workspace, "Links");
            Directory.CreateDirectory(linksDir);
            var symlinkLauncher = Path.Combine(linksDir, "Launcher.exe");
            var symlinkCreated = false;
            try
            {
                File.CreateSymbolicLink(symlinkLauncher, realLauncherExe);
                symlinkCreated = File.Exists(symlinkLauncher);
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }

            if (symlinkCreated)
            {
                // Logical Links\games\Arknights Endfield does NOT exist, only physical RealHG\games\Arknights Endfield does!
                Assert.False(Directory.Exists(Path.Combine(linksDir, "games", "Arknights Endfield")));
                var cfgSym = new LauncherConfig
                {
                    ExePath = configuredExe,
                    OfficialLauncherPath = symlinkLauncher,
                    OfficialLaunchTarget = "launcher",
                };
                var snapSym = ClientPatchInspector.Inspect(workspace, cfgSym);
                var planSym = OfficialLaunchGuard.BuildPlan(workspace, cfgSym, snapSym, snapSym, new ProcessStatusSnapshot());
                Assert.False(planSym.CanLaunch);
                Assert.Contains(planSym.Steps, s => s.Id == "launcher-dir-mismatch" && s.Severity == "block");
            }

            // 2. Also verify directory junction -> RealHG resolves physical sibling consistently (works without elevation)
            var junctionRoot = Path.Combine(workspace, "JunctionHG");
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionRoot}\" \"{realLauncherRoot}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (var proc = System.Diagnostics.Process.Start(psi))
            {
                proc?.WaitForExit(3000);
            }

            var junctionLauncher = Path.Combine(junctionRoot, "Launcher.exe");
            if (File.Exists(junctionLauncher))
            {
                var cfgJunc = new LauncherConfig
                {
                    ExePath = configuredExe,
                    OfficialLauncherPath = junctionLauncher,
                    OfficialLaunchTarget = "launcher",
                };
                var snapJunc = ClientPatchInspector.Inspect(workspace, cfgJunc);
                var planJunc = OfficialLaunchGuard.BuildPlan(workspace, cfgJunc, snapJunc, snapJunc, new ProcessStatusSnapshot());
                Assert.False(planJunc.CanLaunch);
                Assert.Contains(planJunc.Steps, s => s.Id == "launcher-dir-mismatch" && s.Severity == "block");
            }
        }
        finally
        {
            TryDeleteDir(workspace);
        }
    }

    [Fact]
    public void LaunchArgsBuilder_ValidateEndfieldAdminStatusPayload_RequiresPositiveGamePortConfirmation()
    {
        // Reject missing/empty/non-object ports (P1-11)
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"other","ports":{}}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"other","ports":[]}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"other","ports":"30000"}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"other","ports":null}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"other"}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"","ports":{"gameListeningPort":30000}}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"other","ports":{}}""", 0));

        // Reject mismatched ports
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"game":"127.0.0.1:30001","gameListeningPort":30001}}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"game":"127.0.0.1:30001"}}""", 30000));
        Assert.False(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"game":"bad-endpoint"}}""", 30000));

        // Accept positive confirmation via gameListeningPort (even with ephemeral :0 config) or ports.game
        Assert.True(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"conf":"127.0.0.1:10001","game":"127.0.0.1:30000","gameListeningPort":30000,"admin":"127.0.0.1:10088"}}""", 30000));
        Assert.True(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"game":"127.0.0.1:0","gameListeningPort":30000}}""", 30000));
        Assert.True(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"game":"127.0.0.1:30000"}}""", 30000));
        Assert.True(LaunchArgsBuilder.ValidateEndfieldAdminStatusPayload("""{"serverName":"Endfield","ports":{"game":"[::1]:30000"}}""", 30000));
    }
}
