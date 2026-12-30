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

    /// <summary>
    /// The time between the ticks across a course vector, each where the
    /// vessel will be after that much more time (ECDIS vector time marks,
    /// IEC 62388). <see langword="null"/>, the default, picks the shortest of
    /// 1, 2, 5, 10, 15, 30 and 60 minutes that puts at most ten ticks on the
    /// vector: a tick a minute on a 6-minute vector. <see cref="TimeSpan.Zero"/>
    /// draws none.
    /// </summary>
    public TimeSpan? CourseVectorTickInterval { get; init; }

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

    /// <summary>
    /// Selects which vessels stand out on the map, such as the active managed
    /// fleet. When set, non-own-ship, non-alerting vessels for which this
    /// returns <see langword="false"/> are drawn dimmed with their non-alert
    /// labels suppressed. <see langword="null"/> draws every vessel normally.
    /// </summary>
    public Func<DynamicFeature, bool>? Emphasize { get; init; }

    /// <summary>
    /// Feature identifiers whose past tracks are drawn even when
    /// <see cref="PastTracks"/> is <see cref="VesselPastTracks.SelectedAndAlerts"/>,
    /// such as bound vessels of an active managed fleet.
    /// </summary>
    public IReadOnlySet<string>? ExtraTrackFeatureIds { get; init; }

    /// <summary>
    /// The clock that the age beside a silent vessel is taken at. Defaults to
    /// the system's; give it the clock of the source when that has its own, such
    /// as a replay's.
    /// </summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>The text of a vessel with a close approach alert.</summary>
    public VesselAlertText AlertText { get; init; } = new();
}
