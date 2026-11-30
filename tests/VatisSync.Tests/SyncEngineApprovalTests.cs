using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>Asking before a runway change is written, and what happens while an airport waits for an answer.</summary>
public class SyncEngineApprovalTests : SyncEngineTestBase
{
    private static DatisEntry Conditions(string icao, string conditions) => new(icao, "combined",
        icao[1..] + " ATIS INFO A 1156Z. 28010KT 10SM CLR. " + conditions +
        " NOTICE TO AIRMEN. TWY C CLSD. ...ADVS YOU HAVE INFO A.",
        Now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss.ffffff"));

    private static Rig ApprovalRig(FakeApprover approver, ApprovalMode mode = ApprovalMode.RunwayChanges) =>
        new(Rig.Fast() with { Approval = mode, Interval = TimeSpan.FromMilliseconds(40) }, approver: approver);

    private static async Task StartedWith(Rig r, string conditions)
    {
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Conditions("KSFO", conditions)];
        r.Engine.Start();
        await WaitIdle(r);
    }

    // An airport with an arrival and a departure station (KSFO_A, KSFO_D), both connected.
    private static DatisEntry ConditionsOf(string icao, string type, string conditions) =>
        Conditions(icao, conditions) with { Type = type };

    private static async Task StartedWithBoth(Rig r, string arrival, string departure)
    {
        r.Vatis.Add("KSFO", "Arrival");
        r.Vatis.Add("KSFO", "Departure");
        r.Datis.Entries = [ConditionsOf("KSFO", "arr", arrival), ConditionsOf("KSFO", "dep", departure)];
        r.Engine.Start();
        await WaitIdle(r);
    }

    private static void BothNow(Rig r, string arrival, string departure) =>
        r.Datis.Entries = [ConditionsOf("KSFO", "arr", arrival), ConditionsOf("KSFO", "dep", departure)];

    private static Task WaitForBoth(Rig r, string text) =>
        WaitFor(() => r.Vatis.StateOf("KSFO_A").Conditions.Contains(text) && r.Vatis.StateOf("KSFO_D").Conditions.Contains(text),
            $"{text} to reach both stations");

    private static bool Desynced(Rig r, string key) => r.Engine.Status.Stations.Single(s => s.Key == K(key)).Desynced;

    private static Task WaitForText(Rig r, string text) =>
        WaitFor(() => r.Vatis.StateOf("KSFO").Conditions.Contains(text), $"{text} to reach vATIS");

    [Fact]
    public async Task Taxiway_change_with_the_same_runways_is_applied_without_asking()
    {
        var approver = new FakeApprover();
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE. TWY B CLSD.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 28R IN USE. TWY D CLSD.")];
        await WaitForText(r, "TWY D CLSD");
        await r.Engine.StopAsync();

        Assert.Empty(approver.Requests);
    }

    [Fact]
    public async Task Runway_change_asks_and_applies_when_approved()
    {
        var approver = new FakeApprover();
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitForText(r, "RWY 10L");
        await r.Engine.StopAsync();

        var request = Assert.Single(approver.Requests);
        Assert.Equal("KSFO", request.Airport);
        var change = Assert.Single(request.Changes);
        Assert.True(change.FlowChanged);
        Assert.Equal(K("KSFO"), change.Station);
        Assert.Contains("28R", change.CurrentFlow.Runways);
        Assert.Contains("10L", change.NewFlow.Runways);
        Assert.Contains("ILS RWY 28R", change.CurrentConditions);
        Assert.Contains("ILS RWY 10L", change.NewConditions);
    }

    [Fact]
    public async Task Declined_change_is_not_written_and_not_asked_again_for_the_same_text()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        await Task.Delay(300); // several more refresh cycles at 40 ms
        Assert.Single(approver.Requests);
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions); // vATIS still has the old flow

        // The real-world ATIS moves again: that is new text, so the controller is asked again.
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 1 IN USE.")];
        await WaitFor(() => approver.Requests.Count == 2, "a second question for new text");
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task Disregard_for_session_never_applies_a_runway_change_and_says_so_in_the_log()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.DisregardForSession);
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 1 IN USE.")]; // new text, but the station is disregarded
        await WaitFor(() => r.Logs.Count(l => l.Contains("change not applied")) == 1, "the log line");
        await Task.Delay(300); // several more refresh cycles at 40 ms
        var desynced = Desynced(r, "KSFO"); // stopping the sync clears it, so read it first
        await r.Engine.StopAsync();

        Assert.Single(approver.Requests);
        Assert.Single(r.Logs, l => l.Contains("change not applied")); // once per new text, not once per refresh
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions); // vATIS still has the old flow
        Assert.True(desynced);
    }

    [Fact]
    public async Task Disregard_for_session_still_applies_changes_that_would_not_have_asked()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.DisregardForSession);
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE. TWY B CLSD.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE. TWY B CLSD.")];
        await WaitFor(() => approver.Requests.Count == 1, "the question");

        // The real world goes back to the flow vATIS has, with a different taxiway closure: no question would be asked.
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 28R IN USE. TWY D CLSD.")];
        await WaitForText(r, "TWY D CLSD");
        await WaitFor(() => !Desynced(r, "KSFO"), "in step again"); // the real world is back to vATIS's runways
        await r.Engine.StopAsync();

        Assert.Single(approver.Requests);
    }

    [Fact]
    public async Task An_airport_with_two_stations_is_asked_once_and_Apply_writes_both()
    {
        var approver = new FakeApprover();
        var r = ApprovalRig(approver);
        await StartedWithBoth(r, "ILS RWY 28R IN USE.", "DEPG RWY 28L.");

        BothNow(r, "ILS RWY 10L IN USE.", "DEPG RWY 10R.");
        await WaitForBoth(r, "RWY 10");
        await r.Engine.StopAsync();

        var request = Assert.Single(approver.Requests);
        Assert.Equal("KSFO", request.Airport);
        Assert.Equal([K("KSFO_A"), K("KSFO_D")], request.Changes.Select(c => c.Station).Order());
    }

    [Fact]
    public async Task Disregard_holds_every_station_of_the_airport_and_marks_them_all_desynced()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        await StartedWithBoth(r, "ILS RWY 28R IN USE.", "DEPG RWY 28L.");

        BothNow(r, "ILS RWY 10L IN USE.", "DEPG RWY 10R.");
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        await WaitFor(() => Desynced(r, "KSFO_A") && Desynced(r, "KSFO_D"), "both stations desynced");
        await Task.Delay(300); // several more refresh cycles at 40 ms
        await r.Engine.StopAsync();

        Assert.Single(approver.Requests);
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO_A").Conditions);
        Assert.Contains("RWY 28L", r.Vatis.StateOf("KSFO_D").Conditions);
    }

    [Fact]
    public async Task A_harmless_change_on_one_station_is_shown_and_held_with_the_airport_when_the_other_needs_approval()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        await StartedWithBoth(r, "ILS RWY 28R IN USE.", "DEPG RWY 28L. TWY B CLSD.");

        // The arrival's runways change; the departure only gets a different taxiway closure.
        BothNow(r, "ILS RWY 10L IN USE.", "DEPG RWY 28L. TWY D CLSD.");
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        await Task.Delay(300);
        var desynced = Desynced(r, "KSFO_D");
        await r.Engine.StopAsync();

        var request = Assert.Single(approver.Requests);
        Assert.Equal([K("KSFO_A"), K("KSFO_D")], request.Changes.Select(c => c.Station)); // both are shown, since both are held
        Assert.True(request.Changes[0].FlowChanged);
        Assert.False(request.Changes[1].FlowChanged);
        Assert.Contains("TWY B CLSD", r.Vatis.StateOf("KSFO_D").Conditions); // and the airport is held as a whole
        Assert.True(desynced);
    }

    [Fact]
    public async Task A_station_that_is_not_connected_is_held_with_its_airport()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        await StartedWithBoth(r, "ILS RWY 28R IN USE.", "DEPG RWY 28L.");
        r.Vatis.Edit("KSFO_D", s => s.Status = "Disconnected");

        BothNow(r, "ILS RWY 10L IN USE.", "DEPG RWY 10R.");
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        await Task.Delay(300);
        await r.Engine.StopAsync();

        Assert.Equal([K("KSFO_A"), K("KSFO_D")], Assert.Single(approver.Requests).Changes.Select(c => c.Station));
        Assert.Contains("RWY 28L", r.Vatis.StateOf("KSFO_D").Conditions); // not connected, but not written either
    }

    [Fact]
    public async Task Disregard_for_session_covers_the_other_station_of_the_airport_too()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.DisregardForSession);
        var r = ApprovalRig(approver);
        await StartedWithBoth(r, "ILS RWY 28R IN USE.", "DEPG RWY 28L.");

        BothNow(r, "ILS RWY 10L IN USE.", "DEPG RWY 10R.");
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        BothNow(r, "ILS RWY 1 IN USE.", "DEPG RWY 1R."); // new text for both, still disregarded
        await Task.Delay(300);
        await r.Engine.StopAsync();

        Assert.Single(approver.Requests); // neither station asked again
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO_A").Conditions);
        Assert.Contains("RWY 28L", r.Vatis.StateOf("KSFO_D").Conditions);
    }

    [Fact]
    public async Task Resync_takes_back_a_disregard_and_asks_again_about_the_same_change()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => approver.Requests.Count == 1, "the first question");
        await WaitFor(() => Desynced(r, "KSFO"), "desynced");

        approver.Decide = _ => ApprovalDecision.Apply;
        r.Engine.Resync("ksfo");
        await WaitFor(() => approver.Requests.Count == 2, "the same change asked again");
        await WaitForText(r, "RWY 10L");
        await WaitFor(() => !Desynced(r, "KSFO"), "in step again");
        await r.Engine.StopAsync();

        Assert.Contains(r.Logs, l => l.Contains("resync requested"));
    }

    [Fact]
    public async Task Resync_un_mutes_an_airport_disregarded_for_the_session()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.DisregardForSession);
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 1 IN USE.")];
        await Task.Delay(300);
        Assert.Single(approver.Requests); // muted: not asked about the new text

        r.Engine.Resync("KSFO");
        await WaitFor(() => approver.Requests.Count == 2, "asked again after Resync");
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task Resync_does_not_wait_for_the_next_refresh()
    {
        var approver = new FakeApprover();
        var r = new Rig(Rig.Fast() with { Approval = ApprovalMode.RunwayChanges, Interval = TimeSpan.FromSeconds(30) }, approver: approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")]; // the next scheduled refresh is 30 s away
        r.Engine.Resync("KSFO");
        await WaitFor(() => approver.Requests.Count == 1, "the question, well before the 30 s refresh", timeoutMs: 3000);
        await r.Engine.StopAsync();
    }

    // ---- a change waiting for review does not stop the sync ----

    private static async Task StartedWithTwo(Rig r, string ksfo, string koak)
    {
        r.Vatis.Add("KSFO");
        r.Vatis.Add("KOAK");
        r.Datis.Entries = [Conditions("KSFO", ksfo), Conditions("KOAK", koak)];
        r.Engine.Start();
        await WaitIdle(r);
    }

    private static bool Awaiting(Rig r, string key) => r.Engine.Status.Stations.Single(s => s.Key == K(key)).AwaitingReview;

    [Fact]
    public async Task An_airport_waiting_for_review_does_not_hold_up_the_others()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = ApprovalRig(approver);
        await StartedWithTwo(r, "ILS RWY 28R IN USE.", "ILS RWY 28R IN USE. TWY B CLSD.");

        // KSFO changes runways and waits; KOAK only has a taxiway change.
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE."), Conditions("KOAK", "ILS RWY 28R IN USE. TWY D CLSD.")];
        await WaitFor(() => r.Vatis.StateOf("KOAK").Conditions.Contains("TWY D CLSD"), "KOAK to be refreshed while KSFO waits");

        Assert.Single(approver.Requests);                                 // asked once, not on every refresh
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions);   // nothing written for the airport waiting
        Assert.True(Awaiting(r, "KSFO"));
        Assert.False(Awaiting(r, "KOAK"));
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task A_second_airport_with_a_runway_change_waits_beside_the_first()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = ApprovalRig(approver);
        await StartedWithTwo(r, "ILS RWY 28R IN USE.", "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE."), Conditions("KOAK", "ILS RWY 10R IN USE.")];
        await WaitFor(() => approver.Requests.Count == 2, "both questions");
        await Task.Delay(200);

        Assert.Equal(["KOAK", "KSFO"], approver.Requests.Select(q => q.Airport).Order());
        Assert.Equal(2, approver.Requests.Count); // still two, however many refreshes passed
        Assert.True(Awaiting(r, "KSFO") && Awaiting(r, "KOAK"));
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task An_answer_given_later_is_applied_at_once_not_at_the_next_refresh()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = new Rig(Rig.Fast() with { Approval = ApprovalMode.RunwayChanges, Interval = TimeSpan.FromSeconds(30) }, approver: approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        r.Engine.Resync("KSFO"); // the next scheduled refresh is 30 s away
        await WaitFor(() => approver.Requests.Count == 1, "the question", timeoutMs: 3000);
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions);

        approver.Block.SetResult(); // the controller answers Apply, a while later
        await WaitFor(() => r.Vatis.StateOf("KSFO").Conditions.Contains("RWY 10L"), "Apply to take effect well before the 30 s refresh", timeoutMs: 3000);
        Assert.False(Awaiting(r, "KSFO"));
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task A_question_is_withdrawn_and_asked_again_when_the_real_world_text_moves_on()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => approver.Requests.Count == 1, "the first question");

        // The real world moves again while the controller has not answered. What they were shown is out of date.
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 1 IN USE.")];
        await WaitFor(() => approver.Requests.Count == 2, "a new question for the new text");
        Assert.Contains("RWY 1 ", approver.Requests[1].Changes[0].NewConditions);
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions);

        // Only the newest question is still open: answering the first one (already withdrawn) changes nothing.
        approver.Block.SetResult();
        await WaitFor(() => r.Vatis.StateOf("KSFO").Conditions.Contains("RWY 1 "), "the newest text to be applied");
        Assert.DoesNotContain("RWY 10L", r.Vatis.StateOf("KSFO").Conditions);
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task A_question_is_withdrawn_when_the_real_world_agrees_with_vatis_again()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => Awaiting(r, "KSFO"), "the airport to wait for review");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 28R IN USE.")]; // back to what vATIS already has
        await WaitFor(() => !Awaiting(r, "KSFO"), "the waiting to end by itself");
        Assert.Single(approver.Requests);
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task Stopping_the_sync_withdraws_every_question()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => Awaiting(r, "KSFO"), "the airport to wait for review");

        await r.Engine.StopAsync();
        Assert.All(r.Engine.Status.Stations, s => Assert.False(s.AwaitingReview));
    }

    [Fact]
    public async Task Stopping_the_sync_clears_the_desynced_status()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => Desynced(r, "KSFO"), "desynced");
        await r.Engine.StopAsync();

        Assert.False(Desynced(r, "KSFO"));
    }

    [Fact]
    public async Task The_diagnostics_say_why_a_change_was_asked_about_held_or_applied()
    {
        var approver = new FakeApprover(_ => ApprovalDecision.Disregard);
        var r = ApprovalRig(approver);
        var diag = new List<string>();
        r.Engine.Diagnostics = m => { lock (diag) diag.Add(m); };
        await StartedWith(r, "ILS RWY 28R IN USE. TWY B CLSD.");

        // A taxiway change: applied without asking, and the trace says it was not a runway change.
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 28R IN USE. TWY D CLSD.")];
        await WaitForText(r, "TWY D CLSD");

        // A runway change: asked, disregarded, then not asked again.
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE. TWY D CLSD.")];
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        await Task.Delay(300);
        await r.Engine.StopAsync();

        List<string> lines; lock (diag) lines = [.. diag];
        Assert.Contains(lines, l => l.StartsWith("sync session starting") && l.Contains("approval RunwayChanges"));
        Assert.Contains(lines, l => l.Contains("real-world D-ATIS fetch succeeded"));
        Assert.Contains(lines, l => l.StartsWith("KSFO: connected") && l.Contains("conditions differ"));
        Assert.Contains(lines, l => l.Contains("no runway change on a connected station") && l.Contains("writing without asking"));
        Assert.Contains(lines, l => l.Contains("runway change, asking the controller"));
        Assert.Contains(lines, l => l.Contains("controller chose Disregard"));
        Assert.Contains(lines, l => l.Contains("already disregarded"));
        Assert.Contains(lines, l => l.StartsWith("KSFO: held, nothing written"));
        Assert.Contains(lines, l => l.StartsWith("KSFO: written"));
        Assert.Contains(lines, l => l.StartsWith("status: Stopped"));
    }

    [Fact]
    public async Task Never_mode_applies_runway_changes_without_asking()
    {
        var approver = new FakeApprover();
        var r = ApprovalRig(approver, ApprovalMode.Never);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitForText(r, "RWY 10L");
        await r.Engine.StopAsync();

        Assert.Empty(approver.Requests);
    }

    [Fact]
    public async Task Startup_pass_never_asks_even_if_vatis_already_shows_a_different_flow()
    {
        var approver = new FakeApprover();
        var r = ApprovalRig(approver);
        r.Vatis.Add("KSFO");
        r.Vatis.Edit("KSFO", s => s.Conditions = "ILS RWY 10L IN USE.");
        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 28R IN USE.")];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Empty(approver.Requests);
        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions);
    }

    [Fact]
    public async Task Stopping_while_waiting_for_an_answer_does_not_hang()
    {
        var approver = new FakeApprover { Block = new TaskCompletionSource() };
        var r = ApprovalRig(approver);
        await StartedWith(r, "ILS RWY 28R IN USE.");

        r.Datis.Entries = [Conditions("KSFO", "ILS RWY 10L IN USE.")];
        await WaitFor(() => approver.Requests.Count == 1, "the question");
        await r.Engine.StopAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains("RWY 28R", r.Vatis.StateOf("KSFO").Conditions); // never applied
    }
}
