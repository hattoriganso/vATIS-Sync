using System.Text.RegularExpressions;

namespace VatisSync.Core;

public enum DiffKind
{
    /// <summary>In both the real-world text and the text for vATIS.</summary>
    Same,

    /// <summary>In the real-world text but taken out (or replaced) for vATIS.</summary>
    Removed,

    /// <summary>Not in the real-world text: put in by a replacement, such as a frequency you chose.</summary>
    Added,
}

/// <summary>A run of words that all have the same <see cref="DiffKind"/>.</summary>
public sealed record DiffSegment(string Text, DiffKind Kind);

/// <summary>What one station's D-ATIS looks like for vATIS, and how it differs from the real-world text.</summary>
/// <param name="Available">Real-world D-ATIS exists for it and is recent enough to use.</param>
/// <param name="Problem">When not available, why (ready to show the user).</param>
/// <param name="Letter">The ATIS letter in the real-world text, if it could be read.</param>
/// <param name="Issued">When atis.info last updated this D-ATIS.</param>
public sealed record StationPreview(
    StationKey Station,
    bool Available,
    string? Problem,
    string? Letter,
    DateTimeOffset? Issued,
    string Conditions,
    string Notams,
    IReadOnlyList<DiffSegment> ConditionsDiff,
    IReadOnlyList<DiffSegment> NotamsDiff);

/// <param name="FetchProblem">Why the real-world data could not be downloaded this time (older data may still be shown).</param>
/// <param name="FromCache">The data is the last good copy, not a fresh download.</param>
/// <param name="FetchedAt">When the data was downloaded.</param>
public sealed record PreviewResult(
    IReadOnlyList<StationPreview> Stations, string? FetchProblem, bool FromCache, DateTimeOffset FetchedAt);

/// <summary>
/// Builds what an airport's ATIS would be, without talking to vATIS: the real-world D-ATIS (the app's shared copy, at most
/// a minute old) with the airport's rules and frequency settings applied, plus a comparison with the raw text. Read-only: it
/// writes nothing anywhere. vATIS contractions and text the user deleted by hand are not applied (they live in vATIS).
/// </summary>
public sealed class DatisPreviewBuilder(DatisCache datis, IReplacementSource replacements, TimeProvider? time = null)
{
    private static readonly Regex Letter = new(@"\bINFO\s+([A-Z])\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <param name="stations">The airport's stations.</param>
    /// <param name="rules">The airport's rules and frequency settings, defaults already resolved.</param>
    /// <param name="forceRefresh">Download again even if a recent copy is held.</param>
    public async Task<PreviewResult> BuildAsync(
        IReadOnlyList<StationKey> stations, AirportRules rules, bool forceRefresh = false, CancellationToken ct = default)
    {
        var (fetch, fetchedAt) = await datis.GetAsync(forceRefresh, ct).ConfigureAwait(false);
        var now = _time.GetUtcNow();

        var local = await replacements.GetAsync(stations.Select(s => s.Icao).Distinct(), ct).ConfigureAwait(false);
        var previews = stations.Distinct().Order()
            .Select(key => BuildStation(key, DatisText.Compose(key, fetch.Entries, now, rules, local.GetValueOrDefault(key.Icao)),
                fetch.Entries, now))
            .ToList();
        return new PreviewResult(previews, fetch.Error, fetch.FromCache, fetchedAt);
    }

    private static StationPreview BuildStation(StationKey key, FormattedAtis final, IReadOnlyList<DatisEntry> entries, DateTimeOffset now)
    {
        var source = final.Source;
        var letter = source is not null && Letter.Match(source.Datis) is { Success: true } m ? m.Groups[1].Value : null;
        if (!final.IsAvailable)
        {
            var problem = Messages.Get(final.Problem == DatisProblem.TooOld ? Msg.SummaryTooOld : Msg.SummaryNoData, new { station = key });
            return new StationPreview(key, false, problem, letter, source?.Issued, "", "", [], []);
        }

        var raw = DatisFormatter.Format(key, entries, now); // the same text with no rules and no frequency changes
        return new StationPreview(key, true, null, letter, source?.Issued, final.AirportConditions, final.Notams,
            WordDiff.Unified(raw.AirportConditions, final.AirportConditions),
            WordDiff.Unified(raw.Notams, final.Notams));
    }
}

/// <summary>Wording for the Summary tab that depends on the data (ages and sources).</summary>
public static class PreviewText
{
    /// <summary>"just now", "12 minutes ago", "3 hours ago".</summary>
    public static string Age(DateTimeOffset issued, DateTimeOffset now)
    {
        var age = now - issued;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        if (age < TimeSpan.FromMinutes(1)) return Messages.Get(Msg.SummaryAgeNow);
        if (age < TimeSpan.FromHours(2)) return Messages.Get(Msg.SummaryAgeMinutes, new { count = (int)Math.Round(age.TotalMinutes) });
        return Messages.Get(Msg.SummaryAgeHours, new { count = (int)age.TotalHours });
    }

    /// <summary>"Information P, issued 12 minutes ago.", or null when it is not known when the D-ATIS was issued.</summary>
    public static string? Source(StationPreview station, DateTimeOffset now)
    {
        if (station.Issued is not { } issued) return null;
        var age = Age(issued, now);
        return station.Letter is { } letter
            ? Messages.Get(Msg.SummarySource, new { letter, age })
            : Messages.Get(Msg.SummarySourceNoLetter, new { age });
    }
}
