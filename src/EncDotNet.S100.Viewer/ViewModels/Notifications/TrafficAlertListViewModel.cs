namespace EncDotNet.S100.Viewer.ViewModels.Notifications;

/// <summary>One vessel in the close approach notification.</summary>
/// <param name="Name">The vessel's name.</param>
/// <param name="Distance">"0.20 NM".</param>
/// <param name="Time">"in 8 min".</param>
internal sealed record TrafficAlertRow(string Name, string Distance, string Time);

/// <summary>The vessels the close approach notification lists when there are several.</summary>
/// <param name="Rows">At most three, soonest first.</param>
/// <param name="MoreText">"+4 more in Vessels", or <see langword="null"/> when all are listed.</param>
internal sealed record TrafficAlertListViewModel(IReadOnlyList<TrafficAlertRow> Rows, string? MoreText)
{
    /// <summary>Whether <see cref="MoreText"/> is shown.</summary>
    public bool HasMore => MoreText is not null;
}
