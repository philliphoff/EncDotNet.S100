namespace EncDotNet.S100.Viewer.ViewModels.Notifications;

/// <summary>One alert row in the coalesced fleet alert notification (#2223).</summary>
/// <param name="VesselName">The vessel's display name or durable key.</param>
/// <param name="Title">Short localized headline for the alert kind.</param>
/// <param name="Summary">Human-readable summary of the alert condition.</param>
/// <param name="IsCritical">Whether the alert severity is <see cref="Tracking.Fleet.FleetAlertSeverity.Critical"/>.</param>
internal sealed record FleetAlertRow(
    string VesselName,
    string Title,
    string Summary,
    bool IsCritical);

/// <summary>The fleet alerts listed inside the coalesced notification when several are active (#2223).</summary>
/// <param name="Rows">At most three alerts, worst severity first.</param>
/// <param name="MoreText">"+2 more in Vessels", or <see langword="null"/> when all are listed.</param>
internal sealed record FleetAlertListViewModel(
    IReadOnlyList<FleetAlertRow> Rows,
    string? MoreText)
{
    /// <summary>Whether <see cref="MoreText"/> is shown.</summary>
    public bool HasMore => MoreText is not null;
}
