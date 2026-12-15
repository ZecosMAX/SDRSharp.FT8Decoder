// OpenAI Codex generated the initial offline test suite and synthetic signal generator.
using System.Diagnostics;
using System.Globalization;
using SDRSharp.FT8Decoder.Decoder;
using SDRSharp.FT8Decoder.Log;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var decoder = new Ft8Decoder();
const string tones = "3140652000000001005476704606034426753140652244001452161264722411072530473140652";
var expectedTime = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
int checks = 0;
void Require(bool condition, string description)
{
    if (!condition) throw new Exception("Failed: " + description);
    checks++;
}

Require(Station.TryCreate(" k1abc ", "fn31pr", out var station, out _) &&
    station == new Station("K1ABC", "FN31PR"), "station normalization");
Require(!Station.TryCreate("A 1", "", out _, out _), "bad callsign");
Require(!Station.TryCreate("K1ABC", "ZZ99", out _, out _), "bad locator");
Require(Locator.DistanceKm("FN31", "FN31") == 0, "same square");
Require(Locator.DistanceKm("JJ00", "JJ01") == 111, "one degree latitude");
Require(Locator.DistanceKm("RJ90", "AJ00") == 222, "date line");
Require(Locator.DistanceKm("", "JN25") == null && Locator.Valid("FN31PR12"), "optional and extended QTH");
Require(new Message("CQ DX EA8/K1ABC").Mentions("K1ABC") &&
        new Message("<K1ABC> W1AW RR73").Mentions("K1ABC") &&
        !new Message("K1ABCD W1AW RR73").Mentions("K1ABC") &&
        !new Message("K1ABC W1AW 73").Mentions(""), "callsign boundaries");

var parser = new Messages();
byte[] Format(params (int Bits, int Value)[] fields)
{
    var data = new List<byte>();
    foreach (var (bits, value) in fields)
        for (int i = bits - 1; i >= 0; i--) data.Add((byte)((value >> i) & 1));
    if (data.Count != 77) throw new InvalidDataException("Malformed vector");
    return data.ToArray();
}
const int call = 6257896 + (((20 * 10 + 1) * 27 + 1) * 27 + 2) * 27 + 3;
var report = Format((28, 2), (1, 0), (28, call), (1, 0), (1, 1), (15, 32505), (3, 1));
Require(parser.Unpack(report)?.Text == "CQ K1ABC R-31", "extended signal report");
foreach (int code in new[] { 32373, 32403 })
{
    var close = Format((28, 2), (1, 0), (28, call), (1, 0), (1, 0), (15, code), (3, 1));
    Require(parser.Unpack(close) is { Text: "CQ K1ABC RR73", Grid: null }, "RR73 sign-off is not a QTH");
}
var day = Format((28, 2), (28, call), (1, 0), (4, 5), (3, 0), (7, 11), (3, 3), (3, 0));
Require(parser.Unpack(day)?.Text == "CQ K1ABC 6A EMA", "Field Day");
var roundup = Format((1, 0), (28, 2), (28, call), (1, 0), (3, 7), (13, 8001), (3, 3));
Require(parser.Unpack(roundup)?.Text == "CQ K1ABC 599 AL", "RTTY Roundup");
var eu = Format((12, 0), (22, 0), (1, 1), (3, 5), (11, 7), (25, 0), (3, 5));
Require(parser.Unpack(eu)?.Text == "<...> <...> R 570007 AA00AA", "VHF locator");
var text = Format((28, 0), (28, 0), (15, 42 * 11 + 12), (3, 0), (3, 0));
Require(parser.Unpack(text)?.Text == "AB", "free text");
var checksum = new byte[91];
checksum[0] = 1;
Require(!Ldpc.ValidCrc(checksum), "bad CRC");
var codeword = tones.Where((_, i) => i % 36 >= 7)
    .SelectMany(t => new[] { 2, 1, 0 }.Select(shift => (byte)(("01325647".IndexOf(t) >> shift) & 1))).ToArray();
Require(codeword.Length == 174 && Ldpc.ValidCrc(codeword), "independent tone vector");
// Mix immediate convergence, a correctable bit and the invalid all-zero
// word. Reuse the same decoder for a shorter batch with different lanes.
var batch = new Ldpc();
foreach (int count in new[] { 10, 3 })
{
    for (int i = 0; i < count; i++)
    {
        var channel = batch.Channel(i);
        if ((i + count) % 3 == 0) channel.Clear();
        else
        {
            for (int j = 0; j < codeword.Length; j++) channel[j] = codeword[j] == 0 ? 2 : -2;
            if ((i + count) % 3 == 2) channel[51] *= -0.5f;
        }
    }
    batch.Decode(count);
    for (int i = 0; i < count; i++)
    {
        var bits = new byte[174];
        bool decoded = batch.TryRead(i, bits);
        Require((i + count) % 3 == 0 ? !decoded : decoded && bits.SequenceEqual(codeword),
            $"independent LDPC attempt {i + 1} of {count}");
    }
}
foreach (bool cq in new[] { false, true })
{
    var likelihood = codeword.Select(b => b == 0 ? 2f : -2f).ToArray();
    likelihood[51] *= -2;
    var repaired = new byte[174];
    Require(Ldpc.TryOrdered(likelihood, likelihood, repaired, cq) && repaired.SequenceEqual(codeword),
        "ordered statistics repair of a high confidence error");
}

var log = new LogBook();
var sample = ParsedMessage.Parse("EX7CQ DO9MKN JO42");
Require(sample is { Kind: MessageKind.RESP_LOC, Sender: "DO9MKN", Recipient: "EX7CQ", Location: "JO42" }
    && sample.Summary("") == "DO9MKN → EX7CQ   ·   Location JO42", "sender first in locator response");
Require(ParsedMessage.Parse("CQ K1ABC") is { Kind: MessageKind.CALL, Sender: "K1ABC", Location: null }, "CQ with no locator");
Require(ParsedMessage.Parse("CQ DX K1ABC FN31") is { Kind: MessageKind.CALL, Target: "DX", Location: "FN31" }, "targeted CQ");
const string directed = "CQ DX DL8OH JO33";
var dx = ParsedMessage.Parse(directed);
Require(dx is { Kind: MessageKind.CALL, Sender: "DL8OH", Target: "DX", Recipient: null, Location: "JO33" } &&
    dx.Summary(directed) == "DL8OH   ·   CQ DX   ·   Location JO33" &&
    dx.Summary(directed, true) == "DL8OH CQ DX JO33", "CQ audience is separate from recipient in both layouts");
Require(ParsedMessage.Parse("CQ JA EA8/K1ABC") is { Target: "JA", Sender: "EA8/K1ABC", Recipient: null } &&
    ParsedMessage.Parse("CQ VK7 W1AW") is { Target: "VK7", Sender: "W1AW" } &&
    ParsedMessage.Parse("CQ 269 K1ABC FN31") is { Target: "269", Sender: "K1ABC" }, "CQ target forms");
Require(ParsedMessage.Parse("CQ CQ W1AW FN31") is { Kind: MessageKind.CALL, Target: null, Sender: "W1AW" },
    "repeated CQ is a general call");
const string qrp = "<JO7KMB> IW1QNQ/QRP";
var lowPower = ParsedMessage.Parse(qrp);
Require(lowPower is { Kind: MessageKind.RESP, Sender: "IW1QNQ/QRP", Recipient: "<JO7KMB>", Report: null, Location: null } &&
    lowPower.Summary(qrp).Contains("Low power") && lowPower.Summary(qrp, true) == "IW1QNQ/QRP→<JO7KMB>",
    "two calls with a low-power sender");
Require(ParsedMessage.Parse("<...> EA8/K1ABC") is { Label: "RESP", Sender: "EA8/K1ABC", Recipient: "<...>" } &&
    ParsedMessage.Parse("W1AW/P <K1ABC>") is { Label: "RESP", Sender: "<K1ABC>", Recipient: "W1AW/P" } &&
    ParsedMessage.Parse("K1ABC AA81SW") is { Label: "RESP", Sender: "AA81SW" }, "blank exchanges and portable calls");
foreach (string invalid in new[] { "TNX BOB 73", "W1AW THANKS", "CQ K1ABC//", "K1ABC FN31", "CQ DX JO33",
    "<K1ABC W1AW", "W1AW K1ABC -7", "CQ 9A60CBM JN", "K1ABC RR73" })
    Require(ParsedMessage.Parse(invalid) is { Kind: MessageKind.UNKW } unclassified &&
        unclassified.Summary(invalid) == invalid, $"preserve unstructured message {invalid}");
const string fox = "K1ABC RR73; W1AW <DL1ABC> +00";
var dual = ParsedMessage.Parse(fox);
Require(dual is { Label: "FOX", Sender: "<DL1ABC>", Acknowledged: "K1ABC", Recipient: "W1AW", Report: "+00" } &&
    dual.Summary(fox).Contains("K1ABC RR73") && dual.Summary(fox).Contains("W1AW +00"), "both DXpedition recipients");
Require(ParsedMessage.Parse("W1AW RR73; K1ABC <...> -12") is
    { Kind: MessageKind.DXPEDITION, Sender: "<...>", Recipient: "K1ABC", Acknowledged: "W1AW" },
    "unresolved Fox stays unresolved");
Require(ParsedMessage.Parse(parser.Unpack(day)!.Text) is { Kind: MessageKind.CALL, Report: "6A EMA" } &&
    ParsedMessage.Parse("W1AW K1ABC R 1E VT") is { Kind: MessageKind.RESP_CONTEST, Report: "R 1E VT" },
    "Field Day exchanges");
Require(ParsedMessage.Parse(parser.Unpack(roundup)!.Text) is { Kind: MessageKind.CALL, Report: "599 AL" } &&
    ParsedMessage.Parse("TU; W1AW K1ABC R 539 0814") is
        { Kind: MessageKind.RESP_CONTEST, Sender: "K1ABC", Recipient: "W1AW", Report: "R 539 0814" },
    "Roundup reports stay separate from dB");
Require(ParsedMessage.Parse(parser.Unpack(eu)!.Text) is
    { Kind: MessageKind.RESP_CONTEST, Report: "R 570007 AA00AA", Location: "AA00AA" }, "VHF locator and serial");
Require(ParsedMessage.Parse("W1AW K1ABC 7A [98]").Kind == MessageKind.UNKW &&
    ParsedMessage.Parse("W1AW K1ABC 599 THANKS").Kind == MessageKind.UNKW, "invalid contest exchanges remain raw");
foreach (string value in new[] { "R-11", "+08", "-02", "R+00" })
    Require(ParsedMessage.Parse("EX7CQ DO9MKN " + value) is { Kind: MessageKind.RESP_SNR, Label: "RESP" }, "SNR response");
foreach (string close in new[] { "RRR", "RR73", "73" })
    Require(ParsedMessage.Parse("OK2CAT TA2PYZ " + close) is
        { Kind: MessageKind.RESP_END, Label: "END", Location: null, Sender: "TA2PYZ", Recipient: "OK2CAT" } end &&
        end.Report == close && end.Summary("", true).EndsWith(close), "end response " + close);
LogEntry Receive(int minutes, string message, string? grid = null) =>
    log.CreateRows(expectedTime.AddMinutes(minutes), 7074000,
        [new Reception(new Message(message, "W1AW", grid), 1234.1, -8, -56.2)], station).Single();
var row = Receive(0, "K1ABC W1AW FN31", "FN31");
Require(row.Mine && !row.Cached && row.DistanceKm > 0, "my call and direct grid");
var reply = Receive(1, "K1ABC W1AW RR73");
Require(reply.Grid == "FN31" && reply.Cached && reply.DistanceKm == row.DistanceKm, "reuse sender grid");
Require(Receive(31, "K1ABC W1AW 73").Grid == "FN31", "retain heard grids");
var exchanges = new LogBook().CreateRows(expectedTime, 7074000,
    new[] { directed, qrp, "OK2CAT TA2PYZ RRR", fox }.Select(m => new Reception(new Message(m), 1400, -10, -60)), station);
Require(exchanges[0].ToCsv().Contains(",CALL,DL8OH,,,") && exchanges[1].ToCsv().Contains(",RESP,IW1QNQ/QRP,<JO7KMB>,,") &&
    exchanges[2].ToCsv().Contains(",RESP_END,TA2PYZ,OK2CAT,RRR,") &&
    exchanges[3].ToCsv().Contains(",DXPEDITION,<DL1ABC>,W1AW,+00,"), "structured CSV without changing the header");
foreach (var entry in exchanges)
{
    string legacy = entry.ToCsv().Replace($",{entry.Parsed.Kind},{entry.Parsed.Sender},{entry.Parsed.Recipient},{entry.Parsed.Report},",
        ",UNKW,,,,");
    Require(Archive.TryParse(legacy, out var saved) && saved.Parsed == entry.Parsed && saved.Text == entry.Text,
        "reclassify historical message " + entry.Text);
}
foreach (var (query, expected) in new (string, int)[] {
    ("target=DX from=DL8OH type:call", 1), ("to=DX", 0), ("to=JO7KMB from=IW1QNQ/QRP type:RESP", 1),
    ("\"<JO7KMB> IW1QNQ/QRP\"", 1), ("report=RRR type:end", 1), ("from=DL1ABC to=K1ABC type:fox", 1),
    ("to=W1AW report=+00", 1), ("recipient!=K1ABC", 3), ("type:UNKW", 0) })
    Require(exchanges.Count(LogQuery.Compile(query)) == expected, "exchange query " + query);
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
Require(row.ToCsv().Contains("2026-01-01T12:00:00Z,\"K1ABC W1AW FN31\",7075.234,1.234,FN31,"),
    "CSV invariant UTC, RF and local kHz");
Require(Receive(32, "+12").ToCsv().Contains("\"'+12\""), "spreadsheet-safe free text");
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var folder = Directory.CreateTempSubdirectory("Ft8Test-");
try
{
    var storage = new Storage(folder.FullName);
    string config = Path.Combine(folder.FullName, "station.json");
    Require(storage.Load(out bool needsSave).DecoderThreads == Environment.ProcessorCount && needsSave,
        "first run defaults to all available processors");
    File.WriteAllText(config, """{"Callsign":"k1abc","Qth":"fn31pr"}""");
    Require(storage.Load(out needsSave) == station && needsSave, "upgrade old station settings without losing station");
    storage.Save(station with { DecoderThreads = 1 });
    Require(storage.Load(out needsSave) == (station with { DecoderThreads = 1 }) && !needsSave,
        "single-thread setting survives restart");
    storage.Save(station with { DecoderThreads = int.MaxValue });
    Require(storage.Load(out needsSave) == station && needsSave, "cap settings from a larger machine");
    storage.Save(station with { DecoderThreads = 0 });
    Require(storage.Load(out needsSave).DecoderThreads == 1 && needsSave, "thread limit must be positive");
    File.WriteAllText(config, """{"Callsign":"K1ABC","Qth":"FN31PR","DecoderThreads":"bad"}""");
    Require(storage.Load(out needsSave) == station && needsSave, "invalid thread setting preserves station");
    storage.Save(station);
    log.Save(storage);
    var restarted = new LogBook();
    restarted.Load(storage);
    var after = restarted.CreateRows(expectedTime.AddDays(1), 3573000,
        [new Reception(new Message("K1ABC W1AW R-11"), 889, -16, -70.8, -0.22),
         new Reception(new Message("W1AW DL1ABC 73"), 920, -10, -62)], station);
    Require(after[0].Cached && after[0].Grid == "FN31" && after[0].GridHeardUtc == expectedTime &&
        after[0].DistanceKm == row.DistanceKm, "reload last heard grid on restart");
    Require(after[1].Grid == null && after[1].DistanceKm == null, "never use recipient grid");
    Require(after[0].ToCsv().Contains("cache,-0.220,0.280,RESP_SNR,W1AW,K1ABC,R-11"), "raw timing, type and station CSV");
    Require(after[0].ForStation(new Station("W1AW", "FN31")).DistanceKm == 0, "change home grid");
    var original = restarted.CreateRows(expectedTime, 3573000,
        [new Reception(new Message("K1ABC DO9MKN JO42"), 889, -11, -70.8)], new Station("", "FN31PR")).Single();
    Require(original is { DistanceKm: 5959, Cached: false, Grid: "JO42" }, "distance in README example");
    Require(original.ForStation(new Station()).DistanceKm == null, "home grid missing");
    Require(storage.Load(out needsSave) == station && !needsSave, "settings persistence");
    storage.Append([row]);
    storage.Append([reply]);
    var lines = File.ReadAllLines(Path.Combine(folder.FullName, "ft8-2026-01-01.csv"));
    Require(lines.SequenceEqual(new[] { LogEntry.Header, row.ToCsv(), reply.ToCsv() }), "CSV append with a single header");
    File.WriteAllText(Path.Combine(folder.FullName, "ft8-2026-01-02.csv"), "legacy");
    storage.Append(after);
    Require(File.ReadAllText(Path.Combine(folder.FullName, "ft8-2026-01-02.csv")) == "legacy" &&
        File.ReadAllLines(Path.Combine(folder.FullName, "ft8-2026-01-02-v2.csv")).Length == 3, "older CSV preserved");

    var token = CancellationToken.None;
    var history = Archive.Load(folder.FullName, token);
    Require(history.Rows.Count == 4 && history.SkippedFiles == 1 && history.SkippedRows == 0,
        "read daily logs and upgrade file once, skip old header");
    Require(history.Activity.Count == 3 && history.Activity.Last().Count == 2, "timeline groups simultaneous decodes");
    Require(history.Slice(new(expectedTime, expectedTime)) == (0, 1), "inclusive single slot");
    Require(history.Slice(new(expectedTime.AddMinutes(2), expectedTime.AddHours(1))).Count == 0, "gap in timeline");
    var tail = history.Bounds.Last(TimeSpan.FromMinutes(5));
    Require(tail.Start == tail.End.AddSeconds(-285) && history.Slice(tail).Count == 2, "last five minutes");
    var latest = history.Page(history.Bounds, null, 0, 1, token).Single();
    Require(latest.Text == after[1].Text && latest.DistanceKm == null, "newest row first, blank distance");
    var previous = history.Page(history.Bounds, null, 1, 1, token).Single();
    Require(previous.Text == after[0].Text && previous.Cached && previous.DtSeconds == -0.22 &&
        previous.GridHeardUtc == expectedTime, "page across cache and timing fields");
    var quoted = row with { Text = "+1,\"QUOTED\"" };
    Require(Archive.TryParse(quoted.ToCsv(), out var parsed) && parsed.Text == quoted.Text, "CSV quotes, commas and leading plus");
    var distance = Distribution.Create(history, history.Bounds, true, token);
    Require(distance.Total == 4 && distance.Count == 3 && distance.Median == row.DistanceKm &&
        distance.Bars.Sum() == distance.Count, "missing distance excluded from histogram");
    var snr = Distribution.Create(history, history.Bounds, false, token, 2);
    Require(snr.Count == 4 && snr.Min == -16 && snr.Median == -9 && snr.Max == -8 && snr.Step == 2, "SNR summary and even median");
    foreach (var chart in new[] { distance, snr })
        for (int i = 0; i < chart.Bars.Length; i++)
            Require(history.Query(history.Bounds, LogQuery.Compile(chart.QueryFor(i, chart == distance)), token).Count ==
                chart.Bars[i], "drill-down and histogram agree at boundaries");
    foreach (var (query, expected) in new (string, int)[] {
        ("",4), ("w1aw",4), ("from=w1aw",3), ("to=K1ABC type:RESP",2),
        ("type=RESP_SNR snr<=-10 km>0",1), ("type:end",2), ("km:unknown",1),
        ("dt<0 snr>=-16 dial=3573",1), ("grid:fn source:cache",2), ("mine:true",3),
        ("local>1 freq>=7075 if>-60",2), ("\"W1AW R-11\"",1), ("type!=END report:R",1) })
        Require(history.Query(history.Bounds, LogQuery.Compile(query), token).Count == expected, "query " + query);
    foreach (var bad in new[] { "snr<", "km=NaN", "typo:foo", "\"unfinished", "mine:no" })
    {
        bool rejected = false;
        try { LogQuery.Compile(bad); } catch (FormatException) { rejected = true; }
        Require(rejected, "reject malformed query " + bad);
    }
    var extra = Path.Combine(folder.FullName, "ft8-2026-01-03.csv");
    var start = expectedTime.AddDays(2);
    var samples = Enumerable.Range(0, 900).Select(i => (row with { Utc = start.AddSeconds(i * 15),
        Text = "CQ K1ABC FN31", DistanceKm = i, SnrDb = -20.0 + i % 6 }).ToCsv()).ToArray();
    File.WriteAllText(extra, LogEntry.Header + "\ninvalid\n" + string.Join('\n', samples) + "\npartial");
    using var open = new FileStream(extra, FileMode.Append, FileAccess.Write, FileShare.Read);
    var more = Archive.Load(folder.FullName, token);
    Require(more.SkippedRows == 1 && more.Rows.Count == 904, "CSV buffer boundaries, concurrent writer and partial line");
    var selected = more.Bounds.Last(TimeSpan.FromMinutes(5));
    var matches = more.Query(selected, LogQuery.Compile("type:call km>=890"), token);
    var page = more.Page(selected, matches, 3, 5, token);
    Require(more.Slice(selected).Count == 20 && matches.Count == 10 && page.Length == 5 &&
        page[0].DistanceKm == 896 && page[^1].DistanceKm == 892, "query paged in selected range only");
    Require(Distribution.Create(more, selected, true, token).Median == 889.5, "median in latest 20 slots");
}
finally
{
    foreach (var f in folder.GetFiles()) f.Delete();
    folder.Delete();
}

var silence = new Sample[Spectrum.SlotSamples];
Require(decoder.Decode(silence, station.Callsign).Count == 0, "no false decode on silence");
Require(decoder.Decode(SyntheticIf(Spectrum.SampleRate, -180), "").Count == 0, "no decode on noise");
foreach (double hz in new[] { 50.0, 3950.0 })
{
    var edge = decoder.Decode(SyntheticIf(Spectrum.SampleRate, hz: hz), "").Single();
    Require(edge.Message.Text == "CQ K1ABC FN31" && Math.Abs(edge.OffsetHz - hz) < 1,
        $"search includes the {hz} Hz boundary bin");
}
// A reproducible case from --weak that requires the ordered CQ retry.
var marginal = SyntheticIf(Spectrum.SampleRate, -22, seed: 29, start: 0.36);
var serial = decoder.Decode(marginal, "", 1);
Require(serial.Any(r => r.Message.Text == "CQ K1ABC FN31" &&
    Math.Abs(r.DtSeconds + 0.14) < 0.03), "weak CQ and timing after ordered decoding");
foreach (int threads in new[] { 2, Environment.ProcessorCount, 1 }.Distinct())
{
    Require(decoder.Decode(marginal, "", threads).SequenceEqual(serial), $"same weak signal at {threads} threads");
    Require(decoder.Decode(silence, "", threads).Count == 0, "no stale results after changing thread count");
}
foreach (double delay in new[] { -0.2, 0.2 })
{
    var signal = SyntheticIf(Spectrum.SampleRate, -14, start: 0.5 + delay);
    var weak = decoder.Decode(signal, "").Single();
    Require(Math.Abs(weak.DtSeconds - delay) < 0.03, $"signed time shift {delay} s");
    Require(Math.Abs(weak.SnrDb + 14) < 1.5, "known SNR in a 2500 Hz reference bandwidth");
}
var resets = new List<(DateTime, long)>();
var interrupted = new SlotAssembler((utc, dial, _) => resets.Add((utc, dial)));
interrupted.Push(silence.AsSpan(0, silence.Length / 2), 12800, 3573000, expectedTime.AddSeconds(7.5));
interrupted.Push(silence.AsSpan(0, silence.Length / 2), 12800, 7074000, expectedTime.AddSeconds(15));
interrupted.Push(silence, 12800, 7074000, expectedTime.AddSeconds(30));
Require(resets.SequenceEqual([(expectedTime.AddSeconds(15), 7074000L)]), "discard retuned slot");

foreach (int rate in new[] { 40000, 44100, 48000, 62500 })
{
    int completed = 0;
    var slot = new SlotAssembler((utc, dial, data) =>
    {
        completed++;
        Require(utc == expectedTime && dial == 7074000, "slot attribution");
        var copy = data.ToArray();
        var rx = decoder.Decode(data, station.Callsign).Single();
        Require(data.SequenceEqual(copy), "preserve IF samples during cancellation");
        Require(rx.Message == new Message("CQ K1ABC FN31", "K1ABC", "FN31"), $"payload at {rate} Hz");
        Require(Math.Abs(rx.OffsetHz - 1357.25) < 1, $"local frequency at {rate} Hz");
        Require(Math.Abs(rx.DtSeconds) < 0.02, "normal 0.5 second start has zero DT");
        Require(Math.Abs(rx.LevelDbfs + 20) < 1.5 && double.IsFinite(rx.SnrDb), "level and SNR");
    });
    Feed(SyntheticIf(rate), rate, slot);
    Require(completed == 1, $"complete slot at {rate} Hz");
}
Console.WriteLine($"Passed {checks} offline checks.");
if (args.Contains("--weak"))
{
    foreach (int db in new[] { -12, -16, -18, -20, -22, -24, -25 })
    {
        var readings = new List<double>();
        for (int n = 0; n < 8; n++)
        {
            var wave = SyntheticIf(Spectrum.SampleRate, db, n * 117 + 29, n * 0.031 + 0.36);
            var result = decoder.Decode(wave, "").FirstOrDefault(r => r.Message.Text == "CQ K1ABC FN31");
            if (result != null) readings.Add(result.SnrDb);
        }
        Console.WriteLine($"Known {db} dB: {readings.Count}/8, estimates {string.Join(", ", readings.Select(x=>x.ToString("F1")))}");
    }
    return;
}

var decodeTimes = new List<double>();
foreach (string path in args)
{
    var (samples, rate) = LoadWave(path);
    int slots = 0;
    var slot = new SlotAssembler((utc, dial, data) =>
    {
        slots++;
        long start = Stopwatch.GetTimestamp();
        var received = decoder.Decode(data, "RK9AX");
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        decodeTimes.Add(ms);
        Console.WriteLine($"{Path.GetFileName(path)} {received.Count} decodes in {ms:F1} ms");
        if (Path.GetFileName(path) == "191111_110615.wav")
        {
            Require(received.Count >= 15, "busy reference WAV");
            Require(received.Any(r => r.Message.Text == "CQ F4FSY JN25" && Math.Abs(r.OffsetHz - 1284) < 2), "reference CQ");
            Require(received.Any(r => r.Message.Text == "VK4BLE OH8JK R-17" && Math.Abs(r.OffsetHz - 431) < 2), "reference report");
        }
        foreach (var r in received)
            Console.WriteLine($"{r.OffsetHz,8:F1} Hz  {r.SnrDb,6:F1} dB  {r.LevelDbfs,6:F1} dBFS  {r.Message.Text}");
    });
    Feed(samples, rate, slot);
    Require(slots == 1, "completed WAV");
}
if (decodeTimes.Count > 1)
{
    decodeTimes.Sort();
    int n = decodeTimes.Count;
    double median = (decodeTimes[(n - 1) / 2] + decodeTimes[n / 2]) / 2;
    double p95 = decodeTimes[(int)Math.Ceiling(0.95 * n) - 1];
    Console.WriteLine($"{n} slots, median decode {median:F1} ms, 95th percentile {p95:F1} ms");
}

static Sample[] SyntheticIf(int rate, int? snr = null, int seed = 123, double start = 0.5, double hz = 1357.25)
{
    // Independent 79-tone test vector for CQ K1ABC FN31. Add noise and
    // deliberately flip one data tone to exercise LDPC error correction.
    var samples = new Sample[15 * rate];
    var random = new Random(seed);
    // Independent I and Q, each with variance 0.1²/12. Integrate the
    // two-sided complex power spectrum over the 2,500 Hz reference band.
    float amplitude = snr.HasValue ? (float)Math.Sqrt(0.01 / 6 * 2500 / rate * Math.Pow(10, snr.Value / 10.0)) : 0.1f;
    float Noise() => (float)(random.NextDouble() - 0.5) * 0.1f;
    double phase = 0;
    for (int i = 0; i < samples.Length; i++)
    {
        int offset = i - (int)Math.Round(rate * start);
        int k = offset * 25 / (4 * rate);
        float magnitude = 0;
        if (offset >= 0 && k < tones.Length)
        {
            int tone = (tones[k] - '0') ^ (k == 28 && snr == null ? 1 : 0);
            phase += Math.Tau * (hz + 6.25 * tone) / rate;
            magnitude = amplitude;
        }
        samples[i] = new(magnitude * (float)Math.Cos(phase) + Noise(),
                         magnitude * (float)Math.Sin(phase) + Noise());
    }
    return samples;
}

static void Feed(Sample[] samples, int rate, SlotAssembler slot)
{
    var time = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    for (int i = 0; i < samples.Length; i += 1021)
    {
        int count = Math.Min(1021, samples.Length - i);
        slot.Push(samples.AsSpan(i, count), rate, 7074000, time.AddSeconds((i + count) / (double)rate));
    }
}

static (Sample[], int) LoadWave(string path)
{
    using var input = new BinaryReader(File.OpenRead(path));
    input.BaseStream.Position = 20;
    if (input.ReadInt16() != 1 || input.ReadInt16() != 1)
        throw new InvalidDataException("Expected mono PCM.");
    int rate = input.ReadInt32();
    if (rate is < 6400 or > 192000) throw new InvalidDataException("Unsupported WAV sample rate.");
    input.BaseStream.Position = 34;
    if (input.ReadInt16() != 16 || new string(input.ReadChars(4)) != "data")
        throw new InvalidDataException("Expected a 16-bit data chunk.");
    int length = input.ReadInt32() / 2;
    var samples = new Sample[15 * rate];
    for (int i = 0; i < Math.Min(length, samples.Length); i++)
        samples[i] = new(input.ReadInt16() / 32768f, 0);
    return (samples, rate);
}
