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
}
