using System.Numerics;
using System.Runtime.InteropServices;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed partial class Ldpc
{
    // At most seven amplitude metrics or five phase metrics with and without
    // a CQ prior. A lane is one independent attempt at the same candidate.
    private const int Word = 174;
    private const int MaxAttempts = 10;
    private readonly float[] _channel = new float[MaxAttempts * Word];
    private readonly float[] _posterior = new float[MaxAttempts * Word];
    private readonly bool[] _converged = new bool[MaxAttempts];
    private readonly Vector<float>[] _likelihood = new Vector<float>[Word];
    private readonly Vector<float>[] _messages = new Vector<float>[83 * 7];

    public Span<float> Channel(int attempt) => _channel.AsSpan(attempt * Word, Word);

    public void Decode(int count)
    {
        for (int first = 0; first < count; first += Vector<float>.Count)
            DecodeBatch(first, Math.Min(count - first, Vector<float>.Count));
    }

    private void DecodeBatch(int first, int count)
    {
        var lanes = MemoryMarshal.Cast<Vector<float>, float>(_likelihood);
        for (int lane = 0; lane < count; lane++)
        {
            var input = Channel(first + lane);
            for (int i = 0; i < Word; i++) lanes[i * Vector<float>.Count + lane] = input[i];
        }
        Array.Clear(_messages);
        var done = Vector.GreaterThanOrEqual(Vector<int>.Indices, new Vector<int>(count));
        for (int pass = 0; pass <= 28; pass++)
        {
            // Stop checking as soon as every active lane has failed a row.
            var failed = done;
            foreach (var check in Checks)
            {
                var parity = Vector<int>.Zero;
                foreach (int bit in check) parity ^= Vector.LessThan(_likelihood[bit], Vector<float>.Zero);
                failed |= parity;
                if (failed == Vector<int>.AllBitsSet) break;
            }
            if (failed != Vector<int>.AllBitsSet)
            {
                // Preserve the first parity solution, even if its CRC fails.
                for (int lane = 0; lane < count; lane++)
                    if (failed[lane] == 0) Save(first + lane, lane, true);
                done |= ~failed;
                if (done == Vector<int>.AllBitsSet) return;
            }
            Iterate();
        }
        // Ordered statistics uses the posterior after the last update.
        for (int lane = 0; lane < count; lane++)
            if (done[lane] == 0) Save(first + lane, lane, false);
    }

    // Layered normalized min-sum. Positive log likelihood means a zero bit.
    private void Iterate()
    {
        int edge = 0;
        foreach (var check in Checks)
        {
            var min = new Vector<float>(float.MaxValue);
            var second = min;
            var odd = Vector<int>.Zero;
            for (int j = 0; j < check.Length; j++)
            {
                var value = _likelihood[check[j]] - _messages[edge + j];
                _messages[edge + j] = value;
                odd ^= Vector.LessThan(value, Vector<float>.Zero);
                var a = Vector.Abs(value);
                second = Vector.MinNative(Vector.MaxNative(min, a), second);
                min = Vector.MinNative(a, min);
            }
            var small = min * 0.8f;
            var large = second * 0.8f;
            foreach (int bit in check)
            {
                var value = _messages[edge];
                // For tied minima both strengths are identical.
                var strength = Vector.ConditionalSelect(Vector.Equals(Vector.Abs(value), min), large, small);
                var negative = odd ^ Vector.LessThan(value, Vector<float>.Zero);
                var message = Vector.ConditionalSelect(negative, -strength, strength);
                _messages[edge++] = message;
                _likelihood[bit] = value + message;
            }
        }
    }

    private void Save(int attempt, int lane, bool converged)
    {
        _converged[attempt] = converged;
        var lanes = MemoryMarshal.Cast<Vector<float>, float>(_likelihood);
        for (int i = 0; i < Word; i++)
            _posterior[attempt * Word + i] = lanes[i * Vector<float>.Count + lane];
    }

    public bool TryRead(int attempt, Span<byte> bits, bool deep = false, bool cq = false)
    {
        var posterior = _posterior.AsSpan(attempt * Word, Word);
        if (_converged[attempt])
        {
            for (int i = 0; i < Word; i++) bits[i] = (byte)(posterior[i] < 0 ? 1 : 0);
            if (bits[..77].Contains((byte)1) && ValidCrc(bits)) return true;
        }
        if (!deep) return false;
        var channel = Channel(attempt);
        return TryOrdered(channel, posterior, bits, cq) || (cq && TryOrdered(channel, channel, bits, true));
    }

    private static bool ParityOk(ReadOnlySpan<byte> bits)
    {
        foreach (var row in Checks)
        {
            int parity = 0;
            foreach (int i in row) parity ^= bits[i];
            if (parity != 0) return false;
        }
        return true;
    }

    internal static bool ValidCrc(ReadOnlySpan<byte> bits)
    {
        int crc = 0, expected = 0;
        // FT8 pads the 77-bit payload with five zeros before CRC-14.
        for (int i = 0; i < 82; i++)
        {
            int feedback = ((crc >> 13) & 1) ^ (i < 77 ? bits[i] : 0);
            crc = (crc << 1) ^ (feedback != 0 ? 0x2757 : 0);
        }
        for (int i = 77; i < 91; i++) expected = (expected << 1) | bits[i];
        return (crc & 0x3fff) == expected;
    }
}
