using System.Runtime.InteropServices;
using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

public sealed class InputForwarderService : IDisposable
{
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private readonly Win32.LowLevelProc _mouseProc;
    private readonly Win32.LowLevelProc _keyboardProc;
    private long _lastMoveTicks;
    private long _lastActivityTicks;
    private long _lastLeftDownTicks;
    private Win32.POINT _lastLeftDownPt;
    private readonly HashSet<uint> _ourProcessIds = [(uint)Environment.ProcessId];

    public bool ForwardMouse { get; set; } = true;
    public bool ForwardKeyboard { get; set; }
    public bool DetectDesktopDoubleClick { get; set; }
    public bool TrackDesktopActivity { get; set; }

    public event Action<int, int>? DesktopMouseMoved;
    public event Action<int, int, int, bool>? DesktopMouseButton; // x, y, button(0=L,1=R,2=M), isDown
    public event Action<int, int, int>? DesktopMouseWheel;        // x, y, delta
    public event Action<uint, bool>? DesktopKeyEvent;             // vkCode, isDown
    public event Action? DesktopDoubleClicked;
    public event Action? DesktopActivityDetected;

    public InputForwarderService()
    {
        _mouseProc = MouseHookCallback;
        _keyboardProc = KeyboardHookCallback;
    }

    public void RegisterHostProcessId(int pid) => _ourProcessIds.Add((uint)pid);

    public void Start()
    {
        using var curProcess = System.Diagnostics.Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = curModule is not null
            ? Win32.GetModuleHandle(curModule.ModuleName)
            : IntPtr.Zero;

        if (_mouseHook == IntPtr.Zero)
            _mouseHook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _mouseProc, moduleHandle, 0);

        if (_keyboardHook == IntPtr.Zero)
            _keyboardHook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
    }

    public void Stop()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            Win32.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_keyboardHook != IntPtr.Zero)
        {
            Win32.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (ForwardMouse || DetectDesktopDoubleClick || TrackDesktopActivity))
        {
            uint msg = (uint)wParam.ToInt32();
            var info = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);
            long now = Environment.TickCount64;

            if (msg == Win32.WM_MOUSEMOVE)
            {
                if (ForwardMouse && now - _lastMoveTicks >= 16) // ~60 Hz throttle
                {
                    _lastMoveTicks = now;
                    DesktopMouseMoved?.Invoke(info.pt.X, info.pt.Y);
                }

                if (TrackDesktopActivity && now - _lastActivityTicks >= 220)
                {
                    _lastActivityTicks = now;
                    IntPtr hitMove = Win32.WindowFromPoint(info.pt);
                    if (IsDesktopOrWallpaper(hitMove))
                        DesktopActivityDetected?.Invoke();
                }
            }
            else
            {
                IntPtr hit = Win32.WindowFromPoint(info.pt);
                if (IsDesktopOrWallpaper(hit))
                {
                    if (TrackDesktopActivity)
                    {
                        _lastActivityTicks = now;
                        DesktopActivityDetected?.Invoke();
                    }

                    if (DetectDesktopDoubleClick && msg == Win32.WM_LBUTTONDOWN)
                    {
                        uint dblMs = Win32.GetDoubleClickTime();
                        if (dblMs == 0) dblMs = 500;
                        bool withinTime = now - _lastLeftDownTicks <= dblMs;
                        bool withinDist = Math.Abs(info.pt.X - _lastLeftDownPt.X) <= 6 &&
                                          Math.Abs(info.pt.Y - _lastLeftDownPt.Y) <= 6;

                        if (withinTime && withinDist)
                        {
                            _lastLeftDownTicks = 0;
                            _ = Task.Run(() =>
                            {
                                if (!DesktopIconsService.IsHoveringAnyDesktopIcon())
                                    DesktopDoubleClicked?.Invoke();
                            });
                        }
                        else
                        {
                            _lastLeftDownTicks = now;
                            _lastLeftDownPt = info.pt;
                        }
                    }

                    if (ForwardMouse)
                    {
                        switch (msg)
                        {
                            case Win32.WM_LBUTTONDOWN:
                                DesktopMouseButton?.Invoke(info.pt.X, info.pt.Y, 0, true);
                                break;
                            case Win32.WM_LBUTTONUP:
                                DesktopMouseButton?.Invoke(info.pt.X, info.pt.Y, 0, false);
                                break;
                            case Win32.WM_RBUTTONDOWN:
                                DesktopMouseButton?.Invoke(info.pt.X, info.pt.Y, 1, true);
                                break;
                            case Win32.WM_RBUTTONUP:
                                DesktopMouseButton?.Invoke(info.pt.X, info.pt.Y, 1, false);
                                break;
                            case Win32.WM_MBUTTONDOWN:
                                DesktopMouseButton?.Invoke(info.pt.X, info.pt.Y, 2, true);
                                break;
                            case Win32.WM_MBUTTONUP:
                                DesktopMouseButton?.Invoke(info.pt.X, info.pt.Y, 2, false);
                                break;
                            case Win32.WM_MOUSEWHEEL:
                                short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                                DesktopMouseWheel?.Invoke(info.pt.X, info.pt.Y, delta);
                                break;
                        }
                    }
                }
            }
        }

        return Win32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && ForwardKeyboard)
        {
            IntPtr fg = Win32.GetForegroundWindow();
            if (IsDesktopOrWallpaper(fg))
            {
                uint msg = (uint)wParam.ToInt32();
                var info = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
                bool isDown = msg is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
                bool isUp = msg is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;
                if (isDown || isUp)
                {
                    DesktopKeyEvent?.Invoke(info.vkCode, isDown);
                }
            }
        }

        return Win32.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private bool IsDesktopOrWallpaper(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (DesktopHostService.IsDesktopWindow(hwnd)) return true;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        return _ourProcessIds.Contains(pid) && DesktopHostService.IsDesktopWindow(Win32.GetParent(hwnd));
    }

    public void Dispose() => Stop();
}