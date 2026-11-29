namespace VatisSync.Core;

/// <summary>
/// Where a station stands, as the controller sees it. Ordered by how much it matters: an airport shows the highest state
/// among its stations, so a station that needs a look is never hidden behind one that is fine.
/// </summary>
public enum StationState
{
    /// <summary>In the profile, nothing written yet.</summary>
    Ready,

    /// <summary>The real-world text has been written into vATIS, but the ATIS is not connected.</summary>
    Synced,

    /// <summary>Connected: the ATIS is live, with the real-world text.</summary>
    Connected,

    /// <summary>Connected, but there is no current real-world D-ATIS to put in it.</summary>
    NoDatis,

    /// <summary>The controller disregarded a change, so vATIS differs from the real-world ATIS.</summary>
    Desynced,

    /// <summary>A runway change is waiting for the controller; nothing has been written for this airport.</summary>
    Review,
}

public static class StationStates
{
    /// <summary>The states shown in amber: live, but not what the real world says.</summary>
    public static bool NeedsAttention(this StationState state) => state >= StationState.NoDatis;

    /// <summary>An airport is as bad as its worst station; one with no stations is Ready.</summary>
    public static StationState Worst(IEnumerable<StationState> states) => states.DefaultIfEmpty(StationState.Ready).Max();
}

/// <summary>The words for each <see cref="StationState"/>, wherever the window shows one.</summary>
public static class StationStateText
{
    /// <summary>The status word under an airport in the list.</summary>
    public static string Airport(StationState state, bool stale) => Messages.Get(stale ? Msg.AirportStale : state switch
    {
        StationState.Review => Msg.AirportReview,
        StationState.Desynced => Msg.AirportDesynced,
        StationState.NoDatis => Msg.AirportNoDatis,
        StationState.Connected => Msg.AirportConnected,
        StationState.Synced => Msg.AirportSynced,
        _ => Msg.AirportReady,
    });

    /// <summary>The tooltip on that word, or null when the word says it all (a stale airport's is on its name: <see cref="StaleTip"/>).</summary>
    public static string? AirportTip(StationState state, bool stale) => stale ? null : state switch
    {
        StationState.Review => Messages.Get(Msg.AirportReviewTip),
        StationState.Desynced => Messages.Get(Msg.AirportDesyncedTip),
        StationState.NoDatis => Messages.Get(Msg.AirportNoDatisTip),
        _ => null,
    };

    /// <summary>The tooltip on the name of an airport that is no longer in the vATIS profile.</summary>
    public static string StaleTip => Messages.Get(Msg.AirportStaleTip);

    /// <summary>The D-ATIS column of the stations table; empty when there is nothing to say.</summary>
    public static string Row(StationState state) => state switch
    {
        StationState.Review => Messages.Get(Msg.StationReview),
        StationState.Desynced => Messages.Get(Msg.StationDesynced),
        StationState.NoDatis => Messages.Get(Msg.StationNoDatis),
        StationState.Connected => Messages.Get(Msg.StationLive),
        _ => "",
    };

    /// <summary>The tooltip on that column, or null.</summary>
    public static string? RowTip(StationState state) => state switch
    {
        StationState.Review => Messages.Get(Msg.StationReviewTip),
        StationState.Desynced => Messages.Get(Msg.StationDesyncedTip),
        _ => null,
    };

    /// <summary>The Connection column of the stations table.</summary>
    public static string Connection(bool connected) => Messages.Get(connected ? Msg.StationConnected : Msg.StationNotConnected);

    /// <summary>The line under a station's name on the Summary tab.</summary>
    /// <param name="writtenAt">When the text was written, as shown ("12:04:31").</param>
    public static string Summary(StationStatus? station, string writtenAt) => station switch
    {
        { Connected: true } => Messages.Get(Msg.SummaryStatusConnected),
        { Written: true } => Messages.Get(Msg.SummaryStatusSynced, new { time = writtenAt }),
        _ => Messages.Get(Msg.SummaryStatusReady),
    };
}
