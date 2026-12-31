using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Xunit;

namespace AliveWall.Tests;

public class CoreTests
{
    [Fact]
    public void LivelyPropertiesSerializer_ParsesAndAppliesOverrides()
    {
        var json = """
        {
          "speed": { "type": "slider", "text": "Speed", "min": 0.5, "max": 3.0, "value": 1.0, "step": 0.1 },
          "tint": { "type": "color", "text": "Tint", "value": "#abc" },
          "enabled": { "type": "checkbox", "text": "Enabled", "value": true },
          "mode": { "type": "dropdown", "text": "Mode", "value": 1, "items": ["A", "B", "C"] },
          "altMode": { "type": "dropdown", "text": "Alt Mode", "value": 0, "options": ["X", "Y"] },
          "label": { "type": "textbox", "text": "Label", "value": "Hi" },
          "action": { "type": "button", "text": "Trigger" },
          "heading": { "type": "label", "value": "Color Section" }
        }
        """;

        var props = LivelyPropertiesSerializer.Parse(json);
        Assert.Equal(8, props.Count);

        var heading = Assert.IsType<LabelProperty>(props[7]);
        Assert.Equal("Color Section", heading.Text);

        var tint = Assert.IsType<ColorProperty>(props[1]);
        Assert.Equal("#AABBCC", tint.Value);

        var altMode = Assert.IsType<DropdownProperty>(props[4]);
        Assert.Equal(2, altMode.Items.Count);

        var overrides = """{ "speed": 99.0, "tint": "ff0055", "enabled": false, "mode": 2 }""";
        var updated = LivelyPropertiesSerializer.ApplyOverrides(props, overrides);

        Assert.Equal(3.0, Assert.IsType<SliderProperty>(updated[0]).Value); // clamped to max
        Assert.Equal("#FF0055", Assert.IsType<ColorProperty>(updated[1]).Value);
        Assert.False(Assert.IsType<CheckboxProperty>(updated[2]).Value);
        Assert.Equal(2, Assert.IsType<DropdownProperty>(updated[3]).Value);

        var encoded = LivelyPropertiesSerializer.EncodeOverrides(updated);
        Assert.Contains("#FF0055", encoded);
    }

    [Fact]
    public void WallpaperType_MapsLivelyNumericEnumsCorrectly()
    {
        Assert.Equal(WallpaperType.Application, WallpaperTypeExtensions.FromLivelyType(0));
        Assert.Equal(WallpaperType.Web, WallpaperTypeExtensions.FromLivelyType(1));
        Assert.Equal(WallpaperType.Web, WallpaperTypeExtensions.FromLivelyType(2));
        Assert.Equal(WallpaperType.WebUrl, WallpaperTypeExtensions.FromLivelyType(3));
        Assert.Equal(WallpaperType.Video, WallpaperTypeExtensions.FromLivelyType(7));
        Assert.Equal(WallpaperType.Gif, WallpaperTypeExtensions.FromLivelyType(8));
        Assert.Equal(WallpaperType.Image, WallpaperTypeExtensions.FromLivelyType(11));
    }

    [Fact]
    public void NormalizeWebUrl_ConvertsYouTubeAndShadertoy()
    {
        var yt = WallpaperImporterService.NormalizeWebUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ", out var ytTitle);
        Assert.Contains("youtube.com/embed/dQw4w9WgXcQ", yt);
        Assert.Contains("autoplay=1", yt);
        Assert.Contains("dQw4w9WgXcQ", ytTitle);

        var st = WallpaperImporterService.NormalizeWebUrl("https://www.shadertoy.com/view/XsXXDn", out var stTitle);
        Assert.Contains("shadertoy.com/embed/XsXXDn", st);
        Assert.Contains("XsXXDn", stTitle);
    }

    [Fact]
    public void SettingsService_SavesAndReloadsAtomically()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-Test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var svc = new SettingsService(tmpDir);
            svc.Current.MasterVolume = 77;
            svc.Current.Arrangement = WallpaperArrangement.Span;
            svc.Current.TaskbarStyle = TaskbarStyleMode.Blur;
            svc.Current.UpgradeSystemMicaToTabbed = true;
            svc.Current.AppRules.Add(new PerAppRule { ProcessName = "obs64", Action = PauseRuleAction.Ignore });
            svc.Save();

            var reloaded = new SettingsService(tmpDir).Load();
            Assert.Equal(77, reloaded.MasterVolume);
            Assert.Equal(WallpaperArrangement.Span, reloaded.Arrangement);
            Assert.Equal(TaskbarStyleMode.Blur, reloaded.TaskbarStyle);
            Assert.True(reloaded.UpgradeSystemMicaToTabbed);
            Assert.Single(reloaded.AppRules);
            Assert.Equal("obs64", reloaded.AppRules[0].ProcessName);

            using var backdropSvc = new SystemBackdropOverrideService();
            Assert.False(backdropSvc.IsEnabled);
            Assert.Equal(0, backdropSvc.UpgradedWindowCount);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void WallpaperLibraryService_ManagesFavoritesPresetsAndVisualEffects()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-FavPreset-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new SettingsService(tmpDir);
            var lib = new WallpaperLibraryService(settings);
            var item = new WallpaperItem { Id = "test-wp", Title = "Test Scene", Type = WallpaperType.Web };

            Assert.False(lib.IsFavorite(item.Id));
            Assert.True(lib.ToggleFavorite(item.Id));
            Assert.True(lib.IsFavorite(item.Id));
            Assert.False(lib.ToggleFavorite(item.Id));
            Assert.False(lib.IsFavorite(item.Id));

            lib.SaveVisualEffects(item, new WallpaperVisualEffects { BlurRadius = 12, DimPercent = 35 });
            settings.Current.PropertyOverrides[item.Id] = """{"hue":120}""";
            var savedPreset = lib.SavePreset(item, "Midnight Chill");

            Assert.Equal("Midnight Chill", savedPreset.Name);
            Assert.Single(lib.GetPresets(item));

            lib.ResetVisualEffects(item);
            Assert.Equal(0, lib.GetVisualEffects(item).DimPercent);

            lib.ApplyPreset(item, savedPreset);
            Assert.Equal(12, lib.GetVisualEffects(item).BlurRadius);
            Assert.Equal(35, lib.GetVisualEffects(item).DimPercent);

            Assert.True(lib.DeletePreset(item, "Midnight Chill"));
            Assert.Empty(lib.GetPresets(item));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void SettingsBackupService_ExportsAndRestoresPortableBundle()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-Backup-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new SettingsService(tmpDir);
            settings.Current.FavoriteIds.Add("builtin-aurora-flow");
            settings.Current.DesktopOverlayEnabled = true;
            settings.Current.DesktopOverlayPosition = DesktopOverlayPosition.BottomLeft;
            settings.Current.AppProfiles.Add(new AppProfileRule { ProcessName = "code", WallpaperId = "builtin-matrix-rain" });

            var backupPath = Path.Combine(tmpDir, "test.alivewall.json");
            var backupSvc = new SettingsBackupService(settings);
            backupSvc.ExportBackup(backupPath);
            Assert.True(File.Exists(backupPath));

            var targetSettings = new SettingsService(Path.Combine(tmpDir, "target"));
            targetSettings.Current.SeededBuiltInVersion = 99;
            var importer = new SettingsBackupService(targetSettings);
            var restored = importer.ImportBackup(backupPath);

            Assert.Contains("builtin-aurora-flow", restored.FavoriteIds);
            Assert.True(restored.DesktopOverlayEnabled);
            Assert.Equal(DesktopOverlayPosition.BottomLeft, restored.DesktopOverlayPosition);
            Assert.Single(restored.AppProfiles);
            Assert.Equal(99, restored.SeededBuiltInVersion);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void ResourceMonitorService_SamplesCurrentProcess()
    {
        using var monitor = new ResourceMonitorService();
        monitor.SetTrackedProcessIds([Environment.ProcessId]);
        var snap = monitor.SampleNow();
        Assert.True(snap.MemoryMb > 0);
        Assert.True(snap.ProcessCount >= 1);
    }

    [Fact]
    public void AudioSpectrumProcessor_DetectsSineEnergy()
    {
        var proc = new AudioSpectrumProcessor();
        const float sampleRate = 48000f;
        const float freq = 440f;

        for (int i = 0; i < AudioSpectrumProcessor.FftSize * 2; i++)
            proc.PushSample(MathF.Sin(2f * MathF.PI * freq * i / sampleRate));

        var bins = proc.ComputeBins();
        Assert.Equal(AudioSpectrumProcessor.OutputBins, bins.Length);
        Assert.All(bins, b => Assert.InRange(b, 0f, 1f));
        Assert.True(bins.Max() > 0.2f, $"Expected FFT bin energy > 0.2, got {bins.Max()}");
    }

    [Fact]
    public void AnimatedGifWriter_WritesValidMultiFrameLoopingGif()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), "AliveWall-gif-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            var frames = new List<byte[]>();
            var colors = new[]
            {
                System.Windows.Media.Colors.Red,
                System.Windows.Media.Colors.Lime,
                System.Windows.Media.Colors.Blue,
                System.Windows.Media.Colors.Yellow
            };

            foreach (var c in colors)
            {
                var visual = new System.Windows.Media.DrawingVisual();
                using (var ctx = visual.RenderOpen())
                {
                    ctx.DrawRectangle(new System.Windows.Media.SolidColorBrush(c), null, new System.Windows.Rect(0, 0, 16, 16));
                }
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(16, 16, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(visual);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var ms = new MemoryStream();
                png.Save(ms);
                frames.Add(ms.ToArray());
            }

            AnimatedGifWriter.SaveLoopingGif(frames, tmpFile, frameDelayCs: 12);
            Assert.True(File.Exists(tmpFile));

            var bytes = File.ReadAllBytes(tmpFile);
            var ascii = System.Text.Encoding.ASCII.GetString(bytes);
            Assert.Contains("NETSCAPE2.0", ascii);

            using var fs = File.OpenRead(tmpFile);
            var dec = new System.Windows.Media.Imaging.GifBitmapDecoder(fs, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            Assert.Equal(4, dec.Frames.Count);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public void SystemWallpaperSyncService_ExtractsVibrantDominantAccentColor()
    {
        using var bmp = new System.Drawing.Bitmap(128, 72);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            // Dark background should be ignored; vibrant cyan/teal band should dominate
            g.Clear(System.Drawing.Color.FromArgb(8, 10, 14));
            g.FillRectangle(new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(20, 210, 195)), 20, 10, 88, 52);
        }

        var accent = SystemWallpaperSyncService.ExtractDominantAccentColor(bmp);
        Assert.True(accent.G > accent.R, $"Expected teal/cyan accent (G > R), got R={accent.R} G={accent.G} B={accent.B}");
        Assert.True(accent.B > accent.R, $"Expected teal/cyan accent (B > R), got R={accent.R} G={accent.G} B={accent.B}");
    }

    [Fact]
    public void AnimatedGifWriter_AdaptivePalettePreservesDarkGradientsWithoutBlackCrush()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), "AliveWall-darkgif-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            // Dark navy color (18, 22, 38) previously collapsed to (0, 0, 0) under Halftone256
            var darkNavy = System.Windows.Media.Color.FromRgb(18, 22, 38);
            var visual = new System.Windows.Media.DrawingVisual();
            using (var ctx = visual.RenderOpen())
            {
                ctx.DrawRectangle(new System.Windows.Media.SolidColorBrush(darkNavy), null, new System.Windows.Rect(0, 0, 24, 24));
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(24, 24, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            png.Save(ms);
            byte[] pngBytes = ms.ToArray();

            AnimatedGifWriter.SaveLoopingGif([pngBytes, pngBytes], tmpFile, frameDelayCs: 10);

            using var fs = File.OpenRead(tmpFile);
            var dec = new System.Windows.Media.Imaging.GifBitmapDecoder(
                fs,
                System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                dec.Frames[0],
                System.Windows.Media.PixelFormats.Bgra32,
                null,
                0);

            byte[] px = new byte[24 * 24 * 4];
            bgra.CopyPixels(px, 24 * 4, 0);

            byte b = px[0], g = px[1], r = px[2];
            Assert.InRange(r, 15, 22);
            Assert.InRange(g, 19, 26);
            Assert.InRange(b, 34, 42);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public void WallpaperCategories_ClassifiesAll6BuiltInWallpapersExplicitly()
    {
        string builtInsDir = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "AliveWall.App", "Assets", "BuiltInWallpapers"));

        Assert.True(Directory.Exists(builtInsDir), $"Expected built-in assets directory at {builtInsDir}");

        var dirs = Directory.GetDirectories(builtInsDir);
        Assert.Equal(6, dirs.Length);

        foreach (var dir in dirs)
        {
            var slug = Path.GetFileName(dir);
            Assert.True(
                WallpaperCategories.TryGetBuiltInCategory(slug, out var cat) && !string.IsNullOrWhiteSpace(cat),
                $"Built-in wallpaper '{slug}' was not explicitly mapped in WallpaperCategories.");
            Assert.Contains(cat, WallpaperCategories.StandardCategories);
        }
    }

    [Fact]
    public void SettingsBackupService_PreservesCategoriesHotkeysAndNewOptions()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-NewBackup-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new SettingsService(tmpDir);
            settings.Current.CustomCategories["user-abc"] = "Anime & Art";
            settings.Current.PerformanceProfile = PerformanceMode.Eco;
            settings.Current.HotkeyQuickSwitcher = "Ctrl+Shift+Space";
            settings.Current.DoubleClickAction = DesktopDoubleClickAction.ToggleDesktopIcons;
            settings.Current.AmbientTaskbarTint = false;
            settings.Current.SyncWindowsLockScreen = true;
            settings.Current.DesktopOverlayScalePercent = 120;
            settings.Current.DesktopOverlayShowSystemStats = true;

            var backupFile = Path.Combine(tmpDir, "v2.alivewall.json");
            new SettingsBackupService(settings).ExportBackup(backupFile);

            var dst = new SettingsService(Path.Combine(tmpDir, "restored"));
            var restored = new SettingsBackupService(dst).ImportBackup(backupFile);

            Assert.Equal("Anime & Art", restored.CustomCategories["user-abc"]);
            Assert.Equal(PerformanceMode.Eco, restored.PerformanceProfile);
            Assert.Equal("Ctrl+Shift+Space", restored.HotkeyQuickSwitcher);
            Assert.Equal(DesktopDoubleClickAction.ToggleDesktopIcons, restored.DoubleClickAction);
            Assert.False(restored.AmbientTaskbarTint);
            Assert.True(restored.SyncWindowsLockScreen);
            Assert.Equal(120, restored.DesktopOverlayScalePercent);
            Assert.True(restored.DesktopOverlayShowSystemStats);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void SmartVersion_ComparesSemanticNumericAndPrereleaseVersionsIntelligently()
    {
        Assert.True(SmartVersion.TryParse("v1.0.10", out var v1010));
        Assert.True(SmartVersion.TryParse("1.0.2", out var v102));
        Assert.True(v1010.CompareTo(v102) > 0);

        Assert.True(SmartVersion.TryParse("1.0", out var v10));
        Assert.True(SmartVersion.TryParse("1.0.0", out var v100));
        Assert.Equal(0, v10.CompareTo(v100));

        Assert.True(SmartVersion.TryParse("2.0.0-beta.2", out var beta2));
        Assert.True(SmartVersion.TryParse("2.0.0-beta.10", out var beta10));
        Assert.True(SmartVersion.TryParse("2.0.0", out var stable2));
        Assert.True(beta10.CompareTo(beta2) > 0);
        Assert.True(stable2.CompareTo(beta10) > 0);

        Assert.True(SmartVersion.TryParse("AliveWall-v1.4.2.exe", out var fromFile));
        Assert.Equal("1.4.2", fromFile.Raw);
    }

    [Fact]
    public void UpdateService_ParsesReleasesTxtStrictlyAndComputesSha256()
    {
        string hashA = new('A', 64);
        string hashB = new('B', 64);
        string hashC = new('C', 64);
        string manifest = $"""
            # AliveWall Official Releases
            1.0.0 | {hashA.ToLowerInvariant()} | AliveWall-Setup.exe | https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe | Initial Setup
            1.0.0 | {hashC.ToLowerInvariant()} | AliveWall.exe | https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe | Initial App
            1.0.2 | not-a-valid-sha256 | AliveWall-Setup.exe
            v1.1.0 | sha256:{hashB} | AliveWall-Setup.exe | https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Setup.exe | Second release
            """;

        var entries = UpdateService.ParseReleasesManifest(manifest);
        Assert.Equal(3, entries.Count);
        Assert.Equal("1.1.0", entries[0].RawVersion);
        Assert.Equal(hashB, entries[0].Sha256);
        Assert.Equal("AliveWall-Setup.exe", entries[1].FileName);
        Assert.Equal(hashA, entries[1].Sha256);
        Assert.Equal("AliveWall.exe", entries[2].FileName);
        Assert.Equal(hashC, entries[2].Sha256);

        var tmpFile = Path.Combine(Path.GetTempPath(), "AliveWall-sha-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            File.WriteAllText(tmpFile, "AliveWall-Mas_7er");
            var computed = UpdateService.ComputeFileSha256(tmpFile);
            Assert.True(UpdateService.IsValidSha256(computed));
            Assert.Equal(64, computed.Length);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public void ShortcutIconSyncService_WritesAndPrunesDynamicIconFiles()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-IconSync-" + Guid.NewGuid().ToString("N"));
        try
        {
            var svc = new ShortcutIconSyncService(tmpDir);
            byte[] fakeIco = new byte[64];
            fakeIco[2] = 1; // ICO type

            svc.ApplyShortcutIcon(fakeIco, "112233", updateShellShortcuts: false);
            svc.ApplyShortcutIcon(fakeIco, "445566", updateShellShortcuts: false);
            svc.ApplyShortcutIcon(fakeIco, "778899", updateShellShortcuts: false);

            var iconsDir = Path.Combine(tmpDir, "Icons");
            Assert.True(File.Exists(Path.Combine(iconsDir, "alivewall-778899.ico")));
            // Keeps current + 1 previous fallback icon max
            Assert.True(Directory.GetFiles(iconsDir, "alivewall-*.ico").Length <= 2);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void DiscoverService_ParsesCommunityIssueAndBlocksUnsafeExecutables()
    {
        // Safe community submission with GitHub form sections + drag-and-drop preview
        string body = """
            ### Wallpaper Title
            Cosmic Drift

            ### Author
            @star_creator

            ### Category
            Space & Sci-Fi

            ### Format
            WEB

            ### Description
            Glowing nebula clouds reacting to mouse movement.

            ### Download URL or Attachment (.zip, .mp4, .gif, .png, .jpg)
            [CosmicDrift.zip](https://github.com/user-attachments/files/12345/CosmicDrift.zip)

            ### Preview Image (optional)
            ![preview](https://github.com/user-attachments/assets/abc-123-def)
            """;

        var entry = DiscoverService.ParseCommunitySubmission(
            42,
            "[Wallpaper] Cosmic Drift",
            body,
            "star_creator",
            "https://github.com/Alive-tech-group/AliveWalls/issues/42",
            DateTime.UtcNow);

        Assert.NotNull(entry);
        Assert.Equal("Cosmic Drift", entry!.Title);
        Assert.Equal("@star_creator", entry.Author);
        Assert.Equal(WallpaperCategories.SpaceSciFi, entry.Category);
        Assert.Equal("WEB", entry.TypeLabel);
        Assert.True(entry.IsCommunity);
        Assert.Equal("https://github.com/user-attachments/files/12345/CosmicDrift.zip", entry.DownloadUrl);
        Assert.Equal("https://github.com/user-attachments/assets/abc-123-def", entry.PreviewUrl);

        // Strict security filter: executables MUST be blocked!
        Assert.False(DiscoverService.IsSafeDownloadUrl("https://evil.example/malware.exe"));
        Assert.False(DiscoverService.IsSafeDownloadUrl("https://evil.example/payload.bat"));
        Assert.False(DiscoverService.IsSafeDownloadUrl("https://evil.example/script.ps1"));
        Assert.False(DiscoverService.IsSafeDownloadUrl("http://insecure.example/pack.zip"));
        Assert.True(DiscoverService.IsSafeDownloadUrl("https://example.com/scene.zip"));
        Assert.True(DiscoverService.IsSafeDownloadUrl("https://example.com/loop.mp4"));

        // Malicious community issue linking an .exe must be rejected completely
        string unsafeBody = "### Wallpaper Title\nBad Pack\n### Download URL\nhttps://evil.example/trojan.exe";
        var rejected = DiscoverService.ParseCommunitySubmission(99, "Bad Pack", unsafeBody, "baduser", "https://github.com/x/99", DateTime.UtcNow);
        Assert.Null(rejected);
    }

    [Fact]
    public void DiscoverService_ParsesFirestoreDocumentsAndBlocksUnsafeZipUploads()
    {
        string firestoreJson = """
        [
          {
            "document": {
              "name": "projects/alivewall-discover/databases/(default)/documents/discover_wallpapers/wp_1001_abcdef",
              "fields": {
                "title": { "stringValue": "Neon Rain City" },
                "author": { "stringValue": "Mas_7er" },
                "category": { "stringValue": "Cyber & Retro" },
                "typeLabel": { "stringValue": "WEB" },
                "description": { "stringValue": "Interactive neon reflections." },
                "downloadUrl": { "stringValue": "https://files.catbox.moe/neonrain.zip" },
                "previewUrl": { "stringValue": "https://files.catbox.moe/neonrain.jpg" },
                "sizeBytes": { "integerValue": "4194304" },
                "uid": { "stringValue": "anon-uid-1" },
                "hidden": { "booleanValue": false },
                "createdAt": { "timestampValue": "2026-12-30T11:10:00Z" }
              }
            }
          },
          {
            "document": {
              "name": "projects/alivewall-discover/databases/(default)/documents/discover_wallpapers/wp_hidden",
              "fields": {
                "title": { "stringValue": "Moderated Out" },
                "downloadUrl": { "stringValue": "https://files.catbox.moe/hidden.zip" },
                "hidden": { "booleanValue": true }
              }
            }
          },
          {
            "document": {
              "name": "projects/alivewall-discover/databases/(default)/documents/discover_wallpapers/wp_bad_exe",
              "fields": {
                "title": { "stringValue": "Bad Exe" },
                "downloadUrl": { "stringValue": "https://files.catbox.moe/malware.exe" },
                "hidden": { "booleanValue": false }
              }
            }
          }
        ]
        """;

        var items = DiscoverService.ParseFirestoreRunQueryJson(firestoreJson);
        Assert.Single(items);
        Assert.Equal("wp_1001_abcdef", items[0].Id);
        Assert.Equal("Neon Rain City", items[0].Title);
        Assert.Equal("Mas_7er", items[0].Author);
        Assert.Equal(WallpaperCategories.CyberRetro, items[0].Category);
        Assert.Equal("4.0 MB", items[0].SizeLabel);
        Assert.True(items[0].IsCommunity);

        // Verify local upload ZIP safety scanner allows HTML+JS web wallpapers and blocks hidden .exe payloads
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-ZipSafety-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var safeZip = Path.Combine(tmpDir, "safe.zip");
            using (var z = System.IO.Compression.ZipFile.Open(safeZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("index.html").Open())) w.Write("<h1>OK</h1>");
                using (var w = new StreamWriter(z.CreateEntry("scene.js").Open())) w.Write("console.log('ok');");
            }
            DiscoverService.ValidateUploadFile(safeZip, isPreviewImage: false);

            var badZip = Path.Combine(tmpDir, "bad.zip");
            using (var z = System.IO.Compression.ZipFile.Open(badZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("index.html").Open())) w.Write("<h1>Hi</h1>");
                using (var w = new StreamWriter(z.CreateEntry("payload.exe").Open())) w.Write("MZ");
            }
            Assert.Throws<InvalidOperationException>(() => DiscoverService.ValidateUploadFile(badZip, isPreviewImage: false));

            var exeFile = Path.Combine(tmpDir, "evil.exe");
            File.WriteAllText(exeFile, "MZ");
            Assert.Throws<InvalidOperationException>(() => DiscoverService.ValidateUploadFile(exeFile, isPreviewImage: false));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void UpdateService_FormatsDownloadSizeAccuratelyInMegabytes()
    {
        long received = 76_650_905;   // ~73.1 MB
        long total = 235_152_925;     // ~224.3 MB
        string text = UpdateService.FormatDownloadProgress(received, total, 32.6);
        Assert.Equal("Downloading... 73.1 / 224.3 MB (33%)", text);
        Assert.DoesNotContain("2241", text);
        Assert.DoesNotContain("731", text);

        // Sub-MB Smart Delta downloads format cleanly in KB
        string kbText = UpdateService.FormatDownloadProgress(512_000, 900_000, 56.9);
        Assert.Contains("KB", kbText);
        Assert.True(UpdateService.IsDeltaPackageFileName("AliveWall-Update.zip"));
        Assert.False(UpdateService.IsDeltaPackageFileName("AliveWall-Setup.exe"));
    }

    [Fact]
    public void DiscoverService_ExtractsBestAnimatedPreviewFromZipAutomatically()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-ZipPrev-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var zipPath = Path.Combine(tmpDir, "scene.zip");
            using (var z = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("index.html").Open())) w.Write("<h1>Scene</h1>");
                using (var w = new StreamWriter(z.CreateEntry("thumbnail.jpg").Open())) w.Write("JPGDATA");
                using (var w = new StreamWriter(z.CreateEntry("preview.gif").Open())) w.Write("GIF89aDATA");
            }

            var extracted = DiscoverService.TryExtractBestPreviewFromZip(zipPath, tmpDir, "outprev");
            Assert.NotNull(extracted);
            Assert.EndsWith("outprev.gif", extracted!, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(extracted));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void DiscoverService_NormalizesSocialLinksAndParsesCreatorProfiles()
    {
        Assert.Equal("https://t.me/mas_7er", DiscoverService.NormalizeSocialUrl("Telegram", "@mas_7er"));
        Assert.Equal("https://github.com/Alive-tech-group", DiscoverService.NormalizeSocialUrl("GitHub", "Alive-tech-group"));
        Assert.Equal("https://x.com/alivewall", DiscoverService.NormalizeSocialUrl("X / Twitter", "@alivewall"));
        Assert.Equal("https://youtube.com/@mas_7er", DiscoverService.NormalizeSocialUrl("YouTube", "@mas_7er"));
        Assert.Equal("https://t.me/mas_7er", DiscoverService.NormalizeSocialUrl("Telegram", "https://t.me/mas_7er"));
        Assert.Equal("@mas_7er", DiscoverService.NormalizeHandle("mas_7er"));

        string profileJson = """
        {
          "name": "projects/alivewall-discover/databases/(default)/documents/creator_profiles/googleUid123",
          "fields": {
            "uid": { "stringValue": "googleUid123" },
            "displayName": { "stringValue": "Mas_7er" },
            "handle": { "stringValue": "@mas_7er" },
            "bio": { "stringValue": "Creator of AliveWall scenes." },
            "photoUrl": { "stringValue": "https://lh3.googleusercontent.com/a/avatar" },
            "socialLabel": { "stringValue": "Telegram" },
            "socialUrl": { "stringValue": "https://t.me/mas_7er" },
            "updatedAt": { "timestampValue": "2026-12-30T13:00:00Z" }
          }
        }
        """;

        var parsed = DiscoverService.ParseCreatorProfileDocumentJson(profileJson);
        Assert.NotNull(parsed);
        Assert.Equal("Mas_7er", parsed!.DisplayName);
        Assert.Equal("@mas_7er", parsed.Handle);
        Assert.Equal("Telegram", parsed.SocialLabel);
        Assert.Equal("https://t.me/mas_7er", parsed.SocialUrl);
    }

    [Fact]
    public void UpdateService_EnforcesMinBaseAndRuntimeChecksForDeltaJumps()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-DeltaGuard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var fakeExe = Path.Combine(tmpDir, "AliveWall.exe");
            File.WriteAllText(fakeExe, "EXE");

            var deltaEntry = new ReleaseManifestEntry(
                SmartVersion.ParseOrZero("1.0.10"),
                "1.0.10",
                new string('A', 64),
                "AliveWall-Update.zip",
                "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Update.zip",
                "Cumulative update (Smart Delta Update — 0.55 MB) [minBase=1.0.5]");

            Assert.Equal("1.0.5", UpdateService.ExtractMinBaseVersion(deltaEntry.Notes)?.Raw);

            // Missing runtime DLLs must block delta and trigger full Web Installer fallback
            Assert.False(UpdateService.CanApplyDeltaUpdate(fakeExe, SmartVersion.ParseOrZero("1.0.5"), deltaEntry));

            foreach (var f in new[] { "coreclr.dll", "hostfxr.dll", "wpfgfx_cor3.dll", "WebView2Loader.dll", "Wpf.Ui.dll", "NAudio.Core.dll", "AliveWall.dll" })
                File.WriteAllText(Path.Combine(tmpDir, f), "DLL");

            // Jumping from v1.0.5 -> v1.0.10 (skipping 1.0.6..1.0.9) is SAFE with cumulative delta
            Assert.True(UpdateService.CanApplyDeltaUpdate(fakeExe, SmartVersion.ParseOrZero("1.0.5"), deltaEntry));

            // Jumping from v1.0.2 -> v1.0.10 (< minBase 1.0.5) MUST be blocked so full Web Setup runs instead!
            Assert.False(UpdateService.CanApplyDeltaUpdate(fakeExe, SmartVersion.ParseOrZero("1.0.2"), deltaEntry));

            // Future major runtime bump [minBase=2.0.0] MUST block delta for v1.0.9 users
            var majorDelta = deltaEntry with { Notes = "Major .NET upgrade [minBase=2.0.0]" };
            Assert.False(UpdateService.CanApplyDeltaUpdate(fakeExe, SmartVersion.ParseOrZero("1.0.9"), majorDelta));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public async Task WallpaperImporterService_ImportsMegaZipWithNestedZipsWallpaperEngineAndMedia()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-MegaZip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var settings = new SettingsService(Path.Combine(tmpDir, "AppData"));
            var lib = new WallpaperLibraryService(settings);
            var mpv = new MpvBootstrapper(settings);
            var importer = new WallpaperImporterService(settings, lib, mpv);

            // Create two nested .zip wallpapers (one standard HTML, one with LivelyInfo.json)
            var innerZip1 = Path.Combine(tmpDir, "Neon_Grid.zip");
            using (var z = System.IO.Compression.ZipFile.Open(innerZip1, System.IO.Compression.ZipArchiveMode.Create))
            {
                using var w = new StreamWriter(z.CreateEntry("index.html").Open());
                w.Write("<html><body>Neon Grid</body></html>");
            }

            var innerZip2 = Path.Combine(tmpDir, "Starfield_Pack.zip");
            using (var z = System.IO.Compression.ZipFile.Open(innerZip2, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("LivelyInfo.json").Open()))
                    w.Write("""{"Title":"Starfield Custom","Type":1,"FileName":"index.html"}""");
                using (var w = new StreamWriter(z.CreateEntry("index.html").Open()))
                    w.Write("<html><body>Stars</body></html>");
            }

            // Create a single Mega-ZIP containing:
            //  - 2 nested .zip files
            //  - 1 Wallpaper Engine folder (project.json + index.html)
            //  - 1 loose image (.png)
            var megaZip = Path.Combine(tmpDir, "All_Migrated_Pack.zip");
            using (var z = System.IO.Compression.ZipFile.Open(megaZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, innerZip1, "nested/Neon_Grid.zip");
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, innerZip2, "nested/Starfield_Pack.zip");

                using (var w = new StreamWriter(z.CreateEntry("we_scene/project.json").Open()))
                    w.Write("""{"title":"WE Ocean Wave","type":"web","file":"scene.html","description":"From Wallpaper Engine"}""");
                using (var w = new StreamWriter(z.CreateEntry("we_scene/scene.html").Open()))
                    w.Write("<html><body>Ocean</body></html>");

                // Valid tiny 1x1 PNG
                var pngEntry = z.CreateEntry("loose/Sunset_Peak.png").Open();
                using (var bmp = new System.Drawing.Bitmap(4, 4))
                    bmp.Save(pngEntry, System.Drawing.Imaging.ImageFormat.Png);
                pngEntry.Dispose();
            }

            var imported = await importer.ImportManyAsync([megaZip]);
            Assert.Equal(4, imported.Count);
            Assert.Contains(imported, i => i.Title.Contains("Neon Grid", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(imported, i => i.Title == "Starfield Custom");
            Assert.Contains(imported, i => i.Title == "WE Ocean Wave");
            Assert.Contains(imported, i => i.Title.Contains("Sunset Peak", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }
}
