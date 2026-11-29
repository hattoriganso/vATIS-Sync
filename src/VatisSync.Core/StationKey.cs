namespace VatisSync.Core;

/// <summary>
/// An airport code: four ASCII letters or digits ("KSFO"), kept upper-case. Being ASCII and exactly four characters also
/// makes it safe as a file name.
/// </summary>
public static class Icao
{
    /// <summary>Whether <paramref name="value"/> is an airport code as it stands, in either case.</summary>
    public static bool IsValid(string? value) => value is { Length: 4 } && value.All(char.IsAsciiLetterOrDigit);

    /// <summary>Trimmed and upper-cased, or null when it is not an airport code.</summary>
    public static string? Normalize(string? value)
    {
        var v = value?.Trim().ToUpperInvariant();
        return IsValid(v) ? v : null;
    }
}

/// <summary>Which of an airport's ATIS a station is. Most airports have one; some split arrival and departure.</summary>
public enum AtisKind
{
    Combined,
    Arrival,
    Departure,
}

/// <summary>
/// One ATIS station: an airport and which of its ATIS. Written "KSFO", "KMIA_A" (arrival) or "KMIA_D" (departure), the
/// way vATIS shows it. Built once from what vATIS reports (<see cref="From"/>), so nothing else takes the text apart.
/// </summary>
public readonly record struct StationKey : IComparable<StationKey>
{
    private StationKey(string icao, AtisKind kind)
    {
        Icao = icao;
        Kind = kind;
    }

    public string Icao { get; }
    public AtisKind Kind { get; }

    /// <summary>The station vATIS reports, from its name and ATIS type; null when the name is not an airport code.</summary>
    public static StationKey? From(string name, string? atisType) => Core.Icao.Normalize(name) is { } icao
        ? new StationKey(icao, atisType switch { "Arrival" => AtisKind.Arrival, "Departure" => AtisKind.Departure, _ => AtisKind.Combined })
        : null;

    public static StationKey Of(string icao, AtisKind kind = AtisKind.Combined) =>
        new(Core.Icao.Normalize(icao) ?? throw new ArgumentException($"\"{icao}\" is not an airport code.", nameof(icao)), kind);

    /// <summary>Reads the written form ("KMIA_A"). Throws when it is not one.</summary>
    public static StationKey Parse(string text)
    {
        var (icao, kind) = text.Length == 6 && text[4] == '_'
            ? (text[..4], char.ToUpperInvariant(text[5]) switch
            {
                'A' => AtisKind.Arrival,
                'D' => AtisKind.Departure,
                _ => throw new FormatException($"\"{text}\" is not a station."),
            })
            : (text, AtisKind.Combined);
        return Core.Icao.Normalize(icao) is { } valid ? new StationKey(valid, kind) : throw new FormatException($"\"{text}\" is not a station.");
    }

    /// <summary>The ATIS type in vATIS's messages: "Arrival", "Departure", or none for a combined ATIS.</summary>
    public string? VatisAtisType => Kind switch
    {
        AtisKind.Arrival => "Arrival",
        AtisKind.Departure => "Departure",
        _ => null,
    };

    /// <summary>The ATIS type in the atis.info feed: "arr", "dep" or "combined".</summary>
    public string DatisType => Kind switch
    {
        AtisKind.Arrival => "arr",
        AtisKind.Departure => "dep",
        _ => "combined",
    };

    public override string ToString() => Kind switch
    {
        AtisKind.Arrival => Icao + "_A",
        AtisKind.Departure => Icao + "_D",
        _ => Icao,
    };

    public int CompareTo(StationKey other) => string.CompareOrdinal(ToString(), other.ToString());
}
