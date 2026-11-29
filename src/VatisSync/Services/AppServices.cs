using VatisSync.Core;

namespace VatisSync.Services;

/// <summary>
/// The real services the app runs on, built once at startup and handed to the window's view model: one HTTP client, one
/// copy of the real-world D-ATIS feed shared by the sync and the Summary, and one store for the user's rules.
/// </summary>
public sealed class AppServices
{
    private readonly Action<string>? _trace;

    /// <param name="log">Where the activity log is kept; without it nothing is traced to disk.</param>
    public AppServices(ActivityLog? log = null)
    {
        _trace = log is null ? null : log.Trace;

        // One HttpClient for the life of the app (recommended; avoids socket exhaustion).
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"VatisSync/{AppVersion.Number} (+https://github.com/hattoriganso/vATIS-Sync)");

        Replacements = new LocalReplacementStore(LocalReplacementStore.DefaultUserFilePath);
        Datis = new DatisCache(new DatisFetcher(http));
        Preview = new DatisPreviewBuilder(Datis, Replacements);
    }

    public LocalReplacementStore Replacements { get; }

    /// <summary>The real-world D-ATIS: the sync downloads on every refresh, the Summary reuses a recent download.</summary>
    public DatisCache Datis { get; }

    /// <summary>Builds what an airport's ATIS would be, without touching vATIS (the Summary tab).</summary>
    public DatisPreviewBuilder Preview { get; }

    /// <summary>
    /// Asks the running vATIS for the stations of the profile that is open. Read-only: it does not start vATIS
    /// and changes nothing in it. Throws <see cref="VatisUnavailableException"/> if vATIS cannot be reached.
    /// </summary>
    public Task<IReadOnlyList<VatisStation>> GetProfileStationsAsync(CancellationToken ct) =>
        new VatisClient(new WebSocketVatisSocketFactory(), _trace).GetStationsAsync(ct);

    public SyncEngine CreateEngine(SyncOptions options, IUpdateApprover? approver = null) => new(
        new VatisClient(new WebSocketVatisSocketFactory(), _trace),
        Datis,
        Replacements,
        new CrcPositionResolver(),
        new VatisLauncher(),
        options,
        approver: approver)
    {
        Diagnostics = _trace,
    };
}
