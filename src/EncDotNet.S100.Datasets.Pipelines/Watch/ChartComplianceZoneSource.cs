using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S122.DataModel;
using EncDotNet.S100.Datasets.S124.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Datasets.Pipelines.Watch;

/// <summary>
/// Extracts chart-neutral <see cref="ComplianceZone"/>s from loaded ENC
/// (S-101, S-401, translated S-57), Marine Protected Area (S-122), and
/// Navigational Warning (S-124) datasets.
/// </summary>
/// <remarks>
/// <para>
/// <b>S-101</b> (including legacy 1.x / translated S-57 names normalized via
/// <see cref="S101LegacyFeatureNames"/>): extracts traffic routing zones
/// (<c>TrafficSeparationSchemeLanePart</c>, <c>SeparationZoneOrLine</c> surfaces,
/// <c>TrafficSeparationSchemeCrossing</c>, <c>TrafficSeparationSchemeRoundabout</c>,
/// <c>PrecautionaryArea</c>, <c>InshoreTrafficZone</c>), regulated areas
/// (<c>RestrictedArea</c>, <c>MilitaryPracticeArea</c>, <c>OffshoreProductionArea</c>,
/// <c>SubmarineTransitLane</c>, <c>MarineFarmCulture</c>, <c>SeaplaneLandingArea</c>),
/// and speed/restriction/dimension-bearing surfaces (<c>AnchorageArea</c>,
/// <c>MooringArea</c>, <c>Fairway</c>, <c>DredgedArea</c>, and related classes).
/// Overlapping ENC scale bands are deduplicated using <see cref="CellScaleRanking"/>:
/// a coarse cell's zone wholly covered by strictly finer cells is suppressed, and
/// <see cref="GetZonesAt"/> applies <see cref="CellScaleRanking.FinestBand"/> at the
/// queried position.
/// </para>
/// <para>
/// <b>S-122</b>: extracts <see cref="S122MarineProtectedArea"/> and
/// <see cref="S122RestrictedArea"/> surfaces with interior holes, multi-valued
/// restrictions and categories, temporal ranges, linked <see cref="S122Applicability"/>
/// vessel/cargo constraints, and linked <see cref="S122Regulations"/> /
/// <see cref="S122Restrictions"/> summaries.
/// </para>
/// <para>
/// <b>S-124</b>: evaluates loaded warnings together through
/// <see cref="NavigationalWarningSet"/> so cancelled or bulletin-superseded
/// warnings are excluded, and projects active warning surfaces (with holes),
/// validity ranges, restrictions, <c>navwarnTypeDetails</c> codes, and closure
/// vs. caution classification.
/// </para>
/// <para>
/// Per-dataset extraction is cached weakly against each <see cref="LoadedDataset"/>
/// via <see cref="ConditionalWeakTable{TKey, TValue}"/> so rebuilding the source
/// over mostly unchanged catalog snapshots reuses prior work. Thread-safe.
/// </para>
/// </remarks>
public sealed class ChartComplianceZoneSource
{
    // Exact statute mile (1609.344 m) per hour in metres per second (S-101 speedUnits = 3).
    private const double MetresPerSecondPerMilePerHour = 1609.344 / 3600.0;

    // S-124 FC 2.0.0 navwarnTypeDetails codes representing closures, exclusion
    // zones, live firing, explosives/mines, or waterway/lock closures.
    private static readonly HashSet<int> ClosureNavwarnTypeCodes =
    [
        35,  // Blasting Operation
        111, // Exclusion Zone
        112, // Explosive Device
        120, // Firing Exercise
        178, // Lock Closed
        190, // Military Exercise
        191, // Military Operation
        199, // Opening or Closing of Harbour
        201, // Opening or Closing of Waters
        206, // Presence of Naval Mines
    ];

    // S-101 surface feature classes included whenever they carry at least one
    // compliance attribute (speed limit, restriction, draught, or length limit).
    private static readonly HashSet<string> AttributeDrivenS101Classes = new(StringComparer.Ordinal)
    {
        "AnchorageArea",
        "Berth",
        "CableArea",
        "CargoTranshipmentArea",
        "CautionArea",
        "DeepWaterRoutePart",
        "DockArea",
        "DredgedArea",
        "DryDock",
        "DumpingGround",
        "Fairway",
        "FishingGround",
        "FloatingDock",
        "HarbourFacility",
        "MooringArea",
        "SubmarinePipelineArea",
        "TerritorialSeaArea",
    };

    private static readonly ConditionalWeakTable<LoadedDataset, Lazy<DatasetEntry>> Cache = [];

    private readonly IReadOnlyList<LoadedDataset> _datasets;
    private readonly Lazy<CompiledCatalog> _compiled;

    private ChartComplianceZoneSource(IReadOnlyList<LoadedDataset> datasets)
    {
        _datasets = datasets;
        _compiled = new Lazy<CompiledCatalog>(Compile, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Builds a compliance zone source from a catalog snapshot.</summary>
    /// <param name="datasets">The loaded datasets, such as <see cref="IDatasetCatalog.Datasets"/>.</param>
    /// <returns>The source.</returns>
    public static ChartComplianceZoneSource FromDatasets(IEnumerable<LoadedDataset> datasets)
    {
        ArgumentNullException.ThrowIfNull(datasets);
        return new ChartComplianceZoneSource(datasets.OrderBy(d => d.Id.Value, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Returns all active compliance zones across the source, with overlapping
    /// S-101 scale bands deduplicated and withdrawn S-124 warnings excluded.
    /// </summary>
    /// <param name="at">
    /// Optional reference instant for S-124 withdrawal checks (cancellation dates,
    /// cancelling warnings, and in-force bulletins). When <see langword="null"/>,
    /// warnings cancelled by another loaded dataset or superseded by a later
    /// loaded bulletin are excluded while cancellation dates remain on each
    /// zone's <see cref="ComplianceZone.FixedDateRanges"/>.
    /// </param>
    /// <returns>The immutable zone set.</returns>
    public ComplianceZoneSet GetZones(DateTimeOffset? at = null)
    {
        var catalog = _compiled.Value;
        var zones = new List<ComplianceZone>(catalog.StaticZones.Count + catalog.Warnings.Count);
        zones.AddRange(catalog.StaticZones);
        AddActiveWarnings(catalog, extent: null, at, zones);
        return zones.Count == 0 ? ComplianceZoneSet.Empty : new ComplianceZoneSet(zones);
    }

    /// <summary>
    /// Returns active compliance zones whose bounding box overlaps <paramref name="extent"/>.
    /// </summary>
    /// <param name="extent">The WGS-84 query box.</param>
    /// <param name="at">Optional reference instant for S-124 withdrawal checks.</param>
    /// <returns>The matching zones.</returns>
    public ComplianceZoneSet GetZones(BoundingBox extent, DateTimeOffset? at = null)
    {
        ArgumentNullException.ThrowIfNull(extent);
        var catalog = _compiled.Value;
        var zones = new List<ComplianceZone>();
        foreach (var zone in catalog.StaticZones)
        {
            if (Overlaps(zone.Bounds, extent))
            {
                zones.Add(zone);
            }
        }

        AddActiveWarnings(catalog, extent, at, zones);
        return zones.Count == 0 ? ComplianceZoneSet.Empty : new ComplianceZoneSet(zones);
    }

    /// <summary>
    /// Returns active compliance zones whose bounding box overlaps at least one
    /// area in <paramref name="areas"/>.
    /// </summary>
    /// <param name="areas">The watch areas to scope the query to.</param>
    /// <param name="at">Optional reference instant for S-124 withdrawal checks.</param>
    /// <returns>The matching zones, or <see cref="ComplianceZoneSet.Empty"/> when <paramref name="areas"/> is empty.</returns>
    public ComplianceZoneSet GetZones(WatchAreaSet areas, DateTimeOffset? at = null)
    {
        ArgumentNullException.ThrowIfNull(areas);
        if (areas.Areas.Count == 0)
        {
            return ComplianceZoneSet.Empty;
        }

        BoundingBox[] boxes = [.. areas.Areas.Select(a => a.Bounds)];
        var catalog = _compiled.Value;
        var zones = new List<ComplianceZone>();
        foreach (var zone in catalog.StaticZones)
        {
            if (boxes.Any(b => Overlaps(zone.Bounds, b)))
            {
                zones.Add(zone);
            }
        }

        foreach (var warning in catalog.Warnings)
        {
            if (boxes.Any(b => Overlaps(warning.Zone.Bounds, b))
                && IsWarningActive(catalog.WarningSet, warning.Info, at))
            {
                zones.Add(warning.Zone);
            }
        }

        return zones.Count == 0 ? ComplianceZoneSet.Empty : new ComplianceZoneSet(zones);
    }

    /// <summary>
    /// Returns all compliance zones containing <paramref name="position"/>,
    /// applying S-101 <see cref="CellScaleRanking.FinestBand"/> at
    /// <paramref name="position"/> and optional temporal validity / S-124
    /// withdrawal checks at <paramref name="at"/>.
    /// </summary>
    /// <param name="position">The WGS-84 position to test.</param>
    /// <param name="at">
    /// Optional instant at which temporal validity (<see cref="ComplianceZone.IsInForceAt"/>)
    /// and S-124 withdrawal status are evaluated. When <see langword="null"/>,
    /// temporal validity is not filtered.
    /// </param>
    /// <returns>The matching zones.</returns>
    public IReadOnlyList<ComplianceZone> GetZonesAt(GeoPosition position, DateTimeOffset? at = null)
    {
        var catalog = _compiled.Value;
        var coveringCells = catalog.S101Cells.Where(c => c.Covers(position)).ToList();
        HashSet<S101CellEntry>? finestCells = coveringCells.Count > 1
            ? new HashSet<S101CellEntry>(
                CellScaleRanking.FinestBand(coveringCells, static c => c.Rank),
                ReferenceEqualityComparer.Instance)
            : null;

        var result = new List<ComplianceZone>();
        foreach (var cell in coveringCells)
        {
            if (finestCells is not null && !finestCells.Contains(cell))
            {
                continue;
            }

            foreach (var zone in cell.Zones)
            {
                if (zone.Contains(position) && (at is not { } time || zone.IsInForceAt(time)))
                {
                    result.Add(zone);
                }
            }
        }

        foreach (var zone in catalog.S122Zones)
        {
            if (zone.Contains(position) && (at is not { } time || zone.IsInForceAt(time)))
            {
                result.Add(zone);
            }
        }

        foreach (var warning in catalog.Warnings)
        {
            if (warning.Zone.Contains(position)
                && IsWarningActive(catalog.WarningSet, warning.Info, at)
                && (at is not { } time || warning.Zone.IsInForceAt(time)))
            {
                result.Add(warning.Zone);
            }
        }

        return result;
    }

    private static void AddActiveWarnings(
        CompiledCatalog catalog,
        BoundingBox? extent,
        DateTimeOffset? at,
        List<ComplianceZone> target)
    {
        foreach (var warning in catalog.Warnings)
        {
            if (extent is not null && !Overlaps(warning.Zone.Bounds, extent))
            {
                continue;
            }

            if (IsWarningActive(catalog.WarningSet, warning.Info, at))
            {
                target.Add(warning.Zone);
            }
        }
    }

    private static bool IsWarningActive(NavigationalWarningSet warningSet, NavigationalWarningInfo info, DateTimeOffset? at)
    {
        if (at is { } time)
        {
            return warningSet.WithdrawnAt(info, time) is null;
        }

        // Without an explicit query time, drop warnings explicitly cancelled or
        // superseded by a loaded bulletin, while leaving CancellationDate to
        // temporal evaluation on the zone's FixedDateRanges.
        return warningSet.WithdrawnAt(info, DateTimeOffset.MaxValue) is not { } withdrawn
            || withdrawn.Reason == NavigationalWarningStatusReason.CancellationDate;
    }

    private CompiledCatalog Compile()
    {
        var s101Cells = new List<S101CellEntry>();
        var s122Zones = new List<ComplianceZone>();
        var warningZones = new List<WarningZoneEntry>();
        var warningMessages = new List<NavigationalWarningInfo>();

        foreach (var dataset in _datasets)
        {
            var entry = EntryOf(dataset);
            if (entry.S101Cell is { } cell)
            {
                s101Cells.Add(cell);
            }

            if (entry.S122Zones.Count > 0)
            {
                s122Zones.AddRange(entry.S122Zones);
            }

            if (entry.S124Message is { } msg)
            {
                warningMessages.Add(msg);
            }

            if (entry.S124Parts.Count > 0)
            {
                warningZones.AddRange(entry.S124Parts);
            }
        }

        var staticZones = new List<ComplianceZone>();
        foreach (var cell in s101Cells)
        {
            foreach (var zone in cell.Zones)
            {
                if (!IsWhollyCoveredByFinerCells(cell, zone, s101Cells))
                {
                    staticZones.Add(zone);
                }
            }
        }

        staticZones.AddRange(s122Zones);

        var warningSet = warningMessages.Count == 0
            ? NavigationalWarningSet.Empty
            : new NavigationalWarningSet(warningMessages);

        return new CompiledCatalog(s101Cells, s122Zones, staticZones, warningZones, warningSet);
    }

    private static bool IsWhollyCoveredByFinerCells(
        S101CellEntry cell,
        ComplianceZone zone,
        List<S101CellEntry> allCells)
    {
        List<S101CellEntry>? finer = null;
        foreach (var other in allCells)
        {
            if (!ReferenceEquals(other, cell)
                && CellScaleRanking.IsFiner(other.Rank, cell.Rank)
                && Overlaps(other.Bounds, zone.Bounds))
            {
                (finer ??= []).Add(other);
            }
        }

        if (finer is null)
        {
            return false;
        }

        foreach (var surface in zone.Surfaces)
        {
            var ring = surface.ExteriorRing;
            if (ring.Count == 0)
            {
                continue;
            }

            double sumLat = 0;
            double sumLon = 0;
            foreach (var vertex in ring)
            {
                if (!CoveredByAny(finer, vertex))
                {
                    return false;
                }

                sumLat += vertex.Latitude;
                sumLon += vertex.Longitude;
            }

            var centroid = new GeoPosition(sumLat / ring.Count, sumLon / ring.Count);
            if (!CoveredByAny(finer, centroid))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CoveredByAny(List<S101CellEntry> cells, GeoPosition point)
    {
        foreach (var cell in cells)
        {
            if (cell.Covers(point))
            {
                return true;
            }
        }

        return false;
    }

    private static DatasetEntry EntryOf(LoadedDataset dataset) => Cache.GetValue(
        dataset,
        static d => new Lazy<DatasetEntry>(() => ReadDataset(d), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static DatasetEntry ReadDataset(LoadedDataset dataset) => dataset.Data switch
    {
        S101DatasetData s101 => ReadS101(dataset, s101),
        S122DatasetData s122 => ReadS122(dataset, s122),
        S124DatasetData s124 => ReadS124(dataset, s124),
        _ => DatasetEntry.Empty,
    };

    // ── S-101 ────────────────────────────────────────────────────────

    private static DatasetEntry ReadS101(LoadedDataset dataset, S101DatasetData s101)
    {
        var cell = s101.Dataset;
        var document = cell.Document;
        var features = new S101VectorSource(cell).GetFeatures();
        var rank = S101DatasetProcessor.ResolveCellRank(features, s101.CompilationScale);
        var coverage = CoverageAreaResolver.Resolve(features);

        Dictionary<uint, S101FeatureRecord>? records = null;
        var zones = new List<ComplianceZone>();

        foreach (var feature in features)
        {
            IS100Feature geometry = feature;
            if (geometry.Surfaces.Count == 0)
            {
                continue;
            }

            SurfacePart[] validSurfaces = [.. geometry.Surfaces.Where(s => s.ExteriorRing.Count >= 3)];
            if (validSurfaces.Length == 0)
            {
                continue;
            }

            var normalizedType = S101LegacyFeatureNames.Normalize(feature.FeatureType);
            var inherentKind = ClassifyInherentS101(normalizedType);
            var isAttributeDriven = inherentKind is null && AttributeDrivenS101Classes.Contains(normalizedType);
            if (inherentKind is null && !isAttributeDriven)
            {
                continue;
            }

            records ??= document.Features.GroupBy(f => f.RecordId).ToDictionary(g => g.Key, g => g.First());
            var rows = records.TryGetValue((uint)feature.Id, out var record)
                ? CatalogRouteAreaSource.Rows(document, record)
                : [];

            var speedLimits = ReadS101SpeedLimits(rows);
            var maxDraught = ReadPositiveDouble(rows, "maximumPermittedDraught") is { } draught
                ? Depth.FromMetres(draught)
                : (Depth?)null;
            var maxLength = ReadPositiveDouble(rows, "maximumPermittedVesselLength") is { } length
                ? Length.FromMetres(length)
                : (Length?)null;
            var restrictions = ReadIntCodes(rows, "restriction", "RESTRN");

            if (isAttributeDriven
                && speedLimits.Count == 0
                && restrictions.Count == 0
                && maxDraught is null
                && maxLength is null)
            {
                continue;
            }

            var categories = ReadS101Categories(normalizedType, rows);
            var orientation = ReadDouble(rows, "orientationValue", "ORIENT") is { } degrees
                ? Angle.FromDegrees(degrees)
                : (Angle?)null;
            var trafficFlow = ReadTrafficFlow(rows);
            var fixedRanges = ReadS101DateRanges(rows, "fixedDateRange", "DATSTA", "DATEND");
            var periodicRanges = ReadS101DateRanges(rows, "periodicDateRange", "PERSTA", "PEREND");
            var name = CatalogRouteAreaSource.Name(rows);
            var kind = ResolveS101ZoneKind(inherentKind, normalizedType, speedLimits, restrictions, categories, maxDraught, maxLength);
            var featureId = feature.Id.ToString(CultureInfo.InvariantCulture);

            zones.Add(new ComplianceZone($"{dataset.Id.Value}/{featureId}", kind, validSurfaces)
            {
                SourceProduct = dataset.Spec.Name,
                Source = new WatchFeatureLink(dataset.Id.Value, featureId, normalizedType),
                Name = name,
                Orientation = orientation,
                IsOmnidirectional = kind == ComplianceZoneKind.TssLane && orientation is null,
                TrafficFlow = trafficFlow,
                SpeedLimits = speedLimits,
                MaximumPermittedDraught = maxDraught,
                MaximumPermittedLength = maxLength,
                Restrictions = restrictions,
                Categories = categories,
                FixedDateRanges = fixedRanges,
                PeriodicDateRanges = periodicRanges,
            });
        }

        return new DatasetEntry(
            S101Cell: new S101CellEntry(dataset.Bounds, rank, coverage, zones),
            S122Zones: [],
            S124Message: null,
            S124Parts: []);
    }

    private static ComplianceZoneKind? ClassifyInherentS101(string normalizedType) => normalizedType switch
    {
        "TrafficSeparationSchemeLanePart" => ComplianceZoneKind.TssLane,
        "SeparationZoneOrLine" => ComplianceZoneKind.SeparationZone,
        "TrafficSeparationSchemeCrossing" => ComplianceZoneKind.TssCrossing,
        "TrafficSeparationSchemeRoundabout" => ComplianceZoneKind.TssRoundabout,
        "PrecautionaryArea" => ComplianceZoneKind.PrecautionaryArea,
        "InshoreTrafficZone" => ComplianceZoneKind.InshoreTrafficZone,
        "RestrictedArea" => ComplianceZoneKind.RestrictedArea,
        "MilitaryPracticeArea" => ComplianceZoneKind.RestrictedArea,
        "OffshoreProductionArea" => ComplianceZoneKind.RestrictedArea,
        "SubmarineTransitLane" => ComplianceZoneKind.RestrictedArea,
        "MarineFarmCulture" => ComplianceZoneKind.RestrictedArea,
        "SeaplaneLandingArea" => ComplianceZoneKind.RestrictedArea,
        _ => null,
    };

    private static ComplianceZoneKind ResolveS101ZoneKind(
        ComplianceZoneKind? inherentKind,
        string normalizedType,
        List<ComplianceSpeedLimit> speedLimits,
        List<int> restrictions,
        List<int> categories,
        Depth? maxDraught,
        Length? maxLength)
    {
        var isSpeedOnly = speedLimits.Count > 0
            && maxDraught is null
            && maxLength is null
            && restrictions.All(r => r == 27)
            && categories.All(c => c == 24);

        if (inherentKind is { } kind)
        {
            if (normalizedType == "RestrictedArea" && isSpeedOnly)
            {
                return ComplianceZoneKind.SpeedZone;
            }

            return kind;
        }

        return isSpeedOnly ? ComplianceZoneKind.SpeedZone : ComplianceZoneKind.RestrictedArea;
    }

    private static List<ComplianceSpeedLimit> ReadS101SpeedLimits(List<CatalogRouteAreaSource.Row> rows)
    {
        var limits = new List<ComplianceSpeedLimit>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Parent != 0 || !string.Equals(rows[i].Code, "vesselSpeedLimit", StringComparison.Ordinal))
            {
                continue;
            }

            var rawLimit = Sub(rows, i, "speedLimit");
            if (rawLimit is null
                || !double.TryParse(rawLimit, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || value < 0
                || double.IsNaN(value)
                || double.IsInfinity(value))
            {
                continue;
            }

            var rawUnits = Sub(rows, i, "speedUnits");
            var unitCode = rawUnits is not null && int.TryParse(rawUnits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u)
                ? u
                : 4;
            var speed = ConvertS101Speed(value, unitCode);
            var vesselClass = Sub(rows, i, "vesselClass");
            limits.Add(new ComplianceSpeedLimit(speed, vesselClass));
        }

        // Fallback for bare top-level speedLimit (S-101 uom = knots).
        if (limits.Count == 0 && ReadDouble(rows, "speedLimit") is { } topLevel && topLevel >= 0)
        {
            limits.Add(new ComplianceSpeedLimit(Speed.FromKnots(topLevel)));
        }

        return limits;
    }

    internal static Speed ConvertS101Speed(double value, int speedUnitCode) => speedUnitCode switch
    {
        1 => Speed.FromMetresPerSecond(value),
        2 => Speed.FromKilometresPerHour(value),
        3 => Speed.FromMetresPerSecond(value * MetresPerSecondPerMilePerHour),
        _ => Speed.FromKnots(value), // 4 = Knots (and default per S-101 FC)
    };

    private static List<int> ReadS101Categories(string normalizedType, List<CatalogRouteAreaSource.Row> rows) => normalizedType switch
    {
        "RestrictedArea" => ReadIntCodes(rows, "categoryOfRestrictedArea", "CATREA"),
        "MilitaryPracticeArea" => ReadIntCodes(rows, "categoryOfMilitaryPracticeArea", "CATMPA"),
        "AnchorageArea" => ReadIntCodes(rows, "categoryOfAnchorage", "CATACH"),
        _ => [],
    };

    private static List<S100DateRange> ReadS101DateRanges(
        List<CatalogRouteAreaSource.Row> rows,
        string complexCode,
        string s57Start,
        string s57End)
    {
        var ranges = new List<S100DateRange>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Parent != 0 || !string.Equals(rows[i].Code, complexCode, StringComparison.Ordinal))
            {
                continue;
            }

            var dateStart = Sub(rows, i, "dateStart");
            var dateEnd = Sub(rows, i, "dateEnd");
            var timeStart = Sub(rows, i, "timeOfDayStart");
            var timeEnd = Sub(rows, i, "timeOfDayEnd");
            if (dateStart is not null || dateEnd is not null)
            {
                ranges.Add(new S100DateRange(dateStart, dateEnd, timeStart, timeEnd));
            }
        }

        if (ranges.Count == 0)
        {
            var start = rows.FirstOrDefault(r => r.Parent == 0 && r.Code == s57Start && r.Value.Length > 0).Value;
            var end = rows.FirstOrDefault(r => r.Parent == 0 && r.Code == s57End && r.Value.Length > 0).Value;
            if (start is not null || end is not null)
            {
                ranges.Add(new S100DateRange(start, end));
            }
        }

        return ranges;
    }

    private static TrafficFlow? ReadTrafficFlow(List<CatalogRouteAreaSource.Row> rows)
    {
        var codes = ReadIntCodes(rows, "trafficFlow", "TRAFIC");
        return codes is [var code, ..] && Enum.IsDefined(typeof(TrafficFlow), code) ? (TrafficFlow)code : null;
    }

    private static List<int> ReadIntCodes(List<CatalogRouteAreaSource.Row> rows, params string[] codes)
    {
        foreach (var code in codes)
        {
            var values = rows
                .Where(r => r.Parent == 0 && r.Code == code)
                .SelectMany(r => r.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
                .OfType<int>()
                .Distinct()
                .ToList();
            if (values.Count > 0)
            {
                return values;
            }
        }

        return [];
    }

    private static double? ReadDouble(List<CatalogRouteAreaSource.Row> rows, params string[] codes)
    {
        foreach (var code in codes)
        {
            foreach (var row in rows)
            {
                if (row.Parent == 0
                    && row.Code == code
                    && double.TryParse(row.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && !double.IsNaN(value)
                    && !double.IsInfinity(value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static double? ReadPositiveDouble(List<CatalogRouteAreaSource.Row> rows, params string[] codes) =>
        ReadDouble(rows, codes) is { } value && value > 0 ? value : null;

    private static string? Sub(List<CatalogRouteAreaSource.Row> rows, int parentIndex, string code)
    {
        var parentRowNumber = parentIndex + 1;
        foreach (var row in rows)
        {
            if (row.Parent == parentRowNumber && row.Code == code && !string.IsNullOrWhiteSpace(row.Value))
            {
                return row.Value.Trim();
            }
        }

        return null;
    }

    // ── S-122 ────────────────────────────────────────────────────────

    private static DatasetEntry ReadS122(LoadedDataset dataset, S122DatasetData s122)
    {
        S122MarineProtectedAreaDataset typed;
        try
        {
            typed = S122MarineProtectedAreaDataset.From(s122.Model, out _);
        }
        catch (InvalidOperationException)
        {
            return DatasetEntry.Empty;
        }

        var zones = new List<ComplianceZone>();
        foreach (var feature in typed.Features)
        {
            if (feature is not S122FeatureBase { GeometryKind: S122GeometryKind.Surface, Coordinates.Count: >= 3 } surface)
            {
                continue;
            }

            ComplianceZoneKind kind;
            IReadOnlyList<int> restrictions;
            IReadOnlyList<int> categories;
            switch (feature)
            {
                case S122MarineProtectedArea mpa:
                    (kind, restrictions, categories) = (ComplianceZoneKind.MarineProtectedArea, mpa.Restrictions, mpa.CategoriesOfRestrictedArea);
                    break;
                case S122RestrictedArea restricted:
                    (kind, restrictions, categories) = (ComplianceZoneKind.RestrictedArea, restricted.Restrictions, restricted.CategoriesOfRestrictedArea);
                    break;
                default:
                    continue;
            }

            var linkedRxNs = surface.InformationReferences
                .Select(r => r.Target)
                .OfType<S122AbstractRxN>()
                .ToList();

            var fixedRanges = BuildS122FixedDateRanges(surface, linkedRxNs);
            var periodicRanges = BuildS122PeriodicDateRanges(surface, linkedRxNs);
            var applicability = BuildS122Applicability(surface, linkedRxNs);
            var summary = BuildS122Summary(surface, linkedRxNs);

            zones.Add(new ComplianceZone(
                $"{dataset.Id.Value}/{surface.Id}",
                kind,
                [new SurfacePart(surface.Coordinates, surface.InteriorRings)])
            {
                SourceProduct = "S-122",
                Source = new WatchFeatureLink(dataset.Id.Value, surface.Id, surface.FeatureType),
                Name = surface.FeatureName,
                Restrictions = restrictions,
                Categories = categories,
                FixedDateRanges = fixedRanges,
                PeriodicDateRanges = periodicRanges,
                Applicability = applicability,
                Summary = summary,
            });
        }

        return new DatasetEntry(S101Cell: null, S122Zones: zones, S124Message: null, S124Parts: []);
    }

    private static List<S100DateRange> BuildS122FixedDateRanges(S122FeatureBase surface, List<S122AbstractRxN> linkedRxNs)
    {
        if (surface.FixedDateRange is { } own)
        {
            return [new S100DateRange(own.DateStart, own.DateEnd)];
        }

        var fromRxN = new List<S100DateRange>();
        foreach (var rxn in linkedRxNs)
        {
            if (rxn.FixedDateRange is { } r)
            {
                fromRxN.Add(new S100DateRange(r.DateStart, r.DateEnd));
            }
        }

        return fromRxN;
    }

    private static List<S100DateRange> BuildS122PeriodicDateRanges(S122FeatureBase surface, List<S122AbstractRxN> linkedRxNs)
    {
        if (surface.PeriodicDateRanges.Count > 0)
        {
            return surface.PeriodicDateRanges.Select(p => new S100DateRange(p.DateStart, p.DateEnd)).ToList();
        }

        var fromRxN = new List<S100DateRange>();
        foreach (var rxn in linkedRxNs)
        {
            foreach (var p in rxn.PeriodicDateRanges)
            {
                fromRxN.Add(new S100DateRange(p.DateStart, p.DateEnd));
            }
        }

        return fromRxN;
    }

    private static ComplianceApplicability? BuildS122Applicability(S122FeatureBase surface, List<S122AbstractRxN> linkedRxNs)
    {
        var sources = surface.InformationReferences
            .Select(r => r.Target)
            .OfType<S122Applicability>()
            .Concat(linkedRxNs.SelectMany(rxn => rxn.InformationReferences.Select(r => r.Target).OfType<S122Applicability>()))
            .Distinct()
            .ToList();

        if (sources.Count == 0)
        {
            return null;
        }

        Length? minLength = null;
        Length? maxLength = null;
        Depth? minDraught = null;
        Depth? maxDraught = null;
        double? minGt = null;
        double? maxGt = null;
        bool? inBallast = null;
        var shipTypes = new SortedSet<int>();
        var cargo = new List<int>();
        var dangerousCargo = new List<int>();

        foreach (var app in sources)
        {
            inBallast ??= app.InBallast;

            if (app.CategoryOfVessel is { } vesselCat)
            {
                shipTypes.UnionWith(ChartReportingRules.ShipTypesForCategoryOfVessel(vesselCat));
            }

            cargo.AddRange(app.CategoriesOfCargo);
            dangerousCargo.AddRange(app.CategoriesOfDangerousOrHazardousCargo);

            foreach (var m in app.VesselMeasurements)
            {
                if (m.VesselsCharacteristicsValue is not { } val || double.IsNaN(val) || double.IsInfinity(val))
                {
                    continue;
                }

                switch (m.VesselsCharacteristics)
                {
                    // 1 = Length Overall, 2 = Length at Waterline (unit 1 = Metres or omitted)
                    case 1 or 2 when m.VesselsCharacteristicsUnit is null or 1:
                        ApplyComparison(m.ComparisonOperator, Length.FromMetres(val), ref minLength, ref maxLength);
                        break;

                    // 4 = Draught (unit 1 = Metres or omitted)
                    case 4 when m.VesselsCharacteristicsUnit is null or 1:
                        ApplyComparison(m.ComparisonOperator, Depth.FromMetres(val), ref minDraught, ref maxDraught);
                        break;

                    // 10 = Gross Tonnage (unit 6 = Gross Ton, 4 = Ton, or omitted)
                    case 10 when m.VesselsCharacteristicsUnit is null or 6 or 4:
                        ApplyComparison(m.ComparisonOperator, val, ref minGt, ref maxGt);
                        break;
                }
            }
        }

        var result = new ComplianceApplicability
        {
            MinimumLength = minLength,
            MaximumLength = maxLength,
            MinimumDraught = minDraught,
            MaximumDraught = maxDraught,
            MinimumGrossTonnage = minGt,
            MaximumGrossTonnage = maxGt,
            ShipTypes = [.. shipTypes],
            CargoCategories = cargo,
            DangerousCargoCategories = dangerousCargo,
            InBallast = inBallast,
        };

        return result.IsUnconstrained ? null : result;
    }

    private static void ApplyComparison<T>(int? comparisonOperator, T value, ref T? minimum, ref T? maximum)
        where T : struct, IComparable<T>
    {
        switch (comparisonOperator)
        {
            case 1 or 2: // Greater Than / Greater Than or Equal To
                minimum = minimum is { } existingMin && existingMin.CompareTo(value) > 0 ? existingMin : value;
                break;
            case 3 or 4: // Less Than / Less Than or Equal To
                maximum = maximum is { } existingMax && existingMax.CompareTo(value) < 0 ? existingMax : value;
                break;
            case 5: // Equal To
                minimum = value;
                maximum = value;
                break;
        }
    }

    private static string? BuildS122Summary(S122FeatureBase surface, List<S122AbstractRxN> linkedRxNs)
    {
        var snippets = new List<string>();

        // Prefer Regulations and Restrictions over Recommendations.
        var prioritized = linkedRxNs
            .OrderBy(r => r is S122Regulations or S122Restrictions ? 0 : 1);

        foreach (var rxn in prioritized)
        {
            foreach (var code in rxn.RxNCodes)
            {
                if (!string.IsNullOrWhiteSpace(code.Headline))
                {
                    AddDistinct(snippets, code.Headline.Trim());
                }
            }

            if (!string.IsNullOrWhiteSpace(rxn.TextContent))
            {
                AddDistinct(snippets, rxn.TextContent.Trim());
            }
        }

        if (snippets.Count == 0 && !string.IsNullOrWhiteSpace(surface.TextContent))
        {
            snippets.Add(surface.TextContent.Trim());
        }

        return snippets.Count == 0 ? null : string.Join("; ", snippets);
    }

    private static void AddDistinct(List<string> items, string value)
    {
        if (!items.Contains(value, StringComparer.Ordinal))
        {
            items.Add(value);
        }
    }

    // ── S-124 ────────────────────────────────────────────────────────

    private static DatasetEntry ReadS124(LoadedDataset dataset, S124DatasetData s124)
    {
        S124NavigationalWarning warning;
        try
        {
            warning = S124NavigationalWarning.From(s124.Model, out _);
        }
        catch (InvalidOperationException)
        {
            return DatasetEntry.Empty;
        }

        var message = warning.Preamble is not null ? S124WarningInfo.Message(warning) : null;
        var partEntries = new List<WarningZoneEntry>();

        foreach (var part in warning.Parts)
        {
            var surfaces = new List<SurfacePart>();
            if (part.GeometryKind == S124GeometryKind.Surface && part.Coordinates.Count >= 3)
            {
                surfaces.Add(new SurfacePart(part.Coordinates, part.InteriorRings));
            }

            foreach (var affected in part.AffectedAreas)
            {
                if (affected.GeometryKind == S124GeometryKind.Surface && affected.Coordinates.Count >= 3)
                {
                    surfaces.Add(new SurfacePart(affected.Coordinates, affected.InteriorRings));
                }
            }

            if (surfaces.Count == 0)
            {
                continue;
            }

            var info = S124WarningInfo.From(warning, part);
            var restrictions = new List<int>();
            if (part.Restriction is { } partRestriction)
            {
                restrictions.Add(partRestriction);
            }

            foreach (var affected in part.AffectedAreas)
            {
                if (affected.Restriction is { } areaRestriction && !restrictions.Contains(areaRestriction))
                {
                    restrictions.Add(areaRestriction);
                }
            }

            var isClosure = IsClosureWarning(restrictions, part.NavwarnTypeCode);
            var fixedRanges = BuildS124FixedDateRanges(part.ValidityRanges, info.CancellationDate);
            var summary = FirstNonEmpty(part.WarningInformation, info.Title, info.WarningType);

            var zone = new ComplianceZone(
                $"{dataset.Id.Value}/{part.Id}",
                ComplianceZoneKind.NavigationalWarning,
                surfaces)
            {
                SourceProduct = "S-124",
                Source = new WatchFeatureLink(dataset.Id.Value, part.Id, "NavwarnPart"),
                Name = FirstNonEmpty(info.Title, info.WarningType, info.Label),
                Restrictions = restrictions,
                FixedDateRanges = fixedRanges,
                IsClosureWarning = isClosure,
                NavwarnTypeCode = part.NavwarnTypeCode,
                WarningLabel = info.Label,
                Summary = summary,
            };

            partEntries.Add(new WarningZoneEntry(zone, info));
        }

        return new DatasetEntry(S101Cell: null, S122Zones: [], S124Message: message, S124Parts: partEntries);
    }

    private static bool IsClosureWarning(List<int> restrictions, int? navwarnTypeCode)
    {
        foreach (var restriction in restrictions)
        {
            if (restriction is 7 or 14 or 25)
            {
                return true;
            }
        }

        return navwarnTypeCode is { } code && ClosureNavwarnTypeCodes.Contains(code);
    }

    private static List<S100DateRange> BuildS124FixedDateRanges(
        IReadOnlyList<S124DateRange> validityRanges,
        DateTimeOffset? cancellationDate)
    {
        if (validityRanges.Count == 0)
        {
            return cancellationDate is { } cancel
                ? [new S100DateRange(null, FormatUtc(cancel))]
                : [];
        }

        var ranges = new List<S100DateRange>(validityRanges.Count);
        foreach (var range in validityRanges)
        {
            var effectiveEnd = (range.End, cancellationDate) switch
            {
                (DateTimeOffset end, DateTimeOffset cancel) => end <= cancel ? end : cancel,
                (DateTimeOffset end, null) => end,
                (null, DateTimeOffset cancel) => cancel,
                _ => (DateTimeOffset?)null,
            };

            ranges.Add(new S100DateRange(
                range.Start is { } start ? FormatUtc(start) : null,
                effectiveEnd is { } endMoment ? FormatUtc(endMoment) : null));
        }

        return ranges;
    }

    private static string FormatUtc(DateTimeOffset moment) =>
        moment.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }

    // ── Geometry helpers ─────────────────────────────────────────────

    private static bool Overlaps(BoundingBox a, BoundingBox b)
    {
        if (a.SouthLatitude > b.NorthLatitude || a.NorthLatitude < b.SouthLatitude)
        {
            return false;
        }

        foreach (var x in LongitudeIntervals(a))
        {
            foreach (var y in LongitudeIntervals(b))
            {
                if (x.West <= y.East && x.East >= y.West)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<(double West, double East)> LongitudeIntervals(BoundingBox box)
    {
        if (box.WestLongitude <= box.EastLongitude)
        {
            yield return (box.WestLongitude, box.EastLongitude);
        }
        else
        {
            yield return (box.WestLongitude, 180);
            yield return (-180, box.EastLongitude);
        }
    }

    private static bool BoxContains(BoundingBox box, GeoPosition point)
    {
        if (point.Latitude < box.SouthLatitude || point.Latitude > box.NorthLatitude)
        {
            return false;
        }

        var lon = point.Longitude - 360 * Math.Floor((point.Longitude + 180) / 360);
        return box.WestLongitude <= box.EastLongitude
            ? lon >= box.WestLongitude && lon <= box.EastLongitude
            : lon >= box.WestLongitude || lon <= box.EastLongitude;
    }

    // ── Cache records ────────────────────────────────────────────────

    private sealed record DatasetEntry(
        S101CellEntry? S101Cell,
        IReadOnlyList<ComplianceZone> S122Zones,
        NavigationalWarningInfo? S124Message,
        IReadOnlyList<WarningZoneEntry> S124Parts)
    {
        public static DatasetEntry Empty { get; } = new(null, [], null, []);
    }

    private sealed class S101CellEntry(
        BoundingBox bounds,
        CellRank? rank,
        IReadOnlyList<CoverageArea> coverage,
        IReadOnlyList<ComplianceZone> zones)
    {
        public BoundingBox Bounds { get; } = bounds;

        public CellRank? Rank { get; } = rank;

        public IReadOnlyList<ComplianceZone> Zones { get; } = zones;

        public bool Covers(GeoPosition position)
        {
            if (coverage.Count == 0)
            {
                return BoxContains(Bounds, position);
            }

            foreach (var area in coverage)
            {
                if (area.Contains(position.Latitude, position.Longitude))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed record WarningZoneEntry(ComplianceZone Zone, NavigationalWarningInfo Info);

    private sealed record CompiledCatalog(
        List<S101CellEntry> S101Cells,
        List<ComplianceZone> S122Zones,
        List<ComplianceZone> StaticZones,
        List<WarningZoneEntry> Warnings,
        NavigationalWarningSet WarningSet);
}
