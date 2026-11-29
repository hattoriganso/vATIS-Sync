using System.Globalization;
using System.Text.RegularExpressions;

namespace VatisSync.Core;

/// <summary>One entry from https://atis.info/api/all.</summary>
public sealed record DatisEntry(string Airport, string Type, string Datis, string? UpdatedAt)
{
    /// <summary>When atis.info last updated it; null when the time cannot be read (that does not make the text unusable).</summary>
    public DateTimeOffset? Issued => !string.IsNullOrWhiteSpace(UpdatedAt) && DateTimeOffset.TryParse(UpdatedAt,
        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
}

/// <summary>Why a station has no real-world text to use.</summary>
public enum DatisProblem
{
    None,

    /// <summary>The feed has nothing for it, or nothing readable.</summary>
    NoData,

    /// <summary>The feed's text is older than <see cref="DatisFormatter.MaxAgeHours"/>.</summary>
    TooOld,
}

/// <summary>Result of formatting: text for the Airport Conditions and NOTAMs fields.</summary>
/// <param name="Problem">Why there is no text, when there is none.</param>
/// <param name="Source">The feed entry the text comes from. Kept when it is too old, so its letter and time can be shown.</param>
public sealed record FormattedAtis(string AirportConditions, string Notams, DatisProblem Problem = DatisProblem.None,
    DatisEntry? Source = null)
{
    /// <summary>What vATIS is given when there is no real-world text.</summary>
    public const string NotAvailable = "D-ATIS NOT AVBL.";

    public static FormattedAtis Unavailable(DatisProblem problem, DatisEntry? source = null) => new(NotAvailable, "", problem, source);

    public bool IsAvailable => Problem == DatisProblem.None;
}

/// <summary>
/// Turns one station's real-world D-ATIS into the two vATIS fields: the body without its header and closing line is
/// split at the NOTAM header, and each part is cleaned by the rules and frequency settings, tidied, and shortened with
/// the station's contractions. Pure: no network or vATIS access, so it is unit-testable.
/// </summary>
public static class DatisFormatter
{
    public const double MaxAgeHours = 1.75;

    /// <summary>Rules are user-editable regexes, so cap how long any one may run.</summary>
    private static readonly TimeSpan RuleTimeout = TimeSpan.FromSeconds(1);

    private const RegexOptions Opts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    // Every spelling of the NOTAM header seen in the feeds: NOTICE(S) TO AIRMEN / AIR MEN / AIR MISSIONS, with or
    // without ", NOTAMS" and the period, a bare "NOTAM." or "NOTAMS.", and "NOTAMS..." as some feeds already write it.
    // It may also end the text, when the feed announces NOTAMs and lists none (KSDF, 2026-11-29).
    private static readonly Regex NotamHeader = new(
        @"(?:NOTICES? TO AIR ?(?:MEN|MISSIONS)(?:, NOTAMS)?\.?|NOTAMS?\.|NOTAMS\.\.\.)(?: |$)", Opts);

    /// <summary>The closing line, "...ADVS YOU HAVE INFO X.": the body ends before it and the dots in front of it.</summary>
    private const string Closing = "ADVS YOU HAVE";

    // Punctuation tidying, in order. An ellipsis (three or more periods) is never shortened.
    private static readonly (Regex Pattern, string Replacement)[] Tidy =
    [
        (new(@"(?:[,;]|(?<!\.)\.) ?(?=,)", Opts), ""),   // two marks in a row before a comma: the comma stays
        (new(@"[,;] ?(?=\.)", Opts), ""),                // a comma or semicolon before a period: the period stays
        (new(@" +(?=[,;]|\.(?![.\d]))", Opts), ""),      // no space before a mark (a decimal ".5" keeps it)
        (new(@"(?<!\.)\.\.(?!\.)", Opts), "."),          // a doubled period is one period
    ];

    /// <param name="replacements">Ordered (regex, replacement) pairs. "%r" in a replacement is removed.</param>
    /// <param name="contractions">(text, "@VARIABLE") pairs, longest text first.</param>
    /// <param name="frequencies">What to do with the frequencies of each position; null or empty leaves them all alone.</param>
    public static FormattedAtis Format(
        StationKey station,
        IReadOnlyList<DatisEntry>? entries,
        DateTimeOffset now,
        IReadOnlyList<KeyValuePair<string, string>>? replacements = null,
        IReadOnlyList<KeyValuePair<string, string>>? contractions = null,
        IReadOnlyDictionary<FrequencyRole, FrequencySetting>? frequencies = null)
    {
        var entry = entries is null ? null : Find(entries, station);
        if (entry is null || string.IsNullOrEmpty(entry.Datis)) return FormattedAtis.Unavailable(DatisProblem.NoData);
        if (entry.Issued is { } issued && (now - issued).TotalHours > MaxAgeHours) return FormattedAtis.Unavailable(DatisProblem.TooOld, entry);

        var text = Printable(entry.Datis);
        if (text.Length == 0) return FormattedAtis.Unavailable(DatisProblem.NoData, entry);

        // Split first and clean each part on its own, so no rule or tidy step can move text across the header.
        // Only the first header splits; a later "CHECK NOTAMS." is ordinary NOTAM text.
        text = Body(text);
        var header = NotamHeader.Match(text);
        var conditions = header.Success ? text[..header.Index] : text;
        var notams = header.Success ? text[(header.Index + header.Length)..] : "";
        return new FormattedAtis(
            Clean(conditions, replacements, contractions, frequencies),
            Clean(notams, replacements, contractions, frequencies),
            Source: entry);
    }

    private static string Clean(
        string text,
        IReadOnlyList<KeyValuePair<string, string>>? replacements,
        IReadOnlyList<KeyValuePair<string, string>>? contractions,
        IReadOnlyDictionary<FrequencyRole, FrequencySetting>? frequencies)
    {
        text = ApplyRules(text, replacements);
        // After the rules, so a frequency inside text they already removed is not seen twice.
        text = FrequencyDetector.Apply(text, frequencies);
        text = TidyPunctuation(Regex.Replace(text, @"\s+", " ").Trim().Replace("&amp;", "&"));
        return Contract(text, contractions);
    }

    /// <summary>
    /// The text contractions are matched against: each text once, mapped to the first variable that has it, longest
    /// text first so a long phrase wins over a word inside it.
    /// </summary>
    public static List<KeyValuePair<string, string>> BuildContractions(
        IEnumerable<KeyValuePair<string, string>> variableToText) =>
        variableToText
            .DistinctBy(v => v.Value)
            .Select(v => new KeyValuePair<string, string>(v.Value, "@" + v.Key))
            .OrderByDescending(c => c.Key.Length)
            .ToList();

    // The last entry for the airport and type wins, as the feed lists one per station.
    private static DatisEntry? Find(IReadOnlyList<DatisEntry> entries, StationKey station) =>
        entries.LastOrDefault(e => e.Airport == station.Icao && e.Type == station.DatisType);

    /// <summary>
    /// Drops the header (the first two sentences: station, information letter and time, then the weather) and the
    /// closing line. Text with fewer than three sentences has no body.
    /// </summary>
    private static string Body(string text)
    {
        var at = -2;
        for (var sentence = 0; sentence < 2; sentence++)
        {
            at = text.IndexOf(". ", at + 2, StringComparison.Ordinal);
            if (at < 0) return "";
        }
        var body = text[(at + 2)..];
        var end = body.IndexOf(Closing, StringComparison.Ordinal);
        if (end < 0 || (end > 0 && char.IsLetterOrDigit(body[end - 1]))) return body;

        // Step back over "  ...  " before it, but keep a single period: it ends the last sentence.
        while (end > 0 && char.IsWhiteSpace(body[end - 1])) end--;
        var dots = end;
        while (dots > 0 && body[dots - 1] == '.') dots--;
        if (end - dots >= 2)
        {
            end = dots;
            while (end > 0 && char.IsWhiteSpace(body[end - 1])) end--;
        }
        return body[..end];
    }

    // One fix can expose another ("S6 . .. TWY" needs two passes), so repeat until nothing changes.
    private static string TidyPunctuation(string text)
    {
        for (var pass = 0; pass < 5; pass++)
        {
            var before = text;
            foreach (var (pattern, replacement) in Tidy) text = pattern.Replace(text, replacement);
            if (text == before) break;
        }
        return text;
    }

    // Each rule also takes up to two marks right after its match, so a removed phrase leaves no stray comma behind.
    private static string ApplyRules(string text, IReadOnlyList<KeyValuePair<string, string>>? rules)
    {
        if (rules is null) return text;
        foreach (var (pattern, replacement) in rules)
        {
            try
            {
                text = Regex.Replace(text, pattern + "[,.;]{0,2}", ToDotNetReplacement(replacement.Replace("%r", "")),
                    RegexOptions.None, RuleTimeout);
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                // Bad or pathological rule: skip it rather than crash or hang the sync.
            }
        }
        return text;
    }

    // A contraction replaces its text only as a whole word followed by a space or a mark, and never inside a
    // variable already put in (the "@" guard). All-digit texts are left alone: they would replace numbers.
    private static string Contract(string text, IReadOnlyList<KeyValuePair<string, string>>? contractions)
    {
        if (contractions is null) return text;
        foreach (var (words, variable) in contractions)
        {
            if (words.Length == 0 || words.All(char.IsDigit)) continue;
            text = Regex.Replace(text, @"(?<!@)\b" + Regex.Escape(words) + @"\b(?=[,. ;])", variable.Replace("$", "$$"));
        }
        return text;
    }

    /// <summary>
    /// The text comes from the internet and ends up on the air, so only what can be read is let through: control
    /// characters and line breaks become spaces, and invisible formatting characters (such as the ones that reverse
    /// the direction of text) are dropped.
    /// </summary>
    internal static string Printable(string text)
    {
        if (!text.Any(NotPrintable)) return text;
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!NotPrintable(c)) sb.Append(c);
            else if (char.GetUnicodeCategory(c) != UnicodeCategory.Format) sb.Append(' ');
        }
        return sb.ToString();
    }

    private static bool NotPrintable(char c) => char.GetUnicodeCategory(c) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or
        UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned;

    /// <summary>Python-style \1 backreferences -> .NET $1; literal $ is escaped.</summary>
    private static string ToDotNetReplacement(string r) =>
        Regex.Replace(r.Replace("$", "$$"), @"\\(\d)", "$${$1}");
}
