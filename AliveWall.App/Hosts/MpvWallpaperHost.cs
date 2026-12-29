using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows.Forms.Integration;
using AliveWall.Core.Models;
using AliveWall.Core.Native;
using AliveWall.Core.Services;

namespace AliveWall.App.Hosts;

public sealed class MpvWallpaperHost : IWallpaperHost
{
    private readonly DesktopHostService _desktopHost;
    private readonly MpvBootstrapper _mpvBootstrapper;
    private readonly WallpaperLibraryService _library;
    private readonly AppSettings _settings;
    private readonly bool _isDesktopMode;
    private readonly bool _topmost;
    private readonly string _pipeName = $"alivewall-mpv-{Guid.NewGuid():N}";

    private WallpaperHostWindow? _window;
    private WindowsFormsHost? _formsHost;
    private System.Windows.Forms.Panel? _videoPanel;
    private Process? _mpvProcess;
    private NamedPipeClientStream? _pipe;
    private readonly SemaphoreSlim _ipcLock = new(1, 1);
    private bool _disposed;
    private int _currentVolume = 50;
    private VideoAdjustments _lastAdj = new();
    private WallpaperVisualEffects _lastFx = new();
    private CancellationTokenSource? _audioFadeCts;

    public string MonitorDeviceId { get; }
    public Rectangle Bounds { get; private set; }
    public WallpaperItem Wallpaper { get; }
    public bool IsPaused { get; private set; }
    public bool IsMuted { get; private set; } = true;

    public MpvWallpaperHost(
        string monitorDeviceId,
        Rectangle bounds,
        WallpaperItem wallpaper,
        DesktopHostService desktopHost,
        MpvBootstrapper mpvBootstrapper,
        WallpaperLibraryService library,
        AppSettings settings,
        bool isDesktopMode = true,
        bool topmost = false)
    {
        MonitorDeviceId = monitorDeviceId;
        Bounds = bounds;
        Wallpaper = wallpaper;
        _desktopHost = desktopHost;
        _mpvBootstrapper = mpvBootstrapper;
        _library = library;
        _settings = settings;
        _isDesktopMode = isDesktopMode;
        _topmost = topmost;
        _currentVolume = settings.MasterVolume;
        IsMuted = settings.MuteAll;
    }

    public async Task StartAsync()
    {
        var mpvExe = _mpvBootstrapper.FindMpvExecutable()
            ?? throw new FileNotFoundException("mpv.exe was not found.");

        _window = new WallpaperHostWindow(_desktopHost, Bounds, _isDesktopMode, _topmost);
        _videoPanel = new System.Windows.Forms.Panel
        {
            BackColor = Color.Black,
            Dock = System.Windows.Forms.DockStyle.Fill
        };
        _formsHost = new WindowsFormsHost { Child = _videoPanel };
        _window.HostContainer.Children.Add(_formsHost);
        _window.EnsureHandleAndAttach(useLayered: true);

        // Ensure WinForms Panel handle exists
        _ = _videoPanel.Handle;
        IntPtr wid = _videoPanel.Handle;

        var adj = _library.GetVideoAdjustments(Wallpaper);
        _lastAdj = adj;
        _lastFx = _library.GetVisualEffects(Wallpaper);
        var (keepAspect, panscan) = GetScalerArgs(adj.Scaler);
        var hwdec = _settings.HardwareDecoding ? "auto-safe" : "no";
        var effectiveVol = Math.Clamp((int)Math.Round(adj.Volume * (_currentVolume / 100.0)), 0, 100);
        int effectiveBrightness = Math.Clamp(adj.Brightness - (int)Math.Round(_lastFx.DimPercent * 0.7), -100, 100);

        var args = new List<string>
        {
            $"--wid={wid.ToInt64()}",
            $"--input-ipc-server=\\\\.\\pipe\\{_pipeName}",
            "--no-config",
            "--loop-file=inf",
            "--no-osc",
            "--no-osd-bar",
            "--no-border",
            "--keep-open=yes",
            "--force-window=yes",
            "--no-input-default-bindings",
            "--no-input-vo-keyboard",
            "--cursor-autohide=no",
            $"--hwdec={hwdec}",
            "--gpu-api=auto",
            $"--keepaspect={(keepAspect ? "yes" : "no")}",
            $"--panscan={panscan.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            $"--volume={effectiveVol}",
            $"--mute={(IsMuted ? "yes" : "no")}",
            $"--speed={Math.Clamp(adj.Speed, 0.1, 4.0).ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            $"--brightness={effectiveBrightness}",
            $"--contrast={adj.Contrast}",
            $"--saturation={adj.Saturation}",
            $"--gamma={adj.Gamma}",
            $"--hue={adj.Hue}",
            _lastFx.BlurRadius > 0.4 && _settings.PerformanceProfile != PerformanceMode.Eco
                ? $"--vf=gblur=sigma={Math.Clamp(_lastFx.BlurRadius, 0.4, 24).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}"
                : "--vf=",
            $"\"{Wallpaper.SourcePath}\""
        };

        var psi = new ProcessStartInfo
        {
            FileName = mpvExe,
            Arguments = string.Join(" ", args),
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(mpvExe) ?? AppContext.BaseDirectory
        };

        _mpvProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch mpv.exe.");
        ChildProcessJob.Instance.AddProcess(_mpvProcess);

        // Connect to mpv IPC named pipe asynchronously
        _ = ConnectPipeAsync();
        await Task.CompletedTask;
    }

    private async Task ConnectPipeAsync()
    {
        for (int attempt = 0; attempt < 25 && !_disposed; attempt++)
        {
            try
            {
                var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(250);
                _pipe = pipe;
                // Sync current pause/mute state right after connecting
                await SendCommandAsync(["set_property", "pause", IsPaused]);
                await SendCommandAsync(["set_property", "mute", IsMuted]);
                return;
            }
            catch
            {
                await Task.Delay(150);
            }
        }
    }

    private async Task SendCommandAsync(object[] command)
    {
        if (_disposed || _pipe is null || !_pipe.IsConnected) return;
        await _ipcLock.WaitAsync();
        try
        {
            if (_pipe is null || !_pipe.IsConnected) return;
            var json = JsonSerializer.Serialize(new { command }) + "\n";
            var bytes = Encoding.UTF8.GetBytes(json);
            await _pipe.WriteAsync(bytes);
            await _pipe.FlushAsync();
        }
        catch
        {
            // Pipe closed or mpv exiting
        }
        finally
        {
            _ipcLock.Release();
        }
    }

    public void SetPaused(bool paused)
    {
        if (IsPaused == paused) return;
        IsPaused = paused;
        _ = SendCommandAsync(["set_property", "pause", paused]);
    }

    public void SetMuted(bool muted)
    {
        if (IsMuted == muted) return;
        IsMuted = muted;

        _audioFadeCts?.Cancel();
        _audioFadeCts?.Dispose();
        _audioFadeCts = null;

        if (!_settings.SmoothAudioFade || _disposed || _pipe is null || !_pipe.IsConnected)
        {
            _ = SendCommandAsync(["set_property", "mute", muted]);
            return;
        }

        var cts = new CancellationTokenSource();
        _audioFadeCts = cts;
        var adj = _library.GetVideoAdjustments(Wallpaper);
        int targetEffective = Math.Clamp((int)Math.Round(adj.Volume * (_currentVolume / 100.0)), 0, 100);
        _ = RunSmoothAudioFadeAsync(muted, targetEffective, cts.Token);
    }

    private async Task RunSmoothAudioFadeAsync(bool toMuted, int targetEffective, CancellationToken ct)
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
                    int v = (int)Math.Round(targetEffective * (i / (double)steps));
                    await SendCommandAsync(["set_property", "volume", v]);
                    if (i > 0) await Task.Delay(stepDelayMs, ct);
                }
                await SendCommandAsync(["set_property", "mute", true]);
                await SendCommandAsync(["set_property", "volume", targetEffective]);
            }
            else
            {
                await SendCommandAsync(["set_property", "volume", 0]);
                await SendCommandAsync(["set_property", "mute", false]);
                for (int i = 1; i <= steps; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    int v = (int)Math.Round(targetEffective * (i / (double)steps));
                    await SendCommandAsync(["set_property", "volume", v]);
                    if (i < steps) await Task.Delay(stepDelayMs, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer mute/unmute call
        }
    }

    public void SetVolume(int volume)
    {
        _currentVolume = Math.Clamp(volume, 0, 100);
        var adj = _library.GetVideoAdjustments(Wallpaper);
        var effective = Math.Clamp((int)Math.Round(adj.Volume * (_currentVolume / 100.0)), 0, 100);
        _ = SendCommandAsync(["set_property", "volume", effective]);
    }

    public void ApplyProperty(string key, object? value)
    {
        // mpv wallpapers use VideoAdjustments
    }

    public void ApplyVideoAdjustments(VideoAdjustments adj)
    {
        _lastAdj = adj;
        var (keepAspect, panscan) = GetScalerArgs(adj.Scaler);
        var effectiveVol = Math.Clamp((int)Math.Round(adj.Volume * (_currentVolume / 100.0)), 0, 100);
        int effectiveBrightness = Math.Clamp(adj.Brightness - (int)Math.Round(_lastFx.DimPercent * 0.7), -100, 100);
        _ = Task.Run(async () =>
        {
            await SendCommandAsync(["set_property", "speed", Math.Clamp(adj.Speed, 0.1, 4.0)]);
            await SendCommandAsync(["set_property", "brightness", effectiveBrightness]);
            await SendCommandAsync(["set_property", "contrast", adj.Contrast]);
            await SendCommandAsync(["set_property", "saturation", adj.Saturation]);
            await SendCommandAsync(["set_property", "gamma", adj.Gamma]);
            await SendCommandAsync(["set_property", "hue", adj.Hue]);
            await SendCommandAsync(["set_property", "volume", effectiveVol]);
            await SendCommandAsync(["set_property", "keepaspect", keepAspect ? "yes" : "no"]);
            await SendCommandAsync(["set_property", "panscan", panscan]);
        });
    }

    public void ApplyVisualEffects(WallpaperVisualEffects effects)
    {
        _lastFx = effects;
        int effectiveBrightness = Math.Clamp(_lastAdj.Brightness - (int)Math.Round(effects.DimPercent * 0.7), -100, 100);
        string vf = effects.BlurRadius > 0.4 && _settings.PerformanceProfile != PerformanceMode.Eco
            ? $"gblur=sigma={Math.Clamp(effects.BlurRadius, 0.4, 24).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}"
            : "";
        _ = Task.Run(async () =>
        {
            await SendCommandAsync(["set_property", "brightness", effectiveBrightness]);
            await SendCommandAsync(["set_property", "vf", vf]);
        });
    }

    public IReadOnlyList<int> GetProcessIds()
    {
        try
        {
            if (_mpvProcess is not null && !_mpvProcess.HasExited)
                return [_mpvProcess.Id];
        }
        catch { }
        return [];
    }

    public void UpdateBounds(Rectangle physicalBounds)
    {
        Bounds = physicalBounds;
        _window?.UpdatePhysicalBounds(physicalBounds);
    }

    public void Reattach() => _window?.ReattachIfDesktop();

    public void SendMouseMove(int screenX, int screenY) { }
    public void SendMouseButton(int screenX, int screenY, int button, bool isDown) { }
    public void SendMouseWheel(int screenX, int screenY, int delta) { }
    public void SendAudioData(float[] bins) { }
    public void SendSystemInfo(string json) { }
    public void SendNowPlaying(string json) { }

    public async Task<byte[]?> CaptureFullResFrameAsync()
    {
        if (_disposed) return null;

        // Wait briefly for mpv IPC pipe to finish connecting after launch
        for (int i = 0; i < 15 && !_disposed && (_pipe is null || !_pipe.IsConnected); i++)
            await Task.Delay(100);

        if (_disposed || _pipe is null || !_pipe.IsConnected)
            return null;

        var tempPng = Path.Combine(Path.GetTempPath(), $"alivewall-shot-{Guid.NewGuid():N}.png");
        try
        {
            var mpvPath = tempPng.Replace('\\', '/');
            await SendCommandAsync(["screenshot-to-file", mpvPath, "video"]);

            long lastLen = -1;
            for (int i = 0; i < 30 && !_disposed; i++)
            {
                await Task.Delay(50);
                if (!File.Exists(tempPng)) continue;

                try
                {
                    var fi = new FileInfo(tempPng);
                    if (fi.Length > 0 && fi.Length == lastLen)
                        return await File.ReadAllBytesAsync(tempPng);
                    lastLen = fi.Length;
                }
                catch (IOException)
                {
                    // mpv is still flushing the PNG file
                }
            }

            if (File.Exists(tempPng) && new FileInfo(tempPng).Length > 0)
                return await File.ReadAllBytesAsync(tempPng);

            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPng))
                    File.Delete(tempPng);
            }
            catch { }
        }
    }

    private static (bool KeepAspect, double Panscan) GetScalerArgs(VideoScalerMode mode) => mode switch
    {
        VideoScalerMode.UniformToFill => (true, 1.0),
        VideoScalerMode.Uniform => (true, 0.0),
        VideoScalerMode.Fill => (false, 0.0),
        VideoScalerMode.None => (true, 0.0),
        _ => (true, 1.0)
    };

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try { _audioFadeCts?.Cancel(); _audioFadeCts?.Dispose(); } catch { }
        _audioFadeCts = null;
        try { await SendCommandAsync(["quit"]); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _pipe = null;

        var proc = _mpvProcess;
        _mpvProcess = null;
        if (proc is not null)
        {
            await Task.Run(() =>
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        if (!proc.WaitForExit(350))
                            proc.Kill(entireProcessTree: true);
                    }
                }
                catch { }
                proc.Dispose();
            });
        }

        _formsHost?.Dispose();
        _videoPanel?.Dispose();
        _window?.DetachAndClose();
        _ipcLock.Dispose();
    }
}
