using System.Globalization;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Writing;

/// <summary>
/// Encodes an <see cref="S102Dataset"/> in the S-102 Edition 3.0.0 HDF5
/// layout (S-102 Ed 3.0.0 §10.2) that <see cref="S102DatasetReader"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The result is an HDF5 tree, independent of any HDF5 library; write it
/// with an HDF5 backend such as <c>PureHdfWriter.Write</c> from
/// <c>EncDotNet.S100.Hdf5.PureHdf</c>.
/// </para>
/// <para>
/// The file has the root metadata of Table 10-2, a <c>Group_F</c> feature
/// information group (§10.2.2, §10.2.3), and a <c>BathymetryCoverage</c>
/// feature container (Table 10-4) with one <c>BathymetryCoverage.01</c>
/// instance (Table 10-6) whose <c>Group_001</c> (Table 10-7) holds the
/// two-dimensional <c>values</c> compound of <c>depth</c> and
/// <c>uncertainty</c> (§10.2.7), south row first.
/// </para>
/// <para>
/// Grid points are cell centres (<c>dataOffsetCode</c> 5), so the bounding
/// boxes are the outermost cell boundaries: half a cell outside the outer
/// grid points. The instance bounding box is in the dataset's horizontal
/// CRS; the root bounding box is in decimal degrees of the CRS's
/// geographic base (Table 10-2, Note 3), computed along the grid's edges
/// for a projected (UTM or UPS) CRS. A UPS grid that holds its pole has a
/// root bounding box from the pole to its farthest latitude, all the way
/// round in longitude.
/// </para>
/// <para>
/// The horizontal CRS must be one S-102 Ed 3.0.0 Table 5-1 lists
/// (<see cref="S102HorizontalCrs.IsAllowed"/>): WGS 84, a WGS 84 UTM zone
/// or WGS 84 UPS. The writer doesn't reproject; a grid on another datum,
/// such as NAD83 or ETRS89, is refused with the Table 5-1 CRS to use
/// instead (<see cref="S102HorizontalCrs.Wgs84Equivalent"/>).
/// </para>
/// <para>
/// No <c>QualityOfBathymetryCoverage</c> is written (multiplicity 0..1,
/// §10.2.8), so <c>Group_F/featureCode</c> names only
/// <c>BathymetryCoverage</c>.
/// </para>
/// </remarks>
public static class S102DatasetWriter
{
    /// <summary>The <c>productSpecification</c> the writer declares (S-102 Ed 3.0.0 Table 10-2).</summary>
    public const string ProductSpecification = "INT.IHO.S-102.3.0.0";

    /// <summary>
    /// The S-102 fill value for <c>depth</c> and <c>uncertainty</c>
    /// (S-102 Ed 3.0.0 Table 10-3): a cell without data.
    /// </summary>
    public const float FillValue = 1_000_000f;

    /// <summary>
    /// The <c>verticalCS</c> the writer declares: EPSG 6498, depth in metres,
    /// positive down (S-102 Ed 3.0.0 Table 10-2, the only allowed value).
    /// </summary>
    public const int VerticalCS = 6498;

    private const string SpecReference = "S-102 Edition 3.0.0 §10.2";

    // S-102 Ed 3.0.0 Table 10-7: timePoint is always the fill value.
    private const string TimePointFillValue = "00010101T000000Z";

    // Points sampled along each edge when reprojecting a projected grid's
    // footprint: a UTM rectangle's edges are curves in latitude/longitude.
    private const int EdgeSamples = 32;

    /// <summary>
    /// Encodes a dataset with one bathymetry coverage.
    /// </summary>
    /// <param name="dataset">
    /// The dataset. It needs exactly one coverage, an
    /// <see cref="S102Dataset.HorizontalCRS"/> from S-102 Ed 3.0.0 Table 5-1
    /// (EPSG:4326, a WGS 84 UTM zone, or WGS 84 UPS North or South), an
    /// <see cref="S102Dataset.VerticalDatum"/> from the S-100 vertical datum
    /// codes S-102 allows (1 to 30 and 44), and an
    /// <see cref="S102Dataset.IssueDate"/> in ISO 8601 (<c>yyyyMMdd</c>).
    /// The coverage's origin is the south-west grid point, its spacings are
    /// positive, and its values are row-major from the south row, one per
    /// grid point; depths are metres positive down, and
    /// <see cref="FillValue"/> marks a cell without data.
    /// <see cref="S102Dataset.DeclaredProductSpecification"/>,
    /// <see cref="S102Dataset.GeographicIdentifier"/> (which S-102 doesn't
    /// use, §10.2.1), <see cref="S102Dataset.AxisOrder"/> and
    /// <see cref="BathymetryCoverage.GroupPath"/> are ignored.
    /// </param>
    /// <returns>The file's root group.</returns>
    /// <exception cref="ArgumentException">The dataset can't be encoded; the message says why.</exception>
    public static Hdf5WriteGroup Encode(S102Dataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        Validate(dataset);

        // Validate guarantees these.
        int crs = dataset.HorizontalCRS ?? 0;
        int verticalDatum = dataset.VerticalDatum ?? 0;
        var coverage = dataset.Coverages[0];
        var projection = GridProjection.TryFrom(crs);
        var cells = CellBounds.Of(coverage);
        var (south, west, north, east) = projection is not null ? GeographicBounds(projection, cells) : cells.ClampedToWorld();

        var root = new Hdf5WriteGroup()
            .SetAttribute("productSpecification", ProductSpecification)
            .SetAttribute("issueDate", dataset.IssueDate ?? string.Empty);
        SetIfPresent(root, "issueTime", dataset.IssueTime);
        root.SetAttribute("horizontalCRS", crs);
        SetIfPresent(root, "epoch", dataset.Epoch);
        root.SetAttribute("westBoundLongitude", Down(west))
            .SetAttribute("eastBoundLongitude", Up(east))
            .SetAttribute("southBoundLatitude", Down(south))
            .SetAttribute("northBoundLatitude", Up(north));
        SetIfPresent(root, "metadata", dataset.Metadata);
        root.SetAttribute("verticalCS", VerticalCS)
            .SetEnumAttribute("verticalCoordinateBase", S102VerticalCoordinateBase.VerticalDatum)
            .SetEnumAttribute("verticalDatumReference", S102VerticalDatumReference.S100VerticalDatum)
            .SetAttribute("verticalDatum", (ushort)verticalDatum);

        WriteFeatureInformation(root.Group("Group_F"));

        string[] axisNames = projection is null ? ["Longitude", "Latitude"] : ["Easting", "Northing"];
        var container = root.Group("BathymetryCoverage")
            .SetEnumAttribute("dataCodingFormat", S102DataCodingFormat.RegularGrid)
            .SetAttribute("dimension", (byte)2)
            .SetEnumAttribute("commonPointRule", S102CommonPointRule.Low)
            .SetAttribute("horizontalPositionUncertainty", -1.0f)
            .SetAttribute("verticalUncertainty", -1.0f)
            .SetAttribute("numInstances", (byte)1)
            .SetEnumAttribute("sequencingRule.type", S102SequencingRuleType.Linear)
            .SetAttribute("sequencingRule.scanDirection", string.Join(", ", axisNames))
            .SetEnumAttribute("interpolationType", S102InterpolationType.NearestNeighbor)
            .SetEnumAttribute("dataOffsetCode", S102DataOffsetCode.CellCentre)
            .SetDataset("axisNames", axisNames);

        var instance = container.Group("BathymetryCoverage.01")
            .SetAttribute("westBoundLongitude", Down(cells.West))
            .SetAttribute("eastBoundLongitude", Up(cells.East))
            .SetAttribute("southBoundLatitude", Down(cells.South))
            .SetAttribute("northBoundLatitude", Up(cells.North))
            .SetAttribute("numGRP", (byte)1)
            .SetAttribute("gridOriginLongitude", coverage.OriginLongitude)
            .SetAttribute("gridOriginLatitude", coverage.OriginLatitude)
            .SetAttribute("gridSpacingLongitudinal", coverage.SpacingLongitudinal)
            .SetAttribute("gridSpacingLatitudinal", coverage.SpacingLatitudinal)
            .SetAttribute("numPointsLongitudinal", (uint)coverage.NumPointsLongitudinal)
            .SetAttribute("numPointsLatitudinal", (uint)coverage.NumPointsLatitudinal)
            .SetAttribute("startSequence", "0,0");

        WriteValues(instance.Group("Group_001"), coverage);
        return root;
    }

    private static void Validate(S102Dataset dataset)
    {
        if (dataset.VerticalDatum is not { } datum || !IsS102VerticalDatum(datum))
        {
            throw Invalid(dataset.VerticalDatum is null
                ? "The dataset has no vertical datum; S-102 requires an S-100 vertical datum code (Table 10-2)."
                : $"Vertical datum {dataset.VerticalDatum} isn't one S-102 allows; give an S-100 vertical datum code from 1 to 30, or 44 (Table 10-2).");
        }

        if (dataset.HorizontalCRS is not { } crs)
        {
            throw Invalid("The dataset has no horizontal CRS; S-102 requires an EPSG code (Table 10-2).");
        }

        if (!S102HorizontalCrs.IsAllowed(crs))
        {
            throw Invalid(UnsupportedCrsMessage(crs));
        }

        if (!Iso8601Text.IsCalendarDate(dataset.IssueDate))
        {
            throw Invalid(string.IsNullOrEmpty(dataset.IssueDate)
                ? "The dataset has no issue date."
                : $"Issue date '{dataset.IssueDate}' isn't an ISO 8601 date such as 20260301.");
        }

        if (dataset.IssueTime is { } issueTime && !Iso8601Text.IsTimeOfDay(issueTime))
        {
            throw Invalid($"Issue time '{issueTime}' isn't an ISO 8601 time of day such as 120000Z.");
        }

        if (dataset.Coverages.Count != 1)
        {
            throw Invalid(
                $"The dataset has {dataset.Coverages.Count} coverages; the writer needs exactly one. " +
                "S-102 uses several BathymetryCoverage instances only for different vertical datums over one grid (§10.2.5).");
        }

        ValidateCoverage(dataset.Coverages[0], crs);
    }

    private static void ValidateCoverage(BathymetryCoverage coverage, int crs)
    {
        if (coverage.NumPointsLatitudinal < 1 || coverage.NumPointsLongitudinal < 1)
        {
            throw Invalid($"The grid has {coverage.NumPointsLatitudinal} x {coverage.NumPointsLongitudinal} points; it needs at least one in each direction.");
        }

        long expected = (long)coverage.NumPointsLatitudinal * coverage.NumPointsLongitudinal;
        if (coverage.Values.LongLength != expected)
        {
            throw Invalid(
                $"The grid has {coverage.Values.LongLength} values, not {expected} " +
                $"({coverage.NumPointsLatitudinal} rows x {coverage.NumPointsLongitudinal} columns).");
        }

        if (!(double.IsFinite(coverage.SpacingLatitudinal) && coverage.SpacingLatitudinal > 0) ||
            !(double.IsFinite(coverage.SpacingLongitudinal) && coverage.SpacingLongitudinal > 0))
        {
            throw Invalid(
                $"The grid spacing ({Format(coverage.SpacingLatitudinal)}, {Format(coverage.SpacingLongitudinal)}) must be positive; " +
                "the origin is the south-west grid point.");
        }

        if (coverage.StartSequence is { } start && start.Replace(" ", string.Empty, StringComparison.Ordinal) != "0,0")
        {
            throw Invalid($"Start sequence '{start}' can't be written; S-102 starts at the lower-left grid point, \"0,0\" (Table 10-6).");
        }

        double farLatitude = coverage.OriginLatitude + (coverage.SpacingLatitudinal * (coverage.NumPointsLatitudinal - 1));
        double farLongitude = coverage.OriginLongitude + (coverage.SpacingLongitudinal * (coverage.NumPointsLongitudinal - 1));
        if (!double.IsFinite(coverage.OriginLatitude) || !double.IsFinite(coverage.OriginLongitude))
        {
            throw Invalid("The grid origin isn't a finite position.");
        }

        if (GridProjection.TryFrom(crs) is not { } projection)
        {
            if (coverage.OriginLatitude < -90 || farLatitude > 90 || coverage.OriginLongitude < -180 || farLongitude > 180)
            {
                throw Invalid(
                    $"The grid points run from ({Format(coverage.OriginLatitude)}, {Format(coverage.OriginLongitude)}) to " +
                    $"({Format(farLatitude)}, {Format(farLongitude)}); they must lie within latitude [-90, 90] and longitude [-180, 180].");
            }
        }
        else if (coverage.OriginLongitude < 0 || farLongitude > projection.MaxEasting ||
            coverage.OriginLatitude < 0 || farLatitude > projection.MaxNorthing)
        {
            throw Invalid(
                $"The grid points run from easting {Format(coverage.OriginLongitude)} m, northing {Format(coverage.OriginLatitude)} m " +
                $"to easting {Format(farLongitude)} m, northing {Format(farLatitude)} m; EPSG:{crs} needs eastings in " +
                $"[0, {Format(projection.MaxEasting)}] m and northings in [0, {Format(projection.MaxNorthing)}] m.");
        }

        for (long index = 0; index < coverage.Values.LongLength; index++)
        {
            var value = coverage.Values[index];
            if (!float.IsFinite(value.Depth) || !float.IsFinite(value.Uncertainty) || value.Uncertainty < 0)
            {
                long row = index / coverage.NumPointsLongitudinal;
                long column = index % coverage.NumPointsLongitudinal;
                throw Invalid(
                    $"The value at row {row}, column {column} has depth {Format(value.Depth)} and uncertainty {Format(value.Uncertainty)}; " +
                    $"both must be finite and the uncertainty not negative. Use {Format(FillValue)} for a missing value (Table 10-3).");
            }
        }
    }

    /// <summary>
    /// The latitude and longitude range of a projected rectangle, sampled
    /// along its edges. For a polar projection, the point of each edge
    /// nearest the pole is sampled too, and a rectangle that holds the pole
    /// reaches it and spans every longitude.
    /// </summary>
    private static (double South, double West, double North, double East) GeographicBounds(GridProjection projection, CellBounds cells)
    {
        double south = double.MaxValue;
        double west = double.MaxValue;
        double north = double.MinValue;
        double east = double.MinValue;
        void Add(double x, double y)
        {
            var position = projection.Reverse(x, y);
            south = Math.Min(south, position.Latitude);
            north = Math.Max(north, position.Latitude);
            west = Math.Min(west, position.Longitude);
            east = Math.Max(east, position.Longitude);
        }

        for (int step = 0; step <= EdgeSamples; step++)
        {
            double fraction = (double)step / EdgeSamples;
            double easting = cells.West + ((cells.East - cells.West) * fraction);
            double northing = cells.South + ((cells.North - cells.South) * fraction);
            Add(easting, cells.South);
            Add(easting, cells.North);
            Add(cells.West, northing);
            Add(cells.East, northing);
        }

        if (projection.Pole is { } pole)
        {
            double nearestEasting = Math.Clamp(pole.Easting, cells.West, cells.East);
            double nearestNorthing = Math.Clamp(pole.Northing, cells.South, cells.North);
            Add(nearestEasting, cells.South);
            Add(nearestEasting, cells.North);
            Add(cells.West, nearestNorthing);
            Add(cells.East, nearestNorthing);
            if (nearestEasting == pole.Easting && nearestNorthing == pole.Northing)
            {
                south = Math.Min(south, pole.Latitude);
                north = Math.Max(north, pole.Latitude);
                west = -180;
                east = 180;
            }
        }

        return (south, west, north, east);
    }

    /// <summary>Why a CRS outside Table 5-1 can't be written, with the CRS to use instead when there's one.</summary>
    private static string UnsupportedCrsMessage(int crs)
    {
        string name = S102HorizontalCrs.Name(crs) is { } known ? $" ({known})" : string.Empty;
        string message =
            $"Horizontal CRS EPSG:{crs}{name} can't be written; S-102 Edition 3.0.0 allows only " +
            $"{S102HorizontalCrs.AllowedDescription} (Table 5-1). The writer doesn't reproject.";
        if (S102HorizontalCrs.Wgs84Equivalent(crs) is { } suggestion)
        {
            message +=
                $" The matching Table 5-1 CRS is EPSG:{suggestion} ({S102HorizontalCrs.Name(suggestion)}). " +
                $"The datums differ by about a metre, so labelling the grid EPSG:{suggestion} without a datum shift is the data producer's decision.";
        }

        return message;
    }

    internal static bool IsS102VerticalDatum(int code) => code is (>= 1 and <= 30) or 44;

    private static void WriteFeatureInformation(Hdf5WriteGroup groupF)
    {
        // S-102 Ed 3.0.0 Table 10-3; every cell is a string (S-100 Part 10c §9.5).
        string fill = FillValue.ToString("0", CultureInfo.InvariantCulture);
        FeatureAttributeRow[] rows =
        [
            new()
            {
                Code = "depth",
                Name = "depth",
                UnitOfMeasure = "metres",
                FillValue = fill,
                Datatype = "H5T_FLOAT",
                Lower = "-14",
                Upper = "11050",
                Closure = "closedInterval",
            },
            new()
            {
                Code = "uncertainty",
                Name = "uncertainty",
                UnitOfMeasure = "metres",
                FillValue = fill,
                Datatype = "H5T_FLOAT",
                Lower = "0",
                Upper = string.Empty,
                Closure = "geSemiInterval",
            },
        ];

        groupF
            .SetDataset("featureCode", ["BathymetryCoverage"])
            .SetDataset("BathymetryCoverage", rows);
    }

    private static void WriteValues(Hdf5WriteGroup group, BathymetryCoverage coverage)
    {
        var source = coverage.Values;
        var rows = new Value[source.Length];
        float minDepth = float.MaxValue;
        float maxDepth = float.MinValue;
        float minUncertainty = float.MaxValue;
        float maxUncertainty = float.MinValue;
        for (int index = 0; index < source.Length; index++)
        {
            var value = source[index];
            rows[index] = new Value { Depth = value.Depth, Uncertainty = value.Uncertainty };
            if (value.Depth != FillValue)
            {
                minDepth = Math.Min(minDepth, value.Depth);
                maxDepth = Math.Max(maxDepth, value.Depth);
            }

            if (value.Uncertainty != FillValue)
            {
                minUncertainty = Math.Min(minUncertainty, value.Uncertainty);
                maxUncertainty = Math.Max(maxUncertainty, value.Uncertainty);
            }
        }

        // Table 10-7: with no values, the minimum and maximum are the fill value.
        group
            .SetAttribute("minimumDepth", minDepth <= maxDepth ? minDepth : FillValue)
            .SetAttribute("maximumDepth", minDepth <= maxDepth ? maxDepth : FillValue)
            .SetAttribute("minimumUncertainty", minUncertainty <= maxUncertainty ? minUncertainty : FillValue)
            .SetAttribute("maximumUncertainty", minUncertainty <= maxUncertainty ? maxUncertainty : FillValue)
            .SetAttribute("timePoint", TimePointFillValue)
            .SetDataset("values", rows, (ulong)coverage.NumPointsLatitudinal, (ulong)coverage.NumPointsLongitudinal);
    }

    // The bounds are single precision; round them outwards so the grid's
    // double-precision footprint stays inside them.
    private static float Down(double value) => (float)value > value ? MathF.BitDecrement((float)value) : (float)value;

    private static float Up(double value) => (float)value < value ? MathF.BitIncrement((float)value) : (float)value;

    private static void SetIfPresent(Hdf5WriteGroup group, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            group.SetAttribute(name, value);
        }
    }

    private static string Format(double value) => value.ToString("G", CultureInfo.InvariantCulture);

    private static ArgumentException Invalid(string message) =>
        new($"{message} ({SpecReference})", "dataset");

    /// <summary>The outermost cell boundaries of a grid, in its CRS.</summary>
    private readonly record struct CellBounds(double South, double West, double North, double East)
    {
        public static CellBounds Of(BathymetryCoverage coverage)
        {
            double halfLatitude = coverage.SpacingLatitudinal / 2;
            double halfLongitude = coverage.SpacingLongitudinal / 2;
            return new(
                coverage.OriginLatitude - halfLatitude,
                coverage.OriginLongitude - halfLongitude,
                coverage.OriginLatitude + (coverage.SpacingLatitudinal * (coverage.NumPointsLatitudinal - 1)) + halfLatitude,
                coverage.OriginLongitude + (coverage.SpacingLongitudinal * (coverage.NumPointsLongitudinal - 1)) + halfLongitude);
        }

        public (double South, double West, double North, double East) ClampedToWorld() => (
            Math.Max(South, -90),
            Math.Max(West, -180),
            Math.Min(North, 90),
            Math.Min(East, 180));
    }

    private struct Value
    {
        [Hdf5Member("depth")] public float Depth;
        [Hdf5Member("uncertainty")] public float Uncertainty;
    }

    private struct FeatureAttributeRow
    {
        [Hdf5Member("code")] public string Code;
        [Hdf5Member("name")] public string Name;
        [Hdf5Member("uom.name")] public string UnitOfMeasure;
        [Hdf5Member("fillValue")] public string FillValue;
        [Hdf5Member("datatype")] public string Datatype;
        [Hdf5Member("lower")] public string Lower;
        [Hdf5Member("upper")] public string Upper;
        [Hdf5Member("closure")] public string Closure;
    }
}
