using System.Text.RegularExpressions;
using VatisSync.Core;
using Xunit.Abstractions;

namespace VatisSync.Tests;

public class BuiltInRulesTests(ITestOutputHelper output)
{
    private const string GoldenCapture = "atis-info-all-2026-11-07.json";

    private static readonly DateTimeOffset Now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);

    private static string[] Sentences(string text) =>
        Regex.Split(text.Trim(), @"(?<=\.)\s+").Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();

    private static string[] Sentences(FormattedAtis f) => Sentences(f.AirportConditions + " " + f.Notams);

    private static ReplacementRules Only(string id) =>
        BuiltInRules.PatternsFor(BuiltInRules.All.Select(r => r.Id).Where(i => i != id));

    /// <summary>(airport/type, sentence) pairs that disappeared, and ones that appeared, when applying the rules.</summary>
    private static (List<string> Removed, List<string> Added) Diff(string capture, ReplacementRules rules)
    {
        var entries = Captures.Load(capture);
        var now = Captures.NowFor(entries);
        var removed = new List<string>(); var added = new List<string>();
        foreach (var e in entries)
        {
            var before = Sentences(DatisFormatter.Format(Captures.Station(e), entries, now));
            var after = Sentences(DatisFormatter.Format(Captures.Station(e), entries, now, rules));
            removed.AddRange(before.Except(after).Select(s => $"{e.Airport}/{e.Type}: {s}"));
            added.AddRange(after.Except(before).Select(s => $"{e.Airport}/{e.Type}: {s}"));
        }
        return (removed, added);
    }

    [Fact]
    public void Embedded_rules_load_with_unique_ids_and_valid_regexes()
    {
        Assert.Equal(["flight-service-pointers", "drone-laser-reports", "tfr-notam-pointers"],
            BuiltInRules.All.Select(r => r.Id));
        foreach (var r in BuiltInRules.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Name));
            Assert.NotEmpty(r.Patterns);
        }
        foreach (var (pattern, _) in BuiltInRules.PatternsFor())
            _ = new Regex(pattern); // throws if a pattern does not compile
    }

    [Fact]
    public void Disabled_ids_are_left_out_case_insensitively_and_unknown_ids_are_ignored()
    {
        var all = BuiltInRules.PatternsFor().Count;
        Assert.Equal(all - 1, BuiltInRules.PatternsFor(["DRONE-LASER-REPORTS"]).Count);
        Assert.Equal(all, BuiltInRules.PatternsFor(["no-such-rule"]).Count);
        Assert.Empty(BuiltInRules.PatternsFor(BuiltInRules.All.Select(r => r.Id)));
    }

    [Fact]
    public void Parse_reads_the_rules_file_and_expands_the_sentence_placeholder()
    {
        var rules = BuiltInRules.Parse("<!-- c --><rules><rule id=\"x\"><pattern>{S}FOO{S}</pattern></rule></rules>");
        Assert.Equal("x", Assert.Single(rules).Id);
        var pattern = BuiltInRules.PatternsFor(rules, []).Single().Key;
        Assert.DoesNotContain("{S}", pattern);
        Assert.Matches(pattern, "SOMETHING FOO ELSE");
    }

    [Theory]
    [InlineData("flight-service-pointers", "HAZD WX INFO FOR LAX AREA AVBL FM FSS")]
    [InlineData("drone-laser-reports", "LASER ACTIVITY REPORTED NR RWY 4")]
    [InlineData("tfr-notam-pointers", "TFR IN EFFECT WITHIN 30 NM")]
    public void A_rule_removes_its_sentence_and_keeps_the_neighbours(string id, string target)
    {
        var entry = new DatisEntry("KTST", "combined",
            $"H1. H2. KEEP ONE. {target}. KEEP TWO. ...ADVS YOU HAVE INFO A.",
            Now.ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));
        var text = DatisFormatter.Format(K("KTST"), [entry], Now, Only(id)).AirportConditions;
        Assert.Equal("KEEP ONE. KEEP TWO.", text.Trim());
    }

    [Theory]
    [InlineData("flight-service-pointers", 15)]
    [InlineData("drone-laser-reports", 6)]
    [InlineData("tfr-notam-pointers", 2)]
    public void Golden_counts_each_rule_only_removes_sentences_never_edits_them(string id, int expectedRemoved)
    {
        // Golden counts over the 2026-11-07 capture: a change here means a rule now touches different text,
        // so review the logged sentences before updating the number.
        var (removed, added) = Diff(GoldenCapture, Only(id));
        removed.ForEach(s => output.WriteLine("- " + s));
        Assert.Empty(added);
        Assert.Equal(expectedRemoved, removed.Count);
    }

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public void On_every_capture_the_rules_only_remove_sentences_never_edit_them(string capture)
    {
        var (removed, added) = Diff(capture, BuiltInRules.PatternsFor());
        removed.ForEach(s => output.WriteLine("- " + s));
        Assert.Empty(added);
    }

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public void Rules_never_leave_broken_punctuation_or_move_text_across_the_notam_split(string capture)
    {
        var entries = Captures.Load(capture);
        var now = Captures.NowFor(entries);
        foreach (var e in entries)
        {
            var before = DatisFormatter.Format(Captures.Station(e), entries, now);
            var after = DatisFormatter.Format(Captures.Station(e), entries, now, BuiltInRules.PatternsFor());
            if (!before.IsAvailable) continue;
            var label = $"{e.Airport}/{e.Type}";
            Assert.DoesNotContain("....", after.AirportConditions + after.Notams);
            // A rule only takes sentences out; each field keeps its own, so nothing crosses the split either way.
            Assert.True(Sentences(after.AirportConditions).All(Sentences(before.AirportConditions).Contains),
                $"{label}: Airport Conditions gained text: {after.AirportConditions}");
            Assert.True(Sentences(after.Notams).All(Sentences(before.Notams).Contains),
                $"{label}: NOTAMs gained text: {after.Notams}");
        }
    }
}
