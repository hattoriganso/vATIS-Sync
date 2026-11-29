using VatisSync.Core;

namespace VatisSync.Tests;

public class ApprovalGateTests
{
    /// <summary>Answers only when the test says so; remembers every question and its token.</summary>
    private sealed class Controller : IUpdateApprover
    {
        public List<(ApprovalRequest Request, CancellationToken Token, TaskCompletionSource<ApprovalDecision> Answer)> Asked { get; } = [];

        public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            var answer = new TaskCompletionSource<ApprovalDecision>();
            ct.Register(() => answer.TrySetCanceled());
            Asked.Add((request, ct, answer));
            return answer.Task;
        }

        public void Answer(ApprovalDecision decision) => Asked[^1].Answer.SetResult(decision);
    }

    private const string Airport = "KSFO";
    private static readonly VatisAtisState Live = new("Connected", "ILS RWY 28R IN USE.", "");
    private static readonly VatisAtisState Offline = new("Disconnected", "ILS RWY 28R IN USE.", "");

    private static FormattedAtis Text(string conditions) => new(conditions, "TWY C CLSD.");

    /// <summary>The runways change on a live station: a question.</summary>
    private static ApprovalComparison RunwayChange(string to = "10L") =>
        ApprovalGate.Compare(Airport, [(K("KSFO"), Live, Text($"ILS RWY {to} IN USE."))]);

    private static ApprovalComparison Nothing => ApprovalGate.Compare(Airport, [(K("KSFO"), Live, Text("ILS RWY 28R IN USE."))]);

    private static (ApprovalGate Gate, Controller Controller, Func<int> Wakes) Rig()
    {
        var controller = new Controller();
        var wakes = 0;
        return (new ApprovalGate(controller, () => Interlocked.Increment(ref wakes)), controller, () => Volatile.Read(ref wakes));
    }

    // ---- comparing ----

    [Fact]
    public void A_runway_change_on_a_live_station_is_a_question()
    {
        var c = RunwayChange();
        Assert.True(c.Asks);
        Assert.True(Assert.Single(c.Request.Changes).FlowChanged);
        Assert.Equal(Airport, c.Request.Airport);
    }

    [Fact]
    public void Other_changes_and_offline_stations_are_shown_but_do_not_ask()
    {
        var c = ApprovalGate.Compare(Airport, [
            (K("KSFO_A"), Live, Text("ILS RWY 28R IN USE. BIRDS.")),  // live, but the runways stay
            (K("KSFO_D"), Offline, Text("ILS RWY 10L IN USE.")),      // runways change, but nothing is live
        ]);
        Assert.False(c.Asks);
        Assert.Equal([K("KSFO_A"), K("KSFO_D")], c.Request.Changes.Select(x => x.Station));
    }

    [Fact]
    public void Stations_with_nothing_live_to_protect_or_no_change_are_left_out()
    {
        var c = ApprovalGate.Compare(Airport, [
            (K("KSFO_A"), new VatisAtisState("Connected", "", ""), Text("ILS RWY 10L IN USE.")), // empty in vATIS
            (K("KSFO_D"), Live, Text(" ILS RWY 28R IN USE. ")),                                 // same, but for spaces
        ]);
        Assert.False(c.Asks);
        Assert.Empty(c.Request.Changes);
    }

    [Fact]
    public void The_same_change_gives_the_same_fingerprint_whatever_the_station_order()
    {
        var arrival = (K("KSFO_A"), Live, Text("ILS RWY 10L IN USE."));
        var departure = (K("KSFO_D"), Live, Text("ILS RWY 10R IN USE."));
        Assert.Equal(ApprovalGate.Compare(Airport, [arrival, departure]).Fingerprint,
            ApprovalGate.Compare(Airport, [departure, arrival]).Fingerprint);
        Assert.NotEqual(RunwayChange("10L").Fingerprint, RunwayChange("10R").Fingerprint);
    }

    // ---- deciding ----

    [Fact]
    public void Nothing_to_approve_writes_without_asking()
    {
        var (gate, controller, _) = Rig();
        var outcome = gate.Decide(Airport, Nothing, default);
        Assert.Equal(ApprovalStep.NoQuestion, outcome.Step);
        Assert.True(outcome.Writes);
        Assert.Empty(controller.Asked);
    }

    [Fact]
    public void A_question_holds_the_airport_until_it_is_answered_and_wakes_the_sync()
    {
        var (gate, controller, wakes) = Rig();
        var first = gate.Decide(Airport, RunwayChange(), default);
        Assert.Equal((ApprovalStep.Waiting, true, false), (first.Step, first.Asked, first.Writes));
        Assert.True(gate.IsWaiting(Airport));

        var again = gate.Decide(Airport, RunwayChange(), default);
        Assert.Equal((ApprovalStep.Waiting, false), (again.Step, again.Asked)); // asked once, not every refresh
        Assert.Single(controller.Asked);

        controller.Answer(ApprovalDecision.Apply);
        SpinWait.SpinUntil(() => wakes() == 1, 1000);
        Assert.Equal(1, wakes());

        var answered = gate.Decide(Airport, RunwayChange(), default);
        Assert.Equal((ApprovalStep.Answered, ApprovalDecision.Apply, true), (answered.Step, answered.Decision, answered.Writes));
        Assert.False(gate.IsWaiting(Airport));
        Assert.False(gate.IsDisregarded(Airport));
    }

    [Fact]
    public void A_disregarded_change_stays_quiet_until_the_text_moves_on()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange("10L"), default);
        controller.Answer(ApprovalDecision.Disregard);
        var answered = gate.Decide(Airport, RunwayChange("10L"), default);
        Assert.Equal((ApprovalStep.Answered, false), (answered.Step, answered.Writes));
        Assert.True(gate.IsDisregarded(Airport));

        Assert.Equal(ApprovalStep.AlreadyDeclined, gate.Decide(Airport, RunwayChange("10L"), default).Step);
        Assert.Single(controller.Asked);

        var moved = gate.Decide(Airport, RunwayChange("10R"), default);
        Assert.Equal((ApprovalStep.Waiting, true), (moved.Step, moved.Asked));
        Assert.True(gate.IsDisregarded(Airport)); // vATIS is still behind while the new question waits
    }

    [Fact]
    public void Agreeing_again_clears_the_disregard_and_withdraws_the_question()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange("10L"), default);
        controller.Answer(ApprovalDecision.Disregard);
        gate.Decide(Airport, RunwayChange("10L"), default);
        gate.Decide(Airport, RunwayChange("10R"), default); // a new question waits

        Assert.Equal(ApprovalStep.NoQuestion, gate.Decide(Airport, Nothing, default).Step);
        Assert.False(gate.IsDisregarded(Airport));
        Assert.False(gate.IsWaiting(Airport));
        Assert.True(controller.Asked[^1].Token.IsCancellationRequested);
    }

    [Fact]
    public void A_question_that_is_out_of_date_is_withdrawn_and_asked_afresh()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange("10L"), default);
        var moved = gate.Decide(Airport, RunwayChange("10R"), default);

        Assert.Equal((ApprovalStep.Waiting, true, true), (moved.Step, moved.Asked, moved.Outdated));
        Assert.Equal(2, controller.Asked.Count);
        Assert.True(controller.Asked[0].Token.IsCancellationRequested);
        Assert.False(controller.Asked[1].Token.IsCancellationRequested);
    }

    [Fact]
    public void A_question_whose_answer_was_cancelled_is_asked_again()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange(), default);
        controller.Asked[0].Answer.SetCanceled();

        var again = gate.Decide(Airport, RunwayChange(), default);
        Assert.Equal((ApprovalStep.Waiting, true, false), (again.Step, again.Asked, again.Outdated));
        Assert.Equal(2, controller.Asked.Count);
    }

    [Fact]
    public void Disregard_for_the_session_holds_every_change_and_reports_each_new_text_once()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange("10L"), default);
        controller.Answer(ApprovalDecision.DisregardForSession);
        gate.Decide(Airport, RunwayChange("10L"), default);

        var same = gate.Decide(Airport, RunwayChange("10L"), default);
        Assert.Equal((ApprovalStep.Muted, false, false), (same.Step, same.NewText, same.Writes));

        var moved = gate.Decide(Airport, RunwayChange("10R"), default);
        Assert.Equal((ApprovalStep.Muted, true), (moved.Step, moved.NewText));
        var repeat = gate.Decide(Airport, RunwayChange("10R"), default);
        Assert.Equal((ApprovalStep.Muted, false), (repeat.Step, repeat.NewText));
        Assert.Single(controller.Asked); // never asked again
    }

    [Fact]
    public void Resync_takes_back_a_disregard_including_for_the_session()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange("10L"), default);
        controller.Answer(ApprovalDecision.DisregardForSession);
        gate.Decide(Airport, RunwayChange("10L"), default);

        gate.Resync(Airport);
        Assert.False(gate.IsDisregarded(Airport));
        var asked = gate.Decide(Airport, RunwayChange("10L"), default);
        Assert.Equal((ApprovalStep.Waiting, true), (asked.Step, asked.Asked));
    }

    [Fact]
    public void Start_and_stop_forget_everything_and_withdraw_waiting_questions()
    {
        var (gate, controller, _) = Rig();
        gate.Decide("KOAK", RunwayChange("10L"), default);
        controller.Answer(ApprovalDecision.DisregardForSession);
        gate.Decide("KOAK", RunwayChange("10L"), default);
        gate.Decide(Airport, RunwayChange("10L"), default);

        gate.Reset();

        Assert.False(gate.IsDisregarded("KOAK"));
        Assert.False(gate.IsWaiting(Airport));
        Assert.True(controller.Asked[^1].Token.IsCancellationRequested);
        Assert.Equal(ApprovalStep.Waiting, gate.Decide("KOAK", RunwayChange("10L"), default).Step); // asked afresh
    }

    [Fact]
    public void Withdraw_cancels_the_question_but_keeps_the_disregard()
    {
        var (gate, controller, _) = Rig();
        gate.Decide(Airport, RunwayChange("10L"), default);
        controller.Answer(ApprovalDecision.Disregard);
        gate.Decide(Airport, RunwayChange("10L"), default);
        gate.Decide(Airport, RunwayChange("10R"), default);

        gate.Withdraw(Airport);
        Assert.False(gate.IsWaiting(Airport));
        Assert.True(gate.IsDisregarded(Airport));
        Assert.True(controller.Asked[^1].Token.IsCancellationRequested);
    }
}
