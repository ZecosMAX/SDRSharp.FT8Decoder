// OpenAI Codex helped implement reception logging and CSV formatting.
using SDRSharp.FT8Decoder.Decoder;
using System.Globalization;

namespace SDRSharp.FT8Decoder.Log;

internal sealed record LogEntry(DateTime Utc, string Text, double FrequencyKhz, double LocalKhz,
    string? Grid, int? DistanceKm, double SnrDb, double LevelDbfs, bool Mine, bool Cached,
    double DtSeconds, ParsedMessage Parsed, DateTime? GridHeardUtc, string HomeGrid)
{
    public const string Header = "Time (UTC),Message,Frequency (kHz),Local Frequency (kHz),QTH,Distance (km),SNR (dB),IF Level (dBFS),My call,QTH source,DT (s),Slot offset (s),Type,Sender,Recipient,Report,Grid heard (UTC),My QTH";
    public double SlotOffset => DtSeconds + 0.5;
    public string GridLabel => Grid == null ? "—" : Grid + (Cached ? "*" : "");
    public string DistanceLabel => DistanceKm is int km ? $"{km} km" : "— km";
    public string TimeShift => DtSeconds.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
    public LogEntry ForStation(Station station) => this with
    {
        HomeGrid = station.Qth,
        DistanceKm = Locator.DistanceKm(station.Qth, Grid),
        Mine = new Decoder.Message(Text).Mentions(station.Callsign)
    };

    public string ToCsv()
    {
        string safe = Text.Replace("\"", "\"\"");
        // Free text is received over the air and may be opened in a spreadsheet.
        if (safe.Length > 0 && "=+-@".Contains(safe[0])) safe = "'" + safe;
        string source = Grid == null ? "" : Cached ? "cache" : "message";
        return string.Create(CultureInfo.InvariantCulture,
            $"{Utc:yyyy-MM-ddTHH:mm:ssZ},\"{safe}\",{FrequencyKhz:F3},{LocalKhz:F3},{Grid},{DistanceKm},{SnrDb:F1},{LevelDbfs:F1},{Mine},{source},{DtSeconds:F3},{SlotOffset:F3},{Parsed.Kind},{Parsed.Sender},{Parsed.Recipient},{Parsed.Report},{GridHeardUtc:yyyy-MM-ddTHH:mm:ssZ},{HomeGrid}");
    }
}

internal sealed record HeardGrid(DateTime Utc, string Grid);

internal sealed class LogBook
{
    private readonly Dictionary<string, HeardGrid> _known = new(StringComparer.OrdinalIgnoreCase);
    public bool Changed { get; private set; }

    public void Load(Storage storage)
    {
        foreach (var (call, item) in storage.LoadLocations())
            if (ParsedMessage.IsStation(call) && item?.Grid is string grid && grid != "RR73" &&
                Locator.Valid(grid) && item.Utc.Kind == DateTimeKind.Utc)
                _known[call] = item;
    }

    public void Save(Storage storage)
    {
        if (!Changed) return;
        storage.SaveLocations(_known);
        Changed = false;
    }

    public LogEntry[] CreateRows(DateTime utc, long dialHz, IEnumerable<Reception> signals, Station home)
    {
        var received = signals.Select(r => (Rx: r, Parsed: ParsedMessage.Parse(r.Message.Text))).ToArray();
        // Learn the whole slot first. Results are ordered by frequency, not sender.
        foreach (var (r, parsed) in received)
        {
            string? sender = (parsed.Sender ?? r.Message.Sender)?.Trim('<', '>');
            string? grid = parsed.Location ?? r.Message.Grid;
            if (sender == null || !ParsedMessage.IsStation(sender) ||
                grid == null || grid == "RR73" || !Locator.Valid(grid)) continue;
            if (_known.TryGetValue(sender, out var previous) && previous.Utc > utc) continue;
            _known[sender] = new(utc, grid);
            Changed = true;
        }

        var entries = new List<LogEntry>();
        foreach (var (r, parsed) in received)
        {
            string? sender = (parsed.Sender ?? r.Message.Sender)?.Trim('<', '>');
            string? grid = parsed.Location ?? r.Message.Grid;
            if (grid == "RR73") grid = null;
            bool cached = false;
            DateTime? heard = grid == null ? null : utc;
            if (grid == null && sender != null && _known.TryGetValue(sender, out var last) && utc >= last.Utc)
            {
                grid = last.Grid;
                heard = last.Utc;
                cached = true;
            }
            entries.Add(new(utc, r.Message.Text, (dialHz + r.OffsetHz) / 1000, r.OffsetHz / 1000,
                grid, Locator.DistanceKm(home.Qth, grid), r.SnrDb, r.LevelDbfs, r.Message.Mentions(home.Callsign),
                cached, r.DtSeconds, parsed, heard, home.Qth));
        }
        return entries.ToArray();
    }
}
