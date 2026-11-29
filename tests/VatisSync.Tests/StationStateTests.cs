using VatisSync.Core;

namespace VatisSync.Tests;

public class StationStateTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private static StationStatus Station(bool connected = false, bool available = false, bool written = false,
        bool desynced = false, bool review = false) =>
        new(K("KSFO"), connected, available, written ? At : null) { Desynced = desynced, AwaitingReview = review };

    public static TheoryData<StationStatus, StationState> Cases => new()
    {
        { Station(), StationState.Ready },
        { Station(available: true), StationState.Ready },                        // text exists, nothing written yet
        { Station(written: true), StationState.Ready },                          // written, but "not available" was written
        { Station(available: true, written: true), StationState.Synced },
        { Station(connected: true, available: true), StationState.Connected },
        { Station(connected: true, available: true, written: true), StationState.Connected },
        { Station(connected: true), StationState.NoDatis },
        { Station(connected: true, available: true, desynced: true), StationState.Desynced },
        { Station(desynced: true), StationState.Desynced },                      // offline, but vATIS is still behind
        { Station(connected: true, desynced: true), StationState.Desynced },     // outranks no D-ATIS
        { Station(connected: true, available: true, review: true), StationState.Review },
        { Station(connected: true, desynced: true, review: true), StationState.Review }, // outranks everything
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_flags_give_one_state(StationStatus station, StationState expected) =>
        Assert.Equal(expected, station.State);

    [Fact]
    public void An_airport_is_as_bad_as_its_worst_station()
    {
        Assert.Equal(StationState.Ready, StationStates.Worst([]));
        Assert.Equal(StationState.Connected, StationStates.Worst([StationState.Synced, StationState.Connected, StationState.Ready]));
        Assert.Equal(StationState.NoDatis, StationStates.Worst([StationState.Connected, StationState.NoDatis]));
        Assert.Equal(StationState.Review, StationStates.Worst([StationState.Desynced, StationState.Review, StationState.Connected]));
    }

    [Theory]
    [InlineData(StationState.Ready, false)]
    [InlineData(StationState.Synced, false)]
    [InlineData(StationState.Connected, false)]
    [InlineData(StationState.NoDatis, true)]
    [InlineData(StationState.Desynced, true)]
    [InlineData(StationState.Review, true)]
    public void Only_the_states_that_need_a_look_are_amber(StationState state, bool amber) =>
        Assert.Equal(amber, state.NeedsAttention());

    [Fact]
    public void Every_state_has_its_words()
    {
        foreach (var state in Enum.GetValues<StationState>())
        {
            Assert.False(string.IsNullOrWhiteSpace(StationStateText.Airport(state, stale: false)), state.ToString());
            Assert.Equal(StationStateText.Airport(StationState.Ready, stale: true), StationStateText.Airport(state, stale: true));
            Assert.Null(StationStateText.AirportTip(state, stale: true)); // a stale airport's tooltip is on its name
            Assert.Equal(state.NeedsAttention(), StationStateText.AirportTip(state, stale: false) is not null);
            Assert.Equal(state >= StationState.Connected, StationStateText.Row(state).Length > 0);
        }
    }

    [Fact]
    public void The_summary_line_says_where_the_station_stands()
    {
        Assert.Equal(Messages.Get(Msg.SummaryStatusConnected), StationStateText.Summary(Station(connected: true, available: true), "12:00:00"));
        Assert.Equal(Messages.Get(Msg.SummaryStatusSynced, new { time = "12:00:00" }),
            StationStateText.Summary(Station(available: true, written: true), "12:00:00"));
        Assert.Equal(Messages.Get(Msg.SummaryStatusReady), StationStateText.Summary(Station(), ""));
        Assert.Equal(Messages.Get(Msg.SummaryStatusReady), StationStateText.Summary(null, ""));
    }
}
