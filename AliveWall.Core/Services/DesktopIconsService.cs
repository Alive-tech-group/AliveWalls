using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

/// <summary>
/// Cleanly hides and restores Windows desktop icons (SHELLDLL_DefView -> SysListView32)
/// on both Windows 11 24H2 Raised Desktop and classic WorkerW layouts, with optional
/// idle auto-hide and guaranteed restoration on application exit.
/// </summary>
public sealed class DesktopIconsService : IDisposable
{
    private readonly object _lock = new();
    private System.Threading.Timer? _idleTimer;
    private bool _autoHideEnabled;
    private int _autoHideSeconds = 15;
    private long _lastActivityTicks = Environment.TickCount64;
    private bool _hiddenByUs;
    private bool _manuallyHidden;
    private bool _disposed;

    public bool IsIconsHidden
    {
        get
        {
            IntPtr lv = FindDesktopListView();
            return lv != IntPtr.Zero ? !Win32.IsWindowVisible(lv) : _hiddenByUs;
        }
    }

    public event Action<bool>? VisibilityChanged;

    public static IntPtr FindDesktopListView()
    {
        IntPtr progman = Win32.FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr defView = Win32.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                IntPtr lv = Win32.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                return lv != IntPtr.Zero ? lv : defView;
            }
        }

        IntPtr found = IntPtr.Zero;
        Win32.EnumWindows((topHwnd, _) =>
        {
            IntPtr defView = Win32.FindWindowEx(topHwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                IntPtr lv = Win32.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                found = lv != IntPtr.Zero ? lv : defView;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return found;
    }

    public static bool IsHoveringAnyDesktopIcon()
    {
        IntPtr lv = FindDesktopListView();
        if (lv == IntPtr.Zero || !Win32.IsWindowVisible(lv))
            return false;

        IntPtr ok = Win32.SendMessageTimeout(
            lv,
            Win32.LVM_GETHOTITEM,
            IntPtr.Zero,
            IntPtr.Zero,
            Win32.SMTO_ABORTIFHUNG,
            35,
            out IntPtr hotIdx);

        return ok != IntPtr.Zero && hotIdx.ToInt32() >= 0;
    }

    public void SetIconsHidden(bool hidden, bool manual = true)
    {
        if (_disposed) return;

        lock (_lock)
        {
            if (manual)
                _manuallyHidden = hidden;

            IntPtr lv = FindDesktopListView();
            if (lv != IntPtr.Zero)
            {
                Win32.ShowWindow(lv, hidden ? Win32.SW_HIDE : Win32.SW_SHOWNOACTIVATE);
                _hiddenByUs = hidden;
            }
        }

        VisibilityChanged?.Invoke(hidden);
    }

    public bool ToggleIcons()
    {
        bool nextHidden = !IsIconsHidden;
        SetIconsHidden(nextHidden, manual: true);
        return nextHidden;
    }

    public void ConfigureAutoHide(bool enabled, int idleSeconds)
    {
        if (_disposed) return;

        lock (_lock)
        {
            _autoHideEnabled = enabled;
            _autoHideSeconds = Math.Clamp(idleSeconds, 3, 300);
            _lastActivityTicks = Environment.TickCount64;

            if (enabled)
            {
                _idleTimer ??= new System.Threading.Timer(_ => OnIdleTick(), null, 1000, 1000);
            }
            else
            {
                _idleTimer?.Dispose();
                _idleTimer = null;
                if (_hiddenByUs && !_manuallyHidden)
                {
                    IntPtr lv = FindDesktopListView();
                    if (lv != IntPtr.Zero)
                        Win32.ShowWindow(lv, Win32.SW_SHOWNOACTIVATE);
                    _hiddenByUs = false;
                    VisibilityChanged?.Invoke(false);
                }
            }
        }
    }

    public void NotifyDesktopActivity()
    {
        if (_disposed) return;
        Volatile.Write(ref _lastActivityTicks, Environment.TickCount64);

        if (!_autoHideEnabled || _manuallyHidden || !_hiddenByUs)
            return;

        SetIconsHidden(false, manual: false);
    }

    private void OnIdleTick()
    {
        if (_disposed || !_autoHideEnabled || _manuallyHidden)
            return;

        long elapsedMs = Environment.TickCount64 - Volatile.Read(ref _lastActivityTicks);
        if (elapsedMs >= _autoHideSeconds * 1000L && !IsIconsHidden)
        {
            SetIconsHidden(true, manual: false);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_lock)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;

            if (_hiddenByUs)
            {
                IntPtr lv = FindDesktopListView();
                if (lv != IntPtr.Zero)
                    Win32.ShowWindow(lv, Win32.SW_SHOW);
                _hiddenByUs = false;
            }
        }
    }
}