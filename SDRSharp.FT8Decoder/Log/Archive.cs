// OpenAI Codex generated the initial CSV indexing and retrieval code for Statistics.
using System.Globalization;
using System.Text;

namespace SDRSharp.FT8Decoder.Log;

// The in-memory index keeps measurements and byte positions. Messages are
// read on demand for the visible page or a query, even for long sessions.
internal readonly record struct SavedRow(string Path, long Offset, int Size, DateTime Utc, int Km, double Snr);
internal readonly record struct TimeRange(DateTime Start, DateTime End)
{
    internal static readonly TimeSpan Slot = TimeSpan.FromSeconds(15);

    // Both endpoints are included. A five-minute preset covers 20 slots.
    public TimeRange Last(TimeSpan duration) => duration <= TimeSpan.Zero || End - Start + Slot <= duration
        ? this : new(End - duration + Slot, End);
}

internal sealed class Archive
{
    private readonly List<SavedRow> _rows = [];
    public IReadOnlyList<SavedRow> Rows => _rows;
    public List<(DateTime Utc, int Count)> Activity { get; } = [];
    public int SkippedRows { get; private set; }
    public int SkippedFiles { get; private set; }
    public TimeRange Bounds => _rows.Count == 0 ? default : new(_rows[0].Utc, _rows[^1].Utc);
    private const int MaxLine = 4096;

    public static Archive Load(string folder, CancellationToken token)
    {
        var result = new Archive();
        if (!Directory.Exists(folder)) return result;
        foreach (var path in Directory.EnumerateFiles(folder, "ft8-*.csv").Order())
        {
            token.ThrowIfCancellationRequested();
            try { result.Index(path, token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { result.SkippedFiles++; }
        }
        // The decoder normally appends chronologically. Sort only if two
        // files overlap or the receiver clock moved backwards.
        for (int i = 1; i < result._rows.Count; i++)
            if (result._rows[i].Utc < result._rows[i - 1].Utc)
            {
                result._rows.Sort((a, b) => a.Utc.CompareTo(b.Utc));
                break;
            }
        for (int i = 0; i < result._rows.Count;)
        {
            int j = i + 1;
            while (j < result._rows.Count && result._rows[j].Utc == result._rows[i].Utc) j++;
            result.Activity.Add((result._rows[i].Utc, j - i));
            i = j;
        }
        return result;
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);

    private void Index(string path, CancellationToken token)
    {
        using var stream = Open(path);
        long limit = stream.Length;
        var buffer = new byte[65536];
        var line = new byte[MaxLine];
        int used = 0;
        long start = 0;
        // FT8 payloads have no line breaks. Stop at the initial file length
        // and leave a partial last line for the next refresh.
        while (stream.Position < limit)
        {
            token.ThrowIfCancellationRequested();
            long pos = stream.Position;
            int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, limit - pos));
            if (n == 0) break;
            for (int i = 0; i < n; i++)
            {
                byte c = buffer[i];
                if (c != '\n')
                {
                    if (used < MaxLine) line[used++] = c;
                    continue;
                }
                int len = used > 0 && line[used - 1] == '\r' ? used - 1 : used;
                string record = Encoding.UTF8.GetString(line, 0, len);
                if (start == 0)
                {
                    if (record.TrimStart('\uFEFF') != LogEntry.Header) { SkippedFiles++; return; }
                }
                else if (used < MaxLine && TryParse(record, out var row))
                    _rows.Add(new(path, start, used + 1, row.Utc, row.DistanceKm ?? -1, row.SnrDb));
                else SkippedRows++;
                start = pos + i + 1;
                used = 0;
            }
        }
        if (start == 0 && limit > 0) SkippedFiles++;
    }

    // Only the raw message is quoted by LogEntry.ToCsv. Account for embedded
    // commas, doubled quotes and the reversible spreadsheet protection.
    internal static bool TryParse(string line, out LogEntry row)
    {
        row = null!;
        if (line.Length < 24 || line[20] != ',' || line[21] != '"' || !Stamp(line[..20], out var utc)) return false;
        int end = 22;
        while ((end = line.IndexOf('"', end)) >= 0)
        {
            if (end + 1 == line.Length) return false;
            if (line[end + 1] != '"') break;
            end += 2;
        }
        if (end <= 22 || line[end + 1] != ',') return false;
        string text = line[22..end].Replace("\"\"", "\"");
        if (text.Length > 1 && text[0] == '\'' && "=+-@".Contains(text[1])) text = text[1..];
        var f = line[(end + 2)..].Split(',');
        if (f.Length != 16 || !Number(f[0], out var rf) || !Number(f[1], out var offset) ||
            !Number(f[4], out var snr) || !Number(f[5], out var level) || !bool.TryParse(f[6], out var mine) ||
            !Number(f[8], out var dt) || !Number(f[9], out _) || Math.Abs(snr) > 500) return false;
        int? distance = null;
        if (f[3].Length > 0)
        {
            if (!int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out int km) || km > 20016)
                return false;
            distance = km;
        }
        DateTime? heard = Stamp(f[14], out var last) ? last : null;
        row = new(utc, text, rf, offset, f[2].Length == 0 ? null : f[2], distance, snr, level, mine,
            f[7] == "cache", dt, ParsedMessage.Parse(text), heard, f[15]);
        return true;
    }

    private static bool Stamp(string text, out DateTime utc) => DateTime.TryParseExact(text,
        "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);

    private static bool Number(string s, out double value) => double.TryParse(s, NumberStyles.Float,
        CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    public (int First, int Count) Slice(TimeRange range)
    {
        int Bound(DateTime t, bool upper)
        {
            int l = 0, r = _rows.Count;
            while (l < r)
            {
                int m = l + (r - l) / 2;
                var stamp = _rows[m].Utc;
                if (stamp < t || upper && stamp == t) l = m + 1;
                else r = m;
            }
            return l;
        }
        int first = Bound(range.Start, false);
        return (first, Math.Max(0, Bound(range.End, true) - first));
    }

    public List<int> Query(TimeRange range, Func<LogEntry, bool> predicate, CancellationToken token)
    {
        var matches = new List<int>();
        var (first, count) = Slice(range);
        using var reader = new Reader();
        for (int i = first; i < first + count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (predicate(reader.Read(_rows[i]))) matches.Add(i);
        }
        return matches;
    }

    public LogEntry[] Page(TimeRange range, IReadOnlyList<int>? matches, int skip, int take,
        CancellationToken token)
    {
        var (first, count) = Slice(range);
        int end = (matches?.Count ?? count) - skip;
        var page = new LogEntry[Math.Clamp(end, 0, take)];
        using var reader = new Reader();
        for (int i = 0; i < page.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            int j = end - page.Length + i;
            page[page.Length - i - 1] = reader.Read(_rows[matches == null ? first + j : matches[j]]);
        }
        return page;
    }

    private sealed class Reader : IDisposable
    {
        private FileStream? _file;
        private readonly byte[] _line = new byte[MaxLine];

        public LogEntry Read(SavedRow item)
        {
            if (_file?.Name != item.Path)
            {
                _file?.Dispose();
                _file = Open(item.Path);
            }
            if (_file.Position != item.Offset) _file.Position = item.Offset;
            _file.ReadExactly(_line, 0, item.Size);
            int length = item.Size - (_line[item.Size - 2] == '\r' ? 2 : 1);
            if (!TryParse(Encoding.UTF8.GetString(_line, 0, length), out var row) ||
                row.Utc != item.Utc || row.SnrDb != item.Snr || (row.DistanceKm ?? -1) != item.Km)
                throw new IOException("Log changed on disk. Refresh the archive.");
            return row;
        }

        public void Dispose() => _file?.Dispose();
    }
}
