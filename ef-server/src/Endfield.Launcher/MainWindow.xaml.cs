using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Endfield.Launcher.Core;
using Endfield.Launcher.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Endfield.Launcher;

public partial class MainWindow : Window
{
    private const double BaseWindowWidth = 1160.0;
    private const double BaseWindowHeight = 710.0;
    private const int WmNcLButtonDown = 0x00A1;
    private static readonly nint HtCaption = 0x0002;
    private const int VkLButton = 0x01;
    private const uint WmDropFiles = 0x0233;
    private const uint WmCopyData = 0x004A;
    private const uint WmCopyGlobalData = 0x0049;
    private const uint MsgFltAllow = 1;
    private const uint MonitorDefaultToNearest = 2;

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly LauncherHostService _hostService;
    private WebView2CompositionControl _browser;
    private HwndSource? _hwndSource;
    private volatile bool _webViewReady;
    private int _shutdownState; // 0 = running, 1 = shutting down, 2 = completed
    private bool _isInitializingWebView;
    private double _currentScale = 1.0;
    private int _rendererCrashCount;
    private DateTime _rendererCrashWindowStartUtc = DateTime.MinValue;
    private int _browserCrashCount;
    private DateTime _browserCrashWindowStartUtc = DateTime.MinValue;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int CbSize;
        public NativeRect RcMonitor;
        public NativeRect RcWork;
        public uint DwFlags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeWindowMessageFilterEx(nint hWnd, uint message, uint action, nint changeInfo);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MonitorInfo lpmi);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(nint hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(nint hDrop);

    public MainWindow()
    {
        InitializeComponent();
        _browser = Browser;
        _browser.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        _browser.AllowExternalDrop = true;

        var workspaceRoot = LauncherHostService.DiscoverWorkspaceRoot();
        _hostService = new LauncherHostService(
            workspaceRoot,
            BrowseExeDialogAsync,
            BrowseFolderDialogAsync,
            BrowseMediaDialogAsync,
            BeginWindowDrag,
            MinimizeWindow,
            CloseWindow);
        _hostService.BridgeEvent += OnBridgeEvent;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoadedAsync;
        Closing += OnWindowClosing;
        Drop += OnNativeWindowDrop;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
            return;

        try
        {
            ChangeWindowMessageFilterEx(hwnd, WmDropFiles, MsgFltAllow, nint.Zero);
            ChangeWindowMessageFilterEx(hwnd, WmCopyData, MsgFltAllow, nint.Zero);
            ChangeWindowMessageFilterEx(hwnd, WmCopyGlobalData, MsgFltAllow, nint.Zero);
            DragAcceptFiles(hwnd, true);
        }
        catch
        {
            // Best-effort UIPI drag-drop filter
        }

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProcHook);

        ApplyWorkAreaScale();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ApplyWorkAreaScale();
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        ApplyWorkAreaScale();
        await InitializeWebViewAsync(recreateControl: false);
    }

    private async Task InitializeWebViewAsync(bool recreateControl)
    {
        if (_shutdownState != 0 || _isInitializingWebView)
            return;

        _isInitializingWebView = true;
        _webViewReady = false;
        try
        {
            if (recreateControl)
            {
                RecreateBrowserControl();
            }

            var userDataFolder = ResolveWritableWebViewUserDataFolder();
            Directory.CreateDirectory(_hostService.UserMediaDir);

            var uiDir = _hostService.ResolveUiDir();
            if (!Directory.Exists(uiDir))
                Directory.CreateDirectory(uiDir);

            var environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            await _browser.EnsureCoreWebView2Async(environment);

            var core = _browser.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;

            core.SetVirtualHostNameToFolderMapping(
                LauncherMediaStore.UiVirtualHost,
                uiDir,
                CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping(
                LauncherMediaStore.UserMediaVirtualHost,
                _hostService.UserMediaDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived -= OnWebMessageReceived;
            core.NavigationStarting -= OnNavigationStarting;
            core.NewWindowRequested -= OnNewWindowRequested;
            core.NavigationCompleted -= OnNavigationCompleted;
            core.ProcessFailed -= OnCoreWebView2ProcessFailed;

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += OnCoreWebView2ProcessFailed;

            ApplyBrowserZoomFactor();
            ShowFallbackOverlay(false);
            core.Navigate(LauncherMediaStore.UiEntryUrl);
        }
        catch (Exception ex)
        {
            _webViewReady = false;
            ShowFallbackOverlay(
                true,
                "WebView2 初始化失败",
                $"请确认系统已安装 Microsoft Edge WebView2 Runtime 且用户数据目录可写。\n\n{ex.Message}");
        }
        finally
        {
            _isInitializingWebView = false;
        }
    }

    private void RecreateBrowserControl()
    {
        try
        {
            if (_browser.CoreWebView2 is { } oldCore)
            {
                oldCore.WebMessageReceived -= OnWebMessageReceived;
                oldCore.NavigationStarting -= OnNavigationStarting;
                oldCore.NewWindowRequested -= OnNewWindowRequested;
                oldCore.NavigationCompleted -= OnNavigationCompleted;
                oldCore.ProcessFailed -= OnCoreWebView2ProcessFailed;
            }
        }
        catch
        {
            // Ignore detach errors on crashed browser process
        }

        BrowserHost.Children.Remove(_browser);
        try { _browser.Dispose(); } catch { }

        _browser = new WebView2CompositionControl
        {
            DefaultBackgroundColor = System.Drawing.Color.Transparent,
            AllowExternalDrop = true,
        };
        BrowserHost.Children.Add(_browser);
    }

    private string ResolveWritableWebViewUserDataFolder()
    {
        var candidates = new List<string>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
            candidates.Add(Path.Combine(localAppData, "EndfieldCS", "webview2_launcher"));
        candidates.Add(Path.Combine(_hostService.WorkspaceRoot, ".local", "webview2_launcher"));
        candidates.Add(Path.Combine(Path.GetTempPath(), "EndfieldCS", "webview2_launcher"));

        Exception? lastErr = null;
        foreach (var dir in candidates)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probeFile = Path.Combine(dir, $".write_probe_{Guid.NewGuid():N}.tmp");
                File.WriteAllText(probeFile, "ok");
                File.Delete(probeFile);
                return dir;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }

        throw new IOException("No writable WebView2 user data folder is available.", lastErr);
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_shutdownState != 0)
            return;

        if (e.IsSuccess)
        {
            _webViewReady = true;
            ShowFallbackOverlay(false);
            ApplyBrowserZoomFactor();
            _hostService.StartMonitoring();
            return;
        }

        if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            return;

        _webViewReady = false;
        ShowFallbackOverlay(
            true,
            "启动器界面加载失败",
            $"WebView2 页面导航未能成功完成（状态码：{e.WebErrorStatus}）。请点击下方按钮重试。");
    }

    private async void OnCoreWebView2ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (_shutdownState != 0)
            return;

        var now = DateTime.UtcNow;
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _webViewReady = false;
            if ((now - _browserCrashWindowStartUtc) > TimeSpan.FromSeconds(60))
            {
                _browserCrashWindowStartUtc = now;
                _browserCrashCount = 0;
            }
            _browserCrashCount++;

            if (_browserCrashCount <= 2)
            {
                ShowFallbackOverlay(true, "WebView2 浏览器进程已退出", "正在自动重建界面容器...");
                await Task.Delay(350);
                if (_shutdownState == 0)
                    await InitializeWebViewAsync(recreateControl: true);
            }
            else
            {
                ShowFallbackOverlay(
                    true,
                    "WebView2 浏览器进程连续异常退出",
                    "自动恢复次数已达上限，请点击“重试恢复”或退出后检查显卡驱动与 WebView2 Runtime。");
            }
            return;
        }

        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            _webViewReady = false;
            if ((now - _rendererCrashWindowStartUtc) > TimeSpan.FromSeconds(30))
            {
                _rendererCrashWindowStartUtc = now;
                _rendererCrashCount = 0;
            }
            _rendererCrashCount++;

            if (_rendererCrashCount <= 2)
            {
                try
                {
                    if (_browser.CoreWebView2 is not null)
                    {
                        _browser.CoreWebView2.Reload();
                        return;
                    }
                }
                catch
                {
                    // Fall through to recovery overlay
                }
            }

            ShowFallbackOverlay(
                true,
                "启动器渲染进程异常退出",
                $"渲染状态：{e.ProcessFailedKind}。点击“重试恢复”可重新载入界面。");
        }
    }

    private void ShowFallbackOverlay(bool visible, string? title = null, string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(title))
            FallbackTitle.Text = title;
        if (!string.IsNullOrWhiteSpace(message))
            FallbackMessage.Text = message;
        FallbackOverlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnFallbackRetryClick(object sender, RoutedEventArgs e)
    {
        _rendererCrashCount = 0;
        _browserCrashCount = 0;
        await InitializeWebViewAsync(recreateControl: _browser.CoreWebView2 is null);
    }

    private void OnFallbackCloseClick(object sender, RoutedEventArgs e)
    {
        CloseWindow();
    }

    private nint WndProcHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == WmDropFiles)
        {
            try
            {
                var count = DragQueryFileW(wParam, uint.MaxValue, null, 0);
                if (count > 0)
                {
                    var len = DragQueryFileW(wParam, 0, null, 0);
                    if (len > 0)
                    {
                        var sb = new StringBuilder((int)len + 2);
                        if (DragQueryFileW(wParam, 0, sb, (uint)sb.Capacity) > 0)
                        {
                            TryDispatchDroppedFile(sb.ToString());
                        }
                    }
                }
                handled = true;
            }
            catch
            {
                // Ignore malformed drop handle
            }
            finally
            {
                try { DragFinish(wParam); } catch { }
            }
        }
        return nint.Zero;
    }

    private void ApplyWorkAreaScale()
    {
        try
        {
            var workArea = GetCurrentMonitorWorkAreaDip();
            if (workArea.Width <= 0 || workArea.Height <= 0)
                return;

            var maxW = Math.Max(480.0, workArea.Width - 16.0);
            var maxH = Math.Max(320.0, workArea.Height - 16.0);
            var scale = Math.Min(1.0, Math.Min(maxW / BaseWindowWidth, maxH / BaseWindowHeight));
            scale = Math.Clamp(scale, 0.65, 1.0);
            _currentScale = scale;

            var targetW = Math.Round(BaseWindowWidth * scale);
            var targetH = Math.Round(BaseWindowHeight * scale);
            if (Math.Abs(Width - targetW) > 0.5) Width = targetW;
            if (Math.Abs(Height - targetH) > 0.5) Height = targetH;

            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                var clampedLeft = Math.Clamp(Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
                var clampedTop = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));
                if (Math.Abs(Left - clampedLeft) > 0.5) Left = clampedLeft;
                if (Math.Abs(Top - clampedTop) > 0.5) Top = clampedTop;
            }

            ApplyBrowserZoomFactor();
        }
        catch
        {
            // Keep default geometry if monitor metrics unavailable
        }
    }

    private void ApplyBrowserZoomFactor()
    {
        try
        {
            if (_browser.CoreWebView2 is not null)
                _browser.ZoomFactor = _currentScale;
        }
        catch
        {
            // Ignore transient zoom assignment failure
        }
    }

    private Rect GetCurrentMonitorWorkAreaDip()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var source = PresentationSource.FromVisual(this);
        if (hwnd != nint.Zero && source?.CompositionTarget is not null)
        {
            var hMon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (hMon != nint.Zero)
            {
                var info = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(hMon, ref info))
                {
                    var transform = source.CompositionTarget.TransformFromDevice;
                    var topLeft = transform.Transform(new Point(info.RcWork.Left, info.RcWork.Top));
                    var bottomRight = transform.Transform(new Point(info.RcWork.Right, info.RcWork.Bottom));
                    return new Rect(topLeft, bottomRight);
                }
            }
        }
        return SystemParameters.WorkArea;
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Uri))
            return;

        if (LauncherMediaStore.IsAllowedInternalNavigationUri(e.Uri))
            return;

        if (e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            TryOpenExternalUrl(e.Uri);
            return;
        }

        if (e.Uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrWhiteSpace(e.Uri) &&
            !LauncherMediaStore.IsAllowedInternalNavigationUri(e.Uri))
        {
            TryOpenExternalUrl(e.Uri);
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string requestId = "";
        try
        {
            var droppedFilePath = ExtractDroppedFilePath(e);

            using var doc = ParseWebMessage(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return;

            if (root.TryGetProperty("id", out var idEl))
                requestId = idEl.ValueKind == JsonValueKind.String ? (idEl.GetString() ?? "") : idEl.GetRawText();

            var action = root.TryGetProperty("action", out var actionEl) && actionEl.ValueKind == JsonValueKind.String
                ? actionEl.GetString() ?? ""
                : "";

            using var payloadDoc = root.TryGetProperty("payload", out var payloadEl)
                ? JsonDocument.Parse(payloadEl.GetRawText())
                : JsonDocument.Parse("{}");

            // Fast-path window chrome actions directly on the UI thread for 0ms drag responsiveness
            if (string.Equals(action, "windowDrag", StringComparison.Ordinal))
            {
                BeginWindowDragImmediate();
                await SendReplyAsync(new BridgeReplyMessage
                {
                    Id = requestId,
                    Ok = true,
                    Data = new { ok = true },
                });
                return;
            }

            if (string.Equals(action, "windowMinimize", StringComparison.Ordinal))
            {
                MinimizeWindow();
                await SendReplyAsync(new BridgeReplyMessage
                {
                    Id = requestId,
                    Ok = true,
                    Data = new { ok = true },
                });
                return;
            }

            if (string.Equals(action, "windowClose", StringComparison.Ordinal))
            {
                await SendReplyAsync(new BridgeReplyMessage
                {
                    Id = requestId,
                    Ok = true,
                    Data = new { closing = true },
                });
                CloseWindow();
                return;
            }

            var data = await Task.Run(() => _hostService.HandleActionAsync(action, payloadDoc.RootElement, droppedFilePath));
            await SendReplyAsync(new BridgeReplyMessage
            {
                Id = requestId,
                Ok = true,
                Data = data,
            });
        }
        catch (Exception ex)
        {
            await SendReplyAsync(new BridgeReplyMessage
            {
                Id = requestId,
                Ok = false,
                Error = ex.Message,
            });
        }
    }

    private void OnNativeWindowDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
            return;

        TryDispatchDroppedFile(files[0]);
    }

    private void TryDispatchDroppedFile(string? firstFile)
    {
        if (string.IsNullOrWhiteSpace(firstFile) || !File.Exists(firstFile))
            return;

        var ext = Path.GetExtension(firstFile).ToLowerInvariant();
        var kind = LauncherMediaStore.IsVideoExtension(ext) ? "bg" : "hero";
        if (!LauncherMediaStore.IsAllowedExtension(kind, ext))
            return;

        OnBridgeEvent(new BridgeEventMessage
        {
            Type = "fileDrop",
            Data = new { path = firstFile, kind, isVideo = LauncherMediaStore.IsVideoExtension(ext) },
        });
    }

    private void BeginWindowDrag()
    {
        Dispatcher.Invoke(BeginWindowDragImmediate);
    }

    private void BeginWindowDragImmediate()
    {
        if (_shutdownState != 0 || WindowState == WindowState.Minimized)
            return;

        // Avoid entering modal drag loop if the left mouse button was already released
        if ((GetAsyncKeyState(VkLButton) & 0x8000) == 0)
            return;

        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != nint.Zero)
            {
                ReleaseCapture();
                SendMessage(hwnd, WmNcLButtonDown, HtCaption, nint.Zero);
            }
        }
        catch
        {
            // Ignore transient drag cancellation
        }
    }

    private void MinimizeWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (_shutdownState == 0)
                WindowState = WindowState.Minimized;
        });
    }

    private void CloseWindow()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_shutdownState == 0)
                Close();
        });
    }

    private void OnBridgeEvent(BridgeEventMessage evt)
    {
        if (!_webViewReady || _shutdownState != 0)
            return;

        var json = JsonSerializer.Serialize(evt, BridgeJsonOptions);
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (!_webViewReady || _shutdownState != 0 || _browser.CoreWebView2 is null)
                return;
            try
            {
                await _browser.CoreWebView2.ExecuteScriptAsync($"window.__efBridgeEvent && window.__efBridgeEvent({json});");
            }
            catch
            {
                // Ignore script dispatch failure during shutdown
            }
        });
    }

    private Task SendReplyAsync(BridgeReplyMessage reply)
    {
        var json = JsonSerializer.Serialize(reply, BridgeJsonOptions);
        return Dispatcher.InvokeAsync(async () =>
        {
            if (_shutdownState != 0 || _browser.CoreWebView2 is null)
                return;
            try
            {
                await _browser.CoreWebView2.ExecuteScriptAsync($"window.__efBridgeReply && window.__efBridgeReply({json});");
            }
            catch
            {
                // Ignore script dispatch failure during shutdown
            }
        }).Task.Unwrap();
    }

    private Task<string?> BrowseExeDialogAsync(string? initialDir, string? title)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            var dialog = new OpenFileDialog
            {
                Title = string.IsNullOrWhiteSpace(title) ? "选择 Endfield.exe" : title,
                Filter = "Endfield.exe|Endfield.exe|Executable (*.exe)|*.exe",
                CheckFileExists = true,
            };
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
                dialog.InitialDirectory = initialDir;

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }).Task;
    }

    private Task<string?> BrowseFolderDialogAsync(string? initialDir, string? title)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            var dialog = new OpenFolderDialog
            {
                Title = string.IsNullOrWhiteSpace(title) ? "选择目录" : title,
                Multiselect = false,
            };
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
                dialog.InitialDirectory = initialDir;

            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }).Task;
    }

    private Task<string?> BrowseMediaDialogAsync(string kind, string? initialDir, string? title)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            var isHero = string.Equals(kind, "hero", StringComparison.OrdinalIgnoreCase);
            var dialog = new OpenFileDialog
            {
                Title = !string.IsNullOrWhiteSpace(title)
                    ? title
                    : (isHero ? "选择自定义看板立绘 (PNG / WebP / JPG / GIF)" : "选择自定义背景图片或视频 (PNG / WebP / MP4 / WebM)"),
                Filter = isHero
                    ? "立绘图片 (*.png;*.webp;*.jpg;*.jpeg;*.gif)|*.png;*.webp;*.jpg;*.jpeg;*.gif"
                    : "背景图片或视频 (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.mp4;*.webm)|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.mp4;*.webm|动态视频 (*.mp4;*.webm)|*.mp4;*.webm|静态图片 (*.png;*.jpg;*.jpeg;*.webp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.gif",
                CheckFileExists = true,
            };
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
                dialog.InitialDirectory = initialDir;

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }).Task;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_shutdownState == 2)
        {
            _hwndSource?.RemoveHook(WndProcHook);
            return;
        }

        // Cancel synchronous close and shut down managed server/overlay/scripts asynchronously
        // so the UI thread is never blocked and online sessions can save cleanly.
        e.Cancel = true;
        if (_shutdownState == 1)
            return;

        _shutdownState = 1;
        _webViewReady = false;
        Hide();
        _ = CompleteShutdownAndCloseAsync();
    }

    private async Task CompleteShutdownAndCloseAsync()
    {
        try
        {
            await Task.WhenAny(
                Task.Run(() => _hostService.ShutdownAsync()),
                Task.Delay(TimeSpan.FromSeconds(7)));
        }
        catch
        {
            // Ensure window still closes cleanly even if shutdown hits an error
        }
        finally
        {
            _shutdownState = 2;
            await Dispatcher.InvokeAsync(() =>
            {
                try { Close(); } catch { }
            });
        }
    }

    private static string? ExtractDroppedFilePath(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var objects = e.AdditionalObjects;
            if (objects is null || objects.Count == 0)
                return null;

            foreach (var obj in objects)
            {
                if (obj is CoreWebView2File file && !string.IsNullOrWhiteSpace(file.Path))
                    return file.Path;
            }
        }
        catch
        {
            // Ignore environments where AdditionalObjects is unavailable
        }
        return null;
    }

    private static JsonDocument ParseWebMessage(string webMessageAsJson)
    {
        var doc = JsonDocument.Parse(webMessageAsJson);
        if (doc.RootElement.ValueKind == JsonValueKind.String)
        {
            var inner = doc.RootElement.GetString() ?? "{}";
            doc.Dispose();
            return JsonDocument.Parse(inner);
        }
        return doc;
    }

    private static void TryOpenExternalUrl(string url)
    {
        try
        {
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
        }
        catch
        {
            // Ignore shell launch errors
        }
    }
}
