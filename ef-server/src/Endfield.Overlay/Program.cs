using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Endfield.Overlay.Bridge;
using Endfield.Overlay.Esp;
using Endfield.Overlay.Server;
using Endfield.Overlay.Win32;

namespace Endfield.Overlay;

internal static class Program
{
    private const string DefaultAdminUrl = "http://127.0.0.1:10080";
    private const int DefaultBridgePort = 10081;

    [STAThread]
    private static int Main(string[] args)
    {
        var adminUrl = DefaultAdminUrl;
        var bridgePort = DefaultBridgePort;
        var selfTest = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                selfTest = true;
            }
            else if (string.Equals(arg, "--admin-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                adminUrl = args[++i];
            }
            else if (arg.StartsWith("--admin-url=", StringComparison.OrdinalIgnoreCase))
            {
                adminUrl = arg["--admin-url=".Length..];
            }
            else if (string.Equals(arg, "--bridge-port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) &&
                    parsedPort is >= 1 and <= 65535)
                {
                    bridgePort = parsedPort;
                }
            }
            else if (arg.StartsWith("--bridge-port=", StringComparison.OrdinalIgnoreCase))
            {
                var raw = arg["--bridge-port=".Length..];
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) &&
                    parsedPort is >= 1 and <= 65535)
                {
                    bridgePort = parsedPort;
                }
            }
        }

        if (selfTest)
            return RunSelfTest();

        if (bridgePort != DefaultBridgePort)
        {
            Console.Error.WriteLine($"[WARN] Custom bridge port {bridgePort} differs from Zig trainer_bridge default ({DefaultBridgePort}); in-game bridge may not connect.");
        }

        WindowTracker.EnablePerMonitorDpiV2();
        using var app = new EndfieldOverlayApp(adminUrl, bridgePort);
        app.Run().GetAwaiter().GetResult();
        return 0;
    }

    private static unsafe int RunSelfTest()
    {
        try
        {
            var size = Marshal.SizeOf<BridgeSnapshot>();
            Assert(size == BridgeSnapshot.ExpectedSize, $"BridgeSnapshot size expected 256, got {size}");

            AssertOffset(nameof(BridgeSnapshot.Magic), 0);
            AssertOffset(nameof(BridgeSnapshot.Seq), 8);
            AssertOffset(nameof(BridgeSnapshot.Flags), 12);
            AssertOffset(nameof(BridgeSnapshot.ViewMatrix), 24);
            AssertOffset(nameof(BridgeSnapshot.ProjMatrix), 88);
            AssertOffset(nameof(BridgeSnapshot.CamPos), 152);
            AssertOffset(nameof(BridgeSnapshot.PlayerPos), 188);
            AssertOffset(nameof(BridgeSnapshot.TimeScale), 200);
            AssertOffset(nameof(BridgeSnapshot.FrameCounter), 216);
            AssertOffset(nameof(BridgeSnapshot.TimestampMs), 224);
            AssertOffset(nameof(BridgeSnapshot.InitPhase), 232);
            AssertOffset(nameof(BridgeSnapshot.HookMask), 236);
            AssertOffset(nameof(BridgeSnapshot.ExpectedHookMask), 240);
            AssertOffset(nameof(BridgeSnapshot.LastErrorCode), 244);
            AssertOffset(nameof(BridgeSnapshot.HostPid), 248);
            AssertOffset(nameof(BridgeSnapshot.DamageMult), 252);
            Assert(BridgeSnapshot.ExpectedVersion == 3u,
                $"BridgeSnapshot.ExpectedVersion expected 3, got {BridgeSnapshot.ExpectedVersion}");
            Assert(BridgeSnapshot.DefaultExpectedHookMask == 0x1FFFu,
                $"BridgeSnapshot.DefaultExpectedHookMask expected 0x1FFF, got 0x{BridgeSnapshot.DefaultExpectedHookMask:X}");
            Assert((uint)BridgeFlags.NoDither == (1u << 12) && (uint)BridgeFlags.NoDither == 0x1000u,
                $"BridgeFlags.NoDither expected 0x1000 (1u << 12), got 0x{(uint)BridgeFlags.NoDither:X}");
            BridgeSnapshot ditherSnap = default;
            Assert(!ditherSnap.HasFlag(BridgeFlags.NoDither), "Unset NoDither flag must read false");
            ditherSnap.Flags = (uint)BridgeFlags.NoDither;
            Assert(ditherSnap.HasFlag(BridgeFlags.NoDither), "Set NoDither flag must read true");

            Assert(WindowTracker.NormalizeWin32Path(@"C:\Program Files\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe")
                       .EndsWith(@"hypergryph launcher\games\arknights endfield\endfield.exe", StringComparison.OrdinalIgnoreCase),
                "Standard path must normalize cleanly");
            Assert(WindowTracker.NormalizeWin32Path(@"\\?\D:\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe")
                       .Equals(@"D:\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe", StringComparison.OrdinalIgnoreCase),
                "Extended-length path prefix must be stripped");

            var selfElev = WindowTracker.QuerySelfElevation();
            Assert(selfElev.QuerySucceeded,
                $"QuerySelfElevation failed with Win32Error={selfElev.Win32Error}");

            var mediumNonElev = new ProcessElevationInfo(true, false, 0x2000u, 0);
            var highElev = new ProcessElevationInfo(true, true, 0x3000u, 0);
            var accessDenied = new ProcessElevationInfo(false, false, 0u, 5);
            Assert(WindowTracker.EvaluateUipiMismatch(mediumNonElev, highElev),
                "Non-elevated Medium vs elevated High must report UIPI mismatch");
            Assert(WindowTracker.EvaluateUipiMismatch(mediumNonElev, accessDenied),
                "Non-elevated Medium vs AccessDenied must report UIPI mismatch");
            Assert(!WindowTracker.EvaluateUipiMismatch(mediumNonElev, mediumNonElev),
                "Non-elevated Medium vs non-elevated Medium must not report UIPI mismatch");
            Assert(!WindowTracker.EvaluateUipiMismatch(highElev, mediumNonElev),
                "Elevated High vs non-elevated Medium must not report UIPI mismatch");

            // Synthetic camera at origin looking down -Z, 90-deg vertical FOV, 1280x720.
            const float width = 1280f;
            const float height = 720f;
            const float aspect = width / height;
            const float near = 0.1f;
            const float far = 1000f;
            var f = 1f / MathF.Tan(MathF.PI * 0.25f); // 90 deg FOV => tan(45 deg) = 1

            BridgeSnapshot snap = default;
            snap.Magic = BridgeSnapshot.ExpectedMagic;
            snap.Version = BridgeSnapshot.ExpectedVersion;
            snap.Flags = (uint)(BridgeFlags.InGameplay | BridgeFlags.CameraValid | BridgeFlags.PlayerValid);
            snap.ScreenWidth = (int)width;
            snap.ScreenHeight = (int)height;

            // Column-major identity view matrix.
            snap.ViewMatrix[0] = 1f;
            snap.ViewMatrix[5] = 1f;
            snap.ViewMatrix[10] = 1f;
            snap.ViewMatrix[15] = 1f;

            // Column-major OpenGL perspective projection matrix (forward = -Z, NDC z in [-1, 1]).
            snap.ProjMatrix[0] = f / aspect;
            snap.ProjMatrix[5] = f;
            snap.ProjMatrix[10] = -(far + near) / (far - near);
            snap.ProjMatrix[11] = -1f;
            snap.ProjMatrix[14] = -(2f * far * near) / (far - near);

            Assert(EspRenderer.ProjectWorldToScreen(in snap, 0f, 0f, -10f, width, height, out var center),
                "Center point (0,0,-10) should project on screen");
            Assert(MathF.Abs(center.X - 640f) <= 1f && MathF.Abs(center.Y - 360f) <= 1f,
                $"Center point expected ~(640,360), got ({center.X:0.###},{center.Y:0.###})");

            Assert(EspRenderer.ProjectWorldToScreen(in snap, 10f, 0f, -10f, width, height, out var right),
                "Right point (10,0,-10) should project on screen");
            Assert(right.X > 640f, $"Right point expected x > 640, got {right.X:0.###}");

            Assert(EspRenderer.ProjectWorldToScreen(in snap, 0f, 10f, -10f, width, height, out var up),
                "Up point (0,10,-10) should project on screen");
            Assert(up.Y < 360f, $"Up point expected y < 360, got {up.Y:0.###}");

            Assert(!EspRenderer.ProjectWorldToScreen(in snap, 0f, 0f, 10f, width, height, out _),
                "Behind-camera point (0,0,+10) must return false");

            // Opt 2: Verify pre-multiplied VP projection matches ProjectWorldToScreen within 1e-4f on rotated/translated camera.
            RunVpEquivalenceSelfTest(width, height, aspect, near, far, f);

            // Opt 1: Verify EspSettings cached categories query returns reference-equal string when unchanged.
            RunEspSettingsCacheSelfTest();

            // Opt 3: Verify label string cache reuses references across frames and clears on snapshot change.
            RunLabelCacheSelfTest();

            // Opt 4: Verify Distance LOD tiers and MaxVisibleMarkers nearest-selection + distSq culling.
            RunLodAndBudgetSelfTest(in snap, width, height);

            // Opt 5: Verify zero-idle frame pacing sleep schedule.
            Assert(EndfieldOverlayApp.ComputeIdleSleepMs(gameMinimized: true, menuOpen: true, espEnabled: true) == 120,
                "Minimized game must throttle to 120ms (~8 FPS)");
            Assert(EndfieldOverlayApp.ComputeIdleSleepMs(gameMinimized: false, menuOpen: false, espEnabled: false) == 65,
                "Hidden menu + disabled ESP must throttle to 65ms (~15 FPS)");
            Assert(EndfieldOverlayApp.ComputeIdleSleepMs(gameMinimized: false, menuOpen: true, espEnabled: false) == 0,
                "Open menu must run with 0ms sleep");
            Assert(EndfieldOverlayApp.ComputeIdleSleepMs(gameMinimized: false, menuOpen: false, espEnabled: true) == 0,
                "Active ESP must run with 0ms sleep");

            Console.WriteLine("SELF_TEST_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF_TEST_FAIL: {ex.Message}");
            return 1;
        }
    }

    private static unsafe void RunVpEquivalenceSelfTest(
        float width,
        float height,
        float aspect,
        float near,
        float far,
        float f)
    {
        // Construct non-trivial rotated + translated column-major Unity view matrix.
        var yaw = 0.61f;   // ~35 deg
        var pitch = -0.31f; // ~-18 deg
        var rot = Matrix4x4.CreateFromYawPitchRoll(yaw, pitch, 0.12f);
        var tx = -12.5f;
        var ty = -4.2f;
        var tz = 7.8f;

        BridgeSnapshot rotSnap = default;
        rotSnap.Magic = BridgeSnapshot.ExpectedMagic;
        rotSnap.Version = BridgeSnapshot.ExpectedVersion;
        rotSnap.Flags = (uint)(BridgeFlags.InGameplay | BridgeFlags.CameraValid | BridgeFlags.PlayerValid);
        rotSnap.ScreenWidth = (int)width;
        rotSnap.ScreenHeight = (int)height;

        // Column-major view matrix (col * 4 + row).
        rotSnap.ViewMatrix[0] = rot.M11; rotSnap.ViewMatrix[1] = rot.M12; rotSnap.ViewMatrix[2] = rot.M13; rotSnap.ViewMatrix[3] = 0f;
        rotSnap.ViewMatrix[4] = rot.M21; rotSnap.ViewMatrix[5] = rot.M22; rotSnap.ViewMatrix[6] = rot.M23; rotSnap.ViewMatrix[7] = 0f;
        rotSnap.ViewMatrix[8] = rot.M31; rotSnap.ViewMatrix[9] = rot.M32; rotSnap.ViewMatrix[10] = rot.M33; rotSnap.ViewMatrix[11] = 0f;
        rotSnap.ViewMatrix[12] = tx;     rotSnap.ViewMatrix[13] = ty;     rotSnap.ViewMatrix[14] = tz;     rotSnap.ViewMatrix[15] = 1f;

        rotSnap.ProjMatrix[0] = f / aspect;
        rotSnap.ProjMatrix[5] = f;
        rotSnap.ProjMatrix[10] = -(far + near) / (far - near);
        rotSnap.ProjMatrix[11] = -1f;
        rotSnap.ProjMatrix[14] = -(2f * far * near) / (far - near);

        var vp = EspRenderer.BuildViewProjectionMatrix(in rotSnap);
        (float X, float Y, float Z)[] testPoints =
        [
            (0f, 0f, -20f),
            (15f, 8f, -35f),
            (-12f, -3f, -25f),
            (5f, 2f, -150f),
            (12.5f, 4.2f, 50f), // likely behind camera
            (25f, 10f, -45f),
        ];

        var projectedCount = 0;
        foreach (var pt in testPoints)
        {
            var okOrig = EspRenderer.ProjectWorldToScreen(in rotSnap, pt.X, pt.Y, pt.Z, width, height, out var origPos);
            var okVp = EspRenderer.ProjectWorldToScreenVp(in vp, pt.X, pt.Y, pt.Z, width, height, out var vpPos);
            Assert(okOrig == okVp,
                $"VP projection visibility mismatch at ({pt.X},{pt.Y},{pt.Z}): orig={okOrig}, vp={okVp}");
            if (okOrig)
            {
                projectedCount++;
                Assert(MathF.Abs(vpPos.X - origPos.X) <= 1e-4f && MathF.Abs(vpPos.Y - origPos.Y) <= 1e-4f,
                    $"VP projection delta exceeded 1e-4f: orig=({origPos.X},{origPos.Y}), vp=({vpPos.X},{vpPos.Y})");
            }
        }
        Assert(projectedCount >= 2, $"Expected at least 2 visible VP test points, got {projectedCount}");
    }

    private static void RunEspSettingsCacheSelfTest()
    {
        var settings = new EspSettings();
        var q1 = settings.BuildCategoriesQuery();
        var q2 = settings.BuildCategoriesQuery();
        Assert(q1 == "chest,mine,plant,collectible,teleport,enemy",
            $"Default categories query mismatch: '{q1}'");
        Assert(ReferenceEquals(q1, q2),
            "Unchanged EspSettings.BuildCategoriesQuery must return cached reference-equal string");

        settings.ShowPoi = true;
        var q3 = settings.BuildCategoriesQuery();
        var q4 = settings.BuildCategoriesQuery();
        Assert(q3 == "chest,mine,plant,collectible,teleport,enemy,poi",
            $"Updated categories query mismatch: '{q3}'");
        Assert(!ReferenceEquals(q1, q3),
            "Modified EspSettings must invalidate cached categories query");
        Assert(ReferenceEquals(q3, q4),
            "Subsequent unchanged BuildCategoriesQuery must return cached reference");

        settings.ShowChest = false;
        settings.ShowMine = false;
        settings.ShowPlant = false;
        settings.ShowCollectible = false;
        settings.ShowTeleport = false;
        settings.ShowEnemy = false;
        settings.ShowPoi = false;
        Assert(settings.BuildCategoriesQuery() == "none",
            "All-disabled EspSettings must return 'none'");
    }

    private static void RunLabelCacheSelfTest()
    {
        var snap1 = new object();
        var dto = new EspEntityDto
        {
            Id = "chest_01",
            EntityId = 1001,
            Category = "chest",
            Name = "补给箱"
        };

        var l1 = EspRenderer.GetCachedEntityLabel(snap1, 0, dto, 42.1f, true, true);
        var l2 = EspRenderer.GetCachedEntityLabel(snap1, 0, dto, 42.4f, true, true);
        Assert(l1 == "补给箱 [42m]", $"Unexpected label: '{l1}'");
        Assert(ReferenceEquals(l1, l2), "Same (entityId, intMeters, flags) must hit label cache");

        var l3 = EspRenderer.GetCachedEntityLabel(snap1, 0, dto, 43.2f, true, true);
        Assert(l3 == "补给箱 [43m]", $"Unexpected updated label: '{l3}'");
        Assert(!ReferenceEquals(l1, l3), "Changed meter distance must produce updated label");

        var snap2 = new object();
        var l4 = EspRenderer.GetCachedEntityLabel(snap2, 0, dto, 42.1f, true, true);
        Assert(l4 == "补给箱 [42m]", $"Unexpected post-clear label: '{l4}'");
        Assert(EspRenderer.LabelCacheCount == 1,
            $"Label cache must clear on snapshot change, expected count 1 got {EspRenderer.LabelCacheCount}");
    }

    private static void RunLodAndBudgetSelfTest(in BridgeSnapshot snap, float width, float height)
    {
        var near = EspRenderer.ResolveLodStyle(30f, showName: true, showDistance: true, enableDistanceLod: true);
        Assert(near.DiamondRadius == EspRenderer.DefaultDiamondRadius && near.ShowName && near.ShowDistance,
            "LOD <=60m must show full diamond + name + distance");

        var nearEdge = EspRenderer.ResolveLodStyle(60f, showName: true, showDistance: true, enableDistanceLod: true);
        Assert(nearEdge.ShowName && nearEdge.ShowDistance, "LOD at 60m boundary must stay in near tier");

        var mid = EspRenderer.ResolveLodStyle(95f, showName: true, showDistance: true, enableDistanceLod: true);
        Assert(mid.DiamondRadius == EspRenderer.DefaultDiamondRadius && !mid.ShowName && mid.ShowDistance,
            "LOD (60m, 140m] must show diamond + compact distance only");

        var midNoDist = EspRenderer.ResolveLodStyle(95f, showName: true, showDistance: false, enableDistanceLod: true);
        Assert(!midNoDist.ShowName && !midNoDist.ShowDistance,
            "LOD (60m, 140m] must respect ShowDistance=false");

        var far = EspRenderer.ResolveLodStyle(141f, showName: true, showDistance: true, enableDistanceLod: true);
        Assert(far.DiamondRadius == EspRenderer.FarDiamondRadius && !far.ShowName && !far.ShowDistance,
            "LOD >140m must show compact 4px diamond only");

        var lodOff = EspRenderer.ResolveLodStyle(180f, showName: true, showDistance: true, enableDistanceLod: false);
        Assert(lodOff.DiamondRadius == EspRenderer.DefaultDiamondRadius && lodOff.ShowName && lodOff.ShowDistance,
            "Disabled LOD must preserve full marker styling at all distances");

        var vp = EspRenderer.BuildViewProjectionMatrix(in snap);
        var settings = new EspSettings
        {
            Enabled = true,
            MaxDistance = 100f,
            MaxVisibleMarkers = 3,
            EnableDistanceLod = true
        };
        var entities = new List<EspEntityDto>
        {
            new() { Id = "behind", Category = "chest", X = 0f, Y = 0f, Z = 15f },    // behind camera
            new() { Id = "too_far", Category = "chest", X = 0f, Y = 0f, Z = -150f }, // > MaxDistance
            new() { Id = "e80", Category = "chest", X = 0f, Y = 0f, Z = -80f },      // in range #4
            new() { Id = "e20", Category = "chest", X = 0f, Y = 0f, Z = -20f },      // in range #2
            new() { Id = "e50", Category = "chest", X = 0f, Y = 0f, Z = -50f },      // in range #3
            new() { Id = "e10", Category = "chest", X = 0f, Y = 0f, Z = -10f },      // in range #1
            new() { Id = "poi_off", Category = "poi", X = 0f, Y = 0f, Z = -5f },     // category disabled
        };

        var buf = new EspRenderCandidate[2]; // intentionally tiny to test reusable grow
        var renderCount = EspRenderer.SelectVisibleCandidates(
            in vp,
            hasPlayerPos: true,
            px: 0f,
            py: 0f,
            pz: 0f,
            entities,
            settings,
            width,
            height,
            ref buf,
            out var visibleCount);

        Assert(visibleCount == 4, $"Expected 4 visible in-range candidates, got {visibleCount}");
        Assert(renderCount == 3, $"Expected MaxVisibleMarkers=3 rendered candidates, got {renderCount}");
        Assert(entities[buf[0].EntityIndex].Id == "e10", $"Nearest #1 expected e10, got {entities[buf[0].EntityIndex].Id}");
        Assert(entities[buf[1].EntityIndex].Id == "e20", $"Nearest #2 expected e20, got {entities[buf[1].EntityIndex].Id}");
        Assert(entities[buf[2].EntityIndex].Id == "e50", $"Nearest #3 expected e50, got {entities[buf[2].EntityIndex].Id}");
    }

    private static void AssertOffset(string fieldName, int expected)
    {
        var actual = Marshal.OffsetOf<BridgeSnapshot>(fieldName).ToInt32();
        Assert(actual == expected, $"BridgeSnapshot.{fieldName} offset expected {expected}, got {actual}");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
