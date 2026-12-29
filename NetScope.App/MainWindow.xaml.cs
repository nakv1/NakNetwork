using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using NetScope.App.Bridge;
using NetScope.App.Services;

namespace NetScope.App;

public partial class MainWindow : Window, IHostWindowCallbacks
{
    private const string VirtualHostName = "app.netscope.local";
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;

    private readonly AppSettingsStore _settingsStore = new();
    private WebViewBridge? _bridge;

    public MainWindow()
    {
        InitializeComponent();

        var settings = _settingsStore.Load();
        ApplyChromeTheme(settings.Theme);
        ApplyChromeLanguage(settings.Language);

        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
                source.AddHook(WndProc);
        };

        StateChanged += (_, _) =>
        {
            bool isMax = WindowState == WindowState.Maximized;
            RootFrame.BorderThickness = isMax ? new Thickness(0) : new Thickness(1);
            RootFrame.Padding = new Thickness(0);
            MaxGlyph.Visibility = isMax ? Visibility.Collapsed : Visibility.Visible;
            RestoreGlyph.Visibility = isMax ? Visibility.Visible : Visibility.Collapsed;
            bool isEn = string.Equals(_settingsStore.Load().Language, "en", StringComparison.OrdinalIgnoreCase);
            MaxBtn.ToolTip = isMax ? (isEn ? "Restore" : "Восстановить") : (isEn ? "Maximize" : "Развернуть");
        };

        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _bridge?.Dispose();
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmGetMinMaxInfo)
        {
            WmGetMinMaxInfoHandler(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void WmGetMinMaxInfoHandler(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero)
        {
            var monitorInfo = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref monitorInfo))
            {
                var work = monitorInfo.rcWork;
                var mon = monitorInfo.rcMonitor;
                mmi.ptMaxPosition.X = Math.Abs(work.Left - mon.Left);
                mmi.ptMaxPosition.Y = Math.Abs(work.Top - mon.Top);
                mmi.ptMaxSize.X = Math.Abs(work.Right - work.Left);
                mmi.ptMaxSize.Y = Math.Abs(work.Bottom - work.Top);
            }
        }
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public WinPoint ptReserved;
        public WinPoint ptMaxSize;
        public WinPoint ptMaxPosition;
        public WinPoint ptMinTrackSize;
        public WinPoint ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int cbSize;
        public WinRect rcMonitor;
        public WinRect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetScope",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await WebView.EnsureCoreWebView2Async(env);

            var core = WebView.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = true;
#if !DEBUG
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
#endif

            _bridge = new WebViewBridge(this, _settingsStore);
            core.WebMessageReceived += (_, args) =>
            {
                string raw = args.WebMessageAsJson;
                if (!string.IsNullOrWhiteSpace(raw))
                    _bridge.HandleIncomingMessage(raw);
            };

            string? devUrl = App.StartupOptions.DevUrl;
            if (!string.IsNullOrWhiteSpace(devUrl)
                && Uri.TryCreate(devUrl, UriKind.Absolute, out var devUri)
                && (devUri.Scheme == Uri.UriSchemeHttp || devUri.Scheme == Uri.UriSchemeHttps))
            {
                core.Navigate(devUri.ToString());
                return;
            }

            string uiFolder = ResolveUiFolder();
            if (!Directory.Exists(uiFolder))
            {
                ShowFallback($"Папка интерфейса не найдена: {uiFolder}");
                return;
            }

            core.SetVirtualHostNameToFolderMapping(
                VirtualHostName,
                uiFolder,
                CoreWebView2HostResourceAccessKind.Allow);

            core.Navigate($"https://{VirtualHostName}/index.html");
        }
        catch (Exception ex)
        {
            ShowFallback($"Ошибка инициализации WebView2: {ex.Message}");
        }
    }

    private static string ResolveUiFolder()
    {
        string baseDir = AppContext.BaseDirectory;
        string localWwwroot = Path.Combine(baseDir, "wwwroot");
        if (File.Exists(Path.Combine(localWwwroot, "index.html")))
            return localWwwroot;

        string? extracted = TryExtractEmbeddedUi();
        if (!string.IsNullOrEmpty(extracted))
            return extracted;

        string devDist = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "NetScope.UI", "dist"));
        return Directory.Exists(devDist) ? devDist : localWwwroot;
    }

    private static string? TryExtractEmbeddedUi()
    {
        const string prefix = "embedded_wwwroot/";
        var asm = typeof(MainWindow).Assembly;
        var names = asm.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (names.Length == 0)
            return null;

        string ver = asm.GetName().Version?.ToString() ?? "1.0.0";
        string stamp = string.Join('|', names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ver + "|" + stamp)))[..10];
        string uiCacheRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetScope",
            "ui-cache");
        string cacheDir = Path.Combine(uiCacheRoot, $"{ver}-{hash}");

        // Удаляем старые неиспользуемые версии кэша, чтобы не копился мусор
        try
        {
            if (Directory.Exists(uiCacheRoot))
            {
                foreach (string oldDir in Directory.GetDirectories(uiCacheRoot))
                {
                    if (!string.Equals(oldDir, cacheDir, StringComparison.OrdinalIgnoreCase))
                    {
                        try { Directory.Delete(oldDir, recursive: true); } catch { /* ignore */ }
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        string indexPath = Path.Combine(cacheDir, "index.html");
        if (File.Exists(indexPath))
            return cacheDir;

        Directory.CreateDirectory(cacheDir);
        foreach (string resName in names)
        {
            string relative = resName[prefix.Length..]
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            string targetPath = Path.Combine(cacheDir, relative);
            string? targetDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);

            using Stream? src = asm.GetManifestResourceStream(resName);
            if (src == null)
                continue;
            using FileStream dst = File.Create(targetPath);
            src.CopyTo(dst);
        }

        return File.Exists(indexPath) ? cacheDir : null;
    }

    private void ShowFallback(string message)
    {
        WebView.Visibility = Visibility.Collapsed;
        FallbackMessage.Text = message;
        FallbackPanel.Visibility = Visibility.Visible;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OpenWebView2Download_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://developer.microsoft.com/en-us/microsoft-edge/webview2/",
                UseShellExecute = true
            });
        }
        catch
        {
            // ignore
        }
    }

    #region IHostWindowCallbacks

    public void PostJsonMessage(string json)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                WebView.CoreWebView2?.PostWebMessageAsJson(json);
            }
            catch
            {
                // Окно уже могло закрыться
            }
        });
    }

    public void ApplyTheme(string theme)
    {
        Dispatcher.BeginInvoke(() => ApplyChromeTheme(theme));
    }

    public void ApplyLanguage(string language)
    {
        Dispatcher.BeginInvoke(() => ApplyChromeLanguage(language));
    }

    public void RequestShutdown()
    {
        Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
    }

    public Task<string?> ShowSaveCsvDialogAsync(string defaultFileName)
    {
        var tcs = new TaskCompletionSource<string?>();
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                bool isEn = string.Equals(_settingsStore.Load().Language, "en", StringComparison.OrdinalIgnoreCase);
                var dlg = new SaveFileDialog
                {
                    Title = isEn ? "Export CSV - NakNetwork" : "Экспорт таблицы CSV - NakNetwork",
                    Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*",
                    DefaultExt = ".csv",
                    FileName = defaultFileName
                };
                bool? ok = dlg.ShowDialog(this);
                tcs.TrySetResult(ok == true ? dlg.FileName : null);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    public Task<string?> ShowSaveReportDialogAsync(string defaultFileName)
    {
        var tcs = new TaskCompletionSource<string?>();
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var dlg = new SaveFileDialog
                {
                    Title = "Сохранить сетевой отчёт NakNetwork",
                    Filter = "JSON отчёт (*.json)|*.json|Все файлы (*.*)|*.*",
                    DefaultExt = ".json",
                    FileName = defaultFileName
                };

                bool? ok = dlg.ShowDialog(this);
                tcs.TrySetResult(ok == true ? dlg.FileName : null);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    #endregion

    private void ApplyChromeTheme(string theme)
    {
        bool isLight = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);

        Color bgColor = isLight ? Color.FromRgb(245, 245, 247) : Color.FromRgb(10, 10, 12);
        Color barColor = isLight ? Color.FromRgb(236, 237, 241) : Color.FromRgb(13, 13, 17);
        Color borderColor = isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(22, 255, 255, 255);
        Color textColor = isLight ? Color.FromRgb(29, 29, 31) : Color.FromRgb(245, 245, 247);
        Color mutedColor = isLight ? Color.FromRgb(104, 107, 117) : Color.FromRgb(126, 126, 138);
        Color hoverBg = isLight ? Color.FromArgb(18, 15, 23, 42) : Color.FromArgb(24, 255, 255, 255);
        Color hoverFg = isLight ? Color.FromRgb(17, 17, 20) : Color.FromRgb(245, 245, 247);

        Background = new SolidColorBrush(bgColor);
        TitleBar.Background = new SolidColorBrush(barColor);
        TitleBar.BorderBrush = new SolidColorBrush(borderColor);
        RootFrame.BorderBrush = new SolidColorBrush(borderColor);
        TitleBrandText.Foreground = new SolidColorBrush(textColor);
        TitleSubText.Foreground = new SolidColorBrush(mutedColor);
        MinBtn.Foreground = new SolidColorBrush(mutedColor);
        MaxBtn.Foreground = new SolidColorBrush(mutedColor);
        CloseBtn.Foreground = new SolidColorBrush(mutedColor);
        Resources["TitleBtnHoverBg"] = new SolidColorBrush(hoverBg);
        Resources["TitleBtnHoverFg"] = new SolidColorBrush(hoverFg);

        WebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, bgColor.R, bgColor.G, bgColor.B);
    }

    private void ApplyChromeLanguage(string language)
    {
        bool isEn = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        TitleSubText.Text = isEn ? "Wi-Fi & network diagnostics" : "диагностика сети и Wi-Fi";
        MinBtn.ToolTip = isEn ? "Minimize" : "Свернуть";
        bool isMax = WindowState == WindowState.Maximized;
        MaxBtn.ToolTip = isMax ? (isEn ? "Restore" : "Восстановить") : (isEn ? "Maximize" : "Развернуть");
        CloseBtn.ToolTip = isEn ? "Close" : "Закрыть";
    }
}
