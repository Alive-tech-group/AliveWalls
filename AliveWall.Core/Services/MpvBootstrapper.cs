using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace AliveWall.Core.Services;

public sealed class MpvBootstrapper
{
    private readonly SettingsService _settings;

    public MpvBootstrapper(SettingsService settings)
    {
        _settings = settings;
    }

    public string? FindMpvExecutable()
    {
        // 1. Bundled alongside app executable
        var baseDir = AppContext.BaseDirectory;
        var bundled = Path.Combine(baseDir, "Assets", "Plugins", "mpv", "mpv.exe");
        if (File.Exists(bundled)) return bundled;

        // 2. Downloaded into LocalAppData
        var downloaded = Path.Combine(_settings.AppDataDirectory, "plugins", "mpv", "mpv.exe");
        if (File.Exists(downloaded)) return downloaded;

        // 3. System PATH
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "mpv.exe");
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public bool IsInstalled => FindMpvExecutable() is not null;

    public async Task<string> DownloadLatestAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        progress?.Report("Checking latest open-source mpv release...");
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AliveWall/1.0");

        var json = await http.GetStringAsync(
            "https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest",
            ct);

        using var doc = JsonDocument.Parse(json);
        var assets = doc.RootElement.GetProperty("assets");

        string? downloadUrl = null;
        string? assetName = null;

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (name.StartsWith("mpv-x86_64-", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("v3", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("dev", StringComparison.OrdinalIgnoreCase))
            {
                downloadUrl = asset.GetProperty("browser_download_url").GetString();
                assetName = name;
                break;
            }
        }

        if (string.IsNullOrEmpty(downloadUrl) || string.IsNullOrEmpty(assetName))
            throw new InvalidOperationException("No compatible mpv x64 archive was found in the latest release.");

        var tempDir = Path.Combine(Path.GetTempPath(), "AliveWall-mpv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var archivePath = Path.Combine(tempDir, assetName);
            progress?.Report($"Downloading {assetName}...");
            using (var resp = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(archivePath);
                await src.CopyToAsync(dst, ct);
            }

            var extractDir = Path.Combine(tempDir, "extract");
            Directory.CreateDirectory(extractDir);
            progress?.Report("Extracting mpv...");

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "tar.exe",
                Arguments = $"-xf \"{archivePath}\" -C \"{extractDir}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to launch tar.exe to extract mpv.");
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"tar.exe failed with exit code {proc.ExitCode}.");

            var foundExe = Directory.EnumerateFiles(extractDir, "mpv.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new FileNotFoundException("mpv.exe was not found inside the downloaded archive.");

            var targetDir = Path.Combine(_settings.AppDataDirectory, "plugins", "mpv");
            Directory.CreateDirectory(targetDir);

            var srcDir = Path.GetDirectoryName(foundExe)!;
            File.Copy(foundExe, Path.Combine(targetDir, "mpv.exe"), overwrite: true);
            foreach (var dll in Directory.EnumerateFiles(srcDir, "*.dll"))
            {
                File.Copy(dll, Path.Combine(targetDir, Path.GetFileName(dll)), overwrite: true);
            }

            progress?.Report("mpv installed successfully!");
            return Path.Combine(targetDir, "mpv.exe");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
