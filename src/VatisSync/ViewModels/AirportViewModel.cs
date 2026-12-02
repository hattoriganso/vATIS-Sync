using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VatisSync.Core;

namespace VatisSync.ViewModels;

/// <summary>One row of the stations table: a station as the engine last reported it.</summary>
/// <param name="LastUpdated">When the text was last written, as shown ("12:04:31"), or empty.</param>
public sealed record StationRow(StationStatus Station, string LastUpdated)
{
    public StationKey Key => Station.Key;
    public bool Connected => Station.Connected;
    public StationState State => Station.State;
    public string Connection => StationStateText.Connection(Connected);
    public string Datis => StationStateText.Row(State);
    public string? DatisTip => StationStateText.RowTip(State);

    /// <summary>The D-ATIS column says something the controller should notice.</summary>
    public bool NeedsAttention => State.NeedsAttention();
}

/// <summary>The marker for the pinned first entry of the airport list: overall status and the log.</summary>
public sealed class OverviewPage
{
    public string Title => Messages.Get(Msg.WindowOverview);
}

/// <summary>One airport's page: its stations, its rules (the defaults, or its own copy) and its frequencies.</summary>
public sealed partial class AirportViewModel : ObservableObject
{
    private readonly Func<List<string>> _defaultRules;
    private readonly Action _changed;

    // Set while the settings are replaced from the file, so that is not reported as a change to save.
    private bool _loading;

    public AirportViewModel(string icao, AirportSettings? own,
        Func<List<string>> defaultRules,
        Action changed,
        Func<IReadOnlyList<StationKey>, AirportRules, bool, CancellationToken, Task<PreviewResult>>? previewBuilder = null)
    {
        Icao = icao;
        _defaultRules = defaultRules;
        _changed = changed;

        own ??= new AirportSettings();
        _useDefaultRules = own.UseDefaultRules;
        _frequencyList = own.FrequencyList;
        Rules = new RuleSetEditor(_useDefaultRules ? defaultRules() : own.DisabledRules, Changed);
        Frequencies = new FrequencySetEditor(own.FrequencyList, own.Frequencies, Changed);

        Summary = new AirportSummary(
            () => StationKeys, EffectiveRules,
            previewBuilder ?? ((_, _, _, _) => Task.FromResult(new PreviewResult([], null, false, default))),
            settingsProblems: FrequencyProblems);
    }

    private void Changed()
    {
        if (!_loading) _changed();
    }

    // The frequencies as the airport's file lists them; only ever changed by editing the file.
    private List<AirportFrequency> _frequencyList;

    /// <summary>The airport's file lists no usable frequency, so the page says how to add some.</summary>
    public bool HasNoListedFrequencies => !Frequencies.HasListed;

    /// <summary>Takes the settings from the airport's file again after it was edited by hand, without saving them back.</summary>
    public void ReloadFrom(AirportSettings? own)
    {
        own ??= new AirportSettings();
        _loading = true;
        try
        {
            UseDefaultRules = own.UseDefaultRules;
            Rules.Load(UseDefaultRules ? _defaultRules() : own.DisabledRules);
            _frequencyList = own.FrequencyList;
            Frequencies.Load(own.FrequencyList, own.Frequencies);
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(HasNoListedFrequencies));
    }

    /// <summary>Why some of this airport's frequency settings cannot be used, one line each, for the Summary.</summary>
    private IEnumerable<string> FrequencyProblems()
    {
        var settings = ToSettings();
        foreach (var entry in settings.FrequencyList.Where(f => !f.IsUsable))
            yield return Messages.Get(Msg.SummaryListedFrequencyUnusable, new { problem = FrequencyCheckText.Problem(entry.Frequency) });
        foreach (var (role, setting) in settings.Frequencies.OrderBy(f => f.Key))
            if (setting.Mode == FrequencyMode.Override && settings.Listed(setting.Frequency) is null)
                yield return Messages.Get(Msg.SummaryFrequencyNotListed,
                    new { position = FrequencySetEditor.NameOf(role), frequency = setting.Frequency ?? "" });
    }

    /// <summary>The Summary tab: the D-ATIS text, how it differs from the real one, and where each station stands.</summary>
    public AirportSummary Summary { get; }

    /// <summary>Which tab is showing: 0 is Summary (the one people see first), 1 is Settings.</summary>
    [ObservableProperty] private int _selectedTab;

    /// <summary>This airport's stations as the vATIS profile lists them (KMIA_A, KMIA_D), set whenever the profile is read.</summary>
    public IReadOnlyList<StationKey> ProfileStations { get; set; } = [];

    /// <summary>The stations the Summary is about: the profile's, else the ones the sync has seen. None once it is stale.</summary>
    public IReadOnlyList<StationKey> StationKeys =>
        IsStale ? []
        : ProfileStations.Count > 0 ? ProfileStations
        : Stations.Select(s => s.Key).ToList();

    /// <summary>This airport's rules and frequency settings with the default rules filled in, as the sync would use them.</summary>
    public AirportRules EffectiveRules() => ToSettings().Resolve(_defaultRules());

    public string Icao { get; }
    public RuleSetEditor Rules { get; }
    public FrequencySetEditor Frequencies { get; }

    public ObservableCollection<StationRow> Stations { get; } = [];
    public bool HasNoStations => Stations.Count == 0;

    /// <summary>The airport's state: that of its worst station.</summary>
    public StationState State => StationStates.Worst(Stations.Select(s => s.State));

    /// <summary>At least one station is live: its dot in the list is filled.</summary>
    public bool IsConnected => Stations.Any(s => s.Connected);

    /// <summary>A runway change is waiting for the controller to review it (the banner on the airport's page).</summary>
    public bool IsAwaitingReview => Stations.Any(s => s.Station.AwaitingReview);

    /// <summary>A change the controller disregarded is waiting (the banner with Resync on the airport's page).</summary>
    public bool IsDesynced => Stations.Any(s => s.Station.Desynced);

    /// <summary>vATIS was read and this airport is not in the profile any more. It stays listed so its settings are not lost.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusTip), nameof(NeedsAttention))]
    private bool _isStale;

    /// <summary>Its dot in the list is amber, not green: live, but not what the real world says.</summary>
    public bool NeedsAttention => !IsStale && State.NeedsAttention();

    /// <summary>The word under the airport in the list. Stale outranks every state: nothing is synced for it.</summary>
    public string StatusText => StationStateText.Airport(State, IsStale);

    public string? StatusTip => StationStateText.AirportTip(State, IsStale);

    public static string NotInProfileTip => StationStateText.NotInProfileTip;

    /// <summary>What a screen reader says for the airport's row in the list, such as "KABQ, Ready".</summary>
    public override string ToString() => $"{Icao}, {StatusText}";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CustomRules))]
    private bool _useDefaultRules;

    public bool CustomRules => !UseDefaultRules;

    // Unticking "use the default settings" starts the airport's own copy from the defaults as they are now.
    partial void OnUseDefaultRulesChanged(bool value)
    {
        if (_loading) return;
        if (!value) Rules.Load(_defaultRules());
        _changed();
    }

    public AirportSettings ToSettings() => new()
    {
        UseDefaultRules = UseDefaultRules,
        DisabledRules = Rules.Disabled,
        FrequencyList = _frequencyList,
        Frequencies = Frequencies.ToDictionary(),
    };

    public void UpdateStations(IEnumerable<StationRow> rows)
    {
        var list = rows.ToList();
        Stations.Clear();
        foreach (var r in list) Stations.Add(r);
        Summary.SetEngineRows(list);
        foreach (var name in (string[])[nameof(State), nameof(IsConnected), nameof(IsAwaitingReview), nameof(IsDesynced),
                     nameof(NeedsAttention), nameof(StatusText), nameof(StatusTip), nameof(HasNoStations)])
            OnPropertyChanged(name);
    }
}
