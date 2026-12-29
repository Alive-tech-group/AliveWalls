using System.Runtime.InteropServices;
using AliveWall.Core.Models;
using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

public sealed class ScreensaverService : IDisposable
{
    private readonly Func<AppSettings> _settingsAccessor;
    private System.Threading.Timer? _timer;
    private bool _isActive;

    public bool IsActive => _isActive;
    public event Action? ScreensaverRequested;

    public ScreensaverService(Func<AppSettings> settingsAccessor)
    {
        _settingsAccessor = settingsAccessor;
    }

    public void Start()
    {
        _timer ??= new System.Threading.Timer(_ => CheckIdle(), null, 5000, 5000);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void NotifyActive(bool active) => _isActive = active;

    public static TimeSpan GetIdleDuration()
    {
        var info = new Win32.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<Win32.LASTINPUTINFO>() };
        if (!Win32.GetLastInputInfo(ref info))
            return TimeSpan.Zero;

        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    private void CheckIdle()
    {
        var settings = _settingsAccessor();
        if (!settings.ScreensaverEnabled || _isActive) return;

        var idle = GetIdleDuration();
        var threshold = TimeSpan.FromMinutes(Math.Max(1, settings.ScreensaverIdleMinutes));
        if (idle >= threshold)
        {
            _isActive = true;
            ScreensaverRequested?.Invoke();
        }
    }

    public void LockWorkstationIfEnabled()
    {
        if (_settingsAccessor().ScreensaverLockOnResume)
            Win32.LockWorkStation();
    }

    public void Dispose() => Stop();
}
