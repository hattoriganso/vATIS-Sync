using VatisSync.Core;

namespace VatisSync.Tests;

public class MessagesTests
{
    [Fact]
    public void Every_message_the_code_asks_for_has_a_text_in_the_file()
    {
        var missing = Msg.All.Where(k => !Messages.Raw.ContainsKey(k.Id)).Select(k => k.Id).ToList();
        Assert.True(missing.Count == 0, "No text in Messages.resx for: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_text_in_the_file_is_used_by_the_code()
    {
        var known = Msg.All.Select(k => k.Id).Concat(XamlKeys().Select(k => k.Key)).Concat(RuleKeys()).ToHashSet();
        var unused = Messages.Raw.Keys.Where(k => !known.Contains(k)).ToList();
        Assert.True(unused.Count == 0, "In Messages.resx but never used (typo in the key, or a leftover): " + string.Join(", ", unused));
    }

    [Fact]
    public void Message_keys_are_unique()
    {
        var ids = Msg.All.Select(k => k.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void No_text_uses_a_placeholder_the_code_does_not_provide()
    {
        // A misspelled placeholder such as {secnds} would otherwise appear on screen as-is.
        var problems = new List<string>();
        foreach (var key in Msg.All)
        {
            var text = Messages.Raw[key.Id];
            var unknown = Messages.PlaceholdersIn(text).Where(p => !key.Placeholders.Contains(p)).ToList();
            if (unknown.Count > 0)
                problems.Add($"{key.Id}: {{{string.Join("}, {", unknown)}}} (available: {string.Join(", ", key.Placeholders.DefaultIfEmpty("none"))})");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void No_text_leaves_a_brace_behind_once_filled()
    {
        foreach (var key in Msg.All)
        {
            var values = key.Placeholders.ToDictionary(p => p, _ => (object?)"x");
            var filled = Messages.Fill(Messages.Raw[key.Id], values);
            Assert.DoesNotContain("{", filled);
            Assert.DoesNotContain("}", filled);
        }
    }

    [Fact]
    public void The_user_never_has_to_know_about_websockets()
    {
        foreach (var (key, text) in Messages.Raw)
            Assert.DoesNotContain("websocket", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(14, "Couldn't sync with vATIS, retrying in 14 seconds.")]
    [InlineData(1, "Couldn't sync with vATIS, retrying in 1 second.")]
    public void Placeholders_and_plurals_are_filled_in(int seconds, string expected) =>
        Assert.Equal(expected, Messages.Get(Msg.DiscoveryWaiting, new { seconds }));

    [Fact]
    public void A_plural_can_swap_a_whole_phrase()
    {
        Assert.Equal("1 airport is no longer in your vATIS profile.", Messages.Get(Msg.DiscoveryStale, new { count = 1 }));
        Assert.Equal("3 airports are no longer in your vATIS profile.", Messages.Get(Msg.DiscoveryStale, new { count = 3 }));
    }

    [Fact]
    public void Messages_without_placeholders_come_back_as_written()
    {
        Assert.Equal("Looking for vATIS…", Messages.Get(Msg.DiscoverySearching));
    }

    [Fact]
    public void A_placeholder_with_no_value_stays_visible_and_an_unknown_key_gives_its_name()
    {
        Assert.Equal("Connected {station}.", Messages.Get(Msg.EngineConnected, new { other = 1 }));
        Assert.Equal("no.such.key", Messages.Get(new MessageKey("no.such.key")));
    }

    private static IEnumerable<string> RuleKeys() =>
        BuiltInRules.All.SelectMany(r => new[] { BuiltInRule.NameKey(r.Id).Id, BuiltInRule.DescriptionKey(r.Id).Id });

    [Fact]
    public void Every_built_in_rule_has_a_name_and_a_description()
    {
        var missing = RuleKeys().Where(k => !Messages.Raw.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "No text in Messages.resx for: " + string.Join(", ", missing));
    }

    // ---- the window's own labels, written in XAML as {t:Text key} ----

    private static readonly System.Text.RegularExpressions.Regex TextKey = new(@"\{t:Text ([^}\s]+)\}");

    // An attribute or setter that shows text, with a literal value of two letters or more (icon glyphs such as &#xE713; are not text).
    private static readonly System.Text.RegularExpressions.Regex Literal = new(
        @"(?<![\w.])(?<attr>(?:AutomationProperties\.)?(?:Text|Content|Header|ToolTip|Title|Name|HelpText))=""(?<value>[^""{]*)""" +
        @"|Property=""(?<attr>ToolTip|Text|Content|Header|AutomationProperties\.Name|AutomationProperties\.HelpText)"" Value=""(?<value>[^""{]*)""");

    private static IEnumerable<string> XamlFiles()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VatisSync.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src", "VatisSync"), "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));
    }

    private static List<(string File, string Key)> XamlKeys() =>
        XamlFiles().SelectMany(f => TextKey.Matches(File.ReadAllText(f)).Select(m => (Path.GetFileName(f), m.Groups[1].Value))).ToList();

    [Fact]
    public void Every_label_the_window_asks_for_has_a_text_in_the_file()
    {
        var keys = XamlKeys();
        Assert.NotEmpty(keys);
        var missing = keys.Where(k => !Messages.Raw.ContainsKey(k.Key)).Select(k => $"{k.File}: {k.Key}").ToList();
        Assert.True(missing.Count == 0, "No text in Messages.resx for: " + string.Join(", ", missing));
        foreach (var (file, key) in keys)
            Assert.Empty(Messages.PlaceholdersIn(Messages.Raw[key])); // a XAML label has no values to fill in
    }

    [Fact]
    public void No_label_is_written_straight_into_the_xaml()
    {
        var found = new List<string>();
        foreach (var file in XamlFiles())
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                foreach (System.Text.RegularExpressions.Match m in Literal.Matches(lines[i]))
                {
                    var attr = m.Groups["attr"].Value;
                    var value = System.Net.WebUtility.HtmlDecode(m.Groups["value"].Value);
                    if (attr is "Name" or "HelpText" && !lines[i].Contains("AutomationProperties.")) continue; // x:Name, an identifier
                    if (attr == "Name" && !m.Value.StartsWith("AutomationProperties.")) continue;
                    if (m.Groups["value"].Value.StartsWith("&#x") || value.Count(char.IsAsciiLetter) < 2) continue;
                    found.Add($"{Path.GetFileName(file)}:{i + 1} {attr}=\"{value}\"");
                }
        }
        Assert.True(found.Count == 0, "Put these in Messages.resx and use {t:Text key}:\n" + string.Join("\n", found));
    }
}
