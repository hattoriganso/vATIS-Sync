using VatisSync.Core;

namespace VatisSync.Tests;

public class DatisFormatterTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);

    private static DatisEntry Entry(string text, string type = "combined", string? updated = null) =>
        new("KSFO", type, text, updated ?? Now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));

    private const string Sample =
        "SAN FRANCISCO INTERNATIONAL AIRPORT INFORMATION A. 1156Z. 28010KT 10SM CLR. ILS RWY 28R IN USE. " +
        "NOTICE TO AIR MISSIONS, NOTAMS. TWY B CLSD. ...ADVS YOU HAVE INFO A.";

    [Fact]
    public void Splits_conditions_and_notams_and_strips_header_and_tail()
    {
        var r = DatisFormatter.Format(K("KSFO"), [Entry(Sample)], Now);
        Assert.True(r.IsAvailable);
        Assert.Equal("28010KT 10SM CLR. ILS RWY 28R IN USE.", r.AirportConditions.Trim());
        Assert.Equal("TWY B CLSD.", r.Notams.Trim());
    }

    [Fact]
    public void Stale_data_is_unavailable()
    {
        var old = Entry(Sample, updated: Now.AddHours(-2).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));
        Assert.False(DatisFormatter.Format(K("KSFO"), [old], Now).IsAvailable);
    }

    [Fact]
    public void Unparseable_timestamp_is_ignored()
    {
        var e = new DatisEntry("KSFO", "combined", Sample, "garbage");
        Assert.True(DatisFormatter.Format(K("KSFO"), [e], Now).IsAvailable);
    }

    [Fact]
    public void Missing_airport_or_wrong_type_is_unavailable()
    {
        Assert.False(DatisFormatter.Format(K("KOAK"), [Entry(Sample)], Now).IsAvailable);
        Assert.False(DatisFormatter.Format(K("KSFO_A"), [Entry(Sample)], Now).IsAvailable);
    }

    [Fact]
    public void Unavailable_text_says_why_and_keeps_what_it_came_from()
    {
        var old = Entry(Sample, updated: Now.AddHours(-2).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));
        var unreadable = Entry("\u200E\u202E"); // invisible formatting characters only: dropped, nothing left
        var cases = new (IReadOnlyList<DatisEntry>? Entries, StationKey Station, DatisProblem Problem, DatisEntry? Source)[]
        {
            (null, K("KSFO"), DatisProblem.NoData, null),
            ([Entry(Sample)], K("KOAK"), DatisProblem.NoData, null),
            ([Entry("")], K("KSFO"), DatisProblem.NoData, null),
            ([unreadable], K("KSFO"), DatisProblem.NoData, unreadable),
            ([old], K("KSFO"), DatisProblem.TooOld, old), // its letter and time are still shown
        };
        foreach (var (entries, station, problem, source) in cases)
        {
            var r = DatisFormatter.Format(station, entries, Now);
            Assert.False(r.IsAvailable);
            Assert.Equal(FormattedAtis.NotAvailable, r.AirportConditions); // what vATIS gets is unchanged
            Assert.Equal(problem, r.Problem);
            Assert.Same(source, r.Source);
        }

        var fine = Entry(Sample);
        var ok = DatisFormatter.Format(K("KSFO"), [fine], Now);
        Assert.Equal((DatisProblem.None, fine), (ok.Problem, ok.Source));
    }

    [Theory]
    [InlineData("2026-11-07T11:50:00.000000", "2026-11-07T11:50:00+00:00")]
    [InlineData("2026-11-07T11:50:00Z", "2026-11-07T11:50:00+00:00")]
    [InlineData("garbage", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_feed_entry_reads_its_own_time(string? updatedAt, string? issued) =>
        Assert.Equal(issued is null ? null : DateTimeOffset.Parse(issued), new DatisEntry("KSFO", "combined", "", updatedAt).Issued);

    [Theory]
    [InlineData("KSFO", "combined")]
    [InlineData("KSFO_A", "arr")]
    [InlineData("KSFO_D", "dep")]
    public void Station_suffix_selects_type(string station, string expected) =>
        Assert.Equal(expected, K(station).DatisType);

    [Fact]
    public void Replacements_are_applied_and_percent_r_removed()
    {
        var reps = new[] { new KeyValuePair<string, string>("CLR", "CLEAR%r") };
        var r = DatisFormatter.Format(K("KSFO"), [Entry(Sample)], Now, reps);
        Assert.Contains("CLEAR", r.AirportConditions);
        Assert.DoesNotContain("%r", r.AirportConditions);
    }

    [Fact]
    public void Contractions_replace_whole_words_and_prefer_longest()
    {
        var contractions = DatisFormatter.BuildContractions(
        [
            new("RWY", "RUNWAY"),
            new("ILSRWY", "ILS RWY"),
        ]);
        Assert.Equal("@ILSRWY", contractions[0].Value); // longer text first
        var r = DatisFormatter.Format(K("KSFO"), [Entry(Sample)], Now, null,
            [new("RWY", "@RWY")]);
        Assert.Contains("@RWY 28R", r.AirportConditions);
    }

    [Fact]
    public void Duplicate_contraction_text_keeps_first_variable()
    {
        var c = DatisFormatter.BuildContractions([new("A", "SAME"), new("B", "SAME")]);
        Assert.Single(c);
        Assert.Equal("@A", c[0].Value);
    }

    [Fact]
    public void Invalid_remote_regex_does_not_throw()
    {
        var reps = new[] { new KeyValuePair<string, string>("(", "x") };
        var r = DatisFormatter.Format(K("KSFO"), [Entry(Sample)], Now, reps);
        Assert.True(r.IsAvailable);
    }

    private const string Head = "SFO ATIS INFO A 1156Z. 28010KT 10SM CLR. ";

    private static FormattedAtis Body(string body, IReadOnlyList<KeyValuePair<string, string>>? contractions = null) =>
        DatisFormatter.Format(K("KSFO"), [Entry(Head + body + " ...ADVS YOU HAVE INFO A.")], Now, null, contractions);

    [Theory]
    [InlineData("TWYS Y1, Z7 CLSD ;, TWY K CLSD.", "TWYS Y1, Z7 CLSD, TWY K CLSD.")]   // KDTW
    [InlineData("RWY 3 REIL OTS. . TWY A CLSD.", "RWY 3 REIL OTS. TWY A CLSD.")]       // KCHS
    [InlineData("TWY S6 . .. TWY A1 CLSD.", "TWY S6. TWY A1 CLSD.")]                   // KPHL
    [InlineData("RWY 34L PAPI OTS .", "RWY 34L PAPI OTS.")]                            // KVNY
    [InlineData("RWY 5L ,23R CL MARKINGS NOT STD.", "RWY 5L,23R CL MARKINGS NOT STD.")] // KRDU
    [InlineData("MID FIELD CARGO . . . BIRD ACTIVITY.", "MID FIELD CARGO... BIRD ACTIVITY.")] // KBWI
    [InlineData("TWY C ,. TWY D CLSD.", "TWY C. TWY D CLSD.")]
    [InlineData("VIS .5 MI. WIND CALM...", "VIS .5 MI. WIND CALM...")]                 // a decimal and an ellipsis stay
    [InlineData("TWY A &amp; B CLSD.", "TWY A & B CLSD.")]
    public void Punctuation_left_over_by_the_feed_is_tidied(string body, string expected) =>
        Assert.Equal(expected, Body(body).AirportConditions);

    [Fact]
    public void The_closing_line_goes_but_the_last_sentence_keeps_its_period()
    {
        Assert.Equal("TWY B CLSD.", Body("TWY B CLSD.").AirportConditions);
        var noDots = DatisFormatter.Format(K("KSFO"), [Entry(Head + "TWY B. ADVS YOU HAVE INFO A.")], Now);
        Assert.Equal("TWY B.", noDots.AirportConditions);
    }

    [Fact]
    public void A_feed_that_already_writes_NOTAMS_dots_is_split_there()
    {
        var r = Body("RWY 26 IN USE. NOTAMS... TWY R10 CLSD.");                   // KATL
        Assert.Equal("RWY 26 IN USE.", r.AirportConditions);
        Assert.Equal("TWY R10 CLSD.", r.Notams);
    }

    [Fact]
    public void Only_the_first_header_splits_and_a_later_one_stays_as_text()
    {
        var r = Body("RWY 10L IN USE. NOTICE TO AIRMEN. TFR IN EFFECT CHECK NOTAMS. TWY A CLSD.");   // KDJT
        Assert.Equal("RWY 10L IN USE.", r.AirportConditions);
        Assert.Equal("TFR IN EFFECT CHECK NOTAMS. TWY A CLSD.", r.Notams);
    }

    [Fact]
    public void A_NOTAMS_contraction_does_not_break_the_split()
    {
        var c = DatisFormatter.BuildContractions([new("NOTAMS", "NOTAMS"), new("RWY", "RWY")]);
        var r = Body("RWY 26 IN USE. NOTICE TO AIRMEN. TWY B CLSD. CHECK NOTAMS.", c);
        Assert.Equal("@RWY 26 IN USE.", r.AirportConditions);            // no stray "@" left at the end
        Assert.Equal("TWY B CLSD. CHECK @NOTAMS.", r.Notams);
    }

    [Fact]
    public void A_contraction_is_matched_literally()
    {
        var c = DatisFormatter.BuildContractions([new("DOT", "A.B")]);
        Assert.Equal("@DOT AND AXB.", Body("A.B AND AXB.", c).AirportConditions);
    }

    [Fact]
    public void A_rule_never_moves_the_notams_into_the_airport_conditions()
    {
        // KABQ on 2026-11-07: the Flight Service rule removed a sentence right after the header and, with it, the split.
        var text = Head + "DEPG RWY 8. NOTICE TO AIRMEN. HAZARDOUS WX IN THE ABQ AREA CONTACT FSS FOR DETAILS. " +
                   "UNLIT TOWER 2.7 MILES WEST OF KABQ. ...ADVS YOU HAVE INFO P.";
        var r = DatisFormatter.Format(K("KSFO"), [Entry(text)], Now, BuiltInRules.PatternsFor());
        Assert.Equal("DEPG RWY 8.", r.AirportConditions);
        Assert.Equal("UNLIT TOWER 2.7 MILES WEST OF KABQ.", r.Notams);
    }

    [Fact]
    public void A_header_with_no_notams_after_it_is_removed()
    {
        // KSDF on 2026-11-29: "SIMUL DEPARTURES IN USE. NOTICE TO AIRMEN. ...ADVS YOU HAVE INFO L."
        var r = Body("SIMUL DEPARTURES IN USE. NOTICE TO AIRMEN.");
        Assert.Equal("SIMUL DEPARTURES IN USE.", r.AirportConditions);
        Assert.Equal("", r.Notams);
    }
}
