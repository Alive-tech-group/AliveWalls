using System.Drawing;
using AliveWall.Core.Models;

namespace AliveWall.App.Hosts;

public interface IWallpaperHost : IAsyncDisposable
{
    string MonitorDeviceId { get; }
    Rectangle Bounds { get; }
    WallpaperItem Wallpaper { get; }
    bool IsPaused { get; }
    bool IsMuted { get; }

    Task StartAsync();
    void SetPaused(bool paused);
    void SetMuted(bool muted);
    void SetVolume(int volume);
    void ApplyProperty(string key, object? value);
    void ApplyVideoAdjustments(VideoAdjustments adjustments);
    void ApplyVisualEffects(WallpaperVisualEffects effects);
    IReadOnlyList<int> GetProcessIds();
    void UpdateBounds(Rectangle physicalBounds);
    void SendMouseMove(int screenX, int screenY);
    void SendMouseButton(int screenX, int screenY, int button, bool isDown);
    void SendMouseWheel(int screenX, int screenY, int delta);
    void SendAudioData(float[] bins);
    void SendSystemInfo(string json);
    void SendNowPlaying(string json);
    Task<byte[]?> CaptureFullResFrameAsync();
}
