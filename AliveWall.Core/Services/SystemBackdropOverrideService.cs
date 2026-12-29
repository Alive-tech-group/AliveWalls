using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

/// <summary>
/// Watches top-level Windows 11 apps using default Mica (DWMSBT_MAINWINDOW = 2)
/// and upgrades them to Tabbed / Mica Alt (DWMSBT_TABBEDWINDOW = 4) via DWM.
/// Tracks every modified window and restores it back to Mica when disabled or on exit.
/// </summary>
public sealed class SystemBackdropOverrideService : IDisposable
{
    private readonly HashSet<IntPtr> _upgradedWindows = new();
    private readonly object _lock = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private Win32.WinEventDelegate? _winEventDelegate;
    private IntPtr _winEventHook;
    private System.Threading.Timer? _sweepTimer;

    public bool IsEnabled { get; private set; }

    public int UpgradedWindowCount
    {
        get
        {
            lock (_lock) return _upgradedWindows.Count;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            IsEnabled = true;
            SweepWindows();

            if (_winEventHook == IntPtr.Zero)
            {
                _winEventDelegate ??= OnForegroundChanged;
                _winEventHook = Win32.SetWinEventHook(
                    Win32.EVENT_SYSTEM_FOREGROUND,
                    Win32.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero,
                    _winEventDelegate,
                    0,
                    0,
                    Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
            }

            _sweepTimer ??= new System.Threading.Timer(_ => SweepWindows(), null, 1500, 1500);
        }
        else
        {
            IsEnabled = false;
            _sweepTimer?.Dispose();
            _sweepTimer = null;

            if (_winEventHook != IntPtr.Zero)
            {
                try { Win32.UnhookWinEvent(_winEventHook); } catch { }
                _winEventHook = IntPtr.Zero;
            }

            RestoreAll();
        }
    }

    private void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (!IsEnabled || hwnd == IntPtr.Zero) return;
        TryUpgradeWindow(hwnd);
    }

    private void SweepWindows()
    {
        if (!IsEnabled) return;

        lock (_lock)
        {
            _upgradedWindows.RemoveWhere(h => !Win32.IsWindow(h));
        }

        try
        {
            Win32.EnumWindows((hwnd, _) =>
            {
                TryUpgradeWindow(hwnd);
                return true;
            }, IntPtr.Zero);
        }
        catch { }
    }

    private void TryUpgradeWindow(IntPtr hwnd)
    {
        if (!IsEnabled || hwnd == IntPtr.Zero) return;
        if (!Win32.IsWindowVisible(hwnd) || Win32.IsWindowCloaked(hwnd)) return;

        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == _ownPid) return;

        try
        {
            int hr = Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, out int current, sizeof(int));
            if (hr != 0 || current != Win32.DWMSBT_MAINWINDOW) return;

            int tabbed = Win32.DWMSBT_TABBEDWINDOW;
            if (Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref tabbed, sizeof(int)) == 0)
            {
                lock (_lock) _upgradedWindows.Add(hwnd);
            }
        }
        catch { }
    }

    private void RestoreAll()
    {
        List<IntPtr> snapshot;
        lock (_lock)
        {
            snapshot = [.. _upgradedWindows];
            _upgradedWindows.Clear();
        }

        foreach (var hwnd in snapshot)
        {
            try
            {
                if (!Win32.IsWindow(hwnd)) continue;
                int hr = Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, out int current, sizeof(int));
                if (hr == 0 && current == Win32.DWMSBT_TABBEDWINDOW)
                {
                    int mica = Win32.DWMSBT_MAINWINDOW;
                    Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int));
                }
            }
            catch { }
        }
    }

    public void Dispose() => SetEnabled(false);
}
