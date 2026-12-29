using System.Drawing;
using System.IO;
using System.Windows.Forms;
using AliveWall.Core.Models;
using AliveWall.Core.Native;

namespace AliveWall.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Action _showWindow;
    private readonly Action _openQuickSwitcher;
    private readonly Action _openCustomize;
    private readonly Action _exitApp;
    private readonly AppServices _services;
    private Icon? _dynamicIcon;
    private IntPtr _dynamicHIcon;

    public TrayService(
        AppServices services,
        Action showWindow,
        Action openQuickSwitcher,
        Action openCustomize,
        Action exitApp)
    {
        _services = services;
        _showWindow = showWindow;
        _openQuickSwitcher = openQuickSwitcher;
        _openCustomize = openCustomize;
        _exitApp = exitApp;

        Icon icon = SystemIcons.Application;
        var icoPath = Path.Combine(AliveWall.Core.Services.AssetsDirectoryResolver.AssetsRoot, "AliveWall.ico");
        if (File.Exists(icoPath))
        {
            try { icon = new Icon(icoPath); } catch { }
        }

        _notifyIcon = new NotifyIcon
        {
            Text = "AliveWall — Live Wallpapers",
            Icon = icon,
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };

        _notifyIcon.DoubleClick += (_, _) => _showWindow();
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _showWindow();
        };
        _services.Engine.StateChanged += RefreshMenu;
        _services.Library.LibraryChanged += RefreshMenu;
        UpdateTooltip();
    }

    private void RefreshMenu()
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            var old = _notifyIcon.ContextMenuStrip;
            _notifyIcon.ContextMenuStrip = BuildMenu();
            old?.Dispose();
            UpdateTooltip();
        });
    }

    private void UpdateTooltip()
    {
        var active = _services.Engine.GetPrimaryActiveWallpaper();
        string text;
        if (_services.Engine.IsFocusModeActive)
            text = "AliveWall — Zen Focus Mode";
        else if (_services.Engine.IsPaused)
            text = "AliveWall — Paused";
        else if (active is not null)
            text = $"AliveWall — {active.Title}";
        else
            text = "AliveWall — Live Wallpapers";

        _notifyIcon.Text = text.Length <= 63 ? text : text[..62] + "…";
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("Open AliveWall") { Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        openItem.Click += (_, _) => _showWindow();
        menu.Items.Add(openItem);

        var quickSwitchItem = new ToolStripMenuItem("⚡ Quick Switcher...");
        quickSwitchItem.Click += (_, _) => _openQuickSwitcher();
        menu.Items.Add(quickSwitchItem);

        menu.Items.Add(new ToolStripSeparator());

        var focusItem = new ToolStripMenuItem("✨ Focus / Zen Mode")
        {
            Checked = _services.Engine.IsFocusModeActive
        };
        focusItem.Click += (_, _) => _services.Engine.ToggleFocusMode();
        menu.Items.Add(focusItem);

        var iconsItem = new ToolStripMenuItem("Hide Desktop Icons")
        {
            Checked = _services.DesktopIcons.IsIconsHidden
        };
        iconsItem.Click += (_, _) => _services.DesktopIcons.ToggleIcons();
        menu.Items.Add(iconsItem);

        var overlayItem = new ToolStripMenuItem("Desktop Overlay")
        {
            Checked = _services.Settings.Current.DesktopOverlayEnabled
        };
        overlayItem.Click += (_, _) =>
        {
            _services.Settings.Current.DesktopOverlayEnabled = !_services.Settings.Current.DesktopOverlayEnabled;
            _services.Settings.Save();
            _services.Engine.RefreshDesktopOverlay();
            RefreshMenu();
        };
        menu.Items.Add(overlayItem);

        menu.Items.Add(new ToolStripSeparator());

        var pauseItem = new ToolStripMenuItem(_services.Engine.IsPaused ? "▶ Resume Wallpapers" : "⏸ Pause Wallpapers");
        pauseItem.Click += (_, _) => _services.Engine.ToggleGlobalPause();
        menu.Items.Add(pauseItem);

        var muteItem = new ToolStripMenuItem(_services.Engine.IsMuted ? "🔊 Unmute Audio" : "🔇 Mute Audio");
        muteItem.Click += (_, _) => _services.Engine.ToggleGlobalMute();
        menu.Items.Add(muteItem);

        var shuffleItem = new ToolStripMenuItem("🔀 Shuffle Wallpaper");
        shuffleItem.Click += (_, _) => _ = _services.Engine.ShuffleWallpaperAsync();
        menu.Items.Add(shuffleItem);

        var active = _services.Engine.GetPrimaryActiveWallpaper();
        var switchMenu = new ToolStripMenuItem("Switch Wallpaper");
        foreach (var item in _services.Library.Items.Take(14))
        {
            var captured = item;
            var mi = new ToolStripMenuItem($"{item.Title}  ({item.Category})")
            {
                Checked = active is not null && string.Equals(active.Id, item.Id, StringComparison.OrdinalIgnoreCase)
            };
            mi.Click += (_, _) => _ = _services.Engine.ApplyWallpaperAsync(captured, null);
            switchMenu.DropDownItems.Add(mi);
        }
        if (switchMenu.DropDownItems.Count == 0)
            switchMenu.Enabled = false;
        menu.Items.Add(switchMenu);

        var customizeItem = new ToolStripMenuItem("Customize Active");
        customizeItem.Enabled = active is not null && active.Type != WallpaperType.Application;
        customizeItem.Click += (_, _) => { _showWindow(); _openCustomize(); };
        menu.Items.Add(customizeItem);

        var saverItem = new ToolStripMenuItem("Preview Screensaver");
        saverItem.Click += (_, _) => _ = _services.Engine.StartScreensaverAsync();
        menu.Items.Add(saverItem);

        var closeWpItem = new ToolStripMenuItem("Close Wallpapers");
        closeWpItem.Click += (_, _) => _ = _services.Engine.CloseAllWallpapersAsync(clearSettings: true);
        menu.Items.Add(closeWpItem);

        menu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem("Exit AliveWall");
        exitItem.Click += (_, _) => _exitApp();
        menu.Items.Add(exitItem);

        return menu;
    }

    public void UpdateIcon(Icon newIcon, IntPtr hIcon)
    {
        var oldIcon = _dynamicIcon;
        var oldHIcon = _dynamicHIcon;

        _dynamicIcon = newIcon;
        _dynamicHIcon = hIcon;
        _notifyIcon.Icon = newIcon;

        try { oldIcon?.Dispose(); } catch { }
        if (oldHIcon != IntPtr.Zero)
        {
            try { Win32.DestroyIcon(oldHIcon); } catch { }
        }
    }

    public void ShowNotification(string title, string message)
    {
        try { _notifyIcon.ShowBalloonTip(2500, title, message, ToolTipIcon.Info); } catch { }
    }

    public void Dispose()
    {
        _services.Engine.StateChanged -= RefreshMenu;
        _services.Library.LibraryChanged -= RefreshMenu;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        try { _dynamicIcon?.Dispose(); } catch { }
        _dynamicIcon = null;
        if (_dynamicHIcon != IntPtr.Zero)
        {
            try { Win32.DestroyIcon(_dynamicHIcon); } catch { }
            _dynamicHIcon = IntPtr.Zero;
        }
    }
}