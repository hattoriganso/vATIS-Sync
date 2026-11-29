using System.Globalization;
using System.Text.Json;
using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>Full https://atis.info/api/all payloads saved in Fixtures, for tests that sweep every real station.</summary>
public static class Captures
{
    /// <summary>Add a new capture here and every sweep runs on it too.</summary>
    public static TheoryData<string> Files => new() { "atis-info-all-2026-11-07.json", "atis-info-all-2026-11-29.json" };

    public static string Path(string file) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file);

    public static List<DatisEntry> Load(string file) =>
        JsonSerializer.Deserialize<List<DatisEntry>>(File.ReadAllText(Path(file)),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    /// <summary>Just after the newest entry, so staleness does not depend on when the test runs.</summary>
    public static DateTimeOffset NowFor(IEnumerable<DatisEntry> entries) =>
        entries.Max(e => DateTimeOffset.Parse(e.UpdatedAt!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal))
            .AddMinutes(1);

    /// <summary>The station a feed entry is for.</summary>
    public static StationKey Station(DatisEntry e) => StationKey.Of(e.Airport, e.Type switch
    {
        "arr" => AtisKind.Arrival,
        "dep" => AtisKind.Departure,
        _ => AtisKind.Combined,
    });
}
