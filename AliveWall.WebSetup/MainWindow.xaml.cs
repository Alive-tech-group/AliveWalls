using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AliveWall.WebSetup
{
    public partial class MainWindow : Window
    {
        private readonly SetupLaunchOptions _options;
        private string _activeInstallDir;
        private CancellationTokenSource _installCts;

        public MainWindow(SetupLaunchOptions options)
        {
            InitializeComponent();
            _options = options;

            string existingDir = WebInstallEngine.GetInstalledDirectory();
            _activeInstallDir = !string.IsNullOrWhiteSpace(options.CustomInstallDir)
                ? options.CustomInstallDir
                : (!string.IsNullOrWhiteSpace(existingDir) ? existingDir : WebInstallEngine.DefaultInstallDirectory);

            InstallPathBox.Text = _activeInstallDir;
            VersionPillText.Text = "Latest";

            if (!string.IsNullOrWhiteSpace(existingDir))
            {
                InstallHeadingText.Text = "Update / Reinstall AliveWall";
                InstallBtnText.Text = "Update AliveWall";
            }

            SourceInitialized += (_, _) => FluentBackdrop.ApplyWindows11TabbedDark(this);
            Loaded += OnWindowLoaded;
            Closing += (_, _) => _installCts?.Cancel();
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (_options.VerifyUiAndExit)
            {
                await Task.Delay(220);
                SwitchView(ViewProgress);
                await Task.Delay(160);
                SwitchView(ViewDone);
                await Task.Delay(160);
                SwitchView(ViewInstallSetup);
                await Task.Delay(160);

                var outFile = Path.Combine(WebInstallEngine.UserAppDataDirectory, "verify-websetup-ui.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(outFile));
                File.WriteAllText(outFile, $"websetup-ui:ok\nversion:{WebInstallEngine.DefaultVersion}");
                Close();
                return;
            }

            if (_options.IsSilentUpdate)
            {
                await RunInstallAsync(new SetupRequest
                {
                    InstallDirectory = _activeInstallDir,
                    CreateDesktopShortcut = File.Exists(WebInstallEngine.DesktopShortcutPath),
                    CreateStartMenuShortcut = true,
                    StartWithWindows = true,
                    LaunchAfterInstall = true
                }, autoCloseOnFinish: true);
                return;
            }

            // Quietly resolve the latest version number from GitHub releases.txt to display in the pill
            _ = Task.Run(async () =>
            {
                try
                {
                    var latest = await WebInstallEngine.FetchLatestAppPackageAsync();
                    if (latest != null && !string.IsNullOrWhiteSpace(latest.Version))
                    {
                        await Dispatcher.InvokeAsync(() =>
                        {
                            VersionPillText.Text = $"v{latest.Version}";
                        });
                    }
                }
                catch { }
            });
        }

        private void SwitchView(UIElement target)
        {
            foreach (var v in new UIElement[] { ViewInstallSetup, ViewProgress, ViewDone })
                v.Visibility = ReferenceEquals(v, target) ? Visibility.Visible : Visibility.Collapsed;

            target.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            _installCts?.Cancel();
            Close();
        }

        private void CancelDownload_Click(object sender, RoutedEventArgs e)
        {
            _installCts?.Cancel();
            SwitchView(ViewInstallSetup);
        }

        private void OpenTelegram_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(WebInstallEngine.TelegramUrl) { UseShellExecute = true }); } catch { }
        }

        private void OpenGitHub_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(WebInstallEngine.RepositoryUrl) { UseShellExecute = true }); } catch { }
        }

        private void BrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Choose where to install AliveWall",
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(InstallPathBox.Text)
                    ? InstallPathBox.Text
                    : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            })
            {
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    var chosen = dlg.SelectedPath;
                    if (!Path.GetFileName(chosen.TrimEnd('\\', '/')).Equals("AliveWall", StringComparison.OrdinalIgnoreCase))
                        chosen = Path.Combine(chosen, "AliveWall");
                    InstallPathBox.Text = chosen;
                }
            }
        }

        private async void StartInstall_Click(object sender, RoutedEventArgs e)
        {
            var dir = InstallPathBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(dir))
                dir = WebInstallEngine.DefaultInstallDirectory;

            _activeInstallDir = dir;

            await RunInstallAsync(new SetupRequest
            {
                InstallDirectory = _activeInstallDir,
                CreateDesktopShortcut = DesktopShortcutToggle.IsChecked == true,
                CreateStartMenuShortcut = StartMenuToggle.IsChecked == true,
                StartWithWindows = StartupToggle.IsChecked == true,
                LaunchAfterInstall = LaunchAfterToggle.IsChecked == true
            }, autoCloseOnFinish: false);
        }

        private async Task RunInstallAsync(SetupRequest req, bool autoCloseOnFinish)
        {
            _installCts?.Cancel();
            _installCts = new CancellationTokenSource();

            SwitchView(ViewProgress);
            SetupProgressBar.Value = 0;
            ProgressPercentText.Text = "0%";
            CancelDownloadBtn.IsEnabled = true;

            var progress = new Progress<SetupProgress>(u =>
            {
                SetupProgressBar.Value = u.Percent;
                ProgressTitleText.Text = u.Title;
                ProgressDetailText.Text = u.Detail;
                ProgressPercentText.Text = $"{u.Percent:0}%";
                if (u.Percent >= 78)
                    CancelDownloadBtn.IsEnabled = false;
            });

            try
            {
                var pkg = await WebInstallEngine.DownloadVerifyAndInstallAsync(req, _options.WaitForPid, progress, _installCts.Token);

                if (req.LaunchAfterInstall)
                {
                    WebInstallEngine.LaunchInstalledApp(req.InstallDirectory);
                    if (autoCloseOnFinish)
                    {
                        Close();
                        return;
                    }
                }

                DoneIconCircle.Background = new SolidColorBrush(Color.FromArgb(40, 16, 185, 129));
                DoneIconGlyph.Text = "\uE73E";
                DoneIconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                DoneTitleText.Text = $"AliveWall v{pkg.Version} is Ready!";
                DoneSubtitleText.Text = $"Verified SHA-256 and installed cleanly to:\n{req.InstallDirectory}";
                DoneLaunchBtn.Visibility = req.LaunchAfterInstall ? Visibility.Collapsed : Visibility.Visible;
                SwitchView(ViewDone);
            }
            catch (OperationCanceledException)
            {
                SwitchView(ViewInstallSetup);
            }
            catch (Exception ex)
            {
                DoneIconCircle.Background = new SolidColorBrush(Color.FromArgb(42, 239, 68, 68));
                DoneIconGlyph.Text = "\uEA39";
                DoneIconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                DoneTitleText.Text = "Installation Failed";
                DoneSubtitleText.Text = ex.Message;
                DoneLaunchBtn.Visibility = Visibility.Collapsed;
                SwitchView(ViewDone);
            }
            finally
            {
                _installCts?.Dispose();
                _installCts = null;
            }
        }

        private void DoneLaunch_Click(object sender, RoutedEventArgs e)
        {
            WebInstallEngine.LaunchInstalledApp(_activeInstallDir);
            Close();
        }
    }
}
