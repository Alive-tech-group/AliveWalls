using System.IO.Compression;
using System.Reflection;

namespace AliveWall.Core.Services;

/// <summary>
/// Resolves AliveWall's Assets directory seamlessly in both unpacked dev builds
/// (Assets/ next to exe) and standalone single-file releases (extracting the embedded
/// AliveWallAssets.bundle ZIP once per version into %LocalAppData%\AliveWall\BundledAssets).
/// </summary>
public static class AssetsDirectoryResolver
{
    private const string BundleSuffix = "AliveWallAssets.bundle";
    private static readonly object _sync = new();

    public static string AssetsRoot { get; private set; } = Path.Combine(AppContext.BaseDirectory, "Assets");

    public static string EnsureAssetsExtracted(Assembly resourceAssembly, string appDataDirectory, string appVersion)
    {
        lock (_sync)
        {
            var localAssets = Path.Combine(AppContext.BaseDirectory, "Assets");
            if (Directory.Exists(Path.Combine(localAssets, "BuiltInWallpapers")))
            {
                AssetsRoot = localAssets;
                return AssetsRoot;
            }

            string safeVer = string.IsNullOrWhiteSpace(appVersion)
                ? "1.0.0"
                : string.Concat(appVersion.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));

            var targetDir = Path.Combine(appDataDirectory, "BundledAssets", "v" + safeVer);
            var marker = Path.Combine(targetDir, ".extracted");

            if (File.Exists(marker) && Directory.Exists(Path.Combine(targetDir, "BuiltInWallpapers")))
            {
                AssetsRoot = targetDir;
                return AssetsRoot;
            }

            var resName = resourceAssembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(BundleSuffix, StringComparison.OrdinalIgnoreCase));

            if (resName is null)
            {
                AssetsRoot = localAssets;
                return AssetsRoot;
            }

            var stagingDir = targetDir + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            Directory.CreateDirectory(stagingDir);

            try
            {
                using var stream = resourceAssembly.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                    archive.ExtractToDirectory(stagingDir, overwriteFiles: true);
                    File.WriteAllText(Path.Combine(stagingDir, ".extracted"), DateTime.UtcNow.ToString("O"));

                    if (Directory.Exists(targetDir))
                    {
                        try { Directory.Delete(targetDir, recursive: true); } catch { }
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(targetDir)!);
                    Directory.Move(stagingDir, targetDir);
                    AssetsRoot = targetDir;
                    return AssetsRoot;
                }
            }
            catch
            {
                try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
            }

            AssetsRoot = localAssets;
            return AssetsRoot;
        }
    }
}