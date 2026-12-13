namespace SDRSharp.FT8Decoder.Decoder;

internal delegate void SlotHandler(DateTime utc, long dialHz, ReadOnlySpan<Sample> samples);

internal sealed class SlotAssembler(SlotHandler complete)
{
    private const long Period = 15 * TimeSpan.TicksPerSecond;
    private readonly Sample[] _slot = new Sample[Spectrum.SlotSamples];
    private long _dial, _start, _expected;
    private double _rate, _untilNext;
    private IfResampler _resampler = null!;
    private int _filled;
    private bool _skip;

    public void Reset() => _rate = 0;

    // The hook timestamps the end of each callback. Use sample counts within a
    // continuous stream, so USB and scheduler jitter do not modulate the tones.
    public void Push(ReadOnlySpan<Sample> data, double rate, long dialHz, DateTime endUtc)
    {
        if (data.IsEmpty || !double.IsFinite(rate) || rate < 6400 || rate > 2_000_000) return;
        long first = endUtc.Ticks - (long)Math.Round(data.Length * TimeSpan.TicksPerSecond / rate);
        if (_rate != rate || _dial != dialHz || Math.Abs(first - _expected) > TimeSpan.TicksPerSecond * 0.6)
        {
            _rate = rate;
            _dial = dialHz;
            _start = first - first % Period;
            _filled = (int)((first - _start) * Spectrum.SampleRate / TimeSpan.TicksPerSecond);
            _skip = _filled > Spectrum.SampleRate;
            if (!_skip) Array.Clear(_slot, 0, _filled);
            _untilNext = rate / Spectrum.SampleRate;
            _resampler = new IfResampler(rate);
        }

        // Keep the delay line and fractional phase across callback boundaries.
        double step = rate / Spectrum.SampleRate;
        foreach (Sample current in data)
        {
            _resampler.Append(current);
            while (_untilNext <= 1 + 1e-10)
            {
                _slot[_filled++] = _resampler.Interpolate(_untilNext);
                _untilNext += step;
                if (_filled == _slot.Length)
                {
                    if (!_skip) complete(new DateTime(_start, DateTimeKind.Utc), _dial, _slot);
                    _start += Period;
                    _skip = false;
                    _filled = 0;
                }
            }
            _untilNext -= 1;
        }
        _expected = _start + (long)_filled * TimeSpan.TicksPerSecond / Spectrum.SampleRate;
    }
}
