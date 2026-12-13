namespace SDRSharp.FT8Decoder.Decoder;

// Fractional-delay FIR. Linear interpolation can produce additional, perfectly
// decodable copies of strong FT8 messages at the wrong frequencies.
internal sealed class IfResampler
{
    private const int Phases = 128;
    private readonly float[][] _filter = new float[Phases + 1][];
    private readonly Sample[] _delay;
    private int _index;
    private readonly int _length;

    public IfResampler(double rate)
    {
        int half = (int)Math.Ceiling(rate / 500);
        _length = 2 * half + 1;
        _delay = new Sample[2 * _length];
        double cutoff = Math.Min(5000, rate * 0.44) / rate;
        for (int p = 0; p <= Phases; p++)
        {
            float[] taps = _filter[p] = new float[_length];
            double sum = 0;
            for (int i = 0; i < _length; i++)
            {
                double x = i - half + 1 - (double)p / Phases;
                double sinc = x == 0 ? 2 * cutoff : Math.Sin(Math.Tau * cutoff * x) / (Math.PI * x);
                double w = Math.PI * (i - half) / half;
                taps[i] = (float)(sinc * (0.42 + 0.5 * Math.Cos(w) + 0.08 * Math.Cos(2 * w)));
                sum += taps[i];
            }
            for (int i = 0; i < taps.Length; i++) taps[i] /= (float)sum;
        }
    }

    public void Append(Sample current)
    {
        _delay[_index] = _delay[_index + _length] = current;
        if (++_index == _length) _index = 0;
    }

    public Sample Interpolate(double fraction)
    {
        float i = 0, q = 0;
        var taps = _filter[(int)Math.Round(fraction * Phases)];
        for (int k = 0; k < taps.Length; k++)
        {
            var s = _delay[_index + k];
            i += taps[k] * s.I;
            q += taps[k] * s.Q;
        }
        return new(i, q);
    }
}
