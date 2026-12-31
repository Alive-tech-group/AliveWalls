using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace AliveWall.Installer;

public sealed record InstallRequest(
    string InstallDirectory,
    bool CreateDesktopShortcut,
    bool CreateStartMenuShortcut,
    bool StartWithWindows,
    bool LaunchAfterInstall);

public sealed record ProgressUpdate(double Percent, string Title, string Detail);

/// <summary>
/// Handles payload extraction, clean in-place upgrades, Windows shell registration,
/// and clean uninstallation for AliveWall.
/// </summary>
public static class InstallOperations
{
    public const string AppVersion = "1.0.11";
    private const string PayloadSuffix = "AliveWallPayload.zip";

    public static string DefaultInstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "AliveWall");

    public static string UserAppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AliveWall");

    public static bool HasEmbeddedPayload()
    {
        var asm = Assembly.GetExecutingAssembly();
        return asm.GetManifestResourceNames()
            .Any(n => n.EndsWith(PayloadSuffix, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task InstallAsync(
        InstallRequest req,
        int waitForPid,
        IProgress<ProgressUpdate> progress,
        CancellationToken ct = default)
    {
        string installDir = Path.GetFullPath(req.InstallDirectory);
        string appExePath = Path.Combine(installDir, "AliveWall.exe");
        string uninstallerPath = Path.Combine(installDir, "Uninstall.exe");
        string iconPath = Path.Combine(installDir, "Assets", "AliveWall.ico");

        progress.Report(new ProgressUpdate(5, "Preparing installation...", "Checking for running AliveWall instances"));
        await WaitForRunningAppToCloseAsync(appExePath, waitForPid, ct);

        Directory.CreateDirectory(installDir);

        // Extract embedded payload ZIP cleanly with per-file progress
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(PayloadSuffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Installer payload archive is missing from this build.");

        long totalBytesExtracted = 0;

        await Task.Run(() =>
        {
            using var stream = asm.GetManifestResourceStream(resName)
                ?? throw new InvalidOperationException("Unable to read embedded installer payload.");
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            int totalEntries = Math.Max(1, archive.Entries.Count);
            int processed = 0;

            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                processed++;

                if (string.IsNullOrEmpty(entry.Name))
                    continue;

                string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                string destPath = Path.GetFullPath(Path.Combine(installDir, relative));
                if (!destPath.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                    continue;

                var destParent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destParent))
                    Directory.CreateDirectory(destParent);

                ExtractEntryWithRetry(entry, destPath);
                totalBytesExtracted += entry.Length;

                if (processed % 8 == 0 || processed == totalEntries)
                {
                    double pct = 10.0 + (72.0 * processed / totalEntries);
                    progress.Report(new ProgressUpdate(pct, "Installing AliveWall files...", $"Extracting {entry.Name} ({processed}/{totalEntries})"));
                }
            }
        }, ct);

        progress.Report(new ProgressUpdate(86, "Creating shortcuts...", "Adding Start Menu and Desktop shortcuts"));
        if (!File.Exists(iconPath))
            iconPath = appExePath;

        if (req.CreateStartMenuShortcut)
        {
            ShortcutHelper.CreateShortcut(
                ShortcutHelper.StartMenuShortcutPath,
                appExePath,
                "",
                installDir,
                iconPath,
                "AliveWall — Dynamic Wallpaper Environment");

            if (File.Exists(uninstallerPath))
            {
                ShortcutHelper.CreateShortcut(
                    ShortcutHelper.StartMenuUninstallShortcutPath,
                    uninstallerPath,
                    $"--uninstall --install-dir \"{installDir}\"",
                    installDir,
                    iconPath,
                    "Uninstall AliveWall");
            }
        }

        if (req.CreateDesktopShortcut)
        {
            ShortcutHelper.CreateShortcut(
                ShortcutHelper.DesktopShortcutPath,
                appExePath,
                "",
                installDir,
                iconPath,
                "AliveWall — Dynamic Wallpaper Environment");
        }

        progress.Report(new ProgressUpdate(94, "Registering with Windows...", "Adding AliveWall to Installed Apps"));
        WindowsAppRegistry.RegisterInstallation(
            installDir,
            appExePath,
            File.Exists(uninstallerPath) ? uninstallerPath : appExePath,
            iconPath,
            AppVersion,
            totalBytesExtracted);

        WindowsAppRegistry.SetRunAtStartup(req.StartWithWindows, appExePath);

        progress.Report(new ProgressUpdate(100, "Installation complete!", $"AliveWall v{AppVersion} is ready to launch."));
    }

    public static async Task UninstallAsync(
        string installDir,
        bool removeUserData,
        IProgress<ProgressUpdate> progress,
        CancellationToken ct = default)
    {
        string fullInstallDir = Path.GetFullPath(installDir);
        string appExePath = Path.Combine(fullInstallDir, "AliveWall.exe");

        progress.Report(new ProgressUpdate(15, "Closing AliveWall...", "Waiting for wallpaper engine to exit cleanly"));
        await WaitForRunningAppToCloseAsync(appExePath, 0, ct);

        progress.Report(new ProgressUpdate(40, "Removing shortcuts & registration...", "Cleaning Start Menu, Desktop, and Windows Apps list"));
        ShortcutHelper.RemoveAllShortcuts();
        WindowsAppRegistry.UnregisterInstallation();

        if (removeUserData && Directory.Exists(UserAppDataDirectory))
        {
            progress.Report(new ProgressUpdate(62, "Removing user settings & library...", UserAppDataDirectory));
            await Task.Run(() => TryDeleteDirectoryContents(UserAppDataDirectory, skipPath: null), ct);
            try { Directory.Delete(UserAppDataDirectory, recursive: true); } catch { }
        }

        progress.Report(new ProgressUpdate(82, "Removing program files...", fullInstallDir));
        string currentExe = Environment.ProcessPath ?? "";
        await Task.Run(() =>
        {
            if (Directory.Exists(fullInstallDir))
                TryDeleteDirectoryContents(fullInstallDir, skipPath: currentExe);
        }, ct);

        progress.Report(new ProgressUpdate(100, "AliveWall uninstalled", "All application files and shortcuts have been removed."));
    }

    public static void LaunchInstalledApp(string installDir)
    {
        var appExe = Path.Combine(installDir, "AliveWall.exe");
        if (!File.Exists(appExe)) return;

        Process.Start(new ProcessStartInfo
        {
            FileName = appExe,
            WorkingDirectory = installDir,
            UseShellExecute = true
        });
    }

    public static void ScheduleRemainingFolderCleanup(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
            return;

        // Only allow cleanup inside safe AliveWall directories
        if (!Path.GetFileName(installDir.TrimEnd('\\', '/')).Contains("AliveWall", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c ping 127.0.0.1 -n 3 >NUL & rmdir /s /q \"{installDir}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }

    private static async Task WaitForRunningAppToCloseAsync(string appExePath, int waitForPid, CancellationToken ct)
    {
        if (waitForPid > 0)
        {
            try
            {
                using var proc = Process.GetProcessById(waitForPid);
                await Task.Run(() => proc.WaitForExit(6000), ct);
            }
            catch { }
        }

        // Politely ask any running AliveWall instance to exit via its IPC --exit command
        var running = Process.GetProcessesByName("AliveWall")
            .Concat(Process.GetProcessesByName("AliveWall.App"))
            .ToList();

        if (running.Count == 0) return;

        if (File.Exists(appExePath))
        {
            try
            {
                using var exitCaller = Process.Start(new ProcessStartInfo
                {
                    FileName = appExePath,
                    Arguments = "--exit",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch { }
        }

        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(300, ct);
            var still = Process.GetProcessesByName("AliveWall")
                .Concat(Process.GetProcessesByName("AliveWall.App"))
                .ToList();
            foreach (var p in still) p.Dispose();
            if (still.Count == 0) break;
        }

        foreach (var p in running) p.Dispose();
    }

    private static void ExtractEntryWithRetry(ZipArchiveEntry entry, string destPath)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                entry.ExtractToFile(destPath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static void TryDeleteDirectoryContents(string dir, string? skipPath)
    {
        string? skipFull = string.IsNullOrWhiteSpace(skipPath) ? null : Path.GetFullPath(skipPath);
        string? skipDir = skipFull is null ? null : Path.GetDirectoryName(skipFull);

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                var full = Path.GetFullPath(file);
                if (skipFull is not null && string.Equals(full, skipFull, StringComparison.OrdinalIgnoreCase))
                    continue;
                // Keep shared runtime DLLs next to Uninstall.exe until the final rmdir on exit
                if (skipDir is not null &&
                    string.Equals(Path.GetDirectoryName(full), skipDir, StringComparison.OrdinalIgnoreCase) &&
                    (full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
                    continue;

                File.Delete(full);
            }
            catch { }
        }

        foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(s => s.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(sub).Any())
                    Directory.Delete(sub);
            }
            catch { }
        }
    }
}