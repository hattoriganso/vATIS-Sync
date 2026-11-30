using VatisSync.Core;

namespace VatisSync.Tests;

/// <summary>Status, vATIS going down or restarting mid-run, launching vATIS, and starting and stopping the engine.</summary>
public class SyncEngineLifecycleTests : SyncEngineTestBase
{
    [Fact]
    public async Task Status_reports_stations_and_times()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Vatis.Add("KOAK");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        var status = r.Engine.Status;
        await r.Engine.StopAsync();

        Assert.Equal(SyncPhase.Idle, status.Phase);
        Assert.Equal([K("KOAK"), K("KSFO")], status.Stations.Select(s => s.Key));
        Assert.True(status.Stations.Single(s => s.Key == K("KSFO")).Connected);
        Assert.True(status.Stations.Single(s => s.Key == K("KSFO")).DatisAvailable);
        Assert.False(status.Stations.Single(s => s.Key == K("KOAK")).DatisAvailable);
        Assert.Equal(Now, status.LastSync);
        Assert.Equal(Now + TimeSpan.FromMilliseconds(250), status.NextSync);
    }

    [Fact]
    public async Task Waits_while_vatis_is_down_then_proceeds()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];
        r.Vatis.Down = true;

        r.Engine.Start();
        await WaitFor(() => r.Engine.Status.Phase == SyncPhase.WaitingForVatis, "waiting state");
        Assert.Empty(r.Vatis.AllConfigures());

        r.Vatis.Down = false;
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.NotEmpty(r.Vatis.Configures("KSFO"));
    }

    [Fact]
    public async Task A_problem_is_flagged_as_an_error_and_the_flag_clears_when_syncing_resumes()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];
        r.Vatis.Down = true;

        r.Engine.Start();
        await WaitFor(() => r.Engine.Status.IsError, "an error status while vATIS is down");
        Assert.Equal(SyncPhase.WaitingForVatis, r.Engine.Status.Phase);

        r.Vatis.Down = false;
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.False(r.Engine.Status.IsError);
    }

    [Fact]
    public async Task Redoes_the_initial_pass_after_vatis_restarts_midrun()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(150) });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);

        r.Vatis.Down = true;
        await WaitFor(() => r.Engine.Status.Phase == SyncPhase.WaitingForVatis, "noticing vATIS is gone");
        r.Vatis.Edit("KSFO", s => s.Status = "Disconnected"); // a restarted vATIS starts disconnected
        r.Vatis.Down = false;

        await WaitFor(() => r.Vatis.Connects().Count >= 2, "reconnecting after the restart");
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task A_hiccup_does_not_sync_the_letter_of_a_station_that_is_still_connected()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(40) });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        Assert.Single(r.Vatis.Configures("KSFO"), c => c.Sync); // the letter is set once, after Start

        // vATIS stops answering for a moment but KSFO stays connected; the engine starts over by itself.
        r.Vatis.Down = true;
        await WaitFor(() => r.Engine.Status.Phase == SyncPhase.WaitingForVatis, "noticing vATIS is gone");
        var before = r.Vatis.Configures("KSFO").Count;
        r.Vatis.Down = false;
        await WaitFor(() => r.Vatis.Configures("KSFO").Count >= before + 3, "writing again after the hiccup");
        await r.Engine.StopAsync();

        Assert.Single(r.Vatis.Configures("KSFO"), c => c.Sync); // still only the one from Start
    }

    [Fact]
    public async Task A_station_reconnected_after_vatis_restarts_gets_its_letter_again()
    {
        var r = new Rig(Rig.Fast() with { Interval = TimeSpan.FromMilliseconds(40) });
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);

        r.Vatis.Down = true;
        await WaitFor(() => r.Engine.Status.Phase == SyncPhase.WaitingForVatis, "noticing vATIS is gone");
        r.Vatis.Edit("KSFO", s => s.Status = "Disconnected"); // a restarted vATIS starts disconnected
        r.Vatis.Down = false;

        await WaitFor(() => r.Vatis.Configures("KSFO").Count(c => c.Sync) == 2, "the letter after reconnecting");
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task Launches_vatis_when_asked_and_not_when_disabled()
    {
        var on = new Rig();
        on.Vatis.Add("KSFO");
        on.Engine.Start();
        await WaitIdle(on);
        await on.Engine.StopAsync();
        Assert.Equal(1, on.Launcher.Calls);

        var off = new Rig(Rig.Fast() with { LaunchVatis = false });
        off.Vatis.Add("KSFO");
        off.Engine.Start();
        await WaitIdle(off);
        await off.Engine.StopAsync();
        Assert.Equal(0, off.Launcher.Calls);
    }

    [Fact]
    public async Task A_running_vatis_with_its_letter_fetch_off_gets_a_warning_and_the_sync_goes_on()
    {
        var r = new Rig(launcher: new FakeLauncher(LaunchResult.AlreadyRunningWithoutLetterFetch));
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];
        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        lock (r.Logs) Assert.Contains(r.Logs, l => l.Contains(Messages.Get(Msg.EngineVatisLetterFetchOff)));
        Assert.NotEmpty(r.Vatis.Configures("KSFO"));
    }

    [Fact]
    public async Task Stop_ends_the_run_and_reports_Stopped()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        Assert.True(r.Engine.IsRunning);

        await r.Engine.StopAsync();

        Assert.False(r.Engine.IsRunning);
        Assert.Equal(SyncPhase.Stopped, r.Engine.Status.Phase);
    }

    [Fact]
    public async Task Can_be_started_again_after_stopping()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        r.Engine.Start();
        await WaitIdle(r);
        Assert.True(r.Engine.IsRunning);
        await r.Engine.StopAsync();
    }

    [Fact]
    public async Task Start_while_running_does_not_start_a_second_loop()
    {
        var r = new Rig();
        r.Vatis.Add("KSFO");
        r.Datis.Entries = [Entry("KSFO")];

        r.Engine.Start();
        r.Engine.Start();
        await WaitIdle(r);
        await r.Engine.StopAsync();

        Assert.Equal(1, r.Launcher.Calls);
    }

    [Fact]
    public async Task Stop_before_start_is_harmless()
    {
        var r = new Rig();
        await r.Engine.StopAsync();
        Assert.Equal(SyncPhase.Stopped, r.Engine.Status.Phase);
    }
}
