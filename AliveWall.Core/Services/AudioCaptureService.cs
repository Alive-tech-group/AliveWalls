using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AliveWall.Core.Services;

public sealed class AudioCaptureService : IDisposable
{
    private readonly AudioSpectrumProcessor _processor = new();
    private WasapiLoopbackCapture? _capture;
    private System.Threading.Timer? _emitTimer;
    private readonly object _lock = new();
    private bool _running;

    public bool IsRunning => _running;
    public event Action<float[]>? SpectrumUpdated;

    public void Start()
    {
        lock (_lock)
        {
            if (_running) return;
            try
            {
                _capture = new WasapiLoopbackCapture();
                _capture.DataAvailable += OnDataAvailable;
                _capture.RecordingStopped += (_, _) => { };
                _capture.StartRecording();
                _emitTimer = new System.Threading.Timer(_ => Emit(), null, 33, 33); // ~30 Hz
                _running = true;
            }
            catch
            {
                StopInternal();
            }
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopInternal();
        }
    }

    private void StopInternal()
    {
        _running = false;
        _emitTimer?.Dispose();
        _emitTimer = null;

        if (_capture is not null)
        {
            try
            {
                _capture.DataAvailable -= OnDataAvailable;
                _capture.StopRecording();
                _capture.Dispose();
            }
            catch
            {
                // Ignore stop errors
            }
            _capture = null;
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_capture is null || e.BytesRecorded == 0) return;

        var format = _capture.WaveFormat;
        int channels = Math.Max(1, format.Channels);

        lock (_lock)
        {
            if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
            {
                int frames = e.BytesRecorded / (4 * channels);
                for (int i = 0; i < frames; i++)
                {
                    float sum = 0f;
                    int offset = i * 4 * channels;
                    for (int c = 0; c < channels; c++)
                        sum += BitConverter.ToSingle(e.Buffer, offset + c * 4);
                    _processor.PushSample(sum / channels);
                }
            }
            else if (format.BitsPerSample == 16)
            {
                int frames = e.BytesRecorded / (2 * channels);
                for (int i = 0; i < frames; i++)
                {
                    float sum = 0f;
                    int offset = i * 2 * channels;
                    for (int c = 0; c < channels; c++)
                        sum += BitConverter.ToInt16(e.Buffer, offset + c * 2) / 32768f;
                    _processor.PushSample(sum / channels);
                }
            }
        }
    }

    private void Emit()
    {
        float[] bins;
        lock (_lock)
        {
            if (!_running) return;
            bins = (float[])_processor.ComputeBins().Clone();
        }
        SpectrumUpdated?.Invoke(bins);
    }

    public void Dispose() => Stop();
}
