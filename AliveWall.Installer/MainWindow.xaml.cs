using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;

namespace AliveWall.Installer;

public partial class MainWindow : FluentWindow
{
    private readonly InstallerLaunchOptions _options;
    private string _activeInstallDir;
    private bool _uninstalledSuccessfully;

    public MainWindow(InstallerLaunchOptions options)
    {
        InitializeComponent();
        _options = options;

        string? existingDir = WindowsAppRegistry.GetInstalledDirectory();
        _activeInstallDir = !string.IsNullOrWhiteSpace(options.CustomInstallDir)
            ? options.CustomInstallDir
            : (!string.IsNullOrWhiteSpace(existingDir) ? existingDir : InstallOperations.DefaultInstallDirectory);

        InstallPathBox.Text = _activeInstallDir;
        VersionPillText.Text = $"v{InstallOperations.AppVersion}";

        if (options.IsUninstallMode)
        {
            Title = "Uninstall AliveWall";
            SetupTitleBar.Title = "Uninstall AliveWall";
            UninstallPathSubtitle.Text = $"Location: {_activeInstallDir}";
            SwitchView(ViewUninstallSetup);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(existingDir))
            {
                InstallHeadingText.Text = "Update / Reinstall AliveWall";
                InstallBtnText.Text = "Update AliveWall";
            }
            SwitchView(ViewInstallSetup);
        }

        Loaded += OnWindowLoaded;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_options.VerifyUiAndExit)
        {
            await Task.Delay(250);
            SwitchView(ViewProgress);
            await Task.Delay(180);
            SwitchView(ViewDone);
            await Task.Delay(180);
            SwitchView(ViewUninstallSetup);
            await Task.Delay(180);
            SwitchView(ViewInstallSetup);
            await Task.Delay(180);

            var outFile = Path.Combine(InstallOperations.UserAppDataDirectory, "verify-installer-ui.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
            File.WriteAllText(outFile, $"installer-ui:ok\nhas-payload:{InstallOperations.HasEmbeddedPayload()}\nversion:{InstallOperations.AppVersion}");
            Close();
            return;
        }

        if (_options.IsSilentUpdate)
        {
            await RunInstallAsync(new InstallRequest(
                InstallDirectory: _activeInstallDir,
                CreateDesktopShortcut: File.Exists(ShortcutHelper.DesktopShortcutPath),
                CreateStartMenuShortcut: true,
                StartWithWindows: true,
                LaunchAfterInstall: true),
                autoCloseOnFinish: true);
        }
    }

    private void SwitchView(UIElement target)
    {
        foreach (UIElement v in new UIElement[] { ViewInstallSetup, ViewUninstallSetup, ViewProgress, ViewDone })
            v.Visibility = ReferenceEquals(v, target) ? Visibility.Visible : Visibility.Collapsed;

        target.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose where to install AliveWall",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(InstallPathBox.Text)
                ? InstallPathBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            var chosen = dlg.SelectedPath;
            if (!Path.GetFileName(chosen.TrimEnd('\\', '/')).Equals("AliveWall", StringComparison.OrdinalIgnoreCase))
                chosen = Path.Combine(chosen, "AliveWall");
            InstallPathBox.Text = chosen;
        }
    }

    private async void StartInstall_Click(object sender, RoutedEventArgs e)
    {
        var dir = InstallPathBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(dir))
            dir = InstallOperations.DefaultInstallDirectory;

        _activeInstallDir = dir;

        var req = new InstallRequest(
            InstallDirectory: _activeInstallDir,
            CreateDesktopShortcut: DesktopShortcutToggle.IsChecked == true,
            CreateStartMenuShortcut: StartMenuToggle.IsChecked == true,
            StartWithWindows: StartupToggle.IsChecked == true,
            LaunchAfterInstall: LaunchAfterToggle.IsChecked == true);

        await RunInstallAsync(req, autoCloseOnFinish: false);
    }

    private async Task RunInstallAsync(InstallRequest req, bool autoCloseOnFinish)
    {
        SwitchView(ViewProgress);
        SetupProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";

        var progress = new Progress<ProgressUpdate>(u =>
        {
            SetupProgressBar.Value = u.Percent;
            ProgressTitleText.Text = u.Title;
            ProgressDetailText.Text = u.Detail;
            ProgressPercentText.Text = $"{u.Percent:0}%";
        });

        try
        {
            await InstallOperations.InstallAsync(req, _options.WaitForPid, progress);

            if (req.LaunchAfterInstall)
            {
                InstallOperations.LaunchInstalledApp(req.InstallDirectory);
                if (autoCloseOnFinish)
                {
                    Close();
                    return;
                }
            }

            DoneIconCircle.Background = new SolidColorBrush(Color.FromArgb(40, 16, 185, 129));
            DoneIcon.Symbol = SymbolRegular.CheckmarkCircle24;
            DoneIcon.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            DoneTitleText.Text = "AliveWall Installed Successfully!";
            DoneSubtitleText.Text = $"Installed to {req.InstallDirectory}\nRegistered in Start Menu and Windows Installed Apps.";
            DoneLaunchBtn.Visibility = req.LaunchAfterInstall ? Visibility.Collapsed : Visibility.Visible;
            SwitchView(ViewDone);
        }
        catch (Exception ex)
        {
            DoneIconCircle.Background = new SolidColorBrush(Color.FromArgb(55, 220, 38, 38));
            DoneIcon.Symbol = SymbolRegular.ErrorCircle24;
            DoneIcon.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            DoneTitleText.Text = "Installation Failed";
            DoneSubtitleText.Text = ex.Message;
            DoneLaunchBtn.Visibility = Visibility.Collapsed;
            SwitchView(ViewDone);
        }
    }

    private async void StartUninstall_Click(object sender, RoutedEventArgs e)
    {
        SwitchView(ViewProgress);
        SetupProgressBar.Value = 0;
        ProgressTitleText.Text = "Uninstalling AliveWall...";
        ProgressPercentText.Text = "0%";

        var progress = new Progress<ProgressUpdate>(u =>
        {
            SetupProgressBar.Value = u.Percent;
            ProgressTitleText.Text = u.Title;
            ProgressDetailText.Text = u.Detail;
            ProgressPercentText.Text = $"{u.Percent:0}%";
        });

        try
        {
            await InstallOperations.UninstallAsync(
                _activeInstallDir,
                RemoveUserDataToggle.IsChecked == true,
                progress);

            _uninstalledSuccessfully = true;
            DoneIconCircle.Background = new SolidColorBrush(Color.FromArgb(40, 16, 185, 129));
            DoneIcon.Symbol = SymbolRegular.CheckmarkCircle24;
            DoneIcon.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            DoneTitleText.Text = "AliveWall Uninstalled";
            DoneSubtitleText.Text = "AliveWall, its shortcuts, and Windows registration have been cleanly removed.";
            DoneLaunchBtn.Visibility = Visibility.Collapsed;
            SwitchView(ViewDone);
        }
        catch (Exception ex)
        {
            DoneIconCircle.Background = new SolidColorBrush(Color.FromArgb(55, 220, 38, 38));
            DoneIcon.Symbol = SymbolRegular.ErrorCircle24;
            DoneIcon.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            DoneTitleText.Text = "Uninstall Failed";
            DoneSubtitleText.Text = ex.Message;
            DoneLaunchBtn.Visibility = Visibility.Collapsed;
            SwitchView(ViewDone);
        }
    }

    private void DoneLaunch_Click(object sender, RoutedEventArgs e)
    {
        InstallOperations.LaunchInstalledApp(_activeInstallDir);
        Close();
    }

    private void DoneClose_Click(object sender, RoutedEventArgs e) => Close();
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_uninstalledSuccessfully)
            InstallOperations.ScheduleRemainingFolderCleanup(_activeInstallDir);
    }

    private void OpenTelegram_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://t.me/mas_7er") { UseShellExecute = true });

    private void OpenGitHub_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://github.com/Alive-tech-group/AliveWalls") { UseShellExecute = true });
}