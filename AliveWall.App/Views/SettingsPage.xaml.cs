using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AliveWall.App.Helpers;
using AliveWall.App.Services;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace AliveWall.App.Views;

public partial class SettingsPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainWindow _mainWindow;
    private bool _loading = true;
    private Wpf.Ui.Controls.Button? _recordingHotkeyBtn;
    private string? _recordingTargetKey;

    public SettingsPage(AppServices services, MainWindow mainWindow)
    {
        InitializeComponent();
        _services = services;
        _mainWindow = mainWindow;
        LoadValues();
        if (App.CurrentLogoImage is { } logo)
            AboutLogoImg.Source = logo;
        App.LogoUpdated += OnLogoUpdated;
        _services.DesktopIcons.VisibilityChanged += OnIconsVisibilityChanged;
        _services.Updates.CheckCompleted += OnUpdateCheckCompleted;
        InitializeUpdateSection();
        Unloaded += (_, _) =>
        {
            CancelHotkeyRecording();
            App.LogoUpdated -= OnLogoUpdated;
            _services.DesktopIcons.VisibilityChanged -= OnIconsVisibilityChanged;
            _services.Updates.CheckCompleted -= OnUpdateCheckCompleted;
        };
        _loading = false;
    }

    private void InitializeUpdateSection()
    {
        var curVer = UpdateService.GetCurrentAppVersion().Raw;
        AboutVersionBadgeText.Text = $"v{curVer}";
        UpdateHeadlineText.Text = $"AliveWall v{curVer}";

        if (_services.Updates.LastCheckResult is { } last)
        {
            RenderUpdateStatus(last);
        }
        else
        {
            _ = Task.Run(() =>
            {
                var exe = Environment.ProcessPath;
                if (exe is { Length: > 0 } && System.IO.File.Exists(exe))
                {
                    var sha = UpdateService.ComputeFileSha256(exe);
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (_services.Updates.LastCheckResult is null)
                            LocalShaText.Text = sha;
                    });
                }
            });
        }
    }

    private void OnUpdateCheckCompleted(UpdateCheckResult result) =>
        Dispatcher.InvokeAsync(() => RenderUpdateStatus(result));

    private void RenderUpdateStatus(UpdateCheckResult result)
    {
        LocalShaText.Text = string.IsNullOrWhiteSpace(result.LocalSha256) ? "Unavailable" : result.LocalSha256;
        UpdateHeadlineText.Text = $"AliveWall v{result.CurrentVersion.Raw}";
        UpdateDetailText.Text = result.IntegrityMessage;

        switch (result.IntegrityStatus)
        {
            case BuildIntegrityStatus.Verified:
                IntegrityIcon.Symbol = SymbolRegular.ShieldCheckmark24;
                IntegrityIcon.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                IntegrityPill.Background = new SolidColorBrush(Color.FromArgb(42, 16, 185, 129));
                IntegrityPillText.Text = "VERIFIED SHA-256";
                IntegrityPillText.Foreground = new SolidColorBrush(Color.FromRgb(110, 231, 183));
                break;

            case BuildIntegrityStatus.Mismatch:
                IntegrityIcon.Symbol = SymbolRegular.ShieldError24;
                IntegrityIcon.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                IntegrityPill.Background = new SolidColorBrush(Color.FromArgb(65, 220, 38, 38));
                IntegrityPillText.Text = "SHA-256 MISMATCH";
                IntegrityPillText.Foreground = new SolidColorBrush(Color.FromRgb(254, 202, 202));
                break;

            case BuildIntegrityStatus.Unpublished:
                IntegrityIcon.Symbol = SymbolRegular.Shield24;
                IntegrityIcon.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                IntegrityPill.Background = new SolidColorBrush(Color.FromArgb(45, 245, 158, 11));
                IntegrityPillText.Text = "PENDING RELEASES.TXT";
                IntegrityPillText.Foreground = new SolidColorBrush(Color.FromRgb(253, 230, 138));
                break;

            default:
                IntegrityIcon.Symbol = SymbolRegular.Shield24;
                IntegrityIcon.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
                IntegrityPill.Background = (Brush)FindResource("ControlFillColorSecondaryBrush");
                IntegrityPillText.Text = "OFFLINE";
                IntegrityPillText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
                break;
        }

        if (result.IsUpdateAvailable && result.LatestRelease is not null)
        {
            UpdateActionPanel.Visibility = Visibility.Visible;
            bool isSmartDelta = UpdateService.IsDeltaPackageFileName(result.LatestRelease.FileName);
            NewVersionTitleText.Text = isSmartDelta
                ? $"Smart Update Available: AliveWall v{result.LatestRelease.RawVersion}"
                : $"Update Available: AliveWall v{result.LatestRelease.RawVersion}";
            string notes = string.IsNullOrWhiteSpace(result.LatestRelease.Notes)
                ? $"Expected SHA-256: {result.LatestRelease.Sha256[..16]}..."
                : $"{result.LatestRelease.Notes} • SHA-256: {result.LatestRelease.Sha256[..16]}...";
            NewVersionNotesText.Text = notes;
            InstallUpdateBtnText.Text = isSmartDelta
                ? $"Smart Update (Changed Files Only) • v{result.LatestRelease.RawVersion}"
                : $"Download, Verify SHA-256 & Install v{result.LatestRelease.RawVersion}";
        }
        else
        {
            UpdateActionPanel.Visibility = Visibility.Collapsed;
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesBtn.IsEnabled = false;
        IntegrityPillText.Text = "CHECKING...";
        try
        {
            var result = await _services.Updates.CheckForUpdatesAndVerifyAsync();
            RenderUpdateStatus(result);

            if (result.IntegrityStatus == BuildIntegrityStatus.Mismatch)
            {
                _mainWindow.ShowToast("Security Warning", "Local executable SHA-256 does not match GitHub releases.txt!", SymbolRegular.ShieldError24);
            }
            else if (result.IsUpdateAvailable && result.LatestRelease is not null)
            {
                _mainWindow.ShowToast("Update found", $"AliveWall v{result.LatestRelease.RawVersion} is available on GitHub.", SymbolRegular.ArrowDownload24);
            }
            else if (result.IntegrityStatus == BuildIntegrityStatus.Verified)
            {
                _mainWindow.ShowToast("Up to date & verified", $"AliveWall v{result.CurrentVersion.Raw} matches GitHub SHA-256.", SymbolRegular.ShieldCheckmark24);
            }
            else
            {
                _mainWindow.ShowToast("Update check finished", result.IntegrityMessage, SymbolRegular.Info24);
            }
        }
        finally
        {
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        InstallUpdateBtn.IsEnabled = false;
        CheckUpdatesBtn.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressText.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 0;
        UpdateProgressText.Text = "Refreshing release info from GitHub...";

        try
        {
            // Always fetch fresh releases.txt right before downloading so hashes are never stale
            var check = await _services.Updates.CheckForUpdatesAndVerifyAsync();
            RenderUpdateStatus(check);
            if (!check.IsUpdateAvailable || check.LatestRelease is null)
            {
                UpdateProgressText.Text = "You are already on the latest version.";
                return;
            }
            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                UpdateProgressBar.Value = p.Percent;
                UpdateProgressText.Text = p.Status;
            });

            var dl = await _services.Updates.DownloadVerifyAndStageUpdateAsync(check, progress);
            if (!dl.Success || string.IsNullOrEmpty(dl.StagedFilePath))
            {
                UpdateProgressText.Text = dl.Message;
                if (dl.VerificationFailed)
                {
                    System.Windows.MessageBox.Show(
                        dl.Message,
                        "AliveWall Security Warning — SHA-256 Mismatch",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                    _mainWindow.ShowToast("Installation blocked", "Downloaded file failed strict SHA-256 verification.", SymbolRegular.ShieldError24);
                }
                else
                {
                    _mainWindow.ShowToast("Update failed", dl.Message, SymbolRegular.ErrorCircle24);
                }
                return;
            }

            UpdateProgressText.Text = "SHA-256 verified! Applying update and restarting AliveWall...";
            if (UpdateService.LaunchSelfReplaceUpdater(dl.StagedFilePath, check.LatestRelease.RawVersion) && Application.Current is App app)
            {
                await app.ExitApplicationAsync();
            }
        }
        finally
        {
            InstallUpdateBtn.IsEnabled = true;
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private void CopySha256_Click(object sender, RoutedEventArgs e)
    {
        var sha = LocalShaText.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(sha) && sha.Length == 64)
        {
            try
            {
                Clipboard.SetText(sha);
                _mainWindow.ShowToast("Copied SHA-256", "Executable SHA-256 copied to clipboard.", SymbolRegular.Copy20);
            }
            catch { }
        }
    }

    private void OpenTelegram_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(UpdateService.DeveloperTelegramUrl) { UseShellExecute = true });
    }

    private void OpenReleases_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(UpdateService.StableReleasePageUrl) { UseShellExecute = true });
    }

    private void OnLogoUpdated(ImageSource logo) =>
        Dispatcher.InvokeAsync(() => AboutLogoImg.Source = logo);

    private void OnIconsVisibilityChanged(bool hidden) =>
        Dispatcher.InvokeAsync(() =>
        {
            _loading = true;
            HideIconsNowToggle.IsChecked = hidden;
            _loading = false;
        });

    public void SelectTab(string tabKey)
    {
        CancelHotkeyRecording();
        string key = tabKey.ToLowerInvariant();

        var tabs = new (string Key, Wpf.Ui.Controls.Button Btn, StackPanel Panel)[]
        {
            ("appearance", TabAppearanceBtn, PanelAppearance),
            ("performance", TabPerformanceBtn, PanelPerformance),
            ("controls", TabControlsBtn, PanelControls),
            ("about", TabAboutBtn, PanelAbout)
        };

        foreach (var t in tabs)
        {
            bool active = t.Key == key;
            t.Btn.Appearance = active ? ControlAppearance.Secondary : ControlAppearance.Transparent;
            t.Panel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (active)
                MotionHelper.AnimatePageEnter(t.Panel);
        }
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string key)
            SelectTab(key);
    }

    private void LoadValues()
    {
        var s = _services.Settings.Current;
        StartupToggle.IsChecked = StartupService.IsEnabled();
        MinimizeTrayToggle.IsChecked = s.MinimizeToTray;
        ThemeCombo.SelectedIndex = (int)s.Theme;
        BackdropCombo.SelectedIndex = (int)s.Backdrop;
        UpgradeMicaToggle.IsChecked = s.UpgradeSystemMicaToTabbed;
        TaskbarCombo.SelectedIndex = (int)s.TaskbarStyle;
        AmbientTaskbarToggle.IsChecked = s.AmbientTaskbarTint;
        SyncMicaToggle.IsChecked = s.SyncWindowsWallpaperForMica;
        SyncLockScreenToggle.IsChecked = s.SyncWindowsLockScreen;
        SyncAccentToggle.IsChecked = s.SyncWindowsAccentColor;

        HideIconsNowToggle.IsChecked = _services.DesktopIcons.IsIconsHidden;
        AutoHideIconsToggle.IsChecked = s.AutoHideDesktopIcons;
        int idleSec = Math.Clamp(s.AutoHideIconsSeconds <= 0 ? 15 : s.AutoHideIconsSeconds, 5, 120);
        AutoHideSecondsSlider.Value = idleSec;
        AutoHideSecondsText.Text = $"{idleSec}s";

        PerfProfileCombo.SelectedIndex = Math.Clamp((int)s.PerformanceProfile, 0, 2);
        UpdatePerfProfileDescription(s.PerformanceProfile);

        PauseFullscreenToggle.IsChecked = s.PauseOnFullscreenApp;
        PauseMaximizedToggle.IsChecked = s.PauseOnMaximizedApp;
        PausePerMonitorToggle.IsChecked = s.PausePerMonitorOnly;
        PauseBatteryToggle.IsChecked = s.PauseOnBattery;
        PauseBatterySaverToggle.IsChecked = s.PauseOnBatterySaver;
        PauseRdpToggle.IsChecked = s.PauseOnRemoteDesktop;
        ShowResourceToggle.IsChecked = s.ShowResourceMonitor;
        EnableAppProfilesToggle.IsChecked = s.EnableAppProfiles;

        OverlayEnabledToggle.IsChecked = s.DesktopOverlayEnabled;
        OverlayClockToggle.IsChecked = s.DesktopOverlayShowClock;
        Overlay24HourToggle.IsChecked = s.DesktopOverlayUse24Hour;
        OverlayDateToggle.IsChecked = s.DesktopOverlayShowDate;
        OverlayMediaToggle.IsChecked = s.DesktopOverlayShowNowPlaying;
        OverlayStatsToggle.IsChecked = s.DesktopOverlayShowSystemStats;
        OverlayPositionCombo.SelectedIndex = Math.Clamp((int)s.DesktopOverlayPosition, 0, 3);
        int ovScale = Math.Clamp(s.DesktopOverlayScalePercent <= 0 ? 100 : s.DesktopOverlayScalePercent, 75, 135);
        OverlayScaleSlider.Value = ovScale;
        OverlayScaleText.Text = $"{ovScale}%";
        int ovOpacity = Math.Clamp(s.DesktopOverlayOpacityPercent <= 0 ? 95 : s.DesktopOverlayOpacityPercent, 40, 100);
        OverlayOpacitySlider.Value = ovOpacity;
        OverlayOpacityText.Text = $"{ovOpacity}%";

        PopulateProfileWallpaperCombo();

        EnableHotkeysToggle.IsChecked = s.EnableGlobalHotkeys;
        RefreshHotkeyButtonLabels();

        DoubleClickCombo.SelectedIndex = Math.Clamp((int)s.DoubleClickAction, 0, 5);
        VideoEngineCombo.SelectedIndex = (int)s.VideoEngine;
        HwDecToggle.IsChecked = s.HardwareDecoding;
        MouseToggle.IsChecked = s.ForwardMouseInput;
        KeyboardToggle.IsChecked = s.ForwardKeyboardInput;

        VolumeSlider.Value = s.MasterVolume;
        VolumeText.Text = $"{s.MasterVolume}%";
        MuteUnfocusToggle.IsChecked = s.MuteWhenNotOnDesktop;
        SmoothAudioFadeToggle.IsChecked = s.SmoothAudioFade;
        AudioVizToggle.IsChecked = s.EnableAudioVisualizer;

        RefreshMpvStatus();
        RenderRules();
        RenderAppProfiles();
    }

    private void UpdatePerfProfileDescription(PerformanceMode mode)
    {
        PerfProfileDescText.Text = mode switch
        {
            PerformanceMode.Eco => "Eco — aggressively pauses on battery & maximized apps, throttles background visualizers & heavy blur",
            PerformanceMode.Ultra => "Ultra — keeps animations running unless a fullscreen game covers the screen",
            _ => "Balanced — smart auto-pause rules with full visual quality and responsiveness"
        };
    }

    private void RefreshHotkeyButtonLabels()
    {
        var s = _services.Settings.Current;
        HkQuickSwitcherBtn.Content = s.HotkeyQuickSwitcher;
        HkFocusBtn.Content = s.HotkeyFocusMode;
        HkPauseBtn.Content = s.HotkeyPause;
        HkMuteBtn.Content = s.HotkeyMute;
        HkShuffleBtn.Content = s.HotkeyShuffle;
        HkIconsBtn.Content = s.HotkeyDesktopIcons;

        foreach (var btn in new[] { HkQuickSwitcherBtn, HkFocusBtn, HkPauseBtn, HkMuteBtn, HkShuffleBtn, HkIconsBtn })
        {
            btn.Appearance = ControlAppearance.Secondary;
            btn.ClearValue(ForegroundProperty);
        }
    }

    private void HotkeyRecordBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Wpf.Ui.Controls.Button btn || btn.Tag is not string target) return;

        if (_recordingHotkeyBtn == btn)
        {
            CancelHotkeyRecording();
            return;
        }

        RefreshHotkeyButtonLabels();
        _recordingHotkeyBtn = btn;
        _recordingTargetKey = target;
        _services.GlobalHotkeys.Suspend();

        btn.Content = "Press keys... (Esc)";
        btn.Appearance = ControlAppearance.Primary;
        btn.Foreground = Brushes.White;
        btn.Focus();
    }

    private void CancelHotkeyRecording()
    {
        if (_recordingHotkeyBtn is null) return;
        _recordingHotkeyBtn = null;
        _recordingTargetKey = null;
        RefreshHotkeyButtonLabels();
        _services.GlobalHotkeys.Resume(_services.Settings.Current);
    }

    private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recordingHotkeyBtn is null || _recordingTargetKey is null) return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            e.Handled = true;
            CancelHotkeyRecording();
            return;
        }

        var formatted = GlobalHotkeyService.FormatKeyCombination(Keyboard.Modifiers, key);
        if (formatted is null)
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;
        var s = _services.Settings.Current;
        switch (_recordingTargetKey)
        {
            case "QuickSwitcher": s.HotkeyQuickSwitcher = formatted; break;
            case "FocusMode": s.HotkeyFocusMode = formatted; break;
            case "Pause": s.HotkeyPause = formatted; break;
            case "Mute": s.HotkeyMute = formatted; break;
            case "Shuffle": s.HotkeyShuffle = formatted; break;
            case "DesktopIcons": s.HotkeyDesktopIcons = formatted; break;
        }

        _services.Settings.Save();
        _recordingHotkeyBtn = null;
        _recordingTargetKey = null;
        RefreshHotkeyButtonLabels();
        _services.GlobalHotkeys.Resume(s);
        _mainWindow.ShowToast("Shortcut updated", $"Bound to {formatted}.", SymbolRegular.Keyboard24);
    }

    private void OnHotkeysToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        CancelHotkeyRecording();
        bool enabled = EnableHotkeysToggle.IsChecked == true;
        _services.Settings.Current.EnableGlobalHotkeys = enabled;
        _services.Settings.Save();
        _services.GlobalHotkeys.ApplyBindings(_services.Settings.Current);
        _mainWindow.ShowToast(
            enabled ? "Global hotkeys enabled" : "Global hotkeys disabled",
            enabled ? "System-wide shortcuts are active." : "Global shortcuts paused.",
            SymbolRegular.Keyboard24);
    }

    private void ResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        CancelHotkeyRecording();
        var s = _services.Settings.Current;
        s.HotkeyQuickSwitcher = "Alt+Shift+W";
        s.HotkeyFocusMode = "Alt+Shift+F";
        s.HotkeyPause = "Alt+Shift+P";
        s.HotkeyMute = "Alt+Shift+M";
        s.HotkeyShuffle = "Alt+Shift+R";
        s.HotkeyDesktopIcons = "Alt+Shift+I";
        _services.Settings.Save();
        RefreshHotkeyButtonLabels();
        _services.GlobalHotkeys.ApplyBindings(s);
        _mainWindow.ShowToast("Shortcuts reset", "Restored default Alt+Shift global hotkeys.", SymbolRegular.Keyboard24);
    }

    private void RefreshMpvStatus()
    {
        var path = _services.Mpv.FindMpvExecutable();
        if (path is not null)
        {
            MpvStatusText.Text = "mpv hardware engine ready • WebView2 & native .exe available";
            DownloadMpvBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            MpvStatusText.Text = "mpv not found — using WebView2 fallback until installed";
            DownloadMpvBtn.Visibility = Visibility.Visible;
        }
    }

    private void RenderRules()
    {
        RulesListPanel.Children.Clear();
        var rules = _services.Settings.Current.AppRules;
        if (rules.Count == 0)
        {
            RulesListPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "No custom app rules added yet.",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                Margin = new Thickness(2, 0, 0, 2)
            });
            return;
        }

        for (int i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            int idx = i;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                BorderBrush = (Brush)FindResource("ControlStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1)
            };
            var dock = new DockPanel();
            var del = new Wpf.Ui.Controls.Button
            {
                Content = new SymbolIcon { Symbol = SymbolRegular.Dismiss16, FontSize = 13 },
                Appearance = ControlAppearance.Transparent,
                Padding = new Thickness(6),
                ToolTip = "Remove rule"
            };
            del.Click += (_, _) =>
            {
                _services.Settings.Current.AppRules.RemoveAt(idx);
                _services.Settings.Save();
                RenderRules();
            };
            DockPanel.SetDock(del, Dock.Right);
            dock.Children.Add(del);
            dock.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new System.Windows.Controls.TextBlock { Text = r.ProcessName, FontWeight = FontWeights.SemiBold, FontSize = 13 },
                    new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(7, 2, 7, 2),
                        Margin = new Thickness(10, 0, 0, 0),
                        Background = new SolidColorBrush(Color.FromArgb(45, 92, 118, 255)),
                        Child = new System.Windows.Controls.TextBlock { Text = r.Action.ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold }
                    }
                }
            });
            pill.Child = dock;
            RulesListPanel.Children.Add(pill);
        }
    }

    private void RuleProcBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddRule_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var proc = RuleProcBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(proc)) return;
        if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            proc = proc[..^4];

        var action = (PauseRuleAction)Math.Max(0, RuleActionCombo.SelectedIndex);
        var existing = _services.Settings.Current.AppRules.FirstOrDefault(r =>
            string.Equals(r.ProcessName, proc, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Action = action;
            _services.Settings.Save();
            RuleProcBox.Text = "";
            RenderRules();
            _mainWindow.ShowToast("Rule updated", $"Updated \"{existing.ProcessName}\" to {action}.");
            return;
        }

        _services.Settings.Current.AppRules.Add(new PerAppRule
        {
            ProcessName = proc,
            Action = action
        });
        _services.Settings.Save();
        RuleProcBox.Text = "";
        RenderRules();
        _mainWindow.ShowToast("Rule added", $"Added {action} rule for \"{proc}\".");
    }

    private void OnGeneralChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool runStartup = StartupToggle.IsChecked == true;
        _services.Settings.Current.RunAtStartup = runStartup;
        _services.Settings.Current.MinimizeToTray = MinimizeTrayToggle.IsChecked == true;
        StartupService.SetEnabled(runStartup);
        _services.Settings.Save();
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeCombo.SelectedIndex < 0) return;
        var mode = (AppThemeMode)ThemeCombo.SelectedIndex;
        _services.Settings.Current.Theme = mode;
        _services.Settings.Save();
        App.ApplyTheme(mode);
        var label = mode switch
        {
            AppThemeMode.System => "Follow System",
            AppThemeMode.Light => "Light",
            _ => "Dark"
        };
        _mainWindow.ShowToast("Theme updated", $"Switched to {label} theme.", SymbolRegular.DarkTheme24);
    }

    private void BackdropCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || BackdropCombo.SelectedIndex < 0) return;
        var mode = (AppBackdropMode)BackdropCombo.SelectedIndex;
        _services.Settings.Current.Backdrop = mode;
        _services.Settings.Save();
        _mainWindow.ApplyBackdrop(mode);
        var label = mode switch
        {
            AppBackdropMode.Mica => "Mica",
            AppBackdropMode.Acrylic => "Acrylic",
            _ => "Tabbed"
        };
        _mainWindow.ShowToast("Window style updated", $"Switched to {label}.", SymbolRegular.Blur24);
    }

    private void OnUpgradeMicaChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool enabled = UpgradeMicaToggle.IsChecked == true;
        _services.Settings.Current.UpgradeSystemMicaToTabbed = enabled;
        _services.Settings.Save();
        _services.SystemBackdropOverride.SetEnabled(enabled);

        if (enabled)
        {
            int count = _services.SystemBackdropOverride.UpgradedWindowCount;
            if (count > 0)
                _mainWindow.ShowToast("System windows upgraded", $"Switched {count} Mica window{(count == 1 ? "" : "s")} to Tabbed.", SymbolRegular.WindowApps24);
            else
                _mainWindow.ShowToast("System Tabbed enabled", "Any Mica windows you open will switch to Tabbed automatically.", SymbolRegular.WindowApps24);
        }
        else
        {
            _mainWindow.ShowToast("System windows restored", "Restored upgraded windows back to default Mica.", SymbolRegular.WindowApps24);
        }
    }

    private void OnAmbientTaskbarChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.Current.AmbientTaskbarTint = AmbientTaskbarToggle.IsChecked == true;
        _services.Settings.Save();
        _services.Engine.RefreshTaskbarAppearance();
        _mainWindow.ShowToast("Taskbar tint updated", _services.Settings.Current.AmbientTaskbarTint
            ? "Blur & Fluent taskbar modes now match your wallpaper accent."
            : "Switched taskbar tint back to neutral dark glass.");
    }

    private void OnHideIconsNowClicked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool hide = HideIconsNowToggle.IsChecked == true;
        _services.DesktopIcons.SetIconsHidden(hide, manual: true);
        _mainWindow.ShowToast(
            hide ? "Desktop icons hidden" : "Desktop icons visible",
            hide ? "Icons will automatically restore when AliveWall exits." : "Desktop icons restored.",
            SymbolRegular.EyeOff24);
    }

    private void OnAutoHideIconsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.Current.AutoHideDesktopIcons = AutoHideIconsToggle.IsChecked == true;
        _services.Settings.Save();
        _services.Engine.UpdateInputSettings();
    }

    private void AutoHideSecondsSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (AutoHideSecondsText is null) return;
        int sec = (int)Math.Round(e.NewValue);
        AutoHideSecondsText.Text = $"{sec}s";
        if (_loading) return;
        _services.Settings.Current.AutoHideIconsSeconds = sec;
        _services.Settings.Save();
        _services.Engine.UpdateInputSettings();
    }

    private void PerfProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PerfProfileCombo.SelectedIndex < 0) return;
        var mode = (PerformanceMode)PerfProfileCombo.SelectedIndex;
        _services.Settings.Current.PerformanceProfile = mode;
        _services.Settings.Save();
        UpdatePerfProfileDescription(mode);
        _services.PlaybackMonitor.Evaluate();
        _services.Engine.UpdateInputSettings();
        _mainWindow.ShowToast("Performance profile updated", $"Switched to {mode} mode.", SymbolRegular.Gauge24);
    }

    private void OnPerfChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        s.PauseOnFullscreenApp = PauseFullscreenToggle.IsChecked == true;
        s.PauseOnMaximizedApp = PauseMaximizedToggle.IsChecked == true;
        s.PausePerMonitorOnly = PausePerMonitorToggle.IsChecked == true;
        s.PauseOnBattery = PauseBatteryToggle.IsChecked == true;
        s.PauseOnBatterySaver = PauseBatterySaverToggle.IsChecked == true;
        s.PauseOnRemoteDesktop = PauseRdpToggle.IsChecked == true;
        s.ShowResourceMonitor = ShowResourceToggle.IsChecked == true;
        _services.Settings.Save();
        _services.PlaybackMonitor.Evaluate();
        _services.Engine.RefreshResourceTracking();
    }

    private void PopulateProfileWallpaperCombo()
    {
        ProfileWallpaperCombo.Items.Clear();
        foreach (var item in _services.Library.Items)
            ProfileWallpaperCombo.Items.Add(item.Title);
        if (ProfileWallpaperCombo.Items.Count > 0)
            ProfileWallpaperCombo.SelectedIndex = 0;
    }

    private void RenderAppProfiles()
    {
        ProfilesListPanel.Children.Clear();
        var profiles = _services.Settings.Current.AppProfiles;
        if (profiles.Count == 0)
        {
            ProfilesListPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "No app profiles configured yet.",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
                Margin = new Thickness(2, 0, 0, 2)
            });
            return;
        }

        for (int i = 0; i < profiles.Count; i++)
        {
            var prof = profiles[i];
            int idx = i;
            var wpTitle = _services.Library.FindById(prof.WallpaperId)?.Title ?? prof.WallpaperId;

            var pill = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Background = (Brush)FindResource("ControlFillColorSecondaryBrush"),
                BorderBrush = (Brush)FindResource("ControlStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1)
            };
            var dock = new DockPanel();
            var del = new Wpf.Ui.Controls.Button
            {
                Content = new SymbolIcon { Symbol = SymbolRegular.Dismiss16, FontSize = 13 },
                Appearance = ControlAppearance.Transparent,
                Padding = new Thickness(6),
                ToolTip = "Remove profile"
            };
            del.Click += (_, _) =>
            {
                _services.Settings.Current.AppProfiles.RemoveAt(idx);
                _services.Settings.Save();
                RenderAppProfiles();
            };
            DockPanel.SetDock(del, Dock.Right);
            dock.Children.Add(del);
            dock.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new System.Windows.Controls.TextBlock { Text = prof.ProcessName, FontWeight = FontWeights.SemiBold, FontSize = 13 },
                    new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(8, 2, 8, 2),
                        Margin = new Thickness(10, 0, 0, 0),
                        Background = new SolidColorBrush(Color.FromArgb(45, 92, 118, 255)),
                        Child = new System.Windows.Controls.TextBlock { Text = $"→ {wpTitle}", FontSize = 11.5, FontWeight = FontWeights.Medium }
                    }
                }
            });
            pill.Child = dock;
            ProfilesListPanel.Children.Add(pill);
        }
    }

    private void OnAppProfilesToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.Current.EnableAppProfiles = EnableAppProfilesToggle.IsChecked == true;
        _services.Settings.Save();
    }

    private void ProfileProcBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddProfile_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        var proc = ProfileProcBox.Text?.Trim();
        int wpIdx = ProfileWallpaperCombo.SelectedIndex;
        if (string.IsNullOrWhiteSpace(proc) || wpIdx < 0 || wpIdx >= _services.Library.Items.Count) return;

        if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            proc = proc[..^4];

        var targetWp = _services.Library.Items[wpIdx];
        var existing = _services.Settings.Current.AppProfiles.FirstOrDefault(p =>
            string.Equals(p.ProcessName, proc, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
            existing.WallpaperId = targetWp.Id;
        else
            _services.Settings.Current.AppProfiles.Add(new AppProfileRule { ProcessName = proc, WallpaperId = targetWp.Id });

        _services.Settings.Save();
        ProfileProcBox.Text = "";
        RenderAppProfiles();
        _mainWindow.ShowToast("Profile saved", $"Opening \"{proc}\" will switch to \"{targetWp.Title}\".");
    }

    private void OnDesktopOverlayChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        s.DesktopOverlayEnabled = OverlayEnabledToggle.IsChecked == true;
        s.DesktopOverlayShowClock = OverlayClockToggle.IsChecked == true;
        s.DesktopOverlayUse24Hour = Overlay24HourToggle.IsChecked == true;
        s.DesktopOverlayShowDate = OverlayDateToggle.IsChecked == true;
        s.DesktopOverlayShowNowPlaying = OverlayMediaToggle.IsChecked == true;
        s.DesktopOverlayShowSystemStats = OverlayStatsToggle.IsChecked == true;
        _services.Settings.Save();
        _services.Engine.RefreshDesktopOverlay();
    }

    private void OverlayPositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || OverlayPositionCombo.SelectedIndex < 0) return;
        _services.Settings.Current.DesktopOverlayPosition = (DesktopOverlayPosition)OverlayPositionCombo.SelectedIndex;
        _services.Settings.Save();
        _services.Engine.RefreshDesktopOverlay();
    }

    private void OverlayScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OverlayScaleText is null) return;
        int val = (int)Math.Round(e.NewValue);
        OverlayScaleText.Text = $"{val}%";
        if (_loading) return;
        _services.Settings.Current.DesktopOverlayScalePercent = val;
        _services.Settings.Save();
        _services.Engine.RefreshDesktopOverlay();
    }

    private void OverlayOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OverlayOpacityText is null) return;
        int val = (int)Math.Round(e.NewValue);
        OverlayOpacityText.Text = $"{val}%";
        if (_loading) return;
        _services.Settings.Current.DesktopOverlayOpacityPercent = val;
        _services.Settings.Save();
        _services.Engine.RefreshDesktopOverlay();
    }

    private void DoubleClickCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DoubleClickCombo.SelectedIndex < 0) return;
        _services.Settings.Current.DoubleClickAction = (DesktopDoubleClickAction)DoubleClickCombo.SelectedIndex;
        _services.Settings.Save();
        _services.Engine.UpdateInputSettings();
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export AliveWall Backup",
            Filter = "AliveWall Backup (*.alivewall.json)|*.alivewall.json|JSON Files (*.json)|*.json",
            FileName = $"AliveWall-Backup-{DateTime.Now:yyyy-MM-dd}.alivewall.json"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            _services.Backup.ExportBackup(dlg.FileName);
            _mainWindow.ShowToast("Backup exported", $"Saved settings and presets to {System.IO.Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex)
        {
            _mainWindow.ShowToast("Export failed", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }

    private async void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import AliveWall Backup",
            Filter = "AliveWall Backups (*.alivewall.json;*.json)|*.alivewall.json;*.json"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var s = _services.Backup.ImportBackup(dlg.FileName);
            _services.Library.Reload();
            _loading = true;
            LoadValues();
            _loading = false;

            App.ApplyTheme(s.Theme);
            _mainWindow.ApplyBackdrop(s.Backdrop);
            _services.Engine.RefreshTaskbarAppearance();
            _services.SystemBackdropOverride.SetEnabled(s.UpgradeSystemMicaToTabbed);
            _services.GlobalHotkeys.ApplyBindings(s);
            _services.Engine.UpdateInputSettings();
            _services.Engine.RefreshResourceTracking();
            _services.Engine.RefreshDesktopOverlay();
            await _services.Engine.RestoreActiveWallpapersAsync();

            _mainWindow.ShowToast("Backup restored", "All settings, categories, hotkeys, presets, and profiles applied.");
        }
        catch (Exception ex)
        {
            _mainWindow.ShowToast("Import failed", ex.Message, SymbolRegular.ErrorCircle24);
        }
    }

    private void VideoEngineCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || VideoEngineCombo.SelectedIndex < 0) return;
        _services.Settings.Current.VideoEngine = (VideoEngineType)VideoEngineCombo.SelectedIndex;
        _services.Settings.Save();
    }

    private async void DownloadMpv_Click(object sender, RoutedEventArgs e)
    {
        DownloadMpvBtn.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(msg => MpvStatusText.Text = msg);
            await _services.Mpv.DownloadLatestAsync(progress);
            RefreshMpvStatus();
            _mainWindow.ShowToast("mpv installed", "Hardware video decoding is now ready.");
        }
        catch (Exception ex)
        {
            MpvStatusText.Text = $"Download failed: {ex.Message}";
            DownloadMpvBtn.IsEnabled = true;
        }
    }

    private void OnEngineChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        s.HardwareDecoding = HwDecToggle.IsChecked == true;
        s.ForwardMouseInput = MouseToggle.IsChecked == true;
        s.ForwardKeyboardInput = KeyboardToggle.IsChecked == true;
        _services.Settings.Save();
        _services.Engine.UpdateInputSettings();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeText is null) return;
        int vol = (int)Math.Round(e.NewValue);
        VolumeText.Text = $"{vol}%";
        if (_loading) return;
        _services.Engine.SetMasterVolume(vol);
    }

    private void OnAudioChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        s.MuteWhenNotOnDesktop = MuteUnfocusToggle.IsChecked == true;
        s.SmoothAudioFade = SmoothAudioFadeToggle.IsChecked == true;
        s.EnableAudioVisualizer = AudioVizToggle.IsChecked == true;
        _services.Settings.Save();
        _services.PlaybackMonitor.Evaluate();
        _services.Engine.UpdateInputSettings();
    }

    private void TaskbarCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TaskbarCombo.SelectedIndex < 0) return;
        var mode = (TaskbarStyleMode)TaskbarCombo.SelectedIndex;
        _services.Settings.Current.TaskbarStyle = mode;
        _services.Settings.Save();
        _services.Engine.RefreshTaskbarAppearance();
        var label = mode switch
        {
            TaskbarStyleMode.Clear => "Clear (Transparent)",
            TaskbarStyleMode.Blur => "Blur",
            TaskbarStyleMode.Fluent => "Fluent Acrylic",
            _ => "Normal"
        };
        _mainWindow.ShowToast("Taskbar updated", $"Style set to {label}.");
    }

    private void OnSyncAppearanceChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _services.Settings.Current;
        bool wasSyncWallpaper = s.SyncWindowsWallpaperForMica;
        s.SyncWindowsWallpaperForMica = SyncMicaToggle.IsChecked == true;
        s.SyncWindowsLockScreen = SyncLockScreenToggle.IsChecked == true;
        s.SyncWindowsAccentColor = SyncAccentToggle.IsChecked == true;
        _services.Settings.Save();

        if (wasSyncWallpaper && !s.SyncWindowsWallpaperForMica)
        {
            _ = Task.Run(() => _services.SystemSync.RestoreOriginalWallpaperIfSaved(s));
            _mainWindow.ShowToast("Desktop wallpaper restored", "Restored your original Windows wallpaper.");
            return;
        }

        if (s.SyncWindowsWallpaperForMica || s.SyncWindowsAccentColor || s.SyncWindowsLockScreen)
        {
            _services.Engine.SyncSystemAppearanceNow();
            _mainWindow.ShowToast("Windows sync updated", "Synced active wallpaper appearance with Windows.");
        }
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://github.com/Alive-tech-group/AliveWalls") { UseShellExecute = true });
    }

    private void OpenLibraryFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = _services.Settings.GetLibraryDirectory();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private async void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
            await app.ExitApplicationAsync();
    }
}