using VatisSync.Core;

namespace VatisSync.Tests;

public class LocalReplacementStoreTests : TempDirTests
{
    private const string SampleFile = """
        {"replacements":{
          "KSFO":{"CLSD":"CLOSED","TFR":"TFR%r"},
          "KOAK":{"OTS":"OUT OF SERVICE"}
        }}
        """;

    private string UserFile => Path.Combine(Dir, "user", "replacements.json");

    private LocalReplacementStore Store() => new(UserFile);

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
    public void Parse_skips_malformed_airports_and_non_string_rules()
    {
        var all = LocalReplacementStore.Parse("""{"replacements":{"KSFO":{"A":"B","C":5}, "KOAK":[1]}}""")!;
        Assert.Equal([new("A", "B")], all["KSFO"]);
        Assert.False(all.ContainsKey("KOAK"));
    }

    [Fact]
    public void Parse_allows_comments_and_trailing_commas_since_users_edit_this_by_hand()
    {
        var all = LocalReplacementStore.Parse("""
            { // my rules
              "replacements": {
                "KSFO": { "CLSD": "CLOSED", },
              },
            }
            """)!;
        Assert.Equal([new("CLSD", "CLOSED")], all["KSFO"]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{"other":1}""")]
    [InlineData("""{"replacements":[]}""")]
    public void Parse_rejects_wrong_shapes(string json) => Assert.Null(LocalReplacementStore.Parse(json));

    // ---- reading the file ----

    [Fact]
    public async Task Returns_only_requested_airports_case_insensitively()
    {
        Write("user/replacements.json", SampleFile);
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
        Write("user/replacements.json", """{"replacements":{"KSFO":{"CLSD":"CLOSED","TFR":"","CRANE":""}}}""");
        Assert.Equal(["CLSD", "TFR", "CRANE"], (await Rules(Store(), "KSFO")).Select(r => r.Key));
    }

    [Fact]
    public async Task Editing_the_user_file_takes_effect_without_restarting()
    {
        var store = Store();
        Assert.Empty(await Rules(store, "KSFO"));

        Write("user/replacements.json", """{"replacements":{"KSFO":{"A":""}}}""");
        Assert.Single(await Rules(store, "KSFO"));

        Write("user/replacements.json", """{"replacements":{"KSFO":{"A":"","BB":"","CCC":""}}}""");
        Assert.Equal(3, (await Rules(store, "KSFO")).Count);
    }

    [Fact]
    public async Task Deleting_the_user_file_removes_its_rules()
    {
        var path = Write("user/replacements.json", """{"replacements":{"KSFO":{"A":""}}}""");
        var store = Store();
        Assert.Single(await Rules(store, "KSFO"));

        File.Delete(path);
        Assert.Empty(await Rules(store, "KSFO"));
    }

    // ---- bad user files ----

    [Fact]
    public async Task Invalid_user_file_warns_once_and_keeps_the_last_good_rules()
    {
        Write("user/replacements.json", """{"replacements":{"KSFO":{"A":""}}}""");
        var store = Store();
        var warnings = new List<string>();
        store.Warning += warnings.Add;
        Assert.Single(await Rules(store, "KSFO"));

        Write("user/replacements.json", "{ this is not valid json");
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
        void Save(string content, DateTime at)
        {
            Write("user/replacements.json", content);
            File.SetLastWriteTimeUtc(UserFile, at);
        }

        for (var i = 0; i < 20; i++)
        {
            Save("{\"replacements\":{\"KSFO\":{\"A" + i + "\":\"\"}}}", new DateTime(2026, 1, 1).AddMinutes(i));
            await Task.Delay(5);
        }
        await Task.Delay(50); // every reader has seen the last good save
        Save("{ broken", new DateTime(2026, 2, 1));
        await Task.Delay(50);

        stop.Cancel();
        await Task.WhenAll(readers); // none of them threw, and the store never stopped a save
        Assert.True(warnings >= 1); // the bad edit was reported (a save caught half-written may add one)
        Assert.Equal("A19", Assert.Single(await Rules(store, "KSFO")).Key); // the last good copy
    }

    [Fact]
    public async Task Fixing_a_broken_user_file_recovers()
    {
        Write("user/replacements.json", "{ broken");
        var store = Store();
        var warnings = new List<string>();
        store.Warning += warnings.Add;
        Assert.Empty(await Rules(store, "KSFO"));
        Assert.Single(warnings);

        Write("user/replacements.json", """{"replacements":{"KSFO":{"A":"","B":""}}}""");
        Assert.Equal(2, (await Rules(store, "KSFO")).Count);
    }

    [Fact]
    public async Task A_regex_that_does_not_compile_is_skipped_by_the_formatter_not_fatal()
    {
        Write("user/replacements.json", """{"replacements":{"KSFO":{"(":"", "KEEP ME":"KEPT"}}}""");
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
        Write("user/replacements.json", """{"replacements":{"KSFO":{"CTC GC FOR PUSH":"","CLSD":"CLOSED"}}}""");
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
    public void Default_user_file_lives_under_AppData_VatisSync()
    {
        var path = LocalReplacementStore.DefaultUserFilePath;
        Assert.EndsWith(Path.Combine("VatisSync", "replacements.json"), path);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_needed_for_local_reads_and_does_not_break_them()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        // Local reads are synchronous and instant, so a cancelled token is simply ignored.
        Write("user/replacements.json", SampleFile);
        Assert.Equal(2, (await Store().GetAsync(["KSFO"], cts.Token))["KSFO"].Count);
    }
}
