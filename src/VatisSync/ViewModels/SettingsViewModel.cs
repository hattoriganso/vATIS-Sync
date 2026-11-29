using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VatisSync.Core;
using VatisSync.Services;

namespace VatisSync.ViewModels;

public sealed record ApprovalChoice(ApprovalMode Mode, string Label);
public sealed record ThemeChoice(ThemePreference Value, string Label);
public sealed record CornerChoice(ScreenCorner Value, string Label);

/// <summary>
/// Everything the Settings window shows, saved as it is changed. Each setting reads and writes the saved settings directly,
/// so a setting is written once: its property.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly Action<string, LogKind> _log;
    private readonly ActivityLog? _activityLog;
    private readonly Func<bool> _startupEnabled;
    private readonly Func<bool, bool> _setStartup;
    private AppSettings _saved;

    /// <param name="log">Where a problem the user should know about is written (the window's Log).</param>
    /// <param name="startupEnabled">Whether Windows starts the app at sign-in; the Run key in the registry by default.</param>
    /// <param name="setStartup">Turns that on or off; false if it could not be changed.</param>
    public SettingsViewModel(SettingsStore store, Action<string, LogKind> log, ActivityLog? activityLog = null,
        Func<bool>? startupEnabled = null, Func<bool, bool>? setStartup = null)
    {
        _store = store;
        _log = log;
        _activityLog = activityLog;
        _startupEnabled = startupEnabled ?? StartupRegistration.IsEnabled;
        _setStartup = setStartup ?? StartupRegistration.Set;

        // The registry is the truth for autostart: the user may have removed it in Task Manager.
        _saved = store.Load() with { StartWithWindows = _startupEnabled() };

        ConnectAirports = new ObservableCollection<string>(_saved.Airports);
        DefaultRules = new RuleSetEditor(_saved.DisabledRules,
            () => Update(s => s with { DisabledRules = DefaultRules!.Disabled }, name: null));
        DefaultFrequencies = new FrequencySetEditor(_saved.Frequencies,
            () => Update(s => s with { Frequencies = DefaultFrequencies!.ToDictionary() }, name: null));
    }

    /// <summary>The settings as saved, with out-of-range values already corrected.</summary>
    public AppSettings Saved => _saved;

    /// <summary>Raised after every change is saved.</summary>
    public event Action? Changed;

    public static IReadOnlyList<ApprovalChoice> ApprovalChoices { get; } =
    [
        new(ApprovalMode.RunwayChanges, Messages.Get(Msg.ChoiceApprovalRunways)),
        new(ApprovalMode.Never, Messages.Get(Msg.ChoiceApprovalNever)),
    ];

    public static IReadOnlyList<CornerChoice> CornerChoices { get; } =
    [
        new(ScreenCorner.BottomRight, Messages.Get(Msg.ChoiceCornerBottomRight)),
        new(ScreenCorner.BottomLeft, Messages.Get(Msg.ChoiceCornerBottomLeft)),
        new(ScreenCorner.TopRight, Messages.Get(Msg.ChoiceCornerTopRight)),
        new(ScreenCorner.TopLeft, Messages.Get(Msg.ChoiceCornerTopLeft)),
    ];

    public static IReadOnlyList<ThemeChoice> ThemeChoices { get; } =
    [
        new(ThemePreference.System, Messages.Get(Msg.ChoiceThemeSystem)),
        new(ThemePreference.Light, Messages.Get(Msg.ChoiceThemeLight)),
        new(ThemePreference.Dark, Messages.Get(Msg.ChoiceThemeDark)),
    ];

    public static IReadOnlyList<FrequencyModeChoice> FrequencyModeChoices => FrequencySetEditor.ModeChoices;

    // The settings

    public int IntervalMinutes { get => _saved.IntervalMinutes; set => Set(IntervalMinutes, value, s => s with { IntervalMinutes = value }); }
    public int MaxConnections { get => _saved.MaxConnections; set => Set(MaxConnections, value, s => s with { MaxConnections = value }); }
    public bool AutoConnectActivePosition { get => _saved.AutoConnectActivePosition; set => Set(AutoConnectActivePosition, value, s => s with { AutoConnectActivePosition = value }); }
    public bool ConnectProfileStations { get => _saved.ConnectProfileStations; set => Set(ConnectProfileStations, value, s => s with { ConnectProfileStations = value }); }
    public bool LaunchVatis { get => _saved.LaunchVatis; set => Set(LaunchVatis, value, s => s with { LaunchVatis = value }); }
    public ApprovalMode Approval { get => _saved.Approval; set => Set(Approval, value, s => s with { Approval = value }); }
    public bool ReviewSound { get => _saved.ReviewSound; set => Set(ReviewSound, value, s => s with { ReviewSound = value }); }
    public ScreenCorner ReviewCorner { get => _saved.ReviewCorner; set => Set(ReviewCorner, value, s => s with { ReviewCorner = value }); }
    public string ReviewScreen { get => _saved.ReviewScreen; set => Set(ReviewScreen, value, s => s with { ReviewScreen = value }); }
    public int ReviewReminderMinutes { get => _saved.ReviewReminderMinutes; set => Set(ReviewReminderMinutes, value, s => s with { ReviewReminderMinutes = value }); }
    public bool StartSyncOnLaunch { get => _saved.StartSyncOnLaunch; set => Set(StartSyncOnLaunch, value, s => s with { StartSyncOnLaunch = value }); }
    public bool StartMinimized { get => _saved.StartMinimized; set => Set(StartMinimized, value, s => s with { StartMinimized = value }); }
    public bool CloseToTray { get => _saved.CloseToTray; set => Set(CloseToTray, value, s => s with { CloseToTray = value }); }

    /// <summary>The detailed record of the vATIS conversation in the log files; it starts or stops at once.</summary>
    public bool DetailedLog
    {
        get => _saved.DetailedLog;
        set
        {
            Set(DetailedLog, value, s => s with { DetailedLog = value });
            if (_activityLog is not null) _activityLog.TraceEnabled = DetailedLog;
        }
    }

    /// <summary>What the user chose: light, dark, or follow Windows. The app applies it as it changes.</summary>
    public ThemePreference Theme
    {
        get => _saved.Theme;
        set
        {
            Set(Theme, value, s => s with { Theme = value });
            OnPropertyChanged(nameof(ThemeSummary));
        }
    }

    /// <summary>Windows starts the app at sign-in. If the registry cannot be changed, the box goes back to what it really is.</summary>
    public bool StartWithWindows
    {
        get => _saved.StartWithWindows;
        set
        {
            if (value == _saved.StartWithWindows) return;
            if (_setStartup(value)) { Update(s => s with { StartWithWindows = value }); return; }
            _log(Messages.Get(Msg.StartupFailed), LogKind.Error);
            Update(s => s with { StartWithWindows = _startupEnabled() });
            OnPropertyChanged(); // the box shows the real state even when nothing changed
        }
    }

    // Shown with the settings, not settings themselves

    /// <summary>The screens to pick from, as connected right now (the settings window is made fresh each time it opens).</summary>
    public IReadOnlyList<ScreenChoice> ScreenChoices => Screens.Choices(ReviewScreen);

    /// <summary>What is showing now (set by the app as Windows or the choice changes). High Contrast overrides the choice.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ThemeSummary), nameof(CanChangeTheme))]
    private ThemeMode _shownTheme = ThemeMode.Light;

    /// <summary>The quick switch next to Settings does nothing under Windows High Contrast, so it is disabled there.</summary>
    public bool CanChangeTheme => ShownTheme != ThemeMode.HighContrast;

    /// <summary>For the quick switch's tooltip and screen reader name.</summary>
    public string ThemeSummary => ShownTheme == ThemeMode.HighContrast
        ? Messages.Get(Msg.ThemeSummaryHighContrast)
        : Messages.Get(Theme != ThemePreference.System ? Msg.ThemeSummary
            : ShownTheme == ThemeMode.Dark ? Msg.ThemeSummaryNowDark : Msg.ThemeSummaryNowLight,
            new { choice = ThemeChoices.First(c => c.Value == Theme).Label });

    /// <summary>"Changes apply the next time you press Start", while the sync runs; set by the main window.</summary>
    [ObservableProperty] private string _applyNote = "";

    // The defaults every airport follows unless it has its own

    public RuleSetEditor DefaultRules { get; }
    public FrequencySetEditor DefaultFrequencies { get; }

    // "Connect only these airports"

    /// <summary>The global list, separate from the airport list on the left.</summary>
    public ObservableCollection<string> ConnectAirports { get; }

    [ObservableProperty] private string _newConnectAirport = "";
    [ObservableProperty] private string? _selectedConnectAirport;

    [RelayCommand]
    private void AddConnectAirport()
    {
        if (Icao.Normalize(NewConnectAirport) is not { } icao)
        {
            _log(Messages.Get(Msg.ConnectInvalidAirport, new { text = NewConnectAirport.Trim() }), LogKind.Warning);
            return;
        }
        if (!ConnectAirports.Contains(icao))
        {
            ConnectAirports.Add(icao);
            Update(s => s with { Airports = [.. ConnectAirports] }, name: null);
        }
        NewConnectAirport = "";
    }

    [RelayCommand]
    private void RemoveConnectAirport()
    {
        if (SelectedConnectAirport is null) return;
        ConnectAirports.Remove(SelectedConnectAirport);
        Update(s => s with { Airports = [.. ConnectAirports] }, name: null);
    }

    [RelayCommand]
    private void OpenRulesFile()
    {
        var path = LocalReplacementStore.DefaultUserFilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path)) File.WriteAllText(path, Messages.Get(Msg.RulesStarterFile));
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Windows often has no program for .toml files; Notepad is always there.
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _log(Messages.Get(Msg.RulesOpenFailed, new { path, reason = ex.Message }), LogKind.Error);
        }
    }

    /// <summary>True the first time only: the caller should tell the user the app is still in the tray.</summary>
    public bool TakeTrayHint()
    {
        if (_saved.TrayHintShown) return false;
        Update(s => s with { TrayHintShown = true }, name: null);
        return true;
    }

    // Saving

    private void Set<T>(T current, T value, Func<AppSettings, AppSettings> change, [CallerMemberName] string name = "")
    {
        if (!EqualityComparer<T>.Default.Equals(current, value)) Update(change, name);
    }

    /// <summary>Applies a change, corrects what is out of range, saves, and tells the window and the app.</summary>
    private void Update(Func<AppSettings, AppSettings> change, [CallerMemberName] string? name = null)
    {
        _saved = change(_saved).Normalized();
        _store.Save(_saved);
        if (name is not null) OnPropertyChanged(name); // shows the corrected value, not the one typed
        Changed?.Invoke();
    }
}
