// OpenAI Codex helped implement FT8 signal detection and measurement.
using static SDRSharp.FT8Decoder.Decoder.Spectrum;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed record Reception(Message Message, double OffsetHz, double SnrDb, double LevelDbfs,
    double DtSeconds = 0);

internal sealed partial class Ft8Decoder
{
    private static ReadOnlySpan<byte> Costas => [3, 1, 4, 0, 6, 5, 2];
    private static ReadOnlySpan<byte> Gray => [0, 1, 3, 2, 5, 6, 4, 7];
    private readonly Spectrum _spectrum = new();
    private readonly NoiseProfile _noise = new();
    public int Bandwidth { get; set; } = 3000;
    private readonly Cancellation _cancellation = new();
    private readonly Sample[] _residual = new Sample[SlotSamples];
    private readonly Messages _messages = new();
    private readonly record struct Candidate(int Frame, int Bin, float Score);

    public List<Reception> Decode(ReadOnlySpan<Sample> samples, string ownCall)
    {
        _messages.Learn(ownCall);
        samples.CopyTo(_residual);
        // A callsign hash may resolve between passes. Deduplicate on the 77
        // payload bits so a newly resolved call cannot create a second row.
        var decoded = new Dictionary<UInt128, Reception>();
        Search(samples, decoded, subtract: true);
        if (decoded.Count > 0) Search(_residual, decoded, subtract: false);
        return decoded.Values.OrderBy(r => r.OffsetHz).ToList();
    }

    private void Search(ReadOnlySpan<Sample> samples, Dictionary<UInt128, Reception> results, bool subtract)
    {
        _spectrum.Analyze(samples);
        _noise.Fit(_spectrum, Bandwidth);
        var found = new List<double>();
        Span<byte> tones = stackalloc byte[79];
        Span<byte> bits = stackalloc byte[174];
        Span<float> llr = stackalloc float[174];
        foreach (var peak in FindPeaks())
        {
            if (found.Any(hz => Math.Abs(hz - peak.Bin * BinHz) < 3)) continue;
            int attempts = peak.Score > 1.4f ? 7 : 3;
            for (int attempt = 0; attempt <= attempts; attempt++)
            {
                var test = peak with { Frame = peak.Frame + (attempt switch
                {
                    3 or 4 => -1, 5 or 6 => 1, _ => 0
                }) };
                if (attempt == attempts)
                {
                    if (!TryCoherent(peak, bits, llr)) break;
                    test = peak;
                }
                else
                {
                    Demap(test, llr, attempt < 3 ? attempt : attempt % 2);
                    if (!Ldpc.TryDecode(llr, bits)) continue;
                }
                UInt128 payload = 0;
                foreach (byte value in bits[..77]) payload = (payload << 1) | value;
                var message = _messages.Unpack(bits);
                if (message != null)
                {
                    var rx = Measure(test, bits, message, tones);
                    int start = _cancellation.Locate(samples, test.Frame, rx.OffsetHz, tones);
                    rx = rx with { DtSeconds = start / (double)SampleRate - 0.5 };
                    found.Add(rx.OffsetHz);
                    if (!results.TryGetValue(payload, out var existing) || rx.LevelDbfs > existing.LevelDbfs)
                        results[payload] = rx;
                    if (subtract) _cancellation.Subtract(_residual, start);
                }
                break;
            }
        }
    }

    private List<Candidate> FindPeaks()
    {
        // Search all three Costas arrays. Compare each sync tone with the
        // other seven tones in the same symbol to reject carriers and AGC steps.
        const int low = 32; // 50 Hz
        const int high = Bins - 8 * Oversample;
        var scores = new float[Bins];
        var peaks = new List<Candidate>();
        for (int t = -30; t <= 64; t++)
        {
            Array.Clear(scores);
            for (int group = 0; group < 3; group++)
            {
                for (int k = 0; k < 7; k++)
                {
                    var row = _spectrum[t + (group * 36 + k) * Oversample];
                    int tone = Costas[k] * Oversample;
                    for (int b = low; b < high; b++)
                    {
                        float sum = row[b] + row[b + 4] + row[b + 8] + row[b + 12] +
                                    row[b + 16] + row[b + 20] + row[b + 24] + row[b + 28];
                        if (sum > 1e-12f) scores[b] += row[b + tone] / sum - 0.125f;
                    }
                }
            }
            for (int b = low; b < high; b++)
                if (scores[b] > 0.85f && scores[b] > scores[b - 1] && scores[b] >= scores[b + 1])
                    peaks.Add(new(t, b, scores[b]));
        }
        peaks.Sort((a, b) => b.Score.CompareTo(a.Score));
        var selected = new List<Candidate>();
        foreach (var p in peaks)
        {
            if (selected.Any(q => Math.Abs(p.Bin - q.Bin) <= 3 && Math.Abs(p.Frame - q.Frame) <= 3))
                continue;
            selected.Add(p);
            if (selected.Count == 150) break;
        }
        return selected;
    }

    private void Demap(Candidate peak, Span<float> llr, int metric)
    {
        Span<float> values = stackalloc float[8];
        for (int i = 0; i < 58; i++)
        {
            int symbol = i + (i < 29 ? 7 : 14);
            var row = _spectrum[peak.Frame + symbol * Oversample];
            float sum = 1e-15f;
            for (int j = 0; j < 8; j++)
            {
                float a = row[peak.Bin + Gray[j] * Oversample];
                sum += a;
                values[j] = metric == 1 ? MathF.Log(MathF.Max(a, 1e-15f)) : a;
            }
            if (metric == 2)
                for (int j = 0; j < 8; j++) values[j] /= sum;
            SoftBits(values, llr.Slice(3 * i, 3));
        }
    }

    private Reception Measure(Candidate p, ReadOnlySpan<byte> bits, Message message, Span<byte> tones)
    {
        int count = 0, bit = 0;
        double power = 0, left = 0, right = 0;
        for (int s = 0; s < 79; s++)
        {
            int tone;
            if (s % 36 < 7) tone = Costas[s % 36];
            else
            {
                tone = Gray[bits[bit] * 4 + bits[bit + 1] * 2 + bits[bit + 2]];
                bit += 3;
            }
            tones[s] = (byte)tone;
            var row = _spectrum[p.Frame + s * Oversample];
            int b = p.Bin + tone * Oversample;
            if (row[b] <= 0) continue;
            power += row[b] * row[b];
            left += row[b - 1] * row[b - 1];
            right += row[b + 1] * row[b + 1];
            count++;
        }
        double floor = _noise.Power(p.Bin);
        double measured = Math.Max(1e-22, power / Math.Max(1, count));
        // Convert from our FFT window's equivalent noise bandwidth to 2500 Hz.
        // Use a reporting floor only after a successful parity and CRC check.
        double ratio = Math.Max(0, measured / floor - 1) * _spectrum.NoiseBandwidth / 2500;
        double snr = Math.Max(-25, 10 * Math.Log10(ratio));
        double delta = (right - left) / Math.Max(1e-20, 2 * (2 * power - left - right));
        double hz = (p.Bin + Math.Clamp(delta, -1, 1)) * BinHz;
        return new(message, hz, snr, 10 * Math.Log10(measured));
    }
}
