using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AliveWall.Core.Models;
using AliveWall.Core.Native;
using AliveWall.Core.Services;

namespace AliveWall.App.Windows;

public partial class DesktopWidgetWindow : Window
{
    private readonly DesktopHostService _desktopHost;
    private readonly DispatcherTimer _clockTimer;
    private IntPtr _hwnd;
    private Rectangle _bounds;
    private bool _use24Hour = true;

    public DesktopWidgetWindow(DesktopHostService desktopHost, Rectangle physicalBounds)
    {
        InitializeComponent();
        _desktopHost = desktopHost;
        _bounds = physicalBounds;

        _clockTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += (_, _) => UpdateClock();
        UpdateClock();
    }

    public void AttachToDesktop(Rectangle physicalBounds, AppSettings settings)
    {
        _bounds = physicalBounds;
        var helper = new WindowInteropHelper(this);
        _hwnd = helper.EnsureHandle();

        if (!IsVisible) Show();
        _clockTimer.Start();

        _desktopHost.AttachWallpaperWindow(_hwnd, physicalBounds, useLayered: false);

        long ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE).ToInt64();
        ex |= Win32.WS_EX_TRANSPARENT | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));

        ApplySettings(settings);
    }

    public void ApplySettings(AppSettings settings)
    {
        _use24Hour = settings.DesktopOverlayUse24Hour;
        ClockPanel.Visibility = settings.DesktopOverlayShowClock ? Visibility.Visible : Visibility.Collapsed;
        DateText.Visibility = settings.DesktopOverlayShowDate ? Visibility.Visible : Visibility.Collapsed;

        double scale = Math.Clamp((settings.DesktopOverlayScalePercent <= 0 ? 100 : settings.DesktopOverlayScalePercent) / 100.0, 0.75, 1.35);
        OverlayScaleTransform.ScaleX = scale;
        OverlayScaleTransform.ScaleY = scale;

        double opacity = Math.Clamp((settings.DesktopOverlayOpacityPercent <= 0 ? 95 : settings.DesktopOverlayOpacityPercent) / 100.0, 0.40, 1.0);
        OverlayStack.Opacity = opacity;

        var hAlign = settings.DesktopOverlayPosition is DesktopOverlayPosition.TopLeft or DesktopOverlayPosition.BottomLeft
            ? HorizontalAlignment.Left
            : HorizontalAlignment.Right;
        var vAlign = settings.DesktopOverlayPosition is DesktopOverlayPosition.BottomLeft or DesktopOverlayPosition.BottomRight
            ? VerticalAlignment.Bottom
            : VerticalAlignment.Top;

        OverlayStack.HorizontalAlignment = hAlign;
        OverlayStack.VerticalAlignment = vAlign;
        OverlayStack.Margin = vAlign == VerticalAlignment.Bottom
            ? new Thickness(44, 44, 44, 72)
            : new Thickness(44);

        TimeText.HorizontalAlignment = hAlign;
        DateText.HorizontalAlignment = hAlign;
        StatsBadge.HorizontalAlignment = hAlign;
        MediaCard.HorizontalAlignment = hAlign;

        if (!settings.DesktopOverlayShowSystemStats)
            StatsBadge.Visibility = Visibility.Collapsed;
        if (!settings.DesktopOverlayShowNowPlaying)
            MediaCard.Visibility = Visibility.Collapsed;

        UpdateClock();
    }

    public void UpdateSystemStats(ResourceUsageSnapshot snap, bool showStats)
    {
        if (!showStats)
        {
            StatsBadge.Visibility = Visibility.Collapsed;
            return;
        }

        StatsBadgeText.Text = $"Engine • {snap.CpuPercent:0.0}% CPU • {snap.MemoryMb:0} MB";
        StatsBadge.Visibility = Visibility.Visible;
    }

    public void ReattachZOrder()
    {
        if (_hwnd == IntPtr.Zero || !Win32.IsWindow(_hwnd)) return;
        _desktopHost.AttachWallpaperWindow(_hwnd, _bounds, useLayered: false);
        long ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE).ToInt64();
        ex |= Win32.WS_EX_TRANSPARENT | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
    }

    public void UpdateBounds(Rectangle physicalBounds)
    {
        _bounds = physicalBounds;
        if (_hwnd != IntPtr.Zero)
            _desktopHost.UpdateWallpaperBounds(_hwnd, physicalBounds);
    }

    public void UpdateNowPlaying(string? json, bool showNowPlaying)
    {
        if (!showNowPlaying || string.IsNullOrWhiteSpace(json) || json == "null")
        {
            MediaCard.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string title = root.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(title))
            {
                MediaCard.Visibility = Visibility.Collapsed;
                return;
            }

            string artist = root.TryGetProperty("Artist", out var a) ? a.GetString() ?? "" : "";
            bool isPlaying = root.TryGetProperty("IsPlaying", out var ip) && ip.GetBoolean();
            string thumbB64 = root.TryGetProperty("Thumbnail", out var th) ? th.GetString() ?? "" : "";

            TrackTitleText.Text = title;
            TrackArtistText.Text = string.IsNullOrWhiteSpace(artist) ? "Windows Media" : artist;
            MediaStatusText.Text = isPlaying ? "NOW PLAYING" : "PAUSED";
            PlayingDot.Fill = new SolidColorBrush(isPlaying
                ? System.Windows.Media.Color.FromRgb(52, 211, 153)
                : System.Windows.Media.Color.FromRgb(251, 191, 36));

            if (!string.IsNullOrWhiteSpace(thumbB64))
            {
                var bytes = Convert.FromBase64String(thumbB64);
                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.DecodePixelWidth = 120;
                bmp.EndInit();
                bmp.Freeze();
                AlbumArtImg.Source = bmp;
                AlbumArtImg.Visibility = Visibility.Visible;
            }
            else
            {
                AlbumArtImg.Source = null;
                AlbumArtImg.Visibility = Visibility.Collapsed;
            }

            MediaCard.Visibility = Visibility.Visible;
        }
        catch
        {
            MediaCard.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        TimeText.Text = now.ToString(_use24Hour ? "HH:mm" : "h:mm tt");
        DateText.Text = now.ToString("dddd, MMM d");
    }

    public void DetachAndClose()
    {
        _clockTimer.Stop();
        if (_hwnd != IntPtr.Zero)
            _desktopHost.DetachWallpaperWindow(_hwnd);
        try { Close(); } catch { }
    }
}