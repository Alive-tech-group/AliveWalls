using System.Text.Json;
using System.Text.Json.Serialization;
using AliveWall.Core.Models;

namespace AliveWall.Core.Services;

public sealed class AliveWallBackupBundle
{
    public int FormatVersion { get; set; } = 1;
    public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
    public AppSettings Settings { get; set; } = new();
}

/// <summary>
/// Exports and imports portable backups of all AliveWall settings, favorites, categories,
/// hotkeys, app profiles, per-app rules, presets, visual effects, and property overrides.
/// </summary>
public sealed class SettingsBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SettingsService _settings;

    public SettingsBackupService(SettingsService settings)
    {
        _settings = settings;
    }

    public void ExportBackup(string destFilePath)
    {
        var bundle = new AliveWallBackupBundle
        {
            FormatVersion = 2,
            ExportedAtUtc = DateTime.UtcNow,
            Settings = _settings.Current
        };

        var dir = Path.GetDirectoryName(destFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(bundle, JsonOptions);
        var tmp = destFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, destFilePath, overwrite: true);
    }

    public AppSettings ImportBackup(string sourceFilePath)
    {
        if (!File.Exists(sourceFilePath))
            throw new FileNotFoundException("Backup file not found.", sourceFilePath);

        var json = File.ReadAllText(sourceFilePath);
        AppSettings? importedSettings;

        var bundle = JsonSerializer.Deserialize<AliveWallBackupBundle>(json, JsonOptions);
        if (bundle?.Settings is not null && json.Contains("\"FormatVersion\"", StringComparison.OrdinalIgnoreCase))
            importedSettings = bundle.Settings;
        else
            importedSettings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

        if (importedSettings is null)
            throw new InvalidDataException("Invalid AliveWall backup file.");

        importedSettings.SeededBuiltInVersion = _settings.Current.SeededBuiltInVersion;
        if (string.IsNullOrWhiteSpace(importedSettings.OriginalWindowsWallpaperPath))
            importedSettings.OriginalWindowsWallpaperPath = _settings.Current.OriginalWindowsWallpaperPath;

        var target = _settings.Current;
        CopyInto(importedSettings, target);
        _settings.Save();
        return target;
    }

    private static void CopyInto(AppSettings src, AppSettings dst)
    {
        dst.ActiveWallpapers = src.ActiveWallpapers ?? new();
        dst.Arrangement = src.Arrangement;
        dst.Theme = src.Theme;
        dst.Backdrop = src.Backdrop;
        dst.UpgradeSystemMicaToTabbed = src.UpgradeSystemMicaToTabbed;
        dst.TaskbarStyle = src.TaskbarStyle;
        dst.AmbientTaskbarTint = src.AmbientTaskbarTint;
        dst.SyncWindowsWallpaperForMica = src.SyncWindowsWallpaperForMica;
        dst.SyncWindowsLockScreen = src.SyncWindowsLockScreen;
        dst.SyncWindowsAccentColor = src.SyncWindowsAccentColor;
        dst.OriginalWindowsWallpaperPath = src.OriginalWindowsWallpaperPath;
        dst.AutoHideDesktopIcons = src.AutoHideDesktopIcons;
        dst.AutoHideIconsSeconds = Math.Clamp(src.AutoHideIconsSeconds, 3, 300);
        dst.RunAtStartup = src.RunAtStartup;
        dst.MinimizeToTray = src.MinimizeToTray;
        dst.CustomLibraryPath = src.CustomLibraryPath;
        dst.PerformanceProfile = src.PerformanceProfile;
        dst.PauseOnFullscreenApp = src.PauseOnFullscreenApp;
        dst.PauseOnMaximizedApp = src.PauseOnMaximizedApp;
        dst.PauseOnBattery = src.PauseOnBattery;
        dst.PauseOnBatterySaver = src.PauseOnBatterySaver;
        dst.PauseOnRemoteDesktop = src.PauseOnRemoteDesktop;
        dst.PausePerMonitorOnly = src.PausePerMonitorOnly;
        dst.ShowResourceMonitor = src.ShowResourceMonitor;
        dst.AppRules = src.AppRules ?? [];
        dst.EnableAppProfiles = src.EnableAppProfiles;
        dst.AppProfiles = src.AppProfiles ?? [];
        dst.DesktopOverlayEnabled = src.DesktopOverlayEnabled;
        dst.DesktopOverlayShowClock = src.DesktopOverlayShowClock;
        dst.DesktopOverlayShowDate = src.DesktopOverlayShowDate;
        dst.DesktopOverlayUse24Hour = src.DesktopOverlayUse24Hour;
        dst.DesktopOverlayShowNowPlaying = src.DesktopOverlayShowNowPlaying;
        dst.DesktopOverlayShowSystemStats = src.DesktopOverlayShowSystemStats;
        dst.DesktopOverlayScalePercent = Math.Clamp(src.DesktopOverlayScalePercent <= 0 ? 100 : src.DesktopOverlayScalePercent, 75, 135);
        dst.DesktopOverlayOpacityPercent = Math.Clamp(src.DesktopOverlayOpacityPercent <= 0 ? 95 : src.DesktopOverlayOpacityPercent, 40, 100);
        dst.DesktopOverlayPosition = src.DesktopOverlayPosition;
        dst.MasterVolume = src.MasterVolume;
        dst.MuteAll = src.MuteAll;
        dst.MuteWhenNotOnDesktop = src.MuteWhenNotOnDesktop;
        dst.SmoothAudioFade = src.SmoothAudioFade;
        dst.EnableAudioVisualizer = src.EnableAudioVisualizer;
        dst.ForwardMouseInput = src.ForwardMouseInput;
        dst.ForwardKeyboardInput = src.ForwardKeyboardInput;
        dst.DoubleClickAction = src.DoubleClickAction;
        dst.VideoEngine = src.VideoEngine;
        dst.HardwareDecoding = src.HardwareDecoding;
        dst.DefaultVideoScaler = src.DefaultVideoScaler;
        dst.EnableGlobalHotkeys = src.EnableGlobalHotkeys;
        dst.HotkeyQuickSwitcher = string.IsNullOrWhiteSpace(src.HotkeyQuickSwitcher) ? "Alt+Shift+W" : src.HotkeyQuickSwitcher;
        dst.HotkeyFocusMode = string.IsNullOrWhiteSpace(src.HotkeyFocusMode) ? "Alt+Shift+F" : src.HotkeyFocusMode;
        dst.HotkeyPause = string.IsNullOrWhiteSpace(src.HotkeyPause) ? "Alt+Shift+P" : src.HotkeyPause;
        dst.HotkeyMute = string.IsNullOrWhiteSpace(src.HotkeyMute) ? "Alt+Shift+M" : src.HotkeyMute;
        dst.HotkeyShuffle = string.IsNullOrWhiteSpace(src.HotkeyShuffle) ? "Alt+Shift+R" : src.HotkeyShuffle;
        dst.HotkeyDesktopIcons = string.IsNullOrWhiteSpace(src.HotkeyDesktopIcons) ? "Alt+Shift+I" : src.HotkeyDesktopIcons;
        dst.ScreensaverEnabled = src.ScreensaverEnabled;
        dst.ScreensaverIdleMinutes = src.ScreensaverIdleMinutes;
        dst.ScreensaverLockOnResume = src.ScreensaverLockOnResume;
        dst.ScreensaverWallpaperId = src.ScreensaverWallpaperId;
        dst.FavoriteIds = src.FavoriteIds is not null
            ? new HashSet<string>(src.FavoriteIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        dst.CustomCategories = src.CustomCategories is not null
            ? new Dictionary<string, string>(src.CustomCategories, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        dst.PropertyOverrides = src.PropertyOverrides ?? new();
        dst.VideoAdjustments = src.VideoAdjustments ?? new();
        dst.VisualEffects = src.VisualEffects ?? new();
        dst.WallpaperPresets = src.WallpaperPresets ?? new();
        dst.GlobalPaused = src.GlobalPaused;
    }
}