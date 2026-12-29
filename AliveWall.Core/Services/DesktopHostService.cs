using System.Drawing;
using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

/// <summary>
/// Embeds wallpaper windows behind desktop icons on both:
/// - Windows 11 24H2+ ("Raised Desktop", build 26100+): parent directly to Progman,
///   layered WS_EX_LAYERED child Z-ordered strictly between SHELLDLL_DefView and WorkerW.
/// - Classic Windows 10 / 11 (21H2-23H2): parent to the sibling WorkerW spawned via 0x052C.
/// </summary>
public sealed class DesktopHostService
{
    public uint TaskbarCreatedMessage { get; } = Win32.RegisterWindowMessage("TaskbarCreated");

    public bool IsRaisedDesktop()
    {
        IntPtr progman = Win32.FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return false;
        return Win32.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;
    }

    public IntPtr EnsureWorkerW(out bool isRaisedDesktop, out IntPtr progman, out IntPtr defView)
    {
        progman = Win32.FindWindow("Progman", null);
        defView = IntPtr.Zero;
        isRaisedDesktop = false;

        if (progman == IntPtr.Zero)
            return IntPtr.Zero;

        // Fast-path: on Windows 11 24H2+ Raised Desktop, avoid redundant WM_SPAWN_WORKER IPC if already set up
        defView = Win32.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            IntPtr existingWorkerW = Win32.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (existingWorkerW != IntPtr.Zero)
            {
                isRaisedDesktop = true;
                return existingWorkerW;
            }
        }

        // Spawn WorkerW using undocumented Progman message (works on both classic and 24H2)
        Win32.SendMessageTimeout(
            progman,
            Win32.WM_SPAWN_WORKER,
            new IntPtr(0x0D),
            new IntPtr(0x01),
            Win32.SMTO_NORMAL,
            1000,
            out _);

        // Also send standard 0,0 variant as fallback for older Windows builds
        defView = Win32.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            Win32.SendMessageTimeout(
                progman,
                Win32.WM_SPAWN_WORKER,
                IntPtr.Zero,
                IntPtr.Zero,
                Win32.SMTO_NORMAL,
                1000,
                out _);
            defView = Win32.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        }

        // Check Windows 11 24H2+ Raised Desktop layout
        if (defView != IntPtr.Zero)
        {
            isRaisedDesktop = true;
            IntPtr childWorkerW = Win32.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            return childWorkerW;
        }

        // Classic layout: SHELLDLL_DefView sits inside a top-level WorkerW, and our target is its next sibling WorkerW
        IntPtr targetWorkerW = IntPtr.Zero;
        IntPtr foundDefView = IntPtr.Zero;
        Win32.EnumWindows((topHwnd, _) =>
        {
            IntPtr shell = Win32.FindWindowEx(topHwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shell != IntPtr.Zero)
            {
                foundDefView = shell;
                targetWorkerW = Win32.FindWindowEx(IntPtr.Zero, topHwnd, "WorkerW", null);
                return false;
            }
            return true;
        }, IntPtr.Zero);

        defView = foundDefView;
        return targetWorkerW;
    }

    public bool AttachWallpaperWindow(IntPtr hwnd, Rectangle physicalBounds, bool useLayered = true)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd))
            return false;

        IntPtr workerW = EnsureWorkerW(out bool isRaised, out IntPtr progman, out IntPtr defView);
        if (progman == IntPtr.Zero)
            return false;

        // Convert to clean child window without frame/borders
        long style = Win32.GetWindowLongPtr(hwnd, Win32.GWL_STYLE).ToInt64();
        style &= ~(Win32.WS_POPUP | Win32.WS_CAPTION | Win32.WS_THICKFRAME | Win32.WS_BORDER | Win32.WS_SYSMENU | Win32.WS_MINIMIZEBOX | Win32.WS_MAXIMIZEBOX);
        style |= Win32.WS_CHILD | Win32.WS_VISIBLE | Win32.WS_CLIPSIBLINGS | Win32.WS_CLIPCHILDREN;
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_STYLE, new IntPtr(style));

        long exStyle = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
        exStyle &= ~Win32.WS_EX_APPWINDOW;
        exStyle |= Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        if (isRaised && useLayered)
            exStyle |= Win32.WS_EX_LAYERED;
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr(exStyle));

        if (isRaised && useLayered)
        {
            Win32.SetLayeredWindowAttributes(hwnd, 0, 255, Win32.LWA_ALPHA);
        }

        if (isRaised)
        {
            // Parent directly to Progman and Z-order strictly below SHELLDLL_DefView & above child WorkerW
            Win32.SetParent(hwnd, progman);

            var pt = new Win32.POINT { X = physicalBounds.Left, Y = physicalBounds.Top };
            Win32.MapWindowPoints(IntPtr.Zero, progman, ref pt, 1);

            Win32.SetWindowPos(
                hwnd,
                defView,
                pt.X,
                pt.Y,
                physicalBounds.Width,
                physicalBounds.Height,
                Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED | Win32.SWP_SHOWWINDOW);

            if (workerW != IntPtr.Zero)
            {
                Win32.SetWindowPos(
                    workerW,
                    hwnd,
                    0,
                    0,
                    0,
                    0,
                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
            }

            Win32.ShowWindow(hwnd, Win32.SW_SHOWNOACTIVATE);
            return true;
        }

        // Classic Windows 10/11 WorkerW sibling parenting
        IntPtr targetParent = workerW != IntPtr.Zero ? workerW : progman;
        Win32.SetParent(hwnd, targetParent);

        var classicPt = new Win32.POINT { X = physicalBounds.Left, Y = physicalBounds.Top };
        Win32.MapWindowPoints(IntPtr.Zero, targetParent, ref classicPt, 1);

        Win32.SetWindowPos(
            hwnd,
            Win32.HWND_TOP,
            classicPt.X,
            classicPt.Y,
            physicalBounds.Width,
            physicalBounds.Height,
            Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED | Win32.SWP_SHOWWINDOW);

        Win32.ShowWindow(hwnd, Win32.SW_SHOWNOACTIVATE);
        return true;
    }

    public void UpdateWallpaperBounds(IntPtr hwnd, Rectangle physicalBounds)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return;

        IntPtr parent = Win32.GetParent(hwnd);
        var pt = new Win32.POINT { X = physicalBounds.Left, Y = physicalBounds.Top };
        if (parent != IntPtr.Zero)
            Win32.MapWindowPoints(IntPtr.Zero, parent, ref pt, 1);

        Win32.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            pt.X,
            pt.Y,
            physicalBounds.Width,
            physicalBounds.Height,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }

    public void DetachWallpaperWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return;
        try
        {
            Win32.ShowWindow(hwnd, Win32.SW_HIDE);
            Win32.SetParent(hwnd, IntPtr.Zero);
        }
        catch
        {
            // Ignore shutdown errors
        }
    }

    public void RefreshDesktop()
    {
        try
        {
            Win32.SystemParametersInfo(
                Win32.SPI_SETDESKWALLPAPER,
                0,
                null,
                Win32.SPIF_UPDATEINIFILE | Win32.SPIF_SENDCHANGE);

            IntPtr progman = Win32.FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                Win32.RedrawWindow(progman, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    public static bool IsDesktopWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        string cls = Win32.GetWindowClassName(hwnd);
        if (cls is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "SysListView32" or "FolderView")
            return true;

        IntPtr parent = Win32.GetParent(hwnd);
        while (parent != IntPtr.Zero)
        {
            string pCls = Win32.GetWindowClassName(parent);
            if (pCls is "Progman" or "SHELLDLL_DefView" or "WorkerW")
                return true;
            parent = Win32.GetParent(parent);
        }

        return false;
    }
}
