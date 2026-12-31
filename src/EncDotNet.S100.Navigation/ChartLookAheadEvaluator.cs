using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Evaluates instantaneous under-hull under-keel clearance and forward
/// look-ahead corridor depth and chart hazards for a vessel against S-102/S-101
/// charted depths, S-104/predicted water levels, and S-101 chart features.
/// </summary>
/// <remarks>
/// <para>
/// Under-keel clearance follows the shared <see cref="UkcRule"/> formula
/// (<c>waterDepth − draft − squat</c>) and strict vertical-datum honesty via
/// <see cref="WaterLevelSnapshot"/> and <see cref="VerticalDatumCheck"/>.
/// When a water level is absent or its datum cannot be verified, the evaluator
/// falls back conservatively to static charted depth so shoals are never
/// hidden.
/// </para>
/// <para>
/// Instances are stateless and safe to call concurrently from multiple threads
/// provided the supplied sources are thread-safe.
/// </para>
/// </remarks>
public sealed class ChartLookAheadEvaluator
{
    private static readonly TimeSpan CriticalLookAheadThreshold = TimeSpan.FromMinutes(2);

    private const double BoundaryToleranceMeters = 1.0;

    // S-101 waterLevelEffect codes that indicate a feature dries, is awash, or
    // reaches above chart datum (1 partly submerged at high water, 2 always dry,
    // 4 covers and uncovers, 5 awash).
    private const int PartlySubmergedAtHighWater = 1;
    private const int AlwaysDry = 2;
    private const int CoversAndUncovers = 4;
    private const int Awash = 5;

    private readonly IChartedDepthSource? _depth;
    private readonly IWaterLevelSource? _waterLevel;
    private readonly IRouteChartSource? _charts;
    private readonly LookAheadOptions _corridorOptions;

    /// <summary>Creates an evaluator over individual chart, depth, and water-level sources.</summary>
    /// <param name="depth">Optional charted-depth source (S-102 with S-101 fallback).</param>
    /// <param name="waterLevel">Optional water-level source (S-104 or harmonic tide predictions).</param>
    /// <param name="charts">Optional S-101 chart feature source for look-ahead land, safety contour, and danger checks.</param>
    /// <param name="options">Evaluation options; defaults to <see cref="LiveUkcOptions.Default"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="options"/> contains out-of-range values.</exception>
    public ChartLookAheadEvaluator(
        IChartedDepthSource? depth,
        IWaterLevelSource? waterLevel = null,
        IRouteChartSource? charts = null,
        LiveUkcOptions? options = null)
    {
        Options = options ?? LiveUkcOptions.Default;
        Options.Validate(nameof(options));
        _depth = depth;
        _waterLevel = waterLevel;
        _charts = charts;
        _corridorOptions = new LookAheadOptions
        {
            LookAheadTime = Options.LookAheadTime,
            MinimumDistance = Options.MinimumDistance,
            MaximumDistance = Options.MaximumDistance,
            LateralMargin = Options.LateralMargin,
            SpreadAngle = Options.SpreadAngle,
            MinimumSpeed = Options.MinimumSpeed,
        };
    }

    /// <summary>Creates an evaluator from a <see cref="RouteCheckSources"/> bundle.</summary>
    /// <param name="sources">Bundle of loaded depth, water-level, and chart sources.</param>
    /// <param name="options">Evaluation options; defaults to <see cref="LiveUkcOptions.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contains out-of-range values.</exception>
    public ChartLookAheadEvaluator(RouteCheckSources sources, LiveUkcOptions? options = null)
        : this(
            (sources ?? throw new ArgumentNullException(nameof(sources))).Depth,
            sources.WaterLevel,
            sources.Charts,
            options)
    {
    }

    /// <summary>The evaluation options in effect.</summary>
    public LiveUkcOptions Options { get; }

    /// <summary>
    /// Evaluates under-hull clearance and forward look-ahead hazards for
    /// <paramref name="vessel"/> at <paramref name="at"/>.
    /// </summary>
    /// <remarks>
    /// This method is synchronous and CPU-bound; <paramref name="cancellationToken"/>
    /// enables cooperative cancellation across corridor sampling and feature checks.
    /// </remarks>
    /// <param name="vessel">The vessel snapshot to evaluate.</param>
    /// <param name="at">Evaluation timestamp (used for water-level resolution).</param>
    /// <param name="cancellationToken">Token for cooperative cancellation.</param>
    /// <returns>
    /// The <see cref="LiveUkcAssessment"/>, or <see langword="null"/> when
    /// <see cref="LiveUkcVessel.Draft"/> is <see langword="null"/> or non-positive.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="vessel"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="LiveUkcVessel.Id"/> is null or whitespace.</exception>
    public LiveUkcAssessment? Evaluate(
        LiveUkcVessel vessel,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentException.ThrowIfNullOrWhiteSpace(vessel.Id, nameof(vessel));
        cancellationToken.ThrowIfCancellationRequested();

        if (vessel.Draft is not { } draft || !double.IsFinite(draft.TotalMetres) || draft.TotalMetres <= 0)
        {
            return null;
        }

        var requiredUkc = ResolveRequiredUkc(vessel, draft);
        var squatEstimate = vessel.SquatEstimate
            ?? (vessel.Squat.TotalMetres > 0 ? null : Options.DefaultSquatEstimate);
        var appliedSquat = AppliedSquat.Resolve(vessel.Squat, squatEstimate, vessel.SpeedOverGround);

        var candidates = new List<LiveUkcFinding>();
        var underHull = SamplePoint(vessel.Position, at, draft, appliedSquat, requiredUkc);
        if (Options.CheckUnderHull && underHull.Band is { } underHullBand && underHull.Clearance is { } underHullClearance)
        {
            if (underHullBand == ClearanceBand.Below)
            {
                candidates.Add(BuildUnderHullFinding(
                    LiveUkcFindingKind.UnderHullUkcBreach,
                    LiveUkcSeverity.Critical,
                    vessel.Position,
                    underHull,
                    underHullClearance,
                    requiredUkc));
            }
            else if (underHullBand == ClearanceBand.Tight)
            {
                candidates.Add(BuildUnderHullFinding(
                    LiveUkcFindingKind.UnderHullUkcTight,
                    LiveUkcSeverity.Warning,
                    vessel.Position,
                    underHull,
                    underHullClearance,
                    requiredUkc));
            }
        }

        LookAheadCorridor? corridor = null;
        LiveUkcSample? worstCorridorSample = null;
        double? worstCorridorAlong = null;

        var speedMps = vessel.SpeedOverGround?.TotalMetresPerSecond ?? 0;
        var moving = double.IsFinite(speedMps) && speedMps >= Options.MinimumSpeed.TotalMetresPerSecond;
        var heading = vessel.Heading ?? vessel.CourseOverGround;

        if (moving && heading is { } resolvedHeading)
        {
            var lookAheadVessel = new LookAheadVessel(vessel.Position, resolvedHeading, draft)
            {
                CourseOverGround = vessel.CourseOverGround,
                SpeedOverGround = vessel.SpeedOverGround,
                TurnRateDegreesPerMinute = vessel.TurnRateDegreesPerMinute,
                BowOffset = vessel.BowOffset,
                Beam = vessel.Beam,
                Squat = vessel.Squat,
                SquatEstimate = squatEstimate,
                RequiredUkc = requiredUkc,
            };

            corridor = LookAheadCorridor.Create(lookAheadVessel, _corridorOptions);

            if (Options.CheckLookAheadDepth && _depth is not null)
            {
                EvaluateCorridorDepths(
                    corridor,
                    speedMps,
                    at,
                    draft,
                    appliedSquat,
                    requiredUkc,
                    candidates,
                    ref worstCorridorSample,
                    ref worstCorridorAlong,
                    cancellationToken);
            }

            if (Options.CheckLookAheadHazards && _charts is not null)
            {
                EvaluateCorridorFeatures(
                    vessel,
                    corridor,
                    speedMps,
                    at,
                    draft,
                    appliedSquat,
                    requiredUkc,
                    candidates,
                    cancellationToken);
            }
        }

        var mergedFindings = MergeAndLimitFindings(candidates);
        return new LiveUkcAssessment
        {
            VesselId = vessel.Id,
            EvaluatedAt = at,
            Draft = draft,
            EffectiveRequiredUkc = requiredUkc,
            AppliedSquat = appliedSquat,
            UnderHull = underHull,
            Corridor = corridor,
            MinimumCorridorClearance = worstCorridorSample?.Clearance,
            WorstCorridorSample = worstCorridorSample,
            Findings = mergedFindings,
            WorstSeverity = mergedFindings.Count > 0 ? mergedFindings[0].Severity : null,
        };
    }

    private Depth ResolveRequiredUkc(LiveUkcVessel vessel, Depth draft)
    {
        if (vessel.RequiredUkc is { } explicitUkc
            && double.IsFinite(explicitUkc.TotalMetres)
            && explicitUkc.TotalMetres >= 0)
        {
            return explicitUkc;
        }

        var metres = Math.Max(
            Options.RequiredUkc.TotalMetres,
            draft.TotalMetres * Options.RequiredUkcDraftPercent);
        return Depth.FromMetres(metres);
    }

    private LiveUkcSample SamplePoint(
        GeoPosition position,
        DateTimeOffset at,
        Depth draft,
        AppliedSquat appliedSquat,
        Depth requiredUkc)
    {
        var charted = _depth?.Sample(position);
        if (charted is null)
        {
            return new LiveUkcSample
            {
                Position = position,
                AppliedSquat = appliedSquat,
                RequiredUkc = requiredUkc,
                Basis = LiveUkcBasis.NoChartData,
            };
        }

        var resolved = ResolveWaterDepth(position, at, charted.DepthMeters, charted.VerticalDatum);
        var clearanceMeters = UkcRule.Clearance(resolved.WaterDepthMeters, draft.TotalMetres, appliedSquat.Value.TotalMetres);
        var band = UkcRule.Band(clearanceMeters, requiredUkc.TotalMetres, Options.TightMargin.TotalMetres);

        return new LiveUkcSample
        {
            Position = position,
            ChartedDepth = charted,
            WaterLevel = resolved.WaterLevel,
            WaterDepth = Depth.FromMetres(resolved.WaterDepthMeters),
            AppliedSquat = appliedSquat,
            Clearance = Length.FromMetres(clearanceMeters),
            RequiredUkc = requiredUkc,
            Band = band,
            Basis = resolved.Basis,
            DatumAgreement = resolved.WaterLevel?.Datum,
        };
    }

    private ResolvedDepth ResolveWaterDepth(
        GeoPosition position,
        DateTimeOffset at,
        double chartedDepthMeters,
        int? verticalDatum)
    {
        if (_waterLevel is null)
        {
            return new ResolvedDepth(chartedDepthMeters, LiveUkcBasis.ChartedOnly, null);
        }

        var series = _waterLevel.Locate(position);
        var waterLevel = WaterLevelSnapshot.Resolve(series, at.UtcDateTime, verticalDatum);
        if (waterLevel.Status == WaterLevelStatus.Applied && waterLevel.Sample is { } applied)
        {
            if (waterLevel.Datum == DatumAgreement.Same
                || (waterLevel.Datum == DatumAgreement.Unknown && Options.ApplyUndeclaredWaterLevelDatum))
            {
                return new ResolvedDepth(chartedDepthMeters + applied.HeightMeters, LiveUkcBasis.Adjusted, waterLevel);
            }

            // Undeclared vertical datum without opt-in: keep static charted depth conservatively.
            return new ResolvedDepth(chartedDepthMeters, LiveUkcBasis.DatumUnverified, waterLevel);
        }

        if (waterLevel.Status == WaterLevelStatus.DatumMismatch)
        {
            return new ResolvedDepth(chartedDepthMeters, LiveUkcBasis.DatumUnverified, waterLevel);
        }

        return new ResolvedDepth(chartedDepthMeters, LiveUkcBasis.ChartedOnly, waterLevel);
    }

    private void EvaluateCorridorDepths(
        LookAheadCorridor corridor,
        double speedMps,
        DateTimeOffset at,
        Depth draft,
        AppliedSquat appliedSquat,
        Depth requiredUkc,
        List<LiveUkcFinding> candidates,
        ref LiveUkcSample? worstSample,
        ref double? worstAlong,
        CancellationToken cancellationToken)
    {
        var length = corridor.Length.TotalMetres;
        var hasWidth = corridor.HalfWidthAt(Length.FromMetres(length)).TotalMetres > 0;
        var tracks = hasWidth && Options.MaximumSamplesPerVessel >= 3 ? 3 : 1;
        var maxStations = Math.Max(1, Options.MaximumSamplesPerVessel / tracks);
        var desiredStations = Math.Max(1, (int)Math.Ceiling(length / Options.SampleSpacing.TotalMetres));
        var stationCount = Math.Min(desiredStations, maxStations);

        for (var i = 1; i <= stationCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var along = length * i / stationCount;
            var halfWidth = tracks == 3 ? corridor.HalfWidthAt(Length.FromMetres(along)).TotalMetres : 0;

            EvaluateCorridorSamplePoint(
                corridor, along, 0, speedMps, at, draft, appliedSquat, requiredUkc,
                candidates, ref worstSample, ref worstAlong);

            if (tracks == 3 && halfWidth > 0)
            {
                EvaluateCorridorSamplePoint(
                    corridor, along, -halfWidth, speedMps, at, draft, appliedSquat, requiredUkc,
                    candidates, ref worstSample, ref worstAlong);
                EvaluateCorridorSamplePoint(
                    corridor, along, halfWidth, speedMps, at, draft, appliedSquat, requiredUkc,
                    candidates, ref worstSample, ref worstAlong);
            }
        }
    }

    private void EvaluateCorridorSamplePoint(
        LookAheadCorridor corridor,
        double along,
        double across,
        double speedMps,
        DateTimeOffset at,
        Depth draft,
        AppliedSquat appliedSquat,
        Depth requiredUkc,
        List<LiveUkcFinding> candidates,
        ref LiveUkcSample? worstSample,
        ref double? worstAlong)
    {
        var position = corridor.PositionAt(along, across);
        var sample = SamplePoint(position, at, draft, appliedSquat, requiredUkc);
        if (sample.Clearance is not { } clearance)
        {
            return;
        }

        if (worstSample?.Clearance is not { } currentWorst
            || clearance.TotalMetres < currentWorst.TotalMetres
            || (clearance.TotalMetres == currentWorst.TotalMetres && along < (worstAlong ?? double.MaxValue)))
        {
            worstSample = sample;
            worstAlong = along;
        }

        if (sample.Band is not (ClearanceBand.Below or ClearanceBand.Tight))
        {
            return;
        }

        var timeToReach = TimeSpan.FromSeconds(along / speedMps);
        var bearing = Angle.FromDegrees(Wgs84Geodesy.GeodesicInitialBearingDegrees(corridor.Origin, position)).Normalized();
        var range = Length.FromMetres(Wgs84Geodesy.GeodesicDistanceMetres(corridor.Origin, position));
        var distanceAlong = Length.FromMetres(along);

        if (sample.Band == ClearanceBand.Below)
        {
            var severity = timeToReach <= CriticalLookAheadThreshold
                ? LiveUkcSeverity.Critical
                : LiveUkcSeverity.Warning;
            candidates.Add(new LiveUkcFinding
            {
                Kind = LiveUkcFindingKind.LookAheadUkcBreach,
                Severity = severity,
                Position = position,
                Bearing = bearing,
                Range = range,
                DistanceAlong = distanceAlong,
                TimeToReach = timeToReach,
                WaterDepth = sample.WaterDepth,
                ChartedDepth = sample.ChartedDepth,
                Clearance = clearance,
                RequiredUkc = requiredUkc,
                Basis = sample.Basis,
                FeatureId = sample.ChartedDepth?.Reference,
                FeatureType = sample.ChartedDepth?.Kind.ToString(),
                DatasetId = sample.ChartedDepth?.DatasetId,
                Summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Look-ahead UKC {0:0.0} m (req {1:0.0} m) at {2:0} m ({3})",
                    clearance.TotalMetres,
                    requiredUkc.TotalMetres,
                    along,
                    FormatTime(timeToReach)),
            });
        }
        else
        {
            candidates.Add(new LiveUkcFinding
            {
                Kind = LiveUkcFindingKind.LookAheadUkcTight,
                Severity = LiveUkcSeverity.Caution,
                Position = position,
                Bearing = bearing,
                Range = range,
                DistanceAlong = distanceAlong,
                TimeToReach = timeToReach,
                WaterDepth = sample.WaterDepth,
                ChartedDepth = sample.ChartedDepth,
                Clearance = clearance,
                RequiredUkc = requiredUkc,
                Basis = sample.Basis,
                FeatureId = sample.ChartedDepth?.Reference,
                FeatureType = sample.ChartedDepth?.Kind.ToString(),
                DatasetId = sample.ChartedDepth?.DatasetId,
                Summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Tight look-ahead UKC {0:0.0} m (req {1:0.0} m) at {2:0} m ({3})",
                    clearance.TotalMetres,
                    requiredUkc.TotalMetres,
                    along,
                    FormatTime(timeToReach)),
            });
        }
    }

    private void EvaluateCorridorFeatures(
        LiveUkcVessel vessel,
        LookAheadCorridor corridor,
        double speedMps,
        DateTimeOffset at,
        Depth draft,
        AppliedSquat appliedSquat,
        Depth requiredUkc,
        List<LiveUkcFinding> candidates,
        CancellationToken cancellationToken)
    {
        var charts = _charts!;
        var bounds = GeoGeometry.Bounds(corridor.Outline);
        var cells = charts.CellsNear(bounds);
        var query = new RouteChartQuery(
            SafetyContourMeters: vessel.SafetyContour?.TotalMetres,
            SafetyDepthMeters: vessel.SafetyContour?.TotalMetres);
        var features = charts.FeaturesInCorridor(corridor.Outline, bounds, query);
        if (features.Count == 0)
        {
            return;
        }

        var centerline = BuildCenterline(corridor);
        var keelMeters = draft.TotalMetres + appliedSquat.Value.TotalMetres;
        var keelPlusUkcMeters = keelMeters + requiredUkc.TotalMetres;

        foreach (var feature in features)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (feature.Kind)
            {
                case RouteChartFeatureKind.Land:
                case RouteChartFeatureKind.Coastline:
                case RouteChartFeatureKind.DryingArea:
                    if (TryFindCorridorHit(feature, corridor, bounds, centerline, cells, out var landPos, out var landAlong))
                    {
                        var ttr = TimeSpan.FromSeconds(landAlong / speedMps);
                        var label = feature.Kind switch
                        {
                            RouteChartFeatureKind.Coastline => "Coastline",
                            RouteChartFeatureKind.DryingArea => "Drying ground",
                            _ => "Land",
                        };
                        candidates.Add(BuildFeatureFinding(
                            LiveUkcFindingKind.LookAheadLand,
                            LiveUkcSeverity.Critical,
                            corridor,
                            landPos,
                            landAlong,
                            ttr,
                            waterDepth: feature.DepthMeters is { } ld ? Depth.FromMetres(ld) : null,
                            chartedDepth: null,
                            clearance: null,
                            requiredUkc: null,
                            LiveUkcBasis.ChartedOnly,
                            feature,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} ahead at {1:0} m ({2})",
                                label,
                                landAlong,
                                FormatTime(ttr))));
                    }

                    break;

                case RouteChartFeatureKind.DepthArea:
                case RouteChartFeatureKind.DredgedArea:
                    EvaluateDepthAreaFeature(
                        vessel,
                        feature,
                        corridor,
                        bounds,
                        centerline,
                        cells,
                        speedMps,
                        at,
                        draft,
                        appliedSquat,
                        requiredUkc,
                        candidates);
                    break;

                case RouteChartFeatureKind.Danger:
                    EvaluateDangerFeature(
                        feature,
                        corridor,
                        bounds,
                        centerline,
                        cells,
                        speedMps,
                        keelMeters,
                        keelPlusUkcMeters,
                        requiredUkc,
                        candidates);
                    break;
            }
        }
    }

    private void EvaluateDepthAreaFeature(
        LiveUkcVessel vessel,
        RouteChartFeature feature,
        LookAheadCorridor corridor,
        BoundingBox bounds,
        GeoPosition[] centerline,
        IReadOnlyList<RouteChartCell> cells,
        double speedMps,
        DateTimeOffset at,
        Depth draft,
        AppliedSquat appliedSquat,
        Depth requiredUkc,
        List<LiveUkcFinding> candidates)
    {
        if (feature.DepthMeters is not { } areaDepth || !double.IsFinite(areaDepth))
        {
            return;
        }

        var belowSafetyContour = vessel.SafetyContour is { } safetyContour && areaDepth < safetyContour.TotalMetres;
        var keelPlusUkc = draft.TotalMetres + appliedSquat.Value.TotalMetres + requiredUkc.TotalMetres;
        var couldBreachUkc = areaDepth < keelPlusUkc || _waterLevel is not null;
        if (!belowSafetyContour && !couldBreachUkc)
        {
            return;
        }

        if (!TryFindCorridorHit(feature, corridor, bounds, centerline, cells, out var hitPos, out var hitAlong))
        {
            return;
        }

        var ttr = TimeSpan.FromSeconds(hitAlong / speedMps);
        var chartedKind = feature.Kind == RouteChartFeatureKind.DredgedArea
            ? ChartedDepthKind.DredgedArea
            : ChartedDepthKind.DepthArea;
        var areaCharted = new ChartedDepth(
            areaDepth,
            chartedKind,
            VerticalDatum: feature.SoundingDatum,
            DatasetId: feature.Cell.DatasetId,
            Reference: feature.FeatureId);

        if (belowSafetyContour)
        {
            var sc = vessel.SafetyContour!.Value;
            candidates.Add(BuildFeatureFinding(
                LiveUkcFindingKind.LookAheadSafetyContour,
                LiveUkcSeverity.Warning,
                corridor,
                hitPos,
                hitAlong,
                ttr,
                waterDepth: Depth.FromMetres(areaDepth),
                chartedDepth: areaCharted,
                clearance: null,
                requiredUkc: null,
                LiveUkcBasis.ChartedOnly,
                feature,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Safety contour ({0:0.0} m) ahead: {1:0.0} m at {2:0} m ({3})",
                    sc.TotalMetres,
                    areaDepth,
                    hitAlong,
                    FormatTime(ttr))));
        }

        // Check whether this S-101 area causes a UKC breach unless S-102 bathymetry supersedes it.
        var sampledAtHit = _depth?.Sample(hitPos);
        if (sampledAtHit is { Kind: ChartedDepthKind.Bathymetry })
        {
            return;
        }

        var datum = sampledAtHit?.VerticalDatum ?? feature.SoundingDatum;
        var resolved = ResolveWaterDepth(hitPos, at, areaDepth, datum);
        var clearanceMeters = UkcRule.Clearance(resolved.WaterDepthMeters, draft.TotalMetres, appliedSquat.Value.TotalMetres);
        if (UkcRule.Band(clearanceMeters, requiredUkc.TotalMetres, Options.TightMargin.TotalMetres) == ClearanceBand.Below)
        {
            var severity = ttr <= CriticalLookAheadThreshold
                ? LiveUkcSeverity.Critical
                : LiveUkcSeverity.Warning;
            candidates.Add(BuildFeatureFinding(
                LiveUkcFindingKind.LookAheadUkcBreach,
                severity,
                corridor,
                hitPos,
                hitAlong,
                ttr,
                waterDepth: Depth.FromMetres(resolved.WaterDepthMeters),
                chartedDepth: areaCharted,
                clearance: Length.FromMetres(clearanceMeters),
                requiredUkc: requiredUkc,
                resolved.Basis,
                feature,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Look-ahead UKC {0:0.0} m (req {1:0.0} m) over {2} at {3:0} m ({4})",
                    clearanceMeters,
                    requiredUkc.TotalMetres,
                    feature.FeatureType,
                    hitAlong,
                    FormatTime(ttr))));
        }
    }

    private static void EvaluateDangerFeature(
        RouteChartFeature feature,
        LookAheadCorridor corridor,
        BoundingBox bounds,
        GeoPosition[] centerline,
        IReadOnlyList<RouteChartCell> cells,
        double speedMps,
        double keelMeters,
        double keelPlusUkcMeters,
        Depth requiredUkc,
        List<LiveUkcFinding> candidates)
    {
        var isDryingOrAwash = feature.WaterLevelEffect is PartlySubmergedAtHighWater or AlwaysDry or CoversAndUncovers or Awash
            || (feature.DepthMeters is { } d0 && d0 <= 0);

        LiveUkcSeverity severity;
        Length? clearance = null;
        Depth? waterDepth = null;
        ChartedDepth? chartedDepth = null;

        if (isDryingOrAwash)
        {
            severity = LiveUkcSeverity.Critical;
            if (feature.DepthMeters is { } dm && double.IsFinite(dm))
            {
                waterDepth = Depth.FromMetres(dm);
                clearance = Length.FromMetres(dm - keelMeters);
                chartedDepth = new ChartedDepth(dm, ChartedDepthKind.Sounding, DatasetId: feature.Cell.DatasetId, Reference: feature.FeatureId);
            }
        }
        else if (feature.DepthMeters is not { } depthMeters || !double.IsFinite(depthMeters))
        {
            // Unknown depth: always treated as a hazard (Warning).
            severity = LiveUkcSeverity.Warning;
        }
        else if (depthMeters <= keelMeters)
        {
            severity = LiveUkcSeverity.Critical;
            waterDepth = Depth.FromMetres(depthMeters);
            clearance = Length.FromMetres(depthMeters - keelMeters);
            chartedDepth = new ChartedDepth(depthMeters, ChartedDepthKind.Sounding, DatasetId: feature.Cell.DatasetId, Reference: feature.FeatureId);
        }
        else if (depthMeters <= keelPlusUkcMeters)
        {
            severity = LiveUkcSeverity.Warning;
            waterDepth = Depth.FromMetres(depthMeters);
            clearance = Length.FromMetres(depthMeters - keelMeters);
            chartedDepth = new ChartedDepth(depthMeters, ChartedDepthKind.Sounding, DatasetId: feature.Cell.DatasetId, Reference: feature.FeatureId);
        }
        else
        {
            return;
        }

        if (!TryFindCorridorHit(feature, corridor, bounds, centerline, cells, out var hitPos, out var hitAlong))
        {
            return;
        }

        var ttr = TimeSpan.FromSeconds(hitAlong / speedMps);
        var depthText = waterDepth is { } wd
            ? string.Format(CultureInfo.InvariantCulture, " ({0:0.0} m)", wd.TotalMetres)
            : isDryingOrAwash ? " (drying/awash)" : " (unknown depth)";
        candidates.Add(BuildFeatureFinding(
            LiveUkcFindingKind.LookAheadHazard,
            severity,
            corridor,
            hitPos,
            hitAlong,
            ttr,
            waterDepth,
            chartedDepth,
            clearance,
            requiredUkc,
            LiveUkcBasis.ChartedOnly,
            feature,
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}{1} ahead at {2:0} m ({3})",
                feature.FeatureType,
                depthText,
                hitAlong,
                FormatTime(ttr))));
    }

    private static LiveUkcFinding BuildUnderHullFinding(
        LiveUkcFindingKind kind,
        LiveUkcSeverity severity,
        GeoPosition position,
        LiveUkcSample sample,
        Length clearance,
        Depth requiredUkc) => new()
        {
            Kind = kind,
            Severity = severity,
            Position = position,
            Bearing = null,
            Range = Length.Zero,
            DistanceAlong = Length.Zero,
            TimeToReach = TimeSpan.Zero,
            WaterDepth = sample.WaterDepth,
            ChartedDepth = sample.ChartedDepth,
            Clearance = clearance,
            RequiredUkc = requiredUkc,
            Basis = sample.Basis,
            FeatureId = sample.ChartedDepth?.Reference,
            FeatureType = sample.ChartedDepth?.Kind.ToString(),
            DatasetId = sample.ChartedDepth?.DatasetId,
            Summary = kind == LiveUkcFindingKind.UnderHullUkcBreach
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "Under-hull UKC breach: {0:0.0} m (req {1:0.0} m)",
                    clearance.TotalMetres,
                    requiredUkc.TotalMetres)
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "Under-hull UKC tight: {0:0.0} m (req {1:0.0} m)",
                    clearance.TotalMetres,
                    requiredUkc.TotalMetres),
        };

    private static LiveUkcFinding BuildFeatureFinding(
        LiveUkcFindingKind kind,
        LiveUkcSeverity severity,
        LookAheadCorridor corridor,
        GeoPosition position,
        double alongMeters,
        TimeSpan timeToReach,
        Depth? waterDepth,
        ChartedDepth? chartedDepth,
        Length? clearance,
        Depth? requiredUkc,
        LiveUkcBasis basis,
        RouteChartFeature feature,
        string summary) => new()
        {
            Kind = kind,
            Severity = severity,
            Position = position,
            Bearing = Angle.FromDegrees(Wgs84Geodesy.GeodesicInitialBearingDegrees(corridor.Origin, position)).Normalized(),
            Range = Length.FromMetres(Wgs84Geodesy.GeodesicDistanceMetres(corridor.Origin, position)),
            DistanceAlong = Length.FromMetres(alongMeters),
            TimeToReach = timeToReach,
            WaterDepth = waterDepth,
            ChartedDepth = chartedDepth,
            Clearance = clearance,
            RequiredUkc = requiredUkc,
            Basis = basis,
            FeatureId = feature.FeatureId,
            FeatureType = feature.FeatureType,
            DatasetId = feature.Cell.DatasetId,
            Summary = summary,
        };

    private static bool TryFindCorridorHit(
        RouteChartFeature feature,
        LookAheadCorridor corridor,
        BoundingBox corridorBounds,
        GeoPosition[] centerline,
        IReadOnlyList<RouteChartCell> cells,
        out GeoPosition hitPosition,
        out double hitAlong)
    {
        var tracker = new HitTracker(feature.Cell, cells, corridor.Length.TotalMetres);

        // 1. Points inside the corridor.
        for (var i = 0; i < feature.Points.Count; i++)
        {
            var p = feature.Points[i];
            var (along, _, inside) = corridor.Project(p);
            if (inside)
            {
                tracker.Offer(p, along);
            }
        }

        // 2. Curves intersecting or inside the corridor.
        for (var c = 0; c < feature.Curves.Count; c++)
        {
            ScanPolyline(feature.Curves[c], corridor, corridorBounds, centerline, ref tracker);
        }

        // 3. Surfaces overlapping the corridor.
        if (feature.Surfaces.Count > 0)
        {
            // Check corridor centerline points inside the feature's surfaces.
            for (var i = 0; i < centerline.Length; i++)
            {
                var p = centerline[i];
                if (GeoGeometry.Contains(feature.Surfaces, p))
                {
                    var (along, _, _) = corridor.Project(p, BoundaryToleranceMeters);
                    tracker.Offer(p, along);
                    if (tracker.Found)
                    {
                        break;
                    }
                }
            }

            // Check corridor outline vertices inside the feature's surfaces.
            var outline = corridor.Outline;
            for (var i = 0; i < outline.Count - 1; i++)
            {
                var p = outline[i];
                if (GeoGeometry.Contains(feature.Surfaces, p))
                {
                    var (along, _, _) = corridor.Project(p, BoundaryToleranceMeters);
                    tracker.Offer(p, along);
                }
            }

            // Check surface ring vertices inside corridor and ring edges crossing corridor.
            for (var s = 0; s < feature.Surfaces.Count; s++)
            {
                var surface = feature.Surfaces[s];
                if (surface.ExteriorRing.Count < 3)
                {
                    continue;
                }

                var surfaceBounds = GeoGeometry.Bounds(surface.ExteriorRing);
                if (!BoxesOverlap(corridorBounds, surfaceBounds))
                {
                    continue;
                }

                ScanClosedRing(surface.ExteriorRing, corridor, corridorBounds, centerline, ref tracker);
                for (var h = 0; h < surface.InteriorRings.Count; h++)
                {
                    ScanClosedRing(surface.InteriorRings[h], corridor, corridorBounds, centerline, ref tracker);
                }
            }
        }

        hitPosition = tracker.Position;
        hitAlong = tracker.Along;
        return tracker.Found;
    }

    private static void ScanClosedRing(
        IReadOnlyList<GeoPosition> ring,
        LookAheadCorridor corridor,
        BoundingBox corridorBounds,
        GeoPosition[] centerline,
        ref HitTracker tracker)
    {
        if (ring.Count < 2)
        {
            return;
        }

        ScanPolyline(ring, corridor, corridorBounds, centerline, ref tracker);
        if (ring[0] != ring[^1])
        {
            ScanEdge(ring[^1], ring[0], corridor, corridorBounds, centerline, ref tracker);
        }
    }

    private static void ScanPolyline(
        IReadOnlyList<GeoPosition> line,
        LookAheadCorridor corridor,
        BoundingBox corridorBounds,
        GeoPosition[] centerline,
        ref HitTracker tracker)
    {
        for (var i = 0; i < line.Count; i++)
        {
            var p = line[i];
            var (along, _, inside) = corridor.Project(p);
            if (inside)
            {
                tracker.Offer(p, along);
            }

            if (i + 1 < line.Count)
            {
                ScanEdge(p, line[i + 1], corridor, corridorBounds, centerline, ref tracker);
            }
        }
    }

    private static void ScanEdge(
        GeoPosition a,
        GeoPosition b,
        LookAheadCorridor corridor,
        BoundingBox corridorBounds,
        GeoPosition[] centerline,
        ref HitTracker tracker)
    {
        if (!EdgeOverlapsBox(corridorBounds, a, b))
        {
            return;
        }

        for (var k = 0; k + 1 < centerline.Length; k++)
        {
            if (GeoGeometry.Crossing(centerline[k], centerline[k + 1], a, b) is { } crossing)
            {
                var pos = Interpolate(centerline[k], centerline[k + 1], crossing.Fraction);
                var (along, _, _) = corridor.Project(pos, BoundaryToleranceMeters);
                tracker.Offer(pos, along);
            }
        }

        var outline = corridor.Outline;
        for (var k = 0; k + 1 < outline.Count; k++)
        {
            if (GeoGeometry.Crossing(outline[k], outline[k + 1], a, b) is { } crossing)
            {
                var pos = Interpolate(outline[k], outline[k + 1], crossing.Fraction);
                var (along, _, _) = corridor.Project(pos, BoundaryToleranceMeters);
                tracker.Offer(pos, along);
            }
        }
    }

    private struct HitTracker(RouteChartCell featureCell, IReadOnlyList<RouteChartCell> cells, double maxLength)
    {
        public bool Found;
        public GeoPosition Position;
        public double Along = double.MaxValue;

        public void Offer(GeoPosition candidatePos, double candidateAlong)
        {
            var clamped = Math.Clamp(candidateAlong, 0, maxLength);
            if (clamped >= Along)
            {
                return;
            }

            if (!IsInFinestBand(featureCell, candidatePos, cells))
            {
                return;
            }

            Found = true;
            Position = candidatePos;
            Along = clamped;
        }
    }

    private static GeoPosition[] BuildCenterline(LookAheadCorridor corridor)
    {
        var length = corridor.Length.TotalMetres;
        var steps = corridor.TurnRadius is { } radius
            ? Math.Max(2, (int)Math.Ceiling(length / radius.TotalMetres / 0.05))
            : 1;
        var points = new GeoPosition[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            points[i] = corridor.PositionAt(length * i / steps, 0);
        }

        return points;
    }

    private static bool IsInFinestBand(
        RouteChartCell featureCell,
        GeoPosition position,
        IReadOnlyList<RouteChartCell> cells)
    {
        if (cells.Count == 0)
        {
            return true;
        }

        if (cells.Count == 1 && SameCell(cells[0], featureCell))
        {
            return true;
        }

        List<RouteChartCell>? covering = null;
        var hasFeatureCell = false;
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (cell.Covers(position))
            {
                (covering ??= new List<RouteChartCell>(2)).Add(cell);
                if (SameCell(cell, featureCell))
                {
                    hasFeatureCell = true;
                }
            }
        }

        if (!hasFeatureCell && featureCell.Covers(position))
        {
            (covering ??= new List<RouteChartCell>(2)).Add(featureCell);
        }

        if (covering is null || covering.Count == 0)
        {
            return true;
        }

        var finest = CellScaleRanking.FinestBand(covering, c => c.Rank);
        for (var i = 0; i < finest.Count; i++)
        {
            if (SameCell(finest[i], featureCell))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameCell(RouteChartCell a, RouteChartCell b) =>
        ReferenceEquals(a, b) || string.Equals(a.DatasetId, b.DatasetId, StringComparison.Ordinal);

    private IReadOnlyList<LiveUkcFinding> MergeAndLimitFindings(List<LiveUkcFinding> candidates)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        candidates.Sort(CompareFindings);

        var mergeMeters = Options.MergeDistance.TotalMetres;
        var maxFindings = Options.MaximumFindingsPerVessel;
        var kept = new List<LiveUkcFinding>(Math.Min(candidates.Count, maxFindings));

        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var merged = false;
            if (mergeMeters > 0)
            {
                for (var j = 0; j < kept.Count; j++)
                {
                    if (kept[j].Kind == candidate.Kind
                        && Wgs84Geodesy.GeodesicDistanceMetres(kept[j].Position, candidate.Position) <= mergeMeters)
                    {
                        merged = true;
                        break;
                    }
                }
            }

            if (merged)
            {
                continue;
            }

            kept.Add(candidate);
            if (kept.Count == maxFindings)
            {
                break;
            }
        }

        return kept;
    }

    internal static int CompareFindings(LiveUkcFinding a, LiveUkcFinding b)
    {
        var severity = b.Severity.CompareTo(a.Severity);
        if (severity != 0)
        {
            return severity;
        }

        var timeA = a.TimeToReach?.TotalSeconds ?? double.PositiveInfinity;
        var timeB = b.TimeToReach?.TotalSeconds ?? double.PositiveInfinity;
        var time = timeA.CompareTo(timeB);
        if (time != 0)
        {
            return time;
        }

        var distA = a.DistanceAlong?.TotalMetres ?? double.PositiveInfinity;
        var distB = b.DistanceAlong?.TotalMetres ?? double.PositiveInfinity;
        var dist = distA.CompareTo(distB);
        if (dist != 0)
        {
            return dist;
        }

        var clearanceA = a.Clearance?.TotalMetres ?? double.PositiveInfinity;
        var clearanceB = b.Clearance?.TotalMetres ?? double.PositiveInfinity;
        var clearance = clearanceA.CompareTo(clearanceB);
        if (clearance != 0)
        {
            return clearance;
        }

        var kind = a.Kind.CompareTo(b.Kind);
        if (kind != 0)
        {
            return kind;
        }

        var dataset = string.CompareOrdinal(a.DatasetId, b.DatasetId);
        return dataset != 0 ? dataset : string.CompareOrdinal(a.FeatureId, b.FeatureId);
    }

    private static bool BoxesOverlap(BoundingBox a, BoundingBox b)
    {
        if (a.SouthLatitude > b.NorthLatitude || a.NorthLatitude < b.SouthLatitude)
        {
            return false;
        }

        // Antimeridian-crossing boxes always overlap conservatively.
        if (a.WestLongitude > a.EastLongitude || b.WestLongitude > b.EastLongitude)
        {
            return true;
        }

        return a.WestLongitude <= b.EastLongitude && a.EastLongitude >= b.WestLongitude;
    }

    private static bool EdgeOverlapsBox(BoundingBox box, GeoPosition a, GeoPosition b)
    {
        var minLat = Math.Min(a.Latitude, b.Latitude);
        var maxLat = Math.Max(a.Latitude, b.Latitude);
        if (maxLat < box.SouthLatitude || minLat > box.NorthLatitude)
        {
            return false;
        }

        if (box.WestLongitude > box.EastLongitude)
        {
            return true;
        }

        var minLon = Math.Min(a.Longitude, b.Longitude);
        var maxLon = Math.Max(a.Longitude, b.Longitude);
        if (maxLon - minLon > 180)
        {
            return true;
        }

        return maxLon >= box.WestLongitude && minLon <= box.EastLongitude;
    }

    private static GeoPosition Interpolate(GeoPosition a, GeoPosition b, double fraction)
    {
        var lat = a.Latitude + ((b.Latitude - a.Latitude) * fraction);
        var dLon = Math.IEEERemainder(b.Longitude - a.Longitude, 360.0);
        var lon = a.Longitude + (dLon * fraction);
        if (lon > 180)
        {
            lon -= 360;
        }
        else if (lon < -180)
        {
            lon += 360;
        }

        return new GeoPosition(lat, lon);
    }

    private static string FormatTime(TimeSpan time)
    {
        var totalSeconds = Math.Max(0, (int)Math.Round(time.TotalSeconds));
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", minutes, seconds);
    }

    private readonly record struct ResolvedDepth(
        double WaterDepthMeters,
        LiveUkcBasis Basis,
        WaterLevelAtPoint? WaterLevel);
}
