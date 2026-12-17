using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// What a <see cref="VesselPortrayal"/> draws besides the vessels themselves.
/// Set it with <see cref="VesselPortrayal.With"/>.
/// </summary>
public sealed record VesselPortrayalOptions
{
    /// <summary>
    /// How far ahead a course vector reaches at the vessel's speed over
    /// ground. <see cref="TimeSpan.Zero"/> draws none. Defaults to 6 minutes.
    /// </summary>
    /// <remarks>
    /// A vessel with a <c>predictedPath</c> draws that instead, as far as its
    /// source predicted it: give the source the same length.
    /// </remarks>
    public TimeSpan CourseVectorLength { get; init; } = TimeSpan.FromMinutes(6);

    /// <summary>Which vessels draw their past track. Defaults to all that carry one.</summary>
    public VesselPastTracks PastTracks { get; init; } = VesselPastTracks.All;

    /// <summary>The selected vessel's <see cref="DynamicFeature.Id"/>, for <see cref="VesselPastTracks.SelectedAndAlerts"/>.</summary>
    public string? SelectedFeatureId { get; init; }

    /// <summary>
    /// Gives the vessels the user marked, such as with tags: each gets a ring
    /// in its mark's colour and the mark's label after its name.
    /// <see langword="null"/> marks none. A new provider redraws every vessel.
    /// </summary>
    public VesselMarkProvider? Marks { get; init; }

    /// <summary>
    /// Gives the close approaches between two vessels, neither of them own
    /// ship, such as a shore watch lists. <see langword="null"/> draws none.
    /// A new provider redraws every vessel.
    /// </summary>
    public VesselApproachProvider? Approaches { get; init; }

    /// <summary>The text of a vessel with a close approach alert.</summary>
    public VesselAlertText AlertText { get; init; } = new();
}
