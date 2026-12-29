using System.Text.Json;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace AliveWall.Core.Services;

/// <summary>
/// Reads Windows GlobalSystemMediaTransportControls (Spotify, YouTube, Edge, Chrome, VLC, etc.)
/// and emits Lively-compatible livelyCurrentTrack JSON.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private bool _running;
    private string? _lastJson;

    public bool IsRunning => _running;
    public string? LastTrackJson => _lastJson;
    public event Action<string>? TrackUpdated;

    public async Task StartAsync()
    {
        if (_running) return;
        _running = true;

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachSession(_manager.GetCurrentSession());
            await EmitCurrentTrackAsync();
        }
        catch
        {
            // Media session API unavailable
        }
    }

    public void Stop()
    {
        _running = false;
        DetachSession();
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager = null;
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        AttachSession(sender.GetCurrentSession());
        _ = EmitCurrentTrackAsync();
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        DetachSession();
        _currentSession = session;
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
        }
    }

    private void DetachSession()
    {
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _currentSession = null;
        }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        _ = EmitCurrentTrackAsync();

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        _ = EmitCurrentTrackAsync();

    public async Task EmitCurrentTrackAsync()
    {
        if (!_running) return;
        try
        {
            var session = _currentSession ?? _manager?.GetCurrentSession();
            if (session is null)
            {
                _lastJson = "null";
                TrackUpdated?.Invoke("null");
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            if (props is null || string.IsNullOrWhiteSpace(props.Title))
            {
                _lastJson = "null";
                TrackUpdated?.Invoke("null");
                return;
            }

            string? thumbnailBase64 = null;
            if (props.Thumbnail is not null)
            {
                try
                {
                    using var stream = await props.Thumbnail.OpenReadAsync();
                    if (stream is not null && stream.Size > 0 && stream.Size < 2_000_000)
                    {
                        using var reader = new DataReader(stream);
                        uint loaded = await reader.LoadAsync((uint)stream.Size);
                        var bytes = new byte[loaded];
                        reader.ReadBytes(bytes);
                        thumbnailBase64 = Convert.ToBase64String(bytes);
                    }
                }
                catch { }
            }

            var playback = session.GetPlaybackInfo();
            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var payload = new
            {
                AlbumArtist = props.AlbumArtist ?? "",
                AlbumTitle = props.AlbumTitle ?? "",
                Artist = props.Artist ?? "",
                Genres = props.Genres?.ToArray() ?? [],
                PlaybackType = props.PlaybackType?.ToString() ?? "Music",
                Subtitle = props.Subtitle ?? "",
                Thumbnail = thumbnailBase64 ?? "",
                Title = props.Title ?? "",
                TrackNumber = props.TrackNumber,
                IsPlaying = isPlaying
            };

            _lastJson = JsonSerializer.Serialize(payload);
            TrackUpdated?.Invoke(_lastJson);
        }
        catch
        {
            _lastJson = "null";
            TrackUpdated?.Invoke("null");
        }
    }

    public void Dispose() => Stop();
}
