namespace VatisSync.Core;

/// <summary>What a refresh would change at one airport, and whether that needs the controller.</summary>
/// <param name="Asks">A connected station's runways or approaches would change.</param>
/// <param name="Fingerprint">The new text of every changing station: the same change gives the same fingerprint.</param>
public sealed record ApprovalComparison(bool Asks, ApprovalRequest Request, string Fingerprint);

public enum ApprovalStep
{
    /// <summary>Nothing needs approval: write.</summary>
    NoQuestion,

    /// <summary>The airport is disregarded for the session: hold.</summary>
    Muted,

    /// <summary>This exact change was disregarded before: hold, quietly.</summary>
    AlreadyDeclined,

    /// <summary>The question is waiting for the controller: hold.</summary>
    Waiting,

    /// <summary>The controller answered: write if they chose Apply, else hold.</summary>
    Answered,
}

/// <param name="Asked">The question was put to the controller just now.</param>
/// <param name="Outdated">A question already waiting was withdrawn first, because the real-world text moved on.</param>
/// <param name="NewText">For <see cref="ApprovalStep.Muted"/>: this text has not been noted before.</param>
public sealed record ApprovalOutcome(ApprovalStep Step, bool Asked = false, bool Outdated = false, bool NewText = false,
    ApprovalDecision? Decision = null)
{
    public bool Writes => Step == ApprovalStep.NoQuestion || Decision == ApprovalDecision.Apply;
}

/// <summary>
/// What the sync remembers about each airport's approvals during a session: the change the controller disregarded, whether
/// they disregarded the airport for the session, and the question waiting for them. One record per airport, so the three
/// can never disagree. The sync does not wait for answers: <paramref name="answered"/> is called when one arrives.
/// </summary>
public sealed class ApprovalGate(IUpdateApprover? approver, Action answered)
{
    private sealed record Question(string Fingerprint, CancellationTokenSource Cts, Task<ApprovalDecision> Answer);

    private sealed class Airport
    {
        public string? Declined;
        public bool Muted;
        public Question? Pending;
    }

    private readonly Dictionary<string, Airport> _airports = [];

    /// <summary>
    /// Compares what vATIS has with what would be written, station by station, in station order. A station counts only
    /// if it has text and the text changes; only a connected station's runway change makes it a question, but every
    /// changing station is shown, since the airport is applied or held as a whole.
    /// </summary>
    public static ApprovalComparison Compare(
        string airport, IEnumerable<(StationKey Station, VatisAtisState State, FormattedAtis Text)> stations)
    {
        var asks = false;
        var changes = new List<StationChange>();
        var fingerprints = new List<string>();
        foreach (var (station, state, text) in stations.OrderBy(s => s.Station))
        {
            var current = state.AirportConditions.Trim();
            var updated = text.AirportConditions.Trim();
            if (current.Length == 0 || current == updated) continue; // nothing live to protect / nothing changes

            var flowChanged = FlowAnalyzer.FlowChanged(current, updated);
            if (state.IsConnected && flowChanged) asks = true;

            changes.Add(new StationChange(station, current, updated, flowChanged,
                FlowAnalyzer.Analyze(current), FlowAnalyzer.Analyze(updated)));
            fingerprints.Add(station + "|" + updated + "|" + text.Notams.Trim());
        }
        return new ApprovalComparison(asks, new ApprovalRequest(airport, changes), string.Join("\n", fingerprints));
    }

    /// <summary>Decides one airport's refresh: write it, or hold it and why. Asks the controller when it has to.</summary>
    public ApprovalOutcome Decide(string airport, ApprovalComparison comparison, CancellationToken ct)
    {
        var a = For(airport);
        var fingerprint = comparison.Fingerprint;

        if (!comparison.Asks)
        {
            Withdraw(a); // the real world no longer differs in a way that needs a decision
            a.Declined = null; // nothing needs approval, or vATIS and the real world agree again
            return new ApprovalOutcome(ApprovalStep.NoQuestion);
        }

        // Disregarded for the session: not applied, but each new text is reported once so the controller is never
        // unaware that vATIS has fallen behind.
        if (a.Muted)
        {
            Withdraw(a);
            var newText = a.Declined != fingerprint;
            a.Declined = fingerprint;
            return new ApprovalOutcome(ApprovalStep.Muted, NewText: newText);
        }

        if (a.Declined == fingerprint)
        {
            Withdraw(a);
            return new ApprovalOutcome(ApprovalStep.AlreadyDeclined);
        }

        // A question already waiting is out of date once the real-world text moves on; one whose answer was cancelled
        // is asked again.
        var outdated = false;
        if (a.Pending is { } pending)
        {
            if (pending.Fingerprint != fingerprint) { Withdraw(a); outdated = true; }
            else if (pending.Answer.IsCanceled) { pending.Cts.Dispose(); a.Pending = null; }
        }

        var asked = false;
        if (a.Pending is null)
        {
            var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            a.Pending = new Question(fingerprint, cts, approver!.RequestAsync(comparison.Request, cts.Token));
            _ = a.Pending.Answer.ContinueWith(_ => answered(), TaskScheduler.Default);
            asked = true;
        }

        var question = a.Pending;
        if (!question.Answer.IsCompleted) return new ApprovalOutcome(ApprovalStep.Waiting, asked, outdated);

        a.Pending = null;
        question.Cts.Dispose();
        var decision = question.Answer.Result;
        if (decision == ApprovalDecision.Apply) a.Declined = null;
        else
        {
            a.Declined = fingerprint;
            if (decision == ApprovalDecision.DisregardForSession) a.Muted = true;
        }
        return new ApprovalOutcome(ApprovalStep.Answered, asked, outdated, Decision: decision);
    }

    /// <summary>A change the controller disregarded is still waiting, so vATIS differs from the real-world ATIS.</summary>
    public bool IsDisregarded(string airport) => _airports.TryGetValue(airport, out var a) && a.Declined is not null;

    /// <summary>A question about the airport is waiting for the controller.</summary>
    public bool IsWaiting(string airport) => _airports.TryGetValue(airport, out var a) && a.Pending is not null;

    /// <summary>Withdraws the question about an airport, if one is waiting (approval is off, so it will not be asked).</summary>
    public void Withdraw(string airport)
    {
        if (_airports.TryGetValue(airport, out var a)) Withdraw(a);
    }

    /// <summary>Resync: takes back the controller's Disregard, including for the session, so the airport is checked afresh.</summary>
    public void Resync(string airport)
    {
        if (!_airports.TryGetValue(airport, out var a)) return;
        a.Declined = null;
        a.Muted = false;
    }

    /// <summary>Start and Stop: nothing disregarded carries over, and every waiting question is withdrawn.</summary>
    public void Reset()
    {
        foreach (var a in _airports.Values) Withdraw(a);
        _airports.Clear();
    }

    private Airport For(string airport)
    {
        if (!_airports.TryGetValue(airport, out var a)) _airports[airport] = a = new Airport();
        return a;
    }

    private static void Withdraw(Airport a)
    {
        if (a.Pending is not { } pending) return;
        a.Pending = null;
        pending.Cts.Cancel();
        pending.Cts.Dispose();
    }
}
