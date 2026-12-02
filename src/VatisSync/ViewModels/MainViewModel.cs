using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VatisSync.Core;
using VatisSync.Services;

namespace VatisSync.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private const int MaxLogLines = 500;

    private readonly Func<SyncOptions, SyncEngine> _engineFactory;
    private readonly ProfileDiscovery _discovery;
    private readonly AirportFileStore _airportFiles;
    private readonly DatisPreviewBuilder _preview;
    private SyncEngine? _engine;
    private readonly ActivityLog? _activityLog;

    public MainViewModel(Func<SyncOptions, SyncEngine>? engineFactory = null,
        IUpdateApprover? approver = null,
        Func<CancellationToken, Task<IReadOnlyList<VatisStation>>>? stationsSource = null,
        SettingsStore? store = null,
        AirportFileStore? airportFiles = null,
        DatisPreviewBuilder? preview = null,
        ActivityLog? activityLog = null,
        AppServices? services = null)
    {
        services ??= new AppServices(activityLog);
        _activityLog = activityLog;
        _notices.Items.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(TopBanner));
            OnPropertyChanged(nameof(MoreBanners));
        };
        Toasts = new ListCollectionView(_notices.Items) { Filter = n => ((Notice)n).Kind == NoticeKind.Info };
        _preview = preview ?? services.Preview;
        store ??= new SettingsStore();
        _airportFiles = airportFiles ?? new AirportFileStore();
        _airportFiles.Warning += m => OnUi(() => { AddLog(m, LogKind.Warning); Notify("airports-folder", NoticeKind.Warning, m); });
        _airportFiles.FileChanged += icao => OnUi(() => ScheduleAirportReload(icao));
        _airportFiles.StartWatching();
        _discovery = new ProfileDiscovery(stationsSource ?? services.GetProfileStationsAsync);
        _discovery.StateChanged += state => OnUi(() => OnDiscoveryState(state));
        _discovery.AirportsFound += airports => OnUi(() => OnAirportsFound(airports));
        _discovery.StationsFound += stations => OnUi(() => OnStationsFound(stations));
        _discovery.StationsWithoutPreset += stations => OnUi(() =>
            AddLog(Messages.Get(Msg.DiscoveryNoPreset, new { count = stations.Count, stations = string.Join(", ", stations) }), LogKind.Warning));
        _engineFactory = engineFactory ?? (o => services.CreateEngine(o, approver));

        store.Warning += m => OnUi(() => { AddLog(m, LogKind.Warning); Notify("settings-file", NoticeKind.Warning, m); });
        services.Replacements.Warning += m => OnUi(() => { AddLog(m, LogKind.Warning); Notify("rules-file", NoticeKind.Warning, m); });
        Settings = new SettingsViewModel(store, (message, kind) => AddLog(message, kind), activityLog);
        Settings.Changed += OnSettingsChanged;
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.ApplyNote)) ShowApplyNote(Settings.ApplyNote);
        };

        _selectedPage = Overview; // the airport list starts empty: it is filled only from what vATIS reports

        Airports.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAirports));
            OnPropertyChanged(nameof(HasNoAirports));
        };

        ApplyStatus(SyncStatus.Initial);
    }

    // Airport list

    public OverviewPage Overview { get; } = new();

    /// <summary>The airports in alphabetical order. The Overview is not one of them: it has its own tile above the list.</summary>
    public ObservableCollection<AirportViewModel> Airports { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedAirport), nameof(IsOverviewSelected), nameof(IsAirportSelected))]
    private object _selectedPage;

    /// <summary>The airport being shown, or null while the Overview is. Setting null (the list losing its selection) is ignored.</summary>
    partial void OnSelectedPageChanged(object value)
    {
        if (value is AirportViewModel airport) airport.Summary.EnsureFresh();
    }

    public AirportViewModel? SelectedAirport
    {
        get => SelectedPage as AirportViewModel;
        set { if (value is not null) SelectedPage = value; }
    }

    public bool IsOverviewSelected => SelectedPage is OverviewPage;
    public bool IsAirportSelected => SelectedPage is AirportViewModel;

    [RelayCommand]
    private void ShowOverview() => SelectedPage = Overview;

    public bool HasAirports => Airports.Count > 0;
    public bool HasNoAirports => Airports.Count == 0;

    // Messages along the bottom of the window

    private const string VatisUnreachable = "vatis-unreachable";
    private const string Discovery = "vatis-discovery";
    private const string DiscoveryEmpty = "vatis-discovery-empty";
    private const string SettingsNoteKey = "settings-apply-next-start";
    private static readonly TimeSpan InfoLifetime = TimeSpan.FromSeconds(6);

    private readonly NoticeBoard _notices = new();

    /// <summary>What the bottom bar shows. Errors and warnings stay until dismissed or resolved; confirmations clear themselves.</summary>
    public ObservableCollection<Notice> Notices => _notices.Items;

    /// <summary>
    /// Errors and warnings: a banner along the bottom that stays put. One at a time, the most serious first, so that
    /// several problems at once do not push the stations and the log out of the window.
    /// </summary>
    public Notice? TopBanner => _notices.TopBanner;

    /// <summary>"+2 more" when other banners wait behind the one showing; empty otherwise.</summary>
    public string MoreBanners => _notices.Banners.Count() is > 1 and var n ? Messages.Get(Msg.NoticesMore, new { count = n - 1 }) : "";

    /// <summary>Confirmations: toasts floating over the content, so the layout never moves.</summary>
    public ICollectionView Toasts { get; }

    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(250);

    /// <summary>Shows a message in the bar. Confirmations (<see cref="NoticeKind.Info"/>) clear themselves after a few seconds.</summary>
    private void Notify(string key, NoticeKind kind, string message)
    {
        _activityLog?.Write($"notice shown ({kind}, {key}): {message}",
            kind == NoticeKind.Error ? LogKind.Error : kind == NoticeKind.Warning ? LogKind.Warning : LogKind.Info);
        var notice = _notices.Post(key, kind, message);
        if (kind != NoticeKind.Info) return;
        _ = Task.Delay(InfoLifetime - FadeTime).ContinueWith(_ => OnUi(() => notice.IsFading = true), TaskScheduler.Default);
        _ = Task.Delay(InfoLifetime).ContinueWith(_ => OnUi(() => _notices.Dismiss(notice)), TaskScheduler.Default);
    }

    /// <summary>
    /// Tells the user about an error nothing else caught. The app carries on; the full details are in the error log.
    /// Safe to call from any thread.
    /// </summary>
    public void ReportUnexpectedError(Exception error, string? logPath)
    {
        var firstLine = error.Message.Split('\n')[0].Trim();
        OnUi(() =>
        {
            AddLog(Messages.Get(Msg.AppUnexpectedLog, new { type = error.GetType().Name, message = firstLine }), LogKind.Error);
            Notify("unexpected-error", NoticeKind.Error,
                logPath is null ? Messages.Get(Msg.AppUnexpectedNoFile) : Messages.Get(Msg.AppUnexpected, new { path = logPath }));
        });
    }

    [RelayCommand]
    private void DismissNotice(Notice? notice)
    {
        if (notice is not null) _notices.Dismiss(notice);
    }

    // The airports come from the open vATIS profile

    private bool _discoveryAnnounced; // the warning has been shown once in this run of failures, so it is not re-shown if closed
    private bool _manualRefresh;      // the user pressed the button, so say what the re-read found even when nothing changed
    private int _loggedFailures;      // failed attempts already written to the log in this run of failures

    [ObservableProperty] private string _discoveryText = Messages.Get(Msg.DiscoverySearching);
    [ObservableProperty] private string _discoveryButtonText = Messages.Get(Msg.DiscoveryRetry);
    /// <summary>True once the vATIS profile has been read; the sidebar shows a green dot for it, amber while still looking.</summary>
    [ObservableProperty] private bool _discoveryFound;

    /// <summary>Starts reading the vATIS profile, and keeps trying until vATIS answers. Read-only towards vATIS.</summary>
    public void StartDiscovery() => _discovery.Start();

    public Task StopDiscoveryAsync() => _discovery.StopAsync();

    /// <summary>Tries now instead of waiting for the countdown (which then restarts if it fails), or re-reads the profile after a success.</summary>
    [RelayCommand]
    private void RetryDiscovery()
    {
        _manualRefresh = true;
        _discovery.RetryNow();
    }

    private void OnDiscoveryState(DiscoveryState state)
    {
        DiscoveryFound = state.Phase == DiscoveryPhase.Found;
        switch (state.Phase)
        {
            case DiscoveryPhase.Searching:
                DiscoveryText = Messages.Get(state.Failures == 0 ? Msg.DiscoverySearching : Msg.DiscoverySearchingAgain);
                if (state.Failures > 0) _notices.Update(Discovery, Messages.Get(Msg.DiscoveryTryingBar));
                break;

            case DiscoveryPhase.Waiting:
                var seconds = Math.Max(1, (int)Math.Ceiling(state.Remaining.TotalSeconds));
                DiscoveryText = Messages.Get(Msg.DiscoveryWaiting, new { seconds });
                DiscoveryButtonText = Messages.Get(Msg.DiscoveryRetry);
                var bar = Messages.Get(Msg.DiscoveryWaitingBar, new { seconds });
                if (state.Failures > _loggedFailures) // the first tick after each failed attempt: log every attempt, once
                {
                    _loggedFailures = state.Failures;
                    AddLog(Messages.Get(Msg.DiscoveryAttemptFailed,
                        new { problem = state.Problem ?? Messages.Get(Msg.DiscoveryProblem), attempt = state.Failures, seconds }), LogKind.Warning);
                }
                if (!_discoveryAnnounced)
                {
                    _discoveryAnnounced = true;
                    Notify(Discovery, NoticeKind.Warning, bar);
                }
                else _notices.Update(Discovery, bar); // only if the user has not closed it
                break;

            case DiscoveryPhase.Found:
                _discoveryAnnounced = false;
                _notices.Resolve(Discovery);
                DiscoveryText = Messages.Get(Msg.DiscoveryFound);
                DiscoveryButtonText = Messages.Get(Msg.DiscoveryRefresh);
                break;
        }
    }

    /// <summary>Each airport's stations from the profile (KMIA_A and KMIA_D), which the Summary tab is about.</summary>
    private void OnStationsFound(IReadOnlyList<StationKey> stations)
    {
        var byAirport = stations
            .GroupBy(s => s.Icao)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<StationKey>)g.Distinct().Order().ToList());
        foreach (var page in Airports)
        {
            page.ProfileStations = byAirport.GetValueOrDefault(page.Icao) ?? [];
            page.Summary.MarkDirty();
        }
        SelectedAirport?.Summary.EnsureFresh();
    }

    private void OnAirportsFound(IReadOnlyList<string> found)
    {
        var manual = _manualRefresh;
        _manualRefresh = false;

        // Whatever vATIS reported, an airport it did not report is no longer in the profile. This includes a profile with no
        // D-ATIS stations at all: every listed airport is then stale, and the warning below explains why.
        foreach (var page in Airports) page.IsStale = !found.Contains(page.Icao);

        if (found.Count == 0)
        {
            _loggedFailures = 0;
            var message = Messages.Get(Msg.DiscoveryEmpty);
            AddLog(message, LogKind.Warning);
            Notify(DiscoveryEmpty, NoticeKind.Warning, message);
            return;
        }
        _notices.Resolve(DiscoveryEmpty);

        var added = found.Where(icao => Airports.All(a => a.Icao != icao)).ToList();
        var failedBefore = _loggedFailures;
        _loggedFailures = 0;
        AddLog(failedBefore == 0
            ? Messages.Get(Msg.DiscoveryRead, new { count = found.Count, @new = added.Count })
            : Messages.Get(Msg.DiscoveryReadAfterFailures, new { count = found.Count, @new = added.Count, failed = failedBefore }), LogKind.Success);
        foreach (var icao in added) InsertAirport(NewAirportPage(icao));

        var stale = Airports.Count(a => a.IsStale);
        string? result = null;
        if (added.Count > 0)
            result = Messages.Get(Msg.DiscoveryAdded, new { count = added.Count });
        else if (manual)
            result = stale > 0
                ? Messages.Get(Msg.DiscoveryStale, new { count = stale })
                : Messages.Get(Msg.DiscoveryMatches);
        if (result is null) return;
        Notify(Discovery + "-result", NoticeKind.Info, result);
    }

    private AirportViewModel NewAirportPage(string icao)
    {
        AirportViewModel? page = null;
        page = new AirportViewModel(
            icao, _airportFiles.Load(icao),
            () => Settings.DefaultRules.Disabled,
            () => SaveAirport(page!),
            (keys, rules, force, ct) => _preview.BuildAsync(keys, rules, force, ct));
        return page;
    }

    /// <summary>Writes this airport's own settings to its file in the Airports folder.</summary>
    private void SaveAirport(AirportViewModel page)
    {
        // A file that could not be read after a hand edit is set aside first, so this save does not overwrite it.
        if (_unreadableFiles.Remove(page.Icao)) _airportFiles.Load(page.Icao);
        if (_airportFiles.Save(page.Icao, page.ToSettings())) NoteNextStart();

        // The summary shows the effect of these settings, so it follows them.
        page.Summary.MarkDirty();
        if (ReferenceEquals(page, SelectedAirport)) page.Summary.ScheduleRefresh();
    }

    private readonly HashSet<string> _unreadableFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _pendingReloads = new(StringComparer.OrdinalIgnoreCase);

    // Editors write a file in several steps, so wait for it to settle before reading it.
    private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>An airport's file changed on disk (edited by hand, or saved by the app): read it again shortly.</summary>
    private void ScheduleAirportReload(string icao)
    {
        if (_pendingReloads.Remove(icao, out var previous)) previous.Cancel();
        var cts = new CancellationTokenSource();
        _pendingReloads[icao] = cts;
        _ = Task.Delay(ReloadDelay, cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled) OnUi(() => ReloadAirport(icao, cts));
        }, TaskScheduler.Default);
    }

    private void ReloadAirport(string icao, CancellationTokenSource cts)
    {
        if (!_pendingReloads.TryGetValue(icao, out var current) || current != cts) return;
        _pendingReloads.Remove(icao);
        var page = Airports.FirstOrDefault(a => string.Equals(a.Icao, icao, StringComparison.OrdinalIgnoreCase));
        if (page is null) return;
        if (!_airportFiles.TryReload(icao, out var settings))
        {
            _unreadableFiles.Add(icao);
            return;
        }
        _unreadableFiles.Remove(icao);
        if (AirportFileStore.SameSettings(settings ?? new AirportSettings(), page.ToSettings())) return; // the app's own save
        page.ReloadFrom(settings);
        page.Summary.MarkDirty();
        if (ReferenceEquals(page, SelectedAirport)) page.Summary.ScheduleRefresh();
        NoteNextStart();
    }

    /// <summary>Opens the airport's settings file, creating it with an explanation first, so its frequencies can be listed.</summary>
    [RelayCommand]
    private void OpenAirportFile(AirportViewModel? airport)
    {
        if (airport is null || _airportFiles.EnsureFile(airport.Icao) is not { } path) return;
        try
        {
            TextFileLauncher.Open(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            var message = Messages.Get(Msg.AirportFileOpenFailed, new { icao = airport.Icao, path, reason = ex.Message });
            AddLog(message, LogKind.Warning);
            Notify("airports-folder", NoticeKind.Warning, message);
        }
    }

    private void InsertAirport(AirportViewModel page)
    {
        var index = 0;
        while (index < Airports.Count && string.CompareOrdinal(Airports[index].Icao, page.Icao) < 0) index++;
        Airports.Insert(index, page);
    }


    // Settings (the Settings window, and the theme switch next to it)

    public SettingsViewModel Settings { get; }

    /// <summary>A setting changed: airports that follow the defaults show their effect in the Summary, so it is out of date.</summary>
    private void OnSettingsChanged()
    {
        foreach (var airport in Airports) airport.Summary.MarkDirty();
        SelectedAirport?.Summary.ScheduleRefresh();
        NoteNextStart();
    }

    /// <summary>While the sync runs, a change applies the next time Start is pressed; say so.</summary>
    private void NoteNextStart() => Settings.ApplyNote = IsRunning ? Messages.Get(Msg.SettingsApplyNextStart) : "";

    // Status

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _headline = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private string _lastSync = Messages.Get(Msg.WindowNever);
    [ObservableProperty] private string _nextSync = "";
    [ObservableProperty] private string _startStopText = Messages.Get(Msg.WindowStart);

    /// <summary>The "applies next time you press Start" note also shows as a banner, so the header never grows and moves the page.</summary>
    private void ShowApplyNote(string value)
    {
        if (value.Length == 0) _notices.Resolve(SettingsNoteKey);
        else Notify(SettingsNoteKey, NoticeKind.Note, value);
    }

    public ObservableCollection<StationRow> Stations { get; } = [];
    public ObservableCollection<LogLine> LogLines { get; } = [];

    // Start / stop

    public bool ShouldAutoStart => Settings.StartSyncOnLaunch;
    public bool ShouldStartHidden => Settings.StartMinimized;

    [RelayCommand]
    private async Task StartStop()
    {
        if (_engine is { IsRunning: true })
        {
            await StopAsync();
            return;
        }

        var engine = _engineFactory(OptionsForEngine());
        engine.StatusChanged += (_, s) => OnUi(() => ApplyStatus(s));
        engine.LogEntry += (m, kind) => OnUi(() => AddLog(m, kind));
        _engine = engine;
        engine.Start();
        Settings.ApplyNote = "";
    }

    /// <summary>Set by the app: opens the review window for an airport whose runway change is waiting.</summary>
    public Action<string>? ReviewRequested { get; set; }

    /// <summary>The airport page's Review button.</summary>
    [RelayCommand]
    private void ReviewAirport(AirportViewModel? airport)
    {
        if (airport is not null) ReviewRequested?.Invoke(airport.Icao);
    }

    /// <summary>Takes back a Disregard for an airport: checks the real-world ATIS now and asks about any change again.</summary>
    [RelayCommand]
    private void ResyncAirport(AirportViewModel? airport)
    {
        if (airport is not null) _engine?.Resync(airport.Icao);
    }

    /// <summary>The general settings plus every airport's own settings from the Airports folder (listed or not).</summary>
    private SyncOptions OptionsForEngine()
    {
        var saved = Settings.Saved;
        var perAirport = _airportFiles.LoadAll().ToDictionary(kv => kv.Key, kv => kv.Value.Resolve(saved.DisabledRules));
        var options = saved.ToSyncOptions();
        return options with { PerAirport = perAirport };
    }

    public async Task StopAsync()
    {
        var engine = _engine;
        if (engine is null) return;
        await engine.StopAsync();
        ApplyStatus(engine.Status);
    }

    public void StartIfConfigured()
    {
        if (ShouldAutoStart && _engine is not { IsRunning: true }) StartStopCommand.Execute(null);
    }

    private void ApplyStatus(SyncStatus s)
    {
        IsRunning = s.Phase != SyncPhase.Stopped;
        StartStopText = Messages.Get(IsRunning ? Msg.WindowStop : Msg.WindowStart);
        (Headline, Detail) = Describe(s);
        LastSync = s.LastSync is { } l ? l.ToLocalTime().ToString("HH:mm:ss") : Messages.Get(Msg.WindowNever);
        NextSync = s.NextSync is { } n && s.Phase == SyncPhase.Idle ? n.ToLocalTime().ToString("HH:mm:ss") : "";

        var rows = s.Stations.Select(st => new StationRow(
            st, st.LastConfiguredAt is { } t ? t.ToLocalTime().ToString("HH:mm:ss") : "")).ToList();

        // A sync problem stays up until the sync is working again (or stopped), not just until the next retry starts.
        if (s.IsError && s.Message is { } problem) Notify(VatisUnreachable, NoticeKind.Error, problem);
        else if (s.Phase is SyncPhase.Syncing or SyncPhase.Idle or SyncPhase.Stopped) _notices.Resolve(VatisUnreachable);

        Stations.Clear();
        foreach (var r in rows) Stations.Add(r);

        // Airports found in the open vATIS profile join the list (and are remembered for next time).
        foreach (var icao in rows.Select(r => r.Key.Icao).Distinct())
        {
            if (Airports.Any(a => a.Icao == icao)) continue;
            InsertAirport(NewAirportPage(icao));
        }
        foreach (var page in Airports)
        {
            var mine = rows.Where(r => r.Key.Icao == page.Icao).ToList();
            page.UpdateStations(mine);
            if (mine.Count > 0) page.IsStale = false;
        }
    }

    private static (string Headline, string Detail) Describe(SyncStatus s) => s.Phase switch
    {
        SyncPhase.Stopped => (Messages.Get(Msg.StatusStoppedHeadline), Messages.Get(Msg.StatusStoppedDetail)),
        SyncPhase.Starting => (Messages.Get(Msg.StatusStartingHeadline), s.Message ?? Messages.Get(Msg.StatusStartingDetail)),
        SyncPhase.WaitingForVatis => (Messages.Get(Msg.StatusWaitingHeadline), s.Message ?? Messages.Get(Msg.StatusWaitingDetail)),
        SyncPhase.Syncing => (Messages.Get(Msg.StatusSyncingHeadline), s.Message ?? Messages.Get(Msg.StatusSyncingDetail)),
        SyncPhase.Idle => (Messages.Get(Msg.StatusIdleHeadline), s.Message ?? Messages.Get(Msg.StatusIdleDetail)),
        _ => ("", ""),
    };

    [RelayCommand]
    private void ClearLog() => LogLines.Clear();

    /// <summary>Opens the folder holding the log files in Explorer.</summary>
    [RelayCommand]
    private void OpenLogFolder()
    {
        var folder = _activityLog?.Directory ?? ActivityLog.DefaultDirectory;
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog(Messages.Get(Msg.LogFolderOpenFailed, new { path = folder, reason = ex.Message }), LogKind.Warning);
        }
    }

    private void AddLog(string message, LogKind kind = LogKind.Info)
    {
        _activityLog?.Write(message, kind);
        LogLines.Add(new LogLine($"{DateTime.Now:HH:mm:ss}  {message}", kind));
        while (LogLines.Count > MaxLogLines) LogLines.RemoveAt(0);
    }

    private static void OnUi(Action action)
    {
        var d = Application.Current?.Dispatcher;
        if (d is null || d.CheckAccess()) action();
        else d.BeginInvoke(action);
    }
}
