using System.IO;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;

namespace AliveWall.Installer;

public partial class App : Application
{
    public static InstallerLaunchOptions LaunchOptions { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        LaunchOptions = InstallerLaunchOptions.Parse(e.Args);
        ApplyFluentTheme();

        var win = new MainWindow(LaunchOptions);
        MainWindow = win;
        win.Show();
    }

    private static void ApplyFluentTheme()
    {
        ApplicationThemeManager.Apply(ApplicationTheme.Dark);
        try
        {
            var accent = Color.FromRgb(139, 155, 255);
            var hover = Color.FromRgb(158, 172, 255);
            var pressed = Color.FromRgb(112, 128, 232);

            ApplicationAccentColorManager.Apply(accent, ApplicationTheme.Dark);

            static SolidColorBrush MakeBrush(Color c)
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            }

            var baseBrush = MakeBrush(accent);
            var hoverBrush = MakeBrush(hover);
            var pressedBrush = MakeBrush(pressed);

            var res = Current.Resources;
            res["SystemAccentColor"] = accent;
            res["SystemAccentColorPrimary"] = accent;
            res["SystemAccentColorSecondary"] = hover;
            res["SystemAccentColorTertiary"] = pressed;
            res["SystemAccentBrush"] = baseBrush;
            res["SystemAccentColorBrush"] = baseBrush;
            res["SystemAccentColorPrimaryBrush"] = baseBrush;
            res["SystemAccentColorSecondaryBrush"] = hoverBrush;
            res["SystemAccentColorTertiaryBrush"] = pressedBrush;
            res["AccentFillColorDefaultBrush"] = baseBrush;
            res["AccentFillColorPrimaryBrush"] = baseBrush;
            res["AccentFillColorSecondaryBrush"] = hoverBrush;
            res["AccentFillColorTertiaryBrush"] = pressedBrush;
            res["AccentButtonBackground"] = baseBrush;
            res["AccentButtonBackgroundPointerOver"] = hoverBrush;
            res["AccentButtonBackgroundPressed"] = pressedBrush;
        }
        catch { }
    }
}

public sealed class InstallerLaunchOptions
{
    public bool IsUninstallMode { get; init; }
    public bool IsSilentUpdate { get; init; }
    public bool VerifyUiAndExit { get; init; }
    public int WaitForPid { get; init; }
    public string? CustomInstallDir { get; init; }

    public static InstallerLaunchOptions Parse(string[] args)
    {
        bool uninstall = false;
        bool silentUpdate = false;
        bool verifyUi = false;
        int waitPid = 0;
        string? installDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
                uninstall = true;
            else if (a.Equals("--silent-update", StringComparison.OrdinalIgnoreCase))
                silentUpdate = true;
            else if (a.Equals("--verify-ui", StringComparison.OrdinalIgnoreCase))
                verifyUi = true;
            else if (a.Equals("--wait-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                int.TryParse(args[++i], out waitPid);
            else if (a.Equals("--install-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                installDir = args[++i];
        }

        // Also automatically enter uninstall mode when invoked as Uninstall.exe
        var exeName = Path.GetFileName(Environment.ProcessPath ?? "");
        if (exeName.Contains("uninstall", StringComparison.OrdinalIgnoreCase))
            uninstall = true;

        return new InstallerLaunchOptions
        {
            IsUninstallMode = uninstall,
            IsSilentUpdate = silentUpdate,
            VerifyUiAndExit = verifyUi,
            WaitForPid = waitPid,
            CustomInstallDir = installDir
        };
    }
}