using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using AliveWall.Core.Native;
using Microsoft.Win32;

namespace AliveWall.Core.Services;

/// <summary>
/// Dynamically updates AliveWall's Start Menu, Desktop, Pinned Taskbar shortcuts,
/// and Windows Installed Apps icon so the accent-tinted vector icon stays in sync
/// everywhere in Windows 11 (not just the running window/tray).
/// </summary>
public sealed class ShortcutIconSyncService
{
    private readonly string _iconsDirectory;
    private readonly object _sync = new();
    private long _version;
    private string? _lastHex;

    public ShortcutIconSyncService(string appDataDirectory)
    {
        _iconsDirectory = Path.Combine(appDataDirectory, "Icons");
    }

    public void ScheduleShortcutIconUpdate(byte[] icoBytes, Color accent)
    {
        if (icoBytes is null || icoBytes.Length < 22)
            return;

        string hex = $"{accent.R:X2}{accent.G:X2}{accent.B:X2}";
        lock (_sync)
        {
            if (string.Equals(_lastHex, hex, StringComparison.OrdinalIgnoreCase))
                return;
            _lastHex = hex;
        }

        long ver = Interlocked.Increment(ref _version);

        _ = Task.Run(async () =>
        {
            // Small debounce so rapid wallpaper browsing doesn't churn shell shortcuts
            await Task.Delay(350);
            if (ver != Volatile.Read(ref _version))
                return;

            try
            {
                ApplyShortcutIcon(icoBytes, hex);
            }
            catch
            {
                // Never fail wallpaper switching on shell shortcut update errors
            }
        });
    }

    public void ApplyShortcutIcon(byte[] icoBytes, string hexTag, bool updateShellShortcuts = true)
    {
        Directory.CreateDirectory(_iconsDirectory);

        string icoFileName = $"alivewall-{hexTag}.ico";
        string icoPath = Path.Combine(_iconsDirectory, icoFileName);

        var tmpPath = icoPath + ".tmp";
        File.WriteAllBytes(tmpPath, icoBytes);
        File.Move(tmpPath, icoPath, overwrite: true);

        if (updateShellShortcuts)
        {
            string iconLocation = $"{icoPath},0";
            var updatedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var lnkPath in EnumerateAliveWallShortcuts())
            {
                if (TryUpdateShortcutIcon(lnkPath, iconLocation))
                {
                    Win32.SHChangeNotify(Win32.SHCNE_UPDATEITEM, Win32.SHCNF_PATHW, lnkPath, IntPtr.Zero);
                    var parentDir = Path.GetDirectoryName(lnkPath);
                    if (!string.IsNullOrEmpty(parentDir))
                        updatedDirs.Add(parentDir);
                }
            }

            foreach (var dir in updatedDirs)
                Win32.SHChangeNotify(Win32.SHCNE_UPDATEDIR, Win32.SHCNF_PATHW, dir, IntPtr.Zero);

            // Keep Windows Settings -> Installed Apps DisplayIcon synced if AliveWall is installed
            TryUpdateUninstallDisplayIcon(icoPath);
        }

        // Prune older dynamic icon files (keep the latest 2 so Explorer never misses a cache read)
        CleanupOldIcons(icoFileName);
    }

    public static IEnumerable<string> EnumerateAliveWallShortcuts()
    {
        string startMenuPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            "Programs");

        string[] candidates =
        [
            Path.Combine(startMenuPrograms, "AliveWall", "AliveWall.lnk"),
            Path.Combine(startMenuPrograms, "AliveWall.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AliveWall.lnk"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar", "AliveWall.lnk"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "StartMenu", "AliveWall.lnk")
        ];

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                yield return path;
        }
    }

    private static bool TryUpdateShortcutIcon(string shortcutPath, string iconLocation)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return false;

        object? shell = Activator.CreateInstance(shellType);
        if (shell is null) return false;

        try
        {
            object? shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                [shortcutPath]);

            if (shortcut is null) return false;

            var scType = shortcut.GetType();
            string? currentLoc = scType.InvokeMember("IconLocation", BindingFlags.GetProperty, null, shortcut, null) as string;
            if (string.Equals(currentLoc, iconLocation, StringComparison.OrdinalIgnoreCase))
                return false;

            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, [iconLocation]);
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (Marshal.IsComObject(shell))
                Marshal.ReleaseComObject(shell);
        }
    }

    private static void TryUpdateUninstallDisplayIcon(string icoPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\AliveWall", writable: true);
            if (key is not null)
                key.SetValue("DisplayIcon", icoPath, RegistryValueKind.String);
        }
        catch { }
    }

    private void CleanupOldIcons(string currentFileName)
    {
        try
        {
            var oldFiles = Directory.EnumerateFiles(_iconsDirectory, "alivewall-*.ico")
                .Where(f => !string.Equals(Path.GetFileName(f), currentFileName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Skip(1)
                .ToList();

            foreach (var f in oldFiles)
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch { }
    }
}