using System.Text.Json;

namespace SDRSharp.FT8Decoder.Log;

internal sealed record Station(string Callsign = "", string Qth = "")
{
    public int DecoderThreads { get; init; } = Environment.ProcessorCount;

    public static bool TryCreate(string? call, string? qth, out Station station, out string error)
    {
        call = (call ?? "").Trim().ToUpperInvariant();
        qth = (qth ?? "").Trim().ToUpperInvariant();
        station = new(call, qth);
        error = "";
        if (call.Length > 0 && (call.Length is < 3 or > 11 || !call.Any(char.IsAsciiLetter) ||
            !call.Any(char.IsAsciiDigit) || call.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '/') ||
            call.Split('/').Any(string.IsNullOrEmpty)))
            error = "Enter a callsign such as K1ABC, or leave it blank.";
        else if (qth.Length != 0 && !Locator.Valid(qth))
            error = "Use a 4, 6 or 8 character Maidenhead grid, e.g. FN31pr.";
        return error.Length == 0;
    }
}

internal static class Locator
{
    internal static bool Valid(string qth) =>
        qth.Length is 4 or 6 or 8 &&
        qth[0] is >= 'A' and <= 'R' && qth[1] is >= 'A' and <= 'R' &&
        char.IsAsciiDigit(qth[2]) && char.IsAsciiDigit(qth[3]) &&
        (qth.Length < 6 || (qth[4] is >= 'A' and <= 'X' && qth[5] is >= 'A' and <= 'X')) &&
        (qth.Length < 8 || (char.IsAsciiDigit(qth[6]) && char.IsAsciiDigit(qth[7])));

    private static (double Lat, double Lon) Center(string grid)
    {
        double x = (grid[0] - 'A') * 10 + (grid[2] - '0');
        double y = (grid[1] - 'A') * 10 + (grid[3] - '0');
        double cell = 1;
        if (grid.Length >= 6)
        {
            cell /= 24;
            x += (grid[4] - 'A') * cell;
            y += (grid[5] - 'A') * cell;
        }
        if (grid.Length == 8)
        {
            cell /= 10;
            x += (grid[6] - '0') * cell;
            y += (grid[7] - '0') * cell;
        }
        const double rad = Math.PI / 180;
        return ((y + cell / 2 - 90) * rad, (2 * x + cell - 180) * rad);
    }

    public static int? DistanceKm(string home, string? remote)
    {
        if (!Valid(home) || remote == null || !Valid(remote)) return null;
        var a = Center(home);
        var b = Center(remote);
        double h = Math.Pow(Math.Sin((a.Lat - b.Lat) / 2), 2) +
                   Math.Cos(a.Lat) * Math.Cos(b.Lat) * Math.Pow(Math.Sin((a.Lon - b.Lon) / 2), 2);
        return (int)Math.Round(2 * 6371.0088 * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1))));
    }
}

internal sealed class Storage(string folder)
{
    public string Folder => folder;
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SDRSharp", "FT8Decoder");
    private readonly string _settings = Path.Combine(folder, "station.json");
    private readonly string _locations = Path.Combine(folder, "heard-grids.json");

    public Dictionary<string, HeardGrid> LoadLocations() => !File.Exists(_locations) ? new() :
        JsonSerializer.Deserialize<Dictionary<string, HeardGrid>>(File.ReadAllText(_locations))
        ?? throw new InvalidDataException("Invalid grid cache.");

    public void SaveLocations(Dictionary<string, HeardGrid> locations) => WriteJson(_locations, locations);

    // Older station.json files only contain Callsign and Qth.
    private sealed record SavedStation(string? Callsign, string? Qth, JsonElement DecoderThreads);

    public Station Load(out bool needsSave)
    {
        needsSave = true;
        if (!File.Exists(_settings)) return new();
        var value = JsonSerializer.Deserialize<SavedStation>(File.ReadAllText(_settings));
        if (value == null || !Station.TryCreate(value.Callsign, value.Qth, out var station, out _))
            throw new InvalidDataException("Invalid station settings.");
        if (value.DecoderThreads.ValueKind != JsonValueKind.Number ||
            !value.DecoderThreads.TryGetInt32(out int threads)) return station;
        int limit = Math.Clamp(threads, 1, Environment.ProcessorCount);
        needsSave = threads != limit;
        return station with { DecoderThreads = limit };
    }

    public void Save(Station station) => WriteJson(_settings, station);

    private void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(folder);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public void Append(IReadOnlyList<LogEntry> rows)
    {
        if (rows.Count == 0) return;
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "ft8-" + rows[0].Utc.ToString("yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture) + ".csv");
        // Keep earlier versions' CSV files readable on the day of an upgrade.
        if (File.Exists(file) && new FileInfo(file).Length != 0 &&
            File.ReadLines(file).FirstOrDefault() != LogEntry.Header)
            file = Path.ChangeExtension(file, null) + "-v2.csv";
        using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream);
        if (stream.Length == 0) writer.WriteLine(LogEntry.Header);
        foreach (var row in rows) writer.WriteLine(row.ToCsv());
    }
}
