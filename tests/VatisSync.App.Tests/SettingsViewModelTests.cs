using System.ComponentModel;
using VatisSync.Core;
using VatisSync.ViewModels;

namespace VatisSync.App.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vatissync-app-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<(string Message, LogKind Kind)> _log = [];

    // Start with Windows, as the registry would answer it: the tests never touch the real one.
    private bool _startup;
    private bool _startupCanChange = true;

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private SettingsViewModel Open() => new(new SettingsStore(SettingsPath), (m, k) => _log.Add((m, k)), activityLog: null,
        startupEnabled: () => _startup,
        setStartup: value => { if (_startupCanChange) _startup = value; return _startupCanChange; });

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Every_setting_is_saved_as_it_changes_and_read_back_the_same()
    {
        var vm = Open();
        vm.IntervalMinutes = 7;
        vm.MaxConnections = 2;
        vm.AutoConnectActivePosition = false;
        vm.ConnectProfileStations = false;
        vm.LaunchVatis = false;
        vm.Approval = ApprovalMode.Never;
        vm.ReviewSound = true;
        vm.ReviewCorner = ScreenCorner.TopLeft;
        vm.ReviewScreen = @"\\.\DISPLAY2";
        vm.ReviewReminderMinutes = 9;
        vm.StartSyncOnLaunch = true;
        vm.StartMinimized = true;
        vm.CloseToTray = false;
        vm.DetailedLog = false;
        vm.Theme = ThemePreference.Dark;
        vm.StartWithWindows = true;

        var again = Open();
        Assert.Equal(7, again.IntervalMinutes);
        Assert.Equal(2, again.MaxConnections);
        Assert.False(again.AutoConnectActivePosition);
        Assert.False(again.ConnectProfileStations);
        Assert.False(again.LaunchVatis);
        Assert.Equal(ApprovalMode.Never, again.Approval);
        Assert.True(again.ReviewSound);
        Assert.Equal(ScreenCorner.TopLeft, again.ReviewCorner);
        Assert.Equal(@"\\.\DISPLAY2", again.ReviewScreen);
        Assert.Equal(9, again.ReviewReminderMinutes);
        Assert.True(again.StartSyncOnLaunch);
        Assert.True(again.StartMinimized);
        Assert.False(again.CloseToTray);
        Assert.False(again.DetailedLog);
        Assert.Equal(ThemePreference.Dark, again.Theme);
        Assert.True(again.StartWithWindows);
    }

    [Fact]
    public void A_value_out_of_range_is_corrected_and_the_window_is_told()
    {
        var vm = Open();
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        vm.IntervalMinutes = 0;
        vm.MaxConnections = 50;

        Assert.Equal(AppSettings.MinIntervalMinutes, vm.IntervalMinutes);
        Assert.Equal(AppSettings.MaxConnectionsLimit, vm.MaxConnections);
        Assert.Equal([nameof(vm.IntervalMinutes), nameof(vm.MaxConnections)], told);
        Assert.Equal(AppSettings.MinIntervalMinutes, Open().IntervalMinutes); // saved corrected
    }

    [Fact]
    public void Setting_the_same_value_again_saves_nothing()
    {
        var vm = Open();
        var changes = 0;
        vm.Changed += () => changes++;

        vm.IntervalMinutes = vm.IntervalMinutes;
        vm.Theme = vm.Theme;
        Assert.Equal(0, changes);
        Assert.False(File.Exists(SettingsPath));

        vm.IntervalMinutes = 12;
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Start_with_Windows_follows_the_registry_and_goes_back_if_it_cannot_be_changed()
    {
        _startup = true;
        var vm = Open();
        Assert.True(vm.StartWithWindows); // the registry, whatever the file says

        _startupCanChange = false;
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        vm.StartWithWindows = false;

        Assert.True(vm.StartWithWindows);
        Assert.Contains(nameof(vm.StartWithWindows), told); // so the box un-ticks itself
        Assert.Equal((Messages.Get(Msg.StartupFailed), LogKind.Error), Assert.Single(_log));
    }

    [Fact]
    public void The_connect_list_takes_airport_codes_only_once_and_saves()
    {
        var vm = Open();
        vm.NewConnectAirport = " ksfo ";
        vm.AddConnectAirportCommand.Execute(null);
        vm.NewConnectAirport = "KSFO";
        vm.AddConnectAirportCommand.Execute(null);
        vm.NewConnectAirport = "KS FO";
        vm.AddConnectAirportCommand.Execute(null);

        Assert.Equal(["KSFO"], vm.ConnectAirports);
        Assert.Equal("KS FO", vm.NewConnectAirport); // kept, so it can be corrected
        Assert.Equal(LogKind.Warning, Assert.Single(_log).Kind);
        Assert.Equal(["KSFO"], Open().ConnectAirports);

        vm.SelectedConnectAirport = "KSFO";
        vm.RemoveConnectAirportCommand.Execute(null);
        Assert.Empty(Open().ConnectAirports);
    }

    [Fact]
    public void The_default_rules_and_frequencies_save_as_they_are_switched()
    {
        var vm = Open();
        vm.DefaultRules.Rules.First(r => r.Id == "drone-laser-reports").Enabled = false;
        var ground = vm.DefaultFrequencies.Rows.First(r => r.Role == FrequencyRole.Ground);
        ground.Mode = FrequencyMode.Override;
        ground.Frequency = "121.9";

        var saved = Open().Saved;
        Assert.Equal(["drone-laser-reports"], saved.DisabledRules);
        Assert.Equal(new FrequencySetting(FrequencyMode.Override, "121.9"), saved.Frequencies[FrequencyRole.Ground]);
    }

    [Fact]
    public void The_tray_hint_is_given_once_ever()
    {
        Assert.True(Open().TakeTrayHint());
        Assert.False(Open().TakeTrayHint());
    }

    [Fact]
    public void Each_change_tells_the_app_once_and_the_theme_also_updates_its_summary()
    {
        var vm = Open();
        var changes = 0;
        var told = new List<string?>();
        vm.Changed += () => changes++;
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        vm.Theme = ThemePreference.Light;

        Assert.Equal(1, changes);
        Assert.Equal([nameof(vm.Theme), nameof(vm.ThemeSummary)], told);
        Assert.Equal(Messages.Get(Msg.ThemeSummary, new { choice = Messages.Get(Msg.ChoiceThemeLight) }), vm.ThemeSummary);
    }
}
