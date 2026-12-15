// OpenAI Codex generated the initial distribution calculations and log query parser.
using System.Globalization;
using System.Text;

namespace SDRSharp.FT8Decoder.Log;

internal sealed record Distribution(int Total, int Count, double Min, double Median, double Max,
    int Left, int Step, int[] Bars)
{
    public static Distribution Create(Archive archive, TimeRange range, bool distance, CancellationToken token,
        int binSize = 0)
    {
        var (first, total) = archive.Slice(range);
        var counts = new Dictionary<double, int>();
        int n = 0;
        for (int i = first; i < first + total; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var point = archive.Rows[i];
            if (distance && point.Km < 0) continue;
            double key = distance ? point.Km : point.Snr;
            counts[key] = counts.GetValueOrDefault(key) + 1;
            n++;
        }
        if (n == 0) return new(total, 0, 0, 0, 0, 0, 1, []);
        var keys = counts.Keys.Order().ToArray();
        double min = keys[0], max = keys[^1];
        // Choose round widths and align boundaries to zero. A value exactly
        // on a boundary always belongs to the bar on the right.
        double span = (max - min) / 22;
        int step = 1;
        while (step * 5 < span) step *= 10;
        if (step < span) step *= step * 2 >= span ? 2 : 5;
        if (binSize > 0) step = binSize;
        int left = (int)Math.Floor(min / step) * step;
        var bars = new int[(int)Math.Floor(max / step) - left / step + 1];
        int cumulative = 0;
        double median = 0;
        foreach (double value in keys)
        {
            int amount = counts[value];
            bars[(int)Math.Floor(value / step) - left / step] += amount;
            if (cumulative <= (n - 1) / 2 && cumulative + amount > (n - 1) / 2) median += value / 2;
            if (cumulative <= n / 2 && cumulative + amount > n / 2) median += value / 2;
            cumulative += amount;
        }
        return new(total, n, min, median, max, left, step, bars);
    }

    public string QueryFor(int i, bool distance)
    {
        string field = distance ? "km" : "snr";
        int low = Left + i * Step;
        return FormattableString.Invariant($"{field}>={low} {field}<{low + Step}");
    }
}

internal static class LogQuery
{
    // A small AND-only filter grammar. No command execution, SQL, file paths
    // or regular expressions. Quoted phrases are kept as a single term.
    public static Func<LogEntry, bool> Compile(string input)
    {
        var filters = new List<Func<LogEntry, bool>>();
        var term = new StringBuilder();
        bool quoted = false;
        foreach (char c in input + " ")
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted || !char.IsWhiteSpace(c)) term.Append(c);
            else if (term.Length > 0)
            {
                filters.Add(Parse(term.ToString()));
                term.Clear();
            }
        }
        if (quoted) throw new FormatException("Close the quoted phrase with a double quote.");
        return row =>
        {
            foreach (var filter in filters)
                if (!filter(row)) return false;
            return true;
        };
    }

    private static Func<LogEntry, bool> Parse(string term)
    {
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        int pos = term.IndexOfAny([':', '=', '!', '<', '>']);
        // A quoted message may contain a bracketed callsign at any word boundary.
        if (pos == -1 || term[pos] == '<' && (pos == 0 || term[pos - 1] == ' ') && term.IndexOf('>', pos) > pos)
            return r => r.Text.Contains(term, ignoreCase);
        string field = term[..pos].ToLowerInvariant();
        string op = term.Substring(pos, pos + 1 < term.Length && term[pos + 1] == '=' ? 2 : 1);
        string value = term[(pos + op.Length)..];
        if (pos == 0 || value.Length == 0 || op is "!" or ":=" or "==")
            throw new FormatException($"Check “{term}”. Use a field and value together, e.g. snr<=-15.");
        Func<LogEntry, double?>? metric = field switch
        {
            "distance" or "km" => r => r.DistanceKm,
            "snr" => r => r.SnrDb,
            "if" => r => r.LevelDbfs,
            "dt" => r => r.DtSeconds,
            "freq" or "rf" => r => r.FrequencyKhz,
            "local" => r => r.LocalKhz,
            "dial" => r => Math.Round(r.FrequencyKhz - r.LocalKhz, 3),
            _ => null
        };
        if (metric != null)
        {
            if (value.Equals("unknown", ignoreCase) && field is "km" or "distance" && op is "=" or ":" or "!=")
                return r => (r.DistanceKm == null) != (op == "!=");
            if (!double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var number) || !double.IsFinite(number))
                throw new FormatException($"Enter a number for {field}.");
            return r => metric(r) is double x && op switch
            {
                ">" => x > number, "<" => x < number, ">=" => x >= number, "<=" => x <= number,
                "!=" => x != number, _ => x == number
            };
        }
        if (op is not (":" or "=" or "!=")) throw new FormatException($"Use :, = or != with {field}.");
        if (field == "mine")
        {
            if (!bool.TryParse(value, out bool mine)) throw new FormatException("Use mine:true or mine:false.");
            return r => (r.Mine == mine) != (op == "!=");
        }
        bool Matches(string? x) => op == ":" && field != "type" ?
            x?.Contains(value, ignoreCase) == true : string.Equals(x, value, ignoreCase);
        if (field is "to" or "recipient")
            return r => (Matches(r.Parsed.Recipient?.Trim('<', '>')) ||
                         Matches(r.Parsed.Acknowledged?.Trim('<', '>'))) != (op == "!=");
        Func<LogEntry, string?> text = field switch
        {
            "message" or "msg" => r => r.Text,
            "from" or "sender" => r => r.Parsed.Sender?.Trim('<', '>'),
            "target" => r => r.Parsed.Target,
            "grid" or "qth" => r => r.Grid,
            "source" => r => r.Grid == null ? "unknown" : r.Cached ? "cache" : "message",
            "type" => r => r.Parsed.Kind.ToString(),
            "report" => r => r.Parsed.Report,
            _ => throw new FormatException($"Unknown field “{field}”. Try from, to, grid, type, km or snr.")
        };
        return r => (Matches(text(r)) || field == "type" && Matches(r.Parsed.Label)) != (op == "!=");
    }
}
