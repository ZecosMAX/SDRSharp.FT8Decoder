using System.Numerics;

namespace SDRSharp.FT8Decoder.Decoder;

internal readonly record struct Sample(float I, float Q);

// One 160 ms symbol per transform. Overlap and zero padding give a 40 ms
// time step and 1.5625 Hz bin spacing. Input is filtered, complex USB IF.
internal sealed class Spectrum
{
    public const int SampleRate = 12800;
    public const int SlotSamples = SampleRate * 15;
    public const int Oversample = 4;
    public const float BinHz = 6.25f / Oversample;
    public const int Bins = 2561; // 0..4000 Hz
    private const int Symbol = 2048;
    private const int Size = Symbol * Oversample;
    private const int Hop = Symbol / Oversample;
    internal const int Frames = (SlotSamples - Symbol) / Hop + 1;

    private readonly Sample[] _fft = new Sample[Size];
    private readonly Sample[] _roots = new Sample[Size / 2];
    private readonly int[] _reversed = new int[Symbol];
    private readonly float[] _window = new float[Symbol];
    private readonly float[] _empty = new float[Bins];
    private readonly float[][] _rows = new float[Frames][];
    private readonly Sample[][] _phase = new Sample[Frames][];
    public Sample Phasor(int frame, int bin) => (uint)frame < Frames ? _phase[frame][bin] : default;
    public float[] this[int i] => (uint)i < Frames ? _rows[i] : _empty;
    public float NoiseBandwidth { get; }

    public Spectrum()
    {
        for (int i = 0; i < Frames; i++)
        {
            _rows[i] = new float[Bins];
            _phase[i] = new Sample[Bins];
        }
        for (int i = 0; i < Size / 2; i++)
        {
            double phase = -Math.Tau * i / Size;
            _roots[i] = new((float)Math.Cos(phase), (float)Math.Sin(phase));
        }

        // Raised-cosine tapers suppress transitions without losing too much
        // integration time. Normalize for unit gain at the center of a bin.
        for (int i = 0; i < Symbol; i++)
        {
            int rev = 0;
            for (int k = 0; k < BitOperations.Log2(Size); k++)
                rev = (rev << 1) | ((i >> k) & 1);
            _reversed[i] = rev;
            double x = Math.Min(i, Symbol - i) / (Symbol * 0.15);
            _window[i] = x >= 1 ? 1 : (float)(0.5 - 0.5 * Math.Cos(Math.PI * x));
        }
        float sum = _window.Sum();
        for (int i = 0; i < Symbol; i++) _window[i] /= sum;
        NoiseBandwidth = SampleRate * _window.Sum(x => x * x);
    }

    public void Analyze(ReadOnlySpan<Sample> samples)
    {
        if (samples.Length != SlotSamples) throw new ArgumentException("Expected 15 seconds of IF.");
        for (int t = 0; t < Frames; t++)
        {
            Array.Clear(_fft);
            for (int k = 0; k < Symbol; k++)
            {
                var s = samples[t * Hop + k];
                _fft[_reversed[k]] = new(s.I * _window[k], s.Q * _window[k]);
            }
            Transform();
            Array.Copy(_fft, _phase[t], Bins);
            var row = _rows[t];
            for (int k = 0; k < row.Length; k++)
            {
                var x = _fft[k];
                row[k] = MathF.Sqrt(x.I * x.I + x.Q * x.Q);
            }
        }
    }

    private void Transform()
    {
        for (int half = 1; half < Size; half *= 2)
        {
            int stride = Size / (half * 2);
            for (int start = 0; start < Size; start += half * 2)
            {
                for (int j = 0; j < half; j++)
                {
                    var w = _roots[j * stride];
                    int p = start + j;
                    var a = _fft[p];
                    var b = _fft[p + half];
                    float re = w.I * b.I - w.Q * b.Q;
                    float im = w.I * b.Q + w.Q * b.I;
                    _fft[p] = new(a.I + re, a.Q + im);
                    _fft[p + half] = new(a.I - re, a.Q - im);
                }
            }
        }
    }
}
