namespace VatisSync.Core;

/// <summary>
/// The one copy of the real-world D-ATIS feed the app holds, shared by the sync and the Summary so both work from the same
/// download. The sync downloads on every refresh (<see cref="FetchAsync"/>); the Summary reuses a recent download, the
/// sync's included (<see cref="GetAsync"/>).
/// </summary>
public sealed class DatisCache(IDatisSource source, TimeProvider? time = null) : IDatisSource
{
    /// <summary>How long a download is reused, so switching between airports does not download again each time.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

    /// <summary>A failed download is retried sooner than a good one is replaced.</summary>
    public static readonly TimeSpan FailureCacheFor = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DatisFetchResult? _last;
    private DateTimeOffset _fetchedAt;
    private DateTimeOffset _validUntil;

    /// <summary>The sync: always a fresh download, which the Summary then reuses.</summary>
    public async Task<DatisFetchResult> FetchAsync(CancellationToken ct = default) =>
        (await GetAsync(forceRefresh: true, ct).ConfigureAwait(false)).Result;

    /// <summary>The last download while it is recent enough, else a new one.</summary>
    /// <param name="forceRefresh">Download again even if a recent copy is held (Update now).</param>
    public async Task<(DatisFetchResult Result, DateTimeOffset FetchedAt)> GetAsync(bool forceRefresh, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (!forceRefresh && _last is not null && now < _validUntil) return (_last, _fetchedAt);

            var fetch = await source.FetchAsync(ct).ConfigureAwait(false);
            _last = fetch;
            _fetchedAt = now;
            _validUntil = now + (fetch.Succeeded ? CacheFor : FailureCacheFor);
            return (fetch, now);
        }
        finally
        {
            _gate.Release();
        }
    }
}
