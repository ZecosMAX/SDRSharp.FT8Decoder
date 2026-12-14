using static SDRSharp.FT8Decoder.Decoder.Spectrum;

namespace SDRSharp.FT8Decoder.Decoder;

// Suppress already decoded stations in a private copy of the slot. A second
// Costas search can then see weaker stations sharing part of the same channel.
internal sealed class Cancellation
{
    private const int Symbol = SampleRate * 4 / 25;
    private const int Length = 79 * Symbol;
    private readonly Sample[] _reference = new Sample[Length];
    private readonly Sample[] _integral = new Sample[Length + 1];
    private static readonly double[] Transition = MakeTransition();
    private const double Step = Math.Tau / 2048;
    private static readonly (double Sin, double Cos)[] Circle = Enumerable.Range(0, 2049)
        .Select(i => Math.SinCos(i * Step)).ToArray();

    private static double[] MakeTransition()
    {
        // Approximate the Gaussian frequency transition (BT = 2) near a boundary.
        var curve = new double[Symbol];
        for (int i = 0; i < curve.Length; i++)
            curve[i] = 0.5 + 0.5 * Math.Tanh(12.04 * (i / (double)Symbol - 0.5));
        return curve;
    }

    private void Reference(ReadOnlySpan<byte> tones, double hz)
    {
        double phase = 0;
        for (int j = 0; j < Length; j++)
        {
            int boundary = (j + Symbol / 2) / Symbol;
            double a = tones[Math.Max(0, boundary - 1)];
            double b = tones[Math.Min(78, boundary)];
            double tone = a + (b - a) * Transition[(j + Symbol / 2) % Symbol];
            phase += Math.Tau * (hz + 6.25 * tone) / SampleRate;
            if (phase > Math.Tau) phase -= Math.Tau;

            // Rotate the nearest tabulated point through at most pi/2048.
            // The first omitted Taylor term is below 8e-17. Keep the phase
            // accumulator independent of this approximation to avoid drift.
            int index = (int)(phase * (1 / Step) + 0.5);
            var (sin, cos) = Circle[index];
            double x = phase - index * Step, x2 = x * x;
            double s = x * (1 - x2 * (1.0 / 6)), c = 1 - x2 * (0.5 - x2 * (1.0 / 24));
            _reference[j] = new((float)(cos * c - sin * s), (float)(sin * c + cos * s));
        }
    }

    private int Align(ReadOnlySpan<Sample> samples, int guess)
    {
        int best = guess;
        double max = 0;
        // Refine 40 ms FFT timing to 2.5 ms. Sum short coherent integrations
        // noncoherently, so a fading signal need not hold phase for 12.64 s.
        for (int offset = guess - 512; offset <= guess + 512; offset += 32)
        {
            double energy = 0;
            for (int m = 0; m < Length - Symbol; m += 2 * Symbol)
            {
                double i = 0, q = 0;
                for (int k = m; k < m + 2 * Symbol; k += 16)
                {
                    if ((uint)(offset + k) >= samples.Length) continue;
                    var x = samples[offset + k];
                    var r = _reference[k];
                    i += x.I * r.I + x.Q * r.Q;
                    q += x.Q * r.I - x.I * r.Q;
                }
                energy += i * i + q * q;
            }
            if (energy > max) (max, best) = (energy, offset);
        }
        return best;
    }

    public int Locate(ReadOnlySpan<Sample> samples, int frame, double hz, ReadOnlySpan<byte> tones)
    {
        Reference(tones, hz);
        return Align(samples, frame * Symbol / Oversample);
    }

    public void Subtract(Sample[] samples, int start)
    {
        int first = Math.Max(0, -start);
        int end = Math.Min(Length, samples.Length - start);
        // Mix down along the decoded tone sequence. A running complex average
        // estimates the received amplitude and phase independently of the noise.
        _integral[first] = default;
        double re = 0, im = 0;
        for (int j = first; j < end; j++)
        {
            var x = samples[start + j];
            var r = _reference[j];
            re += x.I * r.I + x.Q * r.Q;
            im += x.Q * r.I - x.I * r.Q;
            _integral[j + 1] = new((float)re, (float)im);
        }
        for (int j = first; j < end; j++)
        {
            int lo = Math.Max(first, j - Symbol);
            int hi = Math.Min(end, j + Symbol);
            float i = (_integral[hi].I - _integral[lo].I) / (hi - lo);
            float q = (_integral[hi].Q - _integral[lo].Q) / (hi - lo);
            var r = _reference[j];
            var x = samples[start + j];
            samples[start + j] = new(x.I - (i * r.I - q * r.Q), x.Q - (q * r.I + i * r.Q));
        }
    }
}
