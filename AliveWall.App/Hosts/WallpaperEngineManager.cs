using System.Drawing;
using System.IO;
using System.Windows;
using AliveWall.App.Windows;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Microsoft.Win32;

namespace AliveWall.App.Hosts;

public sealed class WallpaperEngineManager : IAsyncDisposable
{
    public const string SpanKey = "*";

    private readonly SettingsService _settingsService;
    private readonly WallpaperLibraryService _library;
    private readonly DesktopHostService _desktopHost;
    private readonly DesktopIconsService _desktopIcons;
    private readonly DisplayMonitorService _displayService;
    private readonly InputForwarderService _inputForwarder;
    private readonly PlaybackMonitorService _playbackMonitor;
    private readonly AudioCaptureService _audioCapture;
    private readonly SystemTelemetryService _telemetry;
    private readonly MediaSessionService _mediaSession;
    private readonly MpvBootstrapper _mpvBootstrapper;
    private readonly TaskbarStyleService _taskbarStyle;
    private readonly SystemBackdropOverrideService _systemBackdropOverride;
    private readonly ResourceMonitorService _resourceMonitor;
    private readonly ScreensaverService _screensaver;
    private readonly SystemWallpaperSyncService _systemSync;

    private readonly Dictionary<string, IWallpaperHost> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DesktopWidgetWindow> _overlayWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IWallpaperHost> _screensaverHosts = [];
    private readonly object _lock = new();
    private long _backdropSyncVersion;
    private long _focusModeVersion;
    private bool _focusFreezeReady;
    private bool _isDesktopCurrentlyFocused = true;
    private Color? _lastExtractedAccent;
    private string? _baseWallpaperId;
    private bool _isProfileActive;

    public event Action? StateChanged;
    public event Action<Color>? AccentColorSynced;
    public event Action? QuickSwitcherRequested;
    public IReadOnlyDictionary<string, IWallpaperHost> ActiveHosts => _hosts;
    public bool IsPaused => _settingsService.Current.GlobalPaused;
    public bool IsMuted => _settingsService.Current.MuteAll;
    public bool IsFocusModeActive { get; private set; }

    public WallpaperEngineManager(
        SettingsService settingsService,
        WallpaperLibraryService library,
        DesktopHostService desktopHost,
        DesktopIconsService desktopIcons,
        DisplayMonitorService displayService,
        InputForwarderService inputForwarder,
        PlaybackMonitorService playbackMonitor,
        AudioCaptureService audioCapture,
        SystemTelemetryService telemetry,
        MediaSessionService mediaSession,
        MpvBootstrapper mpvBootstrapper,
        TaskbarStyleService taskbarStyle,
        SystemBackdropOverrideService systemBackdropOverride,
        ResourceMonitorService resourceMonitor,
        ScreensaverService screensaver,
        SystemWallpaperSyncService systemSync)
    {
        _settingsService = settingsService;
        _library = library;
        _desktopHost = desktopHost;
        _desktopIcons = desktopIcons;
        _displayService = displayService;
        _inputForwarder = inputForwarder;
        _playbackMonitor = playbackMonitor;
        _audioCapture = audioCapture;
        _telemetry = telemetry;
        _mediaSession = mediaSession;
        _mpvBootstrapper = mpvBootstrapper;
        _taskbarStyle = taskbarStyle;
        _systemBackdropOverride = systemBackdropOverride;
        _resourceMonitor = resourceMonitor;
        _screensaver = screensaver;
        _systemSync = systemSync;

        _playbackMonitor.StateEvaluated += OnPlaybackStateEvaluated;
        _playbackMonitor.ForegroundProcessChanged += OnForegroundProcessChanged;
        _inputForwarder.DesktopMouseMoved += OnMouseMoved;
        _inputForwarder.DesktopMouseButton += OnMouseButton;
        _inputForwarder.DesktopMouseWheel += OnMouseWheel;
        _inputForwarder.DesktopActivityDetected += () => _desktopIcons.NotifyDesktopActivity();
        _inputForwarder.DesktopDoubleClicked += OnDesktopDoubleClicked;
        _desktopIcons.VisibilityChanged += _ => StateChanged?.Invoke();
        _resourceMonitor.Updated += OnResourceMonitorUpdated;
        _audioCapture.SpectrumUpdated += OnAudioSpectrum;
        _telemetry.TelemetryUpdated += OnSystemTelemetry;
        _mediaSession.TrackUpdated += OnMediaTrackUpdated;
        _screensaver.ScreensaverRequested += () => System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => _ = StartScreensaverAsync());
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public async Task InitializeAsync()
    {
        var s = _settingsService.Current;
        UpdateInputSettings();
        _inputForwarder.Start();
        _playbackMonitor.Start();
        _screensaver.Start();
        _taskbarStyle.SetAmbientTint(_lastExtractedAccent, s.AmbientTaskbarTint);
        _taskbarStyle.Apply(s.TaskbarStyle);
        _systemBackdropOverride.SetEnabled(s.UpgradeSystemMicaToTabbed);
        RefreshResourceTracking();

        await RestoreActiveWallpapersAsync();
        RefreshDesktopOverlay();
    }

    public async Task RestoreActiveWallpapersAsync()
    {
        var s = _settingsService.Current;
        if (s.ActiveWallpapers.Count == 0)
        {
            // First launch: apply Aurora Flow automatically so user sees magic right away!
            var starter = _library.FindById("builtin-aurora-flow") ?? _library.Items.FirstOrDefault();
            if (starter is not null)
            {
                await ApplyWallpaperAsync(starter, null);
            }
            return;
        }

        if (s.Arrangement is WallpaperArrangement.Span or WallpaperArrangement.Duplicate)
        {
            var id = s.ActiveWallpapers.GetValueOrDefault(SpanKey) ?? s.ActiveWallpapers.Values.FirstOrDefault();
            var item = _library.FindById(id);
            if (item is not null)
                await ApplyWallpaperAsync(item, null);
        }
        else
        {
            foreach (var (monId, wpId) in s.ActiveWallpapers.ToList())
            {
                var item = _library.FindById(wpId);
                if (item is not null)
                    await ApplyWallpaperAsync(item, monId);
            }
        }
    }

    public Task ApplyWallpaperAsync(WallpaperItem item, string? targetMonitorId = null)
    {
        _baseWallpaperId = item.Id;
        _isProfileActive = false;
        if (IsFocusModeActive)
        {
            IsFocusModeActive = false;
            _focusFreezeReady = false;
            Interlocked.Increment(ref _focusModeVersion);
        }
        return ApplyWallpaperCoreAsync(item, targetMonitorId, persistToSettings: true);
    }

    public async Task<WallpaperItem?> ShuffleWallpaperAsync()
    {
        var all = _library.Items;
        if (all.Count == 0) return null;

        var current = GetPrimaryActiveWallpaper();
        var candidates = all.Count > 1 && current is not null
            ? all.Where(x => !string.Equals(x.Id, current.Id, StringComparison.OrdinalIgnoreCase)).ToList()
            : all.ToList();

        var pick = candidates[Random.Shared.Next(candidates.Count)];
        await ApplyWallpaperAsync(pick, null);
        return pick;
    }

    public void RequestQuickSwitcher() => QuickSwitcherRequested?.Invoke();

    public void ToggleFocusMode() => SetFocusMode(!IsFocusModeActive);

    public void SetFocusMode(bool active)
    {
        if (IsFocusModeActive == active) return;
        IsFocusModeActive = active;
        long focusVer = Interlocked.Increment(ref _focusModeVersion);

        if (active)
        {
            _focusFreezeReady = false;
            var zenFx = new WallpaperVisualEffects { BlurRadius = 16, DimPercent = 45 };
            foreach (var h in SnapshotHosts())
            {
                h.SetPaused(false);
                h.ApplyVisualEffects(zenFx);
                h.SetMuted(true);
            }
            StateChanged?.Invoke();

            _ = Task.Run(async () =>
            {
                await Task.Delay(240);
                if (focusVer != Volatile.Read(ref _focusModeVersion) || !IsFocusModeActive)
                    return;
                _focusFreezeReady = true;
                _playbackMonitor.Evaluate();
            });
        }
        else
        {
            _focusFreezeReady = false;
            _playbackMonitor.Evaluate();
            foreach (var h in SnapshotHosts())
            {
                h.ApplyVisualEffects(_library.GetVisualEffects(h.Wallpaper));
            }
            StateChanged?.Invoke();
        }
    }

    public void RefreshTaskbarAppearance()
    {
        var s = _settingsService.Current;
        _taskbarStyle.SetAmbientTint(_lastExtractedAccent, s.AmbientTaskbarTint);
        _taskbarStyle.Apply(s.TaskbarStyle);
    }

    private void NotifyAccentSynced(Color accent)
    {
        _lastExtractedAccent = accent;
        _taskbarStyle.SetAmbientTint(accent, _settingsService.Current.AmbientTaskbarTint);
        AccentColorSynced?.Invoke(accent);
    }

    private async Task ApplyWallpaperCoreAsync(WallpaperItem item, string? targetMonitorId, bool persistToSettings)
    {
        var s = _settingsService.Current;
        var monitors = _displayService.GetMonitors();
        if (monitors.Count == 0) return;

        long syncVersion = Interlocked.Increment(ref _backdropSyncVersion);

        // Never run Windows desktop wallpaper / HWND_BROADCAST DWM calls synchronously on the UI thread
        // (SendMessageTimeout(HWND_BROADCAST) from the UI thread self-deadlocks against MainWindow).
        bool isFullResStaticPhoto = item.Type is WallpaperType.Image or WallpaperType.DepthPhoto;
        if (s.SyncWindowsWallpaperForMica || s.SyncWindowsAccentColor || s.SyncWindowsLockScreen)
        {
            if (isFullResStaticPhoto)
            {
                var origPhoto = SystemWallpaperSyncService.ResolveOriginalPhotoPath(item);
                if (!string.IsNullOrEmpty(origPhoto))
                {
                    _ = Task.Run(() =>
                    {
                        if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                        bool applied = _systemSync.SyncFromFullResFile(origPhoto, item, s, out var photoAccent)
                                       && s.SyncWindowsWallpaperForMica;
                        if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                        if (photoAccent is { } accent)
                            NotifyAccentSynced(accent);
                        if (applied)
                            ScheduleZOrderReattach(syncVersion, 350);
                    });
                }
            }
            else
            {
                _ = Task.Run(() =>
                {
                    if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                    _systemSync.SyncFromWallpaper(item, s, out var quickAccent);
                    if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                    if (quickAccent is { } accent)
                        NotifyAccentSynced(accent);
                });
            }
        }
        else
        {
            // Keep AliveWall's dynamic logo & taskbar tint matched to the active wallpaper even if Windows system sync is off
            _ = Task.Run(() =>
            {
                if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                var accent = _systemSync.ExtractAccentFromWallpaper(item);
                if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                NotifyAccentSynced(accent);
            });
        }

        IWallpaperHost? primaryHost = null;

        if (s.Arrangement == WallpaperArrangement.Span)
        {
            await CloseAllWallpapersAsync(clearSettings: false);
            var virtualBounds = _displayService.GetVirtualScreenBounds();
            var host = await CreateAndStartHostAsync(SpanKey, virtualBounds, item, isDesktopMode: true);
            if (syncVersion != Volatile.Read(ref _backdropSyncVersion))
            {
                await host.DisposeAsync();
                return;
            }
            lock (_lock) _hosts[SpanKey] = host;
            primaryHost = host;
            if (persistToSettings)
            {
                s.ActiveWallpapers.Clear();
                s.ActiveWallpapers[SpanKey] = item.Id;
            }
        }
        else if (s.Arrangement == WallpaperArrangement.Duplicate)
        {
            await CloseAllWallpapersAsync(clearSettings: false);
            foreach (var m in monitors)
            {
                var host = await CreateAndStartHostAsync(m.DeviceId, m.Bounds, item, isDesktopMode: true);
                if (syncVersion != Volatile.Read(ref _backdropSyncVersion))
                {
                    await host.DisposeAsync();
                    return;
                }
                lock (_lock) _hosts[m.DeviceId] = host;
                primaryHost ??= host;
            }
            if (persistToSettings)
            {
                s.ActiveWallpapers.Clear();
                s.ActiveWallpapers[SpanKey] = item.Id;
            }
        }
        else
        {
            // Per-monitor
            var target = !string.IsNullOrEmpty(targetMonitorId)
                ? monitors.FirstOrDefault(m => string.Equals(m.DeviceId, targetMonitorId, StringComparison.OrdinalIgnoreCase)) ?? monitors[0]
                : monitors[0];

            // Clear span key if switching from Span
            if (_hosts.ContainsKey(SpanKey))
                await CloseHostAsync(SpanKey);

            await CloseHostAsync(target.DeviceId);
            var host = await CreateAndStartHostAsync(target.DeviceId, target.Bounds, item, isDesktopMode: true);
            if (syncVersion != Volatile.Read(ref _backdropSyncVersion))
            {
                await host.DisposeAsync();
                return;
            }
            lock (_lock) _hosts[target.DeviceId] = host;
            primaryHost = host;
            if (persistToSettings)
            {
                s.ActiveWallpapers.Remove(SpanKey);
                s.ActiveWallpapers[target.DeviceId] = item.Id;
            }
        }

        if (persistToSettings)
            _settingsService.Save();
        RefreshTelemetrySubscriptions();
        RefreshResourceTracking();
        ReattachOverlayZOrder();
        StateChanged?.Invoke();

        // Capture full-res lossless PNG frame from live host once rendered
        if (!isFullResStaticPhoto &&
            primaryHost is not null &&
            (s.SyncWindowsWallpaperForMica || s.SyncWindowsAccentColor || s.SyncWindowsLockScreen))
        {
            ScheduleFullResBackdropCapture(primaryHost, item, syncVersion);
        }
    }

    public void SyncSystemAppearanceNow()
    {
        _ = SyncSystemAppearanceAsync();
    }

    private async Task SyncSystemAppearanceAsync()
    {
        IWallpaperHost? host;
        lock (_lock)
        {
            host = _hosts.Values.FirstOrDefault();
        }
        if (host is null) return;

        var item = host.Wallpaper;
        var s = _settingsService.Current;
        bool syncWindows = s.SyncWindowsWallpaperForMica || s.SyncWindowsAccentColor || s.SyncWindowsLockScreen;

        long syncVersion = Volatile.Read(ref _backdropSyncVersion);

        if (item.Type is WallpaperType.Image or WallpaperType.DepthPhoto)
        {
            if (!syncWindows) return;
            var origPhoto = SystemWallpaperSyncService.ResolveOriginalPhotoPath(item);
            if (!string.IsNullOrEmpty(origPhoto))
            {
                await Task.Run(() =>
                {
                    if (_systemSync.SyncFromFullResFile(origPhoto, item, s, out var photoAccent))
                    {
                        if (photoAccent is { } accent) NotifyAccentSynced(accent);
                        if (s.SyncWindowsWallpaperForMica) ScheduleZOrderReattach(syncVersion, 250);
                    }
                });
            }
            return;
        }

        var bytes = await host.CaptureFullResFrameAsync();
        if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;

        if (bytes is { Length: > 100 })
        {
            if (!syncWindows)
            {
                await Task.Run(() =>
                {
                    if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
                    var logoAccent = _systemSync.ExtractAccentFromImageBytes(bytes, item.AccentHex);
                    if (logoAccent is { } accent) NotifyAccentSynced(accent);
                });
                return;
            }

            bool synced = await Task.Run(() =>
            {
                if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return false;
                if (_systemSync.SyncFromFullResImageBytes(bytes, item, s, out var exactAccent))
                {
                    if (exactAccent is { } accent) NotifyAccentSynced(accent);
                    if (s.SyncWindowsWallpaperForMica) ScheduleZOrderReattach(syncVersion, 250);
                    return true;
                }
                return false;
            });
            if (synced) return;
        }

        if (!syncWindows) return;

        // Fallback: accent color only (SystemWallpaperSyncService won't upscale small GIFs)
        await Task.Run(() =>
        {
            if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
            if (_systemSync.SyncFromWallpaper(item, s, out var fallbackAccent) && fallbackAccent is { } fb)
                NotifyAccentSynced(fb);
        });
    }

    private void ScheduleFullResBackdropCapture(IWallpaperHost host, WallpaperItem item, long syncVersion)
    {
        int captured = 0;

        async Task RunCaptureAsync()
        {
            if (Interlocked.Exchange(ref captured, 1) != 0) return;
            if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;

            lock (_lock)
            {
                if (!_hosts.Values.Contains(host)) return;
            }

            var bytes = await host.CaptureFullResFrameAsync();
            if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
            if (bytes is not { Length: > 100 }) return;

            var s = _settingsService.Current;
            if (!s.SyncWindowsWallpaperForMica && !s.SyncWindowsAccentColor && !s.SyncWindowsLockScreen) return;

            if (_systemSync.SyncFromFullResImageBytes(bytes, item, s, out var exactAccent))
            {
                if (exactAccent is { } accent)
                    NotifyAccentSynced(accent);

                if (s.SyncWindowsWallpaperForMica)
                    ScheduleZOrderReattach(syncVersion, 250);
            }
        }

        if (host is WebWallpaperHost webHost)
        {
            void OnReady()
            {
                webHost.ReadyForFullResCapture -= OnReady;
                _ = Task.Run(RunCaptureAsync);
            }

            webHost.ReadyForFullResCapture += OnReady;

            // Fallback in case NavigationCompleted fired before subscription
            _ = Task.Run(async () =>
            {
                await Task.Delay(2600);
                webHost.ReadyForFullResCapture -= OnReady;
                await RunCaptureAsync();
            });
        }
        else
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(1600);
                await RunCaptureAsync();
            });
        }
    }

    private void ScheduleZOrderReattach(long syncVersion, int delayMs)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMs);
            if (syncVersion != Volatile.Read(ref _backdropSyncVersion)) return;
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(ReattachAllAfterExplorerRestart);
        });
    }

    public async Task SetArrangementAsync(WallpaperArrangement arrangement)
    {
        var currentItem = GetPrimaryActiveWallpaper();
        _settingsService.Current.Arrangement = arrangement;
        _settingsService.Save();

        if (currentItem is not null)
        {
            await ApplyWallpaperAsync(currentItem, null);
        }
        else
        {
            StateChanged?.Invoke();
        }
    }

    public async Task CloseWallpaperOnMonitorAsync(string monitorDeviceId)
    {
        await CloseHostAsync(monitorDeviceId);
        _settingsService.Current.ActiveWallpapers.Remove(monitorDeviceId);
        _settingsService.Save();
        _desktopHost.RefreshDesktop();
        RefreshTelemetrySubscriptions();
        RefreshResourceTracking();
        StateChanged?.Invoke();
    }

    public async Task CloseAllWallpapersAsync(bool clearSettings = true)
    {
        List<IWallpaperHost> toDispose;
        lock (_lock)
        {
            toDispose = [.. _hosts.Values];
            _hosts.Clear();
        }

        foreach (var h in toDispose)
            await h.DisposeAsync();

        if (clearSettings)
        {
            Interlocked.Increment(ref _backdropSyncVersion);
            _baseWallpaperId = null;
            _isProfileActive = false;
            var settingsSnapshot = _settingsService.Current;
            settingsSnapshot.ActiveWallpapers.Clear();
            _settingsService.Save();
            _ = Task.Run(() =>
            {
                _systemSync.RestoreOriginalWallpaperIfSaved(settingsSnapshot);
                _desktopHost.RefreshDesktop();
            });
        }

        RefreshTelemetrySubscriptions();
        RefreshResourceTracking();
        StateChanged?.Invoke();
    }

    public void ToggleGlobalPause()
    {
        _settingsService.Current.GlobalPaused = !_settingsService.Current.GlobalPaused;
        _settingsService.Save();
        _playbackMonitor.Evaluate();
        StateChanged?.Invoke();
    }

    public void SetGlobalPause(bool paused)
    {
        _settingsService.Current.GlobalPaused = paused;
        _settingsService.Save();
        _playbackMonitor.Evaluate();
        StateChanged?.Invoke();
    }

    public void ToggleGlobalMute()
    {
        _settingsService.Current.MuteAll = !_settingsService.Current.MuteAll;
        _settingsService.Save();
        _playbackMonitor.Evaluate();
        StateChanged?.Invoke();
    }

    public void SetMasterVolume(int volume)
    {
        _settingsService.Current.MasterVolume = Math.Clamp(volume, 0, 100);
        _settingsService.Save();
        foreach (var h in SnapshotHosts())
            h.SetVolume(_settingsService.Current.MasterVolume);
    }

    public void NotifyPropertyChanged(WallpaperItem item, string key, object? value)
    {
        foreach (var h in SnapshotHosts())
        {
            if (string.Equals(h.Wallpaper.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                h.ApplyProperty(key, value);
        }
    }

    public void NotifyVideoAdjustmentsChanged(WallpaperItem item, VideoAdjustments adj)
    {
        foreach (var h in SnapshotHosts())
        {
            if (string.Equals(h.Wallpaper.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                h.ApplyVideoAdjustments(adj);
        }
    }

    public void NotifyVisualEffectsChanged(WallpaperItem item, WallpaperVisualEffects fx)
    {
        foreach (var h in SnapshotHosts())
        {
            if (string.Equals(h.Wallpaper.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                h.ApplyVisualEffects(fx);
        }
    }

    public void RefreshDesktopOverlay()
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            var s = _settingsService.Current;
            if (!s.DesktopOverlayEnabled)
            {
                foreach (var w in _overlayWindows.Values)
                    w.DetachAndClose();
                _overlayWindows.Clear();
                RefreshTelemetrySubscriptions();
                return;
            }

            var monitors = _displayService.GetMonitors();
            var target = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
            if (target is null) return;

            if (!_overlayWindows.TryGetValue(target.DeviceId, out var win))
            {
                foreach (var old in _overlayWindows.Values) old.DetachAndClose();
                _overlayWindows.Clear();

                win = new DesktopWidgetWindow(_desktopHost, target.Bounds);
                _overlayWindows[target.DeviceId] = win;
                win.AttachToDesktop(target.Bounds, s);
            }
            else
            {
                win.UpdateBounds(target.Bounds);
                win.ApplySettings(s);
                win.ReattachZOrder();
            }

            win.UpdateNowPlaying(_mediaSession.LastTrackJson, s.DesktopOverlayShowNowPlaying);
            win.UpdateSystemStats(_resourceMonitor.Latest, s.DesktopOverlayShowSystemStats);
            RefreshTelemetrySubscriptions();
            RefreshResourceTracking();
        });
    }

    private void ReattachOverlayZOrder()
    {
        if (!_settingsService.Current.DesktopOverlayEnabled || _overlayWindows.Count == 0) return;
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            foreach (var w in _overlayWindows.Values)
                w.ReattachZOrder();
        });
    }

    public void RefreshResourceTracking()
    {
        var s = _settingsService.Current;
        bool needRes = s.ShowResourceMonitor || (s.DesktopOverlayEnabled && s.DesktopOverlayShowSystemStats);
        _resourceMonitor.SetEnabled(needRes);
        var pids = SnapshotHosts().SelectMany(h => h.GetProcessIds()).ToList();
        _resourceMonitor.SetTrackedProcessIds(pids);
    }

    private void OnResourceMonitorUpdated(ResourceUsageSnapshot snap)
    {
        var s = _settingsService.Current;
        if (!s.DesktopOverlayEnabled || _overlayWindows.Count == 0) return;

        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            foreach (var w in _overlayWindows.Values)
                w.UpdateSystemStats(snap, s.DesktopOverlayShowSystemStats);
        });
    }

    private void OnDesktopDoubleClicked()
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            switch (_settingsService.Current.DoubleClickAction)
            {
                case DesktopDoubleClickAction.ToggleDesktopIcons:
                    _desktopIcons.ToggleIcons();
                    break;
                case DesktopDoubleClickAction.ToggleFocusMode:
                    ToggleFocusMode();
                    break;
                case DesktopDoubleClickAction.TogglePause:
                    ToggleGlobalPause();
                    break;
                case DesktopDoubleClickAction.OpenQuickSwitcher:
                    RequestQuickSwitcher();
                    break;
                case DesktopDoubleClickAction.ShuffleWallpaper:
                    _ = ShuffleWallpaperAsync();
                    break;
            }
        });
    }

    private void OnForegroundProcessChanged(string procName)
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
            _ = HandleForegroundProfileSwitchAsync(procName));
    }

    private async Task HandleForegroundProfileSwitchAsync(string procName)
    {
        var s = _settingsService.Current;
        if (!s.EnableAppProfiles || _screensaverHosts.Count > 0 || s.AppProfiles.Count == 0)
            return;

        var matched = string.IsNullOrWhiteSpace(procName)
            ? null
            : s.AppProfiles.FirstOrDefault(p => string.Equals(
                Path.GetFileNameWithoutExtension(p.ProcessName.Trim()),
                procName,
                StringComparison.OrdinalIgnoreCase));

        if (matched is not null)
        {
            var profileItem = _library.FindById(matched.WallpaperId);
            if (profileItem is null) return;

            if (!_isProfileActive)
                _baseWallpaperId ??= GetPrimaryActiveWallpaper()?.Id;

            _isProfileActive = true;
            var current = GetPrimaryActiveWallpaper();
            if (current is null || !string.Equals(current.Id, profileItem.Id, StringComparison.OrdinalIgnoreCase))
                await ApplyWallpaperCoreAsync(profileItem, null, persistToSettings: false);
        }
        else if (_isProfileActive)
        {
            _isProfileActive = false;
            var baseItem = _library.FindById(_baseWallpaperId);
            if (baseItem is not null)
            {
                var current = GetPrimaryActiveWallpaper();
                if (current is null || !string.Equals(current.Id, baseItem.Id, StringComparison.OrdinalIgnoreCase))
                    await ApplyWallpaperCoreAsync(baseItem, null, persistToSettings: false);
            }
        }
    }

    public void UpdateInputSettings()
    {
        var s = _settingsService.Current;
        _inputForwarder.ForwardMouse = s.ForwardMouseInput;
        _inputForwarder.ForwardKeyboard = s.ForwardKeyboardInput;
        _inputForwarder.DetectDesktopDoubleClick = s.DoubleClickAction != DesktopDoubleClickAction.None;
        _inputForwarder.TrackDesktopActivity = s.AutoHideDesktopIcons;
        _desktopIcons.ConfigureAutoHide(s.AutoHideDesktopIcons, s.AutoHideIconsSeconds);
        RefreshTelemetrySubscriptions();
    }

    public void ReattachAllAfterExplorerRestart()
    {
        foreach (var h in SnapshotHosts())
        {
            if (h is WebWallpaperHost wh) wh.Reattach();
            else if (h is MpvWallpaperHost mh) mh.Reattach();
            else if (h is AppWallpaperHost ah) ah.Reattach();
        }
        ReattachOverlayZOrder();
    }

    public WallpaperItem? GetPrimaryActiveWallpaper()
    {
        lock (_lock)
        {
            return _hosts.Values.FirstOrDefault()?.Wallpaper;
        }
    }

    public WallpaperItem? GetWallpaperOnMonitor(string monitorDeviceId)
    {
        lock (_lock)
        {
            if (_hosts.TryGetValue(monitorDeviceId, out var h)) return h.Wallpaper;
            if (_hosts.TryGetValue(SpanKey, out var sh)) return sh.Wallpaper;
            return null;
        }
    }

    public async Task StartScreensaverAsync()
    {
        if (_screensaverHosts.Count > 0) return;
        _screensaver.NotifyActive(true);

        var target = _library.FindById(_settingsService.Current.ScreensaverWallpaperId)
                     ?? GetPrimaryActiveWallpaper()
                     ?? _library.Items.FirstOrDefault();
        if (target is null)
        {
            _screensaver.NotifyActive(false);
            return;
        }

        // Pause desktop wallpapers while screensaver is active
        foreach (var h in SnapshotHosts()) h.SetPaused(true);

        var monitors = _displayService.GetMonitors();
        foreach (var m in monitors)
        {
            var host = await CreateAndStartHostAsync(m.DeviceId, m.Bounds, target, isDesktopMode: false, topmost: true);
            _screensaverHosts.Add(host);
        }

        // Watch cursor/key wake
        _ = MonitorScreensaverExitAsync();
    }

    private async Task MonitorScreensaverExitAsync()
    {
        AliveWall.Core.Native.Win32.GetCursorPos(out var startPos);
        await Task.Delay(1800);
        var startIdle = ScreensaverService.GetIdleDuration();

        while (_screensaverHosts.Count > 0)
        {
            AliveWall.Core.Native.Win32.GetCursorPos(out var curPos);
            int dx = Math.Abs(curPos.X - startPos.X);
            int dy = Math.Abs(curPos.Y - startPos.Y);
            var idle = ScreensaverService.GetIdleDuration();

            if (dx > 18 || dy > 18 || (idle.TotalMilliseconds < 900 && idle < startIdle))
            {
                var disp = System.Windows.Application.Current?.Dispatcher;
                if (disp is not null)
                    await disp.InvokeAsync(async () => await StopScreensaverAsync()).Task.Unwrap();
                else
                    await StopScreensaverAsync();

                _screensaver.LockWorkstationIfEnabled();
                return;
            }
            startIdle = idle;
            await Task.Delay(200);
        }
    }

    public async Task StopScreensaverAsync()
    {
        var list = _screensaverHosts.ToList();
        _screensaverHosts.Clear();
        foreach (var h in list)
            await h.DisposeAsync();
        _screensaver.NotifyActive(false);
        _playbackMonitor.Evaluate();
    }

    private async Task<IWallpaperHost> CreateAndStartHostAsync(string monitorKey, Rectangle bounds, WallpaperItem item, bool isDesktopMode, bool topmost = false)
    {
        IWallpaperHost host;
        if (item.Type == WallpaperType.Application)
        {
            host = new AppWallpaperHost(monitorKey, bounds, item, _desktopHost);
        }
        else if (item.Type.IsVideoLike() &&
                 _settingsService.Current.VideoEngine == VideoEngineType.Mpv &&
                 _mpvBootstrapper.IsInstalled)
        {
            try
            {
                host = new MpvWallpaperHost(monitorKey, bounds, item, _desktopHost, _mpvBootstrapper, _library, _settingsService.Current, isDesktopMode, topmost);
                await host.StartAsync();
                return host;
            }
            catch
            {
                // Seamless fallback to WebView2 HTML5 <video> if mpv fails to launch
            }
            host = new WebWallpaperHost(monitorKey, bounds, item, _desktopHost, _library, _settingsService.Current, _settingsService.AppDataDirectory, isDesktopMode, topmost);
        }
        else
        {
            host = new WebWallpaperHost(monitorKey, bounds, item, _desktopHost, _library, _settingsService.Current, _settingsService.AppDataDirectory, isDesktopMode, topmost);
        }

        await host.StartAsync();
        return host;
    }

    private async Task CloseHostAsync(string key)
    {
        IWallpaperHost? host;
        lock (_lock)
        {
            if (!_hosts.Remove(key, out host)) return;
        }
        await host.DisposeAsync();
    }

    private List<IWallpaperHost> SnapshotHosts()
    {
        lock (_lock) return [.. _hosts.Values];
    }

    private void RefreshTelemetrySubscriptions()
    {
        var hosts = SnapshotHosts();
        var s = _settingsService.Current;
        bool ecoThrottleAudio = s.PerformanceProfile == PerformanceMode.Eco && !_isDesktopCurrentlyFocused;
        bool needAudio = s.EnableAudioVisualizer && !ecoThrottleAudio && !IsFocusModeActive && hosts.Any(h => h.Wallpaper.UsesAudio);
        bool needSysInfo = !IsFocusModeActive && hosts.Any(h => h.Wallpaper.UsesSystemInfo);
        bool needMedia = (s.DesktopOverlayEnabled && s.DesktopOverlayShowNowPlaying) || hosts.Any(h => h.Wallpaper.UsesNowPlaying);

        if (needAudio) _audioCapture.Start(); else _audioCapture.Stop();
        if (needSysInfo) _telemetry.Start(); else _telemetry.Stop();
        if (needMedia) _ = _mediaSession.StartAsync(); else _mediaSession.Stop();
    }

    private void OnPlaybackStateEvaluated(Dictionary<string, PlaybackState> states, bool isDesktopFocused)
    {
        bool focusChanged = _isDesktopCurrentlyFocused != isDesktopFocused;
        _isDesktopCurrentlyFocused = isDesktopFocused;
        if (focusChanged && _settingsService.Current.PerformanceProfile == PerformanceMode.Eco)
            RefreshTelemetrySubscriptions();

        if (_screensaverHosts.Count > 0) return;

        foreach (var host in SnapshotHosts())
        {
            if (IsFocusModeActive)
            {
                host.SetMuted(true);
                if (_focusFreezeReady)
                    host.SetPaused(true);
                continue;
            }

            if (host.MonitorDeviceId == SpanKey)
            {
                bool allPaused = states.Values.All(s => s.ShouldPause);
                bool anyMute = states.Values.Any(s => s.ShouldMute);
                host.SetPaused(allPaused);
                host.SetMuted(anyMute);
            }
            else if (states.TryGetValue(host.MonitorDeviceId, out var st))
            {
                host.SetPaused(st.ShouldPause);
                host.SetMuted(st.ShouldMute);
            }
        }
    }

    private void OnMouseMoved(int x, int y)
    {
        foreach (var h in SnapshotHosts()) h.SendMouseMove(x, y);
    }

    private void OnMouseButton(int x, int y, int btn, bool isDown)
    {
        foreach (var h in SnapshotHosts()) h.SendMouseButton(x, y, btn, isDown);
    }

    private void OnMouseWheel(int x, int y, int delta)
    {
        foreach (var h in SnapshotHosts()) h.SendMouseWheel(x, y, delta);
    }

    private void OnAudioSpectrum(float[] bins)
    {
        foreach (var h in SnapshotHosts()) h.SendAudioData(bins);
    }

    private void OnSystemTelemetry(string json)
    {
        foreach (var h in SnapshotHosts()) h.SendSystemInfo(json);
    }

    private void OnMediaTrackUpdated(string json)
    {
        foreach (var h in SnapshotHosts()) h.SendNowPlaying(json);
        var s = _settingsService.Current;
        if (s.DesktopOverlayEnabled && _overlayWindows.Count > 0)
        {
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                foreach (var w in _overlayWindows.Values)
                    w.UpdateNowPlaying(json, s.DesktopOverlayShowNowPlaying);
            });
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            var monitors = _displayService.GetMonitors();
            var virtualBounds = _displayService.GetVirtualScreenBounds();
            foreach (var h in SnapshotHosts())
            {
                if (h.MonitorDeviceId == SpanKey)
                    h.UpdateBounds(virtualBounds);
                else
                {
                    var m = monitors.FirstOrDefault(x => string.Equals(x.DeviceId, h.MonitorDeviceId, StringComparison.OrdinalIgnoreCase));
                    if (m is not null) h.UpdateBounds(m.Bounds);
                }
            }
            StateChanged?.Invoke();
        });
    }

    public async ValueTask DisposeAsync()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        await StopScreensaverAsync();
        await CloseAllWallpapersAsync(clearSettings: false);
        foreach (var w in _overlayWindows.Values)
            w.DetachAndClose();
        _overlayWindows.Clear();
        _desktopHost.RefreshDesktop();
        _desktopIcons.Dispose();
        _taskbarStyle.Dispose();
        _systemBackdropOverride.Dispose();
        _resourceMonitor.Dispose();
        _screensaver.Dispose();
        _inputForwarder.Dispose();
        _playbackMonitor.Dispose();
        _audioCapture.Dispose();
        _telemetry.Dispose();
        _mediaSession.Dispose();
    }
}
