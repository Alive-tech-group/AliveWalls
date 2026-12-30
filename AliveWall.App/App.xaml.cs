using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Media;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using Wpf.Ui.Appearance;

namespace AliveWall.App;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Global\\AliveWall.Windows.SingleInstance";
    private const string PipeName = "AliveWall.Windows.IPC";

    private Mutex? _mutex;
    private CancellationTokenSource? _ipcCts;
    private CancellationTokenSource? _updateLoopCts;
    private AppServices? _services;
    private TrayService? _tray;
    private MainWindow? _mainWindow;
    private bool _isExiting;
    private string? _lastNotifiedUpdateVersion;
    private System.Drawing.Color? _lastAppliedUiAccent;
    private System.Drawing.Color? _lastLogoAccent;
    private ApplicationTheme? _lastAppliedUiTheme;

    public static ImageSource? CurrentLogoImage { get; private set; }
    public static event Action<ImageSource>? LogoUpdated;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            await SendArgsToRunningInstanceAsync(e.Args);
            Shutdown();
            return;
        }

        // Log any unhandled errors cleanly without losing desktop recovery
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogCrash(ex);
        };

        _services = new AppServices();
        ApplyTheme(_services.Settings.Current.Theme);
        AliveWall.App.Helpers.SmoothScrollHelper.EnableGlobally();
        var assetsRoot = AliveWall.Core.Services.AssetsDirectoryResolver.EnsureAssetsExtracted(
            typeof(App).Assembly,
            _services.Settings.AppDataDirectory,
            AliveWall.Core.Services.UpdateService.GetCurrentAppVersion().Raw);
        _services.Library.Initialize(Path.Combine(assetsRoot, "BuiltInWallpapers"));

        _mainWindow = new MainWindow(_services);
        _tray = new TrayService(
            _services,
            ShowMainWindow,
            () => _mainWindow.OpenQuickSwitcher(),
            () => _mainWindow.OpenCustomizeWindow(null),
            () => _ = ExitApplicationAsync());

        _services.GlobalHotkeys.HotkeyPressed += action =>
        {
            Dispatcher.InvokeAsync(async () =>
            {
                switch (action)
                {
                    case HotkeyAction.QuickSwitcher:
                        _mainWindow?.OpenQuickSwitcher();
                        break;
                    case HotkeyAction.FocusMode:
                        _services.Engine.ToggleFocusMode();
                        break;
                    case HotkeyAction.Pause:
                        _services.Engine.ToggleGlobalPause();
                        break;
                    case HotkeyAction.Mute:
                        _services.Engine.ToggleGlobalMute();
                        break;
                    case HotkeyAction.Shuffle:
                        await _services.Engine.ShuffleWallpaperAsync();
                        break;
                    case HotkeyAction.DesktopIcons:
                        _services.DesktopIcons.ToggleIcons();
                        break;
                }
            });
        };

        bool isVerifyRun = e.Args.Any(a => a.Equals("--verify-ui", StringComparison.OrdinalIgnoreCase));
        if (!isVerifyRun)
            _services.GlobalHotkeys.ApplyBindings(_services.Settings.Current);

        StartIpcServer();

        _services.Engine.AccentColorSynced += color =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                var theme = _services.Settings.Current.Theme switch
                {
                    AppThemeMode.Light => ApplicationTheme.Light,
                    AppThemeMode.Dark => ApplicationTheme.Dark,
                    _ => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light ? ApplicationTheme.Light : ApplicationTheme.Dark
                };

                // Update Windows/app UI accent only if SyncWindowsAccentColor is enabled
                if (_services.Settings.Current.SyncWindowsAccentColor)
                {
                    try
                    {
                        bool accentChanged = _lastAppliedUiTheme != theme ||
                            _lastAppliedUiAccent is not { } prev ||
                            Math.Abs(prev.R - color.R) + Math.Abs(prev.G - color.G) + Math.Abs(prev.B - color.B) >= 10;

                        if (accentChanged)
                        {
                            _lastAppliedUiTheme = theme;
                            _lastAppliedUiAccent = color;
                            var wpfColor = System.Windows.Media.Color.FromRgb(color.R, color.G, color.B);
                            ApplyAccentBrushPalette(wpfColor, theme);
                        }
                    }
                    catch { }
                }

                // Always re-render AliveWall's vector logo to match the active wallpaper accent
                try
                {
                    bool logoChanged = _lastLogoAccent is not { } prevLogo ||
                        Math.Abs(prevLogo.R - color.R) + Math.Abs(prevLogo.G - color.G) + Math.Abs(prevLogo.B - color.B) >= 8;

                    if (logoChanged)
                    {
                        _lastLogoAccent = color;
                        var logo = AppIconRenderer.RenderWpfImage(color, 128);
                        var (trayIcon, hIcon) = AppIconRenderer.RenderTrayIcon(color, 32);
                        CurrentLogoImage = logo;
                        _mainWindow?.ApplyLogo(logo);
                        _tray?.UpdateIcon(trayIcon, hIcon);
                        LogoUpdated?.Invoke(logo);

                        if (!isVerifyRun)
                        {
                            var icoBytes = AppIconRenderer.RenderMultiSizeIcoBytes(color);
                            _services.ShortcutIcons.ScheduleShortcutIconUpdate(icoBytes, color);
                        }
                    }
                }
                catch { }
            });
        };

        _services.PreviewCapture.PreviewReady += item =>
        {
            var active = _services.Engine.GetPrimaryActiveWallpaper();
            if (active is not null && string.Equals(active.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                _services.Engine.SyncSystemAppearanceNow();
        };

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
            ShowMainWindow();

        await _services.Engine.InitializeAsync();
        await HandleCliArgsAsync(e.Args);

        if (!_isExiting && !e.Args.Any(a => a.Equals("--verify-ui", StringComparison.OrdinalIgnoreCase)))
        {
            _services.PreviewCapture.EnqueueMissingPreviews(_services.Library.Items);
            _services.Updates.CheckCompleted += OnPeriodicUpdateCheckCompleted;
            StartPeriodicUpdateCheckLoop();
        }
    }

    private void OnPeriodicUpdateCheckCompleted(AliveWall.Core.Services.UpdateCheckResult result)
    {
        if (result.IntegrityStatus == AliveWall.Core.Services.BuildIntegrityStatus.Mismatch)
        {
            _tray?.ShowNotification(
                "AliveWall Security Warning",
                "This executable's SHA-256 does not match GitHub releases.txt.");
        }
        else if (result.IsUpdateAvailable && result.LatestRelease is not null)
        {
            if (!string.Equals(_lastNotifiedUpdateVersion, result.LatestRelease.RawVersion, StringComparison.OrdinalIgnoreCase))
            {
                _lastNotifiedUpdateVersion = result.LatestRelease.RawVersion;
                _tray?.ShowNotification(
                    $"AliveWall v{result.LatestRelease.RawVersion} Available",
                    "Open Settings → Backup & About to verify SHA-256 and install.");
            }
        }
    }

    private void StartPeriodicUpdateCheckLoop()
    {
        _updateLoopCts?.Cancel();
        _updateLoopCts = new CancellationTokenSource();
        var ct = _updateLoopCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                // Initial check shortly after startup
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
                if (_services is not null)
                    await _services.Updates.CheckForUpdatesAndVerifyAsync(ct: ct);

                // Automatic periodic check every 4 hours while AliveWall runs
                using var timer = new PeriodicTimer(TimeSpan.FromHours(4));
                while (await timer.WaitForNextTickAsync(ct))
                {
                    if (_services is not null)
                        await _services.Updates.CheckForUpdatesAndVerifyAsync(ct: ct);
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }, ct);
    }

    public static void ApplyTheme(AppThemeMode mode)
    {
        var wpfTheme = mode switch
        {
            AppThemeMode.Light => ApplicationTheme.Light,
            AppThemeMode.Dark => ApplicationTheme.Dark,
            _ => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark
        };
        ApplicationThemeManager.Apply(wpfTheme);
        try
        {
            ApplicationAccentColorManager.ApplySystemAccent();
            ApplyAccentBrushPalette(ApplicationAccentColorManager.SystemAccent, wpfTheme);
        }
        catch { }
    }

    public static void ApplyAccentBrushPalette(System.Windows.Media.Color accent, ApplicationTheme theme)
    {
        try { ApplicationAccentColorManager.Apply(accent, theme); } catch { }

        var baseColor = accent;
        var hoverColor = theme == ApplicationTheme.Light
            ? BlendColor(accent, Colors.Black, 0.10)
            : BlendColor(accent, Colors.White, 0.14);
        var pressedColor = BlendColor(accent, Colors.Black, 0.16);
        var highlightColor = BlendColor(accent, Colors.White, 0.22);

        static SolidColorBrush MakeBrush(System.Windows.Media.Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        var baseBrush = MakeBrush(baseColor);
        var hoverBrush = MakeBrush(hoverColor);
        var pressedBrush = MakeBrush(pressedColor);
        var highlightBrush = MakeBrush(highlightColor);

        var res = Current.Resources;
        res["SystemAccentColor"] = baseColor;
        res["SystemAccentColorPrimary"] = baseColor;
        res["SystemAccentColorSecondary"] = highlightColor;
        res["SystemAccentColorTertiary"] = pressedColor;

        res["SystemAccentBrush"] = baseBrush;
        res["SystemAccentColorBrush"] = baseBrush;
        res["SystemAccentColorPrimaryBrush"] = baseBrush;
        res["SystemAccentColorSecondaryBrush"] = highlightBrush;
        res["SystemAccentColorTertiaryBrush"] = pressedBrush;

        res["AccentFillColorDefaultBrush"] = baseBrush;
        res["AccentFillColorPrimaryBrush"] = baseBrush;
        res["AccentFillColorSecondaryBrush"] = hoverBrush;
        res["AccentFillColorTertiaryBrush"] = pressedBrush;

        res["AccentButtonBackground"] = baseBrush;
        res["AccentButtonBackgroundPointerOver"] = hoverBrush;
        res["AccentButtonBackgroundPressed"] = pressedBrush;

        res["AccentTextFillColorPrimaryBrush"] = highlightBrush;
        res["AccentTextFillColorSecondaryBrush"] = baseBrush;
        res["AccentTextFillColorTertiaryBrush"] = pressedBrush;
    }

    private static System.Windows.Media.Color BlendColor(System.Windows.Media.Color a, System.Windows.Media.Color b, double t)
    {
        return System.Windows.Media.Color.FromRgb(
            (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        if (!_mainWindow.IsVisible) _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public async Task ExitApplicationAsync()
    {
        if (_isExiting) return;
        _isExiting = true;

        _ipcCts?.Cancel();
        _updateLoopCts?.Cancel();
        _mainWindow?.CloseQuickSwitcher();
        _mainWindow?.CloseCustomizeWindow();
        _tray?.Dispose();

        if (_services is not null)
        {
            _services.GlobalHotkeys.Dispose();
            _services.PreviewCapture.Dispose();
            await _services.Engine.DisposeAsync();
        }

        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        Shutdown();
    }

    private async Task HandleCliArgsAsync(string[] args)
    {
        if (_services is null || args.Length == 0) return;

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--verify-ui", StringComparison.OrdinalIgnoreCase) && _mainWindow is not null)
            {
                await Task.Delay(500);
                var report = await _mainWindow.RunUiVerificationAsync();
                var reportPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AliveWall", "verify-ui.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
                File.WriteAllText(reportPath, report);
                await ExitApplicationAsync();
                return;
            }
            if (arg.Equals("--pause", StringComparison.OrdinalIgnoreCase))
                _services.Engine.ToggleGlobalPause();
            else if (arg.Equals("--screensaver", StringComparison.OrdinalIgnoreCase))
                await _services.Engine.StartScreensaverAsync();
            else if (arg.Equals("--exit", StringComparison.OrdinalIgnoreCase))
                await ExitApplicationAsync();
            else if (arg.Equals("--set", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var path = args[++i];
                if (File.Exists(path))
                {
                    var item = await _services.Importer.ImportFileAsync(path);
                    await _services.Engine.ApplyWallpaperAsync(item, null);
                }
            }
            else if (arg.Equals("--show", StringComparison.OrdinalIgnoreCase))
                ShowMainWindow();
        }
    }

    private void StartIpcServer()
    {
        _ipcCts = new CancellationTokenSource();
        var ct = _ipcCts.Token;

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var payload = await reader.ReadToEndAsync(ct);
                    var args = string.IsNullOrWhiteSpace(payload)
                        ? ["--show"]
                        : payload.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    await Dispatcher.InvokeAsync(async () =>
                    {
                        if (!args.Any(a => a.Equals("--exit", StringComparison.OrdinalIgnoreCase) || a.Equals("--pause", StringComparison.OrdinalIgnoreCase)))
                            ShowMainWindow();
                        await HandleCliArgsAsync(args);
                    });
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(200, ct); }
            }
        }, ct);
    }

    private static async Task SendArgsToRunningInstanceAsync(string[] args)
    {
        try
        {
            await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            await client.ConnectAsync(1200);
            var payload = args.Length > 0 ? string.Join("\n", args) : "--show";
            var bytes = Encoding.UTF8.GetBytes(payload);
            await client.WriteAsync(bytes);
            await client.FlushAsync();
        }
        catch { }
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AliveWall");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:O}] {ex}\n\n");
        }
        catch { }
    }
}
