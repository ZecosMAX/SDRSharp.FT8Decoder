using System.Numerics;
using static SDRSharp.FT8Decoder.Decoder.Spectrum;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed partial class Ft8Decoder
{
    // At 6.25 Hz spacing every tone completes an integer number of cycles
    // per symbol. After carrier and timing correction neighbouring symbols
    // consequently share phase, even when their individual FFT peaks are weak.
    private readonly record struct Alignment(int Delay, int Drift, double Quality);
    private static readonly Complex[] Rotations = Enumerable.Range(0, 800)
        .Select(i => Complex.FromPolarCoordinates(1, Math.Tau * i / 800)).ToArray();

    private static Complex Rotate(int phase) => Rotations[(phase % 800 + 800) % 800];

    private Complex Bin(Candidate p, int symbol, int tone)
    {
        var s = _spectrum.Phasor(p.Frame + symbol * Oversample, p.Bin + tone * Oversample);
        return new(s.I, s.Q);
    }

    private Alignment Synchronize(Candidate p)
    {
        Span<Complex> sync = stackalloc Complex[21];
        double sum = 0;
        for (int j = 0; j < 21; j++)
        {
            int s = j / 7 * 36 + j % 7;
            sync[j] = Bin(p, s, Costas[j % 7]) * Rotate(-200 * p.Bin * s);
            var row = _spectrum[p.Frame + s * Oversample];
            for (int tone = 0; tone < 8; tone++)
            {
                double a = row[p.Bin + tone * Oversample];
                sum += a * a;
            }
        }
        if (sum < 1e-22) return default;

        // Test timing every 5 ms (1/32 symbol) and carrier every 0.125 Hz.
        // Each seven-symbol Costas block can have its own fading and phase.
        Alignment best = default;
        Span<Complex> timing = stackalloc Complex[21];
        for (int delay = -5; delay <= 5; delay++)
        {
            for (int j = 0; j < 21; j++) timing[j] = sync[j] * Rotate(delay * 25 * Costas[j % 7]);
            for (int drift = -8; drift <= 8; drift++)
            {
                Complex a = default, b = default, c = default;
                for (int j = 0; j < 7; j++)
                {
                    Complex rotation = Rotate(-drift * 16 * j);
                    a += timing[j] * rotation;
                    b += timing[7 + j] * rotation;
                    c += timing[14 + j] * rotation;
                }
                double quality = (Power(a) + Power(b) + Power(c)) * 24 / sum;
                if (quality > best.Quality) best = new(delay, drift, quality);
            }
        }
        return best;
    }

    private static double Power(Complex v) => v.Real * v.Real + v.Imaginary * v.Imaginary;

    private bool TryCoherent(Candidate p, Span<byte> bits, Span<float> llr)
    {
        var sync = Synchronize(p);
        if (sync.Quality < 11) return false;
        Span<Complex> z = stackalloc Complex[79 * 8];
        Span<double> anchor = stackalloc double[3];
        for (int s = 0; s < 79; s++)
        {
            Complex phase = Rotate(-s * (p.Bin * 200 + sync.Drift * 16));
            for (int tone = 0; tone < 8; tone++)
                z[s * 8 + tone] = Bin(p, s, tone) * phase * Rotate(sync.Delay * 25 * tone);
        }
        for (int k = 0; k < 3; k++)
        {
            Complex sum = default;
            for (int j = 0; j < 7; j++) sum += z[(k * 36 + j) * 8 + Costas[j]];
            anchor[k] = sum.Phase;
        }

        // A standard, undirected CQ starts with eight zero tones followed
        // by tone one. Only try this prior if that independent sequence
        // correlates with the signal as well as the Costas synchronization.
        Complex prefix = default;
        double energy = 0;
        for (int s = 7; s <= 15; s++)
        {
            prefix += z[s * 8 + (s == 15 ? 1 : 0)];
            for (int k = 0; k < 8; k++) energy += Power(z[s * 8 + k]);
        }
        bool tryCq = sync.Quality >= 15 && Power(prefix) * 8 > 3 * energy;

        // Marginalize an unknown common phase over small symbol groups.
        // For each phase, maximize the projection on every free tone. This
        // avoids enumerating 8^n paths as the integration window grows.
        Span<float> projections = stackalloc float[79 * 8];
        Span<float> maxima = stackalloc float[79];
        Span<float> best = stackalloc float[58 * 8];
        foreach (int radius in (ReadOnlySpan<int>)[1, 3])
        {
            best.Fill(float.NegativeInfinity);
            for (int angle = 0; angle < 16; angle++)
            {
                var axis = Rotate(angle * 50);
                for (int s = 0; s < 79; s++)
                {
                    float high = float.NegativeInfinity;
                    for (int k = 0; k < 8; k++)
                    {
                        var v = z[s * 8 + k];
                        float score = (float)(v.Real * axis.Real + v.Imaginary * axis.Imaginary);
                        projections[s * 8 + k] = score;
                        high = Math.Max(score, high);
                    }
                    maxima[s] = s % 36 < 7 ? projections[s * 8 + Costas[s % 36]] : high;
                }
                for (int i = 0; i < 58; i++)
                {
                    int s = i + (i < 29 ? 7 : 14);
                    float context = 0;
                    for (int d = 1; d <= radius; d++) context += maxima[s - d] + maxima[s + d];
                    for (int k = 0; k < 8; k++)
                        best[i * 8 + k] = Math.Max(best[i * 8 + k], context + projections[s * 8 + Gray[k]]);
                }
            }
            if (TryScores(best, bits, llr, tryCq, sync.Quality >= 20)) return true;
        }

        // For a stable carrier use the three synchronizers as phase anchors.
        // Resolve the possible cycle ambiguity with the LDPC and CRC checks.
        foreach (int wraps in (ReadOnlySpan<int>)[0, -1, 1])
        {
            for (int i = 0; i < 58; i++)
            {
                int half = i / 29;
                int s = i + (half == 0 ? 7 : 14);
                double change = Math.IEEERemainder(anchor[half + 1] - anchor[half], Math.Tau);
                double phase = anchor[half] + (change + wraps * Math.Tau) * (i % 29 + 4) / 36;
                var (sin, cos) = Math.SinCos(phase);
                for (int k = 0; k < 8; k++)
                {
                    var v = z[s * 8 + Gray[k]];
                    best[i * 8 + k] = (float)(v.Real * cos + v.Imaginary * sin);
                }
            }
            if (TryScores(best, bits, llr, tryCq, wraps == 0 && sync.Quality >= 18)) return true;
        }
        return false;
    }

    private static bool TryScores(ReadOnlySpan<float> scores, Span<byte> bits, Span<float> llr, bool tryCq, bool deep)
    {
        for (int i = 0; i < 58; i++) SoftBits(scores.Slice(i * 8, 8), llr.Slice(i * 3, 3));
        Span<float> prior = stackalloc float[174];
        llr.CopyTo(prior);
        if (Ldpc.TryDecode(llr, bits)) return true;
        if (deep && Ldpc.TryOrdered(prior, llr, bits, false)) return true;
        if (!tryCq) return false;
        float max = 0;
        foreach (float x in prior) max = Math.Max(max, MathF.Abs(x));
        float sure = max * 4;
        prior[..29].Fill(sure);
        prior[26] = -sure;
        prior[74] = prior[75] = sure;
        prior[76] = -sure;
        prior.CopyTo(llr);
        if (Ldpc.TryDecode(llr, bits)) return true;
        return deep && (Ldpc.TryOrdered(prior, llr, bits, true) || Ldpc.TryOrdered(prior, prior, bits, true));
    }

    private static void SoftBits(ReadOnlySpan<float> values, Span<float> result)
    {
        for (int bit = 0; bit < 3; bit++)
        {
            float zero = float.MinValue, one = float.MinValue;
            for (int j = 0; j < 8; j++)
            {
                if ((j & (4 >> bit)) == 0) zero = Math.Max(zero, values[j]);
                else one = Math.Max(one, values[j]);
            }
            result[bit] = zero - one;
        }
    }
}
