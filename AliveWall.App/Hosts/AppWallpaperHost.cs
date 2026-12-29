using System.Diagnostics;
using System.Drawing;
using System.IO;
using AliveWall.Core.Models;
using AliveWall.Core.Native;
using AliveWall.Core.Services;

namespace AliveWall.App.Hosts;

public sealed class AppWallpaperHost : IWallpaperHost
{
    private readonly DesktopHostService _desktopHost;
    private Process? _process;
    private IntPtr _appHwnd;
    private bool _disposed;

    public string MonitorDeviceId { get; }
    public Rectangle Bounds { get; private set; }
    public WallpaperItem Wallpaper { get; }
    public bool IsPaused { get; private set; }
    public bool IsMuted { get; private set; }

    public AppWallpaperHost(string monitorDeviceId, Rectangle bounds, WallpaperItem wallpaper, DesktopHostService desktopHost)
    {
        MonitorDeviceId = monitorDeviceId;
        Bounds = bounds;
        Wallpaper = wallpaper;
        _desktopHost = desktopHost;
    }

    public async Task StartAsync()
    {
        if (!File.Exists(Wallpaper.SourcePath))
            throw new FileNotFoundException("Application executable not found.", Wallpaper.SourcePath);

        var psi = new ProcessStartInfo
        {
            FileName = Wallpaper.SourcePath,
            Arguments = Wallpaper.Arguments ?? "",
            WorkingDirectory = Path.GetDirectoryName(Wallpaper.SourcePath) ?? "",
            UseShellExecute = false
        };

        _process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch wallpaper app.");
        ChildProcessJob.Instance.AddProcess(_process);

        // Wait up to 8s for main window handle
        for (int i = 0; i < 40 && !_disposed; i++)
        {
            if (_process.HasExited) break;
            _process.Refresh();
            if (_process.MainWindowHandle != IntPtr.Zero)
            {
                _appHwnd = _process.MainWindowHandle;
                break;
            }
            await Task.Delay(200);
        }

        if (_appHwnd != IntPtr.Zero)
        {
            _desktopHost.AttachWallpaperWindow(_appHwnd, Bounds, useLayered: false);
        }
    }

    public void SetPaused(bool paused)
    {
        if (IsPaused == paused || _process is null || _process.HasExited) return;
        IsPaused = paused;
        if (paused) Win32.SuspendProcessById(_process.Id);
        else Win32.ResumeProcessById(_process.Id);
    }

    public void SetMuted(bool muted) => IsMuted = muted;
    public void SetVolume(int volume) { }
    public void ApplyProperty(string key, object? value) { }
    public void ApplyVideoAdjustments(VideoAdjustments adjustments) { }
    public void ApplyVisualEffects(WallpaperVisualEffects effects) { }
    public IReadOnlyList<int> GetProcessIds()
    {
        try
        {
            if (_process is not null && !_process.HasExited)
                return [_process.Id];
        }
        catch { }
        return [];
    }

    public void UpdateBounds(Rectangle physicalBounds)
    {
        Bounds = physicalBounds;
        if (_appHwnd != IntPtr.Zero)
            _desktopHost.UpdateWallpaperBounds(_appHwnd, physicalBounds);
    }

    public void Reattach()
    {
        if (_appHwnd != IntPtr.Zero)
            _desktopHost.AttachWallpaperWindow(_appHwnd, Bounds, useLayered: false);
    }

    public void SendMouseMove(int screenX, int screenY) { }
    public void SendMouseButton(int screenX, int screenY, int button, bool isDown) { }
    public void SendMouseWheel(int screenX, int screenY, int delta) { }
    public void SendAudioData(float[] bins) { }
    public void SendSystemInfo(string json) { }
    public void SendNowPlaying(string json) { }
    public Task<byte[]?> CaptureFullResFrameAsync() => Task.FromResult<byte[]?>(null);

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;

        if (_process is not null)
        {
            try
            {
                if (IsPaused && !_process.HasExited)
                    Win32.ResumeProcessById(_process.Id);
                if (!_process.HasExited)
                {
                    _process.CloseMainWindow();
                    if (!_process.WaitForExit(300))
                        _process.Kill(entireProcessTree: true);
                }
            }
            catch { }
            _process.Dispose();
            _process = null;
        }

        return ValueTask.CompletedTask;
    }
}
