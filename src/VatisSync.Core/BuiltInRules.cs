using System.Reflection;
using System.Xml.Linq;

namespace VatisSync.Core;

/// <summary>A built-in cleanup rule that applies to every airport and can be switched off by the user.</summary>
public sealed record BuiltInRule(string Id, IReadOnlyList<string> Patterns)
{
    /// <summary>As Settings shows it; the text is in Messages.resx as rule.&lt;id&gt;.name.</summary>
    public string Name => Messages.Get(NameKey(Id));

    /// <summary>As Settings shows it; the text is in Messages.resx as rule.&lt;id&gt;.description.</summary>
    public string Description => Messages.Get(DescriptionKey(Id));

    public static MessageKey NameKey(string id) => new($"rule.{id}.name");
    public static MessageKey DescriptionKey(string id) => new($"rule.{id}.description");
}

/// <summary>
/// Our own cleanup rules, shipped inside the app (Rules/builtin-rules.xml). The user toggles them by id;
/// <see cref="PatternsFor"/> returns the regexes of the enabled ones, as removal rules for the formatter.
/// </summary>
public static class BuiltInRules
{
    /// <summary>Placeholder for "a sentence fragment" inside rule patterns.</summary>
    public const string SentencePlaceholder = "{S}";
    private const string SentenceRegex = @"(?:[^.]|(?<=\d)\.(?=\d))*";

    // A pattern that opens with {S} can only start where a sentence does: at the start, after a period, or after a
    // period and one more mark, which is where the rule's previous match ends (it takes up to two marks with it). The
    // first place such a match could start was always one of these, so the matches are the same; without the anchor
    // every character of a long run with no period is tried, reading to its end each time.
    private const string SentenceStart = @"(?:(?<![^.])|(?<=\.[,;]))";

    public static IReadOnlyList<BuiltInRule> All { get; } = LoadEmbedded();

    /// <param name="disabledIds">Rule ids the user switched off (case-insensitive; unknown ids are ignored).</param>
    public static ReplacementRules PatternsFor(IEnumerable<string>? disabledIds = null) =>
        PatternsFor(All, disabledIds);

    public static ReplacementRules PatternsFor(IEnumerable<BuiltInRule> rules, IEnumerable<string>? disabledIds)
    {
        var disabled = new HashSet<string>(disabledIds ?? [], StringComparer.OrdinalIgnoreCase);
        return rules.Where(r => !disabled.Contains(r.Id))
            .SelectMany(r => r.Patterns)
            .Select(p => (p.StartsWith(SentencePlaceholder, StringComparison.Ordinal) ? SentenceStart : "") + p)
            .Select(p => new KeyValuePair<string, string>(p.Replace(SentencePlaceholder, SentenceRegex), ""))
            .ToList();
    }

    /// <summary>Reads the rules file: <c>&lt;rules&gt;&lt;rule id="..."&gt;&lt;pattern&gt;...&lt;/pattern&gt;&lt;/rule&gt;&lt;/rules&gt;</c>.</summary>
    public static IReadOnlyList<BuiltInRule> Parse(string xml) =>
        XDocument.Parse(xml).Root!.Elements("rule")
            .Select(r => new BuiltInRule((string)r.Attribute("id")!, r.Elements("pattern").Select(p => p.Value).ToList()))
            .ToList();

    private static IReadOnlyList<BuiltInRule> LoadEmbedded()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith("builtin-rules.xml", StringComparison.Ordinal));
        using var reader = new StreamReader(asm.GetManifestResourceStream(name)!);
        return Parse(reader.ReadToEnd());
    }
}
