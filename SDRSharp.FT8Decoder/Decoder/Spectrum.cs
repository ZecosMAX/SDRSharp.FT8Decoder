using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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

    // Four consecutive bins per vector. Store the twiddles in the order
    // each stage reads them so the butterfly needs no gathers or shuffles.
    private readonly Vector128<float>[] _real = new Vector128<float>[Size / Oversample];
    private readonly Vector128<float>[] _imag = new Vector128<float>[Size / Oversample];
    private readonly Vector128<float>[] _cos = new Vector128<float>[Size / Oversample];
    private readonly Vector128<float>[] _sin = new Vector128<float>[Size / Oversample];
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
        var cos = MemoryMarshal.Cast<Vector128<float>, float>(_cos);
        var sin = MemoryMarshal.Cast<Vector128<float>, float>(_sin);
        for (int half = Oversample; half < Size; half *= 2)
        {
            for (int j = 0; j < half; j++)
            {
                double phase = -Math.PI * j / half;
                cos[half + j] = (float)Math.Cos(phase);
                sin[half + j] = (float)Math.Sin(phase);
            }
        }

        // Raised-cosine tapers suppress transitions without losing too much
        // integration time. Normalize for unit gain at the center of a bin.
        for (int i = 0; i < Symbol; i++)
        {
            int rev = 0;
            for (int k = 0; k < BitOperations.Log2(Symbol); k++)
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
        var real = MemoryMarshal.Cast<Vector128<float>, float>(_real);
        var imag = MemoryMarshal.Cast<Vector128<float>, float>(_imag);
        for (int t = 0; t < Frames; t++)
        {
            // After bit reversal each input is followed by three padding
            // zeros. The first two radix-2 stages just replicate that input.
            for (int k = 0; k < Symbol; k++)
            {
                var s = samples[t * Hop + k];
                int p = _reversed[k];
                _real[p] = Vector128.Create(s.I * _window[k]);
                _imag[p] = Vector128.Create(s.Q * _window[k]);
            }
            Transform();
            var phase = _phase[t];
            var row = _rows[t];
            for (int k = 0; k < row.Length; k++)
            {
                float i = real[k], q = imag[k];
                phase[k] = new(i, q);
                row[k] = MathF.Sqrt(i * i + q * q);
            }
        }
    }

    private void Transform()
    {
        for (int half = 1; half < _real.Length; half *= 2)
        {
            for (int start = 0; start < _real.Length; start += half * 2)
            {
                for (int j = 0; j < half; j++)
                {
                    var cos = _cos[half + j];
                    var sin = _sin[half + j];
                    int p = start + j, q = p + half;
                    var re = cos * _real[q] - sin * _imag[q];
                    var im = cos * _imag[q] + sin * _real[q];
                    var a = _real[p];
                    var b = _imag[p];
                    _real[p] = a + re;
                    _imag[p] = b + im;
                    _real[q] = a - re;
                    _imag[q] = b - im;
                }
            }
        }
    }
}
