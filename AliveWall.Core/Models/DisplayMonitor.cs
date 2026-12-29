using System.Drawing;

namespace AliveWall.Core.Models;

public enum WallpaperArrangement
{
    PerMonitor = 0,
    Span = 1,
    Duplicate = 2
}

public class DisplayMonitor
{
    public string DeviceId { get; set; } = "";
    public string FriendlyName { get; set; } = "Display";
    public int Index { get; set; } = 1;
    public bool IsPrimary { get; set; }
    public Rectangle Bounds { get; set; }
    public Rectangle WorkingArea { get; set; }
    public double DpiScale { get; set; } = 1.0;

    public string ResolutionLabel => $"{Bounds.Width} × {Bounds.Height}";
    public string DisplayTitle => IsPrimary ? $"{Index}. {FriendlyName} (Primary)" : $"{Index}. {FriendlyName}";

    public override string ToString() => $"{DisplayTitle} — {ResolutionLabel}";
}
