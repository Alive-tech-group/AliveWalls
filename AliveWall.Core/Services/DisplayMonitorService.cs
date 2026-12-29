using System.Drawing;
using System.Runtime.InteropServices;
using AliveWall.Core.Models;
using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

public sealed class DisplayMonitorService
{
    public IReadOnlyList<DisplayMonitor> GetMonitors()
    {
        var monitors = new List<DisplayMonitor>();
        int index = 1;

        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref Win32.RECT _, IntPtr _) =>
        {
            var mi = new Win32.MONITORINFOEX { cbSize = Marshal.SizeOf<Win32.MONITORINFOEX>() };
            if (Win32.GetMonitorInfo(hMonitor, ref mi))
            {
                double dpiScale = 1.0;
                try
                {
                    if (Win32.GetDpiForMonitor(hMonitor, Win32.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
                        dpiScale = dpiX / 96.0;
                }
                catch
                {
                    dpiScale = 1.0;
                }

                var deviceName = mi.szDevice;
                bool isPrimary = (mi.dwFlags & 1) != 0;
                var friendly = deviceName.Replace(@"\\.\DISPLAY", "Display ");

                monitors.Add(new DisplayMonitor
                {
                    DeviceId = deviceName,
                    FriendlyName = friendly,
                    Index = index++,
                    IsPrimary = isPrimary,
                    Bounds = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom),
                    WorkingArea = Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom),
                    DpiScale = dpiScale
                });
            }
            return true;
        }, IntPtr.Zero);

        // Sort primary first, then left-to-right
        monitors.Sort((a, b) =>
        {
            if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
            int cmp = a.Bounds.Left.CompareTo(b.Bounds.Left);
            return cmp != 0 ? cmp : a.Bounds.Top.CompareTo(b.Bounds.Top);
        });

        for (int i = 0; i < monitors.Count; i++)
            monitors[i].Index = i + 1;

        return monitors;
    }

    public Rectangle GetVirtualScreenBounds()
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0)
            return new Rectangle(0, 0, 1920, 1080);

        int left = monitors.Min(m => m.Bounds.Left);
        int top = monitors.Min(m => m.Bounds.Top);
        int right = monitors.Max(m => m.Bounds.Right);
        int bottom = monitors.Max(m => m.Bounds.Bottom);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    public DisplayMonitor? FindById(string deviceId) =>
        GetMonitors().FirstOrDefault(m => string.Equals(m.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
}
