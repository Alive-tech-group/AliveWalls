using System.Text.Json;
using AliveWall.Core.Models;

namespace AliveWall.Core.Services;

public sealed class WallpaperLibraryService
{
    public const int CurrentBuiltInVersion = 6;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly SettingsService _settings;
    private readonly List<WallpaperItem> _items = [];

    public IReadOnlyList<WallpaperItem> Items => _items;
    public event Action? LibraryChanged;

    public WallpaperLibraryService(SettingsService settings)
    {
        _settings = settings;
    }

    public void Initialize(string? builtInAssetsRoot = null)
    {
        builtInAssetsRoot ??= Path.Combine(AppContext.BaseDirectory, "Assets", "BuiltInWallpapers");
        SeedBuiltIns(builtInAssetsRoot);
        Reload();
    }

    private void SeedBuiltIns(string builtInRoot)
    {
        if (!Directory.Exists(builtInRoot)) return;
        var libDir = _settings.GetLibraryDirectory();
        bool forceOverwrite = _settings.Current.SeededBuiltInVersion < CurrentBuiltInVersion;

        var expectedBuiltInFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var srcFolder in Directory.EnumerateDirectories(builtInRoot))
        {
            var folderName = Path.GetFileName(srcFolder);
            var targetName = "builtin-" + folderName;
            expectedBuiltInFolders.Add(targetName);
            var dstFolder = Path.Combine(libDir, targetName);

            if (!Directory.Exists(dstFolder) || forceOverwrite)
            {
                bool hasCapturedPreview = File.Exists(Path.Combine(dstFolder, "preview.gif"));
                if (!Directory.Exists(dstFolder))
                {
                    CopyDirectory(srcFolder, dstFolder, overwrite: true);
                }
                else
                {
                    CopyDirectory(srcFolder, dstFolder, overwrite: true, skipThumbnailIfExists: hasCapturedPreview);
                    // Remove any legacy drawn thumbnail.png only on the original 6 built-ins
                    var oldThumb = Path.Combine(dstFolder, "thumbnail.png");
                    if (File.Exists(oldThumb))
                    {
                        try { File.Delete(oldThumb); } catch { }
                    }
                }
            }
        }

        if (forceOverwrite)
        {
            // Clean up retired built-in packs (e.g. builtin-lively-*) while preserving all user/Discover wallpapers
            if (Directory.Exists(libDir))
            {
                foreach (var dir in Directory.EnumerateDirectories(libDir))
                {
                    var name = Path.GetFileName(dir);
                    if (name.StartsWith("builtin-", StringComparison.OrdinalIgnoreCase) &&
                        !expectedBuiltInFolders.Contains(name))
                    {
                        try { Directory.Delete(dir, recursive: true); } catch { }
                    }
                }
            }

            _settings.Current.SeededBuiltInVersion = CurrentBuiltInVersion;
            _settings.Save();
        }
    }

    public void Reload()
    {
        _items.Clear();
        var libDir = _settings.GetLibraryDirectory();
        if (!Directory.Exists(libDir))
        {
            LibraryChanged?.Invoke();
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(libDir))
        {
            var item = LoadFromFolder(dir);
            if (item is not null) _items.Add(item);
        }

        _items.Sort((a, b) =>
        {
            if (a.IsBuiltIn != b.IsBuiltIn) return a.IsBuiltIn ? 1 : -1;
            return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
        });

        LibraryChanged?.Invoke();
    }

    public WallpaperItem? LoadFromFolder(string folder)
    {
        var infoPath = Path.Combine(folder, "LivelyInfo.json");
        if (!File.Exists(infoPath)) return null;

        try
        {
            var json = File.ReadAllText(infoPath);
            var info = JsonSerializer.Deserialize<LivelyInfoModel>(json, JsonOptions);
            if (info is null) return null;

            var folderName = Path.GetFileName(folder);
            bool isBuiltIn = folderName.StartsWith("builtin-", StringComparison.OrdinalIgnoreCase);

            var type = WallpaperTypeExtensions.FromLivelyType(info.Type);
            if (info.Tags?.Any(t => t.Equals("depth-photo", StringComparison.OrdinalIgnoreCase)) == true)
                type = WallpaperType.DepthPhoto;

            string sourcePath = info.IsAbsolutePath || type is WallpaperType.WebUrl or WallpaperType.VideoStream
                ? info.FileName
                : Path.Combine(folder, info.FileName);

            string? thumbPath = null;
            if (!string.IsNullOrWhiteSpace(info.Thumbnail))
            {
                var candidate = Path.IsPathRooted(info.Thumbnail)
                    ? info.Thumbnail
                    : Path.Combine(folder, info.Thumbnail);
                if (File.Exists(candidate)) thumbPath = candidate;
            }
            if (thumbPath is null)
            {
                foreach (var fallback in new[] { "thumbnail.png", "thumbnail.jpg", "preview.png", "preview.jpg" })
                {
                    var p = Path.Combine(folder, fallback);
                    if (File.Exists(p)) { thumbPath = p; break; }
                }
            }

            string? previewPath = null;
            if (!string.IsNullOrWhiteSpace(info.Preview))
            {
                var candidate = Path.IsPathRooted(info.Preview)
                    ? info.Preview
                    : Path.Combine(folder, info.Preview);
                if (File.Exists(candidate)) previewPath = candidate;
            }
            if (previewPath is null)
            {
                var gifFallback = Path.Combine(folder, "preview.gif");
                if (File.Exists(gifFallback)) previewPath = gifFallback;
                else if (type == WallpaperType.Gif && File.Exists(sourcePath)) previewPath = sourcePath;
            }

            var propsPath = Path.Combine(folder, "LivelyProperties.json");
            var resolvedId = string.IsNullOrWhiteSpace(info.Id) ? folderName : info.Id;
            var resolvedTitle = string.IsNullOrWhiteSpace(info.Title) ? folderName : info.Title;

            string resolvedCategory;
            if (_settings.Current.CustomCategories.TryGetValue(resolvedId, out var customCat) &&
                !string.IsNullOrWhiteSpace(customCat))
            {
                resolvedCategory = customCat.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(info.Category))
            {
                resolvedCategory = info.Category.Trim();
            }
            else
            {
                resolvedCategory = WallpaperCategories.InferDefaultCategory(
                    resolvedId,
                    resolvedTitle,
                    info.Desc,
                    type,
                    info.Arguments);
            }

            return new WallpaperItem
            {
                Id = resolvedId,
                Title = resolvedTitle,
                Author = string.IsNullOrWhiteSpace(info.Author) ? "Local" : info.Author,
                Description = info.Desc ?? "",
                Category = resolvedCategory,
                Type = type,
                FolderPath = folder,
                SourcePath = sourcePath,
                ThumbnailPath = thumbPath,
                PreviewPath = previewPath,
                PropertiesPath = File.Exists(propsPath) ? propsPath : null,
                Arguments = info.Arguments,
                IsBuiltIn = isBuiltIn,
                AccentHex = string.IsNullOrWhiteSpace(info.AccentHex) ? "#5C76FF" : info.AccentHex,
                CreatedAt = Directory.GetCreationTimeUtc(folder)
            };
        }
        catch
        {
            return null;
        }
    }

    public WallpaperItem? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return _items.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<LivelyProperty> LoadProperties(WallpaperItem item)
    {
        if (!item.HasProperties || item.PropertiesPath is null) return [];
        var json = File.ReadAllText(item.PropertiesPath);
        var defaults = LivelyPropertiesSerializer.Parse(json, item.FolderPath);
        _settings.Current.PropertyOverrides.TryGetValue(item.Id, out var overridesJson);
        return LivelyPropertiesSerializer.ApplyOverrides(defaults, overridesJson);
    }

    public void SavePropertyOverrides(WallpaperItem item, IEnumerable<LivelyProperty> properties)
    {
        _settings.Current.PropertyOverrides[item.Id] = LivelyPropertiesSerializer.EncodeOverrides(properties);
        _settings.Save();
    }

    public IReadOnlyList<LivelyProperty> ResetPropertyOverrides(WallpaperItem item)
    {
        _settings.Current.PropertyOverrides.Remove(item.Id);
        _settings.Save();
        return LoadProperties(item);
    }

    public VideoAdjustments GetVideoAdjustments(WallpaperItem item)
    {
        if (_settings.Current.VideoAdjustments.TryGetValue(item.Id, out var adj))
            return adj;
        var def = new VideoAdjustments { Scaler = _settings.Current.DefaultVideoScaler };
        _settings.Current.VideoAdjustments[item.Id] = def;
        return def;
    }

    public void SaveVideoAdjustments(WallpaperItem item, VideoAdjustments adjustments)
    {
        _settings.Current.VideoAdjustments[item.Id] = adjustments;
        _settings.Save();
    }

    public bool IsFavorite(string? id) =>
        !string.IsNullOrWhiteSpace(id) && _settings.Current.FavoriteIds.Contains(id);

    public IReadOnlyList<string> GetAllCategories()
    {
        var result = new List<string>(WallpaperCategories.StandardCategories);
        var seen = new HashSet<string>(result, StringComparer.OrdinalIgnoreCase);

        foreach (var item in _items)
        {
            if (!string.IsNullOrWhiteSpace(item.Category) && seen.Add(item.Category.Trim()))
                result.Add(item.Category.Trim());
        }

        return result;
    }

    public void SetCategory(WallpaperItem item, string category)
    {
        var clean = string.IsNullOrWhiteSpace(category)
            ? WallpaperCategories.InferDefaultCategory(item.Id, item.Title, item.Description, item.Type, item.Arguments)
            : category.Trim();

        item.Category = clean;
        _settings.Current.CustomCategories[item.Id] = clean;
        _settings.Save();

        var infoPath = Path.Combine(item.FolderPath, "LivelyInfo.json");
        if (File.Exists(infoPath))
        {
            try
            {
                var info = JsonSerializer.Deserialize<LivelyInfoModel>(File.ReadAllText(infoPath), JsonOptions);
                if (info is not null)
                {
                    info.Category = clean;
                    File.WriteAllText(infoPath, JsonSerializer.Serialize(info, JsonOptions));
                }
            }
            catch { }
        }

        LibraryChanged?.Invoke();
    }

    public bool ToggleFavorite(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        bool added;
        if (_settings.Current.FavoriteIds.Contains(id))
        {
            _settings.Current.FavoriteIds.Remove(id);
            added = false;
        }
        else
        {
            _settings.Current.FavoriteIds.Add(id);
            added = true;
        }
        _settings.Save();
        return added;
    }

    public WallpaperVisualEffects GetVisualEffects(WallpaperItem item)
    {
        if (_settings.Current.VisualEffects.TryGetValue(item.Id, out var fx))
            return fx;
        return new WallpaperVisualEffects();
    }

    public void SaveVisualEffects(WallpaperItem item, WallpaperVisualEffects effects)
    {
        if (effects.BlurRadius <= 0.05 && effects.DimPercent <= 0)
            _settings.Current.VisualEffects.Remove(item.Id);
        else
            _settings.Current.VisualEffects[item.Id] = new WallpaperVisualEffects
            {
                BlurRadius = Math.Clamp(effects.BlurRadius, 0, 24),
                DimPercent = Math.Clamp(effects.DimPercent, 0, 80)
            };
        _settings.Save();
    }

    public void ResetVisualEffects(WallpaperItem item)
    {
        _settings.Current.VisualEffects.Remove(item.Id);
        _settings.Save();
    }

    public IReadOnlyList<WallpaperPreset> GetPresets(WallpaperItem item)
    {
        return _settings.Current.WallpaperPresets.TryGetValue(item.Id, out var list)
            ? list
            : [];
    }

    public WallpaperPreset SavePreset(WallpaperItem item, string name)
    {
        var cleanName = string.IsNullOrWhiteSpace(name) ? "Preset" : name.Trim();
        _settings.Current.PropertyOverrides.TryGetValue(item.Id, out var propJson);
        VideoAdjustments? videoAdj = null;
        if (item.IsVideo)
        {
            var srcAdj = GetVideoAdjustments(item);
            videoAdj = new VideoAdjustments
            {
                Speed = srcAdj.Speed,
                Brightness = srcAdj.Brightness,
                Contrast = srcAdj.Contrast,
                Saturation = srcAdj.Saturation,
                Gamma = srcAdj.Gamma,
                Hue = srcAdj.Hue,
                Volume = srcAdj.Volume,
                Scaler = srcAdj.Scaler
            };
        }

        var srcFx = GetVisualEffects(item);
        var preset = new WallpaperPreset
        {
            Name = cleanName,
            PropertiesJson = propJson,
            VideoAdjustments = videoAdj,
            VisualEffects = new WallpaperVisualEffects
            {
                BlurRadius = srcFx.BlurRadius,
                DimPercent = srcFx.DimPercent
            }
        };

        if (!_settings.Current.WallpaperPresets.TryGetValue(item.Id, out var list))
        {
            list = [];
            _settings.Current.WallpaperPresets[item.Id] = list;
        }

        int existingIdx = list.FindIndex(p => string.Equals(p.Name, cleanName, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            list[existingIdx] = preset;
        else
            list.Add(preset);

        _settings.Save();
        return preset;
    }

    public void ApplyPreset(WallpaperItem item, WallpaperPreset preset)
    {
        if (!string.IsNullOrWhiteSpace(preset.PropertiesJson))
            _settings.Current.PropertyOverrides[item.Id] = preset.PropertiesJson;
        else
            _settings.Current.PropertyOverrides.Remove(item.Id);

        if (item.IsVideo && preset.VideoAdjustments is not null)
        {
            _settings.Current.VideoAdjustments[item.Id] = new VideoAdjustments
            {
                Speed = preset.VideoAdjustments.Speed,
                Brightness = preset.VideoAdjustments.Brightness,
                Contrast = preset.VideoAdjustments.Contrast,
                Saturation = preset.VideoAdjustments.Saturation,
                Gamma = preset.VideoAdjustments.Gamma,
                Hue = preset.VideoAdjustments.Hue,
                Volume = preset.VideoAdjustments.Volume,
                Scaler = preset.VideoAdjustments.Scaler
            };
        }

        if (preset.VisualEffects is not null)
            SaveVisualEffects(item, preset.VisualEffects);
        else
            ResetVisualEffects(item);
    }

    public bool DeletePreset(WallpaperItem item, string name)
    {
        if (!_settings.Current.WallpaperPresets.TryGetValue(item.Id, out var list))
            return false;
        int removed = list.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            if (list.Count == 0) _settings.Current.WallpaperPresets.Remove(item.Id);
            _settings.Save();
            return true;
        }
        return false;
    }

    public bool Delete(WallpaperItem item)
    {
        try
        {
            // Remove from active wallpapers if set
            var keysToRemove = _settings.Current.ActiveWallpapers
                .Where(kv => string.Equals(kv.Value, item.Id, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var k in keysToRemove)
                _settings.Current.ActiveWallpapers.Remove(k);
            _settings.Current.PropertyOverrides.Remove(item.Id);
            _settings.Current.VideoAdjustments.Remove(item.Id);
            _settings.Current.VisualEffects.Remove(item.Id);
            _settings.Current.WallpaperPresets.Remove(item.Id);
            _settings.Current.FavoriteIds.Remove(item.Id);
            _settings.Current.CustomCategories.Remove(item.Id);
            _settings.Current.AppProfiles.RemoveAll(p => string.Equals(p.WallpaperId, item.Id, StringComparison.OrdinalIgnoreCase));
            _settings.Save();

            if (!string.IsNullOrEmpty(item.FolderPath) && Directory.Exists(item.FolderPath))
                Directory.Delete(item.FolderPath, recursive: true);

            Reload();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void UpdatePreviewAssets(WallpaperItem item, string? thumbnailPath, string? previewPath)
    {
        if (!string.IsNullOrEmpty(thumbnailPath))
            item.ThumbnailPath = thumbnailPath;
        if (!string.IsNullOrEmpty(previewPath))
            item.PreviewPath = previewPath;

        var infoPath = Path.Combine(item.FolderPath, "LivelyInfo.json");
        if (File.Exists(infoPath))
        {
            try
            {
                var info = JsonSerializer.Deserialize<LivelyInfoModel>(File.ReadAllText(infoPath), JsonOptions);
                if (info is not null)
                {
                    if (thumbnailPath is not null)
                        info.Thumbnail = File.Exists(thumbnailPath) ? Path.GetFileName(thumbnailPath) : null;
                    if (previewPath is not null)
                        info.Preview = File.Exists(previewPath) ? Path.GetFileName(previewPath) : null;
                    File.WriteAllText(infoPath, JsonSerializer.Serialize(info, JsonOptions));
                }
            }
            catch { }
        }

        LibraryChanged?.Invoke();
    }

    public static void CopyDirectory(string sourceDir, string targetDir, bool overwrite, bool skipThumbnailIfExists = false)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var name = Path.GetFileName(file);
            var dest = Path.Combine(targetDir, name);
            if (skipThumbnailIfExists && name.Equals("thumbnail.png", StringComparison.OrdinalIgnoreCase) && File.Exists(dest))
                continue;
            File.Copy(file, dest, overwrite);
        }
        foreach (var sub in Directory.EnumerateDirectories(sourceDir))
        {
            CopyDirectory(sub, Path.Combine(targetDir, Path.GetFileName(sub)), overwrite, skipThumbnailIfExists);
        }
    }
}
