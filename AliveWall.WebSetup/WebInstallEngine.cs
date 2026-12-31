using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace AliveWall.WebSetup
{
    internal sealed class ReleasePackageInfo
    {
        public string Version { get; set; } = "1.0.9";
        public string Sha256 { get; set; } = "";
        public string DownloadUrl { get; set; } = WebInstallEngine.DefaultAppPackageUrl;
        public string Notes { get; set; } = "";
    }

    internal sealed class SetupRequest
    {
        public string InstallDirectory { get; set; }
        public bool CreateDesktopShortcut { get; set; }
        public bool CreateStartMenuShortcut { get; set; }
        public bool StartWithWindows { get; set; }
        public bool LaunchAfterInstall { get; set; }
    }

    internal sealed class SetupProgress
    {
        public double Percent { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
    }

    internal static class WebInstallEngine
    {
        public const string DefaultVersion = "1.0.13";
        public const string RepositoryUrl = "https://github.com/Alive-tech-group/AliveWalls";
        public const string TelegramUrl = "https://t.me/mas_7er";
        public const string ReleasesManifestRawUrl = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/releases.txt";
        public const string ReleasesManifestAssetUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/releases.txt";
        public const string DefaultAppPackageUrl = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-App.zip";

        private const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AliveWall";
        private const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "AliveWall";

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // TLS 1.2 + TLS 1.3 when available
            }
            catch
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }

            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall-WebSetup/1.0 (+https://github.com/Alive-tech-group/AliveWalls)");
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            return client;
        }

        public static string DefaultInstallDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

        public static string UserAppDataDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

        public static string DesktopShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

        public static string StartMenuShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName, AppName + ".lnk");

        public static string GetInstalledDirectory()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegPath))
                {
                    var dir = key?.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                        return dir;
                }
            }
            catch { }

            if (File.Exists(Path.Combine(DefaultInstallDirectory, "AliveWall.exe")))
                return DefaultInstallDirectory;

            return null;
        }

        public static async Task<ReleasePackageInfo> FetchLatestAppPackageAsync(CancellationToken ct = default)
        {
            string manifestText = null;
            long bust = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Prefer Stable release asset FIRST (atomically in sync with AliveWall-App.zip, no 5-min Fastly cache lag)
            foreach (var baseUrl in new[] { ReleasesManifestAssetUrl, ReleasesManifestRawUrl })
            {
                try
                {
                    using (var resp = await Http.GetAsync(baseUrl + "?t=" + bust, ct))
                    {
                        if (resp.IsSuccessStatusCode)
                        {
                            manifestText = await resp.Content.ReadAsStringAsync();
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(manifestText))
                throw new InvalidOperationException("Could not connect to GitHub to fetch the latest AliveWall release manifest. Please check your internet connection.");

            var parsed = ParseLatestAppPackage(manifestText);
            if (parsed == null)
                throw new InvalidOperationException("No valid AliveWall-App.zip package entry was found in GitHub releases.txt.");

            return parsed;
        }

        public static ReleasePackageInfo ParseLatestAppPackage(string manifestText)
        {
            var candidates = new List<(Version Ver, ReleasePackageInfo Info)>();
            using (var reader = new StringReader(manifestText))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var trimmed = line.Trim();
                    if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#")) continue;

                    var parts = trimmed.Split('|').Select(p => p.Trim()).ToArray();
                    if (parts.Length < 4) continue;

                    var fileName = parts[2];
                    if (!fileName.Equals("AliveWall-App.zip", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var sha = parts[1].ToUpperInvariant();
                    if (sha.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
                        sha = sha.Substring(7).Trim();
                    if (!Regex.IsMatch(sha, "^[0-9A-F]{64}$")) continue;

                    var rawVer = parts[0].TrimStart('v', 'V');
                    if (!Version.TryParse(rawVer, out var parsedVer)) continue;

                    candidates.Add((parsedVer, new ReleasePackageInfo
                    {
                        Version = rawVer,
                        Sha256 = sha,
                        DownloadUrl = parts[3],
                        Notes = parts.Length >= 5 ? parts[4] : ""
                    }));
                }
            }

            return candidates
                .OrderByDescending(c => c.Ver)
                .Select(c => c.Info)
                .FirstOrDefault();
        }

        public static async Task<ReleasePackageInfo> DownloadVerifyAndInstallAsync(
            SetupRequest req,
            int waitForPid,
            IProgress<SetupProgress> progress,
            CancellationToken ct = default)
        {
            string installDir = Path.GetFullPath(req.InstallDirectory);
            string tempZip = Path.Combine(Path.GetTempPath(), $"AliveWall-App-{Guid.NewGuid():N}.zip");

            try
            {
                // 1. Resolve latest release package + SHA-256 from GitHub releases.txt
                progress?.Report(new SetupProgress
                {
                    Percent = 2,
                    Title = "Connecting to GitHub...",
                    Detail = "Checking latest AliveWall version & SHA-256 checksum..."
                });
                var pkg = await FetchLatestAppPackageAsync(ct);

                // 2. Download AliveWall-App.zip with live MB progress
                string url = pkg.DownloadUrl + (pkg.DownloadUrl.Contains("?") ? "&t=" : "?t=") + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                progress?.Report(new SetupProgress
                {
                    Percent = 5,
                    Title = $"Downloading AliveWall v{pkg.Version}...",
                    Detail = "Starting secure HTTPS download from GitHub..."
                });

                using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException($"Download failed with HTTP {(int)resp.StatusCode} from GitHub.");

                    long totalBytes = resp.Content.Headers.ContentLength ?? -1;
                    using (var src = await resp.Content.ReadAsStreamAsync())
                    using (var dst = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        byte[] buffer = new byte[65536];
                        long received = 0;
                        int read;
                        while ((read = await src.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                        {
                            await dst.WriteAsync(buffer, 0, read, ct);
                            received += read;

                            double dlRatio = totalBytes > 0 ? Math.Min(1.0, (double)received / totalBytes) : 0.5;
                            double overallPct = 5.0 + dlRatio * 65.0; // 5% -> 70%
                            string detail = totalBytes > 0
                                ? string.Format(
                                    CultureInfo.InvariantCulture,
                                    "Downloading... {0:0.0} / {1:0.0} MB ({2:0}%)",
                                    received / 1048576.0,
                                    totalBytes / 1048576.0,
                                    dlRatio * 100.0)
                                : string.Format(
                                    CultureInfo.InvariantCulture,
                                    "Downloading... {0:0.0} MB",
                                    received / 1048576.0);

                            progress?.Report(new SetupProgress
                            {
                                Percent = overallPct,
                                Title = $"Downloading AliveWall v{pkg.Version}...",
                                Detail = detail
                            });
                        }
                    }
                }

                // 3. Strict SHA-256 verification before touching disk
                progress?.Report(new SetupProgress
                {
                    Percent = 73,
                    Title = "Verifying Integrity...",
                    Detail = "Checking SHA-256 checksum against GitHub releases.txt..."
                });

                string actualSha = await Task.Run(() => ComputeSha256(tempZip), ct);
                if (!string.Equals(actualSha, pkg.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"SECURITY WARNING: SHA-256 checksum mismatch! Installation was blocked.\nExpected: {pkg.Sha256}\nActual:   {actualSha}");
                }

                // 4. Close any running AliveWall instance cleanly
                progress?.Report(new SetupProgress
                {
                    Percent = 77,
                    Title = "Preparing Installation...",
                    Detail = "Closing running AliveWall processes if any..."
                });
                await CloseRunningAliveWallAsync(waitForPid, ct);

                // 5. Extract verified AliveWall-App.zip into installDir
                Directory.CreateDirectory(installDir);
                progress?.Report(new SetupProgress
                {
                    Percent = 80,
                    Title = $"Installing AliveWall v{pkg.Version}...",
                    Detail = "Extracting application files..."
                });

                await Task.Run(() =>
                {
                    using (var archive = ZipFile.OpenRead(tempZip))
                    {
                        int total = Math.Max(1, archive.Entries.Count);
                        int done = 0;
                        foreach (var entry in archive.Entries)
                        {
                            ct.ThrowIfCancellationRequested();
                            done++;
                            if (string.IsNullOrEmpty(entry.Name)) continue;

                            var rel = entry.FullName.Replace('/', '\\');
                            if (rel.Contains("..")) continue;

                            var dest = Path.Combine(installDir, rel);
                            var parent = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                            for (int retry = 0; retry < 8; retry++)
                            {
                                try
                                {
                                    entry.ExtractToFile(dest, overwrite: true);
                                    break;
                                }
                                catch when (retry < 7)
                                {
                                    Thread.Sleep(250);
                                }
                            }

                            if (done % 15 == 0 || done == total)
                            {
                                double pct = 80.0 + ((double)done / total) * 14.0;
                                progress?.Report(new SetupProgress
                                {
                                    Percent = pct,
                                    Title = $"Installing AliveWall v{pkg.Version}...",
                                    Detail = $"Extracting files ({done} / {total})..."
                                });
                            }
                        }
                    }
                }, ct);

                // 6. Shortcuts, Startup & Windows Installed Apps registration
                progress?.Report(new SetupProgress
                {
                    Percent = 96,
                    Title = "Finishing Setup...",
                    Detail = "Creating shortcuts and registering AliveWall with Windows..."
                });

                string exePath = Path.Combine(installDir, "AliveWall.exe");
                string uninstPath = Path.Combine(installDir, "Uninstall.exe");
                string iconPath = Path.Combine(installDir, "Assets", "AliveWall.ico");
                if (!File.Exists(iconPath)) iconPath = exePath;

                if (req.CreateDesktopShortcut)
                    CreateShortcut(DesktopShortcutPath, exePath, installDir, "AliveWall — Dynamic Wallpaper Engine", iconPath);

                if (req.CreateStartMenuShortcut)
                {
                    var smDir = Path.GetDirectoryName(StartMenuShortcutPath);
                    if (!string.IsNullOrEmpty(smDir)) Directory.CreateDirectory(smDir);
                    CreateShortcut(StartMenuShortcutPath, exePath, installDir, "AliveWall — Dynamic Wallpaper Engine", iconPath);
                }

                SetRunAtStartup(req.StartWithWindows, exePath);
                RegisterUninstallEntry(installDir, exePath, uninstPath, iconPath, pkg.Version);

                progress?.Report(new SetupProgress
                {
                    Percent = 100,
                    Title = "AliveWall is Ready!",
                    Detail = $"AliveWall v{pkg.Version} installed cleanly."
                });

                return pkg;
            }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            }
        }

        public static void LaunchInstalledApp(string installDir)
        {
            string exePath = Path.Combine(installDir, "AliveWall.exe");
            if (File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = installDir,
                    UseShellExecute = true
                });
            }
        }

        private static string ComputeSha256(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToUpperInvariant();
            }
        }

        private static async Task CloseRunningAliveWallAsync(int waitForPid, CancellationToken ct)
        {
            if (waitForPid > 0)
            {
                for (int i = 0; i < 30; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var p = Process.GetProcessById(waitForPid);
                        if (p.HasExited) break;
                    }
                    catch { break; }
                    await Task.Delay(250, ct);
                }
            }

            foreach (var name in new[] { "AliveWall", "AliveWall.App" })
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.CloseMainWindow();
                            if (!proc.WaitForExit(1800))
                                proc.Kill();
                        }
                    }
                    catch { }
                    finally { proc.Dispose(); }
                }
            }

            await Task.Delay(350, ct);
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description, string iconPath)
        {
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                shortcut.TargetPath = targetPath;
                shortcut.WorkingDirectory = workingDir;
                shortcut.Description = description;
                shortcut.IconLocation = $"{iconPath},0";
                shortcut.Save();
            }
            catch { }
        }

        private static void SetRunAtStartup(bool enable, string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegPath, writable: true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue(AppName, $"\"{exePath}\" --minimized");
                    else
                        key.DeleteValue(AppName, throwOnMissingValue: false);
                }
            }
            catch { }
        }

        private static void RegisterUninstallEntry(string installDir, string exePath, string uninstPath, string iconPath, string version)
        {
            try
            {
                long sizeKb = 0;
                try
                {
                    sizeKb = Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories)
                        .Sum(f => new FileInfo(f).Length) / 1024;
                }
                catch { }

                using (var key = Registry.CurrentUser.CreateSubKey(UninstallRegPath))
                {
                    if (key == null) return;
                    key.SetValue("DisplayName", AppName);
                    key.SetValue("DisplayVersion", version);
                    key.SetValue("Publisher", "Alive Tech Group (Mas_7er)");
                    key.SetValue("DisplayIcon", $"{iconPath},0");
                    key.SetValue("InstallLocation", installDir);
                    key.SetValue("UninstallString", $"\"{uninstPath}\" --uninstall");
                    key.SetValue("QuietUninstallString", $"\"{uninstPath}\" --uninstall");
                    key.SetValue("URLInfoAbout", RepositoryUrl);
                    key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, Math.Max(1024, sizeKb)), RegistryValueKind.DWord);
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                }
            }
            catch { }
        }
    }
}
