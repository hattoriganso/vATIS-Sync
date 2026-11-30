using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>The fake vATIS, D-ATIS feed and approver the sync engine tests run against, and the helpers they share.</summary>
public abstract class SyncEngineTestBase
{
    // ---- fakes ----

    protected sealed record ConfigureCall(string Id, string Conditions, string Notams, bool Sync);

    protected sealed class StationState
    {
        public string Status = "Disconnected";
        public string Conditions = "";
        public string Notams = "";
    }

    /// <summary>A tiny in-memory vATIS: remembers what was configured, connected and disconnected.</summary>
    protected sealed class FakeVatis : IVatisClient
    {
        private readonly object _l = new();
        private readonly Dictionary<string, StationState> _states = [];
        private readonly List<ConfigureCall> _configures = [];
        private readonly List<string> _connects = [], _disconnects = [];

        public List<VatisStation> Stations { get; } = [];
        public Dictionary<string, List<KeyValuePair<string, string>>> Contractions { get; } = [];
        public bool Down { get; set; }
        public bool ReplyToConnect { get; set; } = true;

        public void Add(string name, string atisType = "Combined", string status = "Disconnected", string preset = "D-ATIS")
        {
            var s = new VatisStation("id-" + name + atisType, name, atisType, [preset]);
            lock (_l) { Stations.Add(s); _states[s.Id] = new StationState { Status = status }; }
        }

        public string IdOf(string key) => Stations.Single(s => s.Key == K(key)).Id;
        public void Edit(string key, Action<StationState> change) { lock (_l) change(_states[IdOf(key)]); }
        public StationState StateOf(string key) { lock (_l) return _states[IdOf(key)]; }
        public List<ConfigureCall> Configures(string key) { lock (_l) return _configures.Where(c => c.Id == IdOf(key)).ToList(); }
        public List<ConfigureCall> AllConfigures() { lock (_l) return [.. _configures]; }
        public List<string> Connects() { lock (_l) return [.. _connects]; }
        public List<string> Disconnects() { lock (_l) return [.. _disconnects]; }

        private void Check() { if (Down) throw new VatisUnavailableException("down"); }

        public Task<bool> WaitUntilReadyAsync(TimeSpan limit, CancellationToken ct = default) => Task.FromResult(!Down);

        public Task<IReadOnlyList<VatisStation>> GetStationsAsync(CancellationToken ct = default)
        {
            Check();
            lock (_l) return Task.FromResult<IReadOnlyList<VatisStation>>([.. Stations]);
        }

        public Task<VatisAtisState> GetAtisAsync(string stationId, CancellationToken ct = default)
        {
            Check();
            lock (_l)
            {
                var s = _states[stationId];
                return Task.FromResult(new VatisAtisState(s.Status, s.Conditions, s.Notams));
            }
        }

        public Task<IReadOnlyList<KeyValuePair<string, string>>> GetContractionsAsync(StationKey station, CancellationToken ct = default)
        {
            Check();
            lock (_l)
                return Task.FromResult<IReadOnlyList<KeyValuePair<string, string>>>(
                    Contractions.TryGetValue(station.ToString(), out var c) ? [.. c] : []);
        }

        public Task ConfigureAtisAsync(string id, string conditions, string notams, bool sync, CancellationToken ct = default)
        {
            Check();
            lock (_l)
            {
                _configures.Add(new(id, conditions, notams, sync));
                _states[id].Conditions = conditions;
                _states[id].Notams = notams;
            }
            return Task.CompletedTask;
        }

        public Task<bool> ConnectAtisAsync(string id, CancellationToken ct = default)
        {
            Check();
            lock (_l) { _connects.Add(Stations.Single(s => s.Id == id).Key.ToString()!); _states[id].Status = "Connected"; }
            return Task.FromResult(ReplyToConnect);
        }

        public Task DisconnectAtisAsync(string id, CancellationToken ct = default)
        {
            Check();
            lock (_l) { _disconnects.Add(Stations.Single(s => s.Id == id).Key.ToString()!); _states[id].Status = "Disconnected"; }
            return Task.CompletedTask;
        }
    }

    protected sealed class FakeDatis : IDatisSource
    {
        public volatile IReadOnlyList<DatisEntry> Entries = [];
        public Task<DatisFetchResult> FetchAsync(CancellationToken ct = default) =>
            Task.FromResult(new DatisFetchResult(Entries, false, null));
    }

    protected sealed class FakePosition(CrcPosition? pos) : IActivePositionProvider
    {
        public CrcPosition? GetActivePosition() => pos;
    }

    protected sealed class FakeLauncher(LaunchResult result = LaunchResult.AlreadyRunning) : IVatisLauncher
    {
        public int Calls;
        public LaunchResult EnsureRunning() { Calls++; return result; }
    }

    protected sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // ---- scaffolding ----

    protected static readonly DateTimeOffset Now = new(2026, 11, 7, 18, 0, 0, TimeSpan.Zero);

    protected static DatisEntry Entry(string icao, string type = "combined") => new(icao, type,
        icao[1..] + " ATIS INFO A 1156Z. 28010KT 10SM CLR. ILS RWY 28R IN USE. TWY B CLSD. " +
        "NOTICE TO AIRMEN. TWY C CLSD. ...ADVS YOU HAVE INFO A.",
        Now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));

    protected sealed class FakeApprover(Func<ApprovalRequest, ApprovalDecision>? decide = null) : IUpdateApprover
    {
        private readonly object _l = new();
        private readonly List<ApprovalRequest> _requests = [];

        public Func<ApprovalRequest, ApprovalDecision> Decide { get; set; } = decide ?? (_ => ApprovalDecision.Apply);
        public TaskCompletionSource? Block { get; set; }
        public List<ApprovalRequest> Requests { get { lock (_l) return [.. _requests]; } }

        public async Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            lock (_l) _requests.Add(request);
            if (Block is { } b) await b.Task.WaitAsync(ct);
            return Decide(request);
        }
    }

    protected sealed class Rig
    {
        public FakeVatis Vatis { get; } = new();
        public FakeDatis Datis { get; } = new();
        public FakeLauncher Launcher { get; }
        public SyncEngine Engine { get; }
        public List<string> Logs { get; } = [];

        public Rig(SyncOptions? options = null, CrcPosition? position = null, IUpdateApprover? approver = null,
            IReplacementSource? replacements = null, DateTimeOffset? now = null, FakeLauncher? launcher = null)
        {
            options ??= Fast();
            Launcher = launcher ?? new();
            Engine = new SyncEngine(Vatis, Datis, replacements ?? new NoReplacements(), new FakePosition(position),
                Launcher, options, new FixedTime(now ?? Now), approver);
            Engine.Log += m => { lock (Logs) Logs.Add(m); };
        }

        public static SyncOptions Fast() => new()
        {
            // Connecting requires a selection (or a followed position), so most tests select all their airports.
            Airports = ["KSFO", "KOAK", "KSJC", "KATL"],
            Interval = TimeSpan.FromMilliseconds(250),
            PostConnectDelay = TimeSpan.Zero,
            RetryDelay = TimeSpan.FromMilliseconds(30),
            StartupTimeout = TimeSpan.FromSeconds(1),
        };
    }

    protected static async Task WaitFor(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Timed out waiting for: " + what);
            await Task.Delay(5);
        }
    }

    protected static Task WaitIdle(Rig r) => WaitFor(() => r.Engine.Status.Phase == SyncPhase.Idle, "engine idle");
}
