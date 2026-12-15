using SDRSharp.FT8Decoder.Decoder;

namespace SDRSharp.FT8Decoder.Log;

internal enum MessageKind { CALL, RESP, RESP_SNR, RESP_LOC, RESP_CONTEST, RESP_END, DXPEDITION, UNKW }

internal sealed record ParsedMessage(MessageKind Kind, string? Sender, string? Recipient,
    string? Report = null, string? Location = null, string? Target = null, string? Acknowledged = null)
{
    public string Label => Kind switch
    {
        MessageKind.RESP_SNR or MessageKind.RESP_LOC or MessageKind.RESP_CONTEST => "RESP",
        MessageKind.RESP_END => "END",
        MessageKind.DXPEDITION => "FOX",
        _ => Kind.ToString()
    };

    public string Summary(string raw, bool compact = false)
    {
        if (Kind == MessageKind.UNKW) return raw;
        string arrow = compact ? "→" : " → ";
        string gap = compact ? " " : "   ·   ";
        if (Kind == MessageKind.DXPEDITION)
            return $"{Sender}{arrow}{Acknowledged} RR73{gap}{Recipient} {Report}";
        string direction = Kind switch
        {
            MessageKind.CALL when Target != null => $"{Sender}{gap}CQ {Target}",
            MessageKind.CALL => Sender!,
            _ => Sender + arrow + Recipient
        };
        string? note = Kind switch
        {
            MessageKind.CALL or MessageKind.RESP_CONTEST when Report != null => Report,
            MessageKind.CALL or MessageKind.RESP_LOC when Location != null =>
                compact ? Location : "Location " + Location,
            MessageKind.RESP when !compact && Sender!.TrimEnd('>').EndsWith("/QRP", StringComparison.Ordinal) =>
                "Low power",
            MessageKind.RESP_SNR => compact ? Report : "SNR " + Report!.TrimStart('R') +
                (Report.StartsWith('R') ? " (R)" : ""),
            MessageKind.RESP_END when Report == "RRR" && !compact => "RRR (report received)",
            MessageKind.RESP_END => compact ? Report : "End QSO",
            _ => null
        };
        return note == null ? direction : direction + gap + note;
    }

    // Standard messages put the recipient first. RRR acknowledges a report,
    // while RR73 and 73 close the exchange. A grid is never a received SNR.
    public static ParsedMessage Parse(string text)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is >= 2 and <= 4 && words[0] == "CQ")
        {
            // A directed CQ has an audience, never an individual recipient.
            // Prefer a complete call and grid over a prefix such as VK7.
            if (Call(words[1]) && !BareGrid(words[1]) && (words.Length == 2 || words.Length == 3 && IsGrid(words[2])))
                return new(MessageKind.CALL, words[1], null, Location: words.Length == 3 ? words[2] : null);
            if (words.Length >= 3 && IsTarget(words[1]) && Call(words[2]) && !BareGrid(words[2]) &&
                (words.Length == 3 || IsGrid(words[3])))
                return new(MessageKind.CALL, words[2], null, Location: words.Length == 4 ? words[3] : null,
                    Target: words[1] == "CQ" ? null : words[1]);
        }
        else if (words.Length is >= 2 and <= 4 && Call(words[0]) && Call(words[1]))
        {
            string last = words[^1];
            // FT8 permits a blank exchange, including for nonstandard calls.
            // A bare four-character locator is not a second station.
            if (words.Length == 2 && !BareGrid(words[0]) && !BareGrid(words[1]))
                return new(MessageKind.RESP, words[1], words[0]);
            if (words.Length == 3)
            {
                if (last is "73" or "RR73" or "RRR")
                    return new(MessageKind.RESP_END, words[1], words[0], last);
                if (SignedReport(last.AsSpan(last.StartsWith('R') ? 1 : 0)))
                    return new(MessageKind.RESP_SNR, words[1], words[0], last);
            }
            if ((words.Length == 3 || words.Length == 4 && words[2] == "R") && IsGrid(last))
                return new(MessageKind.RESP_LOC, words[1], words[0], Location: last);
        }
        // Type 0.1 carries a sign-off to one station and a report to another
        // in the same transmission. The bracketed Fox is the sender of both.
        else if (words is [var first, "RR73;", var next, var fox, var report] &&
                 Call(first) && Call(next) && fox.StartsWith('<') && Call(fox) && SignedReport(report))
            return new(MessageKind.DXPEDITION, fox, next, report, Acknowledged: first);
        return Contest(words) ?? new(MessageKind.UNKW, null, null);
    }

    // Match the exact Field Day, RTTY Roundup and EU VHF exchanges emitted
    // by Messages.Unpack. Keep the exchange intact, separate from a dB report.
    private static ParsedMessage? Contest(string[] words)
    {
        if (words.Length is < 4 or > 6) return null;
        int start = words[0] == "TU;" ? 1 : 0;
        string to = words[start], from = words[start + 1];
        if ((to != "CQ" && !Call(to)) || !Call(from)) return null;
        int exchange = start + 2;
        if (words[exchange] == "R") exchange++;
        if (exchange != words.Length - 2) return null;
        string a = words[^2], b = words[^1];
        bool roundup = a is ['5', >= '2' and <= '9', '9'] &&
            (Messages.IsMultiplier(b) || b.Length == 4 && b.All(char.IsAsciiDigit) && b[0] < '8');
        bool fieldDay = start == 0 && a.Length is 2 or 3 && a[^1] is >= 'A' and <= 'F' &&
            a[0] is >= '1' and <= '9' && int.TryParse(a.AsSpan(0, a.Length - 1), out int n) && n <= 32 &&
            Messages.IsSection(b);
        bool vhf = start == 0 && to.StartsWith('<') && from.StartsWith('<') &&
            a.Length == 6 && a[0] == '5' && a[1] is >= '2' and <= '9' && a.All(char.IsAsciiDigit) &&
            int.Parse(a.AsSpan(2)) <= 2047 && b.Length == 6 && IsGrid(b);
        if (!roundup && !fieldDay && !vhf) return null;
        string report = string.Join(' ', words, start + 2, words.Length - start - 2);
        return to == "CQ" ? new(MessageKind.CALL, from, null, report)
            : new(MessageKind.RESP_CONTEST, from, to, report, Location: vhf ? b : null);
    }

    private static bool SignedReport(ReadOnlySpan<char> value) =>
        value.Length == 3 && value[0] is '+' or '-' && char.IsAsciiDigit(value[1]) && char.IsAsciiDigit(value[2]);

    private static bool IsTarget(string word) =>
        word.Length is >= 1 and <= 4 && word.All(char.IsAsciiLetter) ||
        word.Length == 3 && (word.All(char.IsAsciiDigit) ||
            char.IsAsciiLetter(word[0]) && char.IsAsciiLetter(word[1]) && char.IsAsciiDigit(word[2]));

    private static bool BareGrid(string word) => word.Length == 4 && IsGrid(word);
    private static bool IsGrid(string word) => word != "RR73" && Locator.Valid(word);
    private static bool Call(string word) => word == "<...>" ||
        IsStation(word.StartsWith('<') && word.EndsWith('>') ? word[1..^1] : word);
    internal static bool IsStation(string word) => word is not ("RR73" or "RRR") &&
        word.Length is >= 3 and <= 11 && word.Any(char.IsAsciiLetter) && word.Any(char.IsAsciiDigit) &&
        !word.StartsWith('/') && !word.EndsWith('/') && !word.Contains("//") &&
        word.All(c => char.IsAsciiLetterOrDigit(c) || c == '/');
}
