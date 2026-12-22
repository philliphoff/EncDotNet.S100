using System.Globalization;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S111.Validation;

/// <summary>
/// The default <see cref="ValidationRuleSet{TModel}"/> of normative rules
/// for an S-111 <see cref="S111Dataset"/>. Rule identifiers follow the
/// convention <c>S111-R-{clause}</c> for normative rules and
/// <c>S111-PROJ-{kind}</c> for projection-diagnostic surrogates,
/// traceable back to S-111 (Edition 2.0.0) and S-100 Part 10c.
/// </summary>
/// <remarks>
/// <para>
/// This is the V-3 rule pack as defined in
/// <c>docs/design/enc-validation-checks.md</c>. Rules read off the
/// strongly-typed <see cref="S111Dataset"/> produced by
/// <see cref="S111DatasetReader"/>; structural-schema failures the
/// reader cannot tolerate are thrown as
/// <see cref="EncDotNet.S100.Hdf5.S100DatasetSchemaException"/> at
/// read time (and unsupported data-coding-format selections — e.g.
/// dcf 3 ungeorectified grid or dcf 8 time series at fixed stations,
/// which are projected onto <see cref="S111StationSeriesDataset"/>
/// instead of <see cref="S111Dataset"/> — as
/// <see cref="EncDotNet.S100.Hdf5.S100DatasetNotSupportedException"/>)
/// and (per design §5.1 and §5.3) surfaced as <c>S111-PROJ-SCHEMA</c>
/// / <c>S111-PROJ-UNSUPPORTED</c> findings by the dataset processor's
/// <c>Validate()</c> wrapper.
/// </para>
/// <para>
/// These are the rules only S-111 has. The generic S-158:100 checks of the
/// HDF5 encoding run on the file, through <see cref="ValidateFile"/>, and
/// replaced the rules that did the same; the README of this project maps the
/// old ids to the new.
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
public static class S111SurfaceCurrentRules
{
    /// <summary>
    /// S-111 NODATA sentinel for the surface-current value channels
    /// (S-100 Part 10c §11 fill convention; this codebase uses
    /// <c>-9999.0f</c> as documented on
    /// <see cref="S111CoverageSource.FillValue"/>). Applies to both
    /// <see cref="SurfaceCurrentValue.Speed"/> and
    /// <see cref="SurfaceCurrentValue.Direction"/>.
    /// </summary>
    internal const float NoDataValue = -9999.0f;

    /// <summary>
    /// Conversion factor from knots to metres per second
    /// (1 international nautical mile per hour = 1852 / 3600 m/s).
    /// S-111 stores <see cref="SurfaceCurrentValue.Speed"/> in knots
    /// (S-111 Edition 2.0.0 §12; <c>surfaceCurrentSpeed</c> compound
    /// member), but the plausibility bound in design §6.3 is expressed
    /// in m/s, so the rule converts on the fly.
    /// </summary>
    internal const float KnotsToMetresPerSecond = 0.5144444f;

    /// <summary>
    /// Fallback <c>RelatedFeatureId</c> stem when a coverage lacks a
    /// populated <see cref="SurfaceCurrentCoverage.GroupPath"/> (e.g.
    /// synthetic test fixtures). Matches the conventional S-111
    /// container group name.
    /// </summary>
    private const string FallbackCoveragePath = "/SurfaceCurrent";

    /// <summary>
    /// <c>S111-R-2.1</c>: the intervals between the time steps
    /// (<see cref="SurfaceCurrentCoverage.TimePoint"/>) are within ±10% of the
    /// median interval.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-111 Edition 2.0.0 Table 12-3
    /// (<c>timeRecordInterval</c> is for a uniform interval). It is a
    /// plausibility check: a gap usually means a missing time step. It needs
    /// at least three steps, and is skipped when they aren't in order, which
    /// <c>S158-100-100_0245</c> reports. The reference is the median and not
    /// the mean, so that one gap doesn't move it.
    /// </remarks>
    public static IValidationRule<S111Dataset> TimeStepCadenceWithinTolerance { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-R-2.1")
            .WithDescription("Coverage TimePoint cadence must be within ±10% of the median delta.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                // A comparison needs at least two deltas.
                if (dataset.Coverages.Count < 3)
                    return Array.Empty<ValidationFinding>();

                var deltas = new TimeSpan[dataset.Coverages.Count - 1];
                for (var i = 1; i < dataset.Coverages.Count; i++)
                {
                    var delta = dataset.Coverages[i].TimePoint - dataset.Coverages[i - 1].TimePoint;
                    if (delta <= TimeSpan.Zero)
                    {
                        // Out of order: S158-100-100_0245 reports it.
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
                const double tolerance = 0.10;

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
                        RuleId = "S111-R-2.1",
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
    /// <c>S111-R-3.1</c> — <see cref="S111Dataset.SurfaceCurrentDepth"/>,
    /// <em>when present</em>, has a plausible magnitude: within 1500
    /// metres of its reference level, either side. Skipped entirely when
    /// the attribute is absent / null (it is optional on the dataset root).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Spec reference: S-111 Edition 1.x / 2.0.0 root attribute
    /// <c>surfaceCurrentDepth</c>, interpreted per <c>depthTypeIndex</c>.
    /// For a height or depth relative to a datum (sea surface, sea bottom,
    /// or a tidal datum) the vertical axis is directed <em>upward</em>, so
    /// a current level below the reference surface is <em>negative</em>
    /// (NOAA's OFS products write <c>-4.5</c> m below the sea surface);
    /// for a layer average the value is the positive layer thickness.
    /// The sign therefore depends on the reference and is not checked —
    /// only the magnitude is.
    /// </para>
    /// <para>
    /// The 1500 m bound is a plausibility heuristic (currents reported as
    /// "surface" are typically tens of metres deep at most; magnitudes
    /// beyond 1500 m almost certainly indicate a unit error). Implements
    /// the "root-attribute completeness" conditional pattern in design §7.5.
    /// </para>
    /// </remarks>
    public static IValidationRule<S111Dataset> SurfaceCurrentDepthInRange { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-R-3.1")
            .WithDescription("SurfaceCurrentDepth, when present, must lie within 1500 metres of its reference level (either sign).")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                if (dataset.SurfaceCurrentDepth is not float depth)
                    return Array.Empty<ValidationFinding>();
                if (float.IsNaN(depth) || float.IsInfinity(depth))
                {
                    return new[]
                    {
                        new ValidationFinding
                        {
                            RuleId = "S111-R-3.1",
                            Severity = ValidationSeverity.Warning,
                            Message = $"SurfaceCurrentDepth is non-finite ({depth}); expected a value in [-1500, 1500] metres.",
                            RelatedFeatureId = FallbackCoveragePath,
                        },
                    };
                }
                // Signed per depthTypeIndex (upward axis: below the datum is
                // negative), so only the magnitude is plausibility-checked.
                if (Math.Abs(depth) <= 1500f)
                    return Array.Empty<ValidationFinding>();

                return new[]
                {
                    new ValidationFinding
                    {
                        RuleId = "S111-R-3.1",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"SurfaceCurrentDepth {Fmt(depth)} m is outside the plausible range [-1500, 1500] m; " +
                            "verify the producer is reporting metres relative to the reference level.",
                        RelatedFeatureId = FallbackCoveragePath,
                    },
                };
            })
            .Build();

    /// <summary>
    /// Documented members of the <see cref="S111Dataset.TypeOfCurrentData"/>
    /// enumeration (S-111 Edition 2.0.0 §10 / §12; S-100 GI Registry
    /// <c>typeOfCurrentData</c> enumerated domain). Used by
    /// <see cref="TypeOfCurrentDataInEnumeratedSet"/>.
    /// </summary>
    /// <remarks>
    /// The members are:
    /// <list type="number">
    /// <item><description>1 — History</description></item>
    /// <item><description>2 — Real-time</description></item>
    /// <item><description>3 — Astronomical prediction</description></item>
    /// <item><description>4 — Analysis or hybrid method</description></item>
    /// <item><description>5 — Hydrodynamic model hindcast</description></item>
    /// <item><description>6 — Hydrodynamic model forecast</description></item>
    /// </list>
    /// </remarks>
    internal static readonly int[] ValidTypeOfCurrentData = { 1, 2, 3, 4, 5, 6 };

    /// <summary>
    /// <c>S111-R-3.2</c> — <see cref="S111Dataset.TypeOfCurrentData"/>,
    /// <em>when present</em>, is a member of the S-111 enumerated set
    /// (see <see cref="ValidTypeOfCurrentData"/>). Skipped entirely
    /// when the attribute is absent / null.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-111 Edition 2.0.0 §10 / §12 (root attribute
    /// <c>typeOfCurrentData</c> on the <c>/SurfaceCurrent</c>
    /// container); enumeration values published in the S-100 GI
    /// Registry. Implements the <c>s111-surface-currents</c> skill
    /// review-checklist item "root attributes include
    /// <c>typeOfCurrentData</c>".
    /// </remarks>
    public static IValidationRule<S111Dataset> TypeOfCurrentDataInEnumeratedSet { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-R-3.2")
            .WithDescription("TypeOfCurrentData, when present, must be a member of the S-111 enumerated set {1..6}.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                if (dataset.TypeOfCurrentData is not int t)
                    return Array.Empty<ValidationFinding>();
                if (Array.IndexOf(ValidTypeOfCurrentData, t) >= 0)
                    return Array.Empty<ValidationFinding>();

                return new[]
                {
                    new ValidationFinding
                    {
                        RuleId = "S111-R-3.2",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"TypeOfCurrentData {t} is not in the S-111 enumerated set " +
                            "{1=History, 2=Real-time, 3=Astronomical prediction, 4=Analysis or hybrid, " +
                            "5=Hydrodynamic model hindcast, 6=Hydrodynamic model forecast}.",
                        RelatedFeatureId = FallbackCoveragePath,
                    },
                };
            })
            .Build();

    /// <summary>
    /// <c>S111-R-4.1</c> — Non-NODATA surface current speeds across each
    /// coverage are plausible: at most 15 metres per second. Negative speeds
    /// are <c>S158-100-100_0189</c>'s.
    /// NODATA cells (finite values equal to <see cref="NoDataValue"/>,
    /// plus <see cref="float.NaN"/> and ±<see cref="float.PositiveInfinity"/>)
    /// are excluded from the range check.
    /// </summary>
    /// <remarks>
    /// <para>
    /// S-111 stores <see cref="SurfaceCurrentValue.Speed"/> in
    /// <strong>knots</strong> (S-111 Edition 2.0.0 §12; compound member
    /// <c>surfaceCurrentSpeed</c>). The plausibility bound in design
    /// §6.3 is expressed in m/s; this rule converts each value via
    /// <see cref="KnotsToMetresPerSecond"/> before comparing. 15 m/s
    /// (~29.2 knots) comfortably accommodates strong tidal currents
    /// and the fastest western-boundary currents while catching the
    /// common producer mistake of reporting cm/s where m/s was assumed
    /// (a 100x scale error) or vice versa.
    /// </para>
    /// <para>
    /// One finding per offending coverage with the count of out-of-range
    /// cells in the message; emitting one finding per cell on a broken
    /// tile would drown the report in cascade noise (design §6.3 / §7.2).
    /// </para>
    /// <para>
    /// Implements the <c>s111-surface-currents</c> skill known pitfall
    /// "Speed units vary by producer".
    /// </para>
    /// </remarks>
    public static IValidationRule<S111Dataset> SurfaceCurrentSpeedsInPlausibleRange { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-R-4.1")
            .WithDescription("Non-NODATA surface current speeds must be at most 15 m/s after knots→m/s conversion.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                const float maxMps = 15f;
                var findings = new List<ValidationFinding>();
                for (var i = 0; i < dataset.Coverages.Count; i++)
                {
                    var c = dataset.Coverages[i];
                    long offending = 0;
                    float worstMps = 0f;
                    float worstKnots = 0f;
                    for (var idx = 0; idx < c.Values.Length; idx++)
                    {
                        float knots = c.Values[idx].Speed;
                        if (knots == NoDataValue)
                            continue;
                        if (float.IsNaN(knots) || float.IsInfinity(knots))
                            continue;

                        float mps = knots * KnotsToMetresPerSecond;
                        if (mps <= maxMps)
                            continue;

                        offending++;
                        if (mps > worstMps)
                        {
                            worstMps = mps;
                            worstKnots = knots;
                        }
                    }
                    if (offending == 0)
                        continue;

                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S111-R-4.1",
                        Severity = ValidationSeverity.Warning,
                        Message =
                            $"SurfaceCurrentCoverage at '{CoveragePath(c)}' (timePoint {FmtTime(c.TimePoint)}) has {offending} non-NODATA " +
                            $"speed(s) above the plausible 15 m/s (worst observed: {Fmt(worstKnots)} knots = {Fmt(worstMps)} m/s).",
                        RelatedFeatureId = CoveragePath(c),
                    });
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S111-R-1.4</c> — a grid that declares <c>dataOffsetCode</c> 5 has
    /// its values at the cell centres, one row and one column fewer than its
    /// grid points. Reports, once per feature instance, a grid that declares
    /// 5 but was read at its grid points
    /// (<see cref="SurfaceCurrentCoverage.PointsAtCellCentres"/> is <c>false</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Spec reference: S-111 Edition 2.0.0 §7.9 (data at the grid
    /// points is the default, and then <c>dataOffsetCode</c> "should not be
    /// encoded"; code 5 is for sample points at the cell centres), which
    /// defers the array size to §10.2.2.7; S-104 Ed 2.0.0 §10.2.2.7 Note
    /// states it: "numCOLS and numROWS must be adjusted down by 1 if data
    /// points are at cell centres".
    /// </para>
    /// <para>
    /// Info, not Warning: such a file is read as values at the grid points,
    /// the default convention, and the S-164 test datasets and NOAA's S-104
    /// files are written this way (code 5 on the feature container with a
    /// full <c>numPointsLatitudinal</c> × <c>numPointsLongitudinal</c>
    /// array), so they report this finding. The rule never reads values, so deferred
    /// S-111 reads stay deferred; a <c>values</c> array of any other size is
    /// <c>S111-R-1.1</c>'s finding.
    /// </para>
    /// </remarks>
    public static IValidationRule<S111Dataset> CellCentreOffsetHasReducedGrid { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-R-1.4")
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
                        RuleId = "S111-R-1.4",
                        Severity = ValidationSeverity.Info,
                        Message =
                            $"SurfaceCurrentCoverage at '{CoveragePath(c)}' declares dataOffsetCode 5 (values at cell centres) but its " +
                            $"values array isn't (NumPointsLatitudinal − 1) × (NumPointsLongitudinal − 1) = " +
                            $"{Math.Max(0, c.NumPointsLatitudinal - 1)} × {Math.Max(0, c.NumPointsLongitudinal - 1)}; " +
                            "it is read as values at the grid points.",
                        RelatedFeatureId = CoveragePath(c),
                    })
                    .ToList();
            })
            .Build();

    /// <summary>
    /// <c>S111-PROJ-SCHEMA</c> — defensive projection-diagnostic
    /// surrogate (design §5.1, §5.3).
    /// </summary>
    /// <remarks>
    /// The rule body is intentionally a no-op: by the time the rule
    /// pack runs the dataset is already constructed, so any
    /// <see cref="EncDotNet.S100.Hdf5.S100DatasetSchemaException"/>
    /// has already thrown out of the reader. The rule id is reserved
    /// in this rule set so that <c>S111DatasetProcessor.Validate()</c>
    /// can emit a single-finding report carrying the exception's
    /// <c>GroupPath</c>, <c>AttributeOrDataset</c>, and
    /// <c>SpecReference</c> under this same rule id when the
    /// defensive try/catch around the rule-pack call fires.
    /// </remarks>
    public static IValidationRule<S111Dataset> ProjectionSchemaSurrogate { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-PROJ-SCHEMA")
            .WithDescription("Defensive surrogate: an S100DatasetSchemaException was caught during validation.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((_, _) => Array.Empty<ValidationFinding>())
            .Build();

    /// <summary>
    /// <c>S111-PROJ-UNSUPPORTED</c> — projection-diagnostic surrogate
    /// for an <see cref="EncDotNet.S100.Hdf5.S100DatasetNotSupportedException"/>
    /// (design §5.3). In practice this fires when the underlying
    /// HDF5 dataset uses a data coding format the gridded
    /// <see cref="S111Dataset"/> view does not cover — currently dcf 3
    /// (ungeorectified grid) and dcf 8 (time series at fixed stations),
    /// both of which the reader projects onto
    /// <see cref="S111StationSeriesDataset"/> instead — or when a
    /// future reader change rejects an additional format.
    /// </summary>
    /// <remarks>
    /// The rule body is a no-op (analogous to <see cref="ProjectionSchemaSurrogate"/>);
    /// <c>S111DatasetProcessor.Validate()</c> emits findings under
    /// this rule id directly when it observes the station-series
    /// variant or when its defensive try/catch traps the exception.
    /// </remarks>
    public static IValidationRule<S111Dataset> ProjectionUnsupportedSurrogate { get; } =
        ValidationRuleBuilder.RuleFor<S111Dataset>("S111-PROJ-UNSUPPORTED")
            .WithDescription("Defensive surrogate: an S100DatasetNotSupportedException was caught during validation.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((_, _) => Array.Empty<ValidationFinding>())
            .Build();

    /// <summary>The canonical default rule set for S-111 surface-current datasets.</summary>
    public static ValidationRuleSet<S111Dataset> Default { get; } = new(
        CellCentreOffsetHasReducedGrid,
        TimeStepCadenceWithinTolerance,
        SurfaceCurrentDepthInRange,
        TypeOfCurrentDataInEnumeratedSet,
        SurfaceCurrentSpeedsInPlausibleRange,
        ProjectionSchemaSurrogate,
        ProjectionUnsupportedSurrogate);

    /// <summary>
    /// Convenience wrapper around <see cref="ValidationRuleSet{T}.Run(T, ValidationContext?)"/>
    /// using the <see cref="Default"/> rule set.
    /// </summary>
    public static ValidationReport Validate(S111Dataset dataset, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return Default.Run(dataset, context);
    }

    /// <summary>
    /// Runs the generic S-158:100 Part 10c checks
    /// (<see cref="S158Part100Hdf5Rules"/>) on an open S-111 file, with the
    /// product's tables (<see cref="S111Hdf5Profile"/>). They cover every data coding
    /// format, station series included.
    /// </summary>
    /// <param name="file">The file. It must stay open until this returns.</param>
    /// <param name="context">
    /// The validation context. Its <see cref="ValidationContext.CrsTransformFactory"/>
    /// is needed to compare projected and geographic bounding boxes.
    /// </param>
    /// <returns>The report.</returns>
    public static ValidationReport ValidateFile(IHdf5File file, ValidationContext? context = null) =>
        S158Part100Hdf5Rules.Run(file, S111Hdf5Profile.Default, context);

    private static string CoveragePath(SurfaceCurrentCoverage coverage)
        => coverage.GroupPath ?? FallbackCoveragePath;

    private static string Fmt(double value)
        => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string FmtTime(DateTime value)
        => value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static string FmtDelta(TimeSpan value)
        => value.ToString("c", CultureInfo.InvariantCulture);
}
