namespace SDRSharp.FT8Decoder.Log;

internal enum MessageKind { CALL, RESP_SNR, RESP_LOC, RESP_END, UNKW }

internal sealed record ParsedMessage(MessageKind Kind, string? Sender, string? Recipient,
    string? Report = null, string? Location = null, string? Target = null)
{
    public string Label => Kind switch
    {
        MessageKind.RESP_SNR or MessageKind.RESP_LOC => "RESP",
        MessageKind.RESP_END => "END",
        _ => Kind.ToString()
    };

    public string Summary(string raw, bool compact = false)
    {
        string arrow = compact ? "→" : " → ";
        string direction = Kind == MessageKind.CALL ? Sender + (Target == null ? "" : arrow + Target)
            : Sender + arrow + Recipient;
        string? note = Kind switch
        {
            MessageKind.CALL or MessageKind.RESP_LOC when Location != null =>
                compact ? Location : "Location " + Location,
            MessageKind.RESP_SNR => compact ? Report : "SNR " + Report!.TrimStart('R') +
                (Report.StartsWith('R') ? " (R)" : ""),
            MessageKind.RESP_END => compact ? Report : "End QSO",
            _ => null
        };
        if (Kind == MessageKind.UNKW) return raw;
        return note == null ? direction! : direction + (compact ? " " : "   ·   ") + note;
    }

    // Standard messages put the recipient first. RRR acknowledges a report,
    // while RR73 and 73 close the exchange. A grid is never a received SNR.
    public static ParsedMessage Parse(string text)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 2 && words[0] == "CQ")
        {
            int from = words.Length >= 3 && !Call(words[1]) ? 2 : 1;
            if (Call(words[from]) && words.Length <= from + 2)
            {
                string? grid = words.Length > from + 1 ? words[^1] : null;
                if (grid == null || IsGrid(grid))
                    return new(MessageKind.CALL, words[from], null, Location: grid,
                        Target: from == 2 ? words[1] : null);
            }
        }
        else if (words.Length is 3 or 4 && Call(words[0]) && Call(words[1]))
        {
            string last = words[^1];
            if (words.Length == 3)
            {
                if (last is "73" or "RR73")
                    return new(MessageKind.RESP_END, words[1], words[0], last);
                var value = last.AsSpan(last.StartsWith('R') ? 1 : 0);
                if (value.Length == 3 && value[0] is '+' or '-' &&
                    char.IsAsciiDigit(value[1]) && char.IsAsciiDigit(value[2]))
                    return new(MessageKind.RESP_SNR, words[1], words[0], last);
            }
            if ((words.Length == 3 || words[2] == "R") && IsGrid(last))
                return new(MessageKind.RESP_LOC, words[1], words[0], Location: last);
        }
        return new(MessageKind.UNKW, null, null);
    }

    private static bool IsGrid(string word) => word != "RR73" && Locator.Valid(word);
    private static bool Call(string word) => word == "<...>" || IsStation(word.Trim('<', '>'));
    internal static bool IsStation(string word) => word is not ("RR73" or "RRR") &&
        word.Length is >= 3 and <= 11 && word.Any(char.IsAsciiLetter) && word.Any(char.IsAsciiDigit) &&
        word.All(c => char.IsAsciiLetterOrDigit(c) || c == '/');
}
