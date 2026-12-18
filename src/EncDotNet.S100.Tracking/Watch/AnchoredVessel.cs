using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>A vessel at anchor in a watch area, as an <see cref="AnchorWatch"/> finds it at one moment.</summary>
public sealed record AnchoredVessel
{
    /// <summary>The vessel's last report.</summary>
    public required AnchorWatchVessel Report { get; init; }

    /// <summary>The vessel's id.</summary>
    public TargetId Id => Report.Vessel.Id;

    /// <summary>
    /// The watch areas it's in, each with its sector, in the watch's order; at
    /// least one. By its anchor position or, when it's dragging, by its own
    /// position. A dragging vessel outside every area stays in those it
    /// anchored in.
    /// </summary>
    public required IReadOnlyList<WatchLocation> Locations { get; init; }

    /// <summary>
    /// Where it was when it began to report At anchor or to stay slow. It
    /// stands for where the anchor lies, which AIS doesn't send.
    /// </summary>
    public required GeoPosition AnchorPosition { get; init; }

    /// <summary>When it began. A vessel first heard at anchor has been there longer.</summary>
    public required DateTimeOffset AnchoredAt { get; init; }

    /// <summary>The radius of its swing circle around <see cref="AnchorPosition"/>.</summary>
    public required Length SwingRadius { get; init; }

    /// <summary>Whether the operator set the radius (<see cref="AnchorWatch.SetSwingRadius"/>).</summary>
    public bool IsSwingRadiusSet { get; init; }

    /// <summary>How far it is from <see cref="AnchorPosition"/>.</summary>
    public required Length DistanceFromAnchor { get; init; }

    /// <summary>How far outside its swing circle it is, or <see langword="null"/> when it's inside.</summary>
    public Length? OutsideBy => DistanceFromAnchor > SwingRadius
        ? Length.FromMetres(DistanceFromAnchor.TotalMetres - SwingRadius.TotalMetres)
        : null;

    /// <summary>When it left its swing circle, if it's dragging; otherwise <see langword="null"/>.</summary>
    public DateTimeOffset? DraggingSince { get; init; }

    /// <summary>Whether it's dragging: outside its swing circle for long enough.</summary>
    public bool IsDragging => DraggingSince is not null;

    /// <summary>The charted anchorage it's in, or <see langword="null"/>.</summary>
    public AnchorGround? Anchorage { get; init; }

    /// <summary>
    /// Whether it's outside every charted anchorage although the charts have
    /// one in its watch areas.
    /// </summary>
    public bool IsOutsideAnchorage { get; init; }

    /// <summary>
    /// The fairway or traffic separation scheme part it's anchored in, or
    /// <see langword="null"/>. A vessel in an anchorage isn't in one, though
    /// the two overlap on the chart.
    /// </summary>
    public AnchorGround? Fairway { get; init; }
}
