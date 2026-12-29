using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Endfield.Launcher.Core;
using Endfield.Launcher.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Endfield.Launcher;

public partial class MainWindow : Window
{
    private const int WmNcLButtonDown = 0x00A1;
    private static readonly nint HtCaption = 0x0002;
    private const int VkLButton = 0x01;
    private const uint WmDropFiles = 0x0233;
    private const uint WmCopyData = 0x004A;
    private const uint WmCopyGlobalData = 0x0049;
    private const uint MsgFltAllow = 1;

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly LauncherHostService _hostService;
    private volatile bool _webViewReady;
    private bool _shutdownCompleted;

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

    public MainWindow()
    {
        InitializeComponent();
        Browser.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        Browser.AllowExternalDrop = true;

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
        }
        catch
        {
            // Best-effort UIPI drag-drop filter
        }
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            var userDataFolder = Path.Combine(_hostService.WorkspaceRoot, ".local", "webview2_launcher");
            Directory.CreateDirectory(userDataFolder);
            Directory.CreateDirectory(_hostService.UserMediaDir);

            var uiDir = _hostService.ResolveUiDir();
            if (!Directory.Exists(uiDir))
                Directory.CreateDirectory(uiDir);

            var environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            await Browser.EnsureCoreWebView2Async(environment);

            var core = Browser.CoreWebView2;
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

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.NavigationCompleted += (_, _) =>
            {
                _webViewReady = true;
                _hostService.StartMonitoring();
            };

            core.Navigate(LauncherMediaStore.UiEntryUrl);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"WebView2 初始化失败，请确认系统已安装 Microsoft Edge WebView2 Runtime。\n\n{ex.Message}",
                "EndfieldCS Launcher",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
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

        var firstFile = files[0];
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
        if (_shutdownCompleted || WindowState == WindowState.Minimized)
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
            if (!_shutdownCompleted)
                WindowState = WindowState.Minimized;
        });
    }

    private void CloseWindow()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_shutdownCompleted)
                Close();
        });
    }

    private void OnBridgeEvent(BridgeEventMessage evt)
    {
        if (!_webViewReady || _shutdownCompleted)
            return;

        var json = JsonSerializer.Serialize(evt, BridgeJsonOptions);
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (!_webViewReady || _shutdownCompleted || Browser.CoreWebView2 is null)
                return;
            try
            {
                await Browser.CoreWebView2.ExecuteScriptAsync($"window.__efBridgeEvent && window.__efBridgeEvent({json});");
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
            if (_shutdownCompleted || Browser.CoreWebView2 is null)
                return;
            try
            {
                await Browser.CoreWebView2.ExecuteScriptAsync($"window.__efBridgeReply && window.__efBridgeReply({json});");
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
        if (_shutdownCompleted)
            return;

        _shutdownCompleted = true;
        _webViewReady = false;
        try
        {
            Task.Run(() => _hostService.ShutdownAsync()).Wait(TimeSpan.FromSeconds(4));
        }
        catch
        {
            // Ensure window still closes cleanly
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
