using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// Converts surface currents in a NetCDF-CF model file
/// (<see cref="NetCdfCurrentGrid"/>) to an S-111 Edition 2.0.0 dataset: data
/// coding format 2 (regular grid) for <see cref="S111GriddedWriter"/> from a
/// regular latitude/longitude grid, and data coding format 3 (ungeorectified
/// grid) for <see cref="S111UngeorectifiedGridWriter"/> from the points of a
/// curvilinear grid or an unstructured mesh.
/// </summary>
/// <remarks>
/// <para>
/// It keeps the times and nodes asked for (<see cref="S111ConversionOptions"/>)
/// and writes the speeds in knots, rounded to 0.01 kn, and the directions
/// toward which the current flows, in degrees true rounded to 0.1° (S-111
/// Ed 2.0.0 Annex A: the maximum resolutions), as
/// <see cref="NetCdfCurrentGrid.ReadCurrents"/> gives them. A node missing in
/// the file is written as the fill value.
/// </para>
/// <para>
/// <b>Coding format.</b> A regular grid keeps its grid: the bounding box
/// crops it to the rows and columns inside. A curvilinear grid or a mesh is
/// written at the model's own points, never interpolated: S-111 Ed 2.0.0
/// Table 10-1 and Table 4-1 type (c) cover "ungeorectified gridded data or
/// point set data", each node with its position in
/// <c>Positioning/geometryValues</c> (§10.2.2.6). The bounding box keeps the
/// points inside it, and a point missing at every time kept (land) is left
/// out. A point set wider than 180° of longitude is refused, since its
/// bounds can't be told from an antimeridian crossing.
/// </para>
/// <para>
/// The depth is the level the grid read: <c>depthTypeIndex</c> 1 (height or
/// depth, S-111 Ed 2.0.0 Table 12-11), <c>surfaceCurrentDepth</c> the
/// negative of <see cref="NetCdfCurrentGrid.Depth"/> (a height on an axis
/// directed up, Annex E-6.1), measured from <c>verticalDatum</c> 48, the sea
/// surface (Table 12-8). A grid whose depth is unknown is refused rather
/// than guessed. S-111 has no datum for the values themselves.
/// </para>
/// <para>
/// The metadata: the issue time from the options, else the file's
/// <c>forecast_reference_time</c>, <c>date_issued</c> or <c>date_created</c>,
/// else now (<see cref="S111ConversionResult.IssueTimeSource"/> says which);
/// <c>methodCurrentsProduct</c> naming the model, source, variables, level,
/// the points written and <see cref="S111ConversionOptions.ConvertedBy"/>,
/// starting with <see cref="MethodPrefix"/> and saying the output is not an
/// official product and not for navigation; EPSG:4326.
/// </para>
/// </remarks>
public static class NetCdfCurrentConverter
{
    /// <summary>The start of a converted dataset's <c>methodCurrentsProduct</c> (S-111 Table 12-2).</summary>
    public const string MethodPrefix = "Surface currents converted from NetCDF model output";

    private const string Product = "S-111";

    /// <summary>
    /// Builds the S-111 dataset. Synchronous: it reads the currents of the
    /// times kept from the file; the token cancels between reads.
    /// </summary>
    /// <param name="grid">The current grid.</param>
    /// <param name="options">What to keep and the metadata to write.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>The dataset and what was chosen.</returns>
    /// <exception cref="ArgumentException">
    /// An option is out of range: a data dynamicity other than 1 to 10, a
    /// step that isn't positive, or a box or time range the wrong way round.
    /// </exception>
    /// <exception cref="GridConversionException">
    /// The times or area chosen hold nothing, the times are uneven or the
    /// step can't be kept, every current chosen is missing, or the depth of
    /// the currents is unknown.
    /// </exception>
    /// <exception cref="UnsupportedGridException">The points kept span more than 180° of longitude.</exception>
    public static S111ConversionResult Convert(
        NetCdfCurrentGrid grid,
        S111ConversionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        if (grid.Depth is not { } depth)
        {
            var message = $"The file doesn't say at what depth the currents in '{grid.VariableNames[0]}' and '{grid.VariableNames[1]}' are " +
                "(no vertical coordinate), and S-111 must state it (surfaceCurrentDepth); give the depth in metres below the sea surface.";
            throw new GridConversionException(GridConversionError.UnknownDepth, message, message);
        }

        var from = options.From is { } f ? GridConversion.AsUtc(f) : (DateTime?)null;
        var to = options.To is { } t ? GridConversion.AsUtc(t) : (DateTime?)null;
        var indices = GridConversion.SelectTimes(grid.Times, from, to, options.Step, Product);
        var times = indices.Select(index => DateTime.SpecifyKind(grid.Times[index], DateTimeKind.Utc)).ToList();
        var (issued, issueSource) = GridConversion.ResolveIssueTime(
            options.IssueTime, grid.ReferenceTime, grid.DateIssued, grid.DateCreated, options.TimeProvider);
        var issueDate = issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var issueTime = issued.ToString("HHmmss'Z'", CultureInfo.InvariantCulture);

        // An upward axis from the sea surface: a depth below it is negative (S-111 Annex E-6.1).
        float surfaceCurrentDepth = depth == 0 ? 0f : (float)-depth;
        var method = MethodText(grid, depth, options);

        if (grid.Grid is not { } regular)
        {
            var stations = ConvertPoints(grid, indices, times, options.Bounds, cancellationToken);
            var pointSet = new S111StationSeriesDataset
            {
                HorizontalCRS = 4326,
                IssueDate = issueDate,
                IssueTime = issueTime,
                DataCodingFormat = 3,
                DataDynamicity = options.DataDynamicity,
                DepthTypeIndex = 1,
                SurfaceCurrentDepth = surfaceCurrentDepth,
                VerticalDatum = (int)VerticalDatum.SeaSurface,
                MethodCurrentsProduct = method,
                Stations = stations,
                MinTime = times[0],
                MaxTime = times[^1],
            };
            return new S111ConversionResult(
                new S111DatasetData.StationSeries(pointSet), issued, issueSource, times, grid.Geometry, null, stations.Count, depth);
        }

        var window = GridConversion.WindowFor(regular, options.Bounds);
        var kept = window.Of(regular);

        var coverages = new List<SurfaceCurrentCoverage>(indices.Count);
        bool anyCurrent = false;
        for (int i = 0; i < indices.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var step = grid.ReadCurrents(indices[i], cancellationToken);
            var speeds = GridConversion.Crop(step.Speeds.ToArray(), regular, window);
            var directions = GridConversion.Crop(step.Directions.ToArray(), regular, window);

            var values = new SurfaceCurrentValue[speeds.Length];
            for (int node = 0; node < values.Length; node++)
            {
                values[node] = Rounded(speeds[node], directions[node]);
                anyCurrent |= !float.IsNaN(values[node].Speed);
            }

            coverages.Add(new SurfaceCurrentCoverage
            {
                OriginLatitude = kept.OriginLatitude,
                OriginLongitude = kept.OriginLongitude,
                SpacingLatitudinal = kept.SpacingLatitudinal,
                SpacingLongitudinal = kept.SpacingLongitudinal,
                NumPointsLatitudinal = kept.NumRows,
                NumPointsLongitudinal = kept.NumColumns,
                TimePoint = times[i],
                Values = values,
            });
        }

        if (!anyCurrent)
        {
            throw NoValues(grid);
        }

        var dataset = new S111Dataset
        {
            HorizontalCRS = 4326,
            IssueDate = issueDate,
            IssueTime = issueTime,
            DataCodingFormat = 2,
            DataDynamicity = options.DataDynamicity,
            DepthTypeIndex = 1,
            SurfaceCurrentDepth = surfaceCurrentDepth,
            VerticalDatum = (int)VerticalDatum.SeaSurface,
            MethodCurrentsProduct = method,
            Coverages = coverages,
        };

        return new S111ConversionResult(
            new S111DatasetData.GriddedCoverage(dataset), issued, issueSource, times, grid.Geometry, kept, kept.NumRows * kept.NumColumns, depth);
    }

    // The points of a curvilinear grid or a mesh, each a node of data coding
    // format 3 with its own position and the currents of the times kept. A
    // point outside the box, or missing at every time kept (land), is left out.
    private static List<SurfaceCurrentStation> ConvertPoints(
        NetCdfCurrentGrid grid,
        IReadOnlyList<int> indices,
        IReadOnlyList<DateTime> times,
        BoundingBox? bounds,
        CancellationToken cancellationToken)
    {
        var points = grid.Points;
        var inside = new List<int>();
        for (int point = 0; point < points.Count; point++)
        {
            var (latitude, longitude) = points[point];
            if (bounds is null ||
                (latitude >= bounds.SouthLatitude && latitude <= bounds.NorthLatitude &&
                    longitude >= bounds.WestLongitude && longitude <= bounds.EastLongitude))
            {
                inside.Add(point);
            }
        }

        if (inside.Count == 0 && bounds is not null)
        {
            var detail = string.Create(CultureInfo.InvariantCulture,
                $"the file's {points.Count} points span {points.Min(p => p.Longitude):0.######},{points.Min(p => p.Latitude):0.######},{points.Max(p => p.Longitude):0.######},{points.Max(p => p.Latitude):0.######} (west,south,east,north).");
            throw new GridConversionException(
                GridConversionError.NoNodeInBounds,
                $"The bounding box {GridConversion.FormatBox(bounds)} holds no point; {detail}",
                detail,
                bounds: bounds);
        }

        var speeds = new float[inside.Count][];
        var directions = new float[inside.Count][];
        for (int node = 0; node < inside.Count; node++)
        {
            speeds[node] = new float[indices.Count];
            directions[node] = new float[indices.Count];
        }

        for (int time = 0; time < indices.Count; time++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var step = grid.ReadCurrents(indices[time], cancellationToken);
            for (int node = 0; node < inside.Count; node++)
            {
                var value = Rounded(step.Speeds[inside[node]], step.Directions[inside[node]]);
                speeds[node][time] = value.Speed;
                directions[node][time] = value.Direction;
            }
        }

        var interval = times.Count > 1 ? times[1] - times[0] : TimeSpan.Zero;
        var stations = new List<SurfaceCurrentStation>(inside.Count);
        for (int node = 0; node < inside.Count; node++)
        {
            if (speeds[node].All(float.IsNaN))
            {
                continue;
            }

            var (latitude, longitude) = points[inside[node]];
            stations.Add(new SurfaceCurrentStation
            {
                Identifier = string.Create(CultureInfo.InvariantCulture, $"Node_{stations.Count + 1:D3}"),
                Latitude = latitude,
                Longitude = longitude,
                StartTime = times[0],
                EndTime = times[^1],
                TimeRecordInterval = interval,
                SampleTimes = times,
                NumberOfTimes = times.Count,
                SpeedsKnots = speeds[node],
                DirectionsDegreesTrue = directions[node],
            });
        }

        if (stations.Count == 0)
        {
            throw NoValues(grid);
        }

        // The bounds of a point set are its westmost and eastmost points; a set
        // wider than half the globe may cross the antimeridian, where they'd be wrong.
        if (stations.Max(s => s.Longitude) - stations.Min(s => s.Longitude) > 180)
        {
            throw new UnsupportedGridException(
                "The points span more than 180° of longitude, so they may cross the antimeridian, which isn't supported for point sets; keep a part of them with a bounding box.");
        }

        return stations;
    }

    private static GridConversionException NoValues(NetCdfCurrentGrid grid)
    {
        var message = $"Variables '{grid.VariableNames[0]}' and '{grid.VariableNames[1]}' have no current in the selected times and area: every value is missing (land or fill values).";
        return new GridConversionException(GridConversionError.NoValues, message, message);
    }

    // S-111 Ed 2.0.0 Annex A: speed to 0.01 kn, direction to 0.1°, which
    // wraps 359.95° and above to 0°.
    private static SurfaceCurrentValue Rounded(float speed, float direction)
    {
        if (float.IsNaN(speed) || float.IsNaN(direction))
        {
            return new SurfaceCurrentValue(float.NaN, float.NaN);
        }

        var roundedDirection = Math.Round(direction, 1, MidpointRounding.AwayFromZero);
        return new SurfaceCurrentValue(
            (float)Math.Round(speed, 2, MidpointRounding.AwayFromZero),
            roundedDirection >= 360 ? 0f : (float)roundedDirection);
    }

    private static void Validate(S111ConversionOptions options)
    {
        // S-111 Edition 2.0.0 Table 12-10.
        if (options.DataDynamicity is < 1 or > 10)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.DataDynamicity, "The data dynamicity must be 1 to 10 (S-111 Edition 2.0.0 Table 12-10).");
        }

        GridConversion.ValidateSelection(options.From, options.To, options.Step, options.Bounds, nameof(options));
    }

    private static string MethodText(NetCdfCurrentGrid grid, double depth, S111ConversionOptions options)
    {
        var sourceName = options.SourceName;
        var model = grid.Title ?? grid.Source ?? grid.Institution;
        var source = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : $"{sourceName}, ";
        var standardNames = grid.StandardNames.All(name => name is not null)
            ? $" ({string.Join(", ", grid.StandardNames)})"
            : string.Empty;
        var from = grid.Components == NetCdfCurrentComponents.Velocity
            ? grid.RotatedToEastAndNorth ? "velocity along the grid's axes, turned to east and north by the grid angle," : "eastward and northward velocity"
            : "speed and direction";
        var points = grid.Geometry switch
        {
            NetCdfGridGeometry.Curvilinear => $"at the curvilinear grid's own points ({string.Join(", ", grid.CoordinateNames)}{(grid.AveragedFromStaggeredPoints ? "; u and v averaged from their staggered points" : string.Empty)}), not interpolated, ",
            NetCdfGridGeometry.Unstructured => $"at the mesh's own points ({string.Join(", ", grid.CoordinateNames)}), not interpolated, ",
            _ => string.Empty,
        };
        return $"{MethodPrefix}{(model is null ? string.Empty : $" ({model})")}: {source}variables {string.Join(", ", grid.VariableNames)}{standardNames}, " +
            string.Create(CultureInfo.InvariantCulture, $"level {depth:0.###} m below the sea surface, ") +
            $"{points}from {from} to speed in knots and the direction the current flows toward ({options.ConvertedBy}). " +
            "Not an official product; not for navigation.";
    }
}
