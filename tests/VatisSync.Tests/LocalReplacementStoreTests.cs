using VatisSync.Core;

namespace VatisSync.Tests;

public class LocalReplacementStoreTests : TempDirTests
{
    private const string SampleFile = """
        # My rules
        [KSFO]
        'CLSD' = 'CLOSED'
        'TFR' = 'TFR%r'

        [KOAK]
        'OTS' = 'OUT OF SERVICE'
        """;

    private string UserFile => Path.Combine(Dir, "user", "replacements.toml");

    private LocalReplacementStore Store() => new(UserFile);

    private string Save(string toml) => Write("user/replacements.toml", toml);

    private static async Task<ReplacementRules> Rules(LocalReplacementStore s, string airport) =>
        (await s.GetAsync([airport])).TryGetValue(airport, out var r) ? r : [];

    // ---- parsing ----

    [Fact]
    public void Parse_keeps_rule_order()
    {
        var all = LocalReplacementStore.Parse(SampleFile)!;
        Assert.Equal(["CLSD", "TFR"], all["KSFO"].Select(r => r.Key));
        Assert.Equal("OUT OF SERVICE", all["KOAK"].Single().Value);
    }

    [Fact]
    public void Parse_keeps_the_order_of_many_rules()
    {
        var names = Enumerable.Range(0, 30).Select(i => $"R{29 - i}").ToList(); // not alphabetical, not by length
        var all = LocalReplacementStore.Parse("[KSFO]\n" + string.Join("\n", names.Select(n => $"'{n}' = ''")))!;
        Assert.Equal(names, all["KSFO"].Select(r => r.Key));
    }

    [Fact]
    public void Parse_takes_patterns_with_backslashes_and_angle_brackets_as_written()
    {
        var all = LocalReplacementStore.Parse("""
            [KSFO]
            '(?<!TWY )\bB CLSD\b' = ''
            "TWY \\w+ OTS" = 'X'
            """)!;
        Assert.Equal([@"(?<!TWY )\bB CLSD\b", @"TWY \w+ OTS"], all["KSFO"].Select(r => r.Key));
    }

    [Fact]
    public void Parse_skips_what_is_not_an_airport_table_or_not_text()
    {
        var all = LocalReplacementStore.Parse("""
            version = 1
            [KSFO]
            'A' = 'B'
            'C' = 5
            """)!;
        Assert.Equal([new("A", "B")], all["KSFO"]);
        Assert.False(all.ContainsKey("version"));
    }

    [Fact]
    public void A_pattern_written_twice_keeps_its_place_and_the_last_replacement()
    {
        // Stricter TOML would reject this; the reader takes the last value, so nothing breaks.
        var all = LocalReplacementStore.Parse("[KSFO]\n'A' = 'x'\n'B' = 'z'\n'A' = 'y'")!;
        Assert.Equal([new("A", "y"), new("B", "z")], all["KSFO"]);
    }

    [Theory]
    [InlineData("[KSFO")]
    [InlineData("[KSFO]\n'A' = ")]
    [InlineData("""{"replacements":{"KSFO":{"A":"B"}}}""")] // the old JSON format
    public void Parse_rejects_what_is_not_valid_toml(string text) => Assert.Null(LocalReplacementStore.Parse(text));

    // ---- reading the file ----

    [Fact]
    public async Task Returns_only_requested_airports_case_insensitively()
    {
        Save(SampleFile);
        var result = await Store().GetAsync(["ksfo", "KJFK", "KSFO"]);
        Assert.Equal(["ksfo"], result.Keys);
        Assert.Equal(2, result["ksfo"].Count);
    }

    [Fact]
    public async Task No_file_means_no_rules()
    {
        Assert.Empty(await Store().GetAsync(["KSFO"]));
        Assert.Empty(await new LocalReplacementStore(userFilePath: null).GetAsync(["KSFO"]));
    }

    [Fact]
    public async Task Rules_keep_the_order_they_are_written_in()
    {
        Save("[KSFO]\n'CLSD' = 'CLOSED'\n'TFR' = ''\n'CRANE' = ''");
        Assert.Equal(["CLSD", "TFR", "CRANE"], (await Rules(Store(), "KSFO")).Select(r => r.Key));
    }

    [Fact]
    public async Task Editing_the_user_file_takes_effect_without_restarting()
    {
        var store = Store();
        Assert.Empty(await Rules(store, "KSFO"));

        Save("[KSFO]\n'A' = ''");
        Assert.Single(await Rules(store, "KSFO"));

        Save("[KSFO]\n'A' = ''\n'BB' = ''\n'CCC' = ''");
        Assert.Equal(3, (await Rules(store, "KSFO")).Count);
    }

    [Fact]
    public async Task Deleting_the_user_file_removes_its_rules()
    {
        var path = Save("[KSFO]\n'A' = ''");
        var store = Store();
        Assert.Single(await Rules(store, "KSFO"));

        File.Delete(path);
        Assert.Empty(await Rules(store, "KSFO"));
    }

    // ---- bad user files ----

    [Fact]
    public async Task Invalid_user_file_warns_once_and_keeps_the_last_good_rules()
    {
        Save("[KSFO]\n'A' = ''");
        var store = Store();
        var warnings = new List<string>();
        store.Warning += warnings.Add;
        Assert.Single(await Rules(store, "KSFO"));

        Save("[KSFO\nthis is not valid");
        Assert.Single(await Rules(store, "KSFO")); // still the last good
        await Rules(store, "KSFO");
        await Rules(store, "KSFO");

        Assert.Single(warnings); // one warning per bad edit, not one per refresh
        Assert.Contains(UserFile, warnings[0]); // names the file so the user knows what to fix
    }

    [Fact]
    public async Task The_sync_and_the_summary_can_ask_at_the_same_time_while_the_file_changes()
    {
        var store = Store();
        var warnings = 0;
        store.Warning += _ => Interlocked.Increment(ref warnings);
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                var rules = await store.GetAsync(["KSFO", "KOAK"]);
                if (rules.TryGetValue("KSFO", out var r)) Assert.NotEmpty(r);
            }
        })).ToList();

        // Like an editor saving: each save gets a new time, so the store sees a change every time.
        void SaveAt(string content, DateTime at)
        {
            Save(content);
            File.SetLastWriteTimeUtc(UserFile, at);
        }

        for (var i = 0; i < 20; i++)
        {
            SaveAt($"[KSFO]\n'A{i}' = ''", new DateTime(2026, 1, 1).AddMinutes(i));
            await Task.Delay(5);
        }
        stop.Cancel();
        await Task.WhenAll(readers); // none of them threw, and the store never stopped a save

        // With the readers gone, the checks need no timing: one read sees the last save.
        Assert.Equal("A19", Assert.Single(await Rules(store, "KSFO")).Key);
        var before = Volatile.Read(ref warnings); // a save caught half-written may have warned
        SaveAt("[KSFO", new DateTime(2026, 2, 1));
        Assert.Equal("A19", Assert.Single(await Rules(store, "KSFO")).Key); // the last good copy stays
        Assert.Equal(before + 1, Volatile.Read(ref warnings)); // and the bad edit is reported once
    }

    [Fact]
    public async Task Fixing_a_broken_user_file_recovers()
    {
        Save("[KSFO");
        var store = Store();
        var warnings = new List<string>();
        store.Warning += warnings.Add;
        Assert.Empty(await Rules(store, "KSFO"));
        Assert.Single(warnings);

        Save("[KSFO]\n'A' = ''\n'B' = ''");
        Assert.Equal(2, (await Rules(store, "KSFO")).Count);
    }

    [Fact]
    public async Task A_regex_that_does_not_compile_is_skipped_by_the_formatter_not_fatal()
    {
        Save("[KSFO]\n'(' = ''\n'KEEP ME' = 'KEPT'");
        var rules = await Rules(Store(), "KSFO");

        var entry = new DatisEntry("KSFO", "combined", "H1. H2. KEEP ME. ...ADVS YOU HAVE INFO A.",
            DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));
        var result = DatisFormatter.Format(K("KSFO"), [entry], DateTimeOffset.UtcNow, rules);

        Assert.Equal("KEPT", result.AirportConditions.Trim());
    }

    // ---- end to end with the formatter ----

    [Fact]
    public async Task A_user_rule_changes_the_text_that_reaches_vatis()
    {
        Save("[KSFO]\n'CTC GC FOR PUSH' = ''\n'CLSD' = 'CLOSED'");
        var rules = await Rules(Store(), "KSFO");

        var entry = new DatisEntry("KSFO", "combined",
            "H1. H2. ILS RWY 28R IN USE. CTC GC FOR PUSH. TWY B CLSD. ...ADVS YOU HAVE INFO A.",
            DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));
        var result = DatisFormatter.Format(K("KSFO"), [entry], DateTimeOffset.UtcNow, rules);

        Assert.DoesNotContain("CTC GC", result.AirportConditions);
        Assert.Contains("ILS RWY 28R IN USE.", result.AirportConditions);
        Assert.Contains("TWY B CLOSED", result.AirportConditions); // and the next rule after it
    }

    [Fact]
    public void The_starter_file_is_valid_and_its_example_works_once_uncommented()
    {
        var starter = Messages.Get(Msg.RulesStarterFile);
        Assert.Empty(LocalReplacementStore.Parse(starter)!);

        var example = string.Join("\n", starter.Split('\n').Where(l => l.StartsWith("# [") || l.StartsWith("# '")).Select(l => l[2..]));
        Assert.Equal([new("CLSD", "CLOSED"), new("CTC GC FOR PUSH", "")], LocalReplacementStore.Parse(example)!["KSFO"]);
    }

    [Fact]
    public void Default_user_file_lives_under_AppData_VatisSync()
    {
        var path = LocalReplacementStore.DefaultUserFilePath;
        Assert.EndsWith(Path.Combine("VatisSync", "replacements.toml"), path);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_needed_for_local_reads_and_does_not_break_them()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        // Local reads are synchronous and instant, so a cancelled token is simply ignored.
        Save(SampleFile);
        Assert.Equal(2, (await Store().GetAsync(["KSFO"], cts.Token))["KSFO"].Count);
    }
}
