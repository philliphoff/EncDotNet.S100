namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>How a part of the seabed is known.</summary>
internal enum CrossSectionSeabed
{
    /// <summary>A surveyed depth (S-102): joined to its neighbours.</summary>
    Surveyed,

    /// <summary>An S-101 area's minimum depth: a step, never joined (D16).</summary>
    Area,

    /// <summary>No depth to count (D17).</summary>
    None,

    /// <summary>Charted land with no height (D17).</summary>
    Land,
}

/// <summary>One sample of the plot. Heights are metres relative to chart datum, up positive.</summary>
/// <param name="Distance">Metres from A.</param>
/// <param name="Seabed">How the seabed is known here.</param>
/// <param name="Height">The seabed's height; an area's highest (its minimum depth).</param>
/// <param name="LowestHeight">An area's lowest height (its maximum depth), hatched down to; otherwise <c>null</c>.</param>
/// <param name="Uncertainty">The survey's uncertainty, or <c>null</c>.</param>
/// <param name="WaterLevel">The water level applied here, or <c>null</c>.</param>
internal readonly record struct CrossSectionPlotPoint(
    double Distance,
    CrossSectionSeabed Seabed,
    double Height,
    double? LowestHeight,
    double? Uncertainty,
    double? WaterLevel);

/// <summary>A stretch that's deep enough, with its width as text.</summary>
internal sealed record CrossSectionPlotStretch(double Start, double End, string Label, bool IsWidest);

/// <summary>A charted danger beside the line.</summary>
/// <param name="Distance">Metres from A.</param>
/// <param name="Start">Where the part of the line it stands beside starts.</param>
/// <param name="End">Where that part ends.</param>
/// <param name="Height">The height of its top, or <c>null</c> when unknown: drawn the full height (D10).</param>
/// <param name="Blocks">Whether it ends a stretch.</param>
/// <param name="Label">What it is and how deep.</param>
internal sealed record CrossSectionPlotDanger(double Distance, double Start, double End, double? Height, bool Blocks, string Label);

/// <summary>A part of the line without a depth, with what to call it.</summary>
internal sealed record CrossSectionPlotGap(double Start, double End, string Label);

/// <summary>A dotted level line and its value (D5).</summary>
internal sealed record CrossSectionPlotLevel(double Height, string Label);

/// <summary>
/// What <see cref="Views.CrossSectionPlotControl"/> draws: plain numbers in
/// metres and finished text, so the control holds no rule of its own.
/// </summary>
internal sealed record CrossSectionPlot
{
    /// <summary>The line's length in metres.</summary>
    public required double Length { get; init; }

    /// <summary>The samples from A to B.</summary>
    public required IReadOnlyList<CrossSectionPlotPoint> Points { get; init; }

    /// <summary>The stretches that are deep enough.</summary>
    public IReadOnlyList<CrossSectionPlotStretch> Stretches { get; init; } = [];

    /// <summary>The parts without a depth.</summary>
    public IReadOnlyList<CrossSectionPlotGap> Gaps { get; init; } = [];

    /// <summary>The dangers beside the line.</summary>
    public IReadOnlyList<CrossSectionPlotDanger> Dangers { get; init; } = [];

    /// <summary>The water surface's value, or <c>null</c> when there's none to draw (D18, D19).</summary>
    public string? SurfaceLabel { get; init; }

    /// <summary>Whether the surface is predicted: drawn dashed (D20).</summary>
    public bool IsPredicted { get; init; }

    /// <summary>High water for the day shown.</summary>
    public CrossSectionPlotLevel? HighWater { get; init; }

    /// <summary>Low water for the day shown.</summary>
    public CrossSectionPlotLevel? LowWater { get; init; }

    /// <summary>The day's lowest and highest level, where they're known: both are in view (D13).</summary>
    public (double Lowest, double Highest)? DayLevels { get; init; }

    /// <summary>The keel's depth below the surface (draft and squat) and its label, or <c>null</c> without a draft.</summary>
    public CrossSectionPlotLevel? Keel { get; init; }

    /// <summary>The needed depth below the surface and its label, or <c>null</c> when the time has no water level.</summary>
    public CrossSectionPlotLevel? Needed { get; init; }

    /// <summary>Depth-unit values per metre, for the height axis.</summary>
    public double UnitsPerMetre { get; init; } = 1;
}
