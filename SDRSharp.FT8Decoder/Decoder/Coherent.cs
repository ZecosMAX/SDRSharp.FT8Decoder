using System.Numerics;
using static SDRSharp.FT8Decoder.Decoder.Spectrum;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed partial class Ft8Decoder
{
    // At 6.25 Hz spacing every tone completes an integer number of cycles
    // per symbol. After carrier and timing correction neighbouring symbols
    // consequently share phase, even when their individual FFT peaks are weak.
    private readonly record struct Alignment(int Delay, int Drift, double Quality);
    private const int PhaseMetrics = 5;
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

    private bool TryCoherent(Candidate p, Ldpc ldpc, Span<byte> bits)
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
        Span<float> narrow = stackalloc float[58 * 8];
        Span<float> wide = stackalloc float[58 * 8];
        narrow.Fill(float.NegativeInfinity);
        wide.Fill(float.NegativeInfinity);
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
            // Both radii use the same projections and nearest neighbours.
            for (int i = 0; i < 58; i++)
            {
                int s = i + (i < 29 ? 7 : 14);
                float near = maxima[s - 1] + maxima[s + 1];
                float full = near + (maxima[s - 2] + maxima[s + 2]) + (maxima[s - 3] + maxima[s + 3]);
                for (int k = 0; k < 8; k++)
                {
                    float score = projections[s * 8 + Gray[k]];
                    int j = i * 8 + k;
                    narrow[j] = Math.Max(narrow[j], near + score);
                    wide[j] = Math.Max(wide[j], full + score);
                }
            }
        }
        SetScores(ldpc, 0, narrow, tryCq);
        SetScores(ldpc, 1, wide, tryCq);

        // For a stable carrier use the three synchronizers as phase anchors.
        // Resolve the possible cycle ambiguity with the LDPC and CRC checks.
        int attempt = 2;
        Span<float> best = narrow;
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
            SetScores(ldpc, attempt++, best, tryCq);
        }

        // Two integration radii, then three carrier phases. Read in the
        // original priority order, trying the CQ prior after each metric.
        ldpc.Decode(tryCq ? PhaseMetrics * 2 : PhaseMetrics);
        for (int i = 0; i < PhaseMetrics; i++)
        {
            bool deep = i < 2 ? sync.Quality >= 20 : i == 2 && sync.Quality >= 18;
            if (ldpc.TryRead(i, bits, deep) ||
                (tryCq && ldpc.TryRead(i + PhaseMetrics, bits, deep, cq: true))) return true;
        }
        return false;
    }

    private static void SetScores(Ldpc ldpc, int attempt, ReadOnlySpan<float> scores, bool tryCq)
    {
        var llr = ldpc.Channel(attempt);
        for (int i = 0; i < 58; i++) SoftBits(scores.Slice(i * 8, 8), llr.Slice(i * 3, 3));
        if (!tryCq) return;
        var prior = ldpc.Channel(attempt + PhaseMetrics);
        llr.CopyTo(prior);
        float max = 0;
        foreach (float x in prior) max = Math.Max(max, MathF.Abs(x));
        float sure = max * 4;
        prior[..29].Fill(sure);
        prior[26] = -sure;
        prior[74] = prior[75] = sure;
        prior[76] = -sure;
    }

    private static void SoftBits(ReadOnlySpan<float> v, Span<float> result)
    {
        // The two high bits share the same four pairwise maxima.
        float a = Math.Max(v[0], v[1]), b = Math.Max(v[2], v[3]);
        float c = Math.Max(v[4], v[5]), d = Math.Max(v[6], v[7]);
        result[0] = Math.Max(a, b) - Math.Max(c, d);
        result[1] = Math.Max(a, c) - Math.Max(b, d);
        result[2] = Math.Max(Math.Max(v[0], v[2]), Math.Max(v[4], v[6])) -
                    Math.Max(Math.Max(v[1], v[3]), Math.Max(v[5], v[7]));
    }
}
