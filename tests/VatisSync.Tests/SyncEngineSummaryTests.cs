using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>The Summary shows exactly what the sync writes.</summary>
public class SyncEngineSummaryTests : SyncEngineTestBase
{
    private sealed class FixedReplacements(Dictionary<string, ReplacementRules> rules) : IReplacementSource
    {
        public Task<IReadOnlyDictionary<string, ReplacementRules>> GetAsync(IEnumerable<string> airports, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, ReplacementRules>>(rules);
    }

    [Theory]
    [MemberData(nameof(Captures.Files), MemberType = typeof(Captures))]
    public async Task The_summary_shows_exactly_what_the_sync_writes(string capture)
    {
        var entries = Captures.Load(capture);
        var now = Captures.NowFor(entries);
        var stations = entries.Select(Captures.Station).Distinct().Take(12).ToList();
        var first = stations[0].Icao;

        // Defaults with a rule switched off and a frequency removed, one airport with its own settings, one with its own rules.
        var options = Rig.Fast() with
        {
            Airports = [],
            DisabledRules = ["flight-service-pointers"],
            Frequencies = new Dictionary<FrequencyRole, FrequencySetting> { [FrequencyRole.Ground] = new(FrequencyMode.Remove) },
            PerAirport = new Dictionary<string, AirportRules>
            {
                [first] = new([], new Dictionary<FrequencyRole, FrequencySetting> { [FrequencyRole.Tower] = new(FrequencyMode.Override, "118.5") }),
            },
        };
        var replacements = new FixedReplacements(new() { [first] = [new("RWY", "RUNWAY")], [stations[^1].Icao] = [new("CLSD", "CLOSED")] });

        var r = new Rig(options, replacements: replacements, now: now);
        foreach (var key in stations)
            r.Vatis.Add(key.Icao, key.VatisAtisType ?? "Combined");
        r.Datis.Entries = entries;
        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        var preview = new DatisPreviewBuilder(new DatisCache(new FixedDatis(entries), new FixedTime(now)), replacements, new FixedTime(now));
        foreach (var airport in stations.GroupBy(k => k.Icao))
        {
            var shown = await preview.BuildAsync(airport.ToList(), options.RulesFor(airport.Key));
            foreach (var card in shown.Stations)
            {
                var written = r.Vatis.Configures(card.Station.ToString())[^1];
                if (!card.Available)
                {
                    Assert.Equal(FormattedAtis.NotAvailable, written.Conditions);
                    continue;
                }
                Assert.Equal(written.Conditions, card.Conditions);
                Assert.Equal(written.Notams, card.Notams);
            }
        }
    }

    private sealed class FixedDatis(IReadOnlyList<DatisEntry> entries) : IDatisSource
    {
        public Task<DatisFetchResult> FetchAsync(CancellationToken ct = default) =>
            Task.FromResult(new DatisFetchResult(entries, false, null));
    }
}
