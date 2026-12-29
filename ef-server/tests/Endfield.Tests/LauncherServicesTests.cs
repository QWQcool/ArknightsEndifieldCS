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
            AdminAddr = "0.0.0.0:10080",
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
        Assert.Equal(["--admin-url", "http://127.0.0.1:10080"], overlayArgs);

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

        var overlayPsi = LaunchArgsBuilder.BuildOverlayStartInfo(@"D:\Overlay\Endfield.Overlay.exe", ["--admin-url", "http://127.0.0.1:10080"], runAsAdmin: true);
        Assert.True(overlayPsi.UseShellExecute);
        Assert.Equal("runas", overlayPsi.Verb);
        Assert.Equal("--admin-url http://127.0.0.1:10080", overlayPsi.Arguments);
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
}
