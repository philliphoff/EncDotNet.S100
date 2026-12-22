using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Deterministic forward-looking sonar ping generator driven by own-ship poses,
/// an optional <see cref="IChartedDepthSource"/> (S-102/S-101), an optional
/// <see cref="IWaterLevelField"/>, and injectable uncharted hazards.
/// </summary>
/// <remarks>
/// Designed for development, unit testing, and <c>viewer-evaluation</c> runs
/// against real or synthetic S-102/S-101/S-104 datasets without physical sonar
/// hardware.
/// </remarks>
public sealed class ForwardSonarSimulator
{
    private readonly IChartedDepthSource? _depthSource;
    private readonly Func<IWaterLevelField?>? _waterLevelFieldProvider;
    private readonly SonarTransducerOffsets _transducerOffsets;
    private readonly ForwardSonarSimulatorOptions _options;
    private readonly Random _random;

    /// <summary>
    /// Creates a forward-looking sonar simulator.
    /// </summary>
    /// <param name="depthSource">
    /// Optional charted depth source (S-102 with S-101 fallback) used as the
    /// synthetic seafloor. When <see langword="null"/>,
    /// <see cref="ForwardSonarSimulatorOptions.FallbackDepthMetres"/> is used
    /// when <see cref="ForwardSonarSimulatorOptions.OmitUnchartedReturns"/> is
    /// <see langword="false"/>.
    /// </param>
    /// <param name="waterLevelFieldProvider">
    /// Optional water-level field provider. When a compatible water level
    /// covers a beam point, its height <c>h</c> is added to the charted depth
    /// so the simulated sonar observes realistic instantaneous water depth
    /// (<c>d_waterline = d_charted + h</c>).
    /// </param>
    /// <param name="transducerOffsets">Transducer lever-arm offsets relative to the vessel CCRP and waterline.</param>
    /// <param name="options">Swath geometry, uncertainty, noise, and hazard options.</param>
    public ForwardSonarSimulator(
        IChartedDepthSource? depthSource = null,
        Func<IWaterLevelField?>? waterLevelFieldProvider = null,
        SonarTransducerOffsets? transducerOffsets = null,
        ForwardSonarSimulatorOptions? options = null)
    {
        _options = options ?? new ForwardSonarSimulatorOptions();
        ValidateOptions(_options);

        _depthSource = depthSource;
        _waterLevelFieldProvider = waterLevelFieldProvider;
        _transducerOffsets = transducerOffsets ?? new SonarTransducerOffsets();
        _random = new Random(_options.Seed);
    }

    /// <summary>The simulator configuration.</summary>
    public ForwardSonarSimulatorOptions Options => _options;

    /// <summary>
    /// Generates one deterministic <see cref="SonarPing"/> ahead of
    /// <paramref name="pose"/>.
    /// </summary>
    /// <param name="pose">Vessel pose at ping transmission time.</param>
    /// <returns>The simulated sonar ping.</returns>
    public SonarPing GeneratePing(SonarVesselPose pose)
    {
        var headingDeg = pose.Heading.TotalDegrees;
        var headingRad = headingDeg * (Math.PI / 180.0);
        var sinH = Math.Sin(headingRad);
        var cosH = Math.Cos(headingRad);

        // Compute transducer position in EPSG:3857 from CCRP + lever arm.
        var (ccrpX, ccrpY) = SonarMercator.FromGeoPosition(pose.Position);
        var (scaleX, scaleY) = SonarMercator.MetresToMercatorScale(pose.Position.Latitude);
        var txX = ccrpX + (_transducerOffsets.ForwardMetres * sinH + _transducerOffsets.StarboardMetres * cosH) * scaleX;
        var txY = ccrpY + (_transducerOffsets.ForwardMetres * cosH - _transducerOffsets.StarboardMetres * sinH) * scaleY;

        var waterLevelField = _waterLevelFieldProvider?.Invoke();
        var beamCount = _options.BeamCount;
        var halfFov = _options.HorizontalFieldOfViewDegrees * 0.5;
        var rangeSteps = (int)Math.Floor((_options.MaxRangeMetres - _options.MinRangeMetres) / _options.RangeStepMetres) + 1;
        var returns = new List<SonarBeamReturn>(beamCount * Math.Max(1, rangeSteps));

        for (var b = 0; b < beamCount; b++)
        {
            var azimuthFraction = beamCount == 1 ? 0.0 : (2.0 * b / (beamCount - 1)) - 1.0;
            var azimuthDeg = azimuthFraction * halfFov;
            var azimuthRad = azimuthDeg * (Math.PI / 180.0);
            var cosAz = Math.Cos(azimuthRad);
            var sinAz = Math.Sin(azimuthRad);

            // Outer azimuth beams have slightly lower confidence than dead-ahead beams.
            var azimuthConfidence = 1.0 - 0.2 * Math.Abs(azimuthFraction);

            for (var r = _options.MinRangeMetres; r <= _options.MaxRangeMetres + 1e-6; r += _options.RangeStepMetres)
            {
                var fwd = r * cosAz;
                var stbd = r * sinAz;

                var wx = txX + (fwd * sinH + stbd * cosH) * scaleX;
                var wy = txY + (fwd * cosH - stbd * sinH) * scaleY;
                var samplePos = SonarMercator.ToGeoPosition(wx, wy);

                var chartedSample = _depthSource?.Sample(samplePos);
                double baseDepth;
                int? verticalDatum;
                if (chartedSample is not null)
                {
                    baseDepth = chartedSample.DepthMeters;
                    verticalDatum = chartedSample.VerticalDatum;
                }
                else if (!_options.OmitUnchartedReturns)
                {
                    baseDepth = _options.FallbackDepthMetres;
                    verticalDatum = null;
                }
                else
                {
                    baseDepth = double.NaN;
                    verticalDatum = null;
                }

                // Overlay any injected hazards even if charted depth was absent.
                var isInWaterTarget = false;
                if (TrySampleInjectedHazard(samplePos, out var hazardDepth, out var hazardInWater))
                {
                    if (double.IsNaN(baseDepth) || hazardDepth < baseDepth)
                    {
                        baseDepth = hazardDepth;
                        isInWaterTarget = hazardInWater;
                    }
                }

                if (double.IsNaN(baseDepth))
                {
                    continue;
                }

                // Add water level height when available to obtain instantaneous depth below waterline.
                var waterLevelHeight = 0.0;
                if (waterLevelField is not null)
                {
                    var wl = waterLevelField.Resolve(samplePos, verticalDatum);
                    if (wl.Status == WaterLevelStatus.Applied && wl.Sample is { } applied)
                    {
                        waterLevelHeight = applied.HeightMeters;
                    }
                }

                var noise = _options.NoiseStdDevMetres > 0.0
                    ? SampleGaussian() * _options.NoiseStdDevMetres
                    : 0.0;

                // Measured depth below transducer = instantaneous water depth - transducer depth + heave.
                var depthBelowTransducer = (float)(baseDepth + waterLevelHeight - _transducerOffsets.DepthBelowWaterlineMetres + pose.HeaveMetres + noise);
                var uncertainty = (float)(_options.BaseUncertaintyMetres + _options.RangeUncertaintyFactor * r);
                var rangeRatio = Math.Clamp(r / _options.MaxRangeMetres, 0.0, 1.0);
                var confidence = (float)Math.Clamp(azimuthConfidence * (1.0 - 0.35 * rangeRatio), 0.1, 1.0);

                returns.Add(new SonarBeamReturn(
                    fwd,
                    stbd,
                    depthBelowTransducer,
                    uncertainty,
                    confidence,
                    isInWaterTarget));
            }
        }

        return new SonarPing(
            _options.SourceId,
            pose,
            _transducerOffsets,
            _options.MaxRangeMetres,
            _options.HorizontalFieldOfViewDegrees,
            returns);
    }

    /// <summary>
    /// Generates a ping for <paramref name="pose"/> and immediately ingests it
    /// into <paramref name="target"/>.
    /// </summary>
    /// <param name="target">The forward sonar source to feed.</param>
    /// <param name="pose">Vessel pose at ping time.</param>
    /// <returns>The batch ingestion outcome.</returns>
    public LiveBathymetryBatchResult EmitPing(ForwardSonarSource target, SonarVesselPose pose)
    {
        ArgumentNullException.ThrowIfNull(target);
        var ping = GeneratePing(pose);
        return target.IngestPing(ping);
    }

    private bool TrySampleInjectedHazard(GeoPosition position, out double depthMetres, out bool isInWaterTarget)
    {
        depthMetres = double.PositiveInfinity;
        isInWaterTarget = false;
        var hit = false;

        var hazards = _options.InjectedHazards;
        for (var i = 0; i < hazards.Count; i++)
        {
            var hazard = hazards[i];
            if (hazard.RadiusMetres <= 0)
            {
                continue;
            }

            var dist = Wgs84Geodesy.GeodesicDistanceMetres(position, hazard.Position);
            if (dist <= hazard.RadiusMetres)
            {
                // Smooth conical mound peaking at ShoalDepthMetres at the centre.
                var t = dist / hazard.RadiusMetres;
                var moundDepth = hazard.ShoalDepthMetres + (t * t * 1.5);
                if (!hit || moundDepth < depthMetres)
                {
                    depthMetres = moundDepth;
                    isInWaterTarget = hazard.IsInWaterTarget;
                    hit = true;
                }
            }
        }

        return hit;
    }

    private double SampleGaussian()
    {
        var u1 = Math.Max(1e-12, 1.0 - _random.NextDouble());
        var u2 = 1.0 - _random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    private static void ValidateOptions(ForwardSonarSimulatorOptions options)
    {
        if (!double.IsFinite(options.MaxRangeMetres) || options.MaxRangeMetres <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxRangeMetres, "MaxRangeMetres must be positive.");
        }

        if (!double.IsFinite(options.MinRangeMetres) || options.MinRangeMetres < 0 || options.MinRangeMetres > options.MaxRangeMetres)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MinRangeMetres, "MinRangeMetres must be in [0, MaxRangeMetres].");
        }

        if (!double.IsFinite(options.HorizontalFieldOfViewDegrees) || options.HorizontalFieldOfViewDegrees <= 0 || options.HorizontalFieldOfViewDegrees > 360)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.HorizontalFieldOfViewDegrees, "HorizontalFieldOfViewDegrees must be in (0, 360].");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.BeamCount);

        if (!double.IsFinite(options.RangeStepMetres) || options.RangeStepMetres <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.RangeStepMetres, "RangeStepMetres must be positive.");
        }

        if (!double.IsFinite(options.NoiseStdDevMetres) || options.NoiseStdDevMetres < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.NoiseStdDevMetres, "NoiseStdDevMetres must be non-negative.");
        }
    }
}
