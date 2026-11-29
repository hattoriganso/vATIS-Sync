using System.Text.RegularExpressions;
using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>
/// Runs the formatter over every entry of each full atis.info/api/all capture (see <see cref="Captures"/>) and asserts
/// invariants rather than exact text. A failure names the offending airport, which is how formatting gaps like KPHX's
/// "NOTICES TO AIRMEN." get found.
/// </summary>
public class AllAirportsSweepTests
{
    private static string Label(DatisEntry e) => $"{e.Airport}/{e.Type}";

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public void Fixture_is_the_full_payload(string capture)
    {
        var entries = Captures.Load(capture);
        Assert.True(entries.Count >= 80, $"only {entries.Count} entries");
    }

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public void Every_entry_formats_without_throwing_and_keeps_its_invariants(string capture)
    {
        var entries = Captures.Load(capture);
        var now = Captures.NowFor(entries);
        var problems = new List<string>();
        var formatted = 0;

        foreach (var e in entries)
        {
            FormattedAtis r;
            try { r = DatisFormatter.Format(Captures.Station(e), entries, now); }
            catch (Exception ex) { problems.Add($"{Label(e)}: threw {ex.GetType().Name}: {ex.Message}"); continue; }

            if (!r.IsAvailable) continue; // empty/stale source data is legitimately unavailable
            formatted++;

            foreach (var (name, field) in new[] { ("conditions", r.AirportConditions), ("notams", r.Notams) })
            {
                void Check(bool ok, string why) { if (!ok) problems.Add($"{Label(e)} [{name}]: {why}"); }

                Check(!field.Contains("ADVS YOU HAVE"), "tail 'ADVS YOU HAVE' left in");
                Check(!field.Contains("  "), "double space");
                Check(field == field.Trim(), "space at the start or end");
                Check(!Regex.IsMatch(field, " [,;]"), "space before a comma or semicolon");
                Check(!Regex.IsMatch(field, @"(?<!\.)\.\.(?!\.)"), "doubled period");
                Check(!field.Contains(", ,"), "', ,'");
                Check(!field.Contains("&amp;"), "&amp; left in");
                // Only the first NOTAM header splits, so conditions never hold one. A later one ("CHECK NOTAMS.")
                // is ordinary NOTAM text and stays as written.
                if (name == "conditions")
                {
                    Check(!field.Contains("NOTICE TO AIR") && !field.Contains("NOTICES TO AIR"),
                        "NOTICE(S) TO AIR… header left in conditions");
                    Check(!field.Contains("NOTAMS... "), "NOTAMS header left in conditions");
                }
            }
        }

        Assert.True(formatted > 0, "nothing was formatted");
        Assert.True(problems.Count == 0,
            $"{problems.Count} problem(s) across {formatted} formatted entries:\n" + string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public void Entries_with_a_notice_phrase_get_a_notams_section(string capture)
    {
        // If the raw text announces notices to airmen and lists some, the NOTAMs field should be populated.
        // KSDF (2026-11-29) announces them and goes straight to the closing line: no NOTAMs is right there.
        var entries = Captures.Load(capture);
        var now = Captures.NowFor(entries);
        var problems = entries
            .Where(e => Regex.IsMatch(e.Datis, @"NOTICES? TO AIR ?MEN\.? +(?!\.*ADVS YOU HAVE)\S"))
            .Where(e => DatisFormatter.Format(Captures.Station(e), entries, now) is { IsAvailable: true, Notams: "" })
            .Select(Label)
            .ToList();
        Assert.True(problems.Count == 0, "NOTICE…AIRMEN present but no NOTAMs split for: " + string.Join(", ", problems));
    }
}
