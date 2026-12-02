using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>What the engine writes into vATIS: the rules, frequencies, letter sync and the user's deletions.</summary>
public class SyncEngineTextTests : SyncEngineTestBase
{
    [Fact]
    public async Task Initial_pass_configures_connects_then_configures_again_with_letter_sync()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        var calls = r.Vatis.Configures("KSFO");
        Assert.Equal(2, calls.Count);
        Assert.False(calls[0].Sync); // not connected yet: vATIS would ignore the letter
        Assert.True(calls[1].Sync);  // connected now
        Assert.Equal(["KSFO"], r.Vatis.Connects());
        Assert.Equal("ILS RWY 28R IN USE. TWY B CLSD.", calls[1].Conditions.Trim());
        Assert.Equal("TWY C CLSD.", calls[1].Notams.Trim());
    }

    private static DatisEntry FssEntry() => new("KSFO", "combined",
        "SFO ATIS INFO A 1156Z. 28010KT 10SM CLR. ILS RWY 28R IN USE. HAZD WX INFO FOR SFO AREA AVBL FM FSS. TWY B CLSD. ...ADVS YOU HAVE INFO A.",
        Now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));

    [Fact]
    public async Task Built_in_cleanup_rules_apply_by_default()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [FssEntry()];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Equal("ILS RWY 28R IN USE. TWY B CLSD.", r.Vatis.Configures("KSFO")[^1].Conditions.Trim());
    }

    [Fact]
    public async Task A_rule_the_user_switched_off_leaves_the_text_alone()
    {
        var r = new Rig(Rig.Fast() with { DisabledRules = ["flight-service-pointers"] });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [FssEntry()];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Contains("HAZD WX INFO FOR SFO AREA AVBL FM FSS.", r.Vatis.Configures("KSFO")[^1].Conditions);
    }

    private static DatisEntry FrequencyEntry() => new("KSFO", "combined",
        "SFO ATIS INFO A 1156Z. 28010KT 10SM CLR. ILS RWY 28R IN USE. CTC GND ON 121.65 FOR TAXI. TWR FREQ 120.5. TWY B CLSD. ...ADVS YOU HAVE INFO A.",
        Now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));

    [Fact]
    public async Task Frequency_settings_remove_or_replace_frequencies_per_position()
    {
        var r = new Rig(Rig.Fast() with
        {
            PerAirport = new Dictionary<string, AirportRules>
            {
                ["KSFO"] = new([], new Dictionary<FrequencyRole, FrequencySetting>
                {
                    [FrequencyRole.Ground] = new(FrequencyMode.Remove),
                    [FrequencyRole.Tower] = new(FrequencyMode.Override, "118.5"),
                }),
            },
        });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [FrequencyEntry()];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Equal("ILS RWY 28R IN USE. TWR FREQ 118.5. TWY B CLSD.", r.Vatis.Configures("KSFO")[^1].Conditions.Trim());
    }

    [Fact]
    public async Task Each_airport_uses_its_own_frequencies_and_one_without_settings_keeps_them_all()
    {
        var r = new Rig(Rig.Fast() with
        {
            PerAirport = new Dictionary<string, AirportRules>
            {
                ["KOAK"] = new([], new Dictionary<FrequencyRole, FrequencySetting>
                    { [FrequencyRole.Ground] = new(FrequencyMode.Override, "121.9") }),
            },
        });
        r.Vatis.Add("KSFO");
        r.Vatis.Add("KOAK");
        r.Datis.Entries = [FrequencyEntry(), FrequencyEntry() with { Airport = "KOAK" }];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Equal("ILS RWY 28R IN USE. CTC GND ON 121.65 FOR TAXI. TWR FREQ 120.5. TWY B CLSD.", r.Vatis.Configures("KSFO")[^1].Conditions.Trim()); // no settings: kept
        Assert.Equal("ILS RWY 28R IN USE. CTC GND ON 121.9 FOR TAXI. TWR FREQ 120.5. TWY B CLSD.", r.Vatis.Configures("KOAK")[^1].Conditions.Trim()); // own: replaced
    }

    [Fact]
    public async Task An_airport_can_switch_off_a_built_in_rule_that_stays_on_elsewhere()
    {
        var r = new Rig(Rig.Fast() with
        {
            PerAirport = new Dictionary<string, AirportRules>
            {
                ["KOAK"] = new(["flight-service-pointers"], new Dictionary<FrequencyRole, FrequencySetting>()),
            },
        });
        r.Vatis.Add("KSFO");
        r.Vatis.Add("KOAK");
        r.Datis.Entries = [FssEntry(), FssEntry() with { Airport = "KOAK" }];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.DoesNotContain("FSS", r.Vatis.Configures("KSFO")[^1].Conditions);
        Assert.Contains("FSS", r.Vatis.Configures("KOAK")[^1].Conditions);
    }

    [Fact]
    public async Task Frequencies_are_left_alone_by_default()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [FrequencyEntry()];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Contains("CTC GND ON 121.65 FOR TAXI. TWR FREQ 120.5.", r.Vatis.Configures("KSFO")[^1].Conditions);
    }

    [Fact]
    public async Task Letter_is_synced_only_once_across_refreshes()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(40) });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitFor(() => r.Vatis.Configures("KSFO").Count >= 5, "two refresh cycles");
        await r.Engine.StopAsync();

        Assert.Single(r.Vatis.Configures("KSFO"), c => c.Sync);
    }

    [Fact]
    public async Task Letter_is_never_synced_after_startup_even_for_a_station_connected_later()
    {
        var r = new Rig(Rig.Fast() with { Airports = ["KSFO"], Interval = TimeSpan.FromMilliseconds(40) });
        r.Vatis.Add("KSFO");
        r.Vatis.Add("KOAK"); // not selected, so left disconnected at startup
        r.Datis.Entries = [Entry("KSFO"), Entry("KOAK")];

        r.Engine.Start();
        await WaitIdle(r);
        Assert.Single(r.Vatis.Configures("KSFO"), c => c.Sync); // startup syncs the letter once

        // The controller connects KOAK by hand mid-session; it must be refreshed but its letter left alone.
        r.Vatis.Edit("KOAK", s => s.Status = "Connected");
        var before = r.Vatis.Configures("KOAK").Count;
        await WaitFor(() => r.Vatis.Configures("KOAK").Count >= before + 2, "KOAK to be refreshed");
        await r.Engine.StopAsync();

        Assert.All(r.Vatis.Configures("KOAK"), c => Assert.False(c.Sync));
        Assert.Single(r.Vatis.Configures("KSFO"), c => c.Sync);
    }

    [Fact]
    public async Task Only_stations_with_a_datis_preset_are_touched()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Vatis.Add("KOAK", preset: "Manual");
        r.Datis.Entries = [Entry("KSFO"), Entry("KOAK")];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Empty(r.Vatis.Configures("KOAK"));
        Assert.DoesNotContain("KOAK", r.Vatis.Connects());
    }

    [Fact]
    public async Task Arrival_and_departure_stations_get_their_own_text()
    {
        var r = new Rig();
        r.Vatis.Add("KATL", "Arrival");
        r.Vatis.Add("KATL", "Departure");
        r.Datis.Entries =
        [
            new("KATL", "arr", "H1. H2. ARRIVAL TEXT. ...ADVS YOU HAVE INFO I.", Entry("KATL").UpdatedAt),
            new("KATL", "dep", "H1. H2. DEPARTURE TEXT. ...ADVS YOU HAVE INFO V.", Entry("KATL").UpdatedAt),
        ];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Equal("ARRIVAL TEXT.", r.Vatis.StateOf("KATL_A").Conditions.Trim());
        Assert.Equal("DEPARTURE TEXT.", r.Vatis.StateOf("KATL_D").Conditions.Trim());
    }

    [Fact]
    public async Task Station_without_datis_is_marked_unavailable_but_still_configured_initially()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = []; // nothing from atis.info

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.All(r.Vatis.Configures("KSFO"), c => Assert.Equal("D-ATIS NOT AVBL.", c.Conditions));
        Assert.All(r.Vatis.Configures("KSFO"), c => Assert.False(c.Sync)); // never sync a letter without data
        Assert.False(r.Engine.Status.Stations.Single().DatisAvailable);
    }

    [Fact]
    public async Task Refresh_does_not_overwrite_text_with_NOT_AVBL()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(150) });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        r.Datis.Entries = []; // atis.info lost the airport
        await Task.Delay(500);   // several refresh cycles
        await r.Engine.StopAsync();

        Assert.DoesNotContain("NOT AVBL", r.Vatis.StateOf("KSFO").Conditions);
        Assert.Equal(2, r.Vatis.Configures("KSFO").Count);
    }

    [Fact]
    public async Task Text_the_user_deleted_by_hand_stays_deleted()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(300) });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r); // initial pass and its snapshot are done; the first refresh is ~300 ms away
        r.Vatis.Edit("KSFO", s => s.Conditions = s.Conditions.Replace(" TWY B CLSD.", ""));
        await WaitFor(() => r.Vatis.Configures("KSFO").Count >= 3, "first refresh");
        await r.Engine.StopAsync();

        var refreshed = r.Vatis.Configures("KSFO")[2];
        Assert.Contains("ILS RWY 28R IN USE.", refreshed.Conditions);
        Assert.DoesNotContain("TWY B CLSD", refreshed.Conditions);
        Assert.Contains("TWY C CLSD", refreshed.Notams); // untouched text still refreshes
    }

    [Fact]
    public async Task Deletions_involving_contraction_variables_are_matched_against_raw_text()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(300) });
        r.Vatis.Add("KSFO");
        r.Vatis.Contractions["KSFO"] = [new("TB", "TWY B CLSD")];
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        Assert.Contains("@TB", r.Vatis.StateOf("KSFO").Conditions); // the text was written with the variable
        r.Vatis.Edit("KSFO", s => s.Conditions = s.Conditions.Replace(" @TB.", "")); // user deletes the whole "@TB." word
        await WaitFor(() => r.Vatis.Configures("KSFO").Count >= 3, "first refresh");
        await r.Engine.StopAsync();

        Assert.DoesNotContain("@TB", r.Vatis.Configures("KSFO")[2].Conditions);
        Assert.DoesNotContain("TWY B", r.Vatis.Configures("KSFO")[2].Conditions);
    }
}
