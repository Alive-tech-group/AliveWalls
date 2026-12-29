using MediaColor = System.Windows.Media.Color;
using MediaColors = System.Windows.Media.Colors;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AliveWall.Core.Services;

/// <summary>
/// Pure-C# looping animated GIF89a writer with per-frame 256-color Median-Cut adaptive palette
/// quantization and serpentine Floyd-Steinberg error-diffusion dithering so dark gradients
/// never collapse to pure black (avoiding WPF GifBitmapEncoder's fixed Halftone256 crush).
/// </summary>
public static class AnimatedGifWriter
{
    public static void SaveLoopingGif(IReadOnlyList<byte[]> pngFrames, string outputPath, int frameDelayCs = 12)
    {
        if (pngFrames.Count == 0)
            throw new ArgumentException("At least one frame is required.", nameof(pngFrames));

        var encoder = new GifBitmapEncoder();
        foreach (var frameBytes in pngFrames)
        {
            using var ms = new MemoryStream(frameBytes);
            var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var quantized = QuantizeFrameAdaptive256(decoder.Frames[0]);
            quantized.Freeze();
            encoder.Frames.Add(BitmapFrame.Create(quantized));
        }

        using var rawStream = new MemoryStream();
        encoder.Save(rawStream);
        byte[] raw = rawStream.ToArray();

        byte[] patched = PatchGifLoopAndTiming(raw, (ushort)Math.Clamp(frameDelayCs, 2, 100));

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = outputPath + ".tmp";
        File.WriteAllBytes(tmp, patched);
        File.Move(tmp, outputPath, overwrite: true);
    }

    public static byte[] PickBestThumbnailFrame(IReadOnlyList<byte[]> pngFrames)
    {
        if (pngFrames.Count == 0)
            throw new ArgumentException("At least one frame is required.", nameof(pngFrames));
        if (pngFrames.Count == 1)
            return pngFrames[0];

        int bestIdx = pngFrames.Count / 2;
        double bestScore = double.MinValue;

        for (int i = 0; i < pngFrames.Count; i++)
        {
            try
            {
                using var ms = new MemoryStream(pngFrames[i]);
                var dec = new PngBitmapDecoder(ms, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                var src = dec.Frames[0];
                BitmapSource bgra = src.Format == PixelFormats.Bgra32
                    ? src
                    : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

                int w = bgra.PixelWidth;
                int h = bgra.PixelHeight;
                int stride = w * 4;
                byte[] buf = new byte[stride * h];
                bgra.CopyPixels(buf, stride, 0);

                int step = Math.Max(1, (w * h) / 2048);
                double lumSum = 0;
                double lumSqSum = 0;
                int nonBlack = 0;
                int count = 0;

                for (int p = 0; p < buf.Length - 3; p += 4 * step)
                {
                    double lum = 0.2126 * buf[p + 2] + 0.7152 * buf[p + 1] + 0.0722 * buf[p];
                    lumSum += lum;
                    lumSqSum += lum * lum;
                    if (lum >= 14.0) nonBlack++;
                    count++;
                }

                if (count == 0) continue;
                double mean = lumSum / count;
                double variance = Math.Max(0, lumSqSum / count - mean * mean);
                double stdDev = Math.Sqrt(variance);
                double nonBlackRatio = (double)nonBlack / count;

                // Prefer frames with healthy visual detail, contrast, and non-black coverage
                double score = mean * 0.55 + stdDev * 1.15 + nonBlackRatio * 45.0;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }
            catch
            {
                // Ignore corrupt candidate frame
            }
        }

        return pngFrames[bestIdx];
    }

    private static BitmapSource QuantizeFrameAdaptive256(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        // Flatten alpha against deep dark slate (#0D1120) so semi-transparent regions never turn harsh pitch-black
        int totalPixels = width * height;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte a = pixels[i + 3];
            if (a < 255)
            {
                pixels[i + 0] = (byte)((pixels[i + 0] * a + 32 * (255 - a)) / 255); // B
                pixels[i + 1] = (byte)((pixels[i + 1] * a + 17 * (255 - a)) / 255); // G
                pixels[i + 2] = (byte)((pixels[i + 2] * a + 13 * (255 - a)) / 255); // R
                pixels[i + 3] = 255;
            }
        }

        var palette = BuildMedianCutPalette(pixels, totalPixels, 256);
        int palCount = palette.Count;

        byte[] palR = new byte[palCount];
        byte[] palG = new byte[palCount];
        byte[] palB = new byte[palCount];
        for (int i = 0; i < palCount; i++)
        {
            palR[i] = palette[i].R;
            palG[i] = palette[i].G;
            palB[i] = palette[i].B;
        }

        // 15-bit RGB (32x32x32) lazy nearest-color cache for instant frame quantization
        short[] lut = new short[32768];
        Array.Fill(lut, (short)-1);

        int FindNearest(int r, int g, int b)
        {
            int key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
            short cached = lut[key];
            if (cached >= 0) return cached;

            int cr = (r & ~7) | 4;
            int cg = (g & ~7) | 4;
            int cb = (b & ~7) | 4;

            int bestIdx = 0;
            int bestDist = int.MaxValue;
            for (int i = 0; i < palCount; i++)
            {
                int dr = cr - palR[i];
                int dg = cg - palG[i];
                int db = cb - palB[i];
                // Perceptual RGB distance weights
                int dist = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                    if (dist == 0) break;
                }
            }

            lut[key] = (short)bestIdx;
            return bestIdx;
        }

        // Serpentine Floyd-Steinberg error diffusion (75% strength prevents speckle while keeping dark gradients smooth)
        byte[] indexed = new byte[totalPixels];
        short[] errR = new short[width + 2];
        short[] errG = new short[width + 2];
        short[] errB = new short[width + 2];
        short[] nextErrR = new short[width + 2];
        short[] nextErrG = new short[width + 2];
        short[] nextErrB = new short[width + 2];

        for (int y = 0; y < height; y++)
        {
            Array.Clear(nextErrR, 0, nextErrR.Length);
            Array.Clear(nextErrG, 0, nextErrG.Length);
            Array.Clear(nextErrB, 0, nextErrB.Length);

            bool leftToRight = (y & 1) == 0;
            int xStart = leftToRight ? 0 : width - 1;
            int xEnd = leftToRight ? width : -1;
            int xStep = leftToRight ? 1 : -1;

            for (int x = xStart; x != xEnd; x += xStep)
            {
                int p = (y * width + x) * 4;
                int ex = x + 1;

                int r = Math.Clamp(pixels[p + 2] + (errR[ex] >> 4), 0, 255);
                int g = Math.Clamp(pixels[p + 1] + (errG[ex] >> 4), 0, 255);
                int b = Math.Clamp(pixels[p + 0] + (errB[ex] >> 4), 0, 255);

                int idx = FindNearest(r, g, b);
                indexed[y * width + x] = (byte)idx;

                // Damped error (3/4 of full residual) for clean smooth gradients
                int dr = ((r - palR[idx]) * 3) >> 2;
                int dg = ((g - palG[idx]) * 3) >> 2;
                int db = ((b - palB[idx]) * 3) >> 2;

                int fwd = ex + xStep;
                int bwd = ex - xStep;

                errR[fwd] = (short)(errR[fwd] + dr * 7);
                errG[fwd] = (short)(errG[fwd] + dg * 7);
                errB[fwd] = (short)(errB[fwd] + db * 7);

                nextErrR[bwd] = (short)(nextErrR[bwd] + dr * 3);
                nextErrG[bwd] = (short)(nextErrG[bwd] + dg * 3);
                nextErrB[bwd] = (short)(nextErrB[bwd] + db * 3);

                nextErrR[ex] = (short)(nextErrR[ex] + dr * 5);
                nextErrG[ex] = (short)(nextErrG[ex] + dg * 5);
                nextErrB[ex] = (short)(nextErrB[ex] + db * 5);

                nextErrR[fwd] = (short)(nextErrR[fwd] + dr);
                nextErrG[fwd] = (short)(nextErrG[fwd] + dg);
                nextErrB[fwd] = (short)(nextErrB[fwd] + db);
            }

            (errR, nextErrR) = (nextErrR, errR);
            (errG, nextErrG) = (nextErrG, errG);
            (errB, nextErrB) = (nextErrB, errB);
        }

        return BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Indexed8,
            new BitmapPalette(palette),
            indexed,
            width);
    }

    private static List<MediaColor> BuildMedianCutPalette(byte[] bgraPixels, int totalPixels, int maxColors)
    {
        int sampleStep = Math.Max(1, totalPixels / 16384);
        var samples = new List<int>(Math.Min(totalPixels, 18000));
        for (int i = 0; i < totalPixels; i += sampleStep)
        {
            int p = i * 4;
            int packed = (bgraPixels[p + 2] << 16) | (bgraPixels[p + 1] << 8) | bgraPixels[p + 0];
            samples.Add(packed);
        }

        if (samples.Count == 0)
            return [MediaColors.Black, MediaColors.White];

        var sampleArray = samples.ToArray();
        var boxes = new List<ColorBox>(maxColors)
        {
            CreateBox(sampleArray, 0, sampleArray.Length)
        };

        while (boxes.Count < maxColors)
        {
            int splitCandidate = -1;
            int bestScore = 0;

            for (int i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (box.Count < 2) continue;
                int maxRange = Math.Max(box.RangeR, Math.Max(box.RangeG, box.RangeB));
                if (maxRange == 0) continue;

                // Prioritize wide color range with population tie-breaker so dark gradients get dedicated shades
                int score = maxRange * 128 + Math.Min(127, box.Count >> 4);
                if (score > bestScore)
                {
                    bestScore = score;
                    splitCandidate = i;
                }
            }

            if (splitCandidate < 0)
                break;

            var target = boxes[splitCandidate];
            int axis = target.RangeG >= target.RangeR && target.RangeG >= target.RangeB
                ? 1
                : (target.RangeR >= target.RangeB ? 0 : 2);

            Array.Sort(sampleArray, target.Start, target.Count, axis switch
            {
                0 => RedComparer.Instance,
                1 => GreenComparer.Instance,
                _ => BlueComparer.Instance
            });

            int mid = target.Start + target.Count / 2;
            boxes[splitCandidate] = CreateBox(sampleArray, target.Start, mid - target.Start);
            boxes.Add(CreateBox(sampleArray, mid, target.Start + target.Count - mid));
        }

        var colors = new List<MediaColor>(boxes.Count);
        foreach (var box in boxes)
        {
            long sumR = 0, sumG = 0, sumB = 0;
            for (int i = box.Start; i < box.Start + box.Count; i++)
            {
                int c = sampleArray[i];
                sumR += (c >> 16) & 0xFF;
                sumG += (c >> 8) & 0xFF;
                sumB += c & 0xFF;
            }
            int cnt = Math.Max(1, box.Count);
            colors.Add(MediaColor.FromRgb(
                (byte)(sumR / cnt),
                (byte)(sumG / cnt),
                (byte)(sumB / cnt)));
        }

        while (colors.Count < 2)
            colors.Add(MediaColors.Black);

        return colors;
    }

    private static ColorBox CreateBox(int[] samples, int start, int count)
    {
        int minR = 255, maxR = 0;
        int minG = 255, maxG = 0;
        int minB = 255, maxB = 0;

        for (int i = start; i < start + count; i++)
        {
            int c = samples[i];
            int r = (c >> 16) & 0xFF;
            int g = (c >> 8) & 0xFF;
            int b = c & 0xFF;
            if (r < minR) minR = r;
            if (r > maxR) maxR = r;
            if (g < minG) minG = g;
            if (g > maxG) maxG = g;
            if (b < minB) minB = b;
            if (b > maxB) maxB = b;
        }

        return new ColorBox(start, count, maxR - minR, maxG - minG, maxB - minB);
    }

    private readonly record struct ColorBox(int Start, int Count, int RangeR, int RangeG, int RangeB);

    private sealed class RedComparer : IComparer<int>
    {
        public static readonly RedComparer Instance = new();
        public int Compare(int a, int b) => ((a >> 16) & 0xFF).CompareTo((b >> 16) & 0xFF);
    }

    private sealed class GreenComparer : IComparer<int>
    {
        public static readonly GreenComparer Instance = new();
        public int Compare(int a, int b) => ((a >> 8) & 0xFF).CompareTo((b >> 8) & 0xFF);
    }

    private sealed class BlueComparer : IComparer<int>
    {
        public static readonly BlueComparer Instance = new();
        public int Compare(int a, int b) => (a & 0xFF).CompareTo(b & 0xFF);
    }

    private static byte[] PatchGifLoopAndTiming(byte[] gif, ushort delayCs)
    {
        if (gif.Length < 14) return gif;

        // Determine end of Logical Screen Descriptor + optional Global Color Table
        int headerEnd = 13;
        byte packed = gif[10];
        bool hasGct = (packed & 0x80) != 0;
        if (hasGct)
        {
            int gctSize = 3 * (1 << ((packed & 0x07) + 1));
            headerEnd += gctSize;
        }
        if (headerEnd > gif.Length) return gif;

        using var output = new MemoryStream(gif.Length + 64 + 128);
        // Copy GIF header + LSD + GCT
        output.Write(gif, 0, headerEnd);

        // Upgrade version to GIF89a
        output.Position = 3;
        output.Write("89a"u8);
        output.Position = headerEnd;

        // Insert NETSCAPE2.0 infinite loop extension
        byte[] netscapeExt =
        [
            0x21, 0xFF, 0x0B,
            (byte)'N', (byte)'E', (byte)'T', (byte)'S', (byte)'C', (byte)'A', (byte)'P', (byte)'E', (byte)'2', (byte)'.', (byte)'0',
            0x03, 0x01, 0x00, 0x00, 0x00
        ];
        output.Write(netscapeExt, 0, netscapeExt.Length);

        byte delayLo = (byte)(delayCs & 0xFF);
        byte delayHi = (byte)((delayCs >> 8) & 0xFF);

        // Walk blocks cleanly to inject/override Graphic Control Extension before each Image Descriptor
        int pos = headerEnd;
        bool gceWrittenForNextImage = false;

        while (pos < gif.Length)
        {
            byte introducer = gif[pos];
            if (introducer == 0x3B) // Trailer
            {
                output.WriteByte(0x3B);
                break;
            }
            else if (introducer == 0x21) // Extension block
            {
                if (pos + 1 >= gif.Length) break;
                byte label = gif[pos + 1];

                if (label == 0xF9 && pos + 8 <= gif.Length) // Existing GCE -> overwrite delay
                {
                    output.WriteByte(0x21);
                    output.WriteByte(0xF9);
                    output.WriteByte(0x04);
                    output.WriteByte(0x04); // disposal = 1 (do not dispose)
                    output.WriteByte(delayLo);
                    output.WriteByte(delayHi);
                    output.WriteByte(0x00); // transparent index
                    output.WriteByte(0x00); // block terminator
                    pos += 8;
                    gceWrittenForNextImage = true;
                    continue;
                }

                // Skip/copy other extension block verbatim (except duplicate NETSCAPE2.0)
                int blockEnd = SkipExtensionBlock(gif, pos);
                bool isNetscape = label == 0xFF && pos + 14 <= gif.Length &&
                                  gif[pos + 3] == 'N' && gif[pos + 4] == 'E' && gif[pos + 5] == 'T';
                if (!isNetscape)
                    output.Write(gif, pos, blockEnd - pos);
                pos = blockEnd;
            }
            else if (introducer == 0x2C) // Image Descriptor
            {
                if (!gceWrittenForNextImage)
                {
                    output.WriteByte(0x21);
                    output.WriteByte(0xF9);
                    output.WriteByte(0x04);
                    output.WriteByte(0x04);
                    output.WriteByte(delayLo);
                    output.WriteByte(delayHi);
                    output.WriteByte(0x00);
                    output.WriteByte(0x00);
                }
                gceWrittenForNextImage = false;

                int imgEnd = SkipImageBlock(gif, pos);
                output.Write(gif, pos, imgEnd - pos);
                pos = imgEnd;
            }
            else
            {
                // Unknown byte — copy remainder safely and stop
                output.Write(gif, pos, gif.Length - pos);
                break;
            }
        }

        return output.ToArray();
    }

    private static int SkipExtensionBlock(byte[] gif, int pos)
    {
        pos += 2; // introducer + label
        while (pos < gif.Length)
        {
            int len = gif[pos++];
            if (len == 0) break;
            pos += len;
        }
        return Math.Min(pos, gif.Length);
    }

    private static int SkipImageBlock(byte[] gif, int pos)
    {
        if (pos + 10 > gif.Length) return gif.Length;
        byte packed = gif[pos + 9];
        pos += 10;
        if ((packed & 0x80) != 0) // Local Color Table
        {
            int lctSize = 3 * (1 << ((packed & 0x07) + 1));
            pos += lctSize;
        }
        if (pos >= gif.Length) return gif.Length;
        pos++; // LZW min code size
        while (pos < gif.Length)
        {
            int len = gif[pos++];
            if (len == 0) break;
            pos += len;
        }
        return Math.Min(pos, gif.Length);
    }
}