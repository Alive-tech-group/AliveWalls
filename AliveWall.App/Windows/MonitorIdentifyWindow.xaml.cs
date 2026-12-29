using System.Windows;
using AliveWall.Core.Models;

namespace AliveWall.App.Windows;

public partial class MonitorIdentifyWindow : Window
{
    public MonitorIdentifyWindow(DisplayMonitor monitor)
    {
        InitializeComponent();
        NumberText.Text = monitor.Index.ToString();
        LabelText.Text = $"{monitor.FriendlyName} • {monitor.ResolutionLabel}";

        // Place in center of monitor (scaled by DPI)
        double cx = monitor.Bounds.Left / monitor.DpiScale + (monitor.Bounds.Width / monitor.DpiScale - 220) / 2.0;
        double cy = monitor.Bounds.Top / monitor.DpiScale + (monitor.Bounds.Height / monitor.DpiScale - 160) / 2.0;
        Left = cx;
        Top = cy;
    }

    public static async Task ShowAllAsync(IReadOnlyList<DisplayMonitor> monitors)
    {
        var windows = monitors.Select(m => new MonitorIdentifyWindow(m)).ToList();
        foreach (var w in windows) w.Show();
        await Task.Delay(2400);
        foreach (var w in windows)
        {
            try { w.Close(); } catch { }
        }
    }
}
