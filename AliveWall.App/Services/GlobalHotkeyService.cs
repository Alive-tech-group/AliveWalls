using System.Windows.Input;
using System.Windows.Interop;
using AliveWall.Core.Models;
using AliveWall.Core.Native;

namespace AliveWall.App.Services;

public enum HotkeyAction
{
    QuickSwitcher = 1,
    FocusMode = 2,
    Pause = 3,
    Mute = 4,
    Shuffle = 5,
    DesktopIcons = 6
}

/// <summary>
/// Registers system-wide Win32 global hotkeys on a lightweight message-only HWND
/// so shortcuts work seamlessly even when AliveWall is minimized to the system tray.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private HwndSource? _hwndSource;
    private readonly HashSet<int> _registeredIds = [];
    private bool _suspended;
    private bool _disposed;

    public event Action<HotkeyAction>? HotkeyPressed;

    private IntPtr EnsureHandle()
    {
        if (_hwndSource is not null)
            return _hwndSource.Handle;

        var parameters = new HwndSourceParameters("AliveWallGlobalHotkeys")
        {
            Width = 0,
            Height = 0,
            ParentWindow = HWND_MESSAGE
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        return _hwndSource.Handle;
    }

    public void ApplyBindings(AppSettings settings)
    {
        if (_disposed || _suspended) return;

        UnregisterAll();
        if (!settings.EnableGlobalHotkeys)
            return;

        IntPtr hwnd = EnsureHandle();
        if (hwnd == IntPtr.Zero) return;

        TryRegister(hwnd, HotkeyAction.QuickSwitcher, settings.HotkeyQuickSwitcher);
        TryRegister(hwnd, HotkeyAction.FocusMode, settings.HotkeyFocusMode);
        TryRegister(hwnd, HotkeyAction.Pause, settings.HotkeyPause);
        TryRegister(hwnd, HotkeyAction.Mute, settings.HotkeyMute);
        TryRegister(hwnd, HotkeyAction.Shuffle, settings.HotkeyShuffle);
        TryRegister(hwnd, HotkeyAction.DesktopIcons, settings.HotkeyDesktopIcons);
    }

    public void Suspend()
    {
        _suspended = true;
        UnregisterAll();
    }

    public void Resume(AppSettings settings)
    {
        _suspended = false;
        ApplyBindings(settings);
    }

    private void TryRegister(IntPtr hwnd, HotkeyAction action, string? combo)
    {
        if (!TryParseHotkey(combo, out uint mods, out uint vk))
            return;

        int id = (int)action;
        if (Win32.RegisterHotKey(hwnd, id, mods | Win32.MOD_NOREPEAT, vk))
            _registeredIds.Add(id);
    }

    public void UnregisterAll()
    {
        if (_hwndSource is null || _hwndSource.Handle == IntPtr.Zero)
        {
            _registeredIds.Clear();
            return;
        }

        foreach (int id in _registeredIds)
        {
            try { Win32.UnregisterHotKey(_hwndSource.Handle, id); } catch { }
        }
        _registeredIds.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY && !_suspended)
        {
            int id = wParam.ToInt32();
            if (Enum.IsDefined(typeof(HotkeyAction), id))
            {
                handled = true;
                HotkeyPressed?.Invoke((HotkeyAction)id);
            }
        }
        return IntPtr.Zero;
    }

    public static bool TryParseHotkey(string? text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        Key parsedKey = Key.None;
        foreach (var part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Win32.MOD_CONTROL;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Win32.MOD_ALT;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Win32.MOD_SHIFT;
            }
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                     part.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Win32.MOD_WIN;
            }
            else if (part.Length == 1 && char.IsAsciiDigit(part[0]))
            {
                parsedKey = Key.D0 + (part[0] - '0');
            }
            else if (Enum.TryParse<Key>(part, ignoreCase: true, out var k))
            {
                parsedKey = k;
            }
        }

        if (modifiers == 0 || parsedKey == Key.None)
            return false;

        int vk = KeyInterop.VirtualKeyFromKey(parsedKey);
        if (vk <= 0)
            return false;

        virtualKey = (uint)vk;
        return true;
    }

    public static string? FormatKeyCombination(ModifierKeys mods, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None)
            return null;

        if (mods == ModifierKeys.None)
            return null;

        var parts = new List<string>(4);
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        string keyName = key is >= Key.D0 and <= Key.D9
            ? ((char)('0' + (key - Key.D0))).ToString()
            : key.ToString();

        parts.Add(keyName);
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        try
        {
            if (_hwndSource is not null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Dispose();
            }
        }
        catch { }
        _hwndSource = null;
    }
}