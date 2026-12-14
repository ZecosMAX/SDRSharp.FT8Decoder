using System.Numerics;
using System.Runtime.CompilerServices;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed partial class Ldpc
{
    // One 83-bit syndrome per position in the received word.
    private static readonly Lazy<UInt128[]> Columns = new(BuildColumns);

    private static UInt128[] BuildColumns()
    {
        var result = new UInt128[174];
        for (int i = 0; i < Checks.Length; i++)
            foreach (int position in Checks[i]) result[position] |= (UInt128)1 << i;
        return result;
    }

    private static int LowBit(UInt128 x) => (ulong)x != 0 ? BitOperations.TrailingZeroCount((ulong)x)
        : 64 + BitOperations.TrailingZeroCount((ulong)(x >> 64));

    // Ordered statistics decoding after unsuccessful iterative decoding.
    // Use the least reliable independent positions to satisfy all 83 checks.
    // Rank candidates by channel distance alone, keeping CRC independent.
    public static bool TryOrdered(ReadOnlySpan<float> channel, ReadOnlySpan<float> posterior,
        Span<byte> bits, bool cq)
    {
        var columns = Columns.Value;
        Span<float> confidence = stackalloc float[174];
        Span<int> order = stackalloc int[174];
        UInt128 syndrome = 0;
        for (int j = 0; j < bits.Length; j++)
        {
            order[j] = j;
            bool known = cq && (j < 29 || j is >= 74 and <= 76);
            confidence[j] = known ? float.MaxValue : Math.Abs(posterior[j]);
            bits[j] = (byte)((known ? j is 26 or 76 : posterior[j] < 0) ? 1 : 0);
            if (bits[j] != 0) syndrome ^= columns[j];
        }
        confidence.Sort(order);
        Span<UInt128> basis = stackalloc UInt128[83];
        Span<UInt128> maps = stackalloc UInt128[83];
        basis.Clear();
        Span<int> pivot = stackalloc int[83];
        Span<int> free = stackalloc int[91];
        Span<UInt128> masks = stackalloc UInt128[91];
        int rank = 0, count = 0;
        for (int i = 0; i < order.Length && confidence[i] < float.MaxValue; i++)
        {
            int j = order[i];
            UInt128 v = columns[j], mask = 0;
            while (v != 0)
            {
                int bit = LowBit(v);
                if (basis[bit] == 0)
                {
                    basis[bit] = v;
                    maps[bit] = mask ^ ((UInt128)1 << rank);
                    pivot[rank++] = j;
                    break;
                }
                v ^= basis[bit];
                mask ^= maps[bit];
            }
            if (v != 0) continue;
            free[count] = j;
            masks[count++] = mask;
        }
        if (rank != 83) return false;
        UInt128 error = 0;
        while (syndrome != 0)
        {
            int bit = LowBit(syndrome);
            syndrome ^= basis[bit];
            error ^= maps[bit];
        }

        // Precompute the cost of each byte in a parity correction. A flip
        // changes the channel penalty by +LLR for a zero and -LLR for a one.
        Span<float> costs = stackalloc float[11 * 256];
        costs.Clear();
        for (int k = 0; k < rank; k++)
        {
            int j = pivot[k], index = (k / 8) * 256, step = 1 << (k % 8);
            float delta = bits[j] == 0 ? channel[j] : -channel[j];
            for (int i = 0; i < step; i++) costs[index + step + i] = costs[index + i] + delta;
        }
        Span<float> weight = stackalloc float[91];
        for (int i = 0; i < count; i++)
            weight[i] = bits[free[i]] == 0 ? channel[free[i]] : -channel[free[i]];

        float best = Cost(error, costs);
        UInt128 correction = error;
        int a = -1, b = -1, c = -1;
        for (int i = 0; i < count; i++)
        {
            UInt128 single = error ^ masks[i];
            float score = Cost(single, costs) + weight[i];
            if (score < best) (best, correction, a, b, c) = (score, single, i, -1, -1);
            for (int j = 0; j < i; j++)
            {
                UInt128 pair = single ^ masks[j];
                float extra = weight[i] + weight[j];
                score = Cost(pair, costs) + extra;
                if (score < best) (best, correction, a, b, c) = (score, pair, i, j, -1);
                if (!cq || i >= 44) continue;
                for (int k = 0; k < j; k++)
                {
                    UInt128 triple = pair ^ masks[k];
                    score = Cost(triple, costs) + extra + weight[k];
                    if (score < best) (best, correction, a, b, c) = (score, triple, i, j, k);
                }
            }
        }
        if (a >= 0) bits[free[a]] ^= 1;
        if (b >= 0) bits[free[b]] ^= 1;
        if (c >= 0) bits[free[c]] ^= 1;
        while (correction != 0)
        {
            bits[pivot[LowBit(correction)]] ^= 1;
            correction &= correction - 1;
        }
        return bits[..77].Contains((byte)1) && ValidCrc(bits) && ParityOk(bits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Cost(UInt128 mask, ReadOnlySpan<float> table)
    {
        // The correction has 83 bits. Avoid shifting a UInt128 for every
        // lookup, particularly in the 32-bit SDR# process.
        uint lo = (uint)mask, mid = (uint)(mask >> 32), hi = (uint)(mask >> 64);
        return table[(byte)lo] + table[256 + (byte)(lo >> 8)] +
               table[512 + (byte)(lo >> 16)] + table[768 + (byte)(lo >> 24)] +
               table[1024 + (byte)mid] + table[1280 + (byte)(mid >> 8)] +
               table[1536 + (byte)(mid >> 16)] + table[1792 + (byte)(mid >> 24)] +
               table[2048 + (byte)hi] + table[2304 + (byte)(hi >> 8)] +
               table[2560 + (byte)(hi >> 16)];
    }
}
