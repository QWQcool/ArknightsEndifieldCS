using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using Endfield.Launcher.Core;
using Endfield.Launcher.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Endfield.Launcher;

public partial class MainWindow : Window
{
    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly LauncherHostService _hostService;
    private volatile bool _webViewReady;
    private bool _shutdownCompleted;

    public MainWindow()
    {
        InitializeComponent();
        Browser.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 239, 239, 237);

        var workspaceRoot = LauncherHostService.DiscoverWorkspaceRoot();
        _hostService = new LauncherHostService(
            workspaceRoot,
            BrowseExeDialogAsync,
            BrowseFolderDialogAsync);
        _hostService.BridgeEvent += OnBridgeEvent;

        Loaded += OnLoadedAsync;
        Closing += OnWindowClosing;
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            var userDataFolder = Path.Combine(_hostService.WorkspaceRoot, ".local", "webview2_launcher");
            Directory.CreateDirectory(userDataFolder);

            var environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            await Browser.EnsureCoreWebView2Async(environment);

            var core = Browser.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.NavigationCompleted += (_, _) =>
            {
                _webViewReady = true;
                _hostService.StartMonitoring();
            };

            var html = LoadUiHtml(_hostService.WorkspaceRoot);
            core.NavigateToString(html);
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

        if (e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            TryOpenExternalUrl(e.Uri);
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrWhiteSpace(e.Uri))
            TryOpenExternalUrl(e.Uri);
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string requestId = "";
        try
        {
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

            var data = await Task.Run(() => _hostService.HandleActionAsync(action, payloadDoc.RootElement));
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

    private static string LoadUiHtml(string workspaceRoot)
    {
        var diskCandidates = new[]
        {
            Path.Combine(workspaceRoot, "ef-server", "src", "Endfield.Launcher", "Ui", "index.html"),
            Path.Combine(AppContext.BaseDirectory, "Ui", "index.html"),
        };

        foreach (var candidate in diskCandidates)
        {
            if (File.Exists(candidate))
                return File.ReadAllText(candidate, Encoding.UTF8);
        }

        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("Endfield.Launcher.Ui.index.html");
        if (stream is not null)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        return """
            <!DOCTYPE html>
            <html lang="zh-CN">
            <head><meta charset="utf-8"><title>EndfieldCS Launcher</title></head>
            <body style="font-family:Segoe UI,sans-serif;background:#EFEFED;color:#111215;padding:32px;">
              <h2>EndfieldCS // 终末地本地私服启动器</h2>
              <p>UI 资源文件 <code>Ui/index.html</code> 尚未嵌入或未找到，请重新编译 Endfield.Launcher。</p>
            </body>
            </html>
            """;
    }
}
