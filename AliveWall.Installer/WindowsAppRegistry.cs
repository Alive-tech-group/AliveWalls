using System.IO;
using Microsoft.Win32;

namespace AliveWall.Installer;

/// <summary>
/// Registers and unregisters AliveWall in Windows Settings -> Apps -> Installed Apps
/// (per-user HKCU Uninstall key, requiring no UAC prompt) and optional Windows startup.
/// </summary>
public static class WindowsAppRegistry
{
    private const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AliveWall";
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "AliveWall";

    public static string? GetInstalledDirectory()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallSubKey, writable: false);
            var loc = key?.GetValue("InstallLocation")?.ToString();
            return string.IsNullOrWhiteSpace(loc) ? null : loc;
        }
        catch
        {
            return null;
        }
    }

    public static string? GetInstalledVersion()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallSubKey, writable: false);
            return key?.GetValue("DisplayVersion")?.ToString();
        }
        catch
        {
            return null;
        }
    }

    public static void RegisterInstallation(string installDir, string appExePath, string uninstallerPath, string iconPath, string version, long installedSizeBytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallSubKey);
        if (key is null) return;

        int sizeKb = (int)Math.Max(1024, installedSizeBytes / 1024);
        key.SetValue("DisplayName", AppName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", version, RegistryValueKind.String);
        key.SetValue("Publisher", "Mas_7er (Alive Tech Group)", RegistryValueKind.String);
        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
        key.SetValue("DisplayIcon", File.Exists(iconPath) ? iconPath : appExePath, RegistryValueKind.String);
        key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --install-dir \"{installDir}\"", RegistryValueKind.String);
        key.SetValue("URLInfoAbout", "https://github.com/Alive-tech-group/AliveWalls", RegistryValueKind.String);
        key.SetValue("HelpLink", "https://t.me/mas_7er", RegistryValueKind.String);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
        key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void UnregisterInstallation()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallSubKey, throwOnMissingSubKey: false); } catch { }
        SetRunAtStartup(enabled: false, appExePath: "");
    }

    public static void SetRunAtStartup(bool enabled, string appExePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunSubKey);
            if (key is null) return;

            if (enabled && !string.IsNullOrWhiteSpace(appExePath))
                key.SetValue(AppName, $"\"{appExePath}\" --minimized", RegistryValueKind.String);
            else
                key.DeleteValue(AppName, throwOnMissingValue: false);
        }
        catch { }
    }
}