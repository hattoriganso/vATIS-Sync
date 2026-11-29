namespace VatisSync.Core;

/// <summary>
/// Where a station stands, as the controller sees it. Ordered by how much it matters: an airport shows the highest state
/// among its stations, so a station that needs a look is never hidden behind one that is fine.
/// </summary>
public enum StationState
{
    /// <summary>The sync has not written anything into it yet.</summary>
    NotStarted,

    /// <summary>Not connected, and there is no current real-world D-ATIS for it. Nothing is live, so nothing is wrong.</summary>
    OfflineNoDatis,

    /// <summary>The real-world text has been written into vATIS, but the ATIS is not connected.</summary>
    Offline,

    /// <summary>Connected: the ATIS is live, with the real-world text.</summary>
    Live,

    /// <summary>Connected, but there is no current real-world D-ATIS to put in it.</summary>
    LiveNoDatis,

    /// <summary>The controller disregarded a change, so vATIS differs from the real-world ATIS.</summary>
    Disregarded,

    /// <summary>A runway change is waiting for the controller; nothing has been written for this airport.</summary>
    Review,
}

public static class StationStates
{
    /// <summary>The states shown in amber: live, but not what the real world says.</summary>
    public static bool NeedsAttention(this StationState state) => state >= StationState.LiveNoDatis;

    /// <summary>An airport is as bad as its worst station; one with no stations has not been started.</summary>
    public static StationState Worst(IEnumerable<StationState> states) => states.DefaultIfEmpty(StationState.NotStarted).Max();
}

/// <summary>The words for each <see cref="StationState"/>, wherever the window shows one.</summary>
public static class StationStateText
{
    /// <summary>The status word under an airport in the list. Not being in the profile outranks every state.</summary>
    public static string Airport(StationState state, bool notInProfile) => Messages.Get(notInProfile ? Msg.AirportNotInProfile : state switch
    {
        StationState.Review => Msg.AirportReview,
        StationState.Disregarded => Msg.AirportDisregarded,
        StationState.LiveNoDatis or StationState.OfflineNoDatis => Msg.AirportNoDatis,
        StationState.Live => Msg.AirportLive,
        StationState.Offline => Msg.AirportOffline,
        _ => Msg.AirportNotStarted,
    });

    /// <summary>The tooltip on that word, or null when the word says it all (for an airport not in the profile it is on its name: <see cref="NotInProfileTip"/>).</summary>
    public static string? AirportTip(StationState state, bool notInProfile) => notInProfile ? null : state switch
    {
        StationState.Review => Messages.Get(Msg.AirportReviewTip),
        StationState.Disregarded => Messages.Get(Msg.AirportDisregardedTip),
        StationState.LiveNoDatis => Messages.Get(Msg.AirportLiveNoDatisTip),
        StationState.OfflineNoDatis => Messages.Get(Msg.AirportOfflineNoDatisTip),
        _ => null,
    };

    /// <summary>The tooltip on the name of an airport that is no longer in the vATIS profile.</summary>
    public static string NotInProfileTip => Messages.Get(Msg.AirportNotInProfileTip);

    /// <summary>The D-ATIS column of the stations table; empty when there is nothing to say.</summary>
    public static string Row(StationState state) => state switch
    {
        StationState.Review => Messages.Get(Msg.StationReview),
        StationState.Disregarded => Messages.Get(Msg.StationDisregarded),
        StationState.LiveNoDatis or StationState.OfflineNoDatis => Messages.Get(Msg.StationNoDatis),
        StationState.Live => Messages.Get(Msg.StationLive),
        _ => "",
    };

    /// <summary>The tooltip on that column, or null.</summary>
    public static string? RowTip(StationState state) => state switch
    {
        StationState.Review => Messages.Get(Msg.StationReviewTip),
        StationState.Disregarded => Messages.Get(Msg.StationDisregardedTip),
        _ => null,
    };

    /// <summary>The Connection column of the stations table.</summary>
    public static string Connection(bool connected) => Messages.Get(connected ? Msg.StationConnected : Msg.StationNotConnected);

    /// <summary>The line under a station's name on the Summary tab: the same state as the list, in a sentence.</summary>
    /// <param name="writtenAt">When the text was written, as shown ("12:04:31").</param>
    public static string Summary(StationStatus? station, string writtenAt) => (station?.State ?? StationState.NotStarted) switch
    {
        StationState.Review => Messages.Get(Msg.SummaryStatusReview),
        StationState.Disregarded => Messages.Get(Msg.SummaryStatusDisregarded),
        StationState.LiveNoDatis => Messages.Get(Msg.SummaryStatusLiveNoDatis),
        StationState.Live => Messages.Get(Msg.SummaryStatusLive),
        StationState.Offline => Messages.Get(Msg.SummaryStatusOffline, new { time = writtenAt }),
        StationState.OfflineNoDatis => Messages.Get(Msg.SummaryStatusOfflineNoDatis),
        _ => Messages.Get(Msg.SummaryStatusNotStarted),
    };
}
