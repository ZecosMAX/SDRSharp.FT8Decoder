using static SDRSharp.FT8Decoder.Decoder.Spectrum;

namespace SDRSharp.FT8Decoder.Decoder;

// Estimate the quiet spectral envelope across the usable IF. Taking a local
// median either side of one station is sensitive to its immediate neighbours.
internal sealed class NoiseProfile
{
    private readonly double[] _coefficients = new double[5];
    private double _left, _right;

    private double Normalize(double bin) => 2 * (bin - _left) / (_right - _left) - 1;

    public double Power(int bin)
    {
        double x = Normalize(Math.Clamp(bin, _left, _right));
        double db = 0;
        for (int j = 4; j >= 0; j--) db = db * x + _coefficients[j];
        return Math.Pow(10, (db + 0.65) / 10);
    }

    public void Fit(Spectrum spectrum, int bandwidth)
    {
        // Use the same unit-gain analysis filters for signal and noise. Average
        // independent symbol windows, then fit a quartic to each segment's
        // lower decile in dB. Exclude the USB transition regions from the fit.
        const int segments = 10;
        int low = (int)(160 / BinHz);
        int high = (int)(Math.Clamp(bandwidth - 100, 550, 3850) / BinHz);
        _left = low;
        _right = high;
        int size = (high - low) / segments;
        Span<double> power = stackalloc double[size];
        Span<double> sorted = stackalloc double[size];
        Span<double> sums = stackalloc double[9];
        Span<double> rhs = stackalloc double[5];
        sums.Clear();
        rhs.Clear();
        for (int s = 0; s < segments; s++)
        {
            int start = low + s * size;
            power.Clear();
            for (int frame = 0; frame < Frames; frame += Oversample)
            {
                var row = spectrum[frame];
                for (int i = 0; i < size; i++) power[i] += row[start + i] * row[start + i];
            }
            power.CopyTo(sorted);
            sorted.Sort();
            double limit = sorted[size / 10];
            for (int i = 0; i < size; i++)
            {
                if (power[i] > limit) continue;
                double db = 10 * Math.Log10(Math.Max(1e-22, power[i] / ((Frames + 3) / 4)));
                double x = Normalize(start + i), basis = 1;
                for (int k = 0; k < sums.Length; k++)
                {
                    sums[k] += basis;
                    if (k < rhs.Length) rhs[k] += basis * db;
                    basis *= x;
                }
            }
        }

        // Normal equations for the five coefficients, in coordinates [-1,1].
        Span<double> matrix = stackalloc double[25];
        for (int i = 0; i < 5; i++)
            for (int j = 0; j < 5; j++) matrix[i * 5 + j] = sums[i + j];
        for (int i = 0; i < 5; i++)
        {
            double pivot = matrix[i * 5 + i];
            for (int j = 0; j < 5; j++)
            {
                if (j == i) continue;
                double multiple = matrix[j * 5 + i] / pivot;
                for (int k = i; k < 5; k++) matrix[j * 5 + k] -= multiple * matrix[i * 5 + k];
                rhs[j] -= multiple * rhs[i];
            }
        }
        for (int i = 0; i < 5; i++) _coefficients[i] = rhs[i] / matrix[i * 5 + i];
    }
}
