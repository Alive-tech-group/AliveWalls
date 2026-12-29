using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using AliveWall.Core.Models;
using AliveWall.Core.Native;
using AliveWall.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AliveWall.App.Services;

/// <summary>
/// Automatically runs wallpapers silently in the background for a couple of seconds
/// to capture a true-color 24-bit screenshot (thumbnail.png) and adaptive-palette
/// animated looping preview (preview.gif) whenever a wallpaper needs one.
/// </summary>
public sealed class WallpaperPreviewCaptureService : IDisposable
{
    private const int CaptureWidth = 512;
    private const int CaptureHeight = 288;
    private const int FrameCount = 12;

    private readonly WallpaperLibraryService _library;
    private readonly MpvBootstrapper _mpv;
    private readonly string _userDataDir;

    private readonly ConcurrentQueue<(WallpaperItem Item, bool Force)> _queue = new();
    private readonly HashSet<string> _queuedIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _capturingIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _stateLock = new();
    private readonly CancellationTokenSource _cts = new();

    private bool _workerRunning;
    private CoreWebView2Environment? _env;
    private Window? _captureWindow;
    private WebView2? _webView;
    private bool _disposed;

    public event Action<WallpaperItem>? PreviewReady;
    public event Action<string>? CaptureStateChanged;

    public WallpaperPreviewCaptureService(SettingsService settings, WallpaperLibraryService library, MpvBootstrapper mpv)
    {
        _library = library;
        _mpv = mpv;
        _userDataDir = Path.Combine(settings.AppDataDirectory, "WebView2-Capture");
    }

    public bool IsCapturing(string wallpaperId)
    {
        lock (_stateLock) return _capturingIds.Contains(wallpaperId) || _queuedIds.Contains(wallpaperId);
    }

    public void EnqueueMissingPreviews(IEnumerable<WallpaperItem> items)
    {
        foreach (var item in items)
        {
            if (item.Type == WallpaperType.Application) continue;
            if (item.Type == WallpaperType.Gif)
            {
                if (!item.HasAnimatedPreview && File.Exists(item.SourcePath))
                    _library.UpdatePreviewAssets(item, item.ThumbnailPath, item.SourcePath);
                continue;
            }

            bool hasThumb = !string.IsNullOrEmpty(item.ThumbnailPath) && File.Exists(item.ThumbnailPath);
            if (!item.HasAnimatedPreview || !hasThumb)
                EnqueueCapture(item, force: true);
        }
    }

    public void EnqueueCapture(WallpaperItem item, bool force = false)
    {
        if (_disposed || item.Type == WallpaperType.Application) return;
        bool hasThumb = !string.IsNullOrEmpty(item.ThumbnailPath) && File.Exists(item.ThumbnailPath);
        if (!force && item.HasAnimatedPreview && hasThumb) return;

        lock (_stateLock)
        {
            if (!_queuedIds.Add(item.Id)) return;
            _queue.Enqueue((item, force));
            if (_workerRunning)
            {
                CaptureStateChanged?.Invoke(item.Id);
                return;
            }
            _workerRunning = true;
        }

        CaptureStateChanged?.Invoke(item.Id);
        _ = Task.Run(ProcessQueueAsync);
    }

    private async Task ProcessQueueAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested && _queue.TryDequeue(out var job))
            {
                var item = job.Item;
                lock (_stateLock)
                {
                    _queuedIds.Remove(item.Id);
                    _capturingIds.Add(item.Id);
                }
                CaptureStateChanged?.Invoke(item.Id);

                try
                {
                    if (item.Type.IsVideoLike())
                        await CaptureVideoAsync(item, _cts.Token);
                    else if (item.Type is WallpaperType.Web or WallpaperType.WebUrl or WallpaperType.DepthPhoto or WallpaperType.Image)
                        await CaptureWebAsync(item, _cts.Token);
                }
                catch
                {
                    // Never crash app on preview capture failure
                }
                finally
                {
                    lock (_stateLock) _capturingIds.Remove(item.Id);
                    CaptureStateChanged?.Invoke(item.Id);
                }
            }
        }
        finally
        {
            await DisposeCaptureWindowAsync();
            lock (_stateLock) _workerRunning = false;

            if (!_disposed && !_queue.IsEmpty && !_cts.IsCancellationRequested)
            {
                lock (_stateLock)
                {
                    if (!_workerRunning)
                    {
                        _workerRunning = true;
                        _ = Task.Run(ProcessQueueAsync);
                    }
                }
            }
        }
    }

    private async Task CaptureVideoAsync(WallpaperItem item, CancellationToken ct)
    {
        var mpvExe = _mpv.FindMpvExecutable();
        if (mpvExe is null || !File.Exists(item.SourcePath)) return;

        var tmpDir = Path.Combine(Path.GetTempPath(), "AliveWall-vidprev-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = mpvExe,
                Arguments = $"--no-config --ao=null --vo=image --vo-image-format=png --vo-image-outdir=\"{tmpDir}\" --start=10% --frames={FrameCount} --vf=fps=7,scale={CaptureWidth}:{CaptureHeight}:force_original_aspect_ratio=increase,crop={CaptureWidth}:{CaptureHeight} \"{item.SourcePath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc is null) return;
            ChildProcessJob.Instance.AddProcess(proc);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(18));
            try { await proc.WaitForExitAsync(timeoutCts.Token); }
            catch { try { proc.Kill(entireProcessTree: true); } catch { } }

            var frameFiles = Directory.EnumerateFiles(tmpDir, "*.png").OrderBy(f => f).ToList();
            if (frameFiles.Count == 0) return;

            var pngFrames = new List<byte[]>(frameFiles.Count);
            foreach (var f in frameFiles)
                pngFrames.Add(await File.ReadAllBytesAsync(f, ct));

            var previewPath = Path.Combine(item.FolderPath, "preview.gif");
            var thumbPath = Path.Combine(item.FolderPath, "thumbnail.png");
            var bestThumb = AnimatedGifWriter.PickBestThumbnailFrame(pngFrames);
            await File.WriteAllBytesAsync(thumbPath, bestThumb, ct);

            if (pngFrames.Count >= 2)
            {
                AnimatedGifWriter.SaveLoopingGif(pngFrames, previewPath, frameDelayCs: 10);
                _library.UpdatePreviewAssets(item, thumbPath, previewPath);
            }
            else
            {
                _library.UpdatePreviewAssets(item, thumbPath, null);
            }
            PreviewReady?.Invoke(item);
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    private async Task CaptureWebAsync(WallpaperItem item, CancellationToken ct)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null) return;

        List<byte[]>? frames = null;
        await disp.InvokeAsync(async () =>
        {
            if (_disposed || ct.IsCancellationRequested) return;
            await EnsureCaptureWindowAsync();
            if (_webView?.CoreWebView2 is null) return;

            var core = _webView.CoreWebView2;
            var navTcs = new TaskCompletionSource<bool>();
            void OnNavCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e) => navTcs.TrySetResult(e.IsSuccess);
            core.NavigationCompleted += OnNavCompleted;

            try
            {
                if (item.Type == WallpaperType.WebUrl)
                {
                    core.Navigate(item.SourcePath);
                }
                else if (item.Type == WallpaperType.Image)
                {
                    var imgDir = Path.GetDirectoryName(item.SourcePath)!;
                    var imgFile = Path.GetFileName(item.SourcePath);
                    core.SetVirtualHostNameToFolderMapping("alivewall-cap.local", imgDir, CoreWebView2HostResourceAccessKind.Allow);
                    core.NavigateToString($"<!DOCTYPE html><html><body style='margin:0;overflow:hidden;background:#0D1120;width:100vw;height:100vh'><img src='https://alivewall-cap.local/{Uri.EscapeDataString(imgFile)}' style='width:100%;height:100%;object-fit:cover;display:block'/></body></html>");
                }
                else
                {
                    var folder = Directory.Exists(item.FolderPath) ? item.FolderPath : Path.GetDirectoryName(item.SourcePath) ?? AppContext.BaseDirectory;
                    core.SetVirtualHostNameToFolderMapping("alivewall-cap.local", folder, CoreWebView2HostResourceAccessKind.Allow);
                    var rel = Path.GetRelativePath(folder, item.SourcePath).Replace('\\', '/');
                    var encodedRel = string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));
                    core.Navigate($"https://alivewall-cap.local/{encodedRel}");
                }

                await Task.WhenAny(navTcs.Task, Task.Delay(5000, ct));
                if (ct.IsCancellationRequested) return;

                var props = _library.LoadProperties(item);
                if (props.Count > 0)
                {
                    try { await core.ExecuteScriptAsync(LivelyPropertiesSerializer.BuildAllPropertiesJs(props)); } catch { }
                }

                if (item.UsesSystemInfo)
                {
                    var fakeSys = JsonSerializer.Serialize(new
                    {
                        NameCpu = "AliveWall CPU",
                        CurrentCpu = 24,
                        TotalRam = 16384,
                        UsedRam = 6900,
                        CurrentRam = 9484
                    });
                    try { await core.ExecuteScriptAsync($"typeof window.livelySystemInformation==='function'&&window.livelySystemInformation({JsonSerializer.Serialize(fakeSys)});"); } catch { }
                }

                // Warm up shaders/particles so fade-in transitions finish before capture starts
                await Task.Delay(1600, ct);

                frames = new List<byte[]>(FrameCount);
                for (int i = 0; i < FrameCount && !ct.IsCancellationRequested; i++)
                {
                    double t = i / (double)Math.Max(1, FrameCount - 1);
                    int mx = (int)(CaptureWidth * (0.25 + 0.5 * t));
                    int my = (int)(CaptureHeight * (0.5 + 0.18 * Math.Sin(t * Math.PI * 2)));
                    try
                    {
                        await core.ExecuteScriptAsync($"document.dispatchEvent(new PointerEvent('pointermove',{{bubbles:true,clientX:{mx},clientY:{my}}}));window.dispatchEvent(new PointerEvent('pointermove',{{bubbles:true,clientX:{mx},clientY:{my}}}));");
                        if (item.UsesAudio)
                        {
                            var bins = Enumerable.Range(0, 128).Select(k => Math.Round(Math.Clamp(0.24 + 0.68 * Math.Abs(Math.Sin(k * 0.22 + i * 0.75)), 0, 1), 2)).ToArray();
                            await core.ExecuteScriptAsync($"typeof window.livelyAudioListener==='function'&&window.livelyAudioListener({JsonSerializer.Serialize(bins)});");
                        }
                    }
                    catch { }

                    using var ms = new MemoryStream();
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                    var bytes = ms.ToArray();
                    if (bytes.Length > 500)
                        frames.Add(bytes);

                    await Task.Delay(110, ct);
                }
            }
            finally
            {
                core.NavigationCompleted -= OnNavCompleted;
            }
        }).Task.Unwrap();

        if (frames is null || frames.Count == 0 || !Directory.Exists(item.FolderPath)) return;

        var previewPath = Path.Combine(item.FolderPath, "preview.gif");
        var thumbPath = Path.Combine(item.FolderPath, "thumbnail.png");
        var bestThumb = AnimatedGifWriter.PickBestThumbnailFrame(frames);
        await File.WriteAllBytesAsync(thumbPath, bestThumb, ct);

        if (frames.Count >= 2 && item.Type != WallpaperType.Image)
        {
            AnimatedGifWriter.SaveLoopingGif(frames, previewPath, frameDelayCs: 10);
            _library.UpdatePreviewAssets(item, thumbPath, previewPath);
        }
        else
        {
            _library.UpdatePreviewAssets(item, thumbPath, null);
        }
        PreviewReady?.Invoke(item);
    }

    private async Task EnsureCaptureWindowAsync()
    {
        if (_captureWindow is not null && _webView?.CoreWebView2 is not null) return;

        Directory.CreateDirectory(_userDataDir);
        _env ??= await CoreWebView2Environment.CreateAsync(
            null,
            _userDataDir,
            new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --enable-webgl --ignore-gpu-blocklist"
            });

        _webView = new WebView2();
        _captureWindow = new Window
        {
            Width = CaptureWidth,
            Height = CaptureHeight,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = _webView,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(13, 17, 32))
        };
        _captureWindow.Show();

        await _webView.EnsureCoreWebView2Async(_env);
        _webView.CoreWebView2.IsMuted = true;
        _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
    }

    private async Task DisposeCaptureWindowAsync()
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null) return;

        await disp.InvokeAsync(() =>
        {
            try { _webView?.Dispose(); } catch { }
            _webView = null;
            try { _captureWindow?.Close(); } catch { }
            _captureWindow = null;
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _ = DisposeCaptureWindowAsync();
        _cts.Dispose();
    }
}