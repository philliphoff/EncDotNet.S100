namespace EncDotNet.S100.Datasets.S104.Writing;

/// <summary>
/// Derives S-104 <c>waterLevelTrend</c> values (S-104 Ed 2.0.0 Table 12-1
/// and the <c>waterLevelTrend</c> enumeration: 1 decreasing, 2 increasing,
/// 3 steady, 0 unknown) for a producer that has heights but no trends, such
/// as a tide prediction or a model grid.
/// </summary>
/// <remarks>
/// <para>
/// A trend compares the rise or fall over the dataset's <c>trendInterval</c>
/// (minutes; 60 by default, S-104 Ed 2.0.0 §7.1.1) with its
/// <c>waterLevelTrendThreshold</c>: below the threshold the level is steady,
/// otherwise it's rising or falling. This is how
/// <see cref="S104TidePredictions"/> and NOAA's S-104 files classify trends.
/// </para>
/// <para>
/// Readers never recompute trends: these methods are for writing only.
/// </para>
/// </remarks>
public static class S104WaterLevelTrends
{
    /// <summary>The <c>waterLevelTrend</c> fill value: the trend is unknown.</summary>
    public const byte Unknown = 0;

    /// <summary>The <c>waterLevelTrend</c> code for a falling level.</summary>
    public const byte Decreasing = (byte)S104WaterLevelTrend.Decreasing;

    /// <summary>The <c>waterLevelTrend</c> code for a rising level.</summary>
    public const byte Increasing = (byte)S104WaterLevelTrend.Increasing;

    /// <summary>The <c>waterLevelTrend</c> code for a steady level.</summary>
    public const byte Steady = (byte)S104WaterLevelTrend.Steady;

    /// <summary>The default <c>trendInterval</c>, in minutes (S-104 Ed 2.0.0 §7.1.1).</summary>
    public const int DefaultTrendIntervalMinutes = 60;

    /// <summary>
    /// Classifies a rate of change: the rise over
    /// <paramref name="trendIntervalMinutes"/> is steady below
    /// <paramref name="thresholdMetresPerHour"/>, and otherwise increasing or
    /// decreasing.
    /// </summary>
    /// <param name="rateMetresPerHour">The rate the level rises, in metres per hour; negative when it falls.</param>
    /// <param name="thresholdMetresPerHour">The dataset's <c>waterLevelTrendThreshold</c>.</param>
    /// <param name="trendIntervalMinutes">The dataset's <c>trendInterval</c>.</param>
    /// <returns>The trend code, or <see cref="Unknown"/> when the rate isn't a finite number.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The threshold is negative or not finite, or the interval isn't positive.
    /// </exception>
    public static byte Classify(double rateMetresPerHour, double thresholdMetresPerHour, int trendIntervalMinutes = DefaultTrendIntervalMinutes)
    {
        RequireSettings(thresholdMetresPerHour, trendIntervalMinutes);
        return ClassifyCore(rateMetresPerHour, thresholdMetresPerHour, trendIntervalMinutes);
    }

    /// <summary>
    /// Derives the trend at each node of one time step from the heights at
    /// the steps before and after it. Where both neighbours have a height the
    /// rate is the central difference; where only one has, it's the one-sided
    /// difference; a node with no height, or with no neighbour that has one,
    /// is <see cref="Unknown"/>.
    /// </summary>
    /// <param name="heights">The heights at the step, in metres; NaN where missing.</param>
    /// <param name="earlier">The heights at the step before, or empty when there's none.</param>
    /// <param name="sinceEarlier">The time from the step before to this one.</param>
    /// <param name="later">The heights at the step after, or empty when there's none.</param>
    /// <param name="untilLater">The time from this step to the one after.</param>
    /// <param name="thresholdMetresPerHour">The dataset's <c>waterLevelTrendThreshold</c>.</param>
    /// <param name="trendIntervalMinutes">The dataset's <c>trendInterval</c>.</param>
    /// <returns>A trend code per node.</returns>
    /// <exception cref="ArgumentException">
    /// A neighbour has a different number of nodes, or the time to a neighbour
    /// given isn't positive.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The threshold is negative or not finite, or the interval isn't positive.
    /// </exception>
    public static byte[] FromNeighbours(
        ReadOnlySpan<float> heights,
        ReadOnlySpan<float> earlier,
        TimeSpan sinceEarlier,
        ReadOnlySpan<float> later,
        TimeSpan untilLater,
        double thresholdMetresPerHour,
        int trendIntervalMinutes = DefaultTrendIntervalMinutes)
    {
        RequireSettings(thresholdMetresPerHour, trendIntervalMinutes);
        bool hasEarlier = !earlier.IsEmpty;
        bool hasLater = !later.IsEmpty;
        if ((hasEarlier && earlier.Length != heights.Length) || (hasLater && later.Length != heights.Length))
        {
            throw new ArgumentException("The neighbouring steps must have as many nodes as the step.");
        }

        if ((hasEarlier && sinceEarlier <= TimeSpan.Zero) || (hasLater && untilLater <= TimeSpan.Zero))
        {
            throw new ArgumentException("The time to a neighbouring step must be positive.");
        }

        double earlierHours = sinceEarlier.TotalHours;
        double laterHours = untilLater.TotalHours;
        var trends = new byte[heights.Length];
        for (int i = 0; i < heights.Length; i++)
        {
            float height = heights[i];
            if (!float.IsFinite(height))
            {
                continue;
            }

            bool before = hasEarlier && float.IsFinite(earlier[i]);
            bool after = hasLater && float.IsFinite(later[i]);
            double rate = (before, after) switch
            {
                (true, true) => (later[i] - earlier[i]) / (earlierHours + laterHours),
                (false, true) => (later[i] - height) / laterHours,
                (true, false) => (height - earlier[i]) / earlierHours,
                _ => double.NaN,
            };
            trends[i] = ClassifyCore(rate, thresholdMetresPerHour, trendIntervalMinutes);
        }

        return trends;
    }

    /// <summary>
    /// Returns copies of a grid's time steps with their trends derived from
    /// consecutive heights (<see cref="FromNeighbours"/>); heights,
    /// uncertainties and geometry are kept. A single step has no neighbours,
    /// so its trends are all <see cref="Unknown"/>.
    /// </summary>
    /// <param name="coverages">The time steps of one grid, in time order.</param>
    /// <param name="thresholdMetresPerHour">The dataset's <c>waterLevelTrendThreshold</c>.</param>
    /// <param name="trendIntervalMinutes">The dataset's <c>trendInterval</c>.</param>
    /// <returns>The steps with trends.</returns>
    /// <exception cref="ArgumentException">
    /// The steps aren't in increasing time order, or have different numbers of nodes.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The threshold is negative or not finite, or the interval isn't positive.
    /// </exception>
    public static IReadOnlyList<WaterLevelCoverage> Derive(
        IReadOnlyList<WaterLevelCoverage> coverages,
        double thresholdMetresPerHour,
        int trendIntervalMinutes = DefaultTrendIntervalMinutes)
    {
        ArgumentNullException.ThrowIfNull(coverages);
        RequireSettings(thresholdMetresPerHour, trendIntervalMinutes);
        for (int index = 1; index < coverages.Count; index++)
        {
            if (coverages[index].TimePoint <= coverages[index - 1].TimePoint)
            {
                throw new ArgumentException(
                    $"The step at {coverages[index].TimePoint:u} doesn't follow the one at {coverages[index - 1].TimePoint:u}; give the steps in increasing time order.",
                    nameof(coverages));
            }
        }

        var heights = coverages.Select(coverage => Array.ConvertAll(coverage.Values, value => value.Height)).ToArray();
        var result = new WaterLevelCoverage[coverages.Count];
        for (int index = 0; index < coverages.Count; index++)
        {
            var coverage = coverages[index];
            float[] earlier = index > 0 ? heights[index - 1] : [];
            float[] later = index < coverages.Count - 1 ? heights[index + 1] : [];
            var trends = FromNeighbours(
                heights[index],
                earlier,
                index > 0 ? coverage.TimePoint - coverages[index - 1].TimePoint : TimeSpan.Zero,
                later,
                index < coverages.Count - 1 ? coverages[index + 1].TimePoint - coverage.TimePoint : TimeSpan.Zero,
                thresholdMetresPerHour,
                trendIntervalMinutes);
            var values = new WaterLevelValue[coverage.Values.Length];
            for (int node = 0; node < values.Length; node++)
            {
                values[node] = new WaterLevelValue(coverage.Values[node].Height, trends[node]);
            }

            result[index] = new WaterLevelCoverage
            {
                OriginLatitude = coverage.OriginLatitude,
                OriginLongitude = coverage.OriginLongitude,
                SpacingLatitudinal = coverage.SpacingLatitudinal,
                SpacingLongitudinal = coverage.SpacingLongitudinal,
                NumPointsLatitudinal = coverage.NumPointsLatitudinal,
                NumPointsLongitudinal = coverage.NumPointsLongitudinal,
                StartSequence = coverage.StartSequence,
                GroupPath = coverage.GroupPath,
                TimePoint = coverage.TimePoint,
                Values = values,
                Uncertainties = coverage.Uncertainties,
            };
        }

        return result;
    }

    private static byte ClassifyCore(double rateMetresPerHour, double thresholdMetresPerHour, int trendIntervalMinutes)
    {
        if (!double.IsFinite(rateMetresPerHour))
        {
            return Unknown;
        }

        double rise = rateMetresPerHour * (trendIntervalMinutes / 60.0);
        return Math.Abs(rise) < thresholdMetresPerHour ? Steady : rise > 0 ? Increasing : Decreasing;
    }

    private static void RequireSettings(double thresholdMetresPerHour, int trendIntervalMinutes)
    {
        if (!double.IsFinite(thresholdMetresPerHour) || thresholdMetresPerHour < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(thresholdMetresPerHour), thresholdMetresPerHour, "The trend threshold must be a non-negative number of metres per hour.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(trendIntervalMinutes);
    }
}
