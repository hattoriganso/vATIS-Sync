using System.Collections;
using System.Reflection;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

namespace VatisSync.Core;

/// <summary>A message the app can show: its name in Messages.resx and the placeholders its text may use.</summary>
public sealed record MessageKey(string Id, params string[] Placeholders);

/// <summary>
/// The messages the app shows to the user, by name. The texts themselves are in <c>Messages/Messages.resx</c>, not in code,
/// so they can be read and reworded in one place. A test checks that every key here has a text and that no text uses a
/// placeholder the code does not provide.
/// </summary>
public static class Msg
{
    // Reading the airports from the vATIS profile
    public static readonly MessageKey DiscoverySearching = new("discovery.searching");
    public static readonly MessageKey DiscoverySearchingAgain = new("discovery.searching-again");
    public static readonly MessageKey DiscoveryWaiting = new("discovery.waiting", "seconds");
    public static readonly MessageKey DiscoveryWaitingBar = new("discovery.waiting-bar", "seconds");
    public static readonly MessageKey DiscoveryTryingBar = new("discovery.trying-bar");
    public static readonly MessageKey DiscoveryFound = new("discovery.found");
    public static readonly MessageKey DiscoveryAttemptFailed = new("discovery.attempt-failed", "problem", "attempt", "seconds");
    public static readonly MessageKey DiscoveryProblem = new("discovery.problem");
    public static readonly MessageKey DiscoveryRead = new("discovery.read", "count", "new");
    public static readonly MessageKey DiscoveryReadAfterFailures = new("discovery.read-after-failures", "count", "new", "failed");
    public static readonly MessageKey DiscoveryNoPreset = new("discovery.no-preset", "count", "stations");
    public static readonly MessageKey DiscoveryEmpty = new("discovery.empty");
    public static readonly MessageKey DiscoveryAdded = new("discovery.added", "count");
    public static readonly MessageKey DiscoveryStale = new("discovery.stale", "count");
    public static readonly MessageKey DiscoveryMatches = new("discovery.matches");

    // The Summary tab
    public static readonly MessageKey SummaryLoading = new("summary.loading");
    public static readonly MessageKey SummaryNoStations = new("summary.no-stations");
    public static readonly MessageKey SummaryNoData = new("summary.no-data", "station");
    public static readonly MessageKey SummaryTooOld = new("summary.too-old", "station");
    public static readonly MessageKey SummaryFetchFailedCached = new("summary.fetch-failed-cached", "reason");
    public static readonly MessageKey SummaryFetchFailed = new("summary.fetch-failed", "reason");
    public static readonly MessageKey SummarySource = new("summary.source", "letter", "age");
    public static readonly MessageKey SummarySourceNoLetter = new("summary.source-no-letter", "age");
    public static readonly MessageKey SummaryAgeNow = new("summary.age-now");
    public static readonly MessageKey SummaryAgeMinutes = new("summary.age-minutes", "count");
    public static readonly MessageKey SummaryAgeHours = new("summary.age-hours", "count");
    public static readonly MessageKey SummaryStatusReview = new("summary.status-review");
    public static readonly MessageKey SummaryStatusDisregarded = new("summary.status-disregarded");
    public static readonly MessageKey SummaryStatusLiveNoDatis = new("summary.status-live-no-datis");
    public static readonly MessageKey SummaryStatusLive = new("summary.status-live");
    public static readonly MessageKey SummaryStatusOffline = new("summary.status-offline", "time");
    public static readonly MessageKey SummaryStatusOfflineNoDatis = new("summary.status-offline-no-datis");
    public static readonly MessageKey SummaryStatusNotStarted = new("summary.status-not-started");
    public static readonly MessageKey SummaryNote = new("summary.note");
    public static readonly MessageKey SummaryNothing = new("summary.nothing");
    public static readonly MessageKey SummaryFrequencyNotListed = new("summary.frequency-not-listed", "position", "frequency");
    public static readonly MessageKey SummaryListedFrequencyUnusable = new("summary.listed-frequency-unusable", "problem");

    // Why a frequency in an airport's file cannot be used
    public static readonly MessageKey FrequencyMissing = new("frequency.missing");
    public static readonly MessageKey FrequencyNotAFrequency = new("frequency.not-a-frequency", "value");
    public static readonly MessageKey FrequencyOutOfBand = new("frequency.out-of-band", "value");
    public static readonly MessageKey FrequencyNotAChannel = new("frequency.not-a-channel", "value");

    // The status word under each airport in the list
    public static readonly MessageKey AirportNotStarted = new("airport.not-started");
    public static readonly MessageKey AirportOffline = new("airport.offline");
    public static readonly MessageKey AirportNotInProfile = new("airport.not-in-profile");
    public static readonly MessageKey AirportNotInProfileTip = new("airport.not-in-profile-tip");
    public static readonly MessageKey AirportDisregardedTip = new("airport.disregarded-tip");
    public static readonly MessageKey AirportLiveNoDatisTip = new("airport.live-no-datis-tip");
    public static readonly MessageKey AirportOfflineNoDatisTip = new("airport.offline-no-datis-tip");

    // The stations table on the Overview
    public static readonly MessageKey StationConnected = new("station.connected");
    public static readonly MessageKey StationNotConnected = new("station.not-connected");
    // The words for a station's state, the same in the airport list, the stations table and their tooltips
    public static readonly MessageKey StateLive = new("state.live");
    public static readonly MessageKey StateNoDatis = new("state.no-datis");
    public static readonly MessageKey StateDisregarded = new("state.disregarded");
    public static readonly MessageKey StateReview = new("state.review");
    public static readonly MessageKey StateReviewTip = new("state.review-tip");
    public static readonly MessageKey StationDisregardedTip = new("station.disregarded-tip");

    // Status line
    public static readonly MessageKey StatusStoppedHeadline = new("status.stopped.headline");
    public static readonly MessageKey StatusStoppedDetail = new("status.stopped.detail");
    public static readonly MessageKey StatusStartingHeadline = new("status.starting.headline");
    public static readonly MessageKey StatusStartingDetail = new("status.starting.detail");
    public static readonly MessageKey StatusWaitingHeadline = new("status.waiting.headline");
    public static readonly MessageKey StatusWaitingDetail = new("status.waiting.detail");
    public static readonly MessageKey StatusSyncingHeadline = new("status.syncing.headline");
    public static readonly MessageKey StatusSyncingDetail = new("status.syncing.detail");
    public static readonly MessageKey StatusIdleHeadline = new("status.idle.headline");
    public static readonly MessageKey StatusIdleDetail = new("status.idle.detail");

    // The sync engine
    public static readonly MessageKey EngineStarting = new("engine.starting");
    public static readonly MessageKey EngineWaiting = new("engine.waiting");
    public static readonly MessageKey EngineLoading = new("engine.loading");
    public static readonly MessageKey EngineRefreshing = new("engine.refreshing");
    public static readonly MessageKey EngineUnreachable = new("engine.unreachable");
    public static readonly MessageKey EngineUnreachableLog = new("engine.unreachable-log", "reason");
    public static readonly MessageKey EngineUnexpected = new("engine.unexpected");
    public static readonly MessageKey EngineUnexpectedLog = new("engine.unexpected-log", "error");
    public static readonly MessageKey EngineVatisNotFound = new("engine.vatis-not-found");
    public static readonly MessageKey EngineVatisLetterFetchOff = new("engine.vatis-letter-fetch-off");
    public static readonly MessageKey EngineDatisFailedCached = new("engine.datis-failed-cached", "reason");
    public static readonly MessageKey EngineDatisFailedNone = new("engine.datis-failed-none", "reason");
    public static readonly MessageKey EngineReviewWaiting = new("engine.review-waiting", "station", "summary");
    public static readonly MessageKey EngineApprovalKept = new("engine.approval-kept", "station", "summary");
    public static readonly MessageKey EngineApprovalApplied = new("engine.approval-applied", "station", "summary");
    public static readonly MessageKey LogFolderOpenFailed = new("log.folder-open-failed", "path", "reason");
    public static readonly MessageKey EngineResync = new("engine.resync", "station");
    public static readonly MessageKey EngineDisregardedForSession = new("engine.disregarded-for-session", "station", "summary");
    public static readonly MessageKey EngineConnected = new("engine.connected", "station");
    public static readonly MessageKey EngineDisconnectedLimit = new("engine.disconnected-limit", "station", "limit");
    public static readonly MessageKey EngineKeepingDeletions = new("engine.keeping-deletions", "count", "station");

    // Settings, rules and the app itself
    public static readonly MessageKey SettingsReadFailed = new("settings.read-failed", "path", "reason");
    public static readonly MessageKey SettingsSaveFailed = new("settings.save-failed", "path", "reason");
    public static readonly MessageKey RulesInvalidFile = new("rules.invalid-file", "path");
    public static readonly MessageKey RulesReadFailed = new("rules.read-failed", "path", "reason");
    public static readonly MessageKey RulesOpenFailed = new("rules.open-failed", "path", "reason");
    public static readonly MessageKey AirportFileOpenFailed = new("airports.open-failed", "icao", "path", "reason");
    public static readonly MessageKey SettingsApplyNextStart = new("settings.apply-next-start");
    public static readonly MessageKey AirportsReadFailed = new("airports.read-failed", "icao", "path", "reason");
    public static readonly MessageKey AirportsSaveFailed = new("airports.save-failed", "icao", "path", "reason");
    public static readonly MessageKey AirportsFolderFailed = new("airports.folder-failed", "path", "reason");
    public static readonly MessageKey StartupFailed = new("startup.failed");
    public static readonly MessageKey ConnectInvalidAirport = new("connect.invalid-airport", "text");
    public static readonly MessageKey AppUnexpected = new("app.unexpected", "path");
    public static readonly MessageKey AppUnexpectedNoFile = new("app.unexpected-no-file");
    public static readonly MessageKey AppUnexpectedLog = new("app.unexpected-log", "type", "message");
    public static readonly MessageKey RulesStarterFile = new("rules.starter-file");
    public static readonly MessageKey NoticesMore = new("notices.more", "count");

    // The tray
    public static readonly MessageKey TrayOpen = new("tray.open");
    public static readonly MessageKey TrayReview = new("tray.review");
    public static readonly MessageKey TrayStartStop = new("tray.start-stop");
    public static readonly MessageKey TrayExit = new("tray.exit");
    public static readonly MessageKey TrayStillRunningTitle = new("tray.still-running-title");
    public static readonly MessageKey TrayStillRunning = new("tray.still-running");

    // The review window
    public static readonly MessageKey ApprovalTitle = new("approval.title", "airport");
    public static readonly MessageKey ApprovalHeadline = new("approval.headline", "airport");
    public static readonly MessageKey ApprovalDisregardSession = new("approval.disregard-session", "airport");
    public static readonly MessageKey ApprovalHint = new("approval.hint", "airport");
    public static readonly MessageKey ApprovalNow = new("approval.now");
    public static readonly MessageKey ApprovalNew = new("approval.new");
    public static readonly MessageKey ApprovalChanges = new("approval.changes");

    // What changed
    public static readonly MessageKey ChangeRunways = new("change.runways", "from", "to");
    public static readonly MessageKey ChangeApproaches = new("change.approaches", "from", "to");
    public static readonly MessageKey ChangeNone = new("change.none");
    public static readonly MessageKey ChangeTextOnly = new("change.text-only");
    public static readonly MessageKey ReviewStripSeveral = new("review.strip-several", "count");

    // Choices in Settings
    public static readonly MessageKey ChoiceCornerBottomRight = new("choice.corner-bottom-right");
    public static readonly MessageKey ChoiceCornerBottomLeft = new("choice.corner-bottom-left");
    public static readonly MessageKey ChoiceCornerTopRight = new("choice.corner-top-right");
    public static readonly MessageKey ChoiceCornerTopLeft = new("choice.corner-top-left");
    public static readonly MessageKey ChoiceThemeSystem = new("choice.theme-system");
    public static readonly MessageKey ChoiceThemeLight = new("choice.theme-light");
    public static readonly MessageKey ChoiceThemeDark = new("choice.theme-dark");
    public static readonly MessageKey ChoiceFrequencyKeep = new("choice.frequency-keep");
    public static readonly MessageKey ChoiceFrequencyRemove = new("choice.frequency-remove");
    public static readonly MessageKey ChoiceFrequencyReplace = new("choice.frequency-replace", "entry");
    public static readonly MessageKey ChoiceFrequencyNotListed = new("choice.frequency-not-listed", "frequency");
    public static readonly MessageKey ChoiceFrequencyReplaceHeading = new("choice.frequency-replace-heading");
    public static readonly MessageKey ChoiceFrequencyListed = new("choice.frequency-listed", "name", "frequency", "login");
    public static readonly MessageKey ChoiceFrequencyListedNamed = new("choice.frequency-listed-named", "name", "frequency");
    public static readonly MessageKey ChoiceFrequencyListedLogin = new("choice.frequency-listed-login", "frequency", "login");
    public static readonly MessageKey ChoiceFrequencyNotListedShort = new("choice.frequency-not-listed-short", "frequency");

    // Positions
    public static readonly MessageKey PositionClearanceDelivery = new("position.clearance-delivery");
    public static readonly MessageKey PositionGround = new("position.ground");
    public static readonly MessageKey PositionTower = new("position.tower");
    public static readonly MessageKey PositionDeparture = new("position.departure");
    public static readonly MessageKey PositionApproach = new("position.approach");
    public static readonly MessageKey PositionRamp = new("position.ramp");
    public static readonly MessageKey PositionMetering = new("position.metering");
    public static readonly MessageKey PositionHelicopter = new("position.helicopter");
    public static readonly MessageKey PositionOther = new("position.other");

    // Screens
    public static readonly MessageKey ScreenMain = new("screen.main");
    public static readonly MessageKey ScreenNumbered = new("screen.numbered", "number", "width", "height");
    public static readonly MessageKey ScreenNumberedMain = new("screen.numbered-main", "number", "width", "height");
    public static readonly MessageKey ScreenMissing = new("screen.missing");

    // The window
    public static readonly MessageKey WindowOverview = new("window.overview");
    public static readonly MessageKey WindowStart = new("window.start");
    public static readonly MessageKey WindowStop = new("window.stop");
    public static readonly MessageKey WindowNever = new("window.never");
    public static readonly MessageKey DiscoveryRetry = new("discovery.retry");
    public static readonly MessageKey DiscoveryRefresh = new("discovery.refresh");
    public static readonly MessageKey ThemeSummary = new("theme.summary", "choice");
    public static readonly MessageKey ThemeSummaryNowDark = new("theme.summary-now-dark", "choice");
    public static readonly MessageKey ThemeSummaryNowLight = new("theme.summary-now-light", "choice");
    public static readonly MessageKey ThemeSummaryHighContrast = new("theme.summary-high-contrast");

    // Why atis.info could not be used
    public static readonly MessageKey DatisHttp = new("datis.http", "status");
    public static readonly MessageKey DatisTooBig = new("datis.too-big", "mb");
    public static readonly MessageKey DatisTimeout = new("datis.timeout");
    public static readonly MessageKey DatisUnreachable = new("datis.unreachable", "reason");
    public static readonly MessageKey DatisApiError = new("datis.api-error", "error");
    public static readonly MessageKey DatisUnexpected = new("datis.unexpected");
    public static readonly MessageKey DatisUnreadable = new("datis.unreadable", "reason");

    /// <summary>Every key above (used by the test that checks them against the file).</summary>
    public static IReadOnlyList<MessageKey> All { get; } = typeof(Msg)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(MessageKey))
        .Select(f => (MessageKey)f.GetValue(null)!)
        .ToList();
}

/// <summary>Looks up and fills in the texts in <c>Messages/Messages.resx</c>.</summary>
public static class Messages
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Texts = new(Load);

    // {name} or {name?one|many}
    private static readonly Regex Placeholder = new(@"\{(?<name>[A-Za-z][A-Za-z0-9]*)(?:\?(?<one>[^|}]*)\|(?<many>[^}]*))?\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// The message with its placeholders filled in from the properties of <paramref name="values"/>, for example
    /// <c>Messages.Get(Msg.DiscoveryWaiting, new { seconds = 14 })</c>. A key with no text gives the key itself, so a gap
    /// is visible rather than blank.
    /// </summary>
    public static string Get(MessageKey key, object? values = null) =>
        Fill(Texts.Value.TryGetValue(key.Id, out var text) ? text : key.Id, values);

    /// <summary>The raw texts, by key (for tests and for tooling).</summary>
    public static IReadOnlyDictionary<string, string> Raw => Texts.Value;

    /// <summary>The placeholder names a text uses.</summary>
    public static IEnumerable<string> PlaceholdersIn(string text) =>
        Placeholder.Matches(text).Select(m => m.Groups["name"].Value).Distinct();

    public static string Fill(string text, object? values)
    {
        if (values is null) return text;
        var props = values as IReadOnlyDictionary<string, object?>
            ?? values.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(values));
        return Placeholder.Replace(text, m =>
        {
            if (!props.TryGetValue(m.Groups["name"].Value, out var value)) return m.Value; // leave it visible
            if (m.Groups["one"].Success)
                return IsOne(value) ? m.Groups["one"].Value : m.Groups["many"].Value;
            return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        });
    }

    private static bool IsOne(object? value) => value switch
    {
        int i => i == 1,
        long l => l == 1,
        double d => d == 1,
        decimal m => m == 1,
        string s => s == "1",
        _ => false,
    };

    private static IReadOnlyDictionary<string, string> Load()
    {
        var resources = new ResourceManager("VatisSync.Core.Messages.Messages", typeof(Messages).Assembly);
        var set = resources.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true)!;
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => e.Value as string ?? "");
    }
}
