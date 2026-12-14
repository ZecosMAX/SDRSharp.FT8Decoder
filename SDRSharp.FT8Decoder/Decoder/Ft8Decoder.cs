// OpenAI Codex helped implement FT8 signal detection and measurement.
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using static SDRSharp.FT8Decoder.Decoder.Spectrum;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed record Reception(Message Message, double OffsetHz, double SnrDb, double LevelDbfs,
    double DtSeconds = 0);

internal sealed partial class Ft8Decoder
{
    private static ReadOnlySpan<byte> Costas => [3, 1, 4, 0, 6, 5, 2];
    private static ReadOnlySpan<byte> Gray => [0, 1, 3, 2, 5, 6, 4, 7];
    private readonly Spectrum _spectrum = new();
    private readonly Ldpc _serial = new();
    private readonly ConcurrentBag<Ldpc> _workers = new();
    private readonly NoiseProfile _noise = new();
    public int Bandwidth { get; set; } = 3000;
    private readonly Cancellation _cancellation = new();
    private readonly Sample[] _residual = new Sample[SlotSamples];
    private readonly Messages _messages = new();
    private readonly record struct Candidate(int Frame, int Bin, float Score);
    private const int MaxPeaks = 150;
    private readonly List<Candidate> _peaks = new();
    private readonly List<Candidate> _selected = new(MaxPeaks);
    private readonly Candidate?[] _matches = new Candidate?[MaxPeaks];
    private readonly byte[] _words = new byte[MaxPeaks * 174];
    private Span<byte> Word(int index) => _words.AsSpan(index * 174, 174);

    public List<Reception> Decode(ReadOnlySpan<Sample> samples, string ownCall, int? decoderThreads = null)
    {
        int threads = Math.Clamp(decoderThreads ?? Environment.ProcessorCount, 1, Environment.ProcessorCount);
        _messages.Learn(ownCall);
        samples.CopyTo(_residual);
        // A callsign hash may resolve between passes. Deduplicate on the 77
        // payload bits so a newly resolved call cannot create a second row.
        var decoded = new Dictionary<UInt128, Reception>();
        Search(samples, decoded, threads, subtract: true);
        if (decoded.Count > 0) Search(_residual, decoded, threads, subtract: false);
        return decoded.Values.OrderBy(r => r.OffsetHz).ToList();
    }

    private void Search(ReadOnlySpan<Sample> samples, Dictionary<UInt128, Reception> results, int threads, bool subtract)
    {
        _spectrum.Analyze(samples);
        _noise.Fit(_spectrum, Bandwidth);
        var peaks = FindPeaks();
        bool parallel = threads > 1 && peaks.Count > 1;
        if (parallel) DecodePeaks(peaks, threads);

        // A stronger peak may suppress a nearby one or teach us a callsign
        // hash. Commit in score order, including subtraction from the residual.
        Span<double> found = stackalloc double[MaxPeaks];
        int count = 0;
        Span<byte> tones = stackalloc byte[79];
        for (int i = 0; i < peaks.Count; i++)
        {
            var peak = peaks[i];
            if (AlreadyDecoded(found[..count], peak.Bin * BinHz)) continue;
            var bits = Word(i);
            var match = parallel ? _matches[i] : DecodePeak(peak, _serial, bits);
            if (match is not { } test) continue;
            UInt128 payload = 0;
            foreach (byte value in bits[..77]) payload = (payload << 1) | value;
            var message = _messages.Unpack(bits);
            if (message == null) continue;
            var rx = Measure(test, bits, message, tones);
            found[count++] = rx.OffsetHz;
            bool stronger = !results.TryGetValue(payload, out var existing) || rx.LevelDbfs > existing.LevelDbfs;
            if (!subtract && !stronger) continue;
            int start = _cancellation.Locate(samples, test.Frame, rx.OffsetHz, tones);
            if (stronger) results[payload] = rx with { DtSeconds = start / (double)SampleRate - 0.5 };
            if (subtract) _cancellation.Subtract(_residual, start);
        }
    }

    private void DecodePeaks(List<Candidate> peaks, int threads)
    {
        // The spectrum stays read-only until Parallel.For joins. Each worker
        // has private LDPC scratch space and writes only its candidate's word.
        Parallel.For(0, peaks.Count, new ParallelOptions { MaxDegreeOfParallelism = threads },
            () => _workers.TryTake(out var worker) ? worker : new Ldpc(),
            (i, _, worker) =>
            {
                _matches[i] = DecodePeak(peaks[i], worker, Word(i));
                return worker;
            },
            _workers.Add);
    }

    private static bool AlreadyDecoded(ReadOnlySpan<double> found, double frequency)
    {
        foreach (double hz in found)
            if (Math.Abs(hz - frequency) < 3) return true;
        return false;
    }

    private Candidate? DecodePeak(Candidate peak, Ldpc ldpc, Span<byte> bits)
    {
        int attempts = peak.Score > 1.4f ? 7 : 3;
        ReadOnlySpan<int> offsets = [0, 0, 0, -1, -1, 1, 1];
        for (int i = 0; i < attempts; i++)
            Demap(peak with { Frame = peak.Frame + offsets[i] }, ldpc.Channel(i), i < 3 ? i : i % 2);
        ldpc.Decode(attempts);
        for (int i = 0; i < attempts; i++)
            if (ldpc.TryRead(i, bits)) return peak with { Frame = peak.Frame + offsets[i] };
        return TryCoherent(peak, ldpc, bits) ? peak : null;
    }

    private List<Candidate> FindPeaks()
    {
        // Search all three Costas arrays. Compare each sync tone with the
        // other seven tones in the same symbol to reject carriers and AGC steps.
        const int low = 32; // 50 Hz
        const int high = Bins - 8 * Oversample;
        Span<Vector128<float>> groups = stackalloc Vector128<float>[Bins / Oversample];
        var scores = MemoryMarshal.Cast<Vector128<float>, float>(groups);
        _peaks.Clear();
        for (int t = -30; t <= 64; t++)
        {
            groups.Clear();
            for (int group = 0; group < 3; group++)
            {
                for (int k = 0; k < 7; k++)
                {
                    // Four bin offsets per tone. Keep the sum in tone order
                    // so close peaks retain their relative scores.
                    var row = MemoryMarshal.Cast<float, Vector128<float>>(
                        _spectrum[t + (group * 36 + k) * Oversample]);
                    int tone = Costas[k];
                    for (int b = low / Oversample; b <= (high - 1) / Oversample; b++)
                    {
                        var sum = row[b] + row[b + 1] + row[b + 2] + row[b + 3] +
                                  row[b + 4] + row[b + 5] + row[b + 6] + row[b + 7];
                        var valid = Vector128.GreaterThan(sum, Vector128.Create(1e-12f));
                        groups[b] += valid & (row[b + tone] / sum - Vector128.Create(0.125f));
                    }
                }
            }
            scores[high] = 0; // Discard the extra lanes of the last group.
            for (int b = low; b < high; b++)
                if (scores[b] > 0.85f && scores[b] > scores[b - 1] && scores[b] >= scores[b + 1])
                    _peaks.Add(new(t, b, scores[b]));
        }
        _peaks.Sort((a, b) => b.Score.CompareTo(a.Score));
        _selected.Clear();
        foreach (var p in _peaks)
        {
            if (NearSelected(p)) continue;
            _selected.Add(p);
            if (_selected.Count == MaxPeaks) break;
        }
        return _selected;
    }

    private bool NearSelected(Candidate p)
    {
        foreach (var q in _selected)
            if (Math.Abs(p.Bin - q.Bin) <= 3 && Math.Abs(p.Frame - q.Frame) <= 3) return true;
        return false;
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
