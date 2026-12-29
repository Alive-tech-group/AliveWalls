using System.IO;
using System.Reflection;

namespace AliveWall.Installer;

/// <summary>
/// Creates and removes standard Windows Start Menu and Desktop shortcuts (.lnk)
/// using the built-in Windows Script Host Shell COM automation interface.
/// </summary>
public static class ShortcutHelper
{
    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AliveWall.lnk");

    public static string StartMenuFolderPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "AliveWall");

    public static string StartMenuShortcutPath =>
        Path.Combine(StartMenuFolderPath, "AliveWall.lnk");

    public static string StartMenuUninstallShortcutPath =>
        Path.Combine(StartMenuFolderPath, "Uninstall AliveWall.lnk");

    public static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string workingDir, string iconPath, string description)
    {
        var dir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;

        object? shell = Activator.CreateInstance(shellType);
        if (shell is null) return;

        try
        {
            object? shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                [shortcutPath]);

            if (shortcut is null) return;

            var scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, [targetPath]);
            scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, [arguments]);
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, [workingDir]);
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, [description]);
            if (File.Exists(iconPath))
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, [iconPath]);
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (System.Runtime.InteropServices.Marshal.IsComObject(shell))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }

    public static void RemoveAllShortcuts()
    {
        try { if (File.Exists(DesktopShortcutPath)) File.Delete(DesktopShortcutPath); } catch { }
        try { if (Directory.Exists(StartMenuFolderPath)) Directory.Delete(StartMenuFolderPath, recursive: true); } catch { }
    }
}