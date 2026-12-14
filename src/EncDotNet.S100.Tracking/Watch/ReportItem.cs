using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A report the operator expects: a vessel crossed a reporting line, in a
/// direction that reports, and its rule says it must report (design note
/// <c>vts-watch-ux.md</c>, P4).
/// </summary>
/// <remarks>
/// Items are values: the <see cref="ReportingMonitor"/> replaces an item with
/// a new one, of the same <see cref="Id"/>, when its state changes.
/// </remarks>
public sealed record ReportItem
{
    /// <summary>The item's id, unique within its monitor.</summary>
    public required string Id { get; init; }

    /// <summary>The vessel that crossed.</summary>
    public required ReportingVessel Vessel { get; init; }

    /// <summary>The watch area the line belongs to.</summary>
    public required WatchArea Area { get; init; }

    /// <summary>The line crossed, as it was when crossed: its channels and call sign are what to expect.</summary>
    public required ReportingLine Line { get; init; }

    /// <summary>When the vessel crossed, between its two positions in proportion to distance along the step.</summary>
    public required DateTimeOffset CrossedAt { get; init; }

    /// <summary>Where on the line the vessel crossed.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>The vessel's course over the step that crossed, from true north.</summary>
    public required Angle Course { get; init; }

    /// <summary>The side of the line the vessel came from.</summary>
    public required LineSide From { get; init; }

    /// <summary>The sector of <see cref="Area"/> the crossing is in, or <see langword="null"/> when in none.</summary>
    public WatchSector? Sector { get; init; }

    /// <summary>Where the item stands.</summary>
    public required ReportItemState State { get; init; }

    /// <summary>When the item becomes overdue: <see cref="CrossedAt"/> plus the line's <see cref="ReportingLine.OverdueAfter"/>.</summary>
    public DateTimeOffset DueBy => CrossedAt + Line.OverdueAfter;

    /// <summary>When the operator answered, or <see langword="null"/> while it is open.</summary>
    public DateTimeOffset? AnsweredAt { get; init; }

    /// <summary>Whether the item still waits for an answer: <see cref="ReportItemState.Due"/> or <see cref="ReportItemState.Overdue"/>.</summary>
    public bool IsOpen => State is ReportItemState.Due or ReportItemState.Overdue;
}
