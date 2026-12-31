using System.IO.Compression;
using System.Text.Json;
using AliveWall.Core.Models;

namespace AliveWall.Core.Services;

public sealed record BatchImportProgress(int ImportedCount, string CurrentLabel);

public sealed partial class WallpaperImporterService
{
    private const int MaxZipRecursionDepth = 3;

    private static readonly HashSet<string> PreviewHelperBaseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "thumbnail", "thumb", "preview", "icon", "cover"
    };

    /// <summary>
    /// Universally imports one or many files, folders, nested .zip archives, Lively/AliveWall packs,
    /// Wallpaper Engine folders (project.json), or loose media collections in a single batch operation.
    /// </summary>
    public async Task<IReadOnlyList<WallpaperItem>> ImportManyAsync(
        IEnumerable<string> paths,
        string? category = null,
        IProgress<BatchImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        var chosenCategory = NormalizeChosenCategory(category);
        var importedIds = new List<string>();

        foreach (var rawPath in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(rawPath)) continue;

            if (Directory.Exists(rawPath))
            {
                await ImportDirectoryUniversalAsync(rawPath, Path.GetFileName(rawPath.TrimEnd('\\', '/')), chosenCategory, importedIds, progress, depth: 0, ct);
            }
            else if (File.Exists(rawPath))
            {
                var ext = Path.GetExtension(rawPath);
                if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    await ImportZipUniversalAsync(rawPath, chosenCategory, importedIds, progress, depth: 0, ct);
                }
                else
                {
                    var item = await ImportSingleMediaOrHtmlCoreAsync(rawPath, asDepthPhoto: false, customTitle: null, chosenCategory, reloadLibrary: false);
                    if (item is not null)
                    {
                        importedIds.Add(item);
                        progress?.Report(new BatchImportProgress(importedIds.Count, Path.GetFileName(rawPath)));
                    }
                }
            }
        }

        _library.Reload();

        var results = new List<WallpaperItem>(importedIds.Count);
        foreach (var id in importedIds)
        {
            var found = _library.FindById(id);
            if (found is not null) results.Add(found);
        }
        return results;
    }

    private async Task ImportZipUniversalAsync(
        string zipPath,
        string? chosenCategory,
        List<string> importedIds,
        IProgress<BatchImportProgress>? progress,
        int depth,
        CancellationToken ct)
    {
        if (depth > MaxZipRecursionDepth) return;

        var stageDir = Path.Combine(Path.GetTempPath(), "AliveWall-ZipStage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageDir);
        try
        {
            SafeExtractZip(zipPath, stageDir);
            var fallbackTitle = CleanTitleFromName(Path.GetFileNameWithoutExtension(zipPath));
            await ImportDirectoryUniversalAsync(stageDir, fallbackTitle, chosenCategory, importedIds, progress, depth + 1, ct);
        }
        finally
        {
            try { Directory.Delete(stageDir, recursive: true); } catch { }
        }
    }

    private async Task ImportDirectoryUniversalAsync(
        string dir,
        string fallbackTitle,
        string? chosenCategory,
        List<string> importedIds,
        IProgress<BatchImportProgress>? progress,
        int depth,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(dir)) return;

        var directFiles = Directory.GetFiles(dir)
            .Where(f => !Path.GetFileName(f).StartsWith(".", StringComparison.Ordinal))
            .ToArray();
        var directDirs = Directory.GetDirectories(dir)
            .Where(d =>
            {
                var n = Path.GetFileName(d);
                return !n.StartsWith(".", StringComparison.Ordinal) &&
                       !n.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();

        // 1. Unwrap single top-level container folder (e.g. Archive.zip -> MyPack/ -> ...)
        if (directFiles.Length == 0 && directDirs.Length == 1)
        {
            var inner = directDirs[0];
            var innerName = CleanTitleFromName(Path.GetFileName(inner));
            await ImportDirectoryUniversalAsync(
                inner,
                string.IsNullOrWhiteSpace(innerName) ? fallbackTitle : innerName,
                chosenCategory,
                importedIds,
                progress,
                depth,
                ct);
            return;
        }

        // 2. Standard AliveWall / Lively wallpaper folder (LivelyInfo.json at root)
        var livelyInfoPath = Path.Combine(dir, "LivelyInfo.json");
        if (File.Exists(livelyInfoPath))
        {
            var id = ImportPreparedWallpaperFolder(dir, livelyInfoPath, fallbackTitle, chosenCategory);
            if (id is not null)
            {
                importedIds.Add(id);
                progress?.Report(new BatchImportProgress(importedIds.Count, fallbackTitle));
            }
            return;
        }

        // 3. Wallpaper Engine folder (project.json at root)
        var weProjectPath = Path.Combine(dir, "project.json");
        if (File.Exists(weProjectPath))
        {
            var id = await ImportWallpaperEngineFolderAsync(dir, weProjectPath, fallbackTitle, chosenCategory);
            if (id is not null)
            {
                importedIds.Add(id);
                progress?.Report(new BatchImportProgress(importedIds.Count, fallbackTitle));
                return;
            }
        }

        // 4. Standalone HTML / Web wallpaper folder (index.html at root)
        var rootHtml = directFiles.FirstOrDefault(f => Path.GetFileName(f).Equals("index.html", StringComparison.OrdinalIgnoreCase))
                    ?? (directDirs.Length == 0
                        ? directFiles.FirstOrDefault(f => Path.GetExtension(f).Equals(".html", StringComparison.OrdinalIgnoreCase) ||
                                                          Path.GetExtension(f).Equals(".htm", StringComparison.OrdinalIgnoreCase))
                        : null);
        if (rootHtml is not null)
        {
            var id = ImportWebFolderCore(dir, Path.GetFileName(rootHtml), fallbackTitle, chosenCategory);
            if (id is not null)
            {
                importedIds.Add(id);
                progress?.Report(new BatchImportProgress(importedIds.Count, fallbackTitle));
            }
            return;
        }

        // 5. Mega-ZIP / Pack containing nested .zip files, multiple subfolders, and/or loose videos/GIFs/photos!
        var nestedZips = directFiles
            .Where(f => Path.GetExtension(f).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var nz in nestedZips)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await ImportZipUniversalAsync(nz, chosenCategory, importedIds, progress, depth, ct);
            }
            catch
            {
                // Skip invalid nested archive so the rest of the batch succeeds cleanly
            }
        }

        foreach (var subDir in directDirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var subTitle = CleanTitleFromName(Path.GetFileName(subDir));
            try
            {
                await ImportDirectoryUniversalAsync(subDir, subTitle, chosenCategory, importedIds, progress, depth, ct);
            }
            catch
            {
                // Skip unreadable subfolder and continue importing remaining wallpapers
            }
        }

        // Loose media files inside this folder (skip thumbnail/preview helper images when accompanied by video/gif)
        var mediaFiles = directFiles
            .Where(f =>
            {
                var ext = Path.GetExtension(f);
                return VideoExtensions.Contains(ext) || GifExtensions.Contains(ext) || ImageExtensions.Contains(ext) ||
                       ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool hasPrimaryVideoOrGif = mediaFiles.Any(f => VideoExtensions.Contains(Path.GetExtension(f)) || GifExtensions.Contains(Path.GetExtension(f)));

        foreach (var media in mediaFiles)
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(media);
            var baseName = Path.GetFileNameWithoutExtension(media);

            // Don't import helper thumbnail.png / preview.jpg as a separate photo if a video/GIF sits next to it
            if (hasPrimaryVideoOrGif && ImageExtensions.Contains(ext) && PreviewHelperBaseNames.Contains(baseName))
                continue;

            try
            {
                string titleOverride = CleanTitleFromName(baseName);
                var id = await ImportSingleMediaOrHtmlCoreAsync(media, asDepthPhoto: false, customTitle: titleOverride, chosenCategory, reloadLibrary: false);
                if (id is not null)
                {
                    importedIds.Add(id);
                    progress?.Report(new BatchImportProgress(importedIds.Count, titleOverride ?? Path.GetFileName(media)));
                }
            }
            catch
            {
                // Continue batch on individual bad media file
            }
        }
    }

    private string? ImportPreparedWallpaperFolder(string srcDir, string srcInfoPath, string fallbackTitle, string? chosenCategory)
    {
        var id = "pkg-" + Guid.NewGuid().ToString("N")[..12];
        var dstFolder = Path.Combine(_settings.GetLibraryDirectory(), id);
        Directory.CreateDirectory(dstFolder);

        try
        {
            WallpaperLibraryService.CopyDirectory(srcDir, dstFolder, overwrite: true);
            var infoPath = Path.Combine(dstFolder, "LivelyInfo.json");
            var existing = JsonSerializer.Deserialize<LivelyInfoModel>(File.ReadAllText(infoPath), JsonOptions)
                           ?? new LivelyInfoModel();
            existing.Id = id;
            if (string.IsNullOrWhiteSpace(existing.Title))
                existing.Title = string.IsNullOrWhiteSpace(fallbackTitle) ? "Imported Wallpaper" : fallbackTitle;
            SaveLivelyInfo(dstFolder, existing);

            if (!string.IsNullOrWhiteSpace(chosenCategory))
                ApplyImportedCategory(dstFolder, id, chosenCategory);

            return id;
        }
        catch
        {
            try { Directory.Delete(dstFolder, recursive: true); } catch { }
            return null;
        }
    }

    private async Task<string?> ImportWallpaperEngineFolderAsync(string srcDir, string projectJsonPath, string fallbackTitle, string? chosenCategory)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(projectJsonPath));
            var root = doc.RootElement;

            string title = root.TryGetProperty("title", out var tProp) ? (tProp.GetString() ?? "").Trim() : "";
            if (string.IsNullOrWhiteSpace(title)) title = fallbackTitle;
            string desc = root.TryGetProperty("description", out var dProp) ? (dProp.GetString() ?? "").Trim() : "";
            string fileRel = root.TryGetProperty("file", out var fProp) ? (fProp.GetString() ?? "").Trim() : "";
            string previewRel = root.TryGetProperty("preview", out var pProp) ? (pProp.GetString() ?? "").Trim() : "";
            string weType = root.TryGetProperty("type", out var tyProp) ? (tyProp.GetString() ?? "").Trim().ToLowerInvariant() : "";

            if (string.IsNullOrWhiteSpace(fileRel))
                return null;

            var candidateFile = Path.Combine(srcDir, fileRel.Replace('/', '\\'));
            if (!File.Exists(candidateFile))
                return null;

            var ext = Path.GetExtension(candidateFile);
            WallpaperType wpType;
            if (weType == "web" || ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase))
                wpType = WallpaperType.Web;
            else if (weType == "video" || VideoExtensions.Contains(ext))
                wpType = WallpaperType.Video;
            else if (GifExtensions.Contains(ext))
                wpType = WallpaperType.Gif;
            else if (ImageExtensions.Contains(ext))
                wpType = WallpaperType.Image;
            else
                return null; // Proprietary .pkg compiled WE scenes aren't directly playable

            var id = "pkg-" + Guid.NewGuid().ToString("N")[..12];
            var dstFolder = Path.Combine(_settings.GetLibraryDirectory(), id);
            Directory.CreateDirectory(dstFolder);

            WallpaperLibraryService.CopyDirectory(srcDir, dstFolder, overwrite: true);

            string? thumbRel = null;
            string? previewGifRel = null;
            if (!string.IsNullOrWhiteSpace(previewRel) && File.Exists(Path.Combine(dstFolder, previewRel.Replace('/', '\\'))))
            {
                if (previewRel.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                    previewGifRel = previewRel.Replace('\\', '/');
                else
                    thumbRel = previewRel.Replace('\\', '/');
            }

            if (thumbRel is null && wpType == WallpaperType.Video)
            {
                var genThumb = Path.Combine(dstFolder, "thumbnail.png");
                await TryGenerateVideoThumbnailAsync(Path.Combine(dstFolder, fileRel.Replace('/', '\\')), genThumb);
                if (File.Exists(genThumb)) thumbRel = "thumbnail.png";
            }

            SaveLivelyInfo(dstFolder, new LivelyInfoModel
            {
                Id = id,
                Title = string.IsNullOrWhiteSpace(title) ? "Imported Wallpaper" : title,
                Author = "Imported Pack",
                Desc = desc,
                Type = wpType.ToLivelyType(),
                FileName = fileRel.Replace('\\', '/'),
                Thumbnail = thumbRel,
                Preview = previewGifRel,
                Arguments = wpType == WallpaperType.Web ? "--audio --system-information --system-nowplaying" : null
            });

            if (!string.IsNullOrWhiteSpace(chosenCategory))
                ApplyImportedCategory(dstFolder, id, chosenCategory);

            return id;
        }
        catch
        {
            return null;
        }
    }

    private string? ImportWebFolderCore(string srcDir, string entryHtmlFileName, string fallbackTitle, string? chosenCategory)
    {
        var id = "pkg-" + Guid.NewGuid().ToString("N")[..12];
        var dstFolder = Path.Combine(_settings.GetLibraryDirectory(), id);
        Directory.CreateDirectory(dstFolder);

        try
        {
            WallpaperLibraryService.CopyDirectory(srcDir, dstFolder, overwrite: true);

            string? thumb = new[] { "thumbnail.png", "thumbnail.jpg", "thumbnail.jpeg", "thumbnail.webp" }
                .FirstOrDefault(n => File.Exists(Path.Combine(dstFolder, n)));
            string? preview = File.Exists(Path.Combine(dstFolder, "preview.gif")) ? "preview.gif" : null;

            SaveLivelyInfo(dstFolder, new LivelyInfoModel
            {
                Id = id,
                Title = string.IsNullOrWhiteSpace(fallbackTitle) ? "Imported Web Scene" : fallbackTitle,
                Author = "Imported Web",
                Type = WallpaperType.Web.ToLivelyType(),
                FileName = entryHtmlFileName,
                Thumbnail = thumb,
                Preview = preview,
                Arguments = "--audio --system-information --system-nowplaying"
            });

            if (!string.IsNullOrWhiteSpace(chosenCategory))
                ApplyImportedCategory(dstFolder, id, chosenCategory);

            return id;
        }
        catch
        {
            try { Directory.Delete(dstFolder, recursive: true); } catch { }
            return null;
        }
    }

    private async Task<string?> ImportSingleMediaOrHtmlCoreAsync(
        string filePath,
        bool asDepthPhoto,
        string? customTitle,
        string? chosenCategory,
        bool reloadLibrary)
    {
        var item = await ImportFileAsync(filePath, asDepthPhoto, customTitle, chosenCategory);
        if (!reloadLibrary)
            return item.Id;
        return item.Id;
    }

    private static void SafeExtractZip(string zipPath, string destDir)
    {
        var fullDestRoot = Path.GetFullPath(destDir).TrimEnd('\\') + '\\';
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var rel = entry.FullName.Replace('/', '\\').TrimStart('\\');
            if (rel.Contains("..", StringComparison.Ordinal)) continue;

            var targetPath = Path.GetFullPath(Path.Combine(destDir, rel));
            if (!targetPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase)) continue;

            var parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            entry.ExtractToFile(targetPath, overwrite: true);
        }
    }

    private static string CleanTitleFromName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Imported Wallpaper";
        var cleaned = raw.Replace('_', ' ').Replace('-', ' ').Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "Imported Wallpaper" : cleaned;
    }
}
