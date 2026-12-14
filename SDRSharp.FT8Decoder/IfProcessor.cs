using System.Buffers;
using System.Collections.Concurrent;
using System.Threading.Channels;
using SDRSharp.FT8Decoder.Decoder;
using SDRSharp.FT8Decoder.Log;
using SDRSharp.Radio;

namespace SDRSharp.FT8Decoder;

internal sealed record Batch(DateTime Utc, LogEntry[] Rows, string? Error = null);

internal sealed class IfProcessor : IIQProcessor, IDisposable
{
    private readonly record struct Block(Sample[] Buffer, int Length, double Rate, long Dial,
                                         DateTime End, int Generation);
    private readonly Channel<Block> _queue = Channel.CreateBounded<Block>(
        new BoundedChannelOptions(512) { SingleReader = true, AllowSynchronousContinuations = false });
    private readonly Task _worker;
    private readonly Storage _storage;
    private readonly LogBook _book = new();
    private DateTime _nextCheckpoint;
    private Ft8Decoder? _decoder;
    private volatile Station _station = new();
    private volatile bool _enabled, _disposed;
    private int _generation;
    private long _dial, _lastSeen;
    private double _rate;
    private int _queuedSamples;

    internal readonly ConcurrentQueue<Batch> Batches = new();
    internal Station Station { get => _station; set => _station = value; }
    internal long LastSeen => Interlocked.Read(ref _lastSeen);
    internal double Rate => Volatile.Read(ref _rate);
    internal int Bandwidth { get; set; } = 3000;

    public IfProcessor(Storage storage)
    {
        _storage = storage;
        // SDR# can load the panel lazily. Initialize the saved limit when
        // the plugin starts, even if the user never opens Settings.
        try
        {
            _station = storage.Load(out bool needsSave);
            if (needsSave) storage.Save(_station);
        }
        catch (Exception ex) { Publish(new(DateTime.UtcNow, [], "Settings initialization failed. " + ex.Message)); }
        try { _book.Load(storage); }
        catch (Exception ex) { Publish(new(DateTime.UtcNow, [], "Grid cache load failed. " + ex.Message)); }
        _worker = Task.Run(RunAsync);
    }

    public bool Enabled
    {
        get => _enabled && !_disposed;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            InvalidateSlot();
        }
    }

    public double SampleRate
    {
        set
        {
            if (Interlocked.Exchange(ref _rate, value) != value) InvalidateSlot();
        }
    }

    internal void SetDial(long hz)
    {
        if (Interlocked.Exchange(ref _dial, hz) != hz) InvalidateSlot();
    }

    internal void InvalidateSlot() => Interlocked.Increment(ref _generation);

    // SDR# owns this buffer. Only copy it here. FFT, LDPC, logging and UI work
    // must not run on the receiver's DSP thread.
    public unsafe void Process(Complex* buffer, int length)
    {
        int generation = Volatile.Read(ref _generation);
        double rate = Rate;
        if (!Enabled || buffer == null || length <= 0 || !double.IsFinite(rate) || rate is < 6400 or > 2000000)
            return;
        var end = DateTime.UtcNow;
        Interlocked.Exchange(ref _lastSeen, end.Ticks);
        const int maxBacklog = 1 << 20;
        if (length > maxBacklog || Interlocked.Add(ref _queuedSamples, length) > maxBacklog)
        {
            if (length <= maxBacklog) Interlocked.Add(ref _queuedSamples, -length);
            InvalidateSlot();
            return;
        }
        var copy = ArrayPool<Sample>.Shared.Rent(length);
        for (int i = 0; i < length; i++) copy[i] = new(buffer[i].Real, buffer[i].Imag);
        var block = new Block(copy, length, rate, Interlocked.Read(ref _dial), end, generation);
        if (!_queue.Writer.TryWrite(block))
        {
            Release(block);
            InvalidateSlot();
        }
    }

    private void Release(Block block)
    {
        Interlocked.Add(ref _queuedSamples, -block.Length);
        ArrayPool<Sample>.Shared.Return(block.Buffer);
    }

    private async Task RunAsync()
    {
        var assembler = new SlotAssembler(Decode);
        int generation = -1;
        await foreach (var block in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                if (_disposed || block.Generation != Volatile.Read(ref _generation)) continue;
                if (block.Generation != generation)
                {
                    generation = block.Generation;
                    assembler.Reset();
                }
                assembler.Push(block.Buffer.AsSpan(0, block.Length), block.Rate, block.Dial, block.End);
            }
            catch (Exception ex)
            {
                assembler.Reset();
                Publish(new(block.End, [], "Decode failed. " + ex.Message));
            }
            finally { Release(block); }
        }
        SaveGrids();
    }

    private void SaveGrids()
    {
        try { _book.Save(_storage); }
        catch (Exception ex) { Publish(new(DateTime.UtcNow, [], "Grid cache save failed. " + ex.Message)); }
    }

    private void Decode(DateTime utc, long dial, ReadOnlySpan<Sample> samples)
    {
        Station home = Station;
        _decoder ??= new Ft8Decoder();
        _decoder.Bandwidth = Bandwidth;
        var signals = _decoder.Decode(samples, home.Callsign, home.DecoderThreads);
        var rows = _book.CreateRows(utc, dial, signals, home);
        if (utc >= _nextCheckpoint && _book.Changed)
        {
            SaveGrids();
            _nextCheckpoint = utc.AddMinutes(2);
        }
        try
        {
            _storage.Append(rows);
            Publish(new(utc, rows));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Publish(new(utc, rows, "CSV write failed. " + ex.Message));
        }
    }

    private void Publish(Batch batch)
    {
        Batches.Enqueue(batch);
        while (Batches.Count > 64) Batches.TryDequeue(out _);
    }

    public void Dispose()
    {
        _disposed = true;
        _queue.Writer.TryComplete();
        _worker.GetAwaiter().GetResult();
    }
}
