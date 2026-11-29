namespace VatisSync.Core;

/// <summary>
/// What a station's ATIS would be: the one place an airport's rules are put together, for the sync and the Summary alike,
/// so the Summary always shows what the sync writes. The built-in rules run first, then the airport's own, then text the
/// controller deleted by hand.
/// </summary>
public static class DatisText
{
    /// <param name="rules">The airport's rules and frequency settings, defaults already resolved.</param>
    /// <param name="airportReplacements">The airport's own rules from replacements.json, if it has any.</param>
    /// <param name="deletions">Text the controller deleted by hand in vATIS. The sync only: it lives in vATIS.</param>
    /// <param name="contractions">The station's vATIS contractions. The sync only, for the same reason.</param>
    public static FormattedAtis Compose(
        StationKey station,
        IReadOnlyList<DatisEntry>? entries,
        DateTimeOffset now,
        AirportRules rules,
        ReplacementRules? airportReplacements,
        IEnumerable<string>? deletions = null,
        IReadOnlyList<KeyValuePair<string, string>>? contractions = null)
    {
        var patterns = new List<KeyValuePair<string, string>>(BuiltInRules.PatternsFor(rules.DisabledRules));
        if (airportReplacements is not null) patterns.AddRange(airportReplacements);
        if (deletions is not null) patterns.AddRange(DeletionTracker.AsRemovalRules(deletions));
        return DatisFormatter.Format(station, entries, now, patterns, contractions, rules.Frequencies);
    }
}
