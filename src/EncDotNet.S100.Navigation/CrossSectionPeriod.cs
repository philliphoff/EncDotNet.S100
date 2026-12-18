using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>Whether a <see cref="CrossSectionTide"/> is high or low water.</summary>
public enum CrossSectionTideKind
{
    /// <summary>The level stops rising and starts falling.</summary>
    High,

    /// <summary>The level stops falling and starts rising.</summary>
    Low,
}

/// <summary>High or low water at a section's deepest charted point (D13).</summary>
/// <param name="Kind">High or low.</param>
/// <param name="Time">When it's reached.</param>
/// <param name="WaterLevel">The water level then, relative to chart datum.</param>
public sealed record CrossSectionTide(CrossSectionTideKind Kind, DateTimeOffset Time, Length WaterLevel);

/// <summary>One time of a <see cref="CrossSectionPeriod"/>.</summary>
/// <param name="Time">The time.</param>
/// <param name="WaterLevel">
/// The water level at <see cref="CrossSection.DeepestSample"/>, relative to
/// chart datum, or <c>null</c> when none applies: the time is outside the
/// data, the value is NoData or the datum differs. It's never held from
/// another time.
/// </param>
/// <param name="NavigableWidth">
/// The navigable width (D7), or <c>null</c> when no water level applies
/// anywhere on the line at this time, so the width isn't known.
/// </param>
/// <param name="IsAtLeast"><c>true</c> when the real width may be more (<see cref="CrossSectionStretch.IsAtLeast"/>).</param>
/// <param name="IsPredicted"><c>true</c> when a water level is a harmonic prediction (D20).</param>
public sealed record CrossSectionPeriodStep(
    DateTimeOffset Time,
    Length? WaterLevel,
    Length? NavigableWidth,
    bool IsAtLeast,
    bool IsPredicted);

/// <summary>
/// A time during which a section is at least as wide as needed: from the
/// first step that is to the last, never extended towards one that isn't.
/// </summary>
/// <param name="Start">The first step's time.</param>
/// <param name="End">The last step's time; the same as <paramref name="Start"/> for a single step.</param>
public sealed record CrossSectionWidthSpan(DateTimeOffset Start, DateTimeOffset End);

/// <summary>
/// The water level and navigable width of a <see cref="CrossSection"/> over a
/// period, such as a day, from <see cref="CrossSection.EvaluatePeriod"/>
/// (<c>docs/design/cross-section.md</c> D11, D13).
/// </summary>
public sealed class CrossSectionPeriod
{
    internal CrossSectionPeriod(
        DateTimeOffset start,
        DateTimeOffset end,
        Depth neededDepth,
        IReadOnlyList<CrossSectionPeriodStep> steps,
        IReadOnlyList<CrossSectionTide> tides)
    {
        Start = start;
        End = end;
        NeededDepth = neededDepth;
        Steps = steps;
        Tides = tides;
    }

    /// <summary>The start of the period.</summary>
    public DateTimeOffset Start { get; }

    /// <summary>The end of the period.</summary>
    public DateTimeOffset End { get; }

    /// <summary>The needed depth the widths are measured against.</summary>
    public Depth NeededDepth { get; }

    /// <summary>
    /// The evaluated times, ascending, from <see cref="Start"/> to
    /// <see cref="End"/> inclusive: the step asked for and the water-level
    /// data's own steps, so the level runs straight between two of them.
    /// </summary>
    public IReadOnlyList<CrossSectionPeriodStep> Steps { get; }

    /// <summary>
    /// High and low water within the period, ascending. A turn smaller than
    /// <see cref="CrossSection.SmallestTide"/> isn't one, and neither is the
    /// level where the data starts or ends, since it may have gone on rising
    /// or falling.
    /// </summary>
    public IReadOnlyList<CrossSectionTide> Tides { get; }

    /// <summary>
    /// When the section is at least <paramref name="neededWidth"/> wide
    /// (D11). A time without a known width ends a span.
    /// </summary>
    /// <param name="neededWidth">The needed width, greater than zero.</param>
    /// <returns>The spans, ascending; empty when the section is never that wide in the period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="neededWidth"/> isn't greater than zero.</exception>
    public IReadOnlyList<CrossSectionWidthSpan> TimesAtLeast(Length neededWidth)
    {
        CheckWidth(neededWidth);
        var spans = new List<CrossSectionWidthSpan>();
        DateTimeOffset? from = null;
        var to = Start;
        foreach (var step in Steps)
        {
            if (step.NavigableWidth >= neededWidth)
            {
                from ??= step.Time;
                to = step.Time;
            }
            else if (from is { } start)
            {
                spans.Add(new CrossSectionWidthSpan(start, to));
                from = null;
            }
        }

        if (from is { } last)
        {
            spans.Add(new CrossSectionWidthSpan(last, to));
        }

        return spans;
    }

    /// <summary>
    /// The first evaluated time after <paramref name="after"/> when the
    /// section is at least <paramref name="neededWidth"/> wide.
    /// <see cref="CrossSection.FindNextAtLeast"/> looks past the period.
    /// </summary>
    /// <param name="after">The time to look after.</param>
    /// <param name="neededWidth">The needed width, greater than zero.</param>
    /// <returns>The time, or <c>null</c> when there's none in the rest of the period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="neededWidth"/> isn't greater than zero.</exception>
    public DateTimeOffset? NextAtLeast(DateTimeOffset after, Length neededWidth)
    {
        CheckWidth(neededWidth);
        return Steps.FirstOrDefault(s => s.Time > after && s.NavigableWidth >= neededWidth)?.Time;
    }

    internal static void CheckWidth(Length neededWidth) =>
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(neededWidth.TotalMetres, nameof(neededWidth));

    /// <summary>
    /// The turns of a level curve of at least <paramref name="smallest"/>
    /// metres either side, so ripples in observed or modelled levels aren't
    /// tides. A <c>null</c> level breaks the curve.
    /// </summary>
    internal static IReadOnlyList<CrossSectionTide> FindTides(IReadOnlyList<(DateTimeOffset Time, double? Level)> curve, double smallest)
    {
        var tides = new List<CrossSectionTide>();
        var rising = (bool?)null;
        (DateTimeOffset Time, double Level)? low = null;
        (DateTimeOffset Time, double Level)? high = null;
        foreach (var (time, value) in curve)
        {
            if (value is not { } level)
            {
                (rising, low, high) = (null, null, null);
                continue;
            }

            if (low is not { } l || level < l.Level)
            {
                low = (time, level);
            }

            if (high is not { } h || level > h.Level)
            {
                high = (time, level);
            }

            if (rising != true && level - low.Value.Level >= smallest)
            {
                // The first turn after a break is only where the curve starts.
                if (rising == false)
                {
                    Add(CrossSectionTideKind.Low, low.Value);
                }

                (rising, high) = (true, (time, level));
            }
            else if (rising != false && high.Value.Level - level >= smallest)
            {
                if (rising == true)
                {
                    Add(CrossSectionTideKind.High, high.Value);
                }

                (rising, low) = (false, (time, level));
            }
        }

        return tides;

        void Add(CrossSectionTideKind kind, (DateTimeOffset Time, double Level) turn) =>
            tides.Add(new CrossSectionTide(kind, turn.Time, Length.FromMetres(turn.Level)));
    }
}
