using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>When an <see cref="AnchorWatch"/> takes a vessel to be anchored, under way or dragging.</summary>
public sealed record AnchorWatchOptions
{
    /// <summary>The defaults of the design note <c>vts-watch-ux.md</c>, P5.</summary>
    public static AnchorWatchOptions Default { get; } = new();

    /// <summary>The speed a stopped vessel stays under. Defaults to 0.5 kn.</summary>
    public Speed SlowSpeed { get; init; } = Speed.FromKnots(0.5);

    /// <summary>How long a vessel that doesn't report At anchor must stay slow to count as anchored. Defaults to 5 minutes.</summary>
    public TimeSpan SlowFor { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How long an anchored vessel that doesn't report At anchor may be faster and still count as slow. Defaults to 1 minute.</summary>
    public TimeSpan FasterFor { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The speed from which a vessel is under way whatever it reports, since
    /// many leave At anchor on after weighing. Defaults to 4 kn, faster than
    /// vessels drag.
    /// </summary>
    public Speed UnderWaySpeed { get; init; } = Speed.FromKnots(4);

    /// <summary>What's added to a vessel's length for the radius of its swing circle. Defaults to 0.1 NM.</summary>
    public Length ScopeAllowance { get; init; } = Length.FromNauticalMiles(0.1);

    /// <summary>
    /// How long a vessel must be outside its swing circle to be dragging, and
    /// back inside it to have stopped. Defaults to 1 minute.
    /// </summary>
    public TimeSpan DragFor { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How far from a berth a stopped vessel still lies at it. Defaults to 100 m.</summary>
    public Length BerthMargin { get; init; } = Length.FromMetres(100);

    /// <summary>The longest time between two reports that still says the vessel stayed slow or outside. Defaults to 10 minutes.</summary>
    public TimeSpan MaximumGap { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a vessel that went silent keeps its anchor position, for when it's heard again. Defaults to 1 hour.</summary>
    public TimeSpan RememberFor { get; init; } = TimeSpan.FromHours(1);
}
