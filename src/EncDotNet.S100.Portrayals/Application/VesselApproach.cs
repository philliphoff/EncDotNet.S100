using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// One vessel's part in a close approach between two vessels, neither of them
/// own ship: <see cref="VesselPortrayal"/> rings the vessel and draws a
/// dashed line between the two predicted positions. A host gives them with
/// <see cref="VesselPortrayalOptions.Approaches"/>.
/// </summary>
/// <param name="PredictedPosition">Where this vessel is predicted to be at the closest approach.</param>
/// <param name="OtherPredictedPosition">Where the other vessel is predicted to be then.</param>
public sealed record VesselApproach(GeoPosition PredictedPosition, GeoPosition OtherPredictedPosition)
{
    /// <summary>
    /// The text at the middle of the line, such as <c>"0.12 NM · 14:37"</c>,
    /// or <see langword="null"/> when this vessel doesn't draw the line. Give
    /// it to one vessel of the pair, so the line is drawn once.
    /// </summary>
    public string? LinkLabel { get; init; }

    /// <summary>
    /// Whether it's someone else's to watch, such as one in another
    /// operator's sector: drawn in grey rather than the alert colour.
    /// </summary>
    public bool IsSubdued { get; init; }

    /// <summary>
    /// Whether the pair is selected: the vessel's course vector then ends at
    /// <see cref="PredictedPosition"/>, whatever
    /// <see cref="VesselPortrayalOptions.CourseVectorLength"/> asks for.
    /// </summary>
    public bool IsSelected { get; init; }
}

/// <summary>Gives the close approaches a vessel is in with other vessels; empty for none. Called on any thread.</summary>
/// <param name="feature">The vessel.</param>
public delegate IReadOnlyList<VesselApproach> VesselApproachProvider(DynamicFeature feature);
