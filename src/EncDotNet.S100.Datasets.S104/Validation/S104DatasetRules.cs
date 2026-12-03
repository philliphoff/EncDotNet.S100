using System.Globalization;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S104.Validation;

/// <summary>
/// The default <see cref="ValidationRuleSet{TModel}"/> of normative rules
/// for an S-104 <see cref="S104Dataset"/>. Rule identifiers follow the
/// convention <c>S104-R-{clause}</c> for normative rules and
/// <c>S104-PROJ-{kind}</c> for projection-diagnostic surrogates,
/// traceable back to S-104 (Edition 2.0.0) and S-100 Part 10c.
/// </summary>
/// <remarks>
/// <para>
/// This is the V-2 rule pack as defined in
/// <c>docs/design/enc-validation-checks.md</c>. Rules read off the
/// strongly-typed <see cref="S104Dataset"/> produced by
/// <see cref="S104DatasetReader"/>; structural-schema failures the
/// reader cannot tolerate are thrown as
/// <see cref="EncDotNet.S100.Hdf5.S100DatasetSchemaException"/> at
/// read time (and unsupported data-coding-format selections as
/// <see cref="EncDotNet.S100.Hdf5.S100DatasetNotSupportedException"/>)
/// and (per design §5.1 and §5.3) surfaced as <c>S104-PROJ-SCHEMA</c>
/// / <c>S104-PROJ-UNSUPPORTED</c> findings by the dataset processor's
/// <c>Validate()</c> wrapper.
/// </para>
/// <para>
/// V-2 introduces the time-axis rule pattern (R-2.1 monotonicity,
/// R-2.2 cadence). V-3 (S-111) reuses these patterns against
/// <c>SurfaceCurrentCoverage</c>.
/// </para>
/// <para>
/// Tier-3 cross-dataset rules are out of scope; per-finding payload
/// conventions follow design §4.3:
/// <list type="bullet">
/// <item><description>per-coverage finding — <c>RelatedFeatureId = "{groupPath}"</c></description></item>
/// <item><description>per-time-step finding — <c>RelatedFeatureId = "{groupPath}#timePoint"</c></description></item>
/// </list>
/// </para>
/// </remarks>
public static class S104DatasetRules
{
    /// <summary>
    /// S-104 NODATA sentinel for the water-level <c>Height</c> channel
    /// (S-100 Part 10c §11 fill convention; this codebase uses
    /// <c>-9999.0f</c> as documented on <c>S104CoverageSource.FillValue</c>).
    /// </summary>
    internal const float NoDataValue = -9999.0f;

    /// <summary>
    /// Fallback <c>RelatedFeatureId</c> stem when a coverage lacks a
    /// populated <see cref="WaterLevelCoverage.GroupPath"/> (e.g.
    /// synthetic test fixtures). Matches the conventional S-104
    /// container group name.
    /// </summary>
    private const string FallbackCoveragePath = "/WaterLevel";

    /// <summary>
    /// <c>S104-R-1.1</c> — Every <see cref="WaterLevelCoverage"/>'s
    /// <see cref="WaterLevelCoverage.Values"/> array length equals
    /// <see cref="WaterLevelCoverage.NumPointsLatitudinal"/> ×
    /// <see cref="WaterLevelCoverage.NumPointsLongitudinal"/>.
    /// </summary>
    /// <remarks>
    /// A grid that declares <c>dataOffsetCode</c> 5 with
    /// (<c>numPointsLatitudinal</c> − 1) × (<c>numPointsLongitudinal</c> − 1)
    /// values at the cell centres (S-104 Ed 2.0.0 §10.2.2.7 Note) passes: the
    /// reader reads it as a grid of that many points
    /// (<see cref="WaterLevelCoverage.PointsAtCellCentres"/>).
    /// Spec reference: S-100 Part 10c §10.2.1.2 (gridded coverage
    /// shape contract) and S-104 Edition 2.0.0 §10.2 / §12
    /// (<c>WaterLevel</c> feature). Implements the
    /// <c>s104-water-level</c> skill review-checklist item
    /// "values array shape matches numPointsLat × numPointsLon".
    /// </remarks>
    public static IValidationRule<S104Dataset> CoverageValuesLengthMatchesShape { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-1.1")
            .WithDescription("Each WaterLevelCoverage's Values length must equal NumPointsLatitudinal × NumPointsLongitudinal.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                for (var i = 0; i < dataset.Coverages.Count; i++)
                {
                    var c = dataset.Coverages[i];
                    long expected = (long)c.NumPointsLatitudinal * c.NumPointsLongitudinal;
                    if (c.Values.LongLength == expected)
                        continue;

                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S104-R-1.1",
                        Severity = ValidationSeverity.Error,
                        Message =
                            $"WaterLevelCoverage at '{CoveragePath(c)}' (timePoint {FmtTime(c.TimePoint)}) has Values length {c.Values.LongLength} but " +
                            $"expected NumPointsLatitudinal ({c.NumPointsLatitudinal}) × NumPointsLongitudinal ({c.NumPointsLongitudinal}) = {expected}." +
                            (dataset.DataOffsetCode == Hdf5DataOffset.CellCentre
                                ? " With dataOffsetCode 5, (NumPointsLatitudinal − 1) × (NumPointsLongitudinal − 1) values at the cell centres are also accepted."
                                : string.Empty),
                        RelatedFeatureId = CoveragePath(c),
                    });
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S104-R-1.2</c> — <see cref="S104Dataset.DataCodingFormat"/>
    /// is 2 (regularly-gridded arrays), the only data coding format
    /// S-104 Edition 2.0.0 allows for gridded water level.
    /// <see cref="S104DatasetReader"/> reads only format 2 into an
    /// <see cref="S104Dataset"/> and raises
    /// <see cref="EncDotNet.S100.Hdf5.S100DatasetNotSupportedException"/>
    /// for other gridded formats, so this rule mainly catches datasets
    /// built in code. Fixed-station series (formats 1 and 8) are read
    /// into <see cref="S104StationSeriesDataset"/> and aren't checked
    /// by this rule.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-104 Edition 2.0.0 §10.2.1 Table 10-1 ("Since
    /// S-104 contains only one format (regularly-gridded data), only one
    /// of the dataCodingFormat values allowed by S-100 is used"), Table
    /// 12-2 row 1 (<c>dataCodingFormat</c>: "This Product Specification
    /// allows the use of only value 2 from S-100") and Table 12-9 (only
    /// <c>regularGrid</c>); S-100 Part 10c §10.2.1 (data coding format
    /// enumeration). Annex D-2.1, which is informative, also mentions
    /// formats 3 and 7; the normative tables take precedence. Implements
    /// the <c>s104-water-level</c> skill review-checklist item "gridded
    /// water level is DCF 2 only".
    /// </remarks>
    public static IValidationRule<S104Dataset> DataCodingFormatIsSupported { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-1.2")
            .WithDescription("DataCodingFormat must be 2 (regularly-gridded arrays), the only format S-104 Edition 2.0.0 allows.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                int dcf = dataset.DataCodingFormat;
                if (dcf == 2)
                    return Array.Empty<ValidationFinding>();

                return new[]
                {
                    new ValidationFinding
                    {
                        RuleId = "S104-R-1.2",
                        Severity = ValidationSeverity.Error,
                        Message =
                            $"DataCodingFormat {dcf} is not allowed; S-104 Edition 2.0.0 allows only 2 " +
                            "(regularly-gridded arrays) (Table 10-1, Table 12-2).",
                    },
                };
            })
            .Build();

    /// <summary>
    /// <c>S104-R-2.1</c> — <see cref="S104Dataset.Coverages"/> ordered
    /// by <see cref="WaterLevelCoverage.TimePoint"/> are strictly
    /// increasing. Emits a single finding at the first violation;
    /// later violations are usually cascade noise and are suppressed
    /// per <c>docs/design/enc-validation-checks.md</c>.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-104 Edition 2.0.0 §10.2.5 (<c>timePoint</c>
    /// attribute on each <c>Group_NNN</c>); S-100 Part 10c §10.2.6
    /// (time-series group sequence). Implements the
    /// <c>s104-water-level</c> skill review-checklist item
    /// "time-step groups are monotonic in time".
    /// </remarks>
    public static IValidationRule<S104Dataset> TimePointsStrictlyIncreasing { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-2.1")
            .WithDescription("Coverage TimePoint sequence must be strictly increasing.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                if (dataset.Coverages.Count < 2)
                    return Array.Empty<ValidationFinding>();

                for (var i = 1; i < dataset.Coverages.Count; i++)
                {
                    var prev = dataset.Coverages[i - 1];
                    var curr = dataset.Coverages[i];
                    if (curr.TimePoint > prev.TimePoint)
                        continue;

                    return new[]
                    {
                        new ValidationFinding
                        {
                            RuleId = "S104-R-2.1",
                            Severity = ValidationSeverity.Warning,
                            Message =
                                $"Coverage TimePoint sequence is not strictly increasing at index {i}: " +
                                $"previous = {FmtTime(prev.TimePoint)}, current = {FmtTime(curr.TimePoint)}. " +
                                "Only the first violation is reported (later out-of-order steps are usually cascade noise).",
                            RelatedFeatureId = $"{CoveragePath(curr)}#timePoint",
                        },
                    };
                }

                return Array.Empty<ValidationFinding>();
            })
            .Build();

    /// <summary>
    /// <c>S104-R-2.2</c> — Successive <see cref="WaterLevelCoverage.TimePoint"/>
    /// deltas vary by no more than ±10% of the median delta. Skipped
    /// when <c>Coverages.Count &lt; 3</c> (a single delta has no
    /// comparison). One finding per offending gap.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-104 Edition 2.0.0 §10.2.5 / §12.3
    /// (<c>timeRecordInterval</c>) — operational consumers assume
    /// near-uniform cadence. Implements the <c>s104-water-level</c>
    /// skill review-checklist item "time-step cadence is uniform
    /// within tolerance". The rule deliberately uses the median
    /// (not the mean) delta as the reference so a single missing
    /// step does not skew the tolerance for the rest of the series.
    /// </remarks>
    public static IValidationRule<S104Dataset> TimeStepCadenceWithinTolerance { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-2.2")
            .WithDescription("Successive TimePoint deltas must vary by no more than ±10% of the median delta.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                if (dataset.Coverages.Count < 3)
                    return Array.Empty<ValidationFinding>();

                var deltas = new TimeSpan[dataset.Coverages.Count - 1];
                for (var i = 1; i < dataset.Coverages.Count; i++)
                {
                    var delta = dataset.Coverages[i].TimePoint - dataset.Coverages[i - 1].TimePoint;
                    if (delta <= TimeSpan.Zero)
                    {
                        // Monotonicity is R-2.1's job; skip cadence on non-positive deltas
                        // to avoid double-reporting the same anomaly.
                        return Array.Empty<ValidationFinding>();
                    }
                    deltas[i - 1] = delta;
                }

                var sorted = (TimeSpan[])deltas.Clone();
                Array.Sort(sorted);
                var median = sorted[sorted.Length / 2];
                if (median <= TimeSpan.Zero)
                    return Array.Empty<ValidationFinding>();

                double medianTicks = median.Ticks;
                double tolerance = 0.10;

                var findings = new List<ValidationFinding>();
                for (var i = 0; i < deltas.Length; i++)
                {
                    double ratio = deltas[i].Ticks / medianTicks;
                    if (ratio >= 1.0 - tolerance && ratio <= 1.0 + tolerance)
                        continue;

                    var offending = dataset.Coverages[i + 1];
                    var prev = dataset.Coverages[i];
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S104-R-2.2",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"TimePoint cadence at index {i + 1} is {FmtDelta(deltas[i])} " +
                            $"({Fmt(ratio * 100.0)}% of median {FmtDelta(median)}); " +
                            $"outside the ±10% tolerance (previous = {FmtTime(prev.TimePoint)}, current = {FmtTime(offending.TimePoint)}).",
                        RelatedFeatureId = $"{CoveragePath(offending)}#timePoint",
                    });
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S104-R-3.1</c> — <see cref="S104Dataset.MethodWaterLevelProduct"/>
    /// is set (non-null, non-empty) when the dataset contains more than
    /// one coverage (i.e. is itself a time series, where the method
    /// provenance is operationally important).
    /// </summary>
    /// <remarks>
    /// Spec reference: S-104 Edition 2.0.0 §12 / §10.2.3
    /// (<c>methodWaterLevelProduct</c> attribute on the
    /// <c>WaterLevel</c> container; recommended for forecast and
    /// hindcast products). Implements the <c>s104-water-level</c>
    /// skill review-checklist item "provenance attributes populated
    /// on multi-step datasets".
    /// </remarks>
    public static IValidationRule<S104Dataset> MethodSetForTimeSeries { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-3.1")
            .WithDescription("MethodWaterLevelProduct should be set on multi-step datasets.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                if (dataset.Coverages.Count <= 1)
                    return Array.Empty<ValidationFinding>();
                if (!string.IsNullOrWhiteSpace(dataset.MethodWaterLevelProduct))
                    return Array.Empty<ValidationFinding>();

                return new[]
                {
                    new ValidationFinding
                    {
                        RuleId = "S104-R-3.1",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"MethodWaterLevelProduct is not set on a multi-step dataset " +
                            $"({dataset.Coverages.Count} coverages); operational consumers expect this " +
                            "provenance attribute on forecast or hindcast time series.",
                    },
                };
            })
            .Build();

    /// <summary>
    /// <c>S104-R-4.1</c> — Non-NODATA water-level <c>Height</c> values
    /// across each coverage lie within the plausible range [-15, 15]
    /// metres. NODATA cells (finite values equal to
    /// <see cref="NoDataValue"/>, plus <see cref="float.NaN"/> and
    /// ±<see cref="float.PositiveInfinity"/>) are excluded from the
    /// range check.
    /// </summary>
    /// <remarks>
    /// Plausibility heuristic: tides, surges, and routine
    /// meteorological forcing rarely exceed ±15 m even in extreme
    /// estuaries; catches common producer mistakes such as a centimetre
    /// scaling factor left applied or a missing datum subtraction.
    /// One finding per offending coverage with the count of out-of-range
    /// cells in the message; emitting one finding per cell on a
    /// broken tile would drown the report in cascade noise (design §6.2).
    /// Spec reference: S-104 Edition 2.0.0 §12 (<c>waterLevelHeight</c>
    /// units). Implements the <c>s104-water-level</c> skill
    /// review-checklist item "water-level values within physically
    /// plausible range".
    /// </remarks>
    public static IValidationRule<S104Dataset> WaterLevelValuesInPlausibleRange { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-4.1")
            .WithDescription("Non-NODATA water-level values must lie in [-15, 15] metres.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                const float min = -15f;
                const float max = 15f;
                var findings = new List<ValidationFinding>();
                for (var i = 0; i < dataset.Coverages.Count; i++)
                {
                    var c = dataset.Coverages[i];
                    long offending = 0;
                    float worst = 0f;
                    for (var idx = 0; idx < c.Values.Length; idx++)
                    {
                        float h = c.Values[idx].Height;
                        if (h == NoDataValue)
                            continue;
                        if (float.IsNaN(h) || float.IsInfinity(h))
                            continue;
                        if (h >= min && h <= max)
                            continue;

                        offending++;
                        if (Math.Abs(h) > Math.Abs(worst))
                            worst = h;
                    }
                    if (offending == 0)
                        continue;

                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S104-R-4.1",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"WaterLevelCoverage at '{CoveragePath(c)}' (timePoint {FmtTime(c.TimePoint)}) has {offending} non-NODATA " +
                            $"value(s) outside the plausible range [-15, 15] m (worst observed: {Fmt(worst)} m).",
                        RelatedFeatureId = CoveragePath(c),
                    });
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S104-R-4.2</c> — Each coverage's grid origin and far corner
    /// (<c>origin + (numPoints - 1) × spacing</c>) are plausible positions
    /// in the dataset's <see cref="S104Dataset.HorizontalCRS"/>: within
    /// [-90, 90] / [-180, 180] degrees for a geographic CRS (so the extent
    /// does not wrap the antimeridian or cross the pole), or within the
    /// projected bounds (and reprojecting to a valid WGS 84 position) for a
    /// projected one.
    /// </summary>
    /// <remarks>
    /// Folds the V-1 S102-R-4.1 (origin range) and S102-R-4.2 (extent
    /// range) into a single rule because the S-104 time-series shape
    /// already inflates the per-coverage rule count. Per-coverage
    /// finding; populates <see cref="ValidationFinding.BoundingBox"/>
    /// with the offending tile extent in WGS 84 (edges ordered; values
    /// may themselves be out of range) — for a projected grid only when it
    /// can be reprojected. S-100 names the grid attributes
    /// <c>gridOriginLatitude</c> / <c>gridOriginLongitude</c> whatever the
    /// CRS, so for a projected grid they are metres; see
    /// <see cref="GridGeoreferencing"/> for the CRS-specific checks (a CRS
    /// it cannot classify is not checked). Spec reference: S-100 Part 10c
    /// §10.2.1.2 (grid georeferencing). Implements the
    /// <c>s104-water-level</c> skill review-checklist items
    /// "georeferencing attributes within range" and "tile extent
    /// stays within range".
    /// </remarks>
    public static IValidationRule<S104Dataset> CoverageGeoreferencingInRange { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-4.2")
            .WithDescription("Coverage origin and extent must be valid positions in the dataset's horizontal CRS (no antimeridian wrap or pole crossing).")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, context) =>
            {
                var georef = GridGeoreferencing.For(dataset.HorizontalCRS, context);
                var findings = new List<ValidationFinding>();
                for (var i = 0; i < dataset.Coverages.Count; i++)
                {
                    var c = dataset.Coverages[i];

                    var problems = new List<string>(
                        georef.CheckPosition(c.OriginLongitude, c.OriginLatitude, "OriginLongitude", "OriginLatitude"));

                    double latEnd = c.OriginLatitude;
                    double lonEnd = c.OriginLongitude;
                    if (c.NumPointsLatitudinal > 0 && c.NumPointsLongitudinal > 0)
                    {
                        latEnd = c.OriginLatitude + (c.NumPointsLatitudinal - 1) * c.SpacingLatitudinal;
                        lonEnd = c.OriginLongitude + (c.NumPointsLongitudinal - 1) * c.SpacingLongitudinal;
                        problems.AddRange(georef.CheckPosition(
                            lonEnd, latEnd, "longitude end", "latitude end",
                            longitudeNote: "(antimeridian-spanning tiles are out of scope for V-2)"));
                    }

                    if (problems.Count == 0)
                        continue;

                    georef.TryGetGeographicBounds(c.OriginLongitude, c.OriginLatitude, lonEnd, latEnd, out var bounds);
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S104-R-4.2",
                        Severity = ValidationSeverity.Error,
                        Message =
                            $"WaterLevelCoverage at '{CoveragePath(c)}' (timePoint {FmtTime(c.TimePoint)}) has out-of-range " +
                            "georeferencing: " + string.Join("; ", problems) + ".",
                        RelatedFeatureId = CoveragePath(c),
                        BoundingBox = bounds,
                    });
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S104-R-1.3</c> — <see cref="S104Dataset.DataOffsetCode"/>, when
    /// declared, is <c>1</c> (lower-left corner, the default) or <c>5</c>
    /// (barycentre of the cell).
    /// </summary>
    /// <remarks>
    /// Spec reference: S-104 Edition 2.0.0 Table 12-2 row 14 ("The allowed
    /// values in S-104 are: 1 … 5 … Other cell corners are not allowed"),
    /// S-100 Part 10c Table 10c-10 (codes 1 to 4 are the cell corners, 5 the
    /// barycentre). A Warning, not an Error: the reader reads codes 2 to 4
    /// like 1, with the values at the grid points (§7.9.1), so the data
    /// still draw where the producer most likely meant them.
    /// </remarks>
    public static IValidationRule<S104Dataset> DataOffsetCodeIsAllowed { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-1.3")
            .WithDescription("DataOffsetCode, when present, must be 1 (lower left) or 5 (barycentre).")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                if (dataset.DataOffsetCode is not { } code || code is 1 or Hdf5DataOffset.CellCentre)
                    return Array.Empty<ValidationFinding>();

                return new[]
                {
                    new ValidationFinding
                    {
                        RuleId = "S104-R-1.3",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"dataOffsetCode {code} is not allowed in S-104: only 1 (XMin, YMin, \"lower left\") and " +
                            "5 (barycentre of cell) are (Table 12-2 row 14). The values are read at the grid points.",
                    },
                };
            })
            .Build();

    /// <summary>
    /// <c>S104-R-1.4</c> — a grid that declares <c>dataOffsetCode</c> 5 has
    /// its values at the cell centres, one row and one column fewer than its
    /// grid points. Reports, once per feature instance, a grid that declares
    /// 5 but was read at its grid points
    /// (<see cref="WaterLevelCoverage.PointsAtCellCentres"/> is <c>false</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Spec reference: S-104 Edition 2.0.0 §7.9.1 (data at the grid
    /// points is the default, and then <c>dataOffsetCode</c> "should not be
    /// encoded"; code 5 is for sample points at the cell centres) and
    /// §10.2.2.7 Note ("numCOLS and numROWS must be adjusted down by 1 if
    /// data points are at cell centres").
    /// </para>
    /// <para>
    /// Info, not Warning: such a file is read as values at the grid points,
    /// the default convention, and the S-164 test datasets and NOAA's S-104
    /// files are written this way (code 5 on the feature container with a
    /// full <c>numPointsLatitudinal</c> × <c>numPointsLongitudinal</c>
    /// array), so they report this finding. The rule never reads values, so deferred
    /// S-111 reads stay deferred; a <c>values</c> array of any other size is
    /// <c>S104-R-1.1</c>'s finding.
    /// </para>
    /// </remarks>
    public static IValidationRule<S104Dataset> CellCentreOffsetHasReducedGrid { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-R-1.4")
            .WithDescription("A grid declaring dataOffsetCode 5 should have (numPointsLatitudinal − 1) × (numPointsLongitudinal − 1) values at the cell centres.")
            .WithSeverity(ValidationSeverity.Info)
            .Yield((dataset, _) =>
            {
                if (dataset.DataOffsetCode != Hdf5DataOffset.CellCentre)
                    return Array.Empty<ValidationFinding>();

                return dataset.Coverages
                    .Where(c => !c.PointsAtCellCentres)
                    .DistinctBy(CoveragePath)
                    .Select(c => new ValidationFinding
                    {
                        RuleId = "S104-R-1.4",
                        Severity = ValidationSeverity.Info,
                        Message =
                            $"WaterLevelCoverage at '{CoveragePath(c)}' declares dataOffsetCode 5 (values at cell centres) but its " +
                            $"values array isn't (NumPointsLatitudinal − 1) × (NumPointsLongitudinal − 1) = " +
                            $"{Math.Max(0, c.NumPointsLatitudinal - 1)} × {Math.Max(0, c.NumPointsLongitudinal - 1)}; " +
                            "it is read as values at the grid points.",
                        RelatedFeatureId = CoveragePath(c),
                    })
                    .ToList();
            })
            .Build();

    /// <summary>
    /// <c>S104-PROJ-SCHEMA</c> — defensive projection-diagnostic
    /// surrogate (design §5.1, §5.3).
    /// </summary>
    /// <remarks>
    /// The rule body is intentionally a no-op: by the time the rule
    /// pack runs the dataset is already constructed, so any
    /// <see cref="EncDotNet.S100.Hdf5.S100DatasetSchemaException"/>
    /// has already thrown out of the reader. The rule id is reserved
    /// in this rule set so that <c>S104DatasetProcessor.Validate()</c>
    /// can emit a single-finding report carrying the exception's
    /// <c>GroupPath</c>, <c>AttributeOrDataset</c>, and
    /// <c>SpecReference</c> under this same rule id when the
    /// defensive try/catch around the rule-pack call fires.
    /// </remarks>
    public static IValidationRule<S104Dataset> ProjectionSchemaSurrogate { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-PROJ-SCHEMA")
            .WithDescription("Defensive surrogate: an S100DatasetSchemaException was caught during validation.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((_, _) => Array.Empty<ValidationFinding>())
            .Build();

    /// <summary>
    /// <c>S104-PROJ-UNSUPPORTED</c> — projection-diagnostic surrogate
    /// for an <see cref="EncDotNet.S100.Hdf5.S100DatasetNotSupportedException"/>
    /// (design §5.3). In practice this fires when the underlying
    /// HDF5 dataset uses a data coding format the reader has not
    /// implemented (e.g. dcf 8 station-series, which lacks an
    /// <see cref="S104Dataset"/> view), or when a future reader
    /// change widens the rejected set.
    /// </summary>
    /// <remarks>
    /// The rule body is a no-op (analogous to <see cref="ProjectionSchemaSurrogate"/>);
    /// <c>S104DatasetProcessor.Validate()</c> emits findings under
    /// this rule id directly when it detects the dcf8 variant or
    /// when its defensive try/catch traps the exception.
    /// </remarks>
    public static IValidationRule<S104Dataset> ProjectionUnsupportedSurrogate { get; } =
        ValidationRuleBuilder.RuleFor<S104Dataset>("S104-PROJ-UNSUPPORTED")
            .WithDescription("Defensive surrogate: an S100DatasetNotSupportedException was caught during validation.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((_, _) => Array.Empty<ValidationFinding>())
            .Build();

    /// <summary>The canonical default rule set for S-104 water-level datasets.</summary>
    public static ValidationRuleSet<S104Dataset> Default { get; } = new(
        CoverageValuesLengthMatchesShape,
        DataCodingFormatIsSupported,
        DataOffsetCodeIsAllowed,
        CellCentreOffsetHasReducedGrid,
        TimePointsStrictlyIncreasing,
        TimeStepCadenceWithinTolerance,
        MethodSetForTimeSeries,
        WaterLevelValuesInPlausibleRange,
        CoverageGeoreferencingInRange,
        ProjectionSchemaSurrogate,
        ProjectionUnsupportedSurrogate);

    /// <summary>
    /// Convenience wrapper around <see cref="ValidationRuleSet{T}.Run(T, ValidationContext?)"/>
    /// using the <see cref="Default"/> rule set.
    /// </summary>
    public static ValidationReport Validate(S104Dataset dataset, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return Default.Run(dataset, context);
    }

    private static string CoveragePath(WaterLevelCoverage coverage)
        => coverage.GroupPath ?? FallbackCoveragePath;

    private static string Fmt(double value)
        => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string FmtTime(DateTime value)
        => value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static string FmtDelta(TimeSpan value)
        => value.ToString("c", CultureInfo.InvariantCulture);
}
