using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace AliveWall.WebSetup
{
    internal static class FluentBackdrop
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        private const int DWMWCP_ROUND = 2;
        private const int DWMSBT_MAINWINDOW = 2;    // Mica
        private const int DWMSBT_TABBEDWINDOW = 4;  // Mica Alt / Tabbed

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int Left, Right, Top, Bottom;
        }

        public static void ApplyWindows11TabbedDark(Window window)
        {
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;

                int dark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                int round = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

                // Windows 11 22H2+ Tabbed Mica backdrop (matches AliveWall's exact look!)
                int tabbed = DWMSBT_TABBEDWINDOW;
                int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref tabbed, sizeof(int));
                if (hr != 0)
                {
                    int mica = DWMSBT_MAINWINDOW;
                    hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int));
                }

                if (hr == 0)
                {
                    var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                    DwmExtendFrameIntoClientArea(hwnd, ref margins);
                    window.Background = Brushes.Transparent;
                }
                else
                {
                    // Clean Windows 10 dark fallback
                    window.Background = new SolidColorBrush(Color.FromRgb(18, 17, 32));
                }
            }
            catch
            {
                window.Background = new SolidColorBrush(Color.FromRgb(18, 17, 32));
            }
        }

        public static Color GetSystemAccentColor()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    var raw = key?.GetValue("AccentColor");
                    if (raw is int abgr)
                    {
                        byte r = (byte)(abgr & 0xFF);
                        byte g = (byte)((abgr >> 8) & 0xFF);
                        byte b = (byte)((abgr >> 16) & 0xFF);
                        // Ensure accent stays vibrant and readable against dark Fluent surfaces
                        if (r + g + b >= 90)
                            return Color.FromRgb(r, g, b);
                    }
                }
            }
            catch { }

            return Color.FromRgb(99, 102, 241);
        }

        public static Color Lighten(Color c, double amount)
        {
            byte r = (byte)Math.Min(255, c.R + (255 - c.R) * amount);
            byte g = (byte)Math.Min(255, c.G + (255 - c.G) * amount);
            byte b = (byte)Math.Min(255, c.B + (255 - c.B) * amount);
            return Color.FromRgb(r, g, b);
        }

        public static Color Darken(Color c, double amount)
        {
            byte r = (byte)Math.Max(0, c.R * (1.0 - amount));
            byte g = (byte)Math.Max(0, c.G * (1.0 - amount));
            byte b = (byte)Math.Max(0, c.B * (1.0 - amount));
            return Color.FromRgb(r, g, b);
        }
    }
}
