using System.Drawing;
using System.IO;
using System.Text.Json;
using AliveWall.Core.Models;
using AliveWall.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AliveWall.App.Hosts;

public sealed class WebWallpaperHost : IWallpaperHost
{
    private static CoreWebView2Environment? _sharedEnv;
    private static readonly SemaphoreSlim _envLock = new(1, 1);

    private readonly DesktopHostService _desktopHost;
    private readonly WallpaperLibraryService _library;
    private readonly AppSettings _settings;
    private readonly bool _isDesktopMode;
    private readonly bool _topmost;
    private readonly string _userDataDir;

    private WallpaperHostWindow? _window;
    private WebView2? _webView;
    private bool _ready;
    private bool _disposed;
    private int _currentVolume;
    private string? _lastTrackJson;
    private uint _browserPid;
    private CancellationTokenSource? _audioFadeCts;

    public string MonitorDeviceId { get; }
    public Rectangle Bounds { get; private set; }
    public WallpaperItem Wallpaper { get; }
    public bool IsPaused { get; private set; }
    public bool IsMuted { get; private set; }

    public event Action? ReadyForFullResCapture;

    public WebWallpaperHost(
        string monitorDeviceId,
        Rectangle bounds,
        WallpaperItem wallpaper,
        DesktopHostService desktopHost,
        WallpaperLibraryService library,
        AppSettings settings,
        string appDataDir,
        bool isDesktopMode = true,
        bool topmost = false)
    {
        MonitorDeviceId = monitorDeviceId;
        Bounds = bounds;
        Wallpaper = wallpaper;
        _desktopHost = desktopHost;
        _library = library;
        _settings = settings;
        _isDesktopMode = isDesktopMode;
        _topmost = topmost;
        _userDataDir = Path.Combine(appDataDir, "WebView2");
        _currentVolume = settings.MasterVolume;
        IsMuted = settings.MuteAll;
    }

    private async Task<CoreWebView2Environment> GetSharedEnvironmentAsync()
    {
        if (_sharedEnv is not null) return _sharedEnv;
        await _envLock.WaitAsync();
        try
        {
            if (_sharedEnv is null)
            {
                Directory.CreateDirectory(_userDataDir);
                var opts = new CoreWebView2EnvironmentOptions
                {
                    AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --enable-webgl --ignore-gpu-blocklist"
                };
                _sharedEnv = await CoreWebView2Environment.CreateAsync(null, _userDataDir, opts);
            }
            return _sharedEnv;
        }
        finally
        {
            _envLock.Release();
        }
    }

    public async Task StartAsync()
    {
        _window = new WallpaperHostWindow(_desktopHost, Bounds, _isDesktopMode, _topmost);
        _webView = new WebView2();
        _window.HostContainer.Children.Add(_webView);
        _window.EnsureHandleAndAttach(useLayered: true);

        var env = await GetSharedEnvironmentAsync();
        await _webView.EnsureCoreWebView2Async(env);

        var core = _webView.CoreWebView2;
        _browserPid = core.BrowserProcessId;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.IsMuted = IsMuted;

        // Inject AliveWall / Lively compatibility bridge before any page script runs
        await core.AddScriptToExecuteOnDocumentCreatedAsync(BuildBridgeScript());

        core.NavigationCompleted += async (_, _) =>
        {
            if (_disposed) return;
            _ready = true;
            await ApplyInitialStateAsync();
            _ = Task.Run(async () =>
            {
                await Task.Delay(1400);
                if (!_disposed && _ready)
                    ReadyForFullResCapture?.Invoke();
            });
        };

        // Navigate based on wallpaper type
        if (Wallpaper.Type == WallpaperType.WebUrl)
        {
            core.Navigate(Wallpaper.SourcePath);
        }
        else if (Wallpaper.Type.IsVideoLike())
        {
            var templatePath = Path.Combine(AssetsDirectoryResolver.AssetsRoot, "Templates", "video-fallback.html");
            var videoDir = Path.GetDirectoryName(Wallpaper.SourcePath)!;
            var videoFile = Path.GetFileName(Wallpaper.SourcePath);
            core.SetVirtualHostNameToFolderMapping("alivewall.local", videoDir, CoreWebView2HostResourceAccessKind.Allow);
            var html = File.Exists(templatePath)
                ? File.ReadAllText(templatePath).Replace("__VIDEO_SRC__", $"https://alivewall.local/{Uri.EscapeDataString(videoFile)}")
                : $"<html><body style='margin:0;background:#000'><video autoplay loop muted src='https://alivewall.local/{Uri.EscapeDataString(videoFile)}' style='width:100vw;height:100vh;object-fit:cover'></video></body></html>";
            core.NavigateToString(html);
        }
        else if (Wallpaper.Type is WallpaperType.Image or WallpaperType.Gif)
        {
            var imgDir = Path.GetDirectoryName(Wallpaper.SourcePath)!;
            var imgFile = Path.GetFileName(Wallpaper.SourcePath);
            core.SetVirtualHostNameToFolderMapping("alivewall.local", imgDir, CoreWebView2HostResourceAccessKind.Allow);
            var url = $"https://alivewall.local/{Uri.EscapeDataString(imgFile)}";
            core.NavigateToString($"<!DOCTYPE html><html><body style='margin:0;overflow:hidden;background:#000;width:100vw;height:100vh'><img src='{url}' style='width:100%;height:100%;object-fit:cover;display:block'/></body></html>");
        }
        else
        {
            // Local Web or 3D Depth Photo
            var folder = Wallpaper.FolderPath;
            if (!Directory.Exists(folder))
                folder = Path.GetDirectoryName(Wallpaper.SourcePath) ?? AppContext.BaseDirectory;
            core.SetVirtualHostNameToFolderMapping("alivewall.local", folder, CoreWebView2HostResourceAccessKind.Allow);
            var rel = Path.GetRelativePath(folder, Wallpaper.SourcePath).Replace('\\', '/');
            var encodedRel = string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));
            core.Navigate($"https://alivewall.local/{encodedRel}");
        }
    }

    private async Task ApplyInitialStateAsync()
    {
        if (!_ready || _disposed) return;

        // Send saved LivelyProperties overrides
        var props = _library.LoadProperties(Wallpaper);
        if (props.Count > 0)
        {
            var js = LivelyPropertiesSerializer.BuildAllPropertiesJs(props);
            await ExecuteJsAsync(js);
        }

        if (Wallpaper.Type.IsVideoLike())
        {
            ApplyVideoAdjustments(_library.GetVideoAdjustments(Wallpaper));
            await ExecuteJsAsync($"window.__ALIVE_SET_AUDIO__&&window.__ALIVE_SET_AUDIO__({(IsMuted ? "true" : "false")},{_currentVolume});");
        }

        var fx = _library.GetVisualEffects(Wallpaper);
        if (fx.BlurRadius > 0.05 || fx.DimPercent > 0)
            ApplyVisualEffects(fx);

        if (!string.IsNullOrEmpty(_lastTrackJson))
            SendNowPlaying(_lastTrackJson);

        if (IsPaused)
            await ExecuteJsAsync("window.livelyWallpaperPlaybackChanged&&window.livelyWallpaperPlaybackChanged({IsPaused:true});");
    }

    public void SetPaused(bool paused)
    {
        if (IsPaused == paused) return;
        IsPaused = paused;
        if (!_ready || _disposed || _window is null) return;

        _ = _window.Dispatcher.InvokeAsync(async () =>
        {
            if (_disposed || _webView?.CoreWebView2 is null) return;
            try
            {
                if (paused)
                {
                    await ExecuteJsAsync("window.livelyWallpaperPlaybackChanged&&window.livelyWallpaperPlaybackChanged({IsPaused:true});");
                    await _webView.CoreWebView2.TrySuspendAsync();
                }
                else
                {
                    _webView.CoreWebView2.Resume();
                    await ExecuteJsAsync("window.livelyWallpaperPlaybackChanged&&window.livelyWallpaperPlaybackChanged({IsPaused:false});");
                }
            }
            catch { }
        });
    }

    public void SetMuted(bool muted)
    {
        if (IsMuted == muted) return;
        IsMuted = muted;

        _audioFadeCts?.Cancel();
        _audioFadeCts?.Dispose();
        _audioFadeCts = null;

        if (_disposed || _window is null) return;

        if (!_settings.SmoothAudioFade || !_ready)
        {
            _ = _window.Dispatcher.InvokeAsync(() =>
            {
                if (_webView?.CoreWebView2 is not null)
                    _webView.CoreWebView2.IsMuted = muted;
                if (Wallpaper.Type.IsVideoLike())
                    _ = ExecuteJsAsync($"window.__ALIVE_SET_AUDIO__&&window.__ALIVE_SET_AUDIO__({(muted ? "true" : "false")},{_currentVolume});");
            });
            return;
        }

        var cts = new CancellationTokenSource();
        _audioFadeCts = cts;
        int targetVol = Math.Clamp(_currentVolume, 0, 100);
        _ = RunSmoothAudioFadeAsync(muted, targetVol, cts.Token);
    }

    private async Task RunSmoothAudioFadeAsync(bool toMuted, int targetVol, CancellationToken ct)
    {
        const int steps = 5;
        const int stepDelayMs = 55;

        try
        {
            if (toMuted)
            {
                for (int i = steps - 1; i >= 0; i--)
                {
                    ct.ThrowIfCancellationRequested();
                    int v = (int)Math.Round(targetVol * (i / (double)steps));
                    double v01 = Math.Clamp(v / 100.0, 0.0, 1.0);
                    await ExecuteJsAsync($"window.__ALIVE_FADE_MEDIA__&&window.__ALIVE_FADE_MEDIA__({v01.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)});window.__ALIVE_SET_AUDIO__&&window.__ALIVE_SET_AUDIO__(false,{v});");
                    if (i > 0) await Task.Delay(stepDelayMs, ct);
                }

                if (_window is not null && !_disposed)
                {
                    await _window.Dispatcher.InvokeAsync(() =>
                    {
                        if (!ct.IsCancellationRequested && _webView?.CoreWebView2 is not null)
                            _webView.CoreWebView2.IsMuted = true;
                    });
                }
            }
            else
            {
                await ExecuteJsAsync("window.__ALIVE_FADE_MEDIA__&&window.__ALIVE_FADE_MEDIA__(0);");
                if (_window is not null && !_disposed)
                {
                    await _window.Dispatcher.InvokeAsync(() =>
                    {
                        if (!ct.IsCancellationRequested && _webView?.CoreWebView2 is not null)
                            _webView.CoreWebView2.IsMuted = false;
                    });
                }

                for (int i = 1; i <= steps; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    int v = (int)Math.Round(targetVol * (i / (double)steps));
                    double v01 = Math.Clamp(v / 100.0, 0.0, 1.0);
                    await ExecuteJsAsync($"window.__ALIVE_FADE_MEDIA__&&window.__ALIVE_FADE_MEDIA__({v01.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)});window.__ALIVE_SET_AUDIO__&&window.__ALIVE_SET_AUDIO__(false,{v});");
                    if (i < steps) await Task.Delay(stepDelayMs, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer mute/unmute request
        }
    }

    public void SetVolume(int volume)
    {
        _currentVolume = Math.Clamp(volume, 0, 100);
        if (Wallpaper.Type.IsVideoLike())
            _ = ExecuteJsAsync($"window.__ALIVE_SET_AUDIO__&&window.__ALIVE_SET_AUDIO__({(IsMuted ? "true" : "false")},{_currentVolume});");
    }

    public void ApplyProperty(string key, object? value)
    {
        var js = LivelyPropertiesSerializer.BuildPropertyUpdateJs(key, value);
        _ = ExecuteJsAsync(js);
    }

    public void ApplyVideoAdjustments(VideoAdjustments adj)
    {
        if (!Wallpaper.Type.IsVideoLike()) return;
        var fit = adj.Scaler switch
        {
            VideoScalerMode.UniformToFill => "cover",
            VideoScalerMode.Uniform => "contain",
            VideoScalerMode.Fill => "fill",
            VideoScalerMode.None => "none",
            _ => "cover"
        };
        var payload = JsonSerializer.Serialize(new
        {
            speed = adj.Speed,
            brightness = adj.Brightness,
            contrast = adj.Contrast,
            saturation = adj.Saturation,
            hue = adj.Hue,
            fit
        });
        _ = ExecuteJsAsync($"window.__ALIVE_SET_VIDEO_STYLE__&&window.__ALIVE_SET_VIDEO_STYLE__({payload});");
    }

    public void ApplyVisualEffects(WallpaperVisualEffects fx)
    {
        double blur = Math.Clamp(fx.BlurRadius, 0, 24);
        int dim = Math.Clamp(fx.DimPercent, 0, 80);
        double brightness = Math.Max(0.15, 1.0 - dim / 100.0);
        string filter = (blur <= 0.05 && dim <= 0)
            ? ""
            : $"blur({blur.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px) brightness({brightness.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)})";
        string scale = blur > 0.5 ? "scale(1.04)" : "";
        _ = ExecuteJsAsync($"try{{var r=document.documentElement;if(r){{r.style.filter='{filter}';r.style.transform='{scale}';r.style.transformOrigin='center center';}}}}catch(e){{}}");
    }

    public IReadOnlyList<int> GetProcessIds() => _browserPid > 0 ? [(int)_browserPid] : [];

    public void UpdateBounds(Rectangle physicalBounds)
    {
        Bounds = physicalBounds;
        _window?.UpdatePhysicalBounds(physicalBounds);
    }

    public void Reattach() => _window?.ReattachIfDesktop();

    public void SendMouseMove(int screenX, int screenY)
    {
        if (!_ready || IsPaused || _disposed) return;
        int lx = screenX - Bounds.Left;
        int ly = screenY - Bounds.Top;
        if (lx < 0 || ly < 0 || lx > Bounds.Width || ly > Bounds.Height) return;
        _ = ExecuteJsAsync($"window.__ALIVE_DISPATCH_POINTER__&&window.__ALIVE_DISPATCH_POINTER__('pointermove',{lx},{ly},0,0);");
    }

    public void SendMouseButton(int screenX, int screenY, int button, bool isDown)
    {
        if (!_ready || IsPaused || _disposed) return;
        int lx = screenX - Bounds.Left;
        int ly = screenY - Bounds.Top;
        if (lx < 0 || ly < 0 || lx > Bounds.Width || ly > Bounds.Height) return;
        var type = isDown ? "pointerdown" : "pointerup";
        _ = ExecuteJsAsync($"window.__ALIVE_DISPATCH_POINTER__&&window.__ALIVE_DISPATCH_POINTER__('{type}',{lx},{ly},{button},0);");
    }

    public void SendMouseWheel(int screenX, int screenY, int delta)
    {
        if (!_ready || IsPaused || _disposed) return;
        int lx = screenX - Bounds.Left;
        int ly = screenY - Bounds.Top;
        _ = ExecuteJsAsync($"window.__ALIVE_DISPATCH_POINTER__&&window.__ALIVE_DISPATCH_POINTER__('wheel',{lx},{ly},0,{delta});");
    }

    public void SendAudioData(float[] bins)
    {
        if (!_ready || IsPaused || _disposed || !Wallpaper.UsesAudio) return;
        var json = JsonSerializer.Serialize(bins);
        _ = ExecuteJsAsync($"typeof window.livelyAudioListener==='function'&&window.livelyAudioListener({json});");
    }

    public void SendSystemInfo(string json)
    {
        if (!_ready || IsPaused || _disposed || !Wallpaper.UsesSystemInfo) return;
        var q = JsonSerializer.Serialize(json);
        _ = ExecuteJsAsync($"typeof window.livelySystemInformation==='function'&&window.livelySystemInformation({q});");
    }

    public void SendNowPlaying(string json)
    {
        _lastTrackJson = json;
        if (!_ready || _disposed || !Wallpaper.UsesNowPlaying) return;
        var q = JsonSerializer.Serialize(json);
        _ = ExecuteJsAsync($"typeof window.livelyCurrentTrack==='function'&&window.livelyCurrentTrack({q});");
    }

    public async Task<byte[]?> CaptureFullResFrameAsync()
    {
        if (_disposed || !_ready || _window is null || IsPaused)
            return null;

        try
        {
            return await _window.Dispatcher.InvokeAsync(async () =>
            {
                if (_disposed || !_ready || _webView?.CoreWebView2 is null)
                    return null;

                try
                {
                    using var ms = new MemoryStream();
                    await _webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                    var bytes = ms.ToArray();
                    return bytes.Length > 0 ? bytes : null;
                }
                catch
                {
                    return null;
                }
            }).Task.Unwrap();
        }
        catch
        {
            return null;
        }
    }

    private Task ExecuteJsAsync(string script)
    {
        if (_disposed || _window is null || string.IsNullOrEmpty(script))
            return Task.CompletedTask;

        return _window.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (!_disposed && _webView?.CoreWebView2 is not null)
                    await _webView.CoreWebView2.ExecuteScriptAsync(script);
            }
            catch { }
        }).Task;
    }

    private static string BuildBridgeScript() => """
        (function(){
          window.__ALIVE_PENDING_PROPS__ = {};
          window.__ALIVE_UPDATE_PROP__ = function(k, v) {
            if (typeof window.livelyPropertyListener === 'function') {
              try { window.livelyPropertyListener(k, v); } catch(e) {}
            } else {
              window.__ALIVE_PENDING_PROPS__[k] = v;
            }
          };
          window.__ALIVE_DISPATCH_POINTER__ = function(type, x, y, btn, delta) {
            try {
              var sx = Math.round(x / (window.devicePixelRatio || 1));
              var sy = Math.round(y / (window.devicePixelRatio || 1));
              var el = document.elementFromPoint(sx, sy) || document.body || window;
              if (type === 'wheel') {
                el.dispatchEvent(new WheelEvent('wheel', { bubbles: true, clientX: sx, clientY: sy, deltaY: -delta }));
              } else {
                var mtype = type === 'pointermove' ? 'mousemove' : (type === 'pointerdown' ? 'mousedown' : 'mouseup');
                el.dispatchEvent(new PointerEvent(type, { bubbles: true, clientX: sx, clientY: sy, button: btn, pointerType: 'mouse' }));
                el.dispatchEvent(new MouseEvent(mtype, { bubbles: true, clientX: sx, clientY: sy, button: btn }));
              }
            } catch(e) {}
          };
          window.__ALIVE_FADE_MEDIA__ = function(vol01) {
            try {
              var v = Math.max(0, Math.min(1, vol01));
              document.querySelectorAll('video,audio').forEach(function(m) { m.volume = v; });
            } catch(e) {}
          };
          document.addEventListener('DOMContentLoaded', function() {
            var pending = window.__ALIVE_PENDING_PROPS__;
            if (pending && typeof window.livelyPropertyListener === 'function') {
              Object.keys(pending).forEach(function(k) {
                try { window.livelyPropertyListener(k, pending[k]); } catch(e) {}
              });
              window.__ALIVE_PENDING_PROPS__ = {};
            }
          });
        })();
        """;

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _ready = false;

        try { _audioFadeCts?.Cancel(); _audioFadeCts?.Dispose(); } catch { }
        _audioFadeCts = null;
        try { _webView?.Dispose(); } catch { }
        _webView = null;
        _window?.DetachAndClose();
        return ValueTask.CompletedTask;
    }
}
