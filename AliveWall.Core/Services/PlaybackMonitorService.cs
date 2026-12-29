using System.Diagnostics;
using System.Drawing;
using AliveWall.Core.Models;
using AliveWall.Core.Native;
using Microsoft.Win32;

namespace AliveWall.Core.Services;

public sealed record PlaybackState(bool ShouldPause, bool ShouldMute, string Reason);

public sealed class PlaybackMonitorService : IDisposable
{
    private readonly DisplayMonitorService _displayService;
    private readonly Func<AppSettings> _settingsAccessor;
    private readonly HashSet<uint> _ignoredPids = [(uint)Environment.ProcessId];
    private System.Threading.Timer? _timer;
    private bool _isSessionLocked;
    private bool _disposed;
    private string _lastEmittedForeground = "";

    public string CurrentForegroundProcess => _lastEmittedForeground;
    public event Action<Dictionary<string, PlaybackState>, bool>? StateEvaluated;
    public event Action<string>? ForegroundProcessChanged;

    public PlaybackMonitorService(DisplayMonitorService displayService, Func<AppSettings> settingsAccessor)
    {
        _displayService = displayService;
        _settingsAccessor = settingsAccessor;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public void RegisterIgnoredProcessId(int pid) => _ignoredPids.Add((uint)pid);

    public void Start()
    {
        _timer ??= new System.Threading.Timer(_ => Evaluate(), null, 500, 500);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            _isSessionLocked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            _isSessionLocked = false;

        Evaluate();
    }

    public void Evaluate()
    {
        if (_disposed) return;

        try
        {
            var settings = _settingsAccessor();
            var monitors = _displayService.GetMonitors();
            var results = new Dictionary<string, PlaybackState>(StringComparer.OrdinalIgnoreCase);

            // Global pause triggers (respecting Eco / Balanced / Ultra PerformanceProfile)
            bool isEco = settings.PerformanceProfile == PerformanceMode.Eco;
            bool isUltra = settings.PerformanceProfile == PerformanceMode.Ultra;

            string? globalPauseReason = null;
            if (settings.GlobalPaused)
                globalPauseReason = "Manually paused";
            else if (_isSessionLocked)
                globalPauseReason = "Session locked";
            else if (settings.PauseOnRemoteDesktop && Win32.GetSystemMetrics(Win32.SM_REMOTESESSION) != 0)
                globalPauseReason = "Remote Desktop active";
            else if (!isUltra && Win32.GetSystemPowerStatus(out var pwr))
            {
                if ((isEco || settings.PauseOnBattery) && pwr.ACLineStatus == 0)
                    globalPauseReason = isEco ? "Eco Mode (on battery)" : "Running on battery";
                else if ((isEco || settings.PauseOnBatterySaver) && pwr.SystemStatusFlag == 1)
                    globalPauseReason = "Battery Saver active";
            }

            // Foreground window check for desktop focus (MuteWhenNotOnDesktop) & App Profiles
            IntPtr fg = Win32.GetForegroundWindow();
            bool isDesktopFocused = fg == IntPtr.Zero || DesktopHostService.IsDesktopWindow(fg) || IsShellChrome(fg);
            bool globalMute = settings.MuteAll || (settings.MuteWhenNotOnDesktop && !isDesktopFocused);

            NotifyForegroundProcessIfChanged(fg, isDesktopFocused);

            if (globalPauseReason is not null)
            {
                foreach (var m in monitors)
                    results[m.DeviceId] = new PlaybackState(true, true, globalPauseReason);
                StateEvaluated?.Invoke(results, isDesktopFocused);
                return;
            }

            // Per-monitor fullscreen / maximized / app rules check
            var rulesLookup = settings.AppRules
                .Where(r => !string.IsNullOrWhiteSpace(r.ProcessName))
                .GroupBy(r => NormalizeProcName(r.ProcessName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last().Action, StringComparer.OrdinalIgnoreCase);

            var monitorPause = new Dictionary<string, (bool Pause, bool Mute, string Reason)>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in monitors)
                monitorPause[m.DeviceId] = (false, globalMute, "");

            bool anyFullscreen = false;
            string anyReason = "";

            if (fg != IntPtr.Zero && !DesktopHostService.IsDesktopWindow(fg) && !IsShellChrome(fg))
            {
                Win32.GetWindowThreadProcessId(fg, out uint fgPid);
                if (!_ignoredPids.Contains(fgPid) && !Win32.IsIconic(fg) && Win32.IsWindowVisible(fg) && !Win32.IsWindowCloaked(fg))
                {
                    string procName = TryGetProcessName(fgPid);
                    rulesLookup.TryGetValue(procName, out var ruleAction);
                    bool hasRule = rulesLookup.ContainsKey(procName);

                    if (!hasRule || ruleAction != PauseRuleAction.Ignore)
                    {
                        var bounds = GetWindowBounds(fg);
                        bool isMaximized = Win32.IsZoomed(fg);

                        foreach (var m in monitors)
                        {
                            bool coversFull =
                                bounds.Left <= m.Bounds.Left + 2 &&
                                bounds.Top <= m.Bounds.Top + 2 &&
                                bounds.Right >= m.Bounds.Right - 2 &&
                                bounds.Bottom >= m.Bounds.Bottom - 2;

                            bool coversWork = isMaximized &&
                                bounds.IntersectsWith(m.WorkingArea) &&
                                bounds.Width >= m.WorkingArea.Width - 20 &&
                                bounds.Height >= m.WorkingArea.Height - 20;

                            if (hasRule && ruleAction == PauseRuleAction.Mute && (coversFull || coversWork))
                            {
                                var cur = monitorPause[m.DeviceId];
                                monitorPause[m.DeviceId] = (cur.Pause, true, $"Muted ({procName})");
                            }
                            else if ((settings.PauseOnFullscreenApp && coversFull) ||
                                     (!isUltra && (isEco || settings.PauseOnMaximizedApp) && coversWork) ||
                                     (hasRule && ruleAction == PauseRuleAction.Pause && (coversFull || coversWork)))
                            {
                                string reason = coversFull ? $"Fullscreen ({procName})" : $"Maximized ({procName})";
                                monitorPause[m.DeviceId] = (true, true, reason);
                                anyFullscreen = true;
                                anyReason = reason;
                            }
                        }
                    }
                }
            }

            foreach (var m in monitors)
            {
                var st = monitorPause[m.DeviceId];
                if (!settings.PausePerMonitorOnly && anyFullscreen)
                    results[m.DeviceId] = new PlaybackState(true, true, anyReason);
                else
                    results[m.DeviceId] = new PlaybackState(st.Pause, st.Mute, st.Reason);
            }

            StateEvaluated?.Invoke(results, isDesktopFocused);
        }
        catch
        {
            // Swallow transient Win32 errors in background monitor loop
        }
    }

    private void NotifyForegroundProcessIfChanged(IntPtr fg, bool isDesktopFocused)
    {
        if (ForegroundProcessChanged is null) return;

        string next = "";
        if (!isDesktopFocused && fg != IntPtr.Zero)
        {
            Win32.GetWindowThreadProcessId(fg, out uint fgPid);
            if (_ignoredPids.Contains(fgPid)) return; // Don't switch away while user interacts with AliveWall itself

            if (!Win32.IsIconic(fg) && Win32.IsWindowVisible(fg) && !Win32.IsWindowCloaked(fg))
            {
                var proc = TryGetProcessName(fgPid);
                if (IsTransientShellHost(proc)) return;
                next = proc;
            }
        }

        if (!string.Equals(next, _lastEmittedForeground, StringComparison.OrdinalIgnoreCase))
        {
            _lastEmittedForeground = next;
            ForegroundProcessChanged?.Invoke(next);
        }
    }

    private static bool IsTransientShellHost(string procName) =>
        procName is "searchhost" or "startmenuexperiencehost" or "shellexperiencehost"
                 or "lockapp" or "taskmgr" or "applicationframehost";

    private static bool IsShellChrome(IntPtr hwnd)
    {
        string cls = Win32.GetWindowClassName(hwnd);
        return cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TaskListThumbnailWnd";
    }

    private static Rectangle GetWindowBounds(IntPtr hwnd)
    {
        if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, out Win32.RECT r, System.Runtime.InteropServices.Marshal.SizeOf<Win32.RECT>()) == 0)
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

        Win32.GetWindowRect(hwnd, out var wr);
        return Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
    }

    private static string TryGetProcessName(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return NormalizeProcName(p.ProcessName);
        }
        catch
        {
            return "";
        }
    }

    private static string NormalizeProcName(string name) =>
        Path.GetFileNameWithoutExtension(name.Trim()).ToLowerInvariant();

    public void Dispose()
    {
        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        Stop();
    }
}
