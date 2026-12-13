using System.Globalization;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// The steps every NetCDF model grid → S-100 time-series grid conversion
/// shares, whatever the product: choosing the times, cropping to a bounding
/// box and resolving the issue time. <see cref="NetCdfWaterLevelConverter"/>
/// uses them for S-104 and <see cref="NetCdfCurrentConverter"/> for S-111.
/// </summary>
internal static class GridConversion
{
    /// <summary>The longest time record interval S-100 Part 10c can store (a uint16 of seconds).</summary>
    internal const int MaxStepSeconds = ushort.MaxValue;

    /// <summary>A node window on a grid: first row and column, and how many of each.</summary>
    internal readonly record struct Window(int Row, int Rows, int Column, int Columns)
    {
        /// <summary>Whether the window is the whole of <paramref name="grid"/>.</summary>
        public bool IsWhole(GridMetadata grid) => Rows == grid.NumRows && Columns == grid.NumColumns;

        /// <summary>The grid of the nodes in the window.</summary>
        public GridMetadata Of(GridMetadata grid) => new()
        {
            NumRows = Rows,
            NumColumns = Columns,
            OriginLatitude = grid.OriginLatitude + (Row * grid.SpacingLatitudinal),
            OriginLongitude = grid.OriginLongitude + (Column * grid.SpacingLongitudinal),
            SpacingLatitudinal = grid.SpacingLatitudinal,
            SpacingLongitudinal = grid.SpacingLongitudinal,
        };
    }

    /// <summary>
    /// Checks the options every converter shares: a positive step, a time
    /// range and a bounding box the right way round.
    /// </summary>
    /// <exception cref="ArgumentException">An option is out of range.</exception>
    internal static void ValidateSelection(DateTime? from, DateTime? to, TimeSpan? step, BoundingBox? bounds, string paramName)
    {
        if (step is { } every && every <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, every, "The step must be positive.");
        }

        if (from is { } first && to is { } last && AsUtc(first) > AsUtc(last))
        {
            throw new ArgumentException("The first time to keep is after the last.", paramName);
        }

        if (bounds is { } box &&
            (!(box.WestLongitude < box.EastLongitude) || !(box.SouthLatitude < box.NorthLatitude)))
        {
            throw new ArgumentException("The bounding box must have its west edge west of its east edge and its south edge south of its north edge.", paramName);
        }
    }

    /// <summary>
    /// The indices of the times to keep: those from <paramref name="from"/>
    /// to <paramref name="to"/>, every <paramref name="step"/> from the
    /// first. The product (<paramref name="product"/>, e.g. <c>S-104</c>)
    /// needs a uniform step of whole seconds, at most 65,535.
    /// </summary>
    /// <exception cref="GridConversionException">No time is in range, the times don't increase, or the step can't be kept.</exception>
    internal static IReadOnlyList<int> SelectTimes(IReadOnlyList<DateTime> times, DateTime? from, DateTime? to, TimeSpan? step, string product)
    {
        var selected = new List<int>();
        for (int index = 0; index < times.Count; index++)
        {
            if ((from is null || times[index] >= from) && (to is null || times[index] <= to))
            {
                selected.Add(index);
            }
        }

        if (selected.Count == 0)
        {
            var message = times.Count == 0
                ? "The file has no times."
                : $"No time in the file is between {Format(from ?? times.Min())} and {Format(to ?? times.Max())}; " +
                    $"the file runs from {Format(times.Min())} to {Format(times.Max())}.";
            throw new GridConversionException(GridConversionError.NoTimeInRange, message, message);
        }

        for (int i = 1; i < selected.Count; i++)
        {
            if (times[selected[i]] <= times[selected[i - 1]])
            {
                var message = $"The file's times aren't in increasing order: {Format(times[selected[i]])} follows {Format(times[selected[i - 1]])}.";
                throw new GridConversionException(GridConversionError.TimesNotIncreasing, message, message);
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
                    var detail = $"The file has no time {Minutes(every)} after {Format(times[picked[i - 1]])} (the next is {Format(times[picked[i]])})";
                    throw new GridConversionException(
                        GridConversionError.StepNotInFile,
                        $"{detail}; the step must be a multiple of the file's time step, and the file can't skip a time it picks.",
                        detail);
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
                    var detail = $"The time steps are uneven: {Minutes(interval)} from {Format(times[selected[0]])} but {Minutes(gap)} from {Format(times[selected[i - 1]])}. " +
                        $"{product} needs a uniform step";
                    throw new GridConversionException(
                        GridConversionError.UnevenSteps,
                        $"{detail}; keep an even subset with a step that is a multiple of the file's (for example {Minutes(longest)}) or a shorter time range.",
                        detail,
                        suggestedStep: longest);
                }
            }

            if (interval.Ticks % TimeSpan.TicksPerSecond != 0 || interval.TotalSeconds > MaxStepSeconds)
            {
                var detail = $"The file's time step is {Minutes(interval)}; {product} needs a whole number of seconds, at most {MaxStepSeconds} (18 h 12 min).";
                throw new GridConversionException(
                    GridConversionError.StepNotEncodable,
                    $"{detail} Keep a subset with a step that is.",
                    detail);
            }
        }

        return selected;
    }

    /// <summary>The nodes of <paramref name="grid"/> in <paramref name="bounds"/>, or the whole grid when there's no box.</summary>
    /// <exception cref="GridConversionException">The box holds no node.</exception>
    internal static Window WindowFor(GridMetadata grid, BoundingBox? bounds)
    {
        if (bounds is null)
        {
            return new Window(0, grid.NumRows, 0, grid.NumColumns);
        }

        const double tolerance = 1e-9;
        int firstRow = Math.Max(0, (int)Math.Ceiling(((bounds.SouthLatitude - grid.OriginLatitude) / grid.SpacingLatitudinal) - tolerance));
        int lastRow = Math.Min(grid.NumRows - 1, (int)Math.Floor(((bounds.NorthLatitude - grid.OriginLatitude) / grid.SpacingLatitudinal) + tolerance));
        int firstColumn = Math.Max(0, (int)Math.Ceiling(((bounds.WestLongitude - grid.OriginLongitude) / grid.SpacingLongitudinal) - tolerance));
        int lastColumn = Math.Min(grid.NumColumns - 1, (int)Math.Floor(((bounds.EastLongitude - grid.OriginLongitude) / grid.SpacingLongitudinal) + tolerance));
        if (firstRow > lastRow || firstColumn > lastColumn)
        {
            double north = grid.OriginLatitude + ((grid.NumRows - 1) * grid.SpacingLatitudinal);
            double east = grid.OriginLongitude + ((grid.NumColumns - 1) * grid.SpacingLongitudinal);
            var detail = string.Create(CultureInfo.InvariantCulture,
                $"the grid's nodes span {grid.OriginLongitude:0.######},{grid.OriginLatitude:0.######},{east:0.######},{north:0.######} (west,south,east,north).");
            throw new GridConversionException(
                GridConversionError.NoNodeInBounds,
                $"The bounding box {FormatBox(bounds)} holds no grid node; {detail}",
                detail,
                bounds: bounds);
        }

        return new Window(firstRow, lastRow - firstRow + 1, firstColumn, lastColumn - firstColumn + 1);
    }

    /// <summary>The values of <paramref name="window"/>, row-major, from a row-major array on <paramref name="grid"/>.</summary>
    internal static T[] Crop<T>(T[] values, GridMetadata grid, Window window)
    {
        if (window.IsWhole(grid))
        {
            return values;
        }

        var cropped = new T[window.Rows * window.Columns];
        for (int row = 0; row < window.Rows; row++)
        {
            values.AsSpan(((window.Row + row) * grid.NumColumns) + window.Column, window.Columns)
                .CopyTo(cropped.AsSpan(row * window.Columns, window.Columns));
        }

        return cropped;
    }

    /// <summary>
    /// The issue time: <paramref name="given"/>, else the file's forecast
    /// reference time, <c>date_issued</c> or <c>date_created</c>, else now
    /// (to the second).
    /// </summary>
    internal static (DateTime Time, IssueTimeSource Source) ResolveIssueTime(
        DateTime? given,
        DateTime? referenceTime,
        DateTime? dateIssued,
        DateTime? dateCreated,
        TimeProvider timeProvider)
    {
        if (given is { } time)
        {
            return (AsUtc(time), IssueTimeSource.Options);
        }

        if (referenceTime is { } reference)
        {
            return (AsUtc(reference), IssueTimeSource.ForecastReferenceTime);
        }

        if (dateIssued is { } issued)
        {
            return (AsUtc(issued), IssueTimeSource.DateIssued);
        }

        if (dateCreated is { } created)
        {
            return (AsUtc(created), IssueTimeSource.DateCreated);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        return (new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc), IssueTimeSource.Now);
    }

    /// <summary>A time as UTC: unspecified is read as UTC, local is converted.</summary>
    internal static DateTime AsUtc(DateTime time) => time.Kind switch
    {
        DateTimeKind.Utc => time,
        DateTimeKind.Local => time.ToUniversalTime(),
        _ => DateTime.SpecifyKind(time, DateTimeKind.Utc),
    };

    /// <summary>A bounding box as <c>west,south,east,north</c>, as given.</summary>
    internal static string FormatBox(BoundingBox box) =>
        string.Create(CultureInfo.InvariantCulture, $"{box.WestLongitude},{box.SouthLatitude},{box.EastLongitude},{box.NorthLatitude}");

    private static string Format(DateTime time) =>
        time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Minutes(TimeSpan span) =>
        span.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture) + " min";
}
