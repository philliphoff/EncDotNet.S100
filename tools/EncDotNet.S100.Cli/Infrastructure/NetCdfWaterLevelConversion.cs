using System.Globalization;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Turns a NetCDF water level grid (<see cref="NetCdfWaterLevelGrid"/>) into
/// an S-104 regular-grid dataset for <see cref="S104GriddedWriter"/>, for
/// <c>s100 s104 convert</c>: picks the times and the nodes in a bounding box,
/// keeps the heights as they are, and derives the trends from consecutive
/// heights (<see cref="S104WaterLevelTrends"/>).
/// </summary>
internal static class NetCdfWaterLevelConversion
{
    /// <summary>The start of a converted dataset's <c>methodWaterLevelProduct</c>.</summary>
    public const string MethodPrefix = "Water level converted from NetCDF model output";

    /// <summary>What to convert and the S-104 metadata the file can't supply.</summary>
    /// <param name="VerticalDatum">The S-100 vertical datum code the heights are relative to.</param>
    /// <param name="DataDynamicity">The S-104 <c>dataDynamicity</c> code.</param>
    /// <param name="IssueUtc">The dataset's issue time.</param>
    /// <param name="TrendThreshold">The <c>waterLevelTrendThreshold</c>, in metres per hour.</param>
    /// <param name="FromUtc">The first time to keep, or <see langword="null"/> for the file's first.</param>
    /// <param name="ToUtc">The last time to keep, or <see langword="null"/> for the file's last.</param>
    /// <param name="Step">The time between the steps kept, or <see langword="null"/> for the file's own.</param>
    /// <param name="Bbox">The bounding box (west, south, east, north) of the nodes to keep, or <see langword="null"/> for all.</param>
    /// <param name="SourceName">The input's file name, for the method text.</param>
    public sealed record Options(
        int VerticalDatum,
        int DataDynamicity,
        DateTime IssueUtc,
        double TrendThreshold,
        DateTime? FromUtc,
        DateTime? ToUtc,
        TimeSpan? Step,
        (double West, double South, double East, double North)? Bbox,
        string SourceName);

    /// <summary>The input can't be converted as asked; the message says why and what to do.</summary>
    public sealed class ConversionException(string message) : Exception(message);

    /// <summary>Builds the S-104 dataset.</summary>
    public static S104Dataset Convert(NetCdfWaterLevelGrid grid, Options options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(options);

        var indices = SelectTimes(grid.Times, options.FromUtc, options.ToUtc, options.Step);
        var window = Window(grid.Grid, options.Bbox);
        var cache = new Dictionary<int, float[]>();
        float[] Read(int index)
        {
            if (!cache.TryGetValue(index, out var heights))
            {
                heights = Crop(grid.ReadHeights(index, cancellationToken), grid.Grid, window);
                cache[index] = heights;
            }

            return heights;
        }

        var times = grid.Times;
        var coverages = new List<WaterLevelCoverage>(indices.Count);
        bool anyHeight = false;
        foreach (int index in indices)
        {
            foreach (var stale in cache.Keys.Where(key => key < index - 1).ToList())
            {
                cache.Remove(stale);
            }

            var heights = Read(index);
            anyHeight |= heights.Any(float.IsFinite);

            // The file's own neighbouring steps, also outside --from/--to or
            // between --step picks, give the closest estimate of the rate.
            bool hasEarlier = index > 0 && times[index - 1] < times[index];
            bool hasLater = index < times.Count - 1 && times[index + 1] > times[index];
            var trends = S104WaterLevelTrends.FromNeighbours(
                heights,
                hasEarlier ? Read(index - 1) : [],
                hasEarlier ? times[index] - times[index - 1] : TimeSpan.Zero,
                hasLater ? Read(index + 1) : [],
                hasLater ? times[index + 1] - times[index] : TimeSpan.Zero,
                options.TrendThreshold);

            var values = new WaterLevelValue[heights.Length];
            for (int node = 0; node < values.Length; node++)
            {
                values[node] = new WaterLevelValue(heights[node], trends[node]);
            }

            coverages.Add(new WaterLevelCoverage
            {
                OriginLatitude = grid.Grid.OriginLatitude + (window.Row * grid.Grid.SpacingLatitudinal),
                OriginLongitude = grid.Grid.OriginLongitude + (window.Column * grid.Grid.SpacingLongitudinal),
                SpacingLatitudinal = grid.Grid.SpacingLatitudinal,
                SpacingLongitudinal = grid.Grid.SpacingLongitudinal,
                NumPointsLatitudinal = window.Rows,
                NumPointsLongitudinal = window.Columns,
                TimePoint = DateTime.SpecifyKind(times[index], DateTimeKind.Utc),
                Values = values,
            });
        }

        if (!anyHeight)
        {
            throw new ConversionException(
                $"Variable '{grid.VariableName}' has no water level in the selected times and area: every height is missing (land or fill values).");
        }

        var issued = DateTime.SpecifyKind(options.IssueUtc, DateTimeKind.Utc);
        return new S104Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = options.VerticalDatum,
            IssueDate = issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            IssueTime = issued.ToString("HHmmss'Z'", CultureInfo.InvariantCulture),
            DataCodingFormat = 2,
            DataDynamicity = options.DataDynamicity,
            MethodWaterLevelProduct = MethodText(grid, options.SourceName),
            WaterLevelTrendThreshold = options.TrendThreshold,
            TrendInterval = S104WaterLevelTrends.DefaultTrendIntervalMinutes,
            Coverages = coverages,
        };
    }

    /// <summary>
    /// The indices of the times to keep: those from <paramref name="fromUtc"/>
    /// to <paramref name="toUtc"/>, every <paramref name="step"/> from the
    /// first. S-104 needs a uniform step of whole seconds, at most 65,535.
    /// </summary>
    public static IReadOnlyList<int> SelectTimes(IReadOnlyList<DateTime> times, DateTime? fromUtc, DateTime? toUtc, TimeSpan? step)
    {
        var selected = new List<int>();
        for (int index = 0; index < times.Count; index++)
        {
            if ((fromUtc is null || times[index] >= fromUtc) && (toUtc is null || times[index] <= toUtc))
            {
                selected.Add(index);
            }
        }

        if (selected.Count == 0)
        {
            throw new ConversionException(
                $"No time in the file is between {Format(fromUtc ?? times.Min())} and {Format(toUtc ?? times.Max())}; " +
                $"the file runs from {Format(times.Min())} to {Format(times.Max())}.");
        }

        for (int i = 1; i < selected.Count; i++)
        {
            if (times[selected[i]] <= times[selected[i - 1]])
            {
                throw new ConversionException(
                    $"The file's times aren't in increasing order: {Format(times[selected[i]])} follows {Format(times[selected[i - 1]])}.");
            }
        }

        if (step is { } every)
        {
            var first = times[selected[0]];
            var picked = selected.Where(index => (times[index] - first).Ticks % every.Ticks == 0).ToList();
            for (int i = 1; i < picked.Count; i++)
            {
                if (times[picked[i]] - times[picked[i - 1]] != every)
                {
                    throw new ConversionException(
                        $"The file has no time {Minutes(every)} after {Format(times[picked[i - 1]])} (the next is {Format(times[picked[i]])}); " +
                        "--step must be a multiple of the file's time step, and the file can't skip a step it picks.");
                }
            }

            return picked;
        }

        if (selected.Count > 1)
        {
            var interval = times[selected[1]] - times[selected[0]];
            for (int i = 2; i < selected.Count; i++)
            {
                var gap = times[selected[i]] - times[selected[i - 1]];
                if (gap != interval)
                {
                    var longest = Enumerable.Range(1, selected.Count - 1).Max(k => times[selected[k]] - times[selected[k - 1]]);
                    throw new ConversionException(
                        $"The time steps are uneven: {Minutes(interval)} from {Format(times[selected[0]])} but {Minutes(gap)} from {Format(times[selected[i - 1]])}. " +
                        $"S-104 needs a uniform step; pick an even subset with --step (for example --step {longest.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture)}m) or a shorter --from/--to range.");
                }
            }

            if (interval.Ticks % TimeSpan.TicksPerSecond != 0 || interval.TotalSeconds > ushort.MaxValue)
            {
                throw new ConversionException(
                    $"The file's time step is {Minutes(interval)}; S-104 needs a whole number of seconds, at most {ushort.MaxValue} (18 h 12 min). Pick a subset with --step.");
            }
        }

        return selected;
    }

    /// <summary>The nodes of <paramref name="grid"/> in a bounding box: first row and column, and how many of each.</summary>
    public static (int Row, int Rows, int Column, int Columns) Window(
        GridMetadata grid,
        (double West, double South, double East, double North)? bbox)
    {
        if (bbox is not { } box)
        {
            return (0, grid.NumRows, 0, grid.NumColumns);
        }

        const double tolerance = 1e-9;
        int firstRow = Math.Max(0, (int)Math.Ceiling(((box.South - grid.OriginLatitude) / grid.SpacingLatitudinal) - tolerance));
        int lastRow = Math.Min(grid.NumRows - 1, (int)Math.Floor(((box.North - grid.OriginLatitude) / grid.SpacingLatitudinal) + tolerance));
        int firstColumn = Math.Max(0, (int)Math.Ceiling(((box.West - grid.OriginLongitude) / grid.SpacingLongitudinal) - tolerance));
        int lastColumn = Math.Min(grid.NumColumns - 1, (int)Math.Floor(((box.East - grid.OriginLongitude) / grid.SpacingLongitudinal) + tolerance));
        if (firstRow > lastRow || firstColumn > lastColumn)
        {
            double north = grid.OriginLatitude + ((grid.NumRows - 1) * grid.SpacingLatitudinal);
            double east = grid.OriginLongitude + ((grid.NumColumns - 1) * grid.SpacingLongitudinal);
            throw new ConversionException(
                string.Create(CultureInfo.InvariantCulture,
                    $"--bbox {box.West},{box.South},{box.East},{box.North} holds no grid node; the grid's nodes span {grid.OriginLongitude:0.######},{grid.OriginLatitude:0.######},{east:0.######},{north:0.######} (west,south,east,north)."));
        }

        return (firstRow, lastRow - firstRow + 1, firstColumn, lastColumn - firstColumn + 1);
    }

    private static float[] Crop(float[] heights, GridMetadata grid, (int Row, int Rows, int Column, int Columns) window)
    {
        if (window.Rows == grid.NumRows && window.Columns == grid.NumColumns)
        {
            return heights;
        }

        var cropped = new float[window.Rows * window.Columns];
        for (int row = 0; row < window.Rows; row++)
        {
            heights.AsSpan(((window.Row + row) * grid.NumColumns) + window.Column, window.Columns)
                .CopyTo(cropped.AsSpan(row * window.Columns, window.Columns));
        }

        return cropped;
    }

    private static string MethodText(NetCdfWaterLevelGrid grid, string sourceName)
    {
        var model = grid.Title ?? grid.Source ?? grid.Institution;
        var standardName = grid.StandardName is { } name ? $", standard_name {name}" : string.Empty;
        return $"{MethodPrefix}{(model is null ? string.Empty : $" ({model})")}: {sourceName}, variable {grid.VariableName}{standardName}, " +
            "converted to metres and not moved to another datum (EncDotNet.S100 s100 s104 convert). Not an official product; not for navigation.";
    }

    private static string Format(DateTime time) =>
        time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Minutes(TimeSpan span) =>
        span.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture) + " min";
}
