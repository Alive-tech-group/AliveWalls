using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AliveWall.App.Helpers;

/// <summary>
/// Renders AliveWall's vector "A" logo dynamically using the active wallpaper's accent color
/// so the TitleBar icon, Taskbar icon, System Tray icon, and About logo adapt seamlessly.
/// </summary>
public static class AppIconRenderer
{
    private const string MarkPathData =
        "M112,340 L218,164 Q256,103 294,164 L400,340 Q357,367 322,328 L256,239 L190,328 Q155,367 112,340 Z";

    private static readonly Geometry FrozenMarkGeometry = BuildFrozenMarkGeometry();
    private static readonly RectangleGeometry FrozenBgGeometry = BuildFrozenBgGeometry();

    private static Geometry BuildFrozenMarkGeometry()
    {
        var g = Geometry.Parse(MarkPathData);
        g.Freeze();
        return g;
    }

    private static RectangleGeometry BuildFrozenBgGeometry()
    {
        var g = new RectangleGeometry(new Rect(0, 0, 512, 512), 112, 112);
        g.Freeze();
        return g;
    }

    public static ImageSource RenderWpfImage(System.Drawing.Color accent, int size = 128)
    {
        var rtb = RenderBitmap(accent, size);
        rtb.Freeze();
        return rtb;
    }

    public static (System.Drawing.Icon Icon, IntPtr HIcon) RenderTrayIcon(System.Drawing.Color accent, int size = 32)
    {
        var rtb = RenderBitmap(accent, size);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var ms = new MemoryStream();
        encoder.Save(ms);
        ms.Position = 0;

        using var bmp = new System.Drawing.Bitmap(ms);
        IntPtr hIcon = bmp.GetHicon();
        var icon = System.Drawing.Icon.FromHandle(hIcon);
        return (icon, hIcon);
    }

    /// <summary>
    /// Builds a standard Windows multi-resolution PNG-compressed .ico file (16, 32, 48, 256 px)
    /// for crisp Start Menu, Desktop, and pinned Taskbar shortcut icons at every DPI scale.
    /// </summary>
    public static byte[] RenderMultiSizeIcoBytes(System.Drawing.Color accent)
    {
        int[] sizes = [16, 32, 48, 256];
        var pngBlobs = new byte[sizes.Length][];

        for (int i = 0; i < sizes.Length; i++)
        {
            var rtb = RenderBitmap(accent, sizes[i]);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            pngBlobs[i] = ms.ToArray();
        }

        using var ico = new MemoryStream();
        using var bw = new BinaryWriter(ico);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0);              // Reserved
        bw.Write((ushort)1);              // Type = 1 (ICO)
        bw.Write((ushort)sizes.Length);   // Image count

        int offset = 6 + (16 * sizes.Length);
        for (int i = 0; i < sizes.Length; i++)
        {
            byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
            bw.Write(dim);                // Width (0 = 256)
            bw.Write(dim);                // Height (0 = 256)
            bw.Write((byte)0);            // Color palette count
            bw.Write((byte)0);            // Reserved
            bw.Write((ushort)1);          // Color planes
            bw.Write((ushort)32);         // Bits per pixel
            bw.Write((uint)pngBlobs[i].Length);
            bw.Write((uint)offset);
            offset += pngBlobs[i].Length;
        }

        for (int i = 0; i < pngBlobs.Length; i++)
            bw.Write(pngBlobs[i]);

        bw.Flush();
        return ico.ToArray();
    }

    private static RenderTargetBitmap RenderBitmap(System.Drawing.Color accent, int size)
    {
        ComputePalette(accent, out var bgColor, out var markColor);

        var bgBrush = new SolidColorBrush(bgColor);
        bgBrush.Freeze();

        var markBrush = new SolidColorBrush(markColor);
        markBrush.Freeze();

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 512.0, size / 512.0));
            dc.DrawGeometry(bgBrush, null, FrozenBgGeometry);
            dc.DrawGeometry(markBrush, null, FrozenMarkGeometry);
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return rtb;
    }

    private static void ComputePalette(System.Drawing.Color accent, out Color bgColor, out Color markColor)
    {
        RgbToHsl(accent.R, accent.G, accent.B, out double h, out double s, out _);

        if (s < 0.08)
        {
            bgColor = Color.FromRgb(0x14, 0x16, 0x1D);
            markColor = Color.FromRgb(0xE2, 0xE8, 0xF0);
            return;
        }

        bgColor = HslToWpfColor(h, Math.Clamp(s * 0.45, 0.24, 0.50), 0.10);
        markColor = HslToWpfColor(h, Math.Clamp(s * 1.00, 0.68, 0.94), 0.72);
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

    private static Color HslToWpfColor(double h, double s, double l)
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
        return Color.FromRgb(
            (byte)Math.Clamp((r1 + m) * 255.0, 0, 255),
            (byte)Math.Clamp((g1 + m) * 255.0, 0, 255),
            (byte)Math.Clamp((b1 + m) * 255.0, 0, 255));
    }
}
