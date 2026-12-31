using System;
using System.Windows;
using System.Windows.Media;

namespace AliveWall.WebSetup
{
    public sealed class SetupLaunchOptions
    {
        public bool IsSilentUpdate { get; set; }
        public bool VerifyUiAndExit { get; set; }
        public int WaitForPid { get; set; }
        public string CustomInstallDir { get; set; }
    }

    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Sync primary accent resources with live Windows system accent color
            var accent = FluentBackdrop.GetSystemAccentColor();
            Resources["AccentBrush"] = new SolidColorBrush(accent);
            Resources["AccentHoverBrush"] = new SolidColorBrush(FluentBackdrop.Lighten(accent, 0.14));
            Resources["AccentPressedBrush"] = new SolidColorBrush(FluentBackdrop.Darken(accent, 0.14));

            var opts = ParseArgs(e.Args);
            var win = new MainWindow(opts);
            MainWindow = win;
            win.Show();
        }

        private static SetupLaunchOptions ParseArgs(string[] args)
        {
            var opts = new SetupLaunchOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a.Equals("--silent-update", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--silent", StringComparison.OrdinalIgnoreCase))
                {
                    opts.IsSilentUpdate = true;
                }
                else if (a.Equals("--verify-ui", StringComparison.OrdinalIgnoreCase))
                {
                    opts.VerifyUiAndExit = true;
                }
                else if (a.Equals("--wait-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out int pid))
                        opts.WaitForPid = pid;
                }
                else if (a.Equals("--install-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    opts.CustomInstallDir = args[++i];
                }
            }
            return opts;
        }
    }
}
