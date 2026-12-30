using AliveWall.App.Hosts;
using AliveWall.Core.Services;

namespace AliveWall.App.Services;

public sealed class AppServices
{
    public static AppServices Instance { get; private set; } = null!;

    public SettingsService Settings { get; }
    public WallpaperLibraryService Library { get; }
    public MpvBootstrapper Mpv { get; }
    public WallpaperImporterService Importer { get; }
    public WallpaperPreviewCaptureService PreviewCapture { get; }
    public DesktopHostService DesktopHost { get; }
    public DesktopIconsService DesktopIcons { get; }
    public DisplayMonitorService Displays { get; }
    public InputForwarderService InputForwarder { get; }
    public PlaybackMonitorService PlaybackMonitor { get; }
    public AudioCaptureService AudioCapture { get; }
    public SystemTelemetryService Telemetry { get; }
    public MediaSessionService MediaSession { get; }
    public TaskbarStyleService TaskbarStyle { get; }
    public SystemBackdropOverrideService SystemBackdropOverride { get; }
    public ResourceMonitorService ResourceMonitor { get; }
    public SettingsBackupService Backup { get; }
    public DiscoverService Discover { get; }
    public ScreensaverService Screensaver { get; }
    public SystemWallpaperSyncService SystemSync { get; }
    public ShortcutIconSyncService ShortcutIcons { get; }
    public UpdateService Updates { get; }
    public GlobalHotkeyService GlobalHotkeys { get; }
    public WallpaperEngineManager Engine { get; }

    public AppServices()
    {
        Settings = new SettingsService();
        Settings.Load();

        Library = new WallpaperLibraryService(Settings);
        Mpv = new MpvBootstrapper(Settings);
        Importer = new WallpaperImporterService(Settings, Library, Mpv);
        PreviewCapture = new WallpaperPreviewCaptureService(Settings, Library, Mpv);
        DesktopHost = new DesktopHostService();
        DesktopIcons = new DesktopIconsService();
        Displays = new DisplayMonitorService();
        InputForwarder = new InputForwarderService();
        PlaybackMonitor = new PlaybackMonitorService(Displays, () => Settings.Current);
        AudioCapture = new AudioCaptureService();
        Telemetry = new SystemTelemetryService();
        MediaSession = new MediaSessionService();
        TaskbarStyle = new TaskbarStyleService();
        SystemBackdropOverride = new SystemBackdropOverrideService();
        ResourceMonitor = new ResourceMonitorService();
        Backup = new SettingsBackupService(Settings);
        Discover = new DiscoverService(Settings.AppDataDirectory);
        Screensaver = new ScreensaverService(() => Settings.Current);
        SystemSync = new SystemWallpaperSyncService(Settings);
        ShortcutIcons = new ShortcutIconSyncService(Settings.AppDataDirectory);
        Updates = new UpdateService(Settings);
        GlobalHotkeys = new GlobalHotkeyService();

        Engine = new WallpaperEngineManager(
            Settings, Library, DesktopHost, DesktopIcons, Displays,
            InputForwarder, PlaybackMonitor, AudioCapture,
            Telemetry, MediaSession, Mpv, TaskbarStyle, SystemBackdropOverride, ResourceMonitor, Screensaver, SystemSync);

        Instance = this;
    }
}