using System.Globalization;

namespace SDRSharp.FT8Decoder.Decoder;

internal sealed record Message(string Text, string? Sender = null, string? Grid = null)
{
    public bool Mentions(string call) => call.Length > 0 && Text.Split(' ', ';')
        .Select(word => word.Trim('<', '>'))
        .Any(word => word == call || word.Split('/').Contains(call));
}

internal sealed class Messages
{
    private const string Letters = " ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Alphanumeric = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string CallChars = Alphanumeric + "/";
    private const int Tokens = 2063592;
    private const int HashCount = 1 << 22;
    // On-air section and multiplier numbers are one-based and ordered by protocol.
    private static readonly string[] Sections = ("AB AK AL AR AZ BC CO CT DE EB EMA ENY EPA EWA GA GTA IA ID IL IN " +
        "KS KY LA LAX MAR MB MDC ME MI MN MO MS MT NC ND NE NFL NH NL NLI NM NNJ NNY NT NTX NV OH OK ONE ONN " +
        "ONS OR ORG PAC PR QC RI SB SC SCV SD SDG SF SFL SJV SK SNJ STX SV TN UT VA VI VT WCF WI WMA WNY WPA " +
        "WTX WV WWA WY DX PE").Split(' ');
    private static readonly string[] Multipliers = ("AL AK AZ AR CA CO CT DE FL GA HI ID IL IN IA KS KY LA ME MD " +
        "MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC SD TN TX UT VT VA WA WV WI WY " +
        "NB NS QC ON MB SK AB BC NWT NF LB NU YT PEI DC").Split(' ');
    private readonly Dictionary<(int Width, int Value), string> _calls = new();

    internal static bool IsSection(string value) => Sections.Contains(value);
    internal static bool IsMultiplier(string value) => Multipliers.Contains(value);

    public void Learn(string call)
    {
        if (call.Length is < 3 or > 11 || !call.Any(char.IsAsciiDigit)) return;
        ulong packed = 0;
        foreach (char c in call.PadRight(11))
        {
            int index = CallChars.IndexOf(c);
            if (index < 0) return;
            packed = packed * 38 + (uint)index;
        }
        int hash = (int)(unchecked(47055833459UL * packed) >> 42);
        if (_calls.Count > 30000) _calls.Clear();
        foreach (int width in (ReadOnlySpan<int>)[22, 12, 10])
        {
            var key = (width, hash >> (22 - width));
            // An ambiguous short hash must not highlight the wrong callsign.
            _calls[key] = _calls.TryGetValue(key, out string? other) && other != call ? "..." : call;
        }
    }

    private string Hashed(int width, int value) =>
        "<" + _calls.GetValueOrDefault((width, value), "...") + ">";

    public Message? Unpack(ReadOnlySpan<byte> bits)
    {
        int type = Read(bits, 74, 3);
        if (type is 1 or 2)
        {
            string? to = Call(Read(bits, 0, 28), bits[28], type);
            string? from = Call(Read(bits, 29, 28), bits[57], type);
            if (to == null || from == null) return null;
            bool roger = bits[58] == 1;
            int value = Read(bits, 59, 15);
            string? grid = null;
            string tail;
            if (value < 32400)
            {
                string locator = Grid(value);
                // Some transmitters send the RR73 sign-off as the literal
                // four-character grid code. Never learn it as a station QTH.
                if (locator != "RR73") grid = locator;
                tail = (roger ? "R " : "") + locator;
            }
            else
            {
                int report = value - 32400;
                if (report is < 1 or > 105) return null;
                int db = report - 35;
                if (db > 50) db -= 101;
                tail = report switch
                {
                    1 => "", 2 => "RRR", 3 => "RR73", 4 => "73",
                    _ => (roger ? "R" : "") + db.ToString("+00;-00;+00", CultureInfo.InvariantCulture)
                };
            }
            Learn(to);
            Learn(from);
            return new($"{to} {from} {tail}".TrimEnd(), from.Trim('<', '>'), grid);
        }

        if (type == 4)
        {
            string plain = BaseN(bits.Slice(12, 58), CallChars, 11);
            if (plain.Length < 3 || plain.Contains(' ')) return null;
            string hash = Hashed(12, Read(bits, 0, 12));
            Learn(plain);
            if (bits[73] == 1) return new("CQ " + plain, plain);
            (string to, string from) = bits[70] == 0 ? (hash, plain) : (plain, hash);
            string end = Read(bits, 71, 2) switch { 1 => " RRR", 2 => " RR73", 3 => " 73", _ => "" };
            return new($"{to} {from}{end}", from.Trim('<', '>'));
        }

        int subtype = Read(bits, 71, 3);
        if (type == 0 && subtype == 0)
        {
            string text = BaseN(bits[..71], Alphanumeric + "+-./?", 13);
            return text.Length == 0 ? null : new(text);
        }
        if (type == 0 && subtype == 5)
            return new(BaseN(bits[..71], "0123456789ABCDEF", 18));

        if (type == 0 && subtype == 1)
        {
            string? a = Call(Read(bits, 0, 28), 0, 1);
            string? b = Call(Read(bits, 28, 28), 0, 1);
            string fox = Hashed(10, Read(bits, 56, 10));
            int report = Read(bits, 66, 5) * 2 - 30;
            return a == null || b == null ? null :
                new(FormattableString.Invariant($"{a} RR73; {b} {fox} {report:+00;-00;+00}"), fox.Trim('<', '>'));
        }
        if (type == 3 || (type == 0 && subtype is 3 or 4))
        {
            bool roundup = type == 3;
            int start = roundup ? 1 : 0;
            string? to = Call(Read(bits, start, 28), 0, 1);
            string? from = Call(Read(bits, start + 28, 28), 0, 1);
            if (to == null || from == null) return null;
            string ack = bits[start + 56] == 1 ? "R " : "";
            string exchange;
            if (roundup)
            {
                int rst = 529 + Read(bits, 58, 3) * 10;
                int serial = Read(bits, 61, 13);
                string multiplier = serial > 8000 && serial <= 8000 + Multipliers.Length
                    ? Multipliers[serial - 8001] : serial.ToString("0000", CultureInfo.InvariantCulture);
                exchange = $"{rst} {multiplier}";
                if (bits[0] == 1) to = "TU; " + to;
            }
            else
            {
                int transmitters = Read(bits, 57, 4) + (subtype == 3 ? 1 : 17);
                char category = (char)('A' + Read(bits, 61, 3));
                int code = Read(bits, 64, 7);
                string section = code > 0 && code <= Sections.Length ? Sections[code - 1] : $"[{code}]";
                exchange = $"{transmitters}{category} {section}";
            }
            Learn(from);
            return new($"{to} {from} {ack}{exchange}", from.Trim('<', '>'));
        }
        if (type == 5)
        {
            string to = Hashed(12, Read(bits, 0, 12));
            string from = Hashed(22, Read(bits, 12, 22));
            string ack = bits[34] == 1 ? "R " : "";
            int report = 52 + Read(bits, 35, 3);
            int serial = Read(bits, 38, 11);
            int loc = Read(bits, 49, 25);
            if (loc < 32400 * 24 * 24)
            {
                string grid = Grid(loc / 576) + (char)('A' + loc / 24 % 24) + (char)('A' + loc % 24);
                return new($"{to} {from} {ack}{report}{serial:0000} {grid}", from.Trim('<', '>'), grid);
            }
        }
        // Keep valid special/unknown payloads in the log without guessing a station or grid.
        return new($"[FT8 {(type == 0 ? $"0.{subtype}" : type.ToString())}] " +
                   BaseN(bits[..77], "0123456789ABCDEF", 20));
    }

    private string? Call(int value, int suffix, int type)
    {
        if (value < 3) return value switch { 0 => "DE", 1 => "QRZ", _ => "CQ" };
        if (value <= 1002) return $"CQ {value - 3:000}";
        if (value <= 532443)
        {
            int n = value - 1003;
            Span<char> region = stackalloc char[4];
            for (int i = 3; i >= 0; i--) region[i] = Letters[Take(ref n, 27)];
            return ("CQ " + new string(region).Trim()).TrimEnd();
        }
        value -= Tokens;
        if (value < 0) return null;
        if (value < HashCount) return Hashed(22, value);
        value -= HashCount;
        Span<char> chars = stackalloc char[6];
        for (int i = 5; i >= 3; i--) chars[i] = Letters[Take(ref value, 27)];
        chars[2] = (char)('0' + Take(ref value, 10));
        chars[1] = Alphanumeric[1 + Take(ref value, 36)];
        chars[0] = Alphanumeric[value];
        string call = new string(chars).Trim();
        if (call.Length < 3 || call.Contains(' ')) return null;
        if (call.StartsWith("3D0", StringComparison.Ordinal)) call = "3DA0" + call[3..];
        if (call[0] == 'Q' && char.IsAsciiLetter(call[1])) call = "3X" + call[1..];
        return suffix == 0 ? call : call + (type == 1 ? "/R" : "/P");
    }

    private static int Take(ref int n, int radix)
    {
        int remainder = n % radix;
        n /= radix;
        return remainder;
    }

    private static string Grid(int value) => string.Concat(
        (char)('A' + value / 1800), (char)('A' + value / 100 % 18),
        (char)('0' + value / 10 % 10), (char)('0' + value % 10));

    private static int Read(ReadOnlySpan<byte> bits, int start, int count)
    {
        int value = 0;
        foreach (byte bit in bits.Slice(start, count)) value = (value << 1) | bit;
        return value;
    }

    private static string BaseN(ReadOnlySpan<byte> bits, string alphabet, int length)
    {
        UInt128 value = 0;
        foreach (byte bit in bits) value = (value << 1) | bit;
        Span<char> result = stackalloc char[length];
        for (int i = length - 1; i >= 0; i--)
        {
            result[i] = alphabet[(int)(value % (uint)alphabet.Length)];
            value /= (uint)alphabet.Length;
        }
        return new string(result).Trim();
    }
}
