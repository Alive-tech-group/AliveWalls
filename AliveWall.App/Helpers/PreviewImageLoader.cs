using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AliveWall.Core.Models;

namespace AliveWall.App.Helpers;

public readonly record struct GifFrameInfo(BitmapSource Image, int DelayMs);

/// <summary>
/// High-quality, low-memory image loader for wallpaper galleries:
/// - Prefers 24-bit true-color thumbnails (thumbnail.png / thumbnail.jpg) for resting cards.
/// - Properly composites GIF89a delta sub-frames &amp; disposal modes (0/1/2/3) onto the full canvas
///   so optimized GIFs never flash transparent/black holes on hover.
/// - Gently lifts pitch-black (#000000) voids and crushed shadows on ultra-dark scenes so details read clearly.
/// </summary>
public static class PreviewImageLoader
{
    private const int MaxCachedGifs = 8;
    private static readonly LinkedList<string> _lruOrder = new();
    private static readonly Dictionary<string, GifFrameInfo[]> _gifCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, BitmapSource> _staticCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _cacheLock = new();

    // Precomputed perceptual shadow-lift LUTs for ultra-dark scenes (avg luminance < 24)
    private static readonly byte[] ShadowLiftR = BuildShadowLiftLut(13, 0.80);
    private static readonly byte[] ShadowLiftG = BuildShadowLiftLut(16, 0.80);
    private static readonly byte[] ShadowLiftB = BuildShadowLiftLut(28, 0.78);

    private static byte[] BuildShadowLiftLut(int floor, double gamma)
    {
        var lut = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            double norm = Math.Pow(i / 255.0, gamma);
            int val = (int)Math.Round(floor + (255 - floor) * norm);
            lut[i] = (byte)Math.Clamp(val, 0, 255);
        }
        return lut;
    }

    public static ImageSource? LoadStaticFromPath(string? filePath, int decodeWidth = 480)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        if (filePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
        {
            var frames = LoadAllGifFramesFromPath(filePath, filePath);
            if (frames is { Length: > 0 })
                return frames[Math.Min(frames.Length - 1, frames.Length / 3)].Image;
        }

        return TryLoadStaticThumbCached(filePath, filePath, decodeWidth);
    }

    public static ImageSource? LoadStaticFrame(WallpaperItem? item, int decodeWidth = 420)
    {
        if (item is null) return null;

        // 1. Prefer 24-bit true-color thumbnail (thumbnail.png / thumbnail.jpg) whenever available
        if (!string.IsNullOrEmpty(item.ThumbnailPath) && File.Exists(item.ThumbnailPath))
        {
            var thumb = TryLoadStaticThumbCached(item.Id, item.ThumbnailPath, decodeWidth);
            if (thumb is not null) return thumb;
        }

        // 2. Fallback to best composited frame from animated GIF preview
        if (item.HasAnimatedPreview)
        {
            var gifBest = TryLoadBestGifStaticCached(item, decodeWidth);
            if (gifBest is not null) return gifBest;
        }

        return null;
    }

    private static BitmapSource? TryLoadStaticThumbCached(string wallpaperId, string path, int decodeWidth)
    {
        string key;
        try
        {
            key = $"thumb|{wallpaperId}|{decodeWidth}|{File.GetLastWriteTimeUtc(path).Ticks}";
        }
        catch
        {
            return null;
        }

        lock (_cacheLock)
        {
            if (_staticCache.TryGetValue(key, out var cached))
                return cached;
        }

        var loaded = TryLoadAndEnhanceSingleBitmap(path, decodeWidth);
        if (loaded is not null)
        {
            lock (_cacheLock)
            {
                _staticCache[key] = loaded;
            }
        }
        return loaded;
    }

    private static BitmapSource? TryLoadBestGifStaticCached(WallpaperItem item, int decodeWidth)
    {
        string path = item.PreviewPath!;
        string key;
        try
        {
            key = $"gifstatic|{item.Id}|{decodeWidth}|{File.GetLastWriteTimeUtc(path).Ticks}";
        }
        catch
        {
            return null;
        }

        lock (_cacheLock)
        {
            if (_staticCache.TryGetValue(key, out var cached))
                return cached;
        }

        var frames = LoadAllGifFrames(item);
        if (frames is null || frames.Length == 0)
            return TryLoadAndEnhanceSingleBitmap(path, decodeWidth);

        // Pick a rich representative frame (~30% into the loop, or brightest sampled frame)
        BitmapSource best = frames[Math.Min(frames.Length - 1, frames.Length / 3)].Image;
        best.Freeze();

        lock (_cacheLock)
        {
            _staticCache[key] = best;
        }
        return best;
    }

    private static BitmapSource? TryLoadAndEnhanceSingleBitmap(string path, int decodeWidth)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.DecodePixelWidth = decodeWidth;
            bmp.EndInit();
            bmp.Freeze();

            return EnhanceUltraDarkBitmapIfNeeded(bmp);
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource EnhanceUltraDarkBitmapIfNeeded(BitmapSource src)
    {
        try
        {
            BitmapSource bgra = src.Format == PixelFormats.Bgra32
                ? src
                : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

            int w = bgra.PixelWidth;
            int h = bgra.PixelHeight;
            if (w <= 0 || h <= 0) return src;

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);

            if (!NeedsUltraDarkLift(pixels, w * h))
                return src;

            ApplyShadowLiftInPlace(pixels);
            var lifted = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            lifted.Freeze();
            return lifted;
        }
        catch
        {
            return src;
        }
    }

    private static bool NeedsUltraDarkLift(byte[] bgraPixels, int totalPixels)
    {
        int step = Math.Max(1, totalPixels / 1024);
        double lumSum = 0;
        int darkPixels = 0;
        int samples = 0;

        for (int i = 0; i < totalPixels; i += step)
        {
            int p = i * 4;
            double lum = 0.2126 * bgraPixels[p + 2] + 0.7152 * bgraPixels[p + 1] + 0.0722 * bgraPixels[p];
            lumSum += lum;
            if (lum < 14.0) darkPixels++;
            samples++;
        }

        if (samples == 0) return false;
        double avgLum = lumSum / samples;
        double darkRatio = (double)darkPixels / samples;
        return avgLum < 24.0 || darkRatio > 0.68;
    }

    private static void ApplyShadowLiftInPlace(byte[] bgraPixels)
    {
        for (int p = 0; p < bgraPixels.Length - 3; p += 4)
        {
            bgraPixels[p + 0] = ShadowLiftB[bgraPixels[p + 0]];
            bgraPixels[p + 1] = ShadowLiftG[bgraPixels[p + 1]];
            bgraPixels[p + 2] = ShadowLiftR[bgraPixels[p + 2]];
            bgraPixels[p + 3] = 255;
        }
    }

    public static GifFrameInfo[]? LoadAllGifFrames(WallpaperItem? item)
    {
        if (item is null || string.IsNullOrEmpty(item.PreviewPath) || !File.Exists(item.PreviewPath))
            return null;

        return LoadAllGifFramesFromPath(item.Id, item.PreviewPath);
    }

    public static GifFrameInfo[]? LoadAllGifFramesFromPath(string cacheId, string gifPath)
    {
        if (string.IsNullOrEmpty(gifPath) || !File.Exists(gifPath))
            return null;

        string key;
        try
        {
            key = $"{cacheId}|{File.GetLastWriteTimeUtc(gifPath).Ticks}";
        }
        catch
        {
            return null;
        }

        lock (_cacheLock)
        {
            if (_gifCache.TryGetValue(key, out var cached))
            {
                _lruOrder.Remove(key);
                _lruOrder.AddFirst(key);
                return cached;
            }
        }

        try
        {
            using var fs = new FileStream(gifPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            int frameCount = decoder.Frames.Count;
            if (frameCount == 0) return null;

            int canvasW = decoder.Frames[0].PixelWidth;
            int canvasH = decoder.Frames[0].PixelHeight;
            if (decoder.Metadata is BitmapMetadata rootMeta)
            {
                canvasW = Math.Max(canvasW, GetMetaUShort(rootMeta, "/logscrdesc/Width", (ushort)canvasW));
                canvasH = Math.Max(canvasH, GetMetaUShort(rootMeta, "/logscrdesc/Height", (ushort)canvasH));
            }

            int canvasStride = canvasW * 4;
            byte[] canvas = new byte[canvasStride * canvasH];
            // Seed base canvas with deep obsidian-slate instead of harsh transparent/black
            for (int p = 0; p < canvas.Length; p += 4)
            {
                canvas[p + 0] = 28; // B
                canvas[p + 1] = 16; // G
                canvas[p + 2] = 13; // R
                canvas[p + 3] = 255;
            }

            byte[]? prevBackup = null;
            var result = new GifFrameInfo[frameCount];
            bool applyDarkLift = false;

            for (int i = 0; i < frameCount; i++)
            {
                var rawFrame = decoder.Frames[i];
                var meta = rawFrame.Metadata as BitmapMetadata;

                int left = GetMetaUShort(meta, "/imgdesc/Left", 0);
                int top = GetMetaUShort(meta, "/imgdesc/Top", 0);
                byte disposal = GetMetaByte(meta, "/grctlext/Disposal", 1);
                ushort rawDelayCs = GetMetaUShort(meta, "/grctlext/Delay", 8);
                int delayMs = rawDelayCs <= 1 ? 80 : Math.Clamp(rawDelayCs * 10, 30, 500);

                if (disposal == 3)
                {
                    prevBackup ??= new byte[canvas.Length];
                    Buffer.BlockCopy(canvas, 0, prevBackup, 0, canvas.Length);
                }

                BitmapSource bgraFrame = rawFrame.Format == PixelFormats.Bgra32
                    ? rawFrame
                    : new FormatConvertedBitmap(rawFrame, PixelFormats.Bgra32, null, 0);

                int fw = bgraFrame.PixelWidth;
                int fh = bgraFrame.PixelHeight;
                int fStride = fw * 4;
                byte[] fBuf = new byte[fStride * fh];
                bgraFrame.CopyPixels(fBuf, fStride, 0);

                int maxY = Math.Min(fh, canvasH - top);
                int maxX = Math.Min(fw, canvasW - left);
                for (int y = Math.Max(0, -top); y < maxY; y++)
                {
                    int srcRow = y * fStride;
                    int dstRow = (top + y) * canvasStride;
                    for (int x = Math.Max(0, -left); x < maxX; x++)
                    {
                        int sp = srcRow + x * 4;
                        byte sa = fBuf[sp + 3];
                        if (sa == 0) continue; // Keep underlying composited canvas pixel!

                        int dp = dstRow + (left + x) * 4;
                        if (sa == 255)
                        {
                            canvas[dp + 0] = fBuf[sp + 0];
                            canvas[dp + 1] = fBuf[sp + 1];
                            canvas[dp + 2] = fBuf[sp + 2];
                            canvas[dp + 3] = 255;
                        }
                        else
                        {
                            int inv = 255 - sa;
                            canvas[dp + 0] = (byte)((fBuf[sp + 0] * sa + canvas[dp + 0] * inv) / 255);
                            canvas[dp + 1] = (byte)((fBuf[sp + 1] * sa + canvas[dp + 1] * inv) / 255);
                            canvas[dp + 2] = (byte)((fBuf[sp + 2] * sa + canvas[dp + 2] * inv) / 255);
                            canvas[dp + 3] = 255;
                        }
                    }
                }

                if (i == 0)
                    applyDarkLift = NeedsUltraDarkLift(canvas, canvasW * canvasH);

                byte[] snapshot;
                if (applyDarkLift)
                {
                    snapshot = new byte[canvas.Length];
                    Buffer.BlockCopy(canvas, 0, snapshot, 0, canvas.Length);
                    ApplyShadowLiftInPlace(snapshot);
                }
                else
                {
                    snapshot = canvas;
                }

                var composited = BitmapSource.Create(
                    canvasW,
                    canvasH,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    null,
                    snapshot,
                    canvasStride);
                composited.Freeze();
                result[i] = new GifFrameInfo(composited, delayMs);

                // Apply GIF89a disposal rule for next frame
                if (disposal == 2)
                {
                    for (int y = Math.Max(0, -top); y < maxY; y++)
                    {
                        int dstRow = (top + y) * canvasStride;
                        for (int x = Math.Max(0, -left); x < maxX; x++)
                        {
                            int dp = dstRow + (left + x) * 4;
                            canvas[dp + 0] = 28;
                            canvas[dp + 1] = 16;
                            canvas[dp + 2] = 13;
                            canvas[dp + 3] = 255;
                        }
                    }
                }
                else if (disposal == 3 && prevBackup is not null)
                {
                    Buffer.BlockCopy(prevBackup, 0, canvas, 0, canvas.Length);
                }
            }

            lock (_cacheLock)
            {
                while (_lruOrder.Count >= MaxCachedGifs && _lruOrder.Last is not null)
                {
                    var oldest = _lruOrder.Last.Value;
                    _lruOrder.RemoveLast();
                    _gifCache.Remove(oldest);
                }
                _gifCache[key] = result;
                _lruOrder.AddFirst(key);
            }
            return result;
        }
        catch
        {
            return null;
        }
    }

    private static ushort GetMetaUShort(BitmapMetadata? meta, string query, ushort fallback)
    {
        if (meta is null) return fallback;
        try
        {
            if (meta.ContainsQuery(query) && meta.GetQuery(query) is ushort val)
                return val;
        }
        catch { }
        return fallback;
    }

    private static byte GetMetaByte(BitmapMetadata? meta, string query, byte fallback)
    {
        if (meta is null) return fallback;
        try
        {
            if (meta.ContainsQuery(query) && meta.GetQuery(query) is byte val)
                return val;
        }
        catch { }
        return fallback;
    }

    public static void Invalidate(string wallpaperId)
    {
        lock (_cacheLock)
        {
            var keys = _gifCache.Keys.Where(k => k.StartsWith(wallpaperId + "|", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in keys)
            {
                _gifCache.Remove(k);
                _lruOrder.Remove(k);
            }

            var staticKeys = _staticCache.Keys.Where(k => k.Contains($"|{wallpaperId}|", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in staticKeys)
                _staticCache.Remove(k);
        }
    }
}