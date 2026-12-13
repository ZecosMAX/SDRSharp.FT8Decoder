namespace SDRSharp.FT8Decoder.Decoder;

internal static partial class Ldpc
{
    // Layered normalized min-sum. Positive log likelihood means a zero bit.
    public static bool TryDecode(Span<float> likelihood, Span<byte> bits)
    {
        Span<float> messages = stackalloc float[83 * 7];
        messages.Clear();
        for (int pass = 0; pass <= 28; pass++)
        {
            for (int i = 0; i < 174; i++)
                bits[i] = (byte)(likelihood[i] < 0 ? 1 : 0);

            if (ParityOk(bits))
                return bits[..77].Contains((byte)1) && ValidCrc(bits);

            int edge = 0;
            foreach (var check in Checks)
            {
                float min = float.MaxValue, second = float.MaxValue;
                int smallest = -1;
                bool odd = false;
                for (int j = 0; j < check.Length; j++)
                {
                    float value = likelihood[check[j]] - messages[edge + j];
                    odd ^= value < 0;
                    float a = Math.Abs(value);
                    if (a < min)
                    {
                        second = min;
                        min = a;
                        smallest = j;
                    }
                    else if (a < second) second = a;
                }
                for (int j = 0; j < check.Length; j++)
                {
                    int bit = check[j];
                    float extrinsic = likelihood[bit] - messages[edge];
                    float strength = 0.8f * (j == smallest ? second : min);
                    messages[edge] = (odd ^ (extrinsic < 0)) ? -strength : strength;
                    likelihood[bit] = extrinsic + messages[edge++];
                }
            }
        }
        return false;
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
