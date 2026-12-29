using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using AliveWall.Core.Services;

namespace AliveWall.App.Hosts;

public partial class WallpaperHostWindow : Window
{
    private readonly DesktopHostService _desktopHost;
    private readonly bool _isDesktopMode;
    private bool _attached;

    public IntPtr Handle { get; private set; }
    public Rectangle PhysicalBounds { get; private set; }

    public WallpaperHostWindow(DesktopHostService desktopHost, Rectangle physicalBounds, bool isDesktopMode, bool topmost = false)
    {
        InitializeComponent();
        _desktopHost = desktopHost;
        _isDesktopMode = isDesktopMode;
        PhysicalBounds = physicalBounds;

        if (!isDesktopMode)
        {
            Topmost = topmost;
            Left = physicalBounds.Left;
            Top = physicalBounds.Top;
            Width = physicalBounds.Width;
            Height = physicalBounds.Height;
        }
    }

    public void EnsureHandleAndAttach(bool useLayered = true)
    {
        var helper = new WindowInteropHelper(this);
        Handle = helper.EnsureHandle();

        if (_isDesktopMode)
        {
            Show();
            _attached = _desktopHost.AttachWallpaperWindow(Handle, PhysicalBounds, useLayered);
        }
        else
        {
            Show();
            _desktopHost.UpdateWallpaperBounds(Handle, PhysicalBounds);
            // Make sure non-desktop screensaver/preview sits cleanly at exact physical rect
            AliveWall.Core.Native.Win32.SetWindowPos(
                Handle,
                Topmost ? AliveWall.Core.Native.Win32.HWND_TOPMOST : AliveWall.Core.Native.Win32.HWND_TOP,
                PhysicalBounds.Left,
                PhysicalBounds.Top,
                PhysicalBounds.Width,
                PhysicalBounds.Height,
                AliveWall.Core.Native.Win32.SWP_SHOWWINDOW);
        }
    }

    public void UpdatePhysicalBounds(Rectangle bounds)
    {
        PhysicalBounds = bounds;
        if (Handle == IntPtr.Zero) return;

        if (_isDesktopMode && _attached)
        {
            _desktopHost.UpdateWallpaperBounds(Handle, bounds);
        }
        else
        {
            AliveWall.Core.Native.Win32.SetWindowPos(
                Handle,
                IntPtr.Zero,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                AliveWall.Core.Native.Win32.SWP_NOZORDER | AliveWall.Core.Native.Win32.SWP_NOACTIVATE);
        }
    }

    public void ReattachIfDesktop()
    {
        if (_isDesktopMode && Handle != IntPtr.Zero)
            _attached = _desktopHost.AttachWallpaperWindow(Handle, PhysicalBounds, useLayered: true);
    }

    public void DetachAndClose()
    {
        if (_isDesktopMode && Handle != IntPtr.Zero)
            _desktopHost.DetachWallpaperWindow(Handle);
        try { Close(); } catch { }
    }
}
