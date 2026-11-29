namespace VatisSync.Core;

/// <summary>Picks the airports out of the stations vATIS reports for the profile the user has open.</summary>
public static class ProfileAirports
{
    /// <summary>
    /// The distinct airports (ICAO, upper-case, alphabetical) that have at least one station with a D-ATIS preset.
    /// KMIA_A and KMIA_D are one airport.
    /// </summary>
    public static List<string> From(IEnumerable<VatisStation> stations) =>
        stations.Where(s => s.HasDatisPreset).Select(s => s.Key?.Icao).OfType<string>()
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The stations that are in the profile but are skipped because they have no preset named exactly "D-ATIS" (for example a
    /// brand-new empty station), alphabetical.
    /// </summary>
    public static List<StationKey> WithoutDatisPreset(IEnumerable<VatisStation> stations) =>
        stations.Where(s => !s.HasDatisPreset).Select(s => s.Key).OfType<StationKey>().Distinct().Order().ToList();

    /// <summary>The D-ATIS stations of the profile: the ones the app syncs. A station whose name is not an airport code is never one.</summary>
    public static List<(VatisStation Station, StationKey Key)> Datis(IEnumerable<VatisStation> stations) =>
        stations.Where(s => s.HasDatisPreset && s.Key is not null).Select(s => (s, s.Key!.Value)).ToList();
}
