using VatisSync.Core;
using VatisSync.ViewModels;

namespace VatisSync.App.Tests;

/// <summary>
/// The main window's view model against fakes: a made-up vATIS, D-ATIS feed and launcher, and settings in a temporary
/// folder. Nothing here reaches the real vATIS, the network or the user's files.
/// </summary>
public sealed class MainViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vatissync-app-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeVatis _vatis = new();
    private readonly List<SyncOptions> _engineOptions = [];
    private MainViewModel? _vm;

    /// <summary>What the profile reader gets back; throws while vATIS is "closed".</summary>
    private volatile bool _profileDown;

    private AirportFileStore AirportFiles => new(Path.Combine(_dir, "Airports"));

    /// <summary>The view model, built on the test UI thread like the window's.</summary>
    private Task<MainViewModel> Open()
    {
        var datis = new DatisCache(new FakeDatis(), null);
        return UiThread.Get(() => _vm = new MainViewModel(
            engineFactory: options =>
            {
                lock (_engineOptions) _engineOptions.Add(options);
                return new SyncEngine(_vatis, datis, new NoReplacements(), new NoPosition(), new FakeLauncher(),
                    options with { PostConnectDelay = TimeSpan.Zero, RetryDelay = TimeSpan.FromMilliseconds(30), StartupTimeout = TimeSpan.FromSeconds(1) });
            },
            stationsSource: _ => _profileDown
                ? throw new VatisUnavailableException("vATIS is closed")
                : Task.FromResult<IReadOnlyList<VatisStation>>(_vatis.Profile()),
            store: new SettingsStore(Path.Combine(_dir, "settings.json")),
            airportFiles: AirportFiles,
            preview: new DatisPreviewBuilder(datis, new NoReplacements())));
    }

    public void Dispose()
    {
        if (_vm is { } vm)
        {
            UiThread.RunAsync(vm.StopAsync).Wait(TimeSpan.FromSeconds(5));
            UiThread.RunAsync(vm.StopDiscoveryAsync).Wait(TimeSpan.FromSeconds(5));
        }
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    /// <summary>Waits until the view model, read on its own thread, shows something.</summary>
    private static async Task WaitFor(MainViewModel vm, Func<MainViewModel, bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!await UiThread.Get(() => condition(vm)))
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Timed out waiting for: " + what);
            await Task.Delay(10);
        }
    }

    private static Task<T> On<T>(MainViewModel vm, Func<MainViewModel, T> read) => UiThread.Get(() => read(vm));

    private static string[] Icaos(MainViewModel vm) => [.. vm.Airports.Select(a => a.Icao)];

    private static bool Has(MainViewModel vm, NoticeKind kind, string text) =>
        vm.Notices.Any(n => n.Kind == kind && n.Message.Contains(text));

    private static bool HasAny(MainViewModel vm, NoticeKind kind) => vm.Notices.Any(n => n.Kind == kind);

    private static Task StartStop(MainViewModel vm) => UiThread.RunAsync(() => vm.StartStopCommand.ExecuteAsync(null));

    // ---- the airport list, from the open vATIS profile ----

    [Fact]
    public async Task Airports_found_in_the_profile_are_listed_in_order_and_the_empty_state_goes()
    {
        _vatis.Add("KSFO"); _vatis.Add("KATL"); _vatis.Add("KMIA", "Arrival"); _vatis.Add("KMIA", "Departure");
        var vm = await Open();
        Assert.True(await On(vm, v => v.HasNoAirports));

        await UiThread.Run(vm.StartDiscovery);
        await WaitFor(vm, v => v.DiscoveryFound && v.Airports.Count == 3, "the profile to be read");

        Assert.Equal(["KATL", "KMIA", "KSFO"], await On(vm, Icaos));
        Assert.True(await On(vm, v => v.HasAirports && !v.HasNoAirports));
        Assert.Equal(Messages.Get(Msg.DiscoveryFound), await On(vm, v => v.DiscoveryText));
        Assert.Equal(Messages.Get(Msg.DiscoveryRefresh), await On(vm, v => v.DiscoveryButtonText));
    }

    [Fact]
    public async Task Reading_the_profile_again_keeps_the_page_you_are_on_and_marks_an_airport_that_left()
    {
        _vatis.Add("KSFO"); _vatis.Add("KOAK");
        var vm = await Open();
        await UiThread.Run(vm.StartDiscovery);
        await WaitFor(vm, v => v.Airports.Count == 2, "the profile to be read");
        var ksfo = await On(vm, v => v.Airports.Single(a => a.Icao == "KSFO"));
        await UiThread.Run(() => vm.SelectedAirport = ksfo);

        _vatis.Remove("KOAK");
        _vatis.Add("KATL");
        await UiThread.Run(() => vm.RetryDiscoveryCommand.Execute(null));
        await WaitFor(vm, v => v.Airports.Count == 3, "the new airport");

        Assert.Equal(["KATL", "KOAK", "KSFO"], await On(vm, Icaos));
        Assert.Same(ksfo, await On(vm, v => v.SelectedAirport));
        Assert.True(await On(vm, v => v.Airports.Single(a => a.Icao == "KOAK").IsStale));
        Assert.False(await On(vm, _ => ksfo.IsStale));
    }

    [Fact]
    public async Task A_profile_with_no_datis_stations_warns_and_lists_nothing()
    {
        _vatis.Add("KSFO", preset: "Something else");
        var vm = await Open();
        await UiThread.Run(vm.StartDiscovery);
        await WaitFor(vm, v => Has(v, NoticeKind.Warning, Messages.Get(Msg.DiscoveryEmpty)), "the empty-profile warning");

        Assert.True(await On(vm, v => v.HasNoAirports));
    }

    [Fact]
    public async Task While_vatis_is_closed_it_says_so_and_keeps_trying_and_Retry_reads_it_once_it_is_open()
    {
        _profileDown = true;
        _vatis.Add("KSFO");
        var vm = await Open();
        await UiThread.Run(vm.StartDiscovery);
        await WaitFor(vm, v => HasAny(v, NoticeKind.Warning), "the warning that vATIS is closed");

        Assert.False(await On(vm, v => v.DiscoveryFound));
        Assert.Equal(Messages.Get(Msg.DiscoveryRetry), await On(vm, v => v.DiscoveryButtonText));
        Assert.True(await On(vm, v => v.LogLines.Any(l => l.Kind == LogKind.Warning)));

        _profileDown = false;
        await UiThread.Run(() => vm.RetryDiscoveryCommand.Execute(null));
        await WaitFor(vm, v => v.DiscoveryFound && v.Airports.Count == 1, "the profile once vATIS is open");
        await WaitFor(vm, v => !HasAny(v, NoticeKind.Warning), "the warning to clear");
    }

    // ---- Start and Stop ----

    [Fact]
    public async Task Start_runs_the_sync_shows_its_stations_and_Stop_ends_it()
    {
        _vatis.Add("KSFO");
        var vm = await Open();
        Assert.Equal(Messages.Get(Msg.WindowStart), await On(vm, v => v.StartStopText));
        Assert.Equal(Messages.Get(Msg.WindowNever), await On(vm, v => v.LastSync));

        await StartStop(vm);
        await WaitFor(vm, v => v.IsRunning && v.LastSync != Messages.Get(Msg.WindowNever), "a first sync");

        Assert.Equal(Messages.Get(Msg.WindowStop), await On(vm, v => v.StartStopText));
        await WaitFor(vm, v => v.Stations.Any(s => s.Key.ToString() == "KSFO"), "the station row");
        // A station the sync reports joins the airport list even before the profile has been read.
        Assert.Equal(["KSFO"], await On(vm, Icaos));

        await StartStop(vm);
        Assert.False(await On(vm, v => v.IsRunning));
        Assert.Equal(Messages.Get(Msg.WindowStart), await On(vm, v => v.StartStopText));
    }

    [Fact]
    public async Task A_setting_changed_while_syncing_says_it_applies_at_the_next_Start()
    {
        _vatis.Add("KSFO");
        var vm = await Open();
        await UiThread.Run(() => vm.Settings.IntervalMinutes = 3); // stopped: applies at once, no note
        Assert.Equal("", await On(vm, v => v.Settings.ApplyNote));

        await StartStop(vm);
        await WaitFor(vm, v => v.IsRunning, "the sync to run");
        await UiThread.Run(() => vm.Settings.IntervalMinutes = 4);

        var note = Messages.Get(Msg.SettingsApplyNextStart);
        Assert.Equal(note, await On(vm, v => v.Settings.ApplyNote));
        Assert.True(await On(vm, v => Has(v, NoticeKind.Note, note)));

        await StartStop(vm); // Stop
        await StartStop(vm); // Start again: the change is in
        Assert.Equal("", await On(vm, v => v.Settings.ApplyNote));
        Assert.False(await On(vm, v => Has(v, NoticeKind.Note, note)));
        lock (_engineOptions) Assert.Equal(TimeSpan.FromMinutes(4), _engineOptions[^1].Interval);
    }

    [Fact]
    public async Task The_sync_gets_each_airports_own_settings_file()
    {
        AirportFiles.Save("KSFO", new AirportSettings { UseDefaultRules = false, DisabledRules = ["flight-service-pointers"] });
        _vatis.Add("KSFO");
        var vm = await Open();

        await StartStop(vm);
        await WaitFor(vm, v => v.IsRunning, "the sync to run");

        lock (_engineOptions) Assert.Contains("flight-service-pointers", _engineOptions[^1].RulesFor("KSFO").DisabledRules);
    }

    // ---- an airport's frequencies, listed in its file ----

    private static readonly AirportSettings KsfoFrequencies = new()
    {
        FrequencyList = [new("121.800", "Ground South", "SFO_S_GND"), new("120.500", "Local South"), new("999.9")],
        Frequencies = new()
        {
            [FrequencyRole.Tower] = new(FrequencyMode.Override, "120.500"),
            [FrequencyRole.Approach] = new(FrequencyMode.Override, "135.650"), // no longer listed
        },
    };

    /// <summary>The view model with the profile read, so KSFO's page exists.</summary>
    private async Task<MainViewModel> Listed()
    {
        var vm = await Open();
        await UiThread.Run(vm.StartDiscovery);
        await WaitFor(vm, v => v.Airports.Count == 1, "KSFO to be listed");
        return vm;
    }

    private static FrequencyRoleSetting Row(AirportViewModel page, FrequencyRole role) =>
        page.Frequencies.Rows.First(r => r.Role == role);

    [Fact]
    public async Task Each_position_offers_keep_remove_and_the_airports_usable_frequencies()
    {
        AirportFiles.Save("KSFO", KsfoFrequencies);
        _vatis.Add("KSFO");
        var vm = await Listed();

        var labels = await On(vm, v => Row(v.Airports[0], FrequencyRole.Ground).Choices.Select(c => c.Label).ToList());
        Assert.Equal(["Keep as is", "Remove", "Replace with", "Replace with Ground South, 121.800 (SFO_S_GND)", "Replace with Local South, 120.500"], labels);

        // Inside the open list the frequencies sit under a "Replace with" heading that cannot be picked.
        var shown = await On(vm, v => Row(v.Airports[0], FrequencyRole.Ground).Choices.Select(c => c.ShownInList).ToList());
        Assert.Equal(["Keep as is", "Remove", "Replace with", "Ground South, 121.800 (SFO_S_GND)", "Local South, 120.500"], shown);
        var heading = await On(vm, v => Row(v.Airports[0], FrequencyRole.Ground).Choices[2]);
        Assert.True(heading.IsHeading);
        Assert.False(heading.Selectable);
        Assert.Equal("120.500", await On(vm, v => Row(v.Airports[0], FrequencyRole.Tower).Selected.Frequency));

        // A frequency the file no longer lists stays shown, cannot be picked again, and the Summary says why.
        var approach = await On(vm, v => Row(v.Airports[0], FrequencyRole.Approach).Selected);
        Assert.False(approach.Selectable);
        Assert.Contains("135.650", approach.Label);
        var problems = await On(vm, v => v.Airports[0].EffectiveRules());
        Assert.False(problems.Frequencies.ContainsKey(FrequencyRole.Approach));
        Assert.False(await On(vm, v => v.Airports[0].HasNoListedFrequencies));
    }

    [Fact]
    public async Task Choosing_a_frequency_saves_it_and_keeps_the_list_in_the_file()
    {
        AirportFiles.Save("KSFO", KsfoFrequencies);
        _vatis.Add("KSFO");
        var vm = await Listed();

        await UiThread.RunAsync(() =>
        {
            var ground = Row(vm.Airports[0], FrequencyRole.Ground);
            ground.Selected = ground.Choices.First(c => c.Frequency == "121.800");
            return Task.CompletedTask;
        });

        var saved = AirportFiles.Load("KSFO")!;
        Assert.Equal(new FrequencySetting(FrequencyMode.Override, "121.800"), saved.Frequencies[FrequencyRole.Ground]);
        Assert.Equal(KsfoFrequencies.FrequencyList, saved.FrequencyList);
        Assert.Equal("135.650", saved.Frequencies[FrequencyRole.Approach].Frequency); // not lost by the save
    }

    [Fact]
    public async Task An_airport_without_a_file_offers_only_keep_and_remove_and_Open_creates_its_file()
    {
        _vatis.Add("KSFO");
        var vm = await Listed();

        Assert.True(await On(vm, v => v.Airports[0].HasNoListedFrequencies));
        Assert.Equal(2, await On(vm, v => Row(v.Airports[0], FrequencyRole.Ground).Choices.Count));
        Assert.True(AirportFiles.EnsureFile("KSFO") is { } path && File.Exists(path));
    }

    [Fact]
    public async Task Editing_the_file_by_hand_updates_the_page_without_saving_over_it()
    {
        _vatis.Add("KSFO");
        var vm = await Listed();

        var text = AirportFileStore.ToToml("KSFO", KsfoFrequencies) + "# my own comment\n";
        File.WriteAllText(AirportFiles.PathFor("KSFO"), text);

        await WaitFor(vm, v => !v.Airports[0].HasNoListedFrequencies, "the page to read the edited file");
        Assert.Equal("120.500", await On(vm, v => Row(v.Airports[0], FrequencyRole.Tower).Selected.Frequency));
        await Task.Delay(500);
        Assert.Equal(text, File.ReadAllText(AirportFiles.PathFor("KSFO"))); // reading it did not write it back
    }

    [Fact]
    public async Task When_vatis_stops_answering_the_problem_stays_up_until_the_sync_works_again()
    {
        _vatis.Add("KSFO");
        _vatis.Down = true;
        var vm = await Open();

        await StartStop(vm);
        await WaitFor(vm, v => HasAny(v, NoticeKind.Error), "the error in the bar");

        _vatis.Down = false;
        await WaitFor(vm, v => !HasAny(v, NoticeKind.Error), "the error to clear");
    }

    // ---- the airport page's buttons, and errors ----

    [Fact]
    public async Task Review_asks_for_that_airport_and_Resync_without_a_sync_running_does_nothing()
    {
        _vatis.Add("KSFO");
        var vm = await Open();
        await UiThread.Run(vm.StartDiscovery);
        await WaitFor(vm, v => v.Airports.Count == 1, "the profile to be read");
        string? asked = null;

        await UiThread.Run(() =>
        {
            vm.ReviewRequested = icao => asked = icao;
            vm.ReviewAirportCommand.Execute(vm.Airports[0]);
            vm.ResyncAirportCommand.Execute(vm.Airports[0]);
        });

        Assert.Equal("KSFO", asked);
    }

    [Fact]
    public async Task An_unexpected_error_is_shown_with_where_its_details_are_and_logged()
    {
        var vm = await Open();
        // From a background thread, as the app's safety net may call it.
        await Task.Run(() => vm.ReportUnexpectedError(new InvalidOperationException("boom\nsecond line"), @"C:\logs\errors.log"));

        await WaitFor(vm, v => Has(v, NoticeKind.Error, @"C:\logs\errors.log"), "the error in the bar");
        Assert.True(await On(vm, v => v.LogLines.Any(l => l.Kind == LogKind.Error && l.Text.Contains("boom") && !l.Text.Contains("second line"))));
    }

    // ---- fakes ----

    private sealed class FakeVatis : IVatisClient
    {
        private readonly object _l = new();
        private readonly List<VatisStation> _stations = [];
        private readonly Dictionary<string, (string Status, string Conditions, string Notams)> _states = [];
        public volatile bool Down;

        public void Add(string name, string atisType = "Combined", string preset = "D-ATIS")
        {
            lock (_l)
            {
                var s = new VatisStation("id-" + name + atisType, name, atisType, [preset]);
                _stations.Add(s);
                _states[s.Id] = ("Disconnected", "", "");
            }
        }

        public void Remove(string name) { lock (_l) _stations.RemoveAll(s => s.Name == name); }

        public IReadOnlyList<VatisStation> Profile() { lock (_l) return [.. _stations]; }

        private void Check() { if (Down) throw new VatisUnavailableException("down"); }

        public Task<bool> WaitUntilReadyAsync(TimeSpan limit, CancellationToken ct = default) => Task.FromResult(!Down);

        public Task<IReadOnlyList<VatisStation>> GetStationsAsync(CancellationToken ct = default)
        {
            Check();
            return Task.FromResult(Profile());
        }

        public Task<VatisAtisState> GetAtisAsync(string stationId, CancellationToken ct = default)
        {
            Check();
            lock (_l) { var s = _states[stationId]; return Task.FromResult(new VatisAtisState(s.Status, s.Conditions, s.Notams)); }
        }

        public Task<IReadOnlyList<KeyValuePair<string, string>>> GetContractionsAsync(StationKey station, CancellationToken ct = default)
        {
            Check();
            return Task.FromResult<IReadOnlyList<KeyValuePair<string, string>>>([]);
        }

        public Task ConfigureAtisAsync(string stationId, string airportConditions, string notams, bool syncAtisLetter, CancellationToken ct = default)
        {
            Check();
            lock (_l) _states[stationId] = (_states[stationId].Status, airportConditions, notams);
            return Task.CompletedTask;
        }

        public Task<bool> ConnectAtisAsync(string stationId, CancellationToken ct = default)
        {
            Check();
            lock (_l) _states[stationId] = ("Connected", _states[stationId].Conditions, _states[stationId].Notams);
            return Task.FromResult(true);
        }

        public Task DisconnectAtisAsync(string stationId, CancellationToken ct = default)
        {
            Check();
            lock (_l) _states[stationId] = ("Disconnected", _states[stationId].Conditions, _states[stationId].Notams);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDatis : IDatisSource
    {
        public Task<DatisFetchResult> FetchAsync(CancellationToken ct = default) =>
            Task.FromResult(new DatisFetchResult([], false, null));
    }

    private sealed class NoPosition : IActivePositionProvider
    {
        public CrcPosition? GetActivePosition() => null;
    }

    private sealed class FakeLauncher : IVatisLauncher
    {
        public LaunchResult EnsureRunning() => LaunchResult.AlreadyRunning;
    }
}
