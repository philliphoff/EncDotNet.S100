using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Push-driven forward-looking sonar source exposing both a tiled rolling
/// bathymetry coverage (<see cref="IDynamicCoverageSource"/>) and live vector
/// overlay features (<see cref="IDynamicFeatureSource"/>) for the active
/// ahead-of-bow sonar fan and protruding hazard detections.
/// </summary>
/// <remarks>
/// <para>
/// Vessel-frame beam returns are georeferenced against the ping's
/// <see cref="SonarVesselPose"/> and
/// <see cref="SonarPing.TransducerOffsets"/> using a single
/// origin projection and local-frame affine transform per ping.
/// </para>
/// <para>
/// Vertical reference handling is explicit: by default depths remain
/// instantaneous depths below the waterline. When
/// <see cref="SonarVerticalReductionMode.ReduceToChartDatum"/> is selected,
/// water levels are queried from the supplied <see cref="IWaterLevelField"/>
/// provider and validated via <see cref="VerticalDatumCheck"/>; if no
/// compatible water level applies, observations are tagged
/// <see cref="DynamicCoverageVerticalReferenceKind.Unreduced"/> rather than
/// silently mixing vertical datums.
/// </para>
/// </remarks>
public sealed class ForwardSonarSource : IDynamicCoverageSource, IDynamicFeatureSource, IDisposable
{
    /// <summary><see cref="DynamicFeature.Kind"/> for the active sonar sector polygon.</summary>
    public const string FanFeatureKind = "sonar.fan";

    /// <summary><see cref="DynamicFeature.Kind"/> for discrete protruding/shoal hazard points.</summary>
    public const string HazardFeatureKind = "sonar.hazard";

    private static readonly IReadOnlyList<CoverageValueField> DefaultValueFields =
    [
        new CoverageValueField
        {
            Name = "depth",
            Type = CoverageValueType.Float,
            Units = "metres",
            FillValue = float.NaN,
        },
        new CoverageValueField
        {
            Name = "uncertainty",
            Type = CoverageValueType.Float,
            Units = "metres",
            FillValue = float.NaN,
        },
    ];

    private readonly ForwardSonarSourceOptions _options;
    private readonly Func<IWaterLevelField?>? _waterLevelFieldProvider;
    private readonly LiveBathymetryGrid _grid;
    private readonly Lock _stateLock = new();

    private readonly Dictionary<string, IReadOnlyList<DynamicFeature>> _featuresBySource = new(StringComparer.Ordinal);
    private IReadOnlyList<DynamicFeature> _currentFeatures = [];
    private DynamicCoverageVerticalReferenceKind _currentVerticalReference;
    private int? _currentVerticalDatumCode;
    private WaterLevelAtPoint? _lastWaterLevelResolution;
    private SonarVesselPose? _lastPose;
    private bool _disposed;

    /// <summary>
    /// Creates a forward-looking sonar source.
    /// </summary>
    /// <param name="options">Source, transducer, datum-reduction, and grid options. Uses defaults when <see langword="null"/>.</param>
    /// <param name="waterLevelFieldProvider">
    /// Optional provider returning the active <see cref="IWaterLevelField"/>
    /// used when <see cref="ForwardSonarSourceOptions.VerticalReductionMode"/>
    /// is <see cref="SonarVerticalReductionMode.ReduceToChartDatum"/>.
    /// </param>
    public ForwardSonarSource(
        ForwardSonarSourceOptions? options = null,
        Func<IWaterLevelField?>? waterLevelFieldProvider = null)
    {
        _options = options ?? new ForwardSonarSourceOptions();
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(_options.DisplayName);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MaxHazardFeaturesPerPing);

        _waterLevelFieldProvider = waterLevelFieldProvider;
        _currentVerticalReference = _options.VerticalReductionMode == SonarVerticalReductionMode.ReduceToChartDatum
            ? DynamicCoverageVerticalReferenceKind.Unreduced
            : DynamicCoverageVerticalReferenceKind.InstantaneousWaterline;
        _currentVerticalDatumCode = null;

        var gridOptions = _options.GridOptions with
        {
            HorizontalCrs = "EPSG:3857",
            VerticalReference = _currentVerticalReference,
            VerticalDatumCode = _currentVerticalDatumCode,
        };
        _grid = new LiveBathymetryGrid(gridOptions);

        FeatureMetadata = new DynamicSourceMetadata
        {
            DisplayName = _options.DisplayName,
            Description = _options.Description,
            RendererKey = _options.FeatureRendererKey,
            Plane = S98DisplayPlane.DynamicArrows,
            WithinPlanePriority = 10,
        };
    }

    /// <summary>The underlying tiled rolling bathymetry grid.</summary>
    public LiveBathymetryGrid Grid => _grid;

    /// <summary>The source configuration.</summary>
    public ForwardSonarSourceOptions Options => _options;

    /// <summary>Most recent vessel pose processed, from any sonar, or <see langword="null"/> before the first ping.</summary>
    public SonarVesselPose? LastPose
    {
        get
        {
            lock (_stateLock)
            {
                return _lastPose;
            }
        }
    }

    /// <summary>
    /// Outcome of the most recent water-level resolution when operating in
    /// <see cref="SonarVerticalReductionMode.ReduceToChartDatum"/>, or
    /// <see langword="null"/> in instantaneous mode or before the first ping.
    /// </summary>
    public WaterLevelAtPoint? LastWaterLevelResolution
    {
        get
        {
            lock (_stateLock)
            {
                return _lastWaterLevelResolution;
            }
        }
    }

    /// <summary>Display metadata for the paired <see cref="IDynamicFeatureSource"/>.</summary>
    public DynamicSourceMetadata FeatureMetadata { get; }

    /// <inheritdoc />
    public string Id => _options.Id;

    /// <inheritdoc />
    DynamicCoverageMetadata IDynamicCoverageSource.Metadata => CoverageMetadata;

    /// <summary>Current coverage metadata including the active vertical-reference basis.</summary>
    public DynamicCoverageMetadata CoverageMetadata
    {
        get
        {
            lock (_stateLock)
            {
                return new DynamicCoverageMetadata
                {
                    DisplayName = _options.DisplayName,
                    Description = _options.Description,
                    Plane = S98DisplayPlane.Bathymetry,
                    WithinPlanePriority = 100,
                    HorizontalCrs = "EPSG:3857",
                    CellSize = _grid.CellSize,
                    TileSize = _grid.TileSize,
                    VerticalReference = _currentVerticalReference,
                    VerticalDatumCode = _currentVerticalDatumCode,
                    ConfirmationPings = _grid.ConfirmationPings > 0 ? _grid.ConfirmationPings : null,
                    NoDataValue = float.NaN,
                    ValueFields = DefaultValueFields,
                };
            }
        }
    }

    /// <inheritdoc />
    DynamicSourceMetadata IDynamicFeatureSource.Metadata => FeatureMetadata;

    /// <inheritdoc />
    public IReadOnlyList<DynamicCoverageTileKey> ActiveTileKeys => _grid.GetActiveTileKeys();

    /// <inheritdoc />
    public BoundingBox? GeographicExtent
    {
        get
        {
            if (_grid.GetNativeExtent() is not { } native)
            {
                return null;
            }

            var sw = SonarMercator.ToGeoPosition(native.MinX, native.MinY);
            var ne = SonarMercator.ToGeoPosition(native.MaxX, native.MaxY);
            return new BoundingBox(sw.Latitude, sw.Longitude, ne.Latitude, ne.Longitude);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<DynamicFeature> CurrentFeatures
    {
        get
        {
            lock (_stateLock)
            {
                return _currentFeatures;
            }
        }
    }

    /// <summary>Raised when swath tiles are updated, evicted, or cleared.</summary>
    public event EventHandler<DynamicCoverageChangedEventArgs>? CoverageChanged;

    /// <inheritdoc />
    event EventHandler<DynamicCoverageChangedEventArgs>? IDynamicCoverageSource.Changed
    {
        add => CoverageChanged += value;
        remove => CoverageChanged -= value;
    }

    /// <summary>Raised when the active sonar fan or hazard vector features change.</summary>
    public event EventHandler<DynamicFeaturesChanged>? FeaturesChanged;

    /// <inheritdoc />
    event EventHandler<DynamicFeaturesChanged>? IDynamicFeatureSource.Changed
    {
        add => FeaturesChanged += value;
        remove => FeaturesChanged -= value;
    }

    /// <inheritdoc />
    public DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key) =>
        _grid.GetTileSnapshot(key);

    /// <inheritdoc />
    public DynamicCoverageCellSample? Sample(GeoPosition position)
    {
        var (x, y) = SonarMercator.FromGeoPosition(position);
        return _grid.TrySampleNative(x, y);
    }

    /// <summary>
    /// Georeferences and ingests a single forward-looking sonar ping, updating
    /// both the tiled bathymetry coverage and the active fan/hazard features.
    /// </summary>
    /// <param name="ping">The sonar ping to ingest.</param>
    /// <returns>The batch ingestion outcome describing dirty and evicted tiles.</returns>
    public LiveBathymetryBatchResult IngestPing(SonarPing ping)
    {
        ArgumentNullException.ThrowIfNull(ping);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var pose = ping.Pose;
        var headingDeg = pose.Heading.TotalDegrees;
        var headingRad = headingDeg * (Math.PI / 180.0);

        // Compute transducer position by offsetting from vessel CCRP along heading.
        var (ccrpX, ccrpY) = SonarMercator.FromGeoPosition(pose.Position);
        var (scaleX, scaleY) = SonarMercator.MetresToMercatorScale(pose.Position.Latitude);
        var sinH = Math.Sin(headingRad);
        var cosH = Math.Cos(headingRad);
        var offsets = ping.TransducerOffsets;
        var txX = ccrpX + (offsets.ForwardMetres * sinH + offsets.StarboardMetres * cosH) * scaleX;
        var txY = ccrpY + (offsets.ForwardMetres * cosH - offsets.StarboardMetres * sinH) * scaleY;
        var transducerPos = SonarMercator.ToGeoPosition(txX, txY);

        // Reconcile vertical reference: instantaneous waterline vs datum-reduced.
        var (verticalRef, verticalDatum, waterLevelOffset, waterLevelUncertainty, waterLevelResolution) =
            ResolveVerticalAdjustment(transducerPos);

        // Optional pitch/roll compensation for unstabilized sensor frames.
        var pitchRad = (pose.Pitch?.TotalDegrees ?? 0.0) * (Math.PI / 180.0);
        var rollRad = (pose.Roll?.TotalDegrees ?? 0.0) * (Math.PI / 180.0);
        var hasAttitude = pitchRad != 0.0 || rollRad != 0.0;
        var sinP = Math.Sin(pitchRad);
        var cosP = Math.Cos(pitchRad);
        var sinR = Math.Sin(rollRad);
        var cosR = Math.Cos(rollRad);

        var returns = ping.Returns;
        var soundings = new LocalFrameSounding[returns.Count];
        var hazards = new List<(double Depth, GeoPosition Position, float Uncertainty, float Confidence, bool IsInWater)>();

        for (var i = 0; i < returns.Count; i++)
        {
            var r = returns[i];
            var fwd = r.ForwardMetres;
            var stbd = r.StarboardMetres;
            double down = r.DepthBelowTransducerMetres;

            if (hasAttitude)
            {
                // Apply roll (about forward axis, positive starboard down) then pitch (about starboard axis, positive bow up).
                var stbd1 = stbd * cosR - down * sinR;
                var down1 = stbd * sinR + down * cosR;
                var fwd2 = fwd * cosP + down1 * sinP;
                var down2 = -fwd * sinP + down1 * cosP;
                fwd = fwd2;
                stbd = stbd1;
                down = down2;
            }

            // Convert below-transducer vertical distance to depth below waterline, then subtract heave and optional tide.
            var depthMetres = down + offsets.DepthBelowWaterlineMetres - pose.HeaveMetres - waterLevelOffset;
            var uncertainty = CombineUncertainty(r.UncertaintyMetres, waterLevelUncertainty);

            soundings[i] = new LocalFrameSounding(
                fwd,
                stbd,
                (float)depthMetres,
                uncertainty,
                r.Confidence);

            var isShallowHazard = _options.HazardDepthThresholdMetres is { } threshold
                && double.IsFinite(depthMetres)
                && depthMetres <= threshold;

            if ((r.IsInWaterTarget || isShallowHazard) && _options.MaxHazardFeaturesPerPing > 0)
            {
                var hx = txX + (fwd * sinH + stbd * cosH) * scaleX;
                var hy = txY + (fwd * cosH - stbd * sinH) * scaleY;
                hazards.Add((depthMetres, SonarMercator.ToGeoPosition(hx, hy), uncertainty, r.Confidence, r.IsInWaterTarget));
            }
        }

        var batchResult = _grid.IngestLocalFrame(
            txX,
            txY,
            headingRad,
            soundings,
            pose.TimestampUtc,
            scaleX,
            scaleY,
            verticalRef,
            verticalDatum);

        var features = BuildDynamicFeatures(transducerPos, ping, hazards, verticalRef, verticalDatum);
        var dirtyExtent = ComputeExtent(batchResult.DirtyTiles);

        lock (_stateLock)
        {
            _lastPose = pose;
            _currentVerticalReference = verticalRef;
            _currentVerticalDatumCode = verticalDatum;
            _lastWaterLevelResolution = waterLevelResolution;
            _featuresBySource[ping.SourceId] = features;
            _currentFeatures = [.. _featuresBySource.Values.SelectMany(static f => f)];
        }

        var changedIds = features.Select(f => f.Id).ToArray();
        FeaturesChanged?.Invoke(this, new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = changedIds,
        });

        if (batchResult.DirtyTiles.Count > 0 || batchResult.EvictedTiles.Count > 0)
        {
            CoverageChanged?.Invoke(
                this,
                new DynamicCoverageChangedEventArgs(
                    DynamicSourceChangeKind.Updated,
                    batchResult.DirtyTiles,
                    batchResult.EvictedTiles,
                    dirtyExtent));
        }

        return batchResult;
    }

    /// <summary>
    /// Removes one sonar's fan and hazard features and keeps the swath, for a
    /// sonar that has gone quiet while others run.
    /// </summary>
    /// <param name="sourceId">The sonar's <see cref="SonarPing.SourceId"/>.</param>
    public void ClearFeatures(string sourceId)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        IReadOnlyList<DynamicFeature>? removed;
        lock (_stateLock)
        {
            if (!_featuresBySource.Remove(sourceId, out removed))
            {
                return;
            }

            _currentFeatures = [.. _featuresBySource.Values.SelectMany(static f => f)];
        }

        FeaturesChanged?.Invoke(this, new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Removed,
            ChangedIds = [.. removed.Select(static f => f.Id)],
        });
    }

    /// <summary>
    /// Clears all accumulated bathymetry tiles and active vector features.
    /// </summary>
    public void Clear()
    {
        var removedTiles = _grid.Clear();
        lock (_stateLock)
        {
            _featuresBySource.Clear();
            _currentFeatures = [];
            _lastPose = null;
            _lastWaterLevelResolution = null;
        }

        FeaturesChanged?.Invoke(this, new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Reset,
        });
        CoverageChanged?.Invoke(
            this,
            new DynamicCoverageChangedEventArgs(
                DynamicSourceChangeKind.Reset,
                dirtyTiles: [],
                evictedTiles: removedTiles));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _grid.Clear();
    }

    private (
        DynamicCoverageVerticalReferenceKind Reference,
        int? DatumCode,
        double WaterLevelHeightMetres,
        double? WaterLevelUncertaintyMetres,
        WaterLevelAtPoint? Resolution) ResolveVerticalAdjustment(GeoPosition transducerPosition)
    {
        if (_options.VerticalReductionMode == SonarVerticalReductionMode.InstantaneousWaterline)
        {
            return (DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, null, 0.0, null, null);
        }

        var field = _waterLevelFieldProvider?.Invoke();
        if (field is null)
        {
            return (
                DynamicCoverageVerticalReferenceKind.Unreduced,
                null,
                0.0,
                null,
                new WaterLevelAtPoint(WaterLevelStatus.NoCoverage));
        }

        var resolution = field.Resolve(transducerPosition, _options.TargetVerticalDatumCode);
        if (resolution.Status == WaterLevelStatus.Applied && resolution.Sample is { } sample)
        {
            var agreement = VerticalDatumCheck.Compare(_options.TargetVerticalDatumCode, sample.Source.VerticalDatum);
            if (agreement == DatumAgreement.Same
                || (agreement == DatumAgreement.Unknown && _options.AllowUndeclaredWaterLevelDatum))
            {
                var effectiveDatum = sample.Source.VerticalDatum ?? _options.TargetVerticalDatumCode;
                return (
                    DynamicCoverageVerticalReferenceKind.VerticalDatum,
                    effectiveDatum,
                    sample.HeightMeters,
                    sample.UncertaintyMeters,
                    resolution);
            }
        }

        return (DynamicCoverageVerticalReferenceKind.Unreduced, null, 0.0, null, resolution);
    }

    private List<DynamicFeature> BuildDynamicFeatures(
        GeoPosition transducerPos,
        SonarPing ping,
        List<(double Depth, GeoPosition Position, float Uncertainty, float Confidence, bool IsInWater)> hazards,
        DynamicCoverageVerticalReferenceKind verticalRef,
        int? verticalDatum)
    {
        var features = new List<DynamicFeature>(1 + Math.Min(hazards.Count, _options.MaxHazardFeaturesPerPing));

        // 1. Active sonar sector fan polygon ahead of the bow.
        var headingDeg = ping.Pose.Heading.TotalDegrees;
        var halfFov = ping.HorizontalFieldOfViewDegrees * 0.5;
        var arc = GeodesicHelper.TessellateArc(
            transducerPos.Latitude,
            transducerPos.Longitude,
            ping.MaxRangeMetres,
            headingDeg - halfFov,
            ping.HorizontalFieldOfViewDegrees);

        var ring = new List<GeoPosition>(arc.Count + 2) { transducerPos };
        ring.AddRange(arc);
        ring.Add(transducerPos);

        features.Add(new DynamicFeature
        {
            Id = $"{FanFeatureKind}.{ping.SourceId}",
            Kind = FanFeatureKind,
            GeometryType = GeometryType.Surface,
            Coordinates = ring,
            LastUpdated = ping.Pose.TimestampUtc,
            Attributes = new Dictionary<string, object?>
            {
                ["maxRangeMetres"] = ping.MaxRangeMetres,
                ["fieldOfViewDegrees"] = ping.HorizontalFieldOfViewDegrees,
                ["headingDegrees"] = headingDeg,
                ["verticalReference"] = verticalRef.ToString(),
                ["verticalDatumCode"] = verticalDatum,
            },
        });

        // 2. Shoalest protruding / in-water hazard point markers.
        if (hazards.Count > 0 && _options.MaxHazardFeaturesPerPing > 0)
        {
            hazards.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));
            var count = Math.Min(hazards.Count, _options.MaxHazardFeaturesPerPing);
            for (var i = 0; i < count; i++)
            {
                var h = hazards[i];
                features.Add(new DynamicFeature
                {
                    Id = $"{HazardFeatureKind}.{ping.SourceId}.{i}",
                    Kind = HazardFeatureKind,
                    GeometryType = GeometryType.Point,
                    Coordinates = [h.Position],
                    LastUpdated = ping.Pose.TimestampUtc,
                    Attributes = new Dictionary<string, object?>
                    {
                        ["depthMetres"] = h.Depth,
                        ["uncertaintyMetres"] = float.IsNaN(h.Uncertainty) ? null : (double)h.Uncertainty,
                        ["confidence"] = (double)h.Confidence,
                        ["isInWaterTarget"] = h.IsInWater,
                        ["verticalReference"] = verticalRef.ToString(),
                        ["verticalDatumCode"] = verticalDatum,
                    },
                });
            }
        }

        return features;
    }

    private BoundingBox? ComputeExtent(IReadOnlyList<DynamicCoverageTileKey> tiles)
    {
        if (tiles.Count == 0)
        {
            return null;
        }

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        for (var i = 0; i < tiles.Count; i++)
        {
            var key = tiles[i];
            var firstCol = key.TileX * _grid.TileSize;
            var firstRow = key.TileY * _grid.TileSize;
            minX = Math.Min(minX, (firstCol - 0.5) * _grid.CellSize);
            minY = Math.Min(minY, (firstRow - 0.5) * _grid.CellSize);
            maxX = Math.Max(maxX, (firstCol + _grid.TileSize - 0.5) * _grid.CellSize);
            maxY = Math.Max(maxY, (firstRow + _grid.TileSize - 0.5) * _grid.CellSize);
        }

        var sw = SonarMercator.ToGeoPosition(minX, minY);
        var ne = SonarMercator.ToGeoPosition(maxX, maxY);
        return new BoundingBox(sw.Latitude, sw.Longitude, ne.Latitude, ne.Longitude);
    }

    private static float CombineUncertainty(float sonarUncertainty, double? waterLevelUncertainty)
    {
        if (waterLevelUncertainty is not { } wl || !double.IsFinite(wl) || wl < 0)
        {
            return sonarUncertainty;
        }

        if (float.IsNaN(sonarUncertainty))
        {
            return (float)wl;
        }

        return (float)Math.Sqrt((double)sonarUncertainty * sonarUncertainty + wl * wl);
    }
}
