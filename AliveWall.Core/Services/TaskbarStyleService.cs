using System.Drawing;
using System.Runtime.InteropServices;
using AliveWall.Core.Models;
using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

public sealed class TaskbarStyleService : IDisposable
{
    private System.Threading.Timer? _reapplyTimer;
    private TaskbarStyleMode _currentMode = TaskbarStyleMode.Normal;
    private Color? _accentTint;
    private bool _enableAmbientTint = true;

    public TaskbarStyleMode CurrentMode => _currentMode;

    public void Apply(TaskbarStyleMode mode)
    {
        _currentMode = mode;
        ApplyOnce(mode);

        if (mode == TaskbarStyleMode.Normal)
        {
            _reapplyTimer?.Dispose();
            _reapplyTimer = null;
        }
        else
        {
            _reapplyTimer ??= new System.Threading.Timer(_ => ApplyOnce(_currentMode), null, 1500, 1500);
        }
    }

    public void SetAmbientTint(Color? accentColor, bool enableTint)
    {
        _accentTint = accentColor;
        _enableAmbientTint = enableTint;
        if (_currentMode is TaskbarStyleMode.Blur or TaskbarStyleMode.Fluent)
            ApplyOnce(_currentMode);
    }

    private void ApplyOnce(TaskbarStyleMode mode)
    {
        var trays = new List<IntPtr>();
        IntPtr primary = Win32.FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero) trays.Add(primary);

        IntPtr secondary = IntPtr.Zero;
        while ((secondary = Win32.FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            trays.Add(secondary);

        uint blurColor = ComputeGradientAbgr(alpha: 0x3E, mix: 0.36, fallbackAbgr: 0x33181210);
        uint fluentColor = ComputeGradientAbgr(alpha: 0x70, mix: 0.42, fallbackAbgr: 0x661E1412);

        foreach (var hwnd in trays)
            SetAccent(hwnd, mode, blurColor, fluentColor);
    }

    private uint ComputeGradientAbgr(byte alpha, double mix, uint fallbackAbgr)
    {
        if (!_enableAmbientTint || _accentTint is not { } c)
            return fallbackAbgr;

        byte r = (byte)Math.Clamp(Math.Round(14 * (1.0 - mix) + c.R * mix), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(16 * (1.0 - mix) + c.G * mix), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(24 * (1.0 - mix) + c.B * mix), 0, 255);
        return ((uint)alpha << 24) | ((uint)b << 16) | ((uint)g << 8) | r;
    }

    private static void SetAccent(IntPtr hwnd, TaskbarStyleMode mode, uint blurAbgr, uint fluentAbgr)
    {
        var policy = mode switch
        {
            TaskbarStyleMode.Clear => new Win32.AccentPolicy
            {
                AccentState = Win32.AccentState.ACCENT_ENABLE_TRANSPARENTGRADIENT,
                AccentFlags = 2,
                GradientColor = 0x00000000
            },
            TaskbarStyleMode.Blur => new Win32.AccentPolicy
            {
                AccentState = Win32.AccentState.ACCENT_ENABLE_BLURBEHIND,
                AccentFlags = 2,
                GradientColor = blurAbgr
            },
            TaskbarStyleMode.Fluent => new Win32.AccentPolicy
            {
                AccentState = Win32.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = 2,
                GradientColor = fluentAbgr
            },
            _ => new Win32.AccentPolicy
            {
                AccentState = Win32.AccentState.ACCENT_DISABLED
            }
        };

        int size = Marshal.SizeOf<Win32.AccentPolicy>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new Win32.WindowCompositionAttributeData
            {
                Attribute = Win32.WCA_ACCENT_POLICY,
                SizeOfData = size,
                Data = ptr
            };
            Win32.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public void Dispose()
    {
        _reapplyTimer?.Dispose();
        _reapplyTimer = null;
        if (_currentMode != TaskbarStyleMode.Normal)
            ApplyOnce(TaskbarStyleMode.Normal);
    }
}