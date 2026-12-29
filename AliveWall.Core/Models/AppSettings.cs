namespace AliveWall.Core.Models;

public enum PauseRuleAction
{
    Pause = 0,
    Ignore = 1,
    Mute = 2
}

public class PerAppRule
{
    public string ProcessName { get; set; } = "";
    public PauseRuleAction Action { get; set; } = PauseRuleAction.Pause;
}

public enum VideoEngineType
{
    Mpv = 0,
    WebView2 = 1
}

public enum VideoScalerMode
{
    UniformToFill = 0,
    Uniform = 1,
    Fill = 2,
    None = 3
}

public enum AppThemeMode
{
    System = 0,
    Dark = 1,
    Light = 2
}

public enum AppBackdropMode
{
    Mica = 0,
    Acrylic = 1,
    Tabbed = 2
}

public enum TaskbarStyleMode
{
    Normal = 0,
    Clear = 1,
    Blur = 2,
    Fluent = 3
}

public enum DesktopOverlayPosition
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3
}

public enum PerformanceMode
{
    Eco = 0,
    Balanced = 1,
    Ultra = 2
}

public enum DesktopDoubleClickAction
{
    None = 0,
    ToggleDesktopIcons = 1,
    ToggleFocusMode = 2,
    TogglePause = 3,
    OpenQuickSwitcher = 4,
    ShuffleWallpaper = 5
}

public class AppProfileRule
{
    public string ProcessName { get; set; } = "";
    public string WallpaperId { get; set; } = "";
}

public class WallpaperVisualEffects
{
    public double BlurRadius { get; set; } = 0; // 0..24 px
    public int DimPercent { get; set; } = 0;    // 0..80 %
}

public class WallpaperPreset
{
    public string Name { get; set; } = "";
    public string? PropertiesJson { get; set; }
    public VideoAdjustments? VideoAdjustments { get; set; }
    public WallpaperVisualEffects? VisualEffects { get; set; }
}

public class VideoAdjustments
{
    public double Speed { get; set; } = 1.0;
    public int Brightness { get; set; } = 0;    // -100..100
    public int Contrast { get; set; } = 0;      // -100..100
    public int Saturation { get; set; } = 0;    // -100..100
    public int Gamma { get; set; } = 0;         // -100..100
    public int Hue { get; set; } = 0;           // -100..100
    public int Volume { get; set; } = 100;      // 0..100
    public VideoScalerMode Scaler { get; set; } = VideoScalerMode.UniformToFill;
}

public class AppSettings
{
    // Active wallpapers: MonitorDeviceId -> WallpaperItem.Id (or "*" for Span/Duplicate)
    public Dictionary<string, string> ActiveWallpapers { get; set; } = new();
    public WallpaperArrangement Arrangement { get; set; } = WallpaperArrangement.PerMonitor;

    // Appearance & Windows Integration
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public AppBackdropMode Backdrop { get; set; } = AppBackdropMode.Tabbed;
    public bool UpgradeSystemMicaToTabbed { get; set; }
    public TaskbarStyleMode TaskbarStyle { get; set; } = TaskbarStyleMode.Normal;
    public bool AmbientTaskbarTint { get; set; } = true;
    public bool SyncWindowsWallpaperForMica { get; set; } = true;
    public bool SyncWindowsLockScreen { get; set; }
    public bool SyncWindowsAccentColor { get; set; } = true;
    public string? OriginalWindowsWallpaperPath { get; set; }

    // Desktop Icons
    public bool AutoHideDesktopIcons { get; set; }
    public int AutoHideIconsSeconds { get; set; } = 15;

    // General
    public bool RunAtStartup { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public string? CustomLibraryPath { get; set; }

    // Performance & Auto-Pause
    public PerformanceMode PerformanceProfile { get; set; } = PerformanceMode.Balanced;
    public bool PauseOnFullscreenApp { get; set; } = true;
    public bool PauseOnMaximizedApp { get; set; }
    public bool PauseOnBattery { get; set; }
    public bool PauseOnBatterySaver { get; set; } = true;
    public bool PauseOnRemoteDesktop { get; set; } = true;
    public bool PausePerMonitorOnly { get; set; } = true;
    public bool ShowResourceMonitor { get; set; } = true;
    public List<PerAppRule> AppRules { get; set; } = [];

    // App Profiles (Auto-Switch Wallpaper per App)
    public bool EnableAppProfiles { get; set; } = true;
    public List<AppProfileRule> AppProfiles { get; set; } = [];

    // Desktop Overlay (Clock, Now Playing & System Mini Badge)
    public bool DesktopOverlayEnabled { get; set; }
    public bool DesktopOverlayShowClock { get; set; } = true;
    public bool DesktopOverlayShowDate { get; set; } = true;
    public bool DesktopOverlayUse24Hour { get; set; } = true;
    public bool DesktopOverlayShowNowPlaying { get; set; } = true;
    public bool DesktopOverlayShowSystemStats { get; set; }
    public int DesktopOverlayScalePercent { get; set; } = 100;
    public int DesktopOverlayOpacityPercent { get; set; } = 95;
    public DesktopOverlayPosition DesktopOverlayPosition { get; set; } = DesktopOverlayPosition.TopRight;

    // Audio
    public int MasterVolume { get; set; } = 50;
    public bool MuteAll { get; set; }
    public bool MuteWhenNotOnDesktop { get; set; } = true;
    public bool SmoothAudioFade { get; set; } = true;
    public bool EnableAudioVisualizer { get; set; } = true;

    // Input, Desktop Double-Click & Engines
    public bool ForwardMouseInput { get; set; } = true;
    public bool ForwardKeyboardInput { get; set; }
    public DesktopDoubleClickAction DoubleClickAction { get; set; } = DesktopDoubleClickAction.None;
    public VideoEngineType VideoEngine { get; set; } = VideoEngineType.Mpv;
    public bool HardwareDecoding { get; set; } = true;
    public VideoScalerMode DefaultVideoScaler { get; set; } = VideoScalerMode.UniformToFill;

    // Global System-Wide Hotkeys
    public bool EnableGlobalHotkeys { get; set; } = true;
    public string HotkeyQuickSwitcher { get; set; } = "Alt+Shift+W";
    public string HotkeyFocusMode { get; set; } = "Alt+Shift+F";
    public string HotkeyPause { get; set; } = "Alt+Shift+P";
    public string HotkeyMute { get; set; } = "Alt+Shift+M";
    public string HotkeyShuffle { get; set; } = "Alt+Shift+R";
    public string HotkeyDesktopIcons { get; set; } = "Alt+Shift+I";

    // Screensaver
    public bool ScreensaverEnabled { get; set; }
    public int ScreensaverIdleMinutes { get; set; } = 10;
    public bool ScreensaverLockOnResume { get; set; }
    public string? ScreensaverWallpaperId { get; set; } // null = active desktop wallpaper

    // Favorites, Categories, Per-wallpaper Overrides, Visual Effects & Presets
    public HashSet<string> FavoriteIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomCategories { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> PropertyOverrides { get; set; } = new();
    public Dictionary<string, VideoAdjustments> VideoAdjustments { get; set; } = new();
    public Dictionary<string, WallpaperVisualEffects> VisualEffects { get; set; } = new();
    public Dictionary<string, List<WallpaperPreset>> WallpaperPresets { get; set; } = new();

    // Seeding tracker
    public int SeededBuiltInVersion { get; set; }
    public bool GlobalPaused { get; set; }
}