namespace AliveWall.Core.Services;

/// <summary>
/// Converts raw PCM audio samples into 128 smoothed logarithmic frequency bins [0..1]
/// matching Lively's livelyAudioListener(audioArray) format.
/// </summary>
public sealed class AudioSpectrumProcessor
{
    public const int FftSize = 1024;
    public const int OutputBins = 128;

    private readonly float[] _ringBuffer = new float[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly float[] _real = new float[FftSize];
    private readonly float[] _imag = new float[FftSize];
    private readonly float[] _smoothed = new float[OutputBins];
    private readonly float[] _output = new float[OutputBins];
    private int _writeIndex;

    public AudioSpectrumProcessor()
    {
        // Precompute Hann window
        for (int i = 0; i < FftSize; i++)
            _window[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
    }

    public void PushSample(float monoSample)
    {
        _ringBuffer[_writeIndex] = monoSample;
        _writeIndex = (_writeIndex + 1) % FftSize;
    }

    public float[] ComputeBins(float smoothing = 0.72f)
    {
        // Copy ring buffer in chronological order with Hann window
        for (int i = 0; i < FftSize; i++)
        {
            int idx = (_writeIndex + i) % FftSize;
            _real[i] = _ringBuffer[idx] * _window[i];
            _imag[i] = 0f;
        }

        FftInPlace(_real, _imag);

        int half = FftSize / 2;
        float minLog = MathF.Log10(1f);
        float maxLog = MathF.Log10(half);

        for (int b = 0; b < OutputBins; b++)
        {
            float t0 = (float)b / OutputBins;
            float t1 = (float)(b + 1) / OutputBins;
            int start = Math.Clamp((int)MathF.Pow(10f, minLog + (maxLog - minLog) * t0), 1, half - 1);
            int end = Math.Clamp((int)MathF.Pow(10f, minLog + (maxLog - minLog) * t1), start + 1, half);

            float peak = 0f;
            for (int k = start; k < end; k++)
            {
                float mag = MathF.Sqrt(_real[k] * _real[k] + _imag[k] * _imag[k]) / (FftSize * 0.25f);
                if (mag > peak) peak = mag;
            }

            // Slight treble lift for balanced visualizers
            float tilt = 1f + t0 * 1.4f;
            float scaled = Math.Clamp(MathF.Pow(peak * tilt, 0.75f), 0f, 1f);

            float prev = _smoothed[b];
            float next = scaled >= prev
                ? prev + (scaled - prev) * 0.65f
                : prev * smoothing + scaled * (1f - smoothing);
            _smoothed[b] = Math.Clamp(next, 0f, 1f);
            _output[b] = _smoothed[b];
        }

        return _output;
    }

    public static void FftInPlace(float[] real, float[] imag)
    {
        int n = real.Length;
        // Bit-reversal permutation
        int j = 0;
        for (int i = 1; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        // Cooley-Tukey iterative FFT
        for (int len = 2; len <= n; len <<= 1)
        {
            float ang = -2f * MathF.PI / len;
            float wLenR = MathF.Cos(ang);
            float wLenI = MathF.Sin(ang);
            int halfLen = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                float wr = 1f, wi = 0f;
                for (int k = 0; k < halfLen; k++)
                {
                    int uIdx = i + k;
                    int vIdx = uIdx + halfLen;
                    float vr = real[vIdx] * wr - imag[vIdx] * wi;
                    float vi = real[vIdx] * wi + imag[vIdx] * wr;
                    real[vIdx] = real[uIdx] - vr;
                    imag[vIdx] = imag[uIdx] - vi;
                    real[uIdx] += vr;
                    imag[uIdx] += vi;
                    float nextWr = wr * wLenR - wi * wLenI;
                    wi = wr * wLenI + wi * wLenR;
                    wr = nextWr;
                }
            }
        }
    }
}
