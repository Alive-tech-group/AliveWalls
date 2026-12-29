using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using AliveWall.Core.Models;
using AliveWall.Core.Native;
using Microsoft.Win32;

namespace AliveWall.Core.Services;

/// <summary>
/// Syncs the active live wallpaper to:
/// 1. Windows 11 static desktop wallpaper (%LocalAppData%\AliveWall\mica-backdrop.png)
///    captured at native full resolution (lossless PNG) so native Mica/Acrylic layers
///    across ALL Windows apps and the desktop stay razor sharp.
/// 2. Windows 11 system accent color (DWM + Explorer AccentPalette + ImmersiveColorSet broadcast)
///    using vibrant dominant hue extraction.
/// </summary>
public sealed class SystemWallpaperSyncService
{
    private readonly SettingsService _settings;
    public string BackdropPath { get; }
    private string LegacyJpgBackdropPath { get; }

    public SystemWallpaperSyncService(SettingsService settings)
    {
        _settings = settings;
        BackdropPath = Path.Combine(settings.AppDataDirectory, "mica-backdrop.png");
        LegacyJpgBackdropPath = Path.Combine(settings.AppDataDirectory, "mica-backdrop.jpg");
    }

    public bool SyncFromWallpaper(WallpaperItem item, AppSettings settings, out Color? extractedAccent)
    {
        extractedAccent = null;
        if (!settings.SyncWindowsWallpaperForMica && !settings.SyncWindowsAccentColor && !settings.SyncWindowsLockScreen)
            return false;

        var visualPath = ResolveBestVisualSource(item);
        if (string.IsNullOrEmpty(visualPath) || !File.Exists(visualPath))
            return false;

        try
        {
            using var frame = LoadBestBitmapFrame(visualPath);
            if (frame is null) return false;

            bool isStaticFullResPhoto =
                (item.Type is WallpaperType.Image or WallpaperType.DepthPhoto) ||
                frame.Width >= 1000;

            bool wallpaperApplied = false;
            if ((settings.SyncWindowsWallpaperForMica || settings.SyncWindowsLockScreen) && isStaticFullResPhoto)
            {
                if (settings.SyncWindowsWallpaperForMica)
                    BackupOriginalWallpaperIfNeeded(settings);
                SaveBackdropPng(frame, BackdropPath);
                if (settings.SyncWindowsWallpaperForMica)
                {
                    ApplyDesktopWallpaper(BackdropPath);
                    wallpaperApplied = true;
                }
                if (settings.SyncWindowsLockScreen)
                    _ = TryApplyLockScreenAsync(BackdropPath);
            }

            var accent = ExtractDominantAccentColor(frame, item.AccentHex);
            extractedAccent = accent;
            if (settings.SyncWindowsAccentColor)
                ApplyWindowsAccentColor(accent);

            return wallpaperApplied || extractedAccent.HasValue;
        }
        catch
        {
            return false;
        }
    }

    public bool SyncFromFullResFile(string imagePath, WallpaperItem item, AppSettings settings, out Color? extractedAccent)
    {
        extractedAccent = null;
        if (!settings.SyncWindowsWallpaperForMica && !settings.SyncWindowsAccentColor && !settings.SyncWindowsLockScreen)
            return false;

        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return false;

        try
        {
            using var frame = LoadBestBitmapFrame(imagePath);
            if (frame is null) return false;

            bool wallpaperApplied = false;
            if (settings.SyncWindowsWallpaperForMica || settings.SyncWindowsLockScreen)
            {
                if (settings.SyncWindowsWallpaperForMica)
                    BackupOriginalWallpaperIfNeeded(settings);
                SaveBackdropPng(frame, BackdropPath);
                if (settings.SyncWindowsWallpaperForMica)
                {
                    ApplyDesktopWallpaper(BackdropPath);
                    wallpaperApplied = true;
                }
                if (settings.SyncWindowsLockScreen)
                    _ = TryApplyLockScreenAsync(BackdropPath);
            }

            var accent = ExtractDominantAccentColor(frame, item.AccentHex);
            extractedAccent = accent;
            if (settings.SyncWindowsAccentColor)
                ApplyWindowsAccentColor(accent);

            return wallpaperApplied || extractedAccent.HasValue;
        }
        catch
        {
            return false;
        }
    }

    public bool SyncFromFullResImageBytes(byte[] imageBytes, WallpaperItem item, AppSettings settings, out Color? extractedAccent)
    {
        extractedAccent = null;
        if (!settings.SyncWindowsWallpaperForMica && !settings.SyncWindowsAccentColor && !settings.SyncWindowsLockScreen)
            return false;

        if (imageBytes is null || imageBytes.Length == 0)
            return false;

        try
        {
            using var ms = new MemoryStream(imageBytes);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            using var frame = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(frame))
            {
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }

            bool wallpaperApplied = false;
            if (settings.SyncWindowsWallpaperForMica || settings.SyncWindowsLockScreen)
            {
                if (settings.SyncWindowsWallpaperForMica)
                    BackupOriginalWallpaperIfNeeded(settings);
                WriteAtomicPngBytes(imageBytes, img, frame, BackdropPath);
                if (settings.SyncWindowsWallpaperForMica)
                {
                    ApplyDesktopWallpaper(BackdropPath);
                    wallpaperApplied = true;
                }
                if (settings.SyncWindowsLockScreen)
                    _ = TryApplyLockScreenAsync(BackdropPath);
            }

            var accent = ExtractDominantAccentColor(frame, item.AccentHex);
            extractedAccent = accent;
            if (settings.SyncWindowsAccentColor)
                ApplyWindowsAccentColor(accent);

            return wallpaperApplied || extractedAccent.HasValue;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> TryApplyLockScreenAsync(string? imagePath = null)
    {
        var target = string.IsNullOrWhiteSpace(imagePath) ? BackdropPath : imagePath;
        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            return false;

        try
        {
            var fullPath = Path.GetFullPath(target);
            var storageFile = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(fullPath);
            await global::Windows.System.UserProfile.LockScreen.SetImageFileAsync(storageFile);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public Color? ExtractAccentFromImageBytes(byte[] imageBytes, string? fallbackHex = "#5C76FF")
    {
        if (imageBytes is null || imageBytes.Length == 0) return null;
        try
        {
            using var ms = new MemoryStream(imageBytes);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            using var frame = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(frame))
            {
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            return ExtractDominantAccentColor(frame, fallbackHex);
        }
        catch
        {
            return null;
        }
    }

    public Color ExtractAccentFromWallpaper(WallpaperItem item)
    {
        try
        {
            var visualPath = ResolveBestVisualSource(item);
            if (!string.IsNullOrEmpty(visualPath) && File.Exists(visualPath))
            {
                using var frame = LoadBestBitmapFrame(visualPath);
                if (frame is not null)
                    return ExtractDominantAccentColor(frame, item.AccentHex);
            }
        }
        catch { }

        try { return ColorTranslator.FromHtml(item.AccentHex ?? "#8B9BFF"); }
        catch { return Color.FromArgb(139, 155, 255); }
    }

    public static string? ResolveOriginalPhotoPath(WallpaperItem item)
    {
        if (item.Type == WallpaperType.Image && File.Exists(item.SourcePath))
            return item.SourcePath;

        if (item.Type == WallpaperType.DepthPhoto && Directory.Exists(item.FolderPath))
        {
            var photo = Directory.EnumerateFiles(item.FolderPath, "photo.*").FirstOrDefault();
            if (photo is not null) return photo;
        }

        return null;
    }

    public void RestoreOriginalWallpaperIfSaved(AppSettings settings)
    {
        try
        {
            var orig = settings.OriginalWindowsWallpaperPath;
            if (!string.IsNullOrWhiteSpace(orig) &&
                File.Exists(orig) &&
                !IsOwnBackdropPath(orig))
            {
                ApplyDesktopWallpaper(orig);
            }
        }
        catch { }
    }

    private void BackupOriginalWallpaperIfNeeded(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.OriginalWindowsWallpaperPath))
            return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", false);
            var current = key?.GetValue("WallPaper")?.ToString();
            if (!string.IsNullOrWhiteSpace(current) &&
                !IsOwnBackdropPath(current))
            {
                settings.OriginalWindowsWallpaperPath = current;
                _settings.Save();
            }
        }
        catch { }
    }

    private bool IsOwnBackdropPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return string.Equals(full, Path.GetFullPath(BackdropPath), StringComparison.OrdinalIgnoreCase)
                || string.Equals(full, Path.GetFullPath(LegacyJpgBackdropPath), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyDesktopWallpaper(string path)
    {
        Win32.SystemParametersInfo(
            Win32.SPI_SETDESKWALLPAPER,
            0,
            path,
            Win32.SPIF_UPDATEINIFILE | Win32.SPIF_SENDCHANGE);
    }

    private static string? ResolveBestVisualSource(WallpaperItem item)
    {
        if (item.Type is WallpaperType.Image or WallpaperType.DepthPhoto)
        {
            if (item.Type == WallpaperType.Image && File.Exists(item.SourcePath))
                return item.SourcePath;

            if (Directory.Exists(item.FolderPath))
            {
                var photo = Directory.EnumerateFiles(item.FolderPath, "photo.*").FirstOrDefault();
                if (photo is not null) return photo;
            }
        }

        if (item.HasAnimatedPreview)
            return item.PreviewPath;

        if (!string.IsNullOrEmpty(item.ThumbnailPath) && File.Exists(item.ThumbnailPath))
            return item.ThumbnailPath;

        return null;
    }

    private static Bitmap? LoadBestBitmapFrame(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var img = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);

            // Pick a lively frame from animated GIFs (around 25% in)
            if (img.FrameDimensionsList.Contains(FrameDimension.Time.Guid))
            {
                int count = img.GetFrameCount(FrameDimension.Time);
                if (count > 1)
                    img.SelectActiveFrame(FrameDimension.Time, Math.Min(count - 1, count / 4));
            }

            var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.DrawImage(img, 0, 0, img.Width, img.Height);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static void SaveBackdropPng(Bitmap source, string destPath)
    {
        var dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tmp = destPath + ".tmp";
        source.Save(tmp, ImageFormat.Png);
        File.Move(tmp, destPath, overwrite: true);
    }

    private static void WriteAtomicPngBytes(byte[] rawBytes, Image decodedImage, Bitmap fallbackBitmap, string destPath)
    {
        var dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tmp = destPath + ".tmp";
        if (decodedImage.RawFormat.Guid == ImageFormat.Png.Guid)
        {
            File.WriteAllBytes(tmp, rawBytes);
        }
        else
        {
            fallbackBitmap.Save(tmp, ImageFormat.Png);
        }
        File.Move(tmp, destPath, overwrite: true);
    }

    public static Color ExtractDominantAccentColor(Bitmap source, string? fallbackHex = "#5C76FF")
    {
        const int sw = 64, sh = 36;
        using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(source, 0, 0, sw, sh);
        }

        const int bins = 24; // 15° per hue bucket
        double[] weightSum = new double[bins];
        double[] rSum = new double[bins];
        double[] gSum = new double[bins];
        double[] bSum = new double[bins];

        for (int y = 0; y < sh; y++)
        {
            for (int x = 0; x < sw; x++)
            {
                var c = small.GetPixel(x, y);
                RgbToHsv(c.R, c.G, c.B, out double h, out double s, out double v);
                if (s < 0.16 || v < 0.16) continue;

                // Favor vibrant mid-bright hues over washed highlights or dark shadows
                double vWeight = 1.0 - Math.Abs(v - 0.65) * 0.8;
                double w = Math.Pow(s, 1.6) * Math.Max(0.2, vWeight);
                int bin = (int)(h / 15.0) % bins;
                weightSum[bin] += w;
                rSum[bin] += c.R * w;
                gSum[bin] += c.G * w;
                bSum[bin] += c.B * w;
            }
        }

        int best = -1;
        double bestWeight = 0;
        for (int i = 0; i < bins; i++)
        {
            if (weightSum[i] > bestWeight)
            {
                bestWeight = weightSum[i];
                best = i;
            }
        }

        if (best < 0 || bestWeight < 0.05)
        {
            try { return ColorTranslator.FromHtml(fallbackHex ?? "#5C76FF"); }
            catch { return Color.FromArgb(92, 118, 255); }
        }

        byte avgR = (byte)Math.Clamp(rSum[best] / bestWeight, 0, 255);
        byte avgG = (byte)Math.Clamp(gSum[best] / bestWeight, 0, 255);
        byte avgB = (byte)Math.Clamp(bSum[best] / bestWeight, 0, 255);

        RgbToHsl(avgR, avgG, avgB, out double fh, out double fs, out double fl);
        // Clamp into a crisp, harmonious Windows 11 Fluent accent range
        fs = Math.Clamp(fs, 0.48, 0.85);
        fl = Math.Clamp(fl, 0.42, 0.56);
        return HslToRgb(fh, fs, fl);
    }

    private static void ApplyWindowsAccentColor(Color accent)
    {
        // Build 8-entry Windows 11 AccentPalette (RGBA bytes, 32 bytes total)
        RgbToHsl(accent.R, accent.G, accent.B, out double h, out double s, out double l);
        double[] lumLevels = [0.84, 0.72, 0.60, l, Math.Max(0.28, l - 0.10), Math.Max(0.20, l - 0.20), Math.Max(0.14, l - 0.28), Math.Max(0.10, l - 0.34)];

        byte[] palette = new byte[32];
        for (int i = 0; i < 8; i++)
        {
            var shade = HslToRgb(h, Math.Clamp(s, 0.42, 0.88), lumLevels[i]);
            palette[i * 4 + 0] = shade.R;
            palette[i * 4 + 1] = shade.G;
            palette[i * 4 + 2] = shade.B;
            palette[i * 4 + 3] = 0xFF;
        }

        uint abgr = 0xFF000000u | ((uint)accent.B << 16) | ((uint)accent.G << 8) | accent.R;
        uint argb = 0xC4000000u | ((uint)accent.R << 16) | ((uint)accent.G << 8) | accent.B;
        var darkMenu = HslToRgb(h, Math.Clamp(s, 0.42, 0.82), Math.Max(0.24, l - 0.14));
        uint startAbgr = 0xFF000000u | ((uint)darkMenu.B << 16) | ((uint)darkMenu.G << 8) | darkMenu.R;

        try
        {
            using var dwm = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\DWM");
            dwm?.SetValue("AccentColor", unchecked((int)abgr), RegistryValueKind.DWord);
            dwm?.SetValue("ColorizationColor", unchecked((int)argb), RegistryValueKind.DWord);
            dwm?.SetValue("ColorizationAfterglow", unchecked((int)argb), RegistryValueKind.DWord);
            dwm?.SetValue("EnableWindowColorization", 1, RegistryValueKind.DWord);
        }
        catch { }

        try
        {
            using var acc = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            acc?.SetValue("AccentColorMenu", unchecked((int)abgr), RegistryValueKind.DWord);
            acc?.SetValue("StartColorMenu", unchecked((int)startAbgr), RegistryValueKind.DWord);
            acc?.SetValue("AccentPalette", palette, RegistryValueKind.Binary);
        }
        catch { }

        // Notify Explorer, Settings, and running Fluent apps immediately (non-blocking 150ms timeout)
        Win32.SendMessageTimeout(Win32.HWND_BROADCAST, Win32.WM_DWMCOLORIZATIONCOLORCHANGED, new IntPtr(unchecked((int)argb)), new IntPtr(1), Win32.SMTO_ABORTIFHUNG, 150, out _);
        Win32.SendMessageTimeout(Win32.HWND_BROADCAST, Win32.WM_SETTINGCHANGE, IntPtr.Zero, "ImmersiveColorSet", Win32.SMTO_ABORTIFHUNG, 150, out _);
    }

    private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double delta = max - min;
        v = max;
        s = max <= 0 ? 0 : delta / max;
        if (delta <= 0.0001) { h = 0; return; }
        if (Math.Abs(max - rd) < 0.0001) h = 60.0 * (((gd - bd) / delta) % 6.0);
        else if (Math.Abs(max - gd) < 0.0001) h = 60.0 * ((bd - rd) / delta + 2.0);
        else h = 60.0 * ((rd - gd) / delta + 4.0);
        if (h < 0) h += 360.0;
    }

    private static void RgbToHsl(byte r, byte g, byte b, out double h, out double s, out double l)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double delta = max - min;
        l = (max + min) / 2.0;
        if (delta <= 0.0001) { h = 0; s = 0; return; }
        s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
        if (Math.Abs(max - rd) < 0.0001) h = 60.0 * (((gd - bd) / delta) % 6.0);
        else if (Math.Abs(max - gd) < 0.0001) h = 60.0 * ((bd - rd) / delta + 2.0);
        else h = 60.0 * ((rd - gd) / delta + 4.0);
        if (h < 0) h += 360.0;
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = l - c / 2.0;
        double r1 = 0, g1 = 0, b1 = 0;
        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }
        return Color.FromArgb(
            (byte)Math.Clamp((r1 + m) * 255.0, 0, 255),
            (byte)Math.Clamp((g1 + m) * 255.0, 0, 255),
            (byte)Math.Clamp((b1 + m) * 255.0, 0, 255));
    }
}
