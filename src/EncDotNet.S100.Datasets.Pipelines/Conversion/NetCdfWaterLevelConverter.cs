using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// Converts water level on a regular latitude/longitude grid in a NetCDF-CF
/// model file (<see cref="NetCdfWaterLevelGrid"/>), or regridded to one from
/// a curvilinear grid or a mesh, to an S-104 Edition 2.0.0 regular-grid
/// dataset (data coding format 2) for <see cref="S104GriddedWriter"/>.
/// </summary>
/// <remarks>
/// <para>
/// It keeps the times and nodes asked for (<see cref="S104ConversionOptions"/>),
/// keeps the heights as the file gives them in metres, moved to the vertical
/// datum by <see cref="S104ConversionOptions.DatumOffset"/> or by offsets
/// sampled bilinearly from <see cref="S104ConversionOptions.DatumOffsetGrid"/>
/// at each node when one is given (the vertical datum is the caller's
/// statement of what the written heights are relative to, never a guess), and
/// derives each node's trend with
/// <see cref="S104WaterLevelTrends.FromNeighbours"/> from the file's own
/// heights, so a datum offset doesn't change it. Trends use the file's own
/// neighbouring times, also outside the time range kept or between the times
/// a step picks, which give the closest estimate of the rate. On a regridded
/// grid (<see cref="NetCdfWaterLevelGrid.Regridder"/>) the heights and so the
/// trends are the interpolated ones; a node missing at a neighbouring time
/// has an unknown trend.
/// </para>
/// <para>
/// The metadata: the issue time from the options, else the file's
/// <c>forecast_reference_time</c>, <c>date_issued</c> or <c>date_created</c>,
/// else now (<see cref="S104ConversionResult.IssueTimeSource"/> says which);
/// <c>methodWaterLevelProduct</c> naming the model, source, variable and
/// <see cref="S104ConversionOptions.ConvertedBy"/> (and, when regridded, how
/// and to what cell size, and any datum offset: constant, or gridded with its
/// source, variable and the range applied), starting with <see cref="MethodPrefix"/> and saying the output is not an
/// official product and not for navigation; <c>trendInterval</c> 60 minutes;
/// EPSG:4326.
/// </para>
/// </remarks>
public static class NetCdfWaterLevelConverter
{
    /// <summary>The start of a converted dataset's <c>methodWaterLevelProduct</c> (S-104 Table 12-1).</summary>
    public const string MethodPrefix = "Water level converted from NetCDF model output";

    private const string Product = "S-104";

    /// <summary>
    /// Builds the S-104 dataset. Synchronous: it reads the heights of the
    /// times kept (and their neighbours) from the file; the token cancels
    /// between reads.
    /// </summary>
    /// <param name="grid">The water level grid.</param>
    /// <param name="options">What to keep and the metadata to write.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>The dataset and what was chosen.</returns>
    /// <exception cref="ArgumentException">
    /// An option is out of range: an unknown vertical datum code, a datum
    /// offset that isn't finite or is over
    /// <see cref="S104ConversionOptions.MaxDatumOffset"/> either way, a
    /// non-zero datum offset given with a datum offset grid, a data
    /// dynamicity other than 1, 2, 3 or 5, a negative trend threshold, a
    /// step that isn't positive, or a box or time range the wrong way round.
    /// </exception>
    /// <exception cref="GridConversionException">
    /// The times or area chosen hold nothing, the times are uneven or the
    /// step can't be kept, every height chosen is missing, or a node written
    /// with a height has no offset in the datum offset grid or one over
    /// <see cref="S104ConversionOptions.MaxDatumOffset"/> either way.
    /// </exception>
    public static S104ConversionResult Convert(
        NetCdfWaterLevelGrid grid,
        S104ConversionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        var from = options.From is { } f ? GridConversion.AsUtc(f) : (DateTime?)null;
        var to = options.To is { } t ? GridConversion.AsUtc(t) : (DateTime?)null;
        var indices = GridConversion.SelectTimes(grid.Times, from, to, options.Step, Product);
        var window = GridConversion.WindowFor(grid.Grid, options.Bounds);
        var kept = window.Of(grid.Grid);
        var offsets = NodeOffsets(kept, options);
        var written = new bool[kept.NumRows * kept.NumColumns];

        var cache = new Dictionary<int, float[]>();
        float[] Read(int index)
        {
            if (!cache.TryGetValue(index, out var heights))
            {
                cancellationToken.ThrowIfCancellationRequested();
                heights = GridConversion.Crop(grid.ReadHeights(index, cancellationToken), grid.Grid, window);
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
            for (int node = 0; node < heights.Length; node++)
            {
                if (float.IsFinite(heights[node]))
                {
                    written[node] = true;
                    anyHeight = true;
                }
            }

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
                values[node] = new WaterLevelValue(Shift(heights[node], offsets.At(node)), trends[node]);
            }

            coverages.Add(new WaterLevelCoverage
            {
                OriginLatitude = kept.OriginLatitude,
                OriginLongitude = kept.OriginLongitude,
                SpacingLatitudinal = kept.SpacingLatitudinal,
                SpacingLongitudinal = kept.SpacingLongitudinal,
                NumPointsLatitudinal = kept.NumRows,
                NumPointsLongitudinal = kept.NumColumns,
                TimePoint = DateTime.SpecifyKind(times[index], DateTimeKind.Utc),
                Values = values,
            });
        }

        if (!anyHeight)
        {
            var message = $"Variable '{grid.VariableName}' has no water level in the selected times and area: every height is missing (land or fill values).";
            throw new GridConversionException(GridConversionError.NoValues, message, message);
        }

        var applied = offsets.Check(written);

        var (issued, issueSource) = GridConversion.ResolveIssueTime(
            options.IssueTime, grid.ReferenceTime, grid.DateIssued, grid.DateCreated, options.TimeProvider);
        var dataset = new S104Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = options.VerticalDatum,
            IssueDate = issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            IssueTime = issued.ToString("HHmmss'Z'", CultureInfo.InvariantCulture),
            DataCodingFormat = 2,
            DataDynamicity = options.DataDynamicity,
            MethodWaterLevelProduct = MethodText(grid, options, applied),
            WaterLevelTrendThreshold = options.TrendThreshold,
            TrendInterval = S104WaterLevelTrends.DefaultTrendIntervalMinutes,
            Coverages = coverages,
        };

        return new S104ConversionResult(
            dataset,
            issued,
            issueSource,
            coverages.Select(c => c.TimePoint).ToList(),
            kept,
            applied);
    }

    /// <summary>
    /// Moves a height to the target vertical datum: <c>height + offset</c>
    /// (<see cref="S104ConversionOptions.DatumOffset"/>), leaving a missing
    /// height missing.
    /// </summary>
    internal static float Shift(float height, double offset) =>
        offset == 0 || !float.IsFinite(height) ? height : (float)(height + offset);

    private static void Validate(S104ConversionOptions options)
    {
        if (!VerticalDatums.TryGetLabel(options.VerticalDatum, out _))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.VerticalDatum, $"Vertical datum {options.VerticalDatum} isn't an S-100 vertical datum code.");
        }

        if (!double.IsFinite(options.DatumOffset))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.DatumOffset, "The datum offset must be a finite number of metres.");
        }

        if (options.DatumOffset != 0 && options.DatumOffsetGrid is not null)
        {
            throw new ArgumentException(
                "Give a constant datum offset or a datum offset grid, not both: a grid gives the whole offset at each node.",
                nameof(options));
        }

        if (Math.Abs(options.DatumOffset) > S104ConversionOptions.MaxDatumOffset)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.DatumOffset,
                string.Create(CultureInfo.InvariantCulture,
                    $"The datum offset {options.DatumOffset:0.###} m is over {S104ConversionOptions.MaxDatumOffset:0} m either way: a vertical datum offset at sea is a few metres, so this is likely a units or sign mistake (centimetres or feet given as metres)."));
        }

        // S-104 Edition 2.0.0 Table 12-10; 4 (hindcast) was dropped.
        if (options.DataDynamicity is not (1 or 2 or 3 or 5))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.DataDynamicity, "The data dynamicity must be 1, 2, 3 or 5 (S-104 Edition 2.0.0 Table 12-10).");
        }

        if (!double.IsFinite(options.TrendThreshold) || options.TrendThreshold < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.TrendThreshold, "The trend threshold must be a non-negative number of metres per hour.");
        }

        GridConversion.ValidateSelection(options.From, options.To, options.Step, options.Bounds, nameof(options));
    }

    private static string MethodText(NetCdfWaterLevelGrid grid, S104ConversionOptions options, DatumOffsetRange? applied)
    {
        var sourceName = options.SourceName;
        var model = grid.Title ?? grid.Source ?? grid.Institution;
        var source = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : $"{sourceName}, ";
        var standardName = grid.StandardName is { } name ? $", standard_name {name}" : string.Empty;
        return $"{MethodPrefix}{(model is null ? string.Empty : $" ({model})")}: {source}variable {grid.VariableName}{standardName}, " +
            $"converted to metres{RegridText(grid)}{DatumText(options, applied)} ({options.ConvertedBy}). Not an official product; not for navigation.";
    }

    // S-104 Edition 2.0.0 records only the datum the heights are relative to
    // (verticalDatumReference and verticalDatum, Table 12-1 rows 32 and 33),
    // not the datum the model used or how the heights were moved, so the
    // offset is said in methodWaterLevelProduct (Table 12-2 row 8).
    private static string DatumText(S104ConversionOptions options, DatumOffsetRange? applied)
    {
        var datum = VerticalDatums.GetLabel(options.VerticalDatum);
        if (options.DatumOffsetGrid is { } offsetGrid)
        {
            var from = (offsetGrid.SourceName, offsetGrid.VariableName) switch
            {
                ({ } file, { } variable) => $" from file {file}, variable {variable},",
                ({ } file, null) => $" from file {file},",
                (null, { } variable) => $" from variable {variable},",
                _ => string.Empty,
            };
            var range = applied is { } r
                ? string.Create(CultureInfo.InvariantCulture, $"; offsets applied {r.Minimum:+0.###;-0.###;0} m to {r.Maximum:+0.###;-0.###;0} m")
                : string.Empty;
            return string.Create(CultureInfo.InvariantCulture,
                $" and moved to vertical datum {options.VerticalDatum} ({datum}) by a gridded datum offset{from} interpolated bilinearly at each node " +
                $"(written height = model height + offset, the offset being the height of the model's datum above it{range})");
        }

        if (options.DatumOffset == 0)
        {
            return " and not moved to another datum";
        }

        var where = options.DatumOffset > 0 ? "above" : "below";
        return string.Create(CultureInfo.InvariantCulture,
            $" and moved to vertical datum {options.VerticalDatum} ({datum}) by a constant datum offset of {options.DatumOffset:+0.###;-0.###} m " +
            $"(written height = model height {(options.DatumOffset > 0 ? '+' : '-')} {Math.Abs(options.DatumOffset):0.###} m; the model's datum lies {Math.Abs(options.DatumOffset):0.###} m {where} it)");
    }

    // S-104 Edition 2.0.0 has no attribute for how a producer made its grid
    // (interpolationType, Table 12-2 row 13, is the method a reader should
    // use, and only nearestneighbor is allowed), so the regridding is said in
    // methodWaterLevelProduct (Table 12-2 row 8: "forecast method or model, etc.").
    private static string RegridText(NetCdfWaterLevelGrid grid)
    {
        if (grid.Regridder is not { } regridder)
        {
            return string.Empty;
        }

        var method = grid.Geometry == NetCdfGridGeometry.Curvilinear
            ? "bilinearly within the cells of the model's curvilinear grid"
            : "barycentrically within the triangles of the model's mesh";
        return string.Create(CultureInfo.InvariantCulture,
            $", interpolated linearly ({method}, without extrapolation) to a regular grid of {regridder.Grid.SpacingLatitudinal:0.#########}° cells");
    }

    /// <summary>
    /// The offset to add at each node of the grid kept: the constant
    /// <see cref="S104ConversionOptions.DatumOffset"/>, or
    /// <see cref="S104ConversionOptions.DatumOffsetGrid"/> sampled at each node
    /// once, with why a node has none.
    /// </summary>
    private static NodeOffsetTable NodeOffsets(GridMetadata kept, S104ConversionOptions options)
    {
        if (options.DatumOffsetGrid is not { } offsetGrid)
        {
            return new NodeOffsetTable(kept, options.DatumOffset, null, null, null);
        }

        int count = kept.NumRows * kept.NumColumns;
        var values = new double[count];
        var status = new DatumOffsetGrid.SampleStatus[count];
        for (int node = 0; node < count; node++)
        {
            var (latitude, longitude) = NodePosition(kept, node);
            status[node] = offsetGrid.Sample(latitude, longitude, out values[node]);
        }

        return new NodeOffsetTable(kept, 0, values, status, offsetGrid);
    }

    private static (double Latitude, double Longitude) NodePosition(GridMetadata grid, int node) =>
        (grid.OriginLatitude + (node / grid.NumColumns * grid.SpacingLatitudinal),
            grid.OriginLongitude + (node % grid.NumColumns * grid.SpacingLongitudinal));

    private static string Position(GridMetadata grid, int node)
    {
        var (latitude, longitude) = NodePosition(grid, node);
        return string.Create(CultureInfo.InvariantCulture, $"latitude {latitude:0.######}, longitude {longitude:0.######}");
    }

    private sealed class NodeOffsetTable(
        GridMetadata kept,
        double constant,
        double[]? values,
        DatumOffsetGrid.SampleStatus[]? status,
        DatumOffsetGrid? offsetGrid)
    {
        public double At(int node) => values is null ? constant : values[node];

        /// <summary>
        /// Refuses a node written with a height that has no offset or one out
        /// of range, and returns the range of offsets applied.
        /// </summary>
        public DatumOffsetRange? Check(bool[] written)
        {
            if (values is null || status is null || offsetGrid is null)
            {
                return constant == 0 ? null : new DatumOffsetRange(constant, constant);
            }

            int outside = 0, missing = 0, nodes = 0, tooLarge = 0;
            int firstUnavailable = -1, firstTooLarge = -1;
            double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
            for (int node = 0; node < written.Length; node++)
            {
                if (!written[node])
                {
                    continue;
                }

                nodes++;
                switch (status[node])
                {
                    case DatumOffsetGrid.SampleStatus.Outside:
                        outside++;
                        break;
                    case DatumOffsetGrid.SampleStatus.Missing:
                        missing++;
                        break;
                    default:
                        if (Math.Abs(values[node]) > S104ConversionOptions.MaxDatumOffset)
                        {
                            tooLarge++;
                            firstTooLarge = firstTooLarge < 0 ? node : firstTooLarge;
                        }

                        minimum = Math.Min(minimum, values[node]);
                        maximum = Math.Max(maximum, values[node]);
                        continue;
                }

                firstUnavailable = firstUnavailable < 0 ? node : firstUnavailable;
            }

            if (firstUnavailable >= 0)
            {
                var grid = offsetGrid.Grid;
                double north = grid.OriginLatitude + ((grid.NumRows - 1) * grid.SpacingLatitudinal);
                double east = grid.OriginLongitude + ((grid.NumColumns - 1) * grid.SpacingLongitudinal);
                var why = status[firstUnavailable] == DatumOffsetGrid.SampleStatus.Outside
                    ? "outside the grid"
                    : "next to a missing offset";
                var detail = string.Create(CultureInfo.InvariantCulture,
                    $"{outside + missing} of the {nodes} grid nodes written with a water level have no datum offset: {outside} lie outside the datum offset grid and {missing} interpolate from a missing offset (a fill value). " +
                    $"The first is at {Position(kept, firstUnavailable)} ({why}). The offset grid's nodes span {grid.OriginLongitude:0.######},{grid.OriginLatitude:0.######},{east:0.######},{north:0.######} (west,south,east,north); offsets aren't extrapolated or skipped.");
                throw new GridConversionException(
                    GridConversionError.DatumOffsetUnavailable,
                    $"{detail} Give an offset grid that covers every node written, or keep a smaller area.",
                    detail);
            }

            if (firstTooLarge >= 0)
            {
                var message = string.Create(CultureInfo.InvariantCulture,
                    $"The datum offset grid gives {tooLarge} of the {nodes} grid nodes written with a water level an offset over {S104ConversionOptions.MaxDatumOffset:0} m either way, the first {values[firstTooLarge]:+0.###;-0.###} m at {Position(kept, firstTooLarge)}: " +
                    $"a vertical datum offset at sea is a few metres, so the grid is likely in the wrong units or for another datum (an ellipsoid).");
                throw new GridConversionException(GridConversionError.DatumOffsetOutOfRange, message, message);
            }

            return nodes == 0 ? null : new DatumOffsetRange(minimum, maximum);
        }
    }
}
