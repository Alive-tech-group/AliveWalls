using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using AliveWall.Core.Models;

namespace AliveWall.Core.Services;

public sealed partial class WallpaperImporterService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".m4v", ".flv" };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp" };

    private static readonly HashSet<string> GifExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".gif", ".webp", ".apng" };

    private readonly SettingsService _settings;
    private readonly WallpaperLibraryService _library;
    private readonly MpvBootstrapper _mpv;

    public WallpaperImporterService(SettingsService settings, WallpaperLibraryService library, MpvBootstrapper mpv)
    {
        _settings = settings;
        _library = library;
        _mpv = mpv;
    }

    public async Task<WallpaperItem> ImportFileAsync(string filePath, bool asDepthPhoto = false, string? customTitle = null, string? category = null)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("File not found.", filePath);

        var ext = Path.GetExtension(filePath);
        var title = string.IsNullOrWhiteSpace(customTitle)
            ? Path.GetFileNameWithoutExtension(filePath)
            : customTitle.Trim();
        var chosenCategory = NormalizeChosenCategory(category);

        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return ImportZipPackage(filePath, chosenCategory);

        var id = "user-" + Guid.NewGuid().ToString("N")[..12];
        var folder = Path.Combine(_settings.GetLibraryDirectory(), id);
        Directory.CreateDirectory(folder);

        if (VideoExtensions.Contains(ext))
        {
            var fileName = "video" + ext.ToLowerInvariant();
            var dest = Path.Combine(folder, fileName);
            File.Copy(filePath, dest, overwrite: true);

            var thumbPath = Path.Combine(folder, "thumbnail.png");
            await TryGenerateVideoThumbnailAsync(dest, thumbPath);

            var info = new LivelyInfoModel
            {
                Id = id,
                Title = title,
                Author = "Imported Video",
                Desc = Path.GetFileName(filePath),
                Type = WallpaperType.Video.ToLivelyType(),
                FileName = fileName,
                Thumbnail = File.Exists(thumbPath) ? "thumbnail.png" : null,
                AccentHex = "#38D6C4"
            };
            SaveLivelyInfo(folder, info);
        }
        else if (GifExtensions.Contains(ext))
        {
            var fileName = "anim" + ext.ToLowerInvariant();
            var dest = Path.Combine(folder, fileName);
            File.Copy(filePath, dest, overwrite: true);

            var thumbPath = Path.Combine(folder, "thumbnail.png");
            TryGenerateImageThumbnail(dest, thumbPath);

            var info = new LivelyInfoModel
            {
                Id = id,
                Title = title,
                Author = "Imported Animation",
                Desc = Path.GetFileName(filePath),
                Type = WallpaperType.Gif.ToLivelyType(),
                FileName = fileName,
                Thumbnail = File.Exists(thumbPath) ? "thumbnail.png" : null,
                AccentHex = "#A78BFA"
            };
            SaveLivelyInfo(folder, info);
        }
        else if (ImageExtensions.Contains(ext))
        {
            var fileName = "photo" + ext.ToLowerInvariant();
            var dest = Path.Combine(folder, fileName);
            File.Copy(filePath, dest, overwrite: true);

            var thumbPath = Path.Combine(folder, "thumbnail.png");
            TryGenerateImageThumbnail(dest, thumbPath);

            if (asDepthPhoto)
            {
                var templatePath = Path.Combine(AssetsDirectoryResolver.AssetsRoot, "Templates", "depth-photo-viewer.html");
                var htmlPath = Path.Combine(folder, "index.html");
                if (File.Exists(templatePath))
                {
                    var html = File.ReadAllText(templatePath).Replace("__PHOTO_FILE__", fileName);
                    File.WriteAllText(htmlPath, html);
                }
                else
                {
                    File.WriteAllText(htmlPath, $"<html><body style='margin:0;background:#000'><img src='{fileName}' style='width:100vw;height:100vh;object-fit:cover'/></body></html>");
                }

                var props = new
                {
                    depthStrength = new { type = "slider", text = "3D Depth Strength", min = 0.0, max = 100.0, value = 45.0, step = 1.0 },
                    zoom = new { type = "slider", text = "Parallax Zoom", min = 1.0, max = 1.25, value = 1.06, step = 0.01 },
                    ambientMotion = new { type = "checkbox", text = "Gentle Breathing Motion", value = true },
                    ambientSpeed = new { type = "slider", text = "Motion Speed", min = 0.2, max = 3.0, value = 1.0, step = 0.1 },
                    vignette = new { type = "slider", text = "Edge Vignette", min = 0.0, max = 1.0, value = 0.25, step = 0.05 },
                    brightness = new { type = "slider", text = "Brightness", min = 0.5, max = 1.5, value = 1.0, step = 0.05 }
                };
                File.WriteAllText(Path.Combine(folder, "LivelyProperties.json"), JsonSerializer.Serialize(props, JsonOptions));

                SaveLivelyInfo(folder, new LivelyInfoModel
                {
                    Id = id,
                    Title = $"{title} (3D Depth)",
                    Author = "AliveWall Depth Studio",
                    Desc = "Interactive 3D parallax wallpaper generated from your photo.",
                    Type = WallpaperType.Web.ToLivelyType(),
                    FileName = "index.html",
                    Thumbnail = File.Exists(thumbPath) ? "thumbnail.png" : null,
                    Tags = ["depth-photo"],
                    AccentHex = "#5C76FF"
                });
            }
            else
            {
                SaveLivelyInfo(folder, new LivelyInfoModel
                {
                    Id = id,
                    Title = title,
                    Author = "Imported Photo",
                    Desc = Path.GetFileName(filePath),
                    Type = WallpaperType.Image.ToLivelyType(),
                    FileName = fileName,
                    Thumbnail = File.Exists(thumbPath) ? "thumbnail.png" : null,
                    AccentHex = "#60A5FA"
                });
            }
        }
        else if (ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase))
        {
            var srcDir = Path.GetDirectoryName(filePath)!;
            var entryName = Path.GetFileName(filePath);
            // Copy just the HTML file if in a big generic directory like Desktop/Downloads
            if (IsGenericUserFolder(srcDir))
            {
                File.Copy(filePath, Path.Combine(folder, entryName), overwrite: true);
            }
            else
            {
                WallpaperLibraryService.CopyDirectory(srcDir, folder, overwrite: true);
            }

            SaveLivelyInfo(folder, new LivelyInfoModel
            {
                Id = id,
                Title = title,
                Author = "Imported Web",
                Desc = entryName,
                Type = WallpaperType.Web.ToLivelyType(),
                FileName = entryName,
                Arguments = "--audio --system-information --system-nowplaying",
                AccentHex = "#5C76FF"
            });
        }
        else if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            SaveLivelyInfo(folder, new LivelyInfoModel
            {
                Id = id,
                Title = title,
                Author = "Application",
                Desc = Path.GetFileName(filePath),
                Type = WallpaperType.Application.ToLivelyType(),
                FileName = filePath,
                IsAbsolutePath = true,
                AccentHex = "#F59E0B"
            });
        }
        else
        {
            Directory.Delete(folder, true);
            throw new NotSupportedException($"Unsupported file type: {ext}");
        }

        if (!string.IsNullOrWhiteSpace(chosenCategory))
        {
            ApplyImportedCategory(folder, id, chosenCategory);
        }

        _library.Reload();
        return _library.FindById(id) ?? throw new InvalidOperationException("Failed to load imported wallpaper.");
    }

    public WallpaperItem ImportUrl(string rawUrl, string? customTitle = null, string? category = null)
    {
        var normalized = NormalizeWebUrl(rawUrl, out var friendlyTitle);
        var chosenCategory = NormalizeChosenCategory(category);
        var id = "url-" + Guid.NewGuid().ToString("N")[..12];
        var folder = Path.Combine(_settings.GetLibraryDirectory(), id);
        Directory.CreateDirectory(folder);

        SaveLivelyInfo(folder, new LivelyInfoModel
        {
            Id = id,
            Title = string.IsNullOrWhiteSpace(customTitle) ? friendlyTitle : customTitle.Trim(),
            Author = "Web URL",
            Desc = normalized,
            Category = chosenCategory,
            Type = WallpaperType.WebUrl.ToLivelyType(),
            FileName = normalized,
            IsAbsolutePath = true,
            Arguments = "--audio --system-information --system-nowplaying",
            AccentHex = "#EC4899"
        });

        if (!string.IsNullOrWhiteSpace(chosenCategory))
        {
            _settings.Current.CustomCategories[id] = chosenCategory;
            _settings.Save();
        }

        _library.Reload();
        return _library.FindById(id) ?? throw new InvalidOperationException("Failed to load imported URL wallpaper.");
    }

    public WallpaperItem ImportZipPackage(string zipPath, string? category = null)
    {
        var chosenCategory = NormalizeChosenCategory(category);
        var id = "pkg-" + Guid.NewGuid().ToString("N")[..12];
        var folder = Path.Combine(_settings.GetLibraryDirectory(), id);
        Directory.CreateDirectory(folder);

        try
        {
            ZipFile.ExtractToDirectory(zipPath, folder, overwriteFiles: true);

            // Handle archives wrapped in a single top-level directory
            var infoPath = Path.Combine(folder, "LivelyInfo.json");
            if (!File.Exists(infoPath))
            {
                var foundInfo = Directory.EnumerateFiles(folder, "LivelyInfo.json", SearchOption.AllDirectories).FirstOrDefault();
                if (foundInfo is not null)
                {
                    var innerDir = Path.GetDirectoryName(foundInfo)!;
                    var tmpCopy = folder + "_move";
                    WallpaperLibraryService.CopyDirectory(innerDir, tmpCopy, true);
                    Directory.Delete(folder, true);
                    Directory.Move(tmpCopy, folder);
                }
                else
                {
                    // Auto-generate LivelyInfo.json if package just has index.html or a video
                    var html = Directory.EnumerateFiles(folder, "index.html", SearchOption.AllDirectories).FirstOrDefault()
                        ?? Directory.EnumerateFiles(folder, "*.html", SearchOption.AllDirectories).FirstOrDefault();
                    if (html is null)
                        throw new InvalidDataException("ZIP package does not contain a wallpaper manifest (LivelyInfo.json) or an HTML entry file.");

                    var rel = Path.GetRelativePath(folder, html).Replace('\\', '/');
                    SaveLivelyInfo(folder, new LivelyInfoModel
                    {
                        Id = id,
                        Title = Path.GetFileNameWithoutExtension(zipPath),
                        Author = "Imported Package",
                        Type = WallpaperType.Web.ToLivelyType(),
                        FileName = rel,
                        Arguments = "--audio --system-information --system-nowplaying"
                    });
                }
            }
            else
            {
                // Assign a unique local ID so importing the same pack twice won't collide
                var existing = JsonSerializer.Deserialize<LivelyInfoModel>(File.ReadAllText(infoPath), JsonOptions);
                if (existing is not null)
                {
                    existing.Id = id;
                    SaveLivelyInfo(folder, existing);
                }
            }
        }
        catch
        {
            try { Directory.Delete(folder, true); } catch { }
            throw;
        }

        if (!string.IsNullOrWhiteSpace(chosenCategory))
        {
            ApplyImportedCategory(folder, id, chosenCategory);
        }

        _library.Reload();
        return _library.FindById(id) ?? throw new InvalidOperationException("Failed to load imported ZIP wallpaper.");
    }

    private static string? NormalizeChosenCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return null;
        var clean = category.Trim();
        if (clean.Equals("Auto-Detect", StringComparison.OrdinalIgnoreCase) ||
            clean.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            return null;
        return clean;
    }

    private void ApplyImportedCategory(string folder, string id, string category)
    {
        _settings.Current.CustomCategories[id] = category;
        _settings.Save();

        var infoPath = Path.Combine(folder, "LivelyInfo.json");
        if (!File.Exists(infoPath)) return;
        try
        {
            var info = JsonSerializer.Deserialize<LivelyInfoModel>(File.ReadAllText(infoPath), JsonOptions);
            if (info is not null)
            {
                info.Category = category;
                SaveLivelyInfo(folder, info);
            }
        }
        catch { }
    }

    public string ExportToZip(WallpaperItem item, string outputZipPath)
    {
        if (string.IsNullOrEmpty(item.FolderPath) || !Directory.Exists(item.FolderPath))
            throw new DirectoryNotFoundException("Wallpaper folder not found.");

        if (File.Exists(outputZipPath)) File.Delete(outputZipPath);
        ZipFile.CreateFromDirectory(item.FolderPath, outputZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        return outputZipPath;
    }

    public static string NormalizeWebUrl(string rawUrl, out string friendlyTitle)
    {
        var url = rawUrl.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        // Convert YouTube watch/short links to clean muted looping embed
        var ytMatch = YouTubeRegex().Match(url);
        if (ytMatch.Success)
        {
            var vidId = ytMatch.Groups[1].Value;
            friendlyTitle = $"YouTube ({vidId})";
            return $"https://www.youtube.com/embed/{vidId}?autoplay=1&loop=1&playlist={vidId}&controls=0&mute=1&modestbranding=1&rel=0";
        }

        // Convert Shadertoy view links to embed
        var stMatch = ShadertoyRegex().Match(url);
        if (stMatch.Success)
        {
            var shaderId = stMatch.Groups[1].Value;
            friendlyTitle = $"Shadertoy ({shaderId})";
            return $"https://www.shadertoy.com/embed/{shaderId}?gui=false&t=0&paused=false&muted=true";
        }

        try
        {
            var uri = new Uri(url);
            friendlyTitle = uri.Host;
        }
        catch
        {
            friendlyTitle = "Web Wallpaper";
        }

        return url;
    }

    private async Task TryGenerateVideoThumbnailAsync(string videoPath, string thumbPath)
    {
        var mpvExe = _mpv.FindMpvExecutable();
        if (mpvExe is null) return;

        try
        {
            var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-thumb-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = mpvExe,
                    Arguments = $"--no-config --vo=image --vo-image-format=png --vo-image-outdir=\"{tmpDir}\" --frames=1 --start=10% --ao=null \"{videoPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc is not null)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    try { await proc.WaitForExitAsync(cts.Token); } catch { try { proc.Kill(); } catch { } }
                }

                var frame = Directory.EnumerateFiles(tmpDir, "*.png").FirstOrDefault();
                if (frame is not null)
                    TryGenerateImageThumbnail(frame, thumbPath);
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }
        catch
        {
            // Thumbnail generation is optional
        }
    }

    public static void TryGenerateImageThumbnail(string imagePath, string thumbPath, int maxWidth = 640, int maxHeight = 360)
    {
        try
        {
            using var src = Image.FromFile(imagePath);
            double scale = Math.Min((double)maxWidth / src.Width, (double)maxHeight / src.Height);
            if (scale > 1.0) scale = 1.0;

            int w = Math.Max(1, (int)Math.Round(src.Width * scale));
            int h = Math.Max(1, (int)Math.Round(src.Height * scale));

            using var bmp = new Bitmap(w, h);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, w, h);
            bmp.Save(thumbPath, ImageFormat.Png);
        }
        catch
        {
            // Ignore thumbnail errors
        }
    }

    private static bool IsGenericUserFolder(string dir)
    {
        var generic = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        return generic.Any(g => string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(g).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    private static void SaveLivelyInfo(string folder, LivelyInfoModel info)
    {
        File.WriteAllText(Path.Combine(folder, "LivelyInfo.json"), JsonSerializer.Serialize(info, JsonOptions));
    }

    [GeneratedRegex(@"(?:youtube\.com/watch\?v=|youtu\.be/|youtube\.com/shorts/)([A-Za-z0-9_-]{6,15})", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeRegex();

    [GeneratedRegex(@"shadertoy\.com/view/([A-Za-z0-9]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ShadertoyRegex();
}
