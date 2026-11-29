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
        { Station(available: true), StationState.NotStarted },                   // text exists, nothing written yet
        { Station(), StationState.OfflineNoDatis },
        { Station(written: true), StationState.OfflineNoDatis },                 // "not available" was written
        { Station(available: true, written: true), StationState.Offline },
        { Station(connected: true, available: true), StationState.Live },
        { Station(connected: true, available: true, written: true), StationState.Live },
        { Station(connected: true), StationState.LiveNoDatis },
        { Station(connected: true, available: true, desynced: true), StationState.Disregarded },
        { Station(desynced: true), StationState.Disregarded },                   // offline, but vATIS is still behind
        { Station(connected: true, desynced: true), StationState.Disregarded },  // outranks no D-ATIS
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
        Assert.Equal(StationState.NotStarted, StationStates.Worst([]));
        Assert.Equal(StationState.Offline, StationStates.Worst([StationState.OfflineNoDatis, StationState.Offline]));
        Assert.Equal(StationState.Live, StationStates.Worst([StationState.Offline, StationState.Live, StationState.NotStarted]));
        Assert.Equal(StationState.LiveNoDatis, StationStates.Worst([StationState.Live, StationState.LiveNoDatis]));
        Assert.Equal(StationState.Review, StationStates.Worst([StationState.Disregarded, StationState.Review, StationState.Live]));
    }

    [Theory]
    [InlineData(StationState.NotStarted, false)]
    [InlineData(StationState.OfflineNoDatis, false)] // nothing is live, so it stays grey
    [InlineData(StationState.Offline, false)]
    [InlineData(StationState.Live, false)]
    [InlineData(StationState.LiveNoDatis, true)]
    [InlineData(StationState.Disregarded, true)]
    [InlineData(StationState.Review, true)]
    public void Only_the_states_that_need_a_look_are_amber(StationState state, bool amber) =>
        Assert.Equal(amber, state.NeedsAttention());

    [Fact]
    public void Every_state_has_its_words()
    {
        foreach (var state in Enum.GetValues<StationState>())
        {
            Assert.False(string.IsNullOrWhiteSpace(StationStateText.Airport(state, notInProfile: false)), state.ToString());
            Assert.Equal(Messages.Get(Msg.AirportNotInProfile), StationStateText.Airport(state, notInProfile: true));
            Assert.Null(StationStateText.AirportTip(state, notInProfile: true)); // that tooltip is on the airport's name
            Assert.False(string.IsNullOrWhiteSpace(StationStateText.Summary(Station(), "")), state.ToString());
        }
        Assert.Equal(Messages.Get(Msg.AirportNoDatis), StationStateText.Airport(StationState.OfflineNoDatis, false));
        Assert.Equal(Messages.Get(Msg.AirportNoDatis), StationStateText.Airport(StationState.LiveNoDatis, false));
        Assert.Equal("", StationStateText.Row(StationState.Offline));
        Assert.Equal("", StationStateText.Row(StationState.NotStarted));
    }

    [Fact]
    public void The_summary_line_says_the_same_as_the_list()
    {
        string Line(StationStatus s) => StationStateText.Summary(s, "12:00:00");
        Assert.Equal(Messages.Get(Msg.SummaryStatusLive), Line(Station(connected: true, available: true)));
        Assert.Equal(Messages.Get(Msg.SummaryStatusOffline, new { time = "12:00:00" }), Line(Station(available: true, written: true)));
        Assert.Equal(Messages.Get(Msg.SummaryStatusReview), Line(Station(connected: true, available: true, review: true)));
        Assert.Equal(Messages.Get(Msg.SummaryStatusDisregarded), Line(Station(connected: true, available: true, desynced: true)));
        Assert.Equal(Messages.Get(Msg.SummaryStatusLiveNoDatis), Line(Station(connected: true)));
        Assert.Equal(Messages.Get(Msg.SummaryStatusOfflineNoDatis), Line(Station()));
        Assert.Equal(Messages.Get(Msg.SummaryStatusNotStarted), StationStateText.Summary(null, ""));
    }
}
