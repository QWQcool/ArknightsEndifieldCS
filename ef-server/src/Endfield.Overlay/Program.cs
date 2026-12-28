using System.Globalization;
using System.Runtime.InteropServices;
using Endfield.Overlay.Bridge;
using Endfield.Overlay.Esp;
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

            Console.WriteLine("SELF_TEST_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF_TEST_FAIL: {ex.Message}");
            return 1;
        }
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
