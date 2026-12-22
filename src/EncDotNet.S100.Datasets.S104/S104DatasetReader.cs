using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Validation;
using S100Diag = EncDotNet.S100.Datasets.S104.Diagnostics;

namespace EncDotNet.S100.Datasets.S104;

/// <summary>
/// Reads an S-104 Water Level dataset from an HDF5 file via the
/// <see cref="IHdf5File"/> abstraction. Supports data coding format 1
/// (time-major positioned stations), data coding format 2
/// (regularly-gridded coverage), and data coding format 8
/// (station-major fixed stations).
/// </summary>
public static class S104DatasetReader
{
    /// <summary>
    /// Reads an <see cref="S104Dataset"/> from the given HDF5 file. Throws
    /// <see cref="S100DatasetNotSupportedException"/> if the dataset is
    /// not dcf2 (regularly-gridded). Use <see cref="ReadAny"/> to handle
    /// dcf1, dcf2, and dcf8.
    /// </summary>
    public static S104Dataset Read(IHdf5File file)
    {
        var any = ReadAny(file);
        return any switch
        {
            S104DatasetData.GriddedCoverage g => g.Dataset,
            S104DatasetData.StationSeries stationSeries => throw new S100DatasetNotSupportedException(
                product: "S-104",
                file: null,
                feature: $"data coding format {stationSeries.Dataset.DataCodingFormat} " +
                    $"({DataCodingFormatName(stationSeries.Dataset.DataCodingFormat)})",
                specReference: "S-100 Part 10c §10.2.1",
                message: ExceptionMessageFormatter.FormatNotSupported(
                    "S-104", null,
                    $"data coding format {stationSeries.Dataset.DataCodingFormat} " +
                        $"({DataCodingFormatName(stationSeries.Dataset.DataCodingFormat)})",
                    "S-100 Part 10c §10.2.1",
                    "Use S104DatasetReader.ReadAny to handle station series.")),
            _ => throw new InvalidOperationException("Unhandled S104DatasetData variant."),
        };
    }

    /// <summary>
    /// Reads either a dcf2 <see cref="S104Dataset"/> or a dcf1/dcf8
    /// <see cref="S104StationSeriesDataset"/> from the given HDF5 file,
    /// dispatching on the <c>/WaterLevel/dataCodingFormat</c> attribute
    /// (S-100 Part 10c §10.2.1). Other data coding formats raise
    /// <see cref="S100DatasetNotSupportedException"/>.
    /// </summary>
    public static S104DatasetData ReadAny(IHdf5File file)
    {
        using var __activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        __activity?.SetTag("s100.product", "S-104");
        ArgumentNullException.ThrowIfNull(file);

        var root = file.Root;

        int? horizontalCRS = root.AttributeExists("horizontalCRS")
            ? (int)root.ReadInt64Attribute("horizontalCRS")
            : null;

        int? verticalDatum = root.AttributeExists("verticalDatum")
            ? (int)root.ReadInt64Attribute("verticalDatum")
            : null;

        string? epoch = root.AttributeExists("epoch")
            ? root.ReadStringAttribute("epoch")
            : null;

        string? geographicIdentifier = root.AttributeExists("geographicIdentifier")
            ? root.ReadStringAttribute("geographicIdentifier")
            : null;

        string? issueDate = root.AttributeExists("issueDate")
            ? root.ReadStringAttribute("issueDate")
            : null;

        string? issueTime = root.AttributeExists("issueTime")
            ? root.ReadStringAttribute("issueTime")
            : null;

        string? metadata = root.AttributeExists("metadata")
            ? root.ReadStringAttribute("metadata")
            : null;

        double? waterLevelTrendThreshold = root.AttributeExists("waterLevelTrendThreshold")
            ? root.ReadDoubleAttribute("waterLevelTrendThreshold")
            : null;

        // S-100 Part 10c §10.2.1 — the root carries the productSpecification
        // string (e.g. "INT.IHO.S-104.2.0"). This reader implements the
        // Edition 2.0.0 layout; a dataset that declares a different edition
        // may legitimately encode attributes differently, so we surface the
        // declared edition when a schema failure occurs below.
        string? productSpecification = root.AttributeExists("productSpecification")
            ? root.ReadStringAttribute("productSpecification")
            : null;

        var wlGroup = root.OpenGroup("WaterLevel");
        const string waterLevelPath = "/WaterLevel";

        // S-104 Edition 2.0.0 §10.2 — every WaterLevel container carries
        // a dataCodingFormat enum that selects the per-instance layout.
        int dataCodingFormat = wlGroup.AttributeExists("dataCodingFormat")
            ? (int)wlGroup.ReadRequiredInt64Attribute(
                "dataCodingFormat",
                product: "S-104",
                file: null,
                groupPath: waterLevelPath,
                specReference: "S-100 Part 10c §10.2.1")
            : 2;

        string? methodWaterLevelProduct = wlGroup.AttributeExists("methodWaterLevelProduct")
            ? wlGroup.ReadStringAttribute("methodWaterLevelProduct")
            : null;

        int? trendInterval = root.AttributeExists("trendInterval")
            ? (int)root.ReadInt64Attribute("trendInterval")
            : null;

        if (dataCodingFormat is 1 or 8)
        {
            var (stations, axisOrder) = ReadStationSeriesGuarded(
                root,
                wlGroup,
                dataCodingFormat,
                productSpecification);
            DateTime? minTime = null, maxTime = null;
            foreach (var s in stations)
            {
                if (minTime is null || s.StartTime < minTime) minTime = s.StartTime;
                if (maxTime is null || s.EndTime > maxTime) maxTime = s.EndTime;
            }

            return new S104DatasetData.StationSeries(new S104StationSeriesDataset
            {
                DeclaredProductSpecification = productSpecification,
                HorizontalCRS = horizontalCRS,
                VerticalDatum = verticalDatum,
                Epoch = epoch,
                GeographicIdentifier = geographicIdentifier,
                IssueDate = issueDate,
                IssueTime = issueTime,
                Metadata = metadata,
                DataCodingFormat = dataCodingFormat,
                MethodWaterLevelProduct = methodWaterLevelProduct,
                WaterLevelTrendThreshold = waterLevelTrendThreshold,
                TrendInterval = trendInterval,
                DataDynamicity = ReadDataDynamicity(wlGroup),
                Stations = stations,
                AxisOrder = axisOrder,
                MinTime = minTime,
                MaxTime = maxTime,
            })
            {
                DeclaredProductSpecification = productSpecification,
            };
        }

        var coverages = ReadCoveragesGuarded(wlGroup, dataCodingFormat, productSpecification);
        var gridAxisOrder = GridGeoreferencing.Classify(horizontalCRS) == HorizontalCrsKind.Geographic
            ? AxisOrderCheck.Assess(
                coverages
                    .DistinctBy(c => c.GroupPath)
                    .SelectMany(c => AxisOrderCheck.GridCorners(
                        c.OriginLatitude, c.OriginLongitude,
                        c.SpacingLatitudinal, c.SpacingLongitudinal,
                        c.NumPointsLatitudinal, c.NumPointsLongitudinal)),
                Hdf5DeclaredExtent.ReadDatasetExtent(root, wlGroup, "WaterLevel."),
                "the WaterLevel grid origins",
                normalizes: false)
            : null;

        return new S104DatasetData.GriddedCoverage(new S104Dataset
        {
            DeclaredProductSpecification = productSpecification,
            HorizontalCRS = horizontalCRS,
            VerticalDatum = verticalDatum,
            Epoch = epoch,
            GeographicIdentifier = geographicIdentifier,
            IssueDate = issueDate,
            IssueTime = issueTime,
            Metadata = metadata,
            DataCodingFormat = dataCodingFormat,
            MethodWaterLevelProduct = methodWaterLevelProduct,
            WaterLevelTrendThreshold = waterLevelTrendThreshold,
            TrendInterval = trendInterval,
            DataDynamicity = ReadDataDynamicity(wlGroup),
            DataOffsetCode = ReadDataOffsetCode(wlGroup),
            Coverages = coverages,
            AxisOrder = gridAxisOrder,
        })
        {
            DeclaredProductSpecification = productSpecification,
        };
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for the S-104
    /// dataset — its declared specification, horizontal CRS, geographic
    /// extent, and temporal coverage — for phased / deferred loading (issue
    /// #460).
    /// </summary>
    /// <remarks>
    /// For data coding format 2 (regularly-gridded) the extent is the union
    /// of the <c>WaterLevel.NN</c> grid footprints and the time coverage
    /// spans the <c>timePoint</c> attributes of every <c>Group_NNN</c> step,
    /// read <em>without</em> touching the per-step <c>values</c> arrays. For
    /// station-series data coding formats 1 and 8, the comparatively
    /// small station series is read in full and the extent / time span are
    /// derived from the station positions and record windows.
    /// </remarks>
    public static DatasetMetadata ReadMetadata(IHdf5File file)
    {
        using var __activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.readmetadata");
        __activity?.SetTag("s100.product", "S-104");
        ArgumentNullException.ThrowIfNull(file);

        var root = file.Root;

        int? horizontalCRS = root.AttributeExists("horizontalCRS")
            ? (int)root.ReadInt64Attribute("horizontalCRS")
            : null;

        string? productSpecification = root.AttributeExists("productSpecification")
            ? root.ReadStringAttribute("productSpecification")
            : null;

        var wlGroup = root.OpenGroup("WaterLevel");
        const string waterLevelPath = "/WaterLevel";

        int dataCodingFormat = wlGroup.AttributeExists("dataCodingFormat")
            ? (int)wlGroup.ReadRequiredInt64Attribute(
                "dataCodingFormat", "S-104", null, waterLevelPath, "S-100 Part 10c §10.2.1")
            : 2;

        BoundingBox? extent;
        TimeCoverage? time;

        if (dataCodingFormat is 1 or 8)
        {
            var (stations, _) = ReadStationSeriesGuarded(
                root,
                wlGroup,
                dataCodingFormat,
                productSpecification);
            extent = StationExtent(stations);
            time = StationTimeCoverage(stations);
        }
        else
        {
            (extent, time) = ReadGriddedExtentAndTime(wlGroup);
        }

        return new DatasetMetadata
        {
            Spec = HdfDeclaredSpec.Resolve(productSpecification, "S-104"),
            Extent = extent,
            HorizontalCrsEpsg = horizontalCRS,
            TimeCoverage = time,
        };
    }

    /// <summary>
    /// Computes the union grid extent and time-step span of a dcf2 dataset
    /// from georef and <c>timePoint</c> attributes alone (no <c>values</c>
    /// read), so the result matches a full read's extent and available times.
    /// </summary>
    private static (BoundingBox? Extent, TimeCoverage? Time) ReadGriddedExtentAndTime(IHdf5Group wlGroup)
    {
        double south = double.MaxValue, west = double.MaxValue;
        double north = double.MinValue, east = double.MinValue;
        DateTime min = DateTime.MaxValue, max = DateTime.MinValue;
        bool anyBounds = false, anyTime = false;

        foreach (var instanceName in wlGroup.GroupNames)
        {
            if (!instanceName.StartsWith("WaterLevel.", StringComparison.Ordinal))
                continue;

            var instance = wlGroup.OpenGroup(instanceName);
            var instancePath = $"/WaterLevel/{instanceName}";
            const string spec = "S-100 Part 10c §10.2.1.2";

            double originLat = instance.ReadRequiredDoubleAttribute("gridOriginLatitude", "S-104", null, instancePath, spec);
            double originLon = instance.ReadRequiredDoubleAttribute("gridOriginLongitude", "S-104", null, instancePath, spec);
            double spacingLat = instance.ReadRequiredDoubleAttribute("gridSpacingLatitudinal", "S-104", null, instancePath, spec);
            double spacingLon = instance.ReadRequiredDoubleAttribute("gridSpacingLongitudinal", "S-104", null, instancePath, spec);
            int numLat = (int)instance.ReadRequiredInt64Attribute("numPointsLatitudinal", "S-104", null, instancePath, spec);
            int numLon = (int)instance.ReadRequiredInt64Attribute("numPointsLongitudinal", "S-104", null, instancePath, spec);
            AdoptCellCentres(wlGroup, instance, ref originLat, ref originLon, spacingLat, spacingLon, ref numLat, ref numLon);

            // Each grid point stands for the cell around it (S-104 Ed 2.0.0
            // §7.9.1), so the footprint is the outer cell edges, half a spacing
            // outside the outer points, as the coverage source reports it.
            var cells = GridMetadata.GetCellExtent(originLat, originLon, spacingLat, spacingLon, numLat, numLon);
            south = Math.Min(south, cells.SouthLatitude);
            north = Math.Max(north, cells.NorthLatitude);
            west = Math.Min(west, cells.WestLongitude);
            east = Math.Max(east, cells.EastLongitude);
            anyBounds = true;

            foreach (var groupName in instance.GroupNames)
            {
                if (!groupName.StartsWith("Group_", StringComparison.Ordinal))
                    continue;

                var group = instance.OpenGroup(groupName);
                var t = group.ReadRequiredDateTimeAttribute(
                    "timePoint", "S-104", null, $"{instancePath}/{groupName}", spec);
                if (t < min) min = t;
                if (t > max) max = t;
                anyTime = true;
            }
        }

        BoundingBox? extent = anyBounds ? new BoundingBox(south, west, north, east) : null;
        TimeCoverage? time = anyTime ? new TimeCoverage(min, max) : null;
        return (extent, time);
    }

    private static BoundingBox? StationExtent(IReadOnlyList<WaterLevelStation> stations)
    {
        if (stations.Count == 0) return null;

        double south = double.MaxValue, west = double.MaxValue;
        double north = double.MinValue, east = double.MinValue;
        foreach (var s in stations)
        {
            south = Math.Min(south, s.Latitude);
            north = Math.Max(north, s.Latitude);
            west = Math.Min(west, s.Longitude);
            east = Math.Max(east, s.Longitude);
        }

        return new BoundingBox(south, west, north, east);
    }

    private static TimeCoverage? StationTimeCoverage(IReadOnlyList<WaterLevelStation> stations)
    {
        DateTime min = DateTime.MaxValue, max = DateTime.MinValue;
        bool any = false;
        foreach (var s in stations)
        {
            if (s.StartTime is { } start) { if (start < min) min = start; any = true; }
            if (s.EndTime is { } end) { if (end > max) max = end; any = true; }
        }

        return any ? new TimeCoverage(min, max) : null;
    }

    /// <summary>
    /// Runs <see cref="ReadCoverages"/>, enriching any
    /// <see cref="S100DatasetSchemaException"/> with a note about the
    /// dataset's declared product-specification edition when that edition
    /// is not the Edition 2.0.0 this reader implements (see
    /// <see cref="DeclaredEditionMismatchNote"/>).
    /// </summary>
    private static List<WaterLevelCoverage> ReadCoveragesGuarded(
        IHdf5Group wlGroup, int dataCodingFormat, string? productSpecification)
    {
        try
        {
            return ReadCoverages(wlGroup, dataCodingFormat);
        }
        catch (S100DatasetSchemaException ex) when (DeclaredEditionMismatchNote(productSpecification) is { } note)
        {
            throw ex.WithAdditionalContext(note);
        }
    }

    /// <summary>
    /// Runs <see cref="ReadStationSeries"/>, enriching any
    /// <see cref="S100DatasetSchemaException"/> with the declared-edition
    /// note when the dataset targets an edition other than 2.0.0.
    /// </summary>
    private static (IReadOnlyList<WaterLevelStation> Stations, AxisOrderAssessment? AxisOrder) ReadStationSeriesGuarded(
        IHdf5Group root,
        IHdf5Group wlGroup,
        int dataCodingFormat,
        string? productSpecification)
    {
        try
        {
            return dataCodingFormat == 1
                ? ReadTimeMajorStationSeries(root, wlGroup)
                : ReadStationSeries(root, wlGroup);
        }
        catch (S100DatasetSchemaException ex) when (DeclaredEditionMismatchNote(productSpecification) is { } note)
        {
            throw ex.WithAdditionalContext(note);
        }
    }

    /// <summary>
    /// Returns a human-readable note when <paramref name="productSpecification"/>
    /// declares an S-104 edition other than the 2.0.0 layout this reader
    /// implements (e.g. the draft <c>INT.IHO.S-104.0.8</c>), or
    /// <c>null</c> when the declared edition is absent, unparseable, or
    /// already 2.x. The note explains that the expected attribute layout
    /// may differ for the declared edition.
    /// </summary>
    private static string? DeclaredEditionMismatchNote(string? productSpecification)
    {
        if (string.IsNullOrWhiteSpace(productSpecification))
            return null;

        if (!TryParseEditionMajor(productSpecification, out int major))
            return null;

        if (major == 2)
            return null;

        return $"The dataset declares productSpecification '{productSpecification}', " +
            "a different edition than the S-104 Edition 2.0.0 layout this build implements, " +
            "which may explain the unexpected attribute layout.";
    }

    /// <summary>
    /// Extracts the leading numeric edition component from a
    /// productSpecification string of the form
    /// <c>INT.IHO.S-104.&lt;major&gt;[.&lt;minor&gt;]</c> (S-100 Part 10c
    /// §10.2.1). Returns <c>false</c> when no numeric edition can be found.
    /// </summary>
    private static bool TryParseEditionMajor(string productSpecification, out int major)
    {
        major = 0;
        // The edition trails the product code, e.g. "INT.IHO.S-104.0.8".
        var tokens = productSpecification.Split('.');
        for (int i = tokens.Length - 1; i >= 0; i--)
        {
            // Walk back to the first numeric token; its predecessor chain
            // up to the product code holds the edition. The first numeric
            // token after the product code ("S-104") is the major version.
            if (int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                continue;

            // tokens[i] is the last non-numeric token (the product code);
            // the next token is the major edition.
            if (i + 1 < tokens.Length &&
                int.TryParse(tokens[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out major))
            {
                return true;
            }

            return false;
        }

        return false;
    }

    private static List<WaterLevelCoverage> ReadCoverages(IHdf5Group wlGroup, int dataCodingFormat)
    {
        if (dataCodingFormat != 2)
        {
            string feature = $"data coding format {dataCodingFormat} ({DataCodingFormatName(dataCodingFormat)})";
            throw new S100DatasetNotSupportedException(
                product: "S-104",
                file: null,
                feature: feature,
                specReference: "S-100 Part 10c §10.2.1",
                message: ExceptionMessageFormatter.FormatNotSupported(
                    "S-104", null, feature, "S-100 Part 10c §10.2.1",
                    "Only formats 2 (regular grid) and 8 (time series at fixed stations) are currently implemented."));
        }

        var coverages = new List<WaterLevelCoverage>();

        foreach (var instanceName in wlGroup.GroupNames)
        {
            if (!instanceName.StartsWith("WaterLevel.", StringComparison.Ordinal))
                continue;

            var instance = wlGroup.OpenGroup(instanceName);
            ReadInstance(wlGroup, instance, coverages, $"/WaterLevel/{instanceName}");
        }

        return coverages;
    }

    /// <summary>
    /// Human-readable label for the S-100 data coding format enumeration
    /// (S-100 Part 10c §10.2.1 Table). Used only in error messages, not
    /// in dispatch logic.
    /// </summary>
    private static string DataCodingFormatName(int dcf) => dcf switch
    {
        1 => "time series at fixed stations (irregular)",
        2 => "regularly-gridded arrays",
        3 => "ungeorectified grid",
        4 => "moving platform",
        5 => "irregular grid",
        6 => "variable cell size",
        7 => "TIN",
        8 => "time series at fixed stations",
        9 => "stationwise arrays",
        _ => "unknown",
    };

    private static void ReadInstance(IHdf5Group wlGroup, IHdf5Group instance, List<WaterLevelCoverage> coverages, string instancePath)
    {
        // S-100 Part 10c §10.2.1.2 — the grid-georef attributes are
        // required on every dcf2 WaterLevel.NN instance group.
        const string spec = "S-100 Part 10c §10.2.1.2";
        double originLat = instance.ReadRequiredDoubleAttribute("gridOriginLatitude", "S-104", null, instancePath, spec);
        double originLon = instance.ReadRequiredDoubleAttribute("gridOriginLongitude", "S-104", null, instancePath, spec);
        double spacingLat = instance.ReadRequiredDoubleAttribute("gridSpacingLatitudinal", "S-104", null, instancePath, spec);
        double spacingLon = instance.ReadRequiredDoubleAttribute("gridSpacingLongitudinal", "S-104", null, instancePath, spec);
        int numLat = (int)instance.ReadRequiredInt64Attribute("numPointsLatitudinal", "S-104", null, instancePath, spec);
        int numLon = (int)instance.ReadRequiredInt64Attribute("numPointsLongitudinal", "S-104", null, instancePath, spec);
        bool cellCentres = AdoptCellCentres(wlGroup, instance, ref originLat, ref originLon, spacingLat, spacingLon, ref numLat, ref numLon);

        string? startSequence = instance.AttributeExists("startSequence")
            ? instance.ReadStringAttribute("startSequence")
            : null;

        var instanceUncertainty = ReadInstanceUncertainty(instance);

        // S-104 Ed 2.0.0 §7.8: an instance on another vertical datum than the
        // root's declares its own, and bounds its area with a polygon.
        int? verticalDatum = instance.AttributeExists("verticalDatum")
            ? (int)instance.ReadInt64Attribute("verticalDatum")
            : null;
        int? dataDynamicity = instance.AttributeExists("dataDynamicity")
            ? (int)instance.ReadInt64Attribute("dataDynamicity")
            : null;
        var domainExtent = Hdf5DomainExtent.Read(instance);

        // Each Group_NNN is a time step with its own timePoint attribute and values dataset.
        foreach (var groupName in instance.GroupNames)
        {
            if (!groupName.StartsWith("Group_", StringComparison.Ordinal))
                continue;

            var group = instance.OpenGroup(groupName);

            DateTime timePoint = group.ReadRequiredDateTimeAttribute(
                "timePoint", "S-104", null, $"{instancePath}/{groupName}", spec);

            var values = ReadValues(group, out var recordUncertainties);

            coverages.Add(new WaterLevelCoverage
            {
                OriginLatitude = originLat,
                OriginLongitude = originLon,
                SpacingLatitudinal = spacingLat,
                SpacingLongitudinal = spacingLon,
                NumPointsLatitudinal = numLat,
                NumPointsLongitudinal = numLon,
                PointsAtCellCentres = cellCentres,
                StartSequence = startSequence,
                GroupPath = instancePath,
                VerticalDatum = verticalDatum,
                DomainExtent = domainExtent,
                DataDynamicity = dataDynamicity,
                TimePoint = timePoint,
                Values = values,
                Uncertainties = ResolveUncertainties(recordUncertainties, instanceUncertainty, values.Length),
            });
        }
    }

    /// <summary>
    /// Reads the per-time-step <c>values</c> compound dataset and projects it
    /// into <see cref="WaterLevelValue"/>s, tolerating producer variation in
    /// member naming and trend encoding.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The S-104 Feature Catalogue names the compound members
    /// <c>waterLevelHeight</c> and <c>waterLevelTrend</c>; observed UKHO
    /// production files use <c>surfaceHeight</c> and <c>trend</c>; some
    /// in-tree synthetic fixtures use the C# field names <c>Height</c> and
    /// <c>Trend</c>. All three are accepted (case-insensitive).
    /// </para>
    /// <para>
    /// <c>waterLevelTrend</c> is spec-encoded as a uint8 enumeration (S-100
    /// Part 10c permits small-integer storage), but producers vary: UKHO dcf2
    /// files store it as <c>f32</c>, and IC-ENC NL feeds store it as
    /// <c>Int16</c>. All small-integer and floating widths are decoded via
    /// <see cref="DecodeTrend"/>; an unrecognised trend width is dropped to
    /// <c>0</c> (nodata) rather than failing the whole read, since the trend is
    /// auxiliary to the renderable water-level height (issue #254).
    /// </para>
    /// </remarks>
    private static WaterLevelValue[] ReadValues(IHdf5Group group, out float[]? uncertainties)
    {
        var raw = group.ReadRawCompoundDataset("values");
        uncertainties = ReadUncertaintyMember(raw, raw.RecordCount);

        var heightMember = raw.FindMember("waterLevelHeight", "surfaceHeight", "Height")
            ?? throw new InvalidOperationException(
                "S-104 'values' compound is missing a height member " +
                "(expected 'waterLevelHeight', 'surfaceHeight', or 'Height').");

        var trendMember = raw.FindMember("waterLevelTrend", "trend", "Trend");

        var result = new WaterLevelValue[raw.RecordCount];
        var span = raw.Data.AsSpan();

        for (int i = 0; i < raw.RecordCount; i++)
        {
            var record = span.Slice(i * raw.RecordSize, raw.RecordSize);

            float height = heightMember.Kind switch
            {
                CompoundMemberKind.Float32 => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(
                    record.Slice(heightMember.Offset, 4)),
                CompoundMemberKind.Float64 => (float)System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(
                    record.Slice(heightMember.Offset, 8)),
                _ => throw new NotSupportedException(
                    $"S-104 height member '{heightMember.Name}' has unsupported kind {heightMember.Kind}."),
            };

            byte trend = trendMember is null ? (byte)0 : DecodeTrend(trendMember, record);

            result[i] = new WaterLevelValue(height, trend);
        }

        return result;
    }

    /// <summary>
    /// Decodes a single <c>waterLevelTrend</c> compound member into the byte
    /// trend enumeration (0 nodata / 1 decreasing / 2 increasing / 3 steady).
    /// </summary>
    /// <remarks>
    /// S-104 Edition 2.0.0 §10.2.6 / S-100 Part 10c §10.2.1 — the trend is an
    /// enumerated indicator that producers may store in any small numeric
    /// width. All signed/unsigned 8/16/32-bit integer kinds and both float
    /// widths are accepted (clamped to <c>0..255</c>). Any other kind is
    /// dropped to <c>0</c> (nodata) rather than throwing, so a renderable
    /// water-level height grid is never lost to an unrepresentable trend
    /// (issue #254).
    /// </remarks>
    private static byte DecodeTrend(CompoundMemberInfo trendMember, ReadOnlySpan<byte> record)
    {
        var field = record.Slice(trendMember.Offset, trendMember.Size);
        return trendMember.Kind switch
        {
            CompoundMemberKind.UInt8 or CompoundMemberKind.Int8 => field[0],
            CompoundMemberKind.Int16 => (byte)Math.Clamp(
                (int)System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(field), 0, 255),
            CompoundMemberKind.UInt16 => (byte)Math.Clamp(
                (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(field), 0, 255),
            CompoundMemberKind.Int32 => (byte)Math.Clamp(
                System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(field), 0, 255),
            CompoundMemberKind.UInt32 => (byte)Math.Clamp(
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(field), 0u, 255u),
            // UKHO dcf2 stores trend as f32 — round to nearest valid enum byte.
            CompoundMemberKind.Float32 => (byte)Math.Clamp(
                (int)Math.Round(System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(field)), 0, 255),
            CompoundMemberKind.Float64 => (byte)Math.Clamp(
                (int)Math.Round(System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(field)), 0, 255),
            // Drop an unrepresentable trend rather than failing the whole read.
            _ => (byte)0,
        };
    }

    // -------------------------------------------------------------------
    // dcf1 — time-major fixed stations (S-100 Part 10c §10.2.1)
    // -------------------------------------------------------------------

    private static (IReadOnlyList<WaterLevelStation> Stations, AxisOrderAssessment? AxisOrder) ReadTimeMajorStationSeries(
        IHdf5Group root,
        IHdf5Group wlGroup)
    {
        // Each instance carries its own positions; the axis-order check runs
        // once over all of them (issue #650).
        var instances = new List<(IHdf5Group Instance, string Name, string Path, IReadOnlyList<GeoPosition> Positions)>();
        foreach (var instanceName in wlGroup.GroupNames)
        {
            if (!instanceName.StartsWith("WaterLevel.", StringComparison.Ordinal))
                continue;

            var instance = wlGroup.OpenGroup(instanceName);
            var instancePath = $"/WaterLevel/{instanceName}";
            instances.Add((instance, instanceName, instancePath, ReadInstancePositions(instance, instancePath)));
        }

        var axisOrder = AxisOrderCheck.Assess(
            instances.SelectMany(i => i.Positions),
            Hdf5DeclaredExtent.ReadDatasetExtent(root, wlGroup, "WaterLevel."),
            "/WaterLevel/WaterLevel.NN/Positioning/geometryValues");

        var stations = new List<WaterLevelStation>();
        foreach (var (instance, instanceName, instancePath, positions) in instances)
        {
            ReadTimeMajorInstance(
                instance, instanceName, instancePath, AxisOrderCheck.Apply(axisOrder, positions), stations);
        }

        return (stations, axisOrder);
    }

    private static void ReadTimeMajorInstance(
        IHdf5Group instance,
        string instanceName,
        string instancePath,
        IReadOnlyList<GeoPosition> positions,
        List<WaterLevelStation> stations)
    {
        const string spec = "S-100 Part 10c §10.2.1";

        int stationCount = positions.Count;
        var timeGroupNames = instance.GroupNames
            .Where(name => name.StartsWith("Group_", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        if (timeGroupNames.Count == 0)
            return;

        int numberOfTimes = timeGroupNames.Count;
        var sampleTimes = new DateTime[numberOfTimes];
        var allHeights = new float[numberOfTimes][];
        var allTrends = new byte[numberOfTimes][];
        var allUncertainties = new float[]?[numberOfTimes];
        var instanceUncertainty = ReadInstanceUncertainty(instance);

        for (int timeIndex = 0; timeIndex < numberOfTimes; timeIndex++)
        {
            string groupName = timeGroupNames[timeIndex];
            string groupPath = $"{instancePath}/{groupName}";
            var group = instance.OpenGroup(groupName);
            sampleTimes[timeIndex] = group.ReadRequiredDateTimeAttribute(
                "timePoint", "S-104", null, groupPath, spec);
            if (timeIndex > 0 && sampleTimes[timeIndex] <= sampleTimes[timeIndex - 1])
            {
                throw new S100DatasetSchemaException(
                    product: "S-104",
                    file: null,
                    groupPath: groupPath,
                    attributeOrDataset: "timePoint",
                    specReference: spec,
                    message: ExceptionMessageFormatter.FormatSchema(
                        "S-104", null, groupPath, "timePoint", spec)
                    + " Values-group timestamps must be strictly increasing.");
            }

            var values = ReadValues(group, out var recordUncertainties);
            if (values.Length != stationCount)
            {
                throw new S100DatasetSchemaException(
                    product: "S-104",
                    file: null,
                    groupPath: groupPath,
                    attributeOrDataset: "values",
                    specReference: spec,
                    message: ExceptionMessageFormatter.FormatSchema(
                        "S-104", null, groupPath, "values", spec)
                    + $" Expected {stationCount} records but found {values.Length}.");
            }

            var heights = new float[stationCount];
            var trends = new byte[stationCount];
            for (int stationIndex = 0; stationIndex < stationCount; stationIndex++)
            {
                heights[stationIndex] = values[stationIndex].Height;
                trends[stationIndex] = values[stationIndex].Trend;
            }

            allHeights[timeIndex] = heights;
            allTrends[timeIndex] = trends;
            allUncertainties[timeIndex] = ResolveUncertainties(recordUncertainties, instanceUncertainty, stationCount);
        }

        var hasUncertainty = allUncertainties.Any(u => u is not null);

        var interval = DeriveUniformInterval(sampleTimes);
        for (int stationIndex = 0; stationIndex < stationCount; stationIndex++)
        {
            var heights = new float[numberOfTimes];
            var trends = new byte[numberOfTimes];
            var uncertainties = hasUncertainty ? new float[numberOfTimes] : null;
            for (int timeIndex = 0; timeIndex < numberOfTimes; timeIndex++)
            {
                heights[timeIndex] = allHeights[timeIndex][stationIndex];
                trends[timeIndex] = allTrends[timeIndex][stationIndex];
                if (uncertainties is not null)
                {
                    uncertainties[timeIndex] = allUncertainties[timeIndex]?[stationIndex] ?? WaterLevelCoverage.UncertaintyFillValue;
                }
            }

            var (latitude, longitude) = positions[stationIndex];
            stations.Add(new WaterLevelStation
            {
                Identifier = $"{instanceName}:Station_{stationIndex + 1:D3}",
                Latitude = latitude,
                Longitude = longitude,
                StartTime = sampleTimes[0],
                EndTime = sampleTimes[^1],
                TimeRecordInterval = interval,
                SampleTimes = sampleTimes,
                NumberOfTimes = numberOfTimes,
                Heights = heights,
                Trends = trends,
                Uncertainties = uncertainties,
            });
        }
    }

    private static List<GeoPosition> ReadInstancePositions(
        IHdf5Group instance,
        string instancePath)
    {
        const string spec = "S-100 Part 10c §10.2.1";
        if (!instance.GroupNames.Contains("Positioning"))
        {
            throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: $"{instancePath}/Positioning",
                attributeOrDataset: "Positioning/geometryValues",
                specReference: spec,
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104",
                    null,
                    $"{instancePath}/Positioning",
                    "Positioning/geometryValues",
                    spec));
        }

        var positioning = instance.OpenGroup("Positioning");
        RawCompoundDataset raw;
        try
        {
            raw = positioning.ReadRawCompoundDataset("geometryValues");
        }
        catch (Exception ex)
        {
            throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: $"{instancePath}/Positioning",
                attributeOrDataset: "geometryValues",
                specReference: spec,
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104",
                    null,
                    $"{instancePath}/Positioning",
                    "geometryValues",
                    spec),
                innerException: ex);
        }

        var latitudeMember = raw.FindMember("latitude", "Latitude", "lat", "Lat")
            ?? throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: $"{instancePath}/Positioning/geometryValues",
                attributeOrDataset: "latitude",
                specReference: spec,
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104",
                    null,
                    $"{instancePath}/Positioning/geometryValues",
                    "latitude",
                    spec));
        var longitudeMember = raw.FindMember(
            "longitude",
            "Longitude",
            "long",
            "Long",
            "lon",
            "Lon")
            ?? throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: $"{instancePath}/Positioning/geometryValues",
                attributeOrDataset: "longitude",
                specReference: spec,
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104",
                    null,
                    $"{instancePath}/Positioning/geometryValues",
                    "longitude",
                    spec));

        var positions = new List<GeoPosition>(raw.RecordCount);
        var span = raw.Data.AsSpan();
        for (int index = 0; index < raw.RecordCount; index++)
        {
            var record = span.Slice(index * raw.RecordSize, raw.RecordSize);
            positions.Add(new GeoPosition(
                ReadFloatingPointMember(record, latitudeMember),
                ReadFloatingPointMember(record, longitudeMember)));
        }

        return positions;
    }

    /// <summary>
    /// The <c>dataDynamicity</c> of the first <c>WaterLevel.NN</c> instance
    /// that has one (S-104 Edition 2.0.0), or <c>null</c>.
    /// </summary>
    private static int? ReadDataDynamicity(IHdf5Group wlGroup)
    {
        foreach (var instanceName in wlGroup.GroupNames)
        {
            if (!instanceName.StartsWith("WaterLevel.", StringComparison.Ordinal))
                continue;

            var instance = wlGroup.OpenGroup(instanceName);
            if (instance.AttributeExists("dataDynamicity"))
                return (int)instance.ReadInt64Attribute("dataDynamicity");
        }

        return null;
    }

    /// <summary>
    /// Moves an instance's grid onto its cell centres when it declares
    /// <c>dataOffsetCode</c> 5 and its <c>values</c> arrays are one row and one
    /// column smaller than its grid points (S-104 Ed 2.0.0 §10.2.2.7, Note; S-100
    /// Part 10c Table 10c-10): the origin moves by half a spacing and each
    /// count drops by one, so every value sits at a point standing for its
    /// cell, as for any other grid. Any other shape, including a full-size
    /// array with code 5, keeps the grid as declared.
    /// </summary>
    /// <returns><c>true</c> when the grid was moved onto the cell centres.</returns>
    private static bool AdoptCellCentres(
        IHdf5Group featureContainer,
        IHdf5Group instance,
        ref double originLat,
        ref double originLon,
        double spacingLat,
        double spacingLon,
        ref int numLat,
        ref int numLon)
    {
        if (!Hdf5DataOffset.IsReducedCellCentreInstance(featureContainer, instance, numLat, numLon))
            return false;

        originLat += spacingLat / 2;
        originLon += spacingLon / 2;
        numLat--;
        numLon--;
        return true;
    }

    /// <summary>
    /// The <c>dataOffsetCode</c> of the feature container (S-104 Edition 2.0.0
    /// Table 12-2 row 14), or else of the first <c>WaterLevel.NN</c> instance
    /// that has one, or <c>null</c> when no group declares it.
    /// </summary>
    /// <remarks>
    /// Read leniently and reported as declared. The grid moves onto the cell
    /// centres only for code 5 with a reduced <c>values</c> array
    /// (see <see cref="S104Dataset.DataOffsetCode"/>).
    /// </remarks>
    private static int? ReadDataOffsetCode(IHdf5Group wlGroup)
    {
        if (wlGroup.AttributeExists("dataOffsetCode"))
            return (int)wlGroup.ReadInt64Attribute("dataOffsetCode");

        foreach (var name in wlGroup.GroupNames.Where(n => n.StartsWith("WaterLevel.", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            var instance = wlGroup.OpenGroup(name);
            if (instance.AttributeExists("dataOffsetCode"))
                return (int)instance.ReadInt64Attribute("dataOffsetCode");
        }

        return null;
    }

    private static TimeSpan DeriveUniformInterval(IReadOnlyList<DateTime> sampleTimes)
    {
        if (sampleTimes.Count < 2)
            return TimeSpan.Zero;

        var interval = sampleTimes[1] - sampleTimes[0];
        for (int index = 2; index < sampleTimes.Count; index++)
        {
            if (sampleTimes[index] - sampleTimes[index - 1] != interval)
                return TimeSpan.Zero;
        }

        return interval;
    }

    // -------------------------------------------------------------------
    // dcf8 — station-major fixed stations (S-100 Part 10c §10.2.1)
    // -------------------------------------------------------------------

    /// <summary>
    /// Reads every <c>WaterLevel.NN</c> instance group's per-station
    /// time-series payload and joins it against
    /// <c>/Positioning/geometryValues</c> (S-104 Edition 2.0.0 §10.2.3),
    /// returning one <see cref="WaterLevelStation"/> per <c>Group_NNN</c>.
    /// </summary>
    /// <remarks>
    /// Per spec §10.2.3 the i-th row of <c>geometryValues</c> is the
    /// position of the i-th station (Group_001 → row 0). Positions are
    /// shared across every <c>WaterLevel.NN</c> instance under
    /// <c>/WaterLevel/</c>.
    /// </remarks>
    private static (IReadOnlyList<WaterLevelStation> Stations, AxisOrderAssessment? AxisOrder) ReadStationSeries(
        IHdf5Group root,
        IHdf5Group wlGroup)
    {
        var (encoded, positionsPath) = ReadStationPositions(root);
        var axisOrder = AxisOrderCheck.Assess(
            encoded,
            Hdf5DeclaredExtent.ReadDatasetExtent(root, wlGroup, "WaterLevel."),
            positionsPath);
        var positions = AxisOrderCheck.Apply(axisOrder, encoded);

        var stations = new List<WaterLevelStation>();

        foreach (var instanceName in wlGroup.GroupNames)
        {
            if (!instanceName.StartsWith("WaterLevel.", StringComparison.Ordinal))
                continue;

            var instance = wlGroup.OpenGroup(instanceName);
            var instancePath = $"/WaterLevel/{instanceName}";
            ReadStationInstance(instance, instancePath, positions, stations);
        }

        return (stations, axisOrder);
    }

    private static (List<GeoPosition> Positions, string Path) ReadStationPositions(IHdf5Group root)
    {
        // S-104 Edition 2.0.0 §10.2.3 — station positions live in a
        // /Positioning group containing a compound 'geometryValues'
        // dataset with members 'latitude' and 'longitude'. Some legacy
        // tooling places the group under /WaterLevel/Positioning;
        // accept either.
        IHdf5Group? positioningGroup = null;
        string positioningPath = "/Positioning";
        if (root.GroupNames.Contains("Positioning"))
        {
            positioningGroup = root.OpenGroup("Positioning");
        }
        else
        {
            // Look one level deeper, under any WaterLevel.NN instance.
            // (Strictly out-of-spec but worth a tolerant fallback.)
            if (root.GroupNames.Contains("WaterLevel"))
            {
                var wl = root.OpenGroup("WaterLevel");
                foreach (var name in wl.GroupNames)
                {
                    if (!name.StartsWith("WaterLevel.", StringComparison.Ordinal)) continue;
                    var inst = wl.OpenGroup(name);
                    if (inst.GroupNames.Contains("Positioning"))
                    {
                        positioningGroup = inst.OpenGroup("Positioning");
                        positioningPath = $"/WaterLevel/{name}/Positioning";
                        break;
                    }
                }
            }
        }

        if (positioningGroup is null)
        {
            throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: "/Positioning",
                attributeOrDataset: "Positioning/geometryValues",
                specReference: "S-104 Edition 2.0.0 §10.2.3",
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104", null, "/Positioning", "Positioning/geometryValues",
                    "S-104 Edition 2.0.0 §10.2.3"));
        }

        RawCompoundDataset raw;
        try
        {
            raw = positioningGroup.ReadRawCompoundDataset("geometryValues");
        }
        catch (Exception ex)
        {
            throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: "/Positioning",
                attributeOrDataset: "Positioning/geometryValues",
                specReference: "S-104 Edition 2.0.0 §10.2.3",
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104", null, "/Positioning", "Positioning/geometryValues",
                    "S-104 Edition 2.0.0 §10.2.3"),
                innerException: ex);
        }

        var latMember = raw.FindMember("latitude", "Latitude", "lat", "Lat")
            ?? throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: "/Positioning/geometryValues",
                attributeOrDataset: "latitude",
                specReference: "S-104 Edition 2.0.0 §10.2.3",
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104", null, "/Positioning/geometryValues", "latitude",
                    "S-104 Edition 2.0.0 §10.2.3"));

        var lonMember = raw.FindMember("longitude", "Longitude", "long", "Long", "lon", "Lon")
            ?? throw new S100DatasetSchemaException(
                product: "S-104",
                file: null,
                groupPath: "/Positioning/geometryValues",
                attributeOrDataset: "longitude",
                specReference: "S-104 Edition 2.0.0 §10.2.3",
                message: ExceptionMessageFormatter.FormatSchema(
                    "S-104", null, "/Positioning/geometryValues", "longitude",
                    "S-104 Edition 2.0.0 §10.2.3"));

        var positions = new List<GeoPosition>(raw.RecordCount);
        var span = raw.Data.AsSpan();
        for (int i = 0; i < raw.RecordCount; i++)
        {
            var record = span.Slice(i * raw.RecordSize, raw.RecordSize);
            double lat = ReadFloatingPointMember(record, latMember);
            double lon = ReadFloatingPointMember(record, lonMember);
            positions.Add(new GeoPosition(lat, lon));
        }
        return (positions, $"{positioningPath}/geometryValues");
    }

    private static double ReadFloatingPointMember(ReadOnlySpan<byte> record, CompoundMemberInfo member) =>
        member.Kind switch
        {
            CompoundMemberKind.Float32 => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(
                record.Slice(member.Offset, 4)),
            CompoundMemberKind.Float64 => System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(
                record.Slice(member.Offset, 8)),
            _ => throw new NotSupportedException(
                $"S-104 Positioning member '{member.Name}' has unsupported kind {member.Kind}."),
        };

    private static void ReadStationInstance(
        IHdf5Group instance,
        string instancePath,
        IReadOnlyList<GeoPosition> positions,
        List<WaterLevelStation> stations)
    {
        const string spec = "S-104 Edition 2.0.0 §10.2.7";

        int numberOfStations = instance.AttributeExists("numberOfStations")
            ? (int)instance.ReadInt64Attribute("numberOfStations")
            : 0;

        // Walk each Group_NNN station group in declaration order — the
        // i-th group's position is positions[i].
        var instanceUncertainty = ReadInstanceUncertainty(instance);
        int stationIndex = 0;
        foreach (var groupName in instance.GroupNames)
        {
            if (!groupName.StartsWith("Group_", StringComparison.Ordinal))
                continue;

            var groupPath = $"{instancePath}/{groupName}";
            var group = instance.OpenGroup(groupName);

            string stationId = group.AttributeExists("stationIdentification")
                ? group.ReadStringAttribute("stationIdentification")
                : groupName;
            string? stationName = group.AttributeExists("stationName")
                ? group.ReadStringAttribute("stationName")
                : null;

            DateTime startTime = group.ReadRequiredDateTimeAttribute(
                "startDateTime", "S-104", null, groupPath, spec);
            DateTime endTime = group.ReadRequiredDateTimeAttribute(
                "endDateTime", "S-104", null, groupPath, spec);

            int numberOfTimes = (int)group.ReadRequiredInt64Attribute(
                "numberOfTimes", "S-104", null, groupPath, spec);
            long intervalSeconds = group.ReadRequiredInt64Attribute(
                "timeRecordInterval", "S-104", null, groupPath, spec);
            var interval = TimeSpan.FromSeconds(intervalSeconds);

            var (heights, trends, recordUncertainties) = ReadStationValues(group, numberOfTimes);

            if (stationIndex >= positions.Count)
            {
                throw new S100DatasetSchemaException(
                    product: "S-104",
                    file: null,
                    groupPath: "/Positioning/geometryValues",
                    attributeOrDataset: "Positioning/geometryValues",
                    specReference: "S-104 Edition 2.0.0 §10.2.3",
                    message: ExceptionMessageFormatter.FormatSchema(
                        "S-104", null, "/Positioning/geometryValues", "Positioning/geometryValues",
                        "S-104 Edition 2.0.0 §10.2.3")
                    + $" Position row {stationIndex} missing for station '{stationId}'.");
            }
            var (lat, lon) = positions[stationIndex];

            stations.Add(new WaterLevelStation
            {
                Identifier = stationId,
                Name = stationName,
                Latitude = lat,
                Longitude = lon,
                StartTime = startTime,
                EndTime = endTime,
                TimeRecordInterval = interval,
                NumberOfTimes = numberOfTimes,
                Heights = heights,
                Trends = trends,
                Uncertainties = ResolveUncertainties(recordUncertainties, instanceUncertainty, heights.Length),
            });

            stationIndex++;
        }

        // numberOfStations is an authoritative spec-declared count; if a
        // file claims more than it actually delivers, we tolerate the
        // shortfall (consistent with the spec's allowance for trailing
        // empty groups), but we don't try to invent stations.
        _ = numberOfStations;
    }

    private static (float[] Heights, byte[] Trends, float[]? Uncertainties) ReadStationValues(IHdf5Group group, int numberOfTimes)
    {
        var raw = group.ReadRawCompoundDataset("values");

        var heightMember = raw.FindMember("waterLevelHeight", "surfaceHeight", "Height")
            ?? throw new InvalidOperationException(
                "S-104 dcf8 station 'values' compound is missing a height member " +
                "(expected 'waterLevelHeight', 'surfaceHeight', or 'Height').");

        var trendMember = raw.FindMember("waterLevelTrend", "trend", "Trend");

        int count = Math.Min(raw.RecordCount, numberOfTimes);
        var uncertainties = ReadUncertaintyMember(raw, count);
        var heights = new float[count];
        var trends = new byte[count];
        var span = raw.Data.AsSpan();

        for (int i = 0; i < count; i++)
        {
            var record = span.Slice(i * raw.RecordSize, raw.RecordSize);

            heights[i] = heightMember.Kind switch
            {
                CompoundMemberKind.Float32 => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(
                    record.Slice(heightMember.Offset, 4)),
                CompoundMemberKind.Float64 => (float)System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(
                    record.Slice(heightMember.Offset, 8)),
                _ => throw new NotSupportedException(
                    $"S-104 height member '{heightMember.Name}' has unsupported kind {heightMember.Kind}."),
            };

            trends[i] = trendMember is null ? (byte)0 : DecodeTrend(trendMember, record);
        }

        return (heights, trends, uncertainties);
    }

    // -------------------------------------------------------------------
    // Uncertainty (S-104 Ed 2.0.0 §10.2.2.4, §10.2.2.5, Table 10-3)
    // -------------------------------------------------------------------

    /// <summary>
    /// Reads the optional <c>uncertainty</c> member of a <c>values</c>
    /// compound (metres; fill value −1.0), or <c>null</c> when the records
    /// don't carry one.
    /// </summary>
    private static float[]? ReadUncertaintyMember(RawCompoundDataset raw, int count)
    {
        if (raw.FindMember("uncertainty") is not { Kind: CompoundMemberKind.Float32 or CompoundMemberKind.Float64 } member)
            return null;

        var result = new float[count];
        var span = raw.Data.AsSpan();
        for (int i = 0; i < count; i++)
        {
            result[i] = (float)ReadFloatingPointMember(span.Slice(i * raw.RecordSize, raw.RecordSize), member);
        }

        return result;
    }

    /// <summary>
    /// Reads the optional instance-level <c>uncertainty</c> dataset: a
    /// compound of an attribute name and its uncertainty, applying to every
    /// node unless a values record overrides it. S-104 has one entry, for
    /// <c>waterLevelHeight</c>, so the first valid value is taken. Returns
    /// <c>null</c> when the dataset is absent, unreadable or holds only the
    /// fill value.
    /// </summary>
    private static double? ReadInstanceUncertainty(IHdf5Group instance)
    {
        IReadOnlyList<double>? values;
        try
        {
            values = instance.TryReadCompoundMember("uncertainty", "value");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The dataset is optional; a malformed one means none.
            return null;
        }

        foreach (var value in values ?? [])
        {
            if (WaterLevelCoverage.IsUncertainty((float)value))
                return value;
        }

        return null;
    }

    /// <summary>
    /// Each record's uncertainty when it isn't the fill value, otherwise the
    /// instance's; <c>null</c> when neither is given anywhere.
    /// </summary>
    private static float[]? ResolveUncertainties(float[]? records, double? instance, int count)
    {
        if (records is null && instance is null)
            return null;

        var result = new float[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = records is not null && i < records.Length && WaterLevelCoverage.IsUncertainty(records[i])
                ? records[i]
                : (float?)instance ?? WaterLevelCoverage.UncertaintyFillValue;
        }

        return result;
    }
}
