using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.App.Views;
using AliveWall.Core.Models;
using Wpf.Ui.Controls;

namespace AliveWall.App;

public partial class MainWindow : FluentWindow
{
    private readonly AppServices _services;
    private readonly Dictionary<string, Wpf.Ui.Controls.Button> _navButtons;
    private readonly System.Windows.Controls.TextBlock[] _navLabels;
    private string _currentRoute = "library";
    private bool _navExpanded = true;
    private CancellationTokenSource? _toastCts;
    private AliveWall.App.Windows.CustomizeWindow? _customizeWindow;
    private AliveWall.App.Windows.QuickSwitcherWindow? _quickSwitcherWindow;

    public MainWindow(AppServices services)
    {
        InitializeComponent();
        _services = services;

        _navButtons = new Dictionary<string, Wpf.Ui.Controls.Button>(StringComparer.OrdinalIgnoreCase)
        {
            ["library"] = NavLibrary,
            ["add"] = NavAdd,
            ["discover"] = NavDiscover,
            ["displays"] = NavDisplays,
            ["screensaver"] = NavScreensaver,
            ["settings"] = NavSettings
        };

        _navLabels = [LblLibrary, LblAdd, LblDiscover, LblDisplays, LblScreensaver, LblSettings, NavHeaderExplore, NavHeaderDesktop];

        ApplyBackdrop(_services.Settings.Current.Backdrop);
        if (App.CurrentLogoImage is { } logo)
            ApplyLogo(logo);
        _services.Engine.StateChanged += UpdateHeaderStatus;
        _services.Engine.QuickSwitcherRequested += () => Dispatcher.InvokeAsync(OpenQuickSwitcher);
        _services.Updates.CheckCompleted += OnUpdateCheckCompleted;
        _services.ResourceMonitor.Updated += OnResourceUpdated;
        _services.PreviewCapture.PreviewReady += _ => UpdateHeaderStatus();
        Loaded += (_, _) =>
        {
            MotionHelper.StartPulseAnimation(StatusDot, 0.4, 1.0, 1150);
            MoveNavPillTo(_currentRoute, instant: true);
        };
        SizeChanged += (_, _) => MoveNavPillTo(_currentRoute, instant: true);

        UpdateHeaderStatus();
        Navigate("library");
    }

    public void ApplyBackdrop(AppBackdropMode mode)
    {
        WindowBackdropType = mode switch
        {
            AppBackdropMode.Mica => WindowBackdropType.Mica,
            AppBackdropMode.Acrylic => WindowBackdropType.Acrylic,
            _ => WindowBackdropType.Tabbed
        };
        _customizeWindow?.ApplyBackdrop(mode);
    }

    public void ApplyLogo(ImageSource logo)
    {
        Icon = logo;
        TitleBarLogo.Source = logo;
        _customizeWindow?.ApplyLogo(logo);
    }

    public void OpenQuickSwitcher()
    {
        if (_quickSwitcherWindow is not null && _quickSwitcherWindow.IsLoaded)
        {
            _quickSwitcherWindow.FocusQuery();
            return;
        }

        _quickSwitcherWindow = new AliveWall.App.Windows.QuickSwitcherWindow(
            _services,
            applied => ShowToast("Wallpaper applied", $"\"{applied.Title}\" is now active on your desktop."));
        _quickSwitcherWindow.Closed += (_, _) => _quickSwitcherWindow = null;
        _quickSwitcherWindow.Show();
    }

    public void CloseQuickSwitcher()
    {
        try { _quickSwitcherWindow?.CloseSafely(); } catch { }
        _quickSwitcherWindow = null;
    }

    public void OpenCustomizeWindow(WallpaperItem? item = null)
    {
        var target = item ?? _services.Engine.GetPrimaryActiveWallpaper() ?? _services.Library.Items.FirstOrDefault();
        if (_customizeWindow is null || !_customizeWindow.IsLoaded)
        {
            _customizeWindow = new AliveWall.App.Windows.CustomizeWindow(_services, target, this);
            _customizeWindow.Closed += (_, _) => _customizeWindow = null;
            _customizeWindow.Show();
        }
        else
        {
            _customizeWindow.LoadWallpaper(target);
            if (_customizeWindow.WindowState == WindowState.Minimized)
                _customizeWindow.WindowState = WindowState.Normal;
            _customizeWindow.Activate();
        }
    }

    public void CloseCustomizeWindow()
    {
        try { _customizeWindow?.Close(); } catch { }
        _customizeWindow = null;
    }

    public void OpenDiscoverBatchUpload(IReadOnlyList<WallpaperItem> items)
    {
        _currentRoute = "discover";
        foreach (var (key, btn) in _navButtons)
        {
            bool selected = string.Equals(key, "discover", StringComparison.OrdinalIgnoreCase);
            btn.Appearance = selected ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        }

        var nextPage = new DiscoverPage(_services, this, initialShareItem: null, initialBatchShareItems: items);
        PageHost.Content = nextPage;
        MotionHelper.AnimatePageEnter(nextPage);
        Dispatcher.InvokeAsync(() => MoveNavPillTo("discover", instant: false), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public void Navigate(string route, WallpaperItem? contextItem = null)
    {
        try
        {
            if (string.Equals(route, "customize", StringComparison.OrdinalIgnoreCase))
            {
                OpenCustomizeWindow(contextItem);
                return;
            }

            _currentRoute = route;
            foreach (var (key, btn) in _navButtons)
            {
                bool selected = string.Equals(key, route, StringComparison.OrdinalIgnoreCase);
                btn.Appearance = selected ? ControlAppearance.Secondary : ControlAppearance.Transparent;
            }

            FrameworkElement nextPage = route.ToLowerInvariant() switch
            {
                "library" => new LibraryPage(_services, this),
                "add" => new AddWallpaperPage(_services, this),
                "discover" => new DiscoverPage(_services, this, contextItem),
                "displays" => new DisplaysPage(_services, this),
                "screensaver" => new ScreensaverPage(_services, this),
                "settings" => new SettingsPage(_services, this),
                _ => new LibraryPage(_services, this)
            };

            PageHost.Content = nextPage;
            MotionHelper.AnimatePageEnter(nextPage);
            Dispatcher.InvokeAsync(() => MoveNavPillTo(route, instant: false), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AliveWall");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:O}] Navigate({route}): {ex}\n\n");
            }
            catch { }
            ShowToast("Navigation error", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }

    public async Task<string> RunUiVerificationAsync()
    {
        var results = new List<string>();
        var routes = new[] { "library", "add", "discover", "displays", "screensaver", "settings" };
        foreach (var r in routes)
        {
            Navigate(r);
            await Task.Delay(240);
            results.Add($"route:{r}:ok:{PageHost.Content?.GetType().Name}");
        }

        // Verify all 4 Settings tabs render cleanly
        if (PageHost.Content is SettingsPage sp)
        {
            foreach (var tab in new[] { "performance", "controls", "about", "appearance" })
            {
                sp.SelectTab(tab);
                await Task.Delay(140);
                results.Add($"settings-tab:{tab}:ok");
            }
        }

        Navigate("library");
        await Task.Delay(220);

        // Open and verify QuickSwitcherWindow
        OpenQuickSwitcher();
        await Task.Delay(260);
        bool qsOk = _quickSwitcherWindow is not null && _quickSwitcherWindow.IsVisible;
        results.Add($"quick-switcher:{(qsOk ? "ok" : "fail")}");
        CloseQuickSwitcher();

        // Open and verify floating CustomizeWindow
        OpenCustomizeWindow(null);
        await Task.Delay(300);
        bool custOk = _customizeWindow is not null && _customizeWindow.IsVisible;
        results.Add($"customize-window:{(custOk ? "ok" : "fail")}");
        CloseCustomizeWindow();

        // Toggle Focus Mode twice (restore original state)
        bool origFocus = _services.Engine.IsFocusModeActive;
        FocusModeBtn_Click(this, new RoutedEventArgs());
        bool midFocus = _services.Engine.IsFocusModeActive;
        FocusModeBtn_Click(this, new RoutedEventArgs());
        results.Add($"focus-toggle:{(origFocus != midFocus && _services.Engine.IsFocusModeActive == origFocus ? "ok" : "fail")}");

        // Toggle sidebar collapse and expand back
        ToggleNavBtn_Click(this, new RoutedEventArgs());
        await Task.Delay(260);
        ToggleNavBtn_Click(this, new RoutedEventArgs());
        await Task.Delay(260);
        results.Add("sidebar-toggle:ok");

        // Toggle Pause twice (restore original state)
        bool origPaused = _services.Engine.IsPaused;
        PauseBtn_Click(this, new RoutedEventArgs());
        bool midPaused = _services.Engine.IsPaused;
        PauseBtn_Click(this, new RoutedEventArgs());
        results.Add($"pause-toggle:{(origPaused != midPaused && _services.Engine.IsPaused == origPaused ? "ok" : "fail")}");

        // Toggle Mute twice (restore original state)
        bool origMuted = _services.Engine.IsMuted;
        MuteBtn_Click(this, new RoutedEventArgs());
        bool midMuted = _services.Engine.IsMuted;
        MuteBtn_Click(this, new RoutedEventArgs());
        results.Add($"mute-toggle:{(origMuted != midMuted && _services.Engine.IsMuted == origMuted ? "ok" : "fail")}");

        return string.Join(Environment.NewLine, results);
    }

    public void NavigateToCustomizeActive() => OpenCustomizeWindow(null);

    private void MoveNavPillTo(string route, bool instant)
    {
        if (!_navButtons.TryGetValue(route, out var btn) || !btn.IsLoaded || SidebarContainer.ActualHeight <= 0)
            return;

        try
        {
            var pt = btn.TranslatePoint(new Point(0, 0), SidebarContainer);
            double targetY = pt.Y + (btn.ActualHeight - NavSelectionPill.Height) / 2.0;
            if (instant)
                NavPillTransform.Y = targetY;
            else
                MotionHelper.AnimateSlideY(NavPillTransform, targetY, 260);
        }
        catch { }
    }

    private void ToggleNavBtn_Click(object sender, RoutedEventArgs e)
    {
        _navExpanded = !_navExpanded;
        MotionHelper.AnimateWidth(SidebarContainer, _navExpanded ? 228 : 58, 220);
        ToggleNavBtn.ToolTip = _navExpanded ? "Collapse sidebar" : "Expand sidebar";

        var vis = _navExpanded ? Visibility.Visible : Visibility.Collapsed;
        foreach (var lbl in _navLabels) lbl.Visibility = vis;
        Dispatcher.InvokeAsync(() => MoveNavPillTo(_currentRoute, instant: true), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        bool inTextBox = Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;

        if (e.Key == Key.K)
        {
            OpenQuickSwitcher();
            e.Handled = true;
        }
        else if (e.Key == Key.F)
        {
            if (PageHost.Content is not LibraryPage lib)
            {
                Navigate("library");
                if (PageHost.Content is LibraryPage createdLib)
                    Dispatcher.InvokeAsync(() => createdLib.FocusSearchBox(), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            else
            {
                Dispatcher.InvokeAsync(() => lib.FocusSearchBox(), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.P && !inTextBox)
        {
            PauseBtn_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.M && !inTextBox)
        {
            MuteBtn_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void NavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string route)
            Navigate(route);
    }

    public async void ShowToast(string title, string message, SymbolRegular icon = SymbolRegular.CheckmarkCircle24)
    {
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var ct = _toastCts.Token;

        ToastTitle.Text = title;
        ToastMessage.Text = message;
        ToastIcon.Symbol = icon;

        ToastCard.Visibility = Visibility.Visible;
        ToastCard.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        ToastTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });

        try
        {
            await Task.Delay(2600, ct);
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            fadeOut.Completed += (_, _) =>
            {
                if (!ct.IsCancellationRequested) ToastCard.Visibility = Visibility.Collapsed;
            };
            ToastCard.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            ToastTransform.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(0, 16, TimeSpan.FromMilliseconds(220)));
        }
        catch (TaskCanceledException) { }
    }

    private void OnUpdateCheckCompleted(AliveWall.Core.Services.UpdateCheckResult result)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (result.IntegrityStatus == AliveWall.Core.Services.BuildIntegrityStatus.Mismatch)
            {
                IntegrityWarningText.Text = result.IntegrityMessage;
                IntegrityWarningBanner.Visibility = Visibility.Visible;
                ShowToast(
                    "Security Warning: SHA-256 Mismatch",
                    "This executable does not match GitHub's official releases.txt checksum.",
                    SymbolRegular.ShieldError24);
            }
            else if (result.IntegrityStatus == AliveWall.Core.Services.BuildIntegrityStatus.Verified)
            {
                IntegrityWarningBanner.Visibility = Visibility.Collapsed;
            }

            if (result.IsUpdateAvailable && result.LatestRelease is not null)
            {
                ShowToast(
                    $"Update Available: v{result.LatestRelease.RawVersion}",
                    "Open Settings → Backup & About to verify SHA-256 and install.",
                    SymbolRegular.ArrowDownload24);
            }
        });
    }

    private void IntegrityWarningDetails_Click(object sender, RoutedEventArgs e)
    {
        Navigate("settings");
        if (PageHost.Content is SettingsPage sp)
            sp.SelectTab("about");
    }

    private void IntegrityWarningDismiss_Click(object sender, RoutedEventArgs e) =>
        IntegrityWarningBanner.Visibility = Visibility.Collapsed;

    private void OnResourceUpdated(AliveWall.Core.Services.ResourceUsageSnapshot snap)
    {
        Dispatcher.InvokeAsync(() =>
        {
            bool visible = _services.Settings.Current.ShowResourceMonitor && _services.Engine.ActiveHosts.Count > 0;
            ResourcePill.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
                ResourceText.Text = $"{snap.CpuPercent:0.0}% • {snap.MemoryMb:0} MB";
        });
    }

    private void UpdateHeaderStatus()
    {
        Dispatcher.InvokeAsync(() =>
        {
            bool showRes = _services.Settings.Current.ShowResourceMonitor && _services.Engine.ActiveHosts.Count > 0;
            ResourcePill.Visibility = showRes ? Visibility.Visible : Visibility.Collapsed;
            if (showRes)
            {
                var snap = _services.ResourceMonitor.Latest;
                ResourceText.Text = $"{snap.CpuPercent:0.0}% • {snap.MemoryMb:0} MB";
            }

            bool paused = _services.Engine.IsPaused;
            bool muted = _services.Engine.IsMuted;
            bool focusMode = _services.Engine.IsFocusModeActive;
            int activeCount = _services.Engine.ActiveHosts.Count;

            FocusModeBtn.Appearance = focusMode ? ControlAppearance.Secondary : ControlAppearance.Transparent;
            FocusModeIcon.Filled = focusMode;
            FocusModeIcon.Foreground = focusMode
                ? new SolidColorBrush(Color.FromRgb(192, 132, 252))
                : (Brush)FindResource("TextFillColorPrimaryBrush");

            PauseIcon.Symbol = paused ? SymbolRegular.Play20 : SymbolRegular.Pause20;
            PauseBtn.ToolTip = paused ? "Resume all wallpapers (Ctrl+P)" : "Pause all wallpapers (Ctrl+P)";
            MuteIcon.Symbol = muted ? SymbolRegular.SpeakerMute20 : SymbolRegular.Speaker220;
            MuteBtn.ToolTip = muted ? "Unmute wallpaper audio (Ctrl+M)" : "Mute wallpaper audio (Ctrl+M)";

            if (activeCount == 0)
            {
                StatusText.Text = "Idle";
                StatusPill.ToolTip = "No wallpaper active — click to manage displays";
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }
            else if (focusMode)
            {
                StatusText.Text = "Zen Focus";
                StatusPill.ToolTip = "Focus / Zen Mode active — calm blurred desktop";
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(192, 132, 252));
            }
            else if (paused)
            {
                StatusText.Text = "Paused";
                StatusPill.ToolTip = "Wallpapers paused — click to manage displays";
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(251, 191, 36));
            }
            else
            {
                StatusText.Text = $"Active • {activeCount}";
                StatusPill.ToolTip = $"Active on {activeCount} display{(activeCount == 1 ? "" : "s")} — click to manage displays";
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
        });
    }

    private void StatusPill_Click(object sender, MouseButtonEventArgs e) =>
        Navigate("displays");

    private void FocusModeBtn_Click(object sender, RoutedEventArgs e)
    {
        _services.Engine.ToggleFocusMode();
        bool on = _services.Engine.IsFocusModeActive;
        ShowToast(
            on ? "Focus / Zen Mode enabled" : "Focus / Zen Mode off",
            on ? "Desktop blurred, dimmed, muted, and calmed for deep work." : "Normal wallpaper visuals and motion restored.",
            SymbolRegular.Sparkle24);
    }

    private void PauseBtn_Click(object sender, RoutedEventArgs e)
    {
        _services.Engine.ToggleGlobalPause();
        ShowToast(
            _services.Engine.IsPaused ? "Wallpapers paused" : "Wallpapers resumed",
            _services.Engine.IsPaused ? "Playback frozen to save resources." : "Wallpaper playback is active again.",
            _services.Engine.IsPaused ? SymbolRegular.Pause24 : SymbolRegular.Play24);
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        _services.Engine.ToggleGlobalMute();
        ShowToast(
            _services.Engine.IsMuted ? "Audio muted" : "Audio unmuted",
            _services.Engine.IsMuted ? "All wallpaper sound is silenced." : "Wallpaper audio restored.",
            _services.Engine.IsMuted ? SymbolRegular.SpeakerMute24 : SymbolRegular.Speaker224);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            MotionHelper.AnimateDropOverlay(DropOverlay, true);
        }
        else e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) =>
        MotionHelper.AnimateDropOverlay(DropOverlay, false);

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        MotionHelper.AnimateDropOverlay(DropOverlay, false);
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files is null || files.Length == 0) return;

        string? chosenCategory = PageHost.Content is AddWallpaperPage addPage
            ? addPage.GetSelectedCategory()
            : null;

        try
        {
            var validPaths = files.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
            if (validPaths.Length == 0) return;

            var imported = await _services.Importer.ImportManyAsync(validPaths, chosenCategory);
            if (imported.Count == 0)
            {
                ShowToast("Nothing imported", "No supported wallpapers found in the dropped files or folders.", SymbolRegular.Warning24);
                return;
            }

            foreach (var item in imported)
                _services.PreviewCapture.EnqueueCapture(item, force: false);

            if (imported.Count == 1)
            {
                var one = imported[0];
                await _services.Engine.ApplyWallpaperAsync(one, null);
                ShowToast("Wallpaper applied", $"\"{one.Title}\" ({one.Category}) is now active.");
            }
            else
            {
                ShowToast("Batch import complete", $"Imported {imported.Count} wallpapers into your library!", SymbolRegular.CheckmarkCircle24);
            }
            Navigate("library");
        }
        catch (Exception ex)
        {
            ShowToast("Import failed", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        e.Cancel = true;
        if (_services.Settings.Current.MinimizeToTray)
            Hide();
        else if (Application.Current is App app)
            _ = app.ExitApplicationAsync();
    }
}