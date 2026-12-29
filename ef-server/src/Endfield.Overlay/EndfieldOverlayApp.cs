using System.Drawing;
using System.Numerics;
using ClickableTransparentOverlay;
using Endfield.Overlay.Bridge;
using Endfield.Overlay.Esp;
using Endfield.Overlay.Server;
using Endfield.Overlay.Win32;
using ImGuiNET;

namespace Endfield.Overlay;

public sealed class EndfieldOverlayApp : ClickableTransparentOverlay.Overlay
{
    public const string OverlayWindowTitle = "Endfield Overlay";
    private const int MinValidOverlayExtent = 16;
    private const int MaxValidOverlayExtent = 16384;
    private const int IdleHotkeySliceMs = 15;
    private const int MaxConsecutiveRenderFailures = 30;

    private static readonly string[] CjkFontFileNames =
    [
        "msyh.ttc",
        "msyh.ttf",
        "Deng.ttf",
        "simhei.ttf",
        "simsun.ttc",
        "simsunb.ttf",
        "NotoSansCJKsc-Regular.otf",
        "SourceHanSansSC-Regular.otf",
    ];

    private readonly SharedMemoryReader _shm = new();
    private readonly BridgeTcpClient _bridge;
    private readonly ServerTrainerClient _server;
    private readonly KeyTracker _keys = new();
    private readonly EspSettings _esp = new();

    private bool _menuOpen = true;
    private bool _wasMenuOpen = true;
    private bool _initialWindowSetupDone;
    private bool _gameMinimized;
    private bool _wasGameMinimized;
    private bool _espPollingActive;
    private bool _isTopMostActive = true; // ClickableTransparentOverlay starts topmost
    private bool _lastTopMostFailed;
    private bool _cjkFontLoaded = true;
    private string _loadedFontPath = "";
    private GameAttachResult _attach = GameAttachResult.Empty;
    private uint _attachedPid;
    private ulong _attachedCreationTime;
    private nint TrackedHwnd => _attach.Status == GameWindowStatus.Attached ? _attach.Hwnd : nint.Zero;
    private long _nextHwndScanTick;
    private long _nextBoundsSyncTick;
    private long _nextTopMostTick;
    private long _nextBoundsErrorRetryTick;
    private int _consecutiveRenderFailures;
    private long _lastRenderErrorLogTick;
    private string _lastRenderError = "";

    // Combat / aura state
    private bool _autoKillAura;
    private float _auraRadius = 50f;
    private long _nextAuraTick;
    private float _damageMultEdit = 1f;
    private int _dropMultEdit = 1;
    private bool _dropMultDragging;

    // Client bridge control state
    private bool _flyEnabled;
    private bool _infDash;
    private bool _noCd;
    private bool _noCost;
    private bool _infUlt;
    private bool _infAtb;
    private bool _noDither = true;
    private float _flySpeedEdit = 15f;
    private float _speedMultEdit = 1f;
    private float _timeScaleEdit = 1f;
    private float _fovEdit = 60f;
    private float _camSensEdit = 1f;
    private long _bridgeUiSuppressSyncUntilTick;

    // Teleport & mission UI state
    private string _teleportSearch = "";
    private bool _includeAllTeleports;
    private bool _teleportTabInitialized;
    private float _customX;
    private float _customY;
    private float _customZ;

    // Last bridge snapshot metrics
    private BridgeSnapshot _lastSnap;
    private bool _hasSnap;

    // Theme accent colors
    private static readonly Vector4 AccentGold = new(1.00f, 0.835f, 0.31f, 1.00f);
    private static readonly Vector4 ColorOnline = new(0.50f, 0.88f, 0.56f, 1.00f);
    private static readonly Vector4 ColorOffline = new(1.00f, 0.45f, 0.45f, 1.00f);
    private static readonly Vector4 ColorWarn = new(1.00f, 0.72f, 0.25f, 1.00f);
    private static readonly Vector4 ColorMuted = new(0.68f, 0.72f, 0.78f, 1.00f);

    public EndfieldOverlayApp(string adminUrl, int bridgePort)
        : base(OverlayWindowTitle, true, 1280, 720)
    {
        VSync = true;
        _bridge = new BridgeTcpClient(bridgePort);
        _server = new ServerTrainerClient(adminUrl);
    }

    protected override unsafe Task PostInitialized()
    {
        // Critical: set WS_EX_TOOLWINDOW before Overlay calls InitTransparency.
        WindowTracker.SetToolWindowStyle(window.Handle);
        ImGuiNative.igGetIO()->IniFilename = null;

        PrimeHotkeys();
        LoadCjkFont();
        ApplyTacticalTheme();
        SyncOverlayBounds(force: true);

        return Task.CompletedTask;
    }

    internal static IReadOnlyList<string> ResolveCjkFontCandidates()
    {
        var dirs = new List<string>();

        void AddDir(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            var trimmed = path.Trim();
            if (!dirs.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                dirs.Add(trimmed);
        }

        // Bundled fonts next to executable (if distributed) take priority.
        AddDir(Path.Combine(AppContext.BaseDirectory, "fonts"));
        AddDir(AppContext.BaseDirectory);

        // Windows system fonts directory (works on non-C: system drives).
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.Fonts));

        // Per-user Windows 10/11 fonts directory.
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
            AddDir(Path.Combine(localAppData, "Microsoft", "Windows", "Fonts"));

        // Fallback via WINDIR if SpecialFolder.Fonts returned empty.
        var winDir = Environment.GetEnvironmentVariable("WINDIR");
        if (!string.IsNullOrWhiteSpace(winDir))
            AddDir(Path.Combine(winDir, "Fonts"));

        var result = new List<string>(dirs.Count * CjkFontFileNames.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs)
        {
            foreach (var fileName in CjkFontFileNames)
            {
                var fullPath = Path.Combine(dir, fileName);
                if (seen.Add(fullPath))
                    result.Add(fullPath);
            }
        }

        return result;
    }

    private unsafe void LoadCjkFont()
    {
        var existingCandidates = new List<string>();
        foreach (var path in ResolveCjkFontCandidates())
        {
            try
            {
                if (File.Exists(path))
                    existingCandidates.Add(path);
            }
            catch
            {
            }
        }

        if (existingCandidates.Count == 0)
        {
            _cjkFontLoaded = false;
            _loadedFontPath = "";
            return;
        }

        ReplaceFont(config =>
        {
            var io = ImGui.GetIO();
            config->OversampleH = 1;
            config->OversampleV = 1;
            config->PixelSnapH = 1;
            var glyphRanges = io.Fonts.GetGlyphRangesChineseFull();

            ImFontPtr loaded = default;
            foreach (var path in existingCandidates)
            {
                try
                {
                    var candidate = io.Fonts.AddFontFromFileTTF(path, 16f, config, glyphRanges);
                    if (candidate.NativePtr != null)
                    {
                        loaded = candidate;
                        _loadedFontPath = path;
                        _cjkFontLoaded = true;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (loaded.NativePtr == null)
            {
                _cjkFontLoaded = false;
                _loadedFontPath = "";
                io.Fonts.AddFontDefault();
            }

            ImGuiNative.igGetIO()->FontDefault = null;
        });
    }

    private static void ApplyTacticalTheme()
    {
        ImGui.StyleColorsDark();
        var style = ImGui.GetStyle();
        style.WindowRounding = 8f;
        style.ChildRounding = 6f;
        style.FrameRounding = 4f;
        style.PopupRounding = 5f;
        style.GrabRounding = 4f;
        style.TabRounding = 4f;
        style.ScrollbarRounding = 4f;
        style.WindowBorderSize = 1f;
        style.FrameBorderSize = 0f;
        style.WindowPadding = new Vector2(12f, 10f);
        style.FramePadding = new Vector2(8f, 5f);
        style.ItemSpacing = new Vector2(8f, 6f);

        var colors = style.Colors;
        colors[(int)ImGuiCol.WindowBg] = new Vector4(0.06f, 0.07f, 0.09f, 0.90f);
        colors[(int)ImGuiCol.ChildBg] = new Vector4(0.09f, 0.10f, 0.13f, 0.72f);
        colors[(int)ImGuiCol.PopupBg] = new Vector4(0.08f, 0.09f, 0.12f, 0.96f);
        colors[(int)ImGuiCol.Border] = new Vector4(0.95f, 0.78f, 0.25f, 0.35f);
        colors[(int)ImGuiCol.FrameBg] = new Vector4(0.14f, 0.16f, 0.20f, 0.92f);
        colors[(int)ImGuiCol.FrameBgHovered] = new Vector4(0.22f, 0.24f, 0.29f, 0.96f);
        colors[(int)ImGuiCol.FrameBgActive] = new Vector4(0.28f, 0.27f, 0.20f, 1.00f);
        colors[(int)ImGuiCol.TitleBg] = new Vector4(0.07f, 0.08f, 0.10f, 0.96f);
        colors[(int)ImGuiCol.TitleBgActive] = new Vector4(0.10f, 0.11f, 0.14f, 0.98f);
        colors[(int)ImGuiCol.CheckMark] = AccentGold;
        colors[(int)ImGuiCol.SliderGrab] = new Vector4(0.92f, 0.74f, 0.24f, 0.95f);
        colors[(int)ImGuiCol.SliderGrabActive] = new Vector4(1.00f, 0.87f, 0.42f, 1.00f);
        colors[(int)ImGuiCol.Button] = new Vector4(0.18f, 0.20f, 0.25f, 0.95f);
        colors[(int)ImGuiCol.ButtonHovered] = new Vector4(0.32f, 0.29f, 0.18f, 0.98f);
        colors[(int)ImGuiCol.ButtonActive] = new Vector4(0.50f, 0.42f, 0.16f, 1.00f);
        colors[(int)ImGuiCol.Header] = new Vector4(0.28f, 0.25f, 0.15f, 0.82f);
        colors[(int)ImGuiCol.HeaderHovered] = new Vector4(0.40f, 0.35f, 0.18f, 0.90f);
        colors[(int)ImGuiCol.HeaderActive] = new Vector4(0.52f, 0.44f, 0.18f, 1.00f);
        colors[(int)ImGuiCol.Tab] = new Vector4(0.12f, 0.14f, 0.18f, 0.95f);
        colors[(int)ImGuiCol.TabHovered] = new Vector4(0.36f, 0.31f, 0.17f, 0.98f);
        colors[(int)ImGuiCol.TabSelected] = new Vector4(0.46f, 0.38f, 0.15f, 1.00f);
        colors[(int)ImGuiCol.Separator] = new Vector4(0.95f, 0.78f, 0.25f, 0.22f);
        colors[(int)ImGuiCol.PlotHistogram] = new Vector4(0.92f, 0.76f, 0.26f, 0.90f);
    }

    internal static int ComputeIdleSleepMs(bool gameMinimized, bool menuOpen, bool espEnabled)
    {
        if (gameMinimized)
            return 120;
        if (!menuOpen && !espEnabled)
            return 65;
        return 0;
    }

    protected override void Render()
    {
        try
        {
            RenderCore();
            _consecutiveRenderFailures = 0;
        }
        catch (Exception ex)
        {
            HandleRenderException(ex);
        }
    }

    private void HandleRenderException(Exception ex)
    {
        _consecutiveRenderFailures++;
        _lastRenderError = $"{ex.GetType().Name}: {ex.Message}";

        var now = Environment.TickCount64;
        if (now - _lastRenderErrorLogTick >= 2000)
        {
            _lastRenderErrorLogTick = now;
            Console.Error.WriteLine($"[Endfield.Overlay] Render error (#{_consecutiveRenderFailures}): {ex}");
        }

        if (_consecutiveRenderFailures >= MaxConsecutiveRenderFailures)
        {
            Console.Error.WriteLine("[Endfield.Overlay] Too many consecutive render failures; closing overlay.");
            try
            {
                Close();
            }
            catch
            {
            }
            return;
        }

        Thread.Sleep(50);
    }

    private void RenderCore()
    {
        var now = Environment.TickCount64;
        SyncOverlayBounds(force: false);
        ProcessHotkeys();

        var isGameAttached = _attach.Status == GameWindowStatus.Attached && _attach.Hwnd != nint.Zero;
        var hasValidTargetPid =
            _attach.Status is GameWindowStatus.Attached or GameWindowStatus.Minimized &&
            _attach.Pid != 0 &&
            _attach.BlockedCandidateCount == 0;
        var overlayHwnd = window?.Handle ?? nint.Zero;
        var isForeground = isGameAttached && WindowTracker.IsForegroundMatching(_attach.Hwnd, overlayHwnd);

        if (hasValidTargetPid)
        {
            if (_shm.Read(out var freshSnap, expectedHostPid: _attach.Pid))
            {
                _hasSnap = true;
                _lastSnap = freshSnap;
            }
            else
            {
                _hasSnap = false;
                _lastSnap = default;
            }
        }
        else
        {
            if (_shm.IsOpen || _hasSnap)
                _shm.Reset(ShmReadStatus.Detached);
            _hasSnap = false;
            _lastSnap = default;
        }

        var canBridgeWrite = CanSendBridgeWrites(out _);
        _bridge.SetTargetGuard(hasValidTargetPid ? _attach.Pid : 0u, canBridgeWrite);

        SyncBridgeControlsFromSnapshot(now);
        if (_esp.Enabled && hasValidTargetPid)
        {
            _server.ConfigureEspPolling(true, _esp.BuildCategoriesQuery(), _esp.DetailMode);
            _espPollingActive = true;
        }
        else if (_espPollingActive)
        {
            _server.DisableEspPolling();
            _espPollingActive = false;
        }

        TickAutoKillAura(now);

        var overlaySize = Size;
        var espSnap = _server.EspSnapshot;
        if (isGameAttached && isForeground && !_gameMinimized && _esp.Enabled)
        {
            try
            {
                EspRenderer.RenderEsp(
                    in _lastSnap,
                    _hasSnap,
                    espSnap,
                    _esp,
                    overlaySize.Width,
                    overlaySize.Height);
            }
            catch (Exception ex)
            {
                EspRenderer.ResetFrameStats(0);
                _lastRenderError = $"ESP 渲染异常: {ex.Message}";
            }
        }
        else
        {
            EspRenderer.ResetFrameStats(espSnap?.Entities?.Count ?? 0);
        }

        if (!_menuOpen)
        {
            // Never float a watermark over other apps when detached or unfocused.
            if (isGameAttached && isForeground && !_gameMinimized)
                EspRenderer.RenderWatermark();
        }
        else if (!_gameMinimized)
        {
            RenderMainWindow();
        }

        // Force click-through immediately whenever menu is hidden or game is minimized.
        if ((!_menuOpen || _gameMinimized) && overlayHwnd != nint.Zero)
            WindowTracker.EnsureClickThrough(overlayHwnd);

        var visibilityChanged = _menuOpen != _wasMenuOpen || _gameMinimized != _wasGameMinimized;
        _wasMenuOpen = _menuOpen;
        _wasGameMinimized = _gameMinimized;

        if (!visibilityChanged)
        {
            var idleSleepMs = ComputeIdleSleepMs(_gameMinimized, _menuOpen, _esp.Enabled && isGameAttached && isForeground);
            if (idleSleepMs > 0)
                IdleSleepWithHotkeySampling(idleSleepMs);
        }
    }

    private void SyncOverlayBounds(bool force)
    {
        if (window is null || window.Handle == nint.Zero)
            return;

        var now = Environment.TickCount64;
        if (!force && now < _nextBoundsSyncTick)
            return;
        _nextBoundsSyncTick = now + 50;

        if (force || now >= _nextHwndScanTick)
        {
            var updated = WindowTracker.ScanAndVerifyTarget(_attach);
            var targetIdentityChanged =
                updated.Pid != _attachedPid ||
                updated.CreationTime != _attachedCreationTime ||
                updated.Status is GameWindowStatus.NotFound or GameWindowStatus.MultipleInstances;

            if (targetIdentityChanged && (_attachedPid != 0 || _shm.IsOpen || _hasSnap))
            {
                _shm.Reset(ShmReadStatus.Detached);
                _hasSnap = false;
                _lastSnap = default;
                _bridge.ResetConnectionAndQueue("目标游戏已退出或切换");
            }

            if (updated.Hwnd != _attach.Hwnd || updated.Pid != _attach.Pid || updated.Status != _attach.Status)
                _nextTopMostTick = 0;

            _attach = updated;
            _attachedPid = updated.Status is GameWindowStatus.Attached or GameWindowStatus.Minimized ? updated.Pid : 0u;
            _attachedCreationTime = _attachedPid != 0 ? updated.CreationTime : 0UL;
            _nextHwndScanTick = now + 250;
        }

        var isAttachedOrMinimized = _attach.Status is GameWindowStatus.Attached or GameWindowStatus.Minimized;
        var isAttached = _attach.Status == GameWindowStatus.Attached && _attach.Hwnd != nint.Zero;
        var isForeground = isAttached && WindowTracker.IsForegroundMatching(_attach.Hwnd, window.Handle);

        Rectangle targetBounds;
        if (isAttachedOrMinimized)
        {
            var targetHwnd = TrackedHwnd != nint.Zero ? TrackedHwnd : _attach.Hwnd;
            if (!WindowTracker.TryGetClientBounds(targetHwnd, out targetBounds))
            {
                _gameMinimized = true;
                if (_isTopMostActive)
                {
                    WindowTracker.ClearTopMost(window.Handle);
                    _isTopMostActive = false;
                }
                WindowTracker.EnsureClickThrough(window.Handle);
                return;
            }
            _gameMinimized = false;
        }
        else
        {
            _gameMinimized = false;
            targetBounds = WindowTracker.GetPrimaryMonitorBounds();
        }

        if (now >= _nextBoundsErrorRetryTick &&
            IsValidOverlayBounds(targetBounds))
        {
            var targetPos = new Point(targetBounds.X, targetBounds.Y);
            var targetSize = new Size(targetBounds.Width, targetBounds.Height);
            try
            {
                if (Position != targetPos)
                    Position = targetPos;
                if (Size != targetSize)
                    Size = targetSize;
            }
            catch (Exception ex)
            {
                _lastRenderError = $"窗口同步失败: {ex.Message}";
                _nextBoundsErrorRetryTick = now + 500;
            }
        }

        // Only maintain HWND_TOPMOST while attached to a focused game window (or focused overlay over it).
        var shouldBeTopMost = isAttached && !_gameMinimized && isForeground;
        if (shouldBeTopMost)
        {
            if (force || !_isTopMostActive || now >= _nextTopMostTick)
            {
                var ok = WindowTracker.EnsureTopMost(window.Handle);
                _lastTopMostFailed = !ok;
                _isTopMostActive = ok;
                _nextTopMostTick = now + 1500;
            }
        }
        else if (_isTopMostActive || force)
        {
            WindowTracker.ClearTopMost(window.Handle);
            _isTopMostActive = false;
            _lastTopMostFailed = false;
        }
    }

    internal static bool IsValidOverlayBounds(Rectangle bounds) =>
        bounds.Width >= MinValidOverlayExtent &&
        bounds.Height >= MinValidOverlayExtent &&
        bounds.Width <= MaxValidOverlayExtent &&
        bounds.Height <= MaxValidOverlayExtent &&
        bounds.X >= -32768 && bounds.X <= 32768 &&
        bounds.Y >= -32768 && bounds.Y <= 32768;

    private void PrimeHotkeys()
    {
        _keys.PrimeKey(WindowTracker.VK_INSERT, WindowTracker.IsKeyDown(WindowTracker.VK_INSERT));
        _keys.PrimeKey(WindowTracker.VK_F1, WindowTracker.IsKeyDown(WindowTracker.VK_F1));
        _keys.PrimeKey(WindowTracker.VK_F2, WindowTracker.IsKeyDown(WindowTracker.VK_F2));
        _keys.PrimeKey(WindowTracker.VK_F3, WindowTracker.IsKeyDown(WindowTracker.VK_F3));
        _keys.PrimeKey(WindowTracker.VK_F4, WindowTracker.IsKeyDown(WindowTracker.VK_F4));
    }

    private void IdleSleepWithHotkeySampling(int totalSleepMs)
    {
        var endTick = Environment.TickCount64 + totalSleepMs;
        var targetHwnd = TrackedHwnd;
        var overlayHwnd = window?.Handle ?? nint.Zero;

        while (true)
        {
            var remaining = endTick - Environment.TickCount64;
            if (remaining <= 0)
                break;

            Thread.Sleep((int)Math.Min(remaining, IdleHotkeySliceMs));

            var hasModifier = WindowTracker.HasModifierKeyDown();
            var isForeground = WindowTracker.IsForegroundMatching(targetHwnd, overlayHwnd);
            var allowMenuToggle = !hasModifier;
            var allowGameHotkeys = isForeground && !hasModifier;

            var wake = false;
            wake |= _keys.SampleWithLatch(WindowTracker.VK_INSERT, WindowTracker.IsKeyDown(WindowTracker.VK_INSERT), allowMenuToggle);
            wake |= _keys.SampleWithLatch(WindowTracker.VK_F1, WindowTracker.IsKeyDown(WindowTracker.VK_F1), allowMenuToggle);
            wake |= _keys.SampleWithLatch(WindowTracker.VK_F2, WindowTracker.IsKeyDown(WindowTracker.VK_F2), allowGameHotkeys);
            wake |= _keys.SampleWithLatch(WindowTracker.VK_F3, WindowTracker.IsKeyDown(WindowTracker.VK_F3), allowGameHotkeys);
            wake |= _keys.SampleWithLatch(WindowTracker.VK_F4, WindowTracker.IsKeyDown(WindowTracker.VK_F4), allowGameHotkeys);

            if (wake)
                break;
        }
    }

    private void ProcessHotkeys()
    {
        var targetHwnd = TrackedHwnd;
        var overlayHwnd = window?.Handle ?? nint.Zero;
        var isForeground = WindowTracker.IsForegroundMatching(targetHwnd, overlayHwnd);
        var hasModifier = WindowTracker.HasModifierKeyDown();
        var allowMenuToggle = !hasModifier;
        var allowGameHotkeys = isForeground && !hasModifier;

        // Always sample & update EVERY tracked key BEFORE any gating/return so modifier release order
        // (e.g. releasing Ctrl before F4) or focus switches can never trigger stale held keys.
        var insertPressed = _keys.ConsumePressed(WindowTracker.VK_INSERT, WindowTracker.IsKeyDown(WindowTracker.VK_INSERT), allowMenuToggle);
        var f1Pressed = _keys.ConsumePressed(WindowTracker.VK_F1, WindowTracker.IsKeyDown(WindowTracker.VK_F1), allowMenuToggle);
        var f2Pressed = _keys.ConsumePressed(WindowTracker.VK_F2, WindowTracker.IsKeyDown(WindowTracker.VK_F2), allowGameHotkeys);
        var f3Pressed = _keys.ConsumePressed(WindowTracker.VK_F3, WindowTracker.IsKeyDown(WindowTracker.VK_F3), allowGameHotkeys);
        var f4Pressed = _keys.ConsumePressed(WindowTracker.VK_F4, WindowTracker.IsKeyDown(WindowTracker.VK_F4), allowGameHotkeys);

        if (insertPressed || f1Pressed)
        {
            _menuOpen = !_menuOpen;
            if (!_menuOpen && overlayHwnd != nint.Zero)
                WindowTracker.EnsureClickThrough(overlayHwnd);
        }

        if (!allowGameHotkeys)
            return;

        if (f2Pressed && CanSendBridgeWrites(out _))
        {
            _flyEnabled = !_flyEnabled;
            _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
            _bridge.SendCommandFireAndForget(_flyEnabled ? "SET fly 1" : "SET fly 0");
        }

        if (f3Pressed && CanTriggerServerGameHotkeys())
            _server.KillNearbyFireAndForget(_auraRadius, 100, true);

        if (f4Pressed && CanTriggerServerGameHotkeys())
            _server.SkipMissionFireAndForget(null, "mission");
    }

    private bool HasTargetConflictOrPidMismatch(out string? reason)
    {
        if (_attach.Status == GameWindowStatus.MultipleInstances || _attach.BlockedCandidateCount > 0)
        {
            reason = _attach.Status == GameWindowStatus.MultipleInstances
                ? "检测到多个游戏实例，已禁用自动操作与桥接写入"
                : "存在无法验证身份的游戏实例，已禁用自动操作与桥接写入";
            return true;
        }

        if (_attach.Status is not (GameWindowStatus.Attached or GameWindowStatus.Minimized) || _attach.Pid == 0)
        {
            reason = "未附着唯一有效的游戏进程";
            return true;
        }

        if (_shm.LastStatus == ShmReadStatus.PidMismatch ||
            (_hasSnap && _lastSnap.HostPid != 0 && _lastSnap.HostPid != _attach.Pid))
        {
            var shmPid = _hasSnap ? _lastSnap.HostPid : _shm.ObservedHostPid;
            reason = $"共享内存宿主 PID ({shmPid}) 与附着游戏 PID ({_attach.Pid}) 不一致";
            return true;
        }

        var bridgeState = _bridge.State;
        if (bridgeState.IsConnected && bridgeState.RemotePid != _attach.Pid)
        {
            reason = bridgeState.RemotePid == 0
                ? "TCP 桥接未返回有效宿主 PID，无法确认与附着游戏一致"
                : $"TCP 桥接宿主 PID ({bridgeState.RemotePid}) 与附着游戏 PID ({_attach.Pid}) 不一致";
            return true;
        }

        if (_hasSnap && bridgeState.IsConnected && bridgeState.RemotePid != 0 &&
            _lastSnap.HostPid != 0 && bridgeState.RemotePid != _lastSnap.HostPid)
        {
            reason = $"TCP 桥接 PID ({bridgeState.RemotePid}) 与共享内存 PID ({_lastSnap.HostPid}) 不一致";
            return true;
        }

        reason = null;
        return false;
    }

    private bool CanSendBridgeWrites(out string? blockReason) =>
        !HasTargetConflictOrPidMismatch(out blockReason);

    private bool CanTriggerServerGameHotkeys()
    {
        if (HasTargetConflictOrPidMismatch(out _))
            return false;

        return _server.TryGetValidatedTargetUid(out _, out _) &&
               _server.StateSnapshot.State?.Online == true;
    }

    private bool CanRunAutoActions(out string? blockReason)
    {
        if (HasTargetConflictOrPidMismatch(out blockReason))
            return false;

        if (!_server.IsStateFresh())
        {
            blockReason = "服务端状态已过期，暂停自动操作";
            return false;
        }

        if (!_server.TryGetValidatedTargetUid(out _, out blockReason))
            return false;

        if (_server.StateSnapshot.State?.Online != true)
        {
            blockReason = "目标玩家未在线";
            return false;
        }

        blockReason = null;
        return true;
    }

    private void SyncBridgeControlsFromSnapshot(long now)
    {
        if (!_hasSnap || now < _bridgeUiSuppressSyncUntilTick)
            return;

        _flyEnabled = _lastSnap.HasFlag(BridgeFlags.FlyEnabled);
        _infDash = _lastSnap.HasFlag(BridgeFlags.InfDash);
        _noCd = _lastSnap.HasFlag(BridgeFlags.NoCd);
        _noCost = _lastSnap.HasFlag(BridgeFlags.NoCost);
        _infUlt = _lastSnap.HasFlag(BridgeFlags.InfUlt);
        _infAtb = _lastSnap.HasFlag(BridgeFlags.InfAtb);
        _noDither = _lastSnap.HasFlag(BridgeFlags.NoDither);

        if (!ImGui.IsAnyItemActive())
        {
            if (_lastSnap.FlySpeed >= 1f && _lastSnap.FlySpeed <= 200f)
                _flySpeedEdit = _lastSnap.FlySpeed;
            if (_lastSnap.SpeedMult >= 0.1f && _lastSnap.SpeedMult <= 20f)
                _speedMultEdit = _lastSnap.SpeedMult;
            if (_lastSnap.TimeScale >= 0.1f && _lastSnap.TimeScale <= 20f)
                _timeScaleEdit = _lastSnap.TimeScale;
            if (_lastSnap.Fov >= 40f && _lastSnap.Fov <= 120f)
                _fovEdit = _lastSnap.Fov;
            if (_lastSnap.DamageMult >= 0.1f && _lastSnap.DamageMult <= 1000f)
                _damageMultEdit = _lastSnap.DamageMult;
        }
    }

    private void TickAutoKillAura(long now)
    {
        if (!_autoKillAura || now < _nextAuraTick)
            return;

        if (!CanRunAutoActions(out _))
            return;

        _nextAuraTick = now + 1200;
        _server.KillNearbyFireAndForget(_auraRadius, 50, true);
    }

    private void RenderMainWindow()
    {
        if (!_initialWindowSetupDone)
        {
            ImGui.SetNextWindowPos(new Vector2(36f, 44f), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new Vector2(680f, 540f), ImGuiCond.FirstUseEver);
            _initialWindowSetupDone = true;
        }

        ImGui.SetNextWindowSizeConstraints(new Vector2(560f, 420f), new Vector2(1400f, 1000f));

        var open = true;
        if (!ImGui.Begin("Endfield 控制台  [Insert/F1 隐藏 | X 退出]", ref open, ImGuiWindowFlags.NoCollapse))
        {
            ImGui.End();
            if (!open)
                Close();
            return;
        }
        if (!open)
        {
            ImGui.End();
            Close();
            return;
        }

        RenderTopStatusBar();
        RenderDiagnosticBanners();
        ImGui.Separator();

        if (ImGui.BeginTabBar("EndfieldTabs"))
        {
            if (ImGui.BeginTabItem("战斗"))
            {
                RenderCombatTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("移动与客户端"))
            {
                RenderMovementAndBridgeTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("3D 透视"))
            {
                RenderEspTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("传送与任务"))
            {
                if (!_teleportTabInitialized)
                {
                    _teleportTabInitialized = true;
                    _server.RequestTeleportsRefresh(_includeAllTeleports);
                }
                RenderTeleportAndMissionTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("连接与状态"))
            {
                RenderConnectionTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        ImGui.Separator();
        RenderFooterBar();
        ImGui.End();
    }

    private void RenderTopStatusBar()
    {
        var serverSnap = _server.StateSnapshot;
        var bridgeState = _bridge.State;

        ImGui.TextColored(serverSnap.Reachable ? ColorOnline : ColorOffline,
            serverSnap.Reachable ? "[在线] 服务端" : "[离线] 服务端");
        ImGui.SameLine();

        var uid = serverSnap.State?.Uid;
        var online = serverSnap.State?.Online == true;
        if (online && !string.IsNullOrEmpty(uid))
        {
            var scene = serverSnap.State?.Player?.SceneId ?? "";
            ImGui.TextColored(ColorOnline, $"UID: {uid} ({scene})");
        }
        else
        {
            ImGui.TextColored(ColorMuted, "等待玩家登录");
        }

        ImGui.SameLine();
        ImGui.TextColored(bridgeState.IsConnected ? ColorOnline : ColorOffline,
            bridgeState.IsConnected ? $"| [在线] 桥接 {bridgeState.LastLatencyMs:0.#}ms" : "| [离线] 桥接");

        var hideBtnWidth = 88f;
        ImGui.SameLine();
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > hideBtnWidth + 12f)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - hideBtnWidth);
            if (ImGui.SmallButton("隐藏 [F1]"))
                _menuOpen = false;
        }
    }

    private static void TextWrappedColored(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private void RenderDiagnosticBanners()
    {
        if (!_cjkFontLoaded)
        {
            TextWrappedColored(ColorWarn,
                "[FONT] No CJK system font loaded; Chinese labels may show '?'. Install Microsoft YaHei / DengXian or place a CJK font in ./fonts/.");
        }

        if (_attach.Status == GameWindowStatus.MultipleInstances)
        {
            TextWrappedColored(ColorWarn,
                $"{_attach.DiagnosticMessage}（已自动禁用桥接写入与自动清怪）");
        }
        else if (_attach.BlockedCandidateCount > 0)
        {
            TextWrappedColored(ColorWarn,
                $"{_attach.DiagnosticMessage}（已禁用桥接写入与自动清怪）");
        }

        if (_attach.UipiStatus == UipiStatus.Mismatch)
        {
            TextWrappedColored(ColorWarn,
                "权限不匹配 (UIPI)：游戏以更高权限运行而悬浮窗为普通权限，可能导致置顶/热键失效——请以管理员身份启动悬浮窗或以普通权限运行私服。");
        }
        else if (_attach.UipiStatus == UipiStatus.Unverified)
        {
            TextWrappedColored(ColorWarn,
                $"权限状态无法验证 (Win32={_attach.TargetElevation.Win32Error})：无法确认目标进程完整性级别，请核对游戏与悬浮窗运行权限。");
        }

        if (HasTargetConflictOrPidMismatch(out var targetConflict) &&
            _attach.Status is GameWindowStatus.Attached or GameWindowStatus.Minimized &&
            !string.IsNullOrEmpty(targetConflict))
        {
            TextWrappedColored(ColorOffline, $"[目标安全拦截] {targetConflict}（已禁用桥接写入与自动操作）");
        }

        if (!_server.TryGetValidatedTargetUid(out _, out var uidBlockReason) &&
            !string.IsNullOrEmpty(_server.SelectedUid) &&
            !string.IsNullOrEmpty(uidBlockReason))
        {
            TextWrappedColored(ColorWarn, $"[UID 同步中] {uidBlockReason}，写操作按钮已暂时禁用。");
        }

        if (_shm.LastStatus == ShmReadStatus.VersionMismatch)
        {
            TextWrappedColored(ColorOffline,
                $"协议版本不匹配: 检测到客户端桥接 v{_shm.ObservedVersion}，悬浮窗需要 v{BridgeSnapshot.ExpectedVersion}（请用 start-pc.bat 重新部署最新 gfsdk.dll）");
        }

        if (_shm.LastStatus == ShmReadStatus.AccessDenied)
        {
            TextWrappedColored(ColorWarn,
                "共享内存访问被拒绝（可能是权限/UIPI 差异），请检查客户端与悬浮窗运行权限。");
        }

        if (_shm.LastStatus == ShmReadStatus.StaleFrame &&
            _attach.Status is GameWindowStatus.Attached or GameWindowStatus.Minimized)
        {
            TextWrappedColored(ColorWarn,
                "共享内存快照已过期（客户端长时间未刷新帧），已自动失效旧相机/坐标数据。");
        }

        if (_lastTopMostFailed)
        {
            TextWrappedColored(ColorWarn,
                "窗口置顶 (SetWindowPos HWND_TOPMOST) 调用失败，可能受权限或系统限制影响。");
        }
    }

    private void RenderCombatTab()
    {
        var serverSnap = _server.StateSnapshot;
        var trainer = serverSnap.State?.Trainer ?? new TrainerStateDto();
        var online = serverSnap.State?.Online == true;
        var bridgeConnected = _bridge.State.IsConnected;
        var canServerWrite = _server.TryGetValidatedTargetUid(out _, out var serverWriteBlockReason);
        var canBridgeWrite = CanSendBridgeWrites(out var bridgeWriteBlockReason);
        var canAutoAction = CanRunAutoActions(out var autoBlockReason);

        if (!_dropMultDragging)
            _dropMultEdit = Math.Clamp(trainer.DropMultiplier, 1, 20);

        if (ImGui.BeginChild("CombatScroll", new Vector2(0f, -6f), ImGuiChildFlags.None))
        {
            ImGui.TextColored(AccentGold, "基础战斗修改");
            if (!canServerWrite && !string.IsNullOrEmpty(serverWriteBlockReason))
                ImGui.TextColored(ColorMuted, $"服务端写操作不可用: {serverWriteBlockReason}");

            if (ImGui.BeginTable("CombatToggles", 3))
            {
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite);
                var godMode = trainer.GodMode;
                if (ImGui.Checkbox("无敌模式", ref godMode))
                    _server.PatchStateFireAndForget(new TrainerStatePatch { GodMode = godMode });
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite);
                var oneHit = trainer.OneHitKill;
                if (ImGui.Checkbox("一击必杀", ref oneHit))
                    _server.PatchStateFireAndForget(new TrainerStatePatch { OneHitKill = oneHit });
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite);
                var crit100 = trainer.CritRate100;
                if (ImGui.Checkbox("100% 暴击", ref crit100))
                    _server.PatchStateFireAndForget(new TrainerStatePatch { CritRate100 = crit100 });
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite && !canBridgeWrite);
                var infUlt = bridgeConnected && _hasSnap ? _infUlt : trainer.InfiniteUltimateSp;
                if (ImGui.Checkbox("无限大招", ref infUlt))
                {
                    if (canBridgeWrite)
                    {
                        _infUlt = infUlt;
                        _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                        _bridge.SendCommandFireAndForget(infUlt ? "SET inf_ult 1" : "SET inf_ult 0");
                    }
                    if (canServerWrite)
                        _server.PatchStateFireAndForget(new TrainerStatePatch { InfiniteUltimateSp = infUlt });
                }
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canBridgeWrite);
                if (ImGui.Checkbox("无限能量条 (满技力)", ref _infAtb))
                {
                    _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                    _bridge.SendCommandFireAndForget(_infAtb ? "SET inf_atb 1" : "SET inf_atb 0");
                }
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite);
                var infStamina = trainer.InfiniteStamina;
                if (ImGui.Checkbox("无限理智", ref infStamina))
                    _server.PatchStateFireAndForget(new TrainerStatePatch { InfiniteStamina = infStamina });
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite);
                var autoLoot = trainer.AutoLootDrops;
                if (ImGui.Checkbox("自动拾取掉落", ref autoLoot))
                    _server.PatchStateFireAndForget(new TrainerStatePatch { AutoLootDrops = autoLoot });
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!canServerWrite);
                var noConsume = trainer.NoItemConsume;
                if (ImGui.Checkbox("不消耗道具", ref noConsume))
                    _server.PatchStateFireAndForget(new TrainerStatePatch { NoItemConsume = noConsume });
                ImGui.EndDisabled();

                ImGui.EndTable();
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "伤害倍率 (客户端实时，日志见 lrc.log)");
            var dmgHookReady = bridgeConnected && _hasSnap && (_lastSnap.HookMask & (1u << 10)) != 0;
            if (dmgHookReady)
            {
                ImGui.TextColored(ColorOnline, "[OK] 伤害 Hook 已就绪 (DamagePackData.GetFinalAttackValue)");
            }
            else if (bridgeConnected)
            {
                ImGui.TextColored(ColorWarn, "[!] 客户端桥接已连接，但未检测到伤害 Hook (bit 10)");
            }
            else
            {
                ImGui.TextColored(ColorOffline, "[离线] 客户端桥接离线（需部署最新 v3 gfsdk.dll 并重启游戏）");
            }
            var atbHookReady = bridgeConnected && _hasSnap && (_lastSnap.HookMask & (1u << 11)) != 0;
            if (bridgeConnected && !atbHookReady)
            {
                ImGui.TextColored(ColorWarn, "[!] 未检测到能量条 Hook (BattleManager._UpdateAtb, bit 11)");
            }

            if (!canBridgeWrite && !string.IsNullOrEmpty(bridgeWriteBlockReason))
                ImGui.TextColored(ColorWarn, $"客户端桥接写入已禁用: {bridgeWriteBlockReason}");

            ImGui.BeginDisabled(!canBridgeWrite);
            ImGui.SetNextItemWidth(260f);
            ImGui.SliderFloat("伤害倍率", ref _damageMultEdit, 1f, 100f, "%.1fx");
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"SET damage_mult {_damageMultEdit:0.##}"));
            }

            foreach (var preset in new[] { 1f, 2f, 5f, 10f, 50f, 100f })
            {
                if (ImGui.SmallButton($"{preset:0}x##dmg"))
                {
                    _damageMultEdit = preset;
                    _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                    _bridge.SendCommandFireAndForget(
                        FormattableString.Invariant($"SET damage_mult {preset:0.##}"));
                }
                if (preset < 100f)
                    ImGui.SameLine();
            }
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.BeginDisabled(!canServerWrite);
            ImGui.SetNextItemWidth(260f);
            ImGui.SliderInt("掉落倍率", ref _dropMultEdit, 1, 20, "%dx");
            _dropMultDragging = ImGui.IsItemActive();
            if (ImGui.IsItemDeactivatedAfterEdit())
                _server.PatchStateFireAndForget(new TrainerStatePatch { DropMultiplier = _dropMultEdit });
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "快捷指令");
            ImGui.BeginDisabled(!canServerWrite && !canBridgeWrite);
            if (ImGui.Button("一键满大招 (当前队)"))
            {
                if (canServerWrite)
                    _server.FullUltimateFireAndForget(allChars: false);
                if (canBridgeWrite)
                    _bridge.SendCommandFireAndForget("FILL_ULT");
            }
            ImGui.SameLine();
            if (ImGui.Button("一键满大招 (全部)"))
            {
                if (canServerWrite)
                    _server.FullUltimateFireAndForget(allChars: true);
                if (canBridgeWrite)
                    _bridge.SendCommandFireAndForget("FILL_ULT");
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(!canServerWrite);
            if (ImGui.Button("全队回血/复活"))
                _server.HealAllFireAndForget(restoreSp: true, allChars: true);
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "秒杀光环");
            ImGui.Checkbox("自动秒杀光环 (1.2s)", ref _autoKillAura);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(200f);
            ImGui.SliderFloat("光环半径", ref _auraRadius, 10f, 150f, "%.0f m");
            if (_autoKillAura && !canAutoAction && !string.IsNullOrEmpty(autoBlockReason))
                ImGui.TextColored(ColorWarn, $"自动清怪已暂停: {autoBlockReason}");
            ImGui.BeginDisabled(!canServerWrite);
            if (ImGui.Button("立即清理周围怪 [F3]"))
                _server.KillNearbyFireAndForget(_auraRadius, 100, true);
            ImGui.EndDisabled();

            if (online && serverSnap.State?.Player?.Team is { Count: > 0 } team)
            {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.TextColored(AccentGold, "当前队伍状态");
                if (ImGui.BeginTable("TeamStatus", 4, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg))
                {
                    ImGui.TableSetupColumn("角色");
                    ImGui.TableSetupColumn("Lv");
                    ImGui.TableSetupColumn("HP");
                    ImGui.TableSetupColumn("大招技力");
                    ImGui.TableHeadersRow();

                    foreach (var m in team)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        var memberName = string.IsNullOrWhiteSpace(m.Name) ? m.TemplateId : m.Name;
                        ImGui.TextUnformatted(m.IsLeader ? $"[主] {memberName}" : memberName);
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted($"{m.Level}");
                        ImGui.TableNextColumn();
                        if (m.IsDead)
                            ImGui.TextColored(ColorOffline, "阵亡");
                        else
                            ImGui.TextUnformatted($"{m.Hp:0}/{m.MaxHp:0}");
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted($"{m.UltimateSp:0}");
                    }
                    ImGui.EndTable();
                }
            }
        }
        ImGui.EndChild();
    }

    private void RenderMovementAndBridgeTab()
    {
        var bridgeState = _bridge.State;
        var canBridgeWrite = CanSendBridgeWrites(out var bridgeWriteBlockReason);

        if (ImGui.BeginChild("BridgeScroll", new Vector2(0f, -6f), ImGuiChildFlags.None))
        {
            if (bridgeState.IsConnected)
            {
                ImGui.TextColored(ColorOnline, $"[OK] 客户端桥接已连接  (127.0.0.1:{_bridge.Port}, PID={bridgeState.RemotePid}, {bridgeState.LastLatencyMs:0.#} ms)");
                if (!string.IsNullOrWhiteSpace(bridgeState.LastStatus))
                    ImGui.TextColored(ColorMuted, $"状态回复: {bridgeState.LastStatus}");
            }
            else
            {
                ImGui.TextColored(ColorOffline, $"[离线] 客户端桥接离线  (127.0.0.1:{_bridge.Port})");
                ImGui.TextWrapped("请部署含 trainer_bridge 的 gfsdk.dll 并重启游戏后，移动/飞行/倍速/3D 投影等功能才会生效。");
                if (!string.IsNullOrWhiteSpace(bridgeState.LastError))
                    ImGui.TextColored(ColorMuted, $"详情: {bridgeState.LastError}");
            }

            if (!canBridgeWrite && !string.IsNullOrEmpty(bridgeWriteBlockReason))
                TextWrappedColored(ColorWarn, $"桥接写入已禁用: {bridgeWriteBlockReason}");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "移动与本地战斗开关");

            ImGui.BeginDisabled(!canBridgeWrite);
            if (ImGui.Checkbox("自由飞行 / 穿墙 (WASD + Space/Ctrl) [F2]", ref _flyEnabled))
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(_flyEnabled ? "SET fly 1" : "SET fly 0");
            }

            ImGui.SetNextItemWidth(260f);
            ImGui.SliderFloat("飞行速度", ref _flySpeedEdit, 5f, 80f, "%.1f");
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"SET fly_speed {_flySpeedEdit:0.##}"));
            }

            ImGui.SetNextItemWidth(260f);
            ImGui.SliderFloat("移动速度倍率", ref _speedMultEdit, 1f, 5f, "%.2fx");
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"SET speed {_speedMultEdit:0.##}"));
            }

            if (ImGui.Checkbox("无限冲刺 / 闪避", ref _infDash))
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(_infDash ? "SET inf_dash 1" : "SET inf_dash 0");
            }

            if (ImGui.Checkbox("技能本地 0 CD", ref _noCd))
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(_noCd ? "SET no_cd 1" : "SET no_cd 0");
            }

            if (ImGui.Checkbox("技能 0 消耗 / 无限技力", ref _noCost))
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(_noCost ? "SET no_cost 1" : "SET no_cost 0");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "时间与视角");

            ImGui.SetNextItemWidth(260f);
            ImGui.SliderFloat("剧情 / 游戏倍速", ref _timeScaleEdit, 1f, 5f, "%.2fx");
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"SET timescale {_timeScaleEdit:0.##}"));
            }

            foreach (var preset in new[] { 1f, 2f, 3f, 5f })
            {
                if (ImGui.SmallButton($"{preset:0}x"))
                {
                    _timeScaleEdit = preset;
                    _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                    _bridge.SendCommandFireAndForget(
                        FormattableString.Invariant($"SET timescale {preset:0.##}"));
                }
                if (preset < 5f)
                    ImGui.SameLine();
            }

            ImGui.Spacing();
            var fovStatus = !_hasSnap || _lastSnap.Fov < 1f ? "原版默认 (未覆盖)" : $"当前覆盖: {_lastSnap.Fov:0}°";
            ImGui.TextColored(ColorMuted, $"FOV 状态: {fovStatus}");
            ImGui.SetNextItemWidth(260f);
            ImGui.SliderFloat("FOV 视野", ref _fovEdit, 40f, 120f, "%.0f°");
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"SET fov {_fovEdit:0.##}"));
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("恢复原版 FOV"))
            {
                _fovEdit = 60f;
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget("SET fov 0");
            }
            ImGui.TextColored(ColorMuted, "提示: FOV 过高 (如 120°) 会使画面中心转向观感明显变慢，可恢复原版 FOV 或提高下方视角灵敏度。");

            ImGui.Spacing();
            ImGui.SetNextItemWidth(260f);
            ImGui.SliderFloat("视角灵敏度倍率", ref _camSensEdit, 0.5f, 5f, "%.2fx");
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"SET cam_sens {_camSensEdit:0.##}"));
            }
            foreach (var preset in new[] { 1f, 1.5f, 2f, 3f, 5f })
            {
                var label = preset == 1.5f ? "1.5x##cam" : $"{preset:0}x##cam";
                if (ImGui.SmallButton(label))
                {
                    _camSensEdit = preset;
                    _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                    _bridge.SendCommandFireAndForget(
                        FormattableString.Invariant($"SET cam_sens {preset:0.##}"));
                }
                if (preset < 5f)
                    ImGui.SameLine();
            }

            ImGui.Spacing();
            if (ImGui.Checkbox("完整去镜头虚化 (拉近 / 仰视 / 队友)", ref _noDither))
            {
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 350;
                _bridge.SendCommandFireAndForget(_noDither ? "SET no_dither 1" : "SET no_dither 0");
            }

            ImGui.Spacing();
            ImGui.Separator();
            if (ImGui.Button("一键重置客户端修改"))
            {
                _flyEnabled = false;
                _infDash = false;
                _noCd = false;
                _noCost = false;
                _infUlt = false;
                _infAtb = false;
                _noDither = true;
                _flySpeedEdit = 15f;
                _speedMultEdit = 1f;
                _timeScaleEdit = 1f;
                _fovEdit = 60f;
                _camSensEdit = 1f;
                _damageMultEdit = 1f;
                _bridgeUiSuppressSyncUntilTick = Environment.TickCount64 + 500;
                _bridge.SendCommandFireAndForget("RESET");
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("立即探针 (STATUS)"))
                _bridge.SendCommandFireAndForget("STATUS");
        }
        ImGui.EndChild();
    }

    private void RenderEspTab()
    {
        var enabled = _esp.Enabled;
        if (ImGui.Checkbox("启用 3D 透视总开关", ref enabled))
            _esp.Enabled = enabled;

        if (!_hasSnap || !_lastSnap.HasFlag(BridgeFlags.CameraValid))
        {
            ImGui.SameLine();
            ImGui.TextColored(ColorOffline, "(等待客户端相机矩阵，列表仍可传送)");
        }

        ImGui.Spacing();
        if (ImGui.BeginTable("EspCats", 4))
        {
            ImGui.TableNextColumn();
            var c = _esp.ShowChest;
            if (ImGui.Checkbox("宝箱", ref c)) _esp.ShowChest = c;
            ImGui.TableNextColumn();
            var m = _esp.ShowMine;
            if (ImGui.Checkbox("稀有矿区", ref m)) _esp.ShowMine = m;
            ImGui.TableNextColumn();
            var p = _esp.ShowPlant;
            if (ImGui.Checkbox("稀有采集物", ref p)) _esp.ShowPlant = p;
            ImGui.TableNextColumn();
            var col = _esp.ShowCollectible;
            if (ImGui.Checkbox("醚质/收集物", ref col)) _esp.ShowCollectible = col;

            ImGui.TableNextColumn();
            var tp = _esp.ShowTeleport;
            if (ImGui.Checkbox("传送点", ref tp)) _esp.ShowTeleport = tp;
            ImGui.TableNextColumn();
            var en = _esp.ShowEnemy;
            if (ImGui.Checkbox("怪物", ref en)) _esp.ShowEnemy = en;
            ImGui.TableNextColumn();
            var poi = _esp.ShowPoi;
            if (ImGui.Checkbox("POI", ref poi)) _esp.ShowPoi = poi;
            ImGui.EndTable();
        }

        var maxDist = _esp.MaxDistance;
        ImGui.SetNextItemWidth(240f);
        if (ImGui.SliderFloat("最大距离", ref maxDist, 20f, 500f, "%.0f m"))
            _esp.MaxDistance = maxDist;

        var maxMarkers = _esp.MaxVisibleMarkers;
        ImGui.SetNextItemWidth(240f);
        if (ImGui.SliderInt("最大渲染标记数", ref maxMarkers, 10, 300))
            _esp.MaxVisibleMarkers = maxMarkers;

        var showName = _esp.ShowName;
        if (ImGui.Checkbox("显示名称", ref showName)) _esp.ShowName = showName;
        ImGui.SameLine();
        var showDist = _esp.ShowDistance;
        if (ImGui.Checkbox("显示距离", ref showDist)) _esp.ShowDistance = showDist;
        ImGui.SameLine();
        var snaplines = _esp.ShowSnaplines;
        if (ImGui.Checkbox("中心连线", ref snaplines)) _esp.ShowSnaplines = snaplines;
        ImGui.SameLine();
        var enableLod = _esp.EnableDistanceLod;
        if (ImGui.Checkbox("距离 LOD 简化", ref enableLod)) _esp.EnableDistanceLod = enableLod;

        ImGui.TextUnformatted("数据模式:");
        ImGui.SameLine();
        if (ImGui.RadioButton("标记点 (marks)", _esp.DetailMode == "marks"))
            _esp.DetailMode = "marks";
        ImGui.SameLine();
        if (ImGui.RadioButton("精细节点 (nodes)", _esp.DetailMode == "nodes"))
            _esp.DetailMode = "nodes";

        ImGui.Separator();
        var espResp = _server.EspSnapshot;
        var canServerWrite = _server.TryGetValidatedTargetUid(out _, out _);
        var totalMarkers = espResp?.Entities?.Count ?? 0;
        var countText = espResp is null
            ? "暂无数据 (请开启透视总开关)"
            : $"当前渲染: {EspRenderer.LastRenderedCount} / {totalMarkers}  |  匹配: {espResp.ReturnedCount} / {espResp.TotalMatched} ({espResp.SceneId})";
        ImGui.TextColored(AccentGold, $"最近目标列表  {countText}");

        if (ImGui.BeginChild("EspList", new Vector2(0f, -6f), ImGuiChildFlags.Borders))
        {
            if (espResp?.Entities is { Count: > 0 } espEntities)
            {
                if (ImGui.BeginTable("EspTable", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY))
                {
                    ImGui.TableSetupColumn("类别", ImGuiTableColumnFlags.WidthFixed, 56f);
                    ImGui.TableSetupColumn("名称");
                    ImGui.TableSetupColumn("距离", ImGuiTableColumnFlags.WidthFixed, 68f);
                    ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 64f);
                    ImGui.TableHeadersRow();

                    var shown = 0;
                    foreach (var entity in espEntities)
                    {
                        if (entity is null)
                            continue;
                        if (shown >= 120)
                            break;
                        if (!_esp.IsCategoryEnabled(entity.Category))
                            continue;
                        if (entity.Dist.HasValue && entity.Dist.Value > _esp.MaxDistance)
                            continue;

                        shown++;
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        var colU32 = EspRenderer.GetCategoryColor(entity.Category);
                        ImGui.TextColored(ImGui.ColorConvertU32ToFloat4(colU32), EspRenderer.GetCategoryLabel(entity.Category));

                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted(string.IsNullOrWhiteSpace(entity.Name) ? entity.TemplateId : entity.Name);

                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted(entity.Dist.HasValue ? $"{entity.Dist.Value:0} m" : "-");

                        ImGui.TableNextColumn();
                        ImGui.PushID(entity.Id);
                        ImGui.BeginDisabled(!canServerWrite);
                        if (ImGui.SmallButton("传送"))
                        {
                            if (!string.IsNullOrEmpty(entity.TpPosId))
                                _server.TeleportFireAndForget(tpPosId: entity.TpPosId);
                            else
                                _server.TeleportFireAndForget(
                                    sceneNumId: espResp.SceneNumId > 0 ? espResp.SceneNumId : null,
                                    sceneId: string.IsNullOrEmpty(espResp.SceneId) ? null : espResp.SceneId,
                                    x: entity.X, y: entity.Y, z: entity.Z);
                        }
                        ImGui.EndDisabled();
                        ImGui.PopID();
                    }
                    ImGui.EndTable();
                }
            }
            else
            {
                ImGui.TextColored(ColorMuted, "暂无 ESP 目标数据。");
            }
        }
        ImGui.EndChild();
    }

    private void RenderTeleportAndMissionTab()
    {
        var stateResp = _server.StateSnapshot.State;
        var player = stateResp?.Player;
        var canServerWrite = _server.TryGetValidatedTargetUid(out var validatedUid, out var serverWriteBlockReason);
        var canBridgeWrite = CanSendBridgeWrites(out var bridgeWriteBlockReason);

        if (ImGui.BeginChild("TpMissionScroll", new Vector2(0f, -6f), ImGuiChildFlags.None))
        {
            ImGui.TextColored(AccentGold, "任务与进度快捷操作");
            if (!canServerWrite && !string.IsNullOrEmpty(serverWriteBlockReason))
                ImGui.TextColored(ColorWarn, $"写操作已锁定: {serverWriteBlockReason}");

            ImGui.BeginDisabled(!canServerWrite);
            if (ImGui.Button("一键跳过当前任务 [F4]"))
                _server.SkipMissionFireAndForget(null, "mission");
            ImGui.SameLine();
            if (ImGui.Button("推进一步任务"))
                _server.SkipMissionFireAndForget(null, "quest");
            ImGui.SameLine();
            if (ImGui.Button("跳过全部活跃任务"))
                _server.SkipMissionFireAndForget(null, "all_active");

            if (ImGui.Button("预设: Endgame (Lv60/WL7)"))
                _server.RunGmCommandFireAndForget(validatedUid, "preset endgame");
            ImGui.SameLine();
            if (ImGui.Button("预设: Story (剧情进度)"))
                _server.RunGmCommandFireAndForget(validatedUid, "preset story");

            if (player is { ActiveMissions.Count: > 0 })
            {
                ImGui.TextColored(ColorMuted, $"当前追踪: {player.TrackMissionId ?? "-"}  |  活跃任务: {player.ActiveMissions.Count}");
                var previewCount = Math.Min(player.ActiveMissions.Count, 5);
                for (var i = 0; i < previewCount; i++)
                {
                    var mid = player.ActiveMissions[i];
                    ImGui.PushID($"m_{mid}");
                    if (ImGui.SmallButton("跳过"))
                        _server.SkipMissionFireAndForget(mid, "mission");
                    ImGui.SameLine();
                    ImGui.TextUnformatted(mid);
                    ImGui.PopID();
                }
            }
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "自定义坐标瞬移");
            ImGui.SetNextItemWidth(100f);
            ImGui.InputFloat("X", ref _customX, 0f, 0f, "%.2f");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100f);
            ImGui.InputFloat("Y", ref _customY, 0f, 0f, "%.2f");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100f);
            ImGui.InputFloat("Z", ref _customZ, 0f, 0f, "%.2f");
            ImGui.SameLine();
            if (ImGui.SmallButton("填入当前位置"))
            {
                if (_hasSnap && _lastSnap.HasFlag(BridgeFlags.PlayerValid))
                {
                    FillCustomPosFromBridge();
                }
                else if (player?.Position is { } pos)
                {
                    _customX = pos.X;
                    _customY = pos.Y;
                    _customZ = pos.Z;
                }
            }

            ImGui.BeginDisabled(!canServerWrite);
            if (ImGui.Button("服务端跨图安全传送"))
                _server.TeleportFireAndForget(
                    sceneNumId: player?.SceneNumId > 0 ? player.SceneNumId : null,
                    sceneId: string.IsNullOrEmpty(player?.SceneId) ? null : player.SceneId,
                    x: _customX, y: _customY, z: _customZ);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(!canBridgeWrite);
            if (ImGui.Button("客户端同图瞬移"))
                _bridge.SendCommandFireAndForget(
                    FormattableString.Invariant($"TP {_customX:0.###} {_customY:0.###} {_customZ:0.###}"),
                    allowRetry: false);
            ImGui.EndDisabled();
            if (!canBridgeWrite && !string.IsNullOrEmpty(bridgeWriteBlockReason))
                ImGui.TextColored(ColorMuted, $"客户端瞬移不可用: {bridgeWriteBlockReason}");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "协议传送点");
            ImGui.SetNextItemWidth(220f);
            ImGui.InputTextWithHint("##tpSearch", "搜索传送点 ID / 场景 / 区域...", ref _teleportSearch, 128);
            ImGui.SameLine();
            if (ImGui.Checkbox("显示全部协议传送点", ref _includeAllTeleports))
                _server.SetIncludeAllTeleports(_includeAllTeleports);
            ImGui.SameLine();
            if (ImGui.SmallButton("刷新"))
                _server.RequestTeleportsRefresh(_includeAllTeleports);

            var tpResp = _server.TeleportsSnapshot;
            if (ImGui.BeginChild("TpList", new Vector2(0f, 200f), ImGuiChildFlags.Borders))
            {
                if (tpResp?.Teleports is { Count: > 0 } teleports)
                {
                    if (ImGui.BeginTable("TpTable", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY))
                    {
                        ImGui.TableSetupColumn("传送点 ID");
                        ImGui.TableSetupColumn("场景", ImGuiTableColumnFlags.WidthFixed, 120f);
                        ImGui.TableSetupColumn("距离", ImGuiTableColumnFlags.WidthFixed, 68f);
                        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 64f);
                        ImGui.TableHeadersRow();

                        var filter = _teleportSearch.Trim();
                        var shown = 0;
                        foreach (var tp in teleports)
                        {
                            if (tp is null)
                                continue;
                            if (shown >= 200)
                                break;

                            if (filter.Length > 0 &&
                                !tp.TpPosId.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                                !tp.SceneId.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                                !tp.Domain.Contains(filter, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            shown++;
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn();
                            ImGui.TextUnformatted(tp.TpPosId);
                            ImGui.TableNextColumn();
                            ImGui.TextUnformatted(tp.SceneId);
                            ImGui.TableNextColumn();
                            ImGui.TextUnformatted(tp.Dist.HasValue ? $"{tp.Dist.Value:0} m" : "-");
                            ImGui.TableNextColumn();
                            ImGui.PushID($"tp_{tp.TpPosId}");
                            ImGui.BeginDisabled(!canServerWrite);
                            if (ImGui.SmallButton("传送"))
                                _server.TeleportFireAndForget(tpPosId: tp.TpPosId);
                            ImGui.EndDisabled();
                            ImGui.PopID();
                        }
                        ImGui.EndTable();
                    }
                }
                else
                {
                    ImGui.TextColored(ColorMuted, "暂无传送点数据，点击“刷新”获取。");
                }
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();
    }

    private unsafe void FillCustomPosFromBridge()
    {
        fixed (float* pp = _lastSnap.PlayerPos)
        {
            _customX = pp[0];
            _customY = pp[1];
            _customZ = pp[2];
        }
    }

    private unsafe void RenderConnectionTab()
    {
        var serverSnap = _server.StateSnapshot;
        var state = serverSnap.State;
        var bridgeState = _bridge.State;

        if (ImGui.BeginChild("ConnScroll", new Vector2(0f, -6f), ImGuiChildFlags.None))
        {
            ImGui.TextColored(AccentGold, "服务端连接");
            ImGui.TextUnformatted($"ef-server 地址: {_server.AdminUrl}");
            ImGui.TextColored(serverSnap.Reachable ? ColorOnline : ColorOffline,
                serverSnap.Reachable ? "状态: 已连接" : $"状态: 未连接 ({serverSnap.PollError})");

            var currentSelection = string.IsNullOrEmpty(_server.SelectedUid) ? "自动 (首个在线)" : _server.SelectedUid;
            ImGui.SetNextItemWidth(220f);
            if (ImGui.BeginCombo("目标 UID", currentSelection))
            {
                if (ImGui.Selectable("自动 (首个在线)", string.IsNullOrEmpty(_server.SelectedUid)))
                    _server.SetSelectedUid("");

                var uids = _server.KnownOnlineUids.Count > 0
                    ? _server.KnownOnlineUids
                    : (IReadOnlyList<string>)(state?.OnlineUids ?? []);
                if (uids.Count > 0)
                {
                    foreach (var uid in uids)
                    {
                        var isSelected = string.Equals(_server.SelectedUid, uid, StringComparison.Ordinal);
                        if (ImGui.Selectable(uid, isSelected))
                            _server.SetSelectedUid(uid);
                    }
                }
                ImGui.EndCombo();
            }

            var stateAgeMs = _server.StateAgeMs;
            ImGui.TextUnformatted($"状态快照年龄: {(stateAgeMs >= 0 ? $"{stateAgeMs} ms" : "未同步")}  |  代次: #{_server.SelectionGeneration}");

            if (state?.Player is { } player)
            {
                ImGui.TextUnformatted($"场景: {player.SceneId} (#{player.SceneNumId})  |  冒险 Lv {player.AdventureLevel}  |  世界 Lv {player.WorldLevel}");
                if (player.Position is { } p)
                    ImGui.TextUnformatted($"服务端坐标: ({p.X:F2}, {p.Y:F2}, {p.Z:F2})");
                ImGui.TextUnformatted($"理智: {player.CurStamina}/{player.MaxStamina}");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "客户端桥接");
            ImGui.TextUnformatted($"TCP 控制端口: 127.0.0.1:{_bridge.Port}");
            ImGui.TextColored(bridgeState.IsConnected ? ColorOnline : ColorOffline,
                bridgeState.IsConnected
                    ? $"状态: 在线  (PID={bridgeState.RemotePid}, 延迟 {bridgeState.LastLatencyMs:0.#} ms, 回复 {bridgeState.LastStatus})"
                    : $"状态: 离线  ({bridgeState.LastError})");

            ImGui.TextUnformatted($"共享内存: {BridgeSnapshot.MapName} ({(_shm.IsOpen ? "已映射" : "未打开")} | {_shm.LastStatus} | 帧龄 {(_shm.LastFrameAgeMs >= 0 ? $"{_shm.LastFrameAgeMs}ms" : "-")})");
            if (_hasSnap)
            {
                fixed (float* cp = _lastSnap.CamPos)
                fixed (float* pp = _lastSnap.PlayerPos)
                {
                    ImGui.TextUnformatted($"协议版本: v{_lastSnap.Version} (期望 v{BridgeSnapshot.ExpectedVersion})  |  宿主 PID: {_lastSnap.HostPid}");
                    ImGui.TextUnformatted($"初始化阶段: {BridgeDiagnostics.FormatPhase(_lastSnap.InitPhase)} ({_lastSnap.InitPhase})");
                    ImGui.TextUnformatted($"Hook 进度: {BridgeDiagnostics.CountBits(_lastSnap.HookMask)}/{BridgeDiagnostics.CountBits(_lastSnap.ExpectedHookMask)} (0x{_lastSnap.HookMask:X} / 0x{_lastSnap.ExpectedHookMask:X})");
                    if (_lastSnap.LastErrorCode != 0)
                        ImGui.TextColored(ColorWarn, $"最后错误: {BridgeDiagnostics.FormatError(_lastSnap.LastErrorCode)} ({_lastSnap.LastErrorCode})");
                    ImGui.TextUnformatted($"帧数: {_lastSnap.FrameCounter}  |  Seq: {_lastSnap.Seq}  |  时间戳: {_lastSnap.TimestampMs}");
                    ImGui.TextUnformatted($"标志: InGame={_lastSnap.HasFlag(BridgeFlags.InGameplay)} Cam={_lastSnap.HasFlag(BridgeFlags.CameraValid)} Player={_lastSnap.HasFlag(BridgeFlags.PlayerValid)} InfUlt={_lastSnap.HasFlag(BridgeFlags.InfUlt)} InfAtb={_lastSnap.HasFlag(BridgeFlags.InfAtb)} CamSensActive={_lastSnap.HasFlag(BridgeFlags.CameraSensActive)} NoDither={_lastSnap.HasFlag(BridgeFlags.NoDither)}");
                    ImGui.TextUnformatted($"相机坐标: ({cp[0]:F2}, {cp[1]:F2}, {cp[2]:F2})  |  FOV: {_lastSnap.Fov:F1}  |  伤害倍率: {_lastSnap.DamageMult:0.##}x");
                    ImGui.TextUnformatted($"角色坐标: ({pp[0]:F2}, {pp[1]:F2}, {pp[2]:F2})");
                    ImGui.TextUnformatted($"分辨率: {_lastSnap.ScreenWidth}x{_lastSnap.ScreenHeight}");
                }
            }
            else if (_shm.LastStatus == ShmReadStatus.VersionMismatch)
            {
                ImGui.TextColored(ColorOffline,
                    $"协议版本不匹配: 检测到客户端桥接 v{_shm.ObservedVersion}，期望 v{BridgeSnapshot.ExpectedVersion}");
            }
            else
            {
                ImGui.TextColored(ColorMuted, "暂未读取到有效快照帧。");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(AccentGold, "渲染与窗口");
            var pacingMode = ComputeIdleSleepMs(_gameMinimized, _menuOpen, _esp.Enabled) switch
            {
                >= 120 => "最小化休眠 (~8 FPS)",
                > 0 => "隐藏节能 (~15 FPS)",
                _ => "活跃 (VSync)"
            };
            ImGui.TextUnformatted($"Overlay FPS: {ImGui.GetIO().Framerate:F1}  |  节流模式: {pacingMode}  |  标签缓存: {EspRenderer.LabelCacheCount}");
            ImGui.TextUnformatted($"窗口尺寸: {Size.Width}x{Size.Height} @ ({Position.X}, {Position.Y})");
            ImGui.TextUnformatted($"附着状态: {_attach.Status}  |  {_attach.DiagnosticMessage}");
            ImGui.TextUnformatted($"目标句柄: {(_attach.Hwnd != nint.Zero ? $"0x{_attach.Hwnd:X}" : "无 (使用主屏)")}");
            ImGui.TextUnformatted($"目标 PID / 启动时间戳: {(_attach.Pid != 0 ? $"{_attach.Pid} / {_attach.CreationTime}" : "-")}");
            ImGui.TextUnformatted($"规范路径: {(string.IsNullOrEmpty(_attach.CanonicalExePath) ? "-" : _attach.CanonicalExePath)}");

            var selfElev = _attach.SelfElevation;
            var targetElev = _attach.TargetElevation;
            var targetElevText = _attach.Pid == 0 && _attach.BlockedCandidateCount == 0
                ? "未附着"
                : targetElev.QuerySucceeded
                    ? $"Elevated={targetElev.IsElevated}, {targetElev.IntegrityLabel}"
                    : $"查询失败(Win32={targetElev.Win32Error})";
            var uipiLabel = _attach.UipiStatus switch
            {
                UipiStatus.Ok => "正常",
                UipiStatus.Mismatch => "不匹配",
                UipiStatus.Unverified => $"无法验证(Win32={targetElev.Win32Error})",
                _ => "未知",
            };
            var uipiColor = _attach.UipiStatus is UipiStatus.Mismatch or UipiStatus.Unverified ? ColorWarn : ColorMuted;
            ImGui.TextColored(
                uipiColor,
                $"权限 / UIPI: 自身(Elevated={selfElev.IsElevated}, {selfElev.IntegrityLabel}) | 目标({targetElevText}) | UIPI={uipiLabel}");
            ImGui.TextUnformatted($"中文字体: {(_cjkFontLoaded ? (string.IsNullOrEmpty(_loadedFontPath) ? "已加载" : _loadedFontPath) : "未加载 (回退默认字体)")}");
            if (!string.IsNullOrEmpty(_lastRenderError))
                ImGui.TextColored(ColorWarn, $"最近渲染提示: {_lastRenderError}");

            ImGui.Spacing();
            if (ImGui.Button("关闭悬浮窗"))
                Close();
        }
        ImGui.EndChild();
    }

    private void RenderFooterBar()
    {
        var feedback = _server.LastFeedback;
        if (feedback.TimestampUtc != DateTimeOffset.MinValue)
        {
            ImGui.TextColored(feedback.IsError ? ColorOffline : ColorMuted, feedback.Message);
        }
        else
        {
            ImGui.TextColored(ColorMuted, "热键: [Insert/F1] 菜单  [F2] 飞行  [F3] 清怪  [F4] 跳任务");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Stop overlay render loop first so Render() cannot access disposed clients.
            base.Dispose(true);
            _bridge.Dispose();
            _server.Dispose();
            _shm.Dispose();
            return;
        }

        base.Dispose(false);
    }
}
