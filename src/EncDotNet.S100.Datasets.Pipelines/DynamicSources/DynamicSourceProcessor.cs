using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Rendering.Scene;
using VectorGeometryType = EncDotNet.S100.Pipelines.Vector.GeometryType;

namespace EncDotNet.S100.Datasets.Pipelines.DynamicSources;

/// <summary>
/// An <see cref="IDatasetProcessor"/> over an <see cref="IDynamicFeatureSource"/>
/// and its <see cref="IDynamicFeaturePortrayal"/>, so a live source gets
/// everything a dataset gets: S-98 plane ordering, headless rendering, picks
/// and the pick contributors.
/// </summary>
/// <remarks>
/// <para>
/// Every call reads the source's current snapshot
/// (<see cref="IDynamicFeatureSource.CurrentFeatures"/>), and the source's
/// <see cref="IDynamicFeatureSource.Changed"/> is raised again as
/// <see cref="Changed"/>, so the map session draws the dataset again when the
/// source updates (<see cref="ILiveDatasetProcessor"/>).
/// </para>
/// <para>
/// The portrayal draws the features on one sub-layer, on the source's
/// <see cref="DynamicSourceMetadata.Plane"/> at its
/// <see cref="DynamicSourceMetadata.WithinPlanePriority"/>. A pick describes
/// a feature through the source's <see cref="IDynamicFeatureDescriber"/> when
/// it has one, and otherwise lists its motion and attributes.
/// </para>
/// <para>
/// Unless it's created with <c>ownsSource</c>, the processor doesn't own the
/// source: disposing it unsubscribes from the source and leaves the source
/// running. A processor built from a <see cref="SourceRegistration"/> owns
/// its source, and disposing it stops the source.
/// </para>
/// <para>
/// As an <see cref="IHostedDatasetProcessor"/>, the processor passes
/// <see cref="Start"/>, <see cref="IsActive"/> and <see cref="UpdateArea"/>
/// on to a source that implements <see cref="IStartableDynamicSource"/>,
/// <see cref="IPausableDynamicSource"/> or
/// <see cref="IAreaFilteredDynamicSource"/>, and ignores them otherwise.
/// </para>
/// </remarks>
public sealed class DynamicSourceProcessor :
    IDatasetProcessor,
    IVectorPortrayalSource,
    ILiveDatasetProcessor,
    IHostedDatasetProcessor,
    Catalog.ILoadedDatasetProjection,
    IDisposable
{
    private readonly IDynamicFeatureSource _source;
    private volatile IDynamicFeaturePortrayal _portrayal;
    private readonly IFormatProvider? _formatProvider;
    private readonly bool _ownsSource;
    private readonly TimeProvider _time;
    private long _lastUpdatedTicks;
    private readonly IReadOnlyList<IDisposable> _ownedResources;
    private bool _isActive = true;
    private bool _disposed;

    /// <summary>Creates a processor over <paramref name="source"/>.</summary>
    /// <param name="source">The live source.</param>
    /// <param name="portrayal">The portrayal that draws the source's features.</param>
    /// <param name="spec">
    /// The product the source reports as, such as <c>NDBC</c>; a name for a
    /// source that isn't an S-100 product.
    /// </param>
    /// <param name="formatProvider">The culture the source's describer formats values with; the current culture when <see langword="null"/>.</param>
    /// <param name="ownsSource">
    /// Whether disposing the processor disposes the source too, as it does
    /// for a processor built from a <see cref="SourceRegistration"/>.
    /// </param>
    /// <param name="timeProvider">The clock <see cref="LastUpdated"/> is read from; <see cref="TimeProvider.System"/> when <see langword="null"/>.</param>
    /// <param name="ownedResources">
    /// Other objects the processor disposes after the source, such as the
    /// <see cref="HttpClient"/> the source fetches with.
    /// </param>
    public DynamicSourceProcessor(
        IDynamicFeatureSource source,
        IDynamicFeaturePortrayal portrayal,
        SpecRef spec,
        IFormatProvider? formatProvider = null,
        bool ownsSource = false,
        IReadOnlyList<IDisposable>? ownedResources = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(portrayal);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Name);
        _source = source;
        _portrayal = portrayal;
        _formatProvider = formatProvider;
        _ownsSource = ownsSource;
        _ownedResources = ownedResources ?? [];
        _time = timeProvider ?? TimeProvider.System;
        if (source.CurrentFeatures.Count > 0)
            _lastUpdatedTicks = _time.GetUtcNow().UtcTicks;
        Spec = spec;
        _source.Changed += OnSourceChanged;
    }

    /// <summary>The source the processor reads.</summary>
    public IDynamicFeatureSource Source => _source;

    /// <summary>
    /// The portrayal that draws the source's features. Setting another one
    /// raises <see cref="Changed"/>, so the map draws the source again.
    /// </summary>
    public IDynamicFeaturePortrayal Portrayal
    {
        get => _portrayal;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_portrayal, value))
                return;
            _portrayal = value;
            Changed?.Invoke(this, DatasetChangedEventArgs.Empty);
        }
    }

    /// <summary>
    /// Whether the source's features depend on the time a map shows
    /// (<see cref="ITimeDependentDynamicSource"/>): a render with a
    /// <see cref="RenderContext.PortrayalTime"/> draws them at that time, so a
    /// host sets each map's portrayal time on this dataset.
    /// </summary>
    public bool IsTimeDependent => _source is ITimeDependentDynamicSource;

    /// <inheritdoc />
    public SpecRef Spec { get; }

    /// <inheritdoc />
    public DatasetMetadata Metadata => new()
    {
        Spec = Spec,
        Extent = Extent(_source.CurrentFeatures) is { } bounds
            ? new BoundingBox(bounds.MinLatitude, bounds.MinLongitude, bounds.MaxLatitude, bounds.MaxLongitude)
            : null,
        HorizontalCrsEpsg = 4326,
    };

    /// <inheritdoc />
    public event EventHandler<DatasetChangedEventArgs>? Changed;

    /// <inheritdoc />
    public FeatureInfo? GetFeatureInfo(string featureRef)
    {
        ArgumentNullException.ThrowIfNull(featureRef);
        foreach (var feature in _source.CurrentFeatures)
        {
            if (string.Equals(feature.Id, featureRef, StringComparison.Ordinal))
                return Describe(feature);
        }
        return null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The source's snapshot can change between a hit test and the pick that
    /// follows it, so an ordinal isn't stable: this returns
    /// <see langword="null"/>, and hosts fall back to
    /// <see cref="GetFeatureInfo(string)"/> with the hit's feature reference.
    /// </remarks>
    public FeatureInfo? GetFeatureInfoAt(int ordinal) => null;

    /// <inheritdoc />
    /// <remarks>
    /// A vessel with <see cref="DynamicFeature.VesselGeometry"/> is also hit
    /// anywhere inside its hull outline, as
    /// <see cref="VesselPortrayal"/> draws it when zoomed in, not only near
    /// its antenna. Such a hit is <see cref="FeatureGeometryHit.Inside"/> at
    /// distance 0.
    /// </remarks>
    public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters) =>
        HitTest(_source.CurrentFeatures, latitude, longitude, radiusMeters);

    // Hit-tests features, a vessel anywhere inside its hull outline too.
    private IReadOnlyList<FeatureGeometryHit> HitTest(
        IReadOnlyList<DynamicFeature> current, double latitude, double longitude, double radiusMeters)
    {
        var features = current.Select(f => new FeatureView(f, FeatureTypeOf(f))).ToList();
        var hits = FeatureHitTester.HitTest(features, latitude, longitude, radiusMeters);

        List<FeatureGeometryHit>? hullHits = null;
        var pick = new GeoPosition(latitude, longitude);
        for (var i = 0; i < current.Count; i++)
        {
            var feature = current[i];
            if (feature.GeometryType != VectorGeometryType.Point
                || feature.Coordinates.Count == 0
                || feature.VesselGeometry is not { } hull
                || !hull.Contains(pick, feature.Coordinates[0], VesselHeadingDegrees(feature)))
            {
                continue;
            }

            hullHits ??= [.. hits];
            hullHits.RemoveAll(hit => hit.Ordinal == i);
            hullHits.Add(new FeatureGeometryHit
            {
                FeatureRef = feature.Id,
                Ordinal = i,
                FeatureType = features[i].FeatureType,
                Primitive = S100GeometryType.Point,
                Inside = true,
                DistanceMeters = 0.0,
            });
        }

        if (hullHits is null)
            return hits;
        hullHits.Sort(static (a, b) => a.Ordinal.CompareTo(b.Ordinal));
        return hullHits;
    }

    /// <summary>The picks of one render: the features where it drew them (<see cref="VectorPortrayalResult.DrawnFeatures"/>).</summary>
    private sealed class DrawnFeatureInfo(
        DynamicSourceProcessor owner,
        IReadOnlyList<DynamicFeature> drawn,
        IDynamicFeaturePortrayal portrayal,
        double symbolScale) : IDrawnFeatureInfoSource
    {
        /// <inheritdoc />
        public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters) =>
            owner.HitTest(drawn, latitude, longitude, radiusMeters);

        /// <inheritdoc />
        public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters, double? metersPerPixel)
        {
            var hits = HitTestFeatures(latitude, longitude, radiusMeters);
            if (metersPerPixel is not { } scale || !double.IsFinite(scale) || scale <= 0)
                return hits;

            // A symbol's SVG millimetre, as ground metres at this zoom.
            var metersPerMillimetre = scale * symbolScale
                * SymbolSizeProfile.Screen.PointSymbolScale * SymbolSizeProfile.SvgPixelsPerMillimetre;
            var tolerance = double.IsFinite(radiusMeters) ? Math.Max(0.0, radiusMeters) / metersPerMillimetre : 0.0;
            var hitOrdinals = hits.Select(hit => hit.Ordinal).ToHashSet();
            List<FeatureGeometryHit>? glyphHits = null;
            for (var i = 0; i < drawn.Count; i++)
            {
                var feature = drawn[i];
                if (hitOrdinals.Contains(i)
                    || feature.GeometryType != VectorGeometryType.Point
                    || feature.Coordinates.Count == 0
                    || !portrayal.CanPortray(feature)
                    || portrayal.GetPickArea(feature) is not { } area)
                {
                    continue;
                }

                var (east, north) = OffsetMeters(feature.Coordinates[0], latitude, longitude);
                if (area.DistanceFromStem(east / metersPerMillimetre, north / metersPerMillimetre) > area.RadiusMillimetres + tolerance)
                    continue;

                (glyphHits ??= [.. hits]).Add(new FeatureGeometryHit
                {
                    FeatureRef = feature.Id,
                    Ordinal = i,
                    FeatureType = owner.FeatureTypeOf(feature),
                    Primitive = S100GeometryType.Point,
                    Inside = false,
                    DistanceMeters = Math.Sqrt((east * east) + (north * north)),
                });
            }

            if (glyphHits is null)
                return hits;
            glyphHits.Sort(static (a, b) => a.Ordinal.CompareTo(b.Ordinal));
            return glyphHits;
        }

        // The pick's offset from a position. A glyph is a few pixels, so a
        // local flat-earth approximation is enough.
        private static (double East, double North) OffsetMeters(GeoPosition from, double latitude, double longitude)
        {
            const double metersPerDegree = 6_378_137.0 * Math.PI / 180.0;
            var degreesEast = Math.IEEERemainder(longitude - from.Longitude, 360.0);
            return (
                degreesEast * metersPerDegree * Math.Cos(latitude * Math.PI / 180.0),
                (latitude - from.Latitude) * metersPerDegree);
        }

        /// <inheritdoc />
        public FeatureInfo? GetFeatureInfo(string featureRef)
        {
            ArgumentNullException.ThrowIfNull(featureRef);
            foreach (var feature in drawn)
            {
                if (string.Equals(feature.Id, featureRef, StringComparison.Ordinal))
                    return owner.Describe(feature);
            }
            return null;
        }

        /// <inheritdoc />
        public FeatureInfo? GetFeatureInfoAt(int ordinal) =>
            ordinal >= 0 && ordinal < drawn.Count ? owner.Describe(drawn[ordinal]) : null;

        /// <inheritdoc />
        public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal) => null;
    }

    // The heading VesselPortrayal turns the outline to.
    private static double VesselHeadingDegrees(DynamicFeature feature) =>
        (feature.Motion?.Heading ?? feature.Motion?.CourseOverGround)?.TotalDegrees ?? 0.0;

    /// <summary>
    /// Hit-tests the features as a map at <paramref name="time"/> draws them,
    /// as <see cref="HitTestFeatures(double, double, double)"/> does: a source
    /// whose values depend on the time (<see cref="ITimeDependentDynamicSource"/>)
    /// draws each feature where it is at that time, such as an AIS vessel
    /// where it is estimated to be, not where it last reported.
    /// </summary>
    /// <param name="latitude">Pick latitude in WGS-84 degrees.</param>
    /// <param name="longitude">Pick longitude in WGS-84 degrees.</param>
    /// <param name="radiusMeters">Search tolerance in metres.</param>
    /// <param name="time">The map's time, or <see langword="null"/> for the source's current features.</param>
    /// <returns>Each feature hit, as an S-100 feature at that time, with its hit.</returns>
    public IReadOnlyList<(IS100Feature Feature, FeatureGeometryHit Hit)> HitTestFeaturesAt(
        double latitude, double longitude, double radiusMeters, DateTimeOffset? time)
    {
        var features = time is { } at && _source is ITimeDependentDynamicSource timed
            ? timed.FeaturesAt(at, mapId: null)
            : _source.CurrentFeatures;
        return [.. HitTest(features, latitude, longitude, radiusMeters)
            .Select(hit => ((IS100Feature)new FeatureView(features[hit.Ordinal], FeatureTypeOf(features[hit.Ordinal])), hit))];
    }

    /// <summary>
    /// The source's current features as S-100 features, for a host's queries
    /// (data source design note D9): a snapshot taken when called.
    /// </summary>
    public IReadOnlyList<IS100Feature> CurrentFeatures() =>
        [.. _source.CurrentFeatures.Select(f => new FeatureView(f, FeatureTypeOf(f)))];

    /// <inheritdoc />
    /// <remarks>
    /// A <see cref="Catalog.LiveSourceDatasetData"/> holding the processor, so a
    /// catalog entry reads the source's current features on each query.
    /// </remarks>
    public Catalog.LoadedDatasetData CreateLoadedData() => new Catalog.LiveSourceDatasetData(this);

    /// <inheritdoc />
    public IEnumerable<FeatureSummary> EnumerateFeatures()
    {
        var features = _source.CurrentFeatures;
        for (var i = 0; i < features.Count; i++)
        {
            yield return new FeatureSummary
            {
                FeatureRef = features[i].Id,
                Ordinal = i,
                FeatureType = FeatureTypeOf(features[i]),
            };
        }
    }

    /// <inheritdoc />
    public Task<VectorPortrayalResult> BuildVectorPortrayalAsync(
        RenderContext? context = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // A source whose values depend on the time draws at the map's own
        // time, so two maps at two times each draw theirs (S-98 §12.8.1),
        // and in the map's own view, so a map showing another area draws
        // its own features (#1836).
        var features = context?.PortrayalTime is { } time && _source is ITimeDependentDynamicSource timed
            ? timed.FeaturesAt(time.Start, context.MapId)
            : _source.CurrentFeatures;
        var portrayal = _portrayal;
        var instructions = new List<DrawingInstruction>();
        foreach (var feature in features)
        {
            if (portrayal.CanPortray(feature))
                instructions.AddRange(portrayal.Portray(feature));
        }

        var metadata = _source.Metadata;
        return Task.FromResult(new VectorPortrayalResult
        {
            SubLayers =
            [
                new VectorSubLayer
                {
                    LayerKey = _source.Id,
                    LayerName = metadata.DisplayName,
                    Instructions = instructions,
                    Plane = metadata.Plane,
                    WithinPlanePriority = metadata.WithinPlanePriority,
                    SourceFeatureType = _source.Id,
                },
            ],
            Palette = portrayal.Palette.GetColorPalette(context?.Palette ?? PaletteType.Day),
            GeometryProvider = new DynamicFeatureGeometryProvider(features),
            // Picks hit the features where this render drew them: a source
            // that depends on the time draws each vessel where it is estimated
            // to be at the map's time, not at its last report.
            DrawnFeatures = new DrawnFeatureInfo(this, features, portrayal, context?.SymbolScale ?? 1.0),
            Product = Spec.Name,
            Spec = Spec,
            SourceDatasetId = _source.Id,
            Summary = new PortrayalSummary { FeatureCount = features.Count },
            SymbolScale = context?.SymbolScale ?? 1.0,
            TextScale = context?.TextScale ?? 1.0,
            SymbolProvider = portrayal.SymbolProvider,
            LayerNames = [_source.Id],
            GeographicExtent = Extent(features),
            PreferLiveDrawing = true,
        });
    }

    /// <inheritdoc />
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_source is IStartableDynamicSource startable)
            startable.Start();
    }

    /// <inheritdoc />
    /// <remarks>Defaults to <see langword="true"/>. A source that can't pause keeps working.</remarks>
    public bool IsActive
    {
        get => _source is IPausableDynamicSource pausable ? pausable.IsActive : _isActive;
        set
        {
            _isActive = value;
            if (_source is IPausableDynamicSource pausable)
                pausable.IsActive = value;
        }
    }

    /// <inheritdoc />
    public void UpdateArea(GeographicBounds? area)
    {
        if (_source is not IAreaFilteredDynamicSource filtered)
            return;
        filtered.UpdateArea(area is { } a ? ToBoundingBox(a) : null);
    }

    /// <inheritdoc />
    public void UpdateAreas(IReadOnlyList<GeographicBounds> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        if (areas.Count == 0)
            throw new ArgumentException("Give at least one area.", nameof(areas));
        if (_source is IMultiAreaDynamicSource multiple)
            multiple.UpdateAreas([.. areas.Select(ToBoundingBox)]);
        else
            UpdateArea(areas[0]);
    }

    /// <inheritdoc />
    public void UpdatePinnedMmsis(IReadOnlyCollection<uint> mmsis)
    {
        ArgumentNullException.ThrowIfNull(mmsis);
        if (_source is IPinnedTargetsDynamicSource pinned)
            pinned.UpdatePinnedMmsis(mmsis);
    }

    private static BoundingBox ToBoundingBox(GeographicBounds bounds) => new(
        southLatitude: bounds.MinLatitude,
        westLongitude: bounds.MinLongitude,
        northLatitude: bounds.MaxLatitude,
        eastLongitude: bounds.MaxLongitude);

    /// <summary>
    /// Stops listening to the source. A source the processor owns is disposed
    /// in the background; use <see cref="DisposeAsync"/> to wait for it.
    /// </summary>
    public void Dispose()
    {
        if (!Unsubscribe())
            return;
        if (_ownsSource && _source is IAsyncDisposable asyncDisposable and not IDisposable)
        {
            _ = DisposeOwnedInBackgroundAsync(asyncDisposable);
            return;
        }
        DisposeOwnedSync();
    }

    /// <summary>Stops listening to the source, and disposes it when the processor owns it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (!Unsubscribe())
            return;
        if (_ownsSource)
        {
            if (_source is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else if (_source is IDisposable disposable)
                disposable.Dispose();
        }
        foreach (var resource in _ownedResources)
            resource.Dispose();
    }

    private bool Unsubscribe()
    {
        if (_disposed)
            return false;
        _disposed = true;
        _source.Changed -= OnSourceChanged;
        return true;
    }

    private void DisposeOwnedSync()
    {
        if (_ownsSource && _source is IDisposable disposable)
            disposable.Dispose();
        foreach (var resource in _ownedResources)
            resource.Dispose();
    }

    private async Task DisposeOwnedInBackgroundAsync(IAsyncDisposable source)
    {
        try
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Already gone.
        }
        finally
        {
            foreach (var resource in _ownedResources)
                resource.Dispose();
        }
    }

    /// <inheritdoc />
    /// <remarks>When the source last raised a change, or had features when the processor was created.</remarks>
    public DateTimeOffset? LastUpdated => Volatile.Read(ref _lastUpdatedTicks) is var ticks and not 0
        ? new DateTimeOffset(ticks, TimeSpan.Zero)
        : null;

    /// <inheritdoc />
    public Exception? LastError => (_source as IDynamicSourceHealth)?.LastError;

    private void OnSourceChanged(object? sender, DynamicFeaturesChanged e)
    {
        Volatile.Write(ref _lastUpdatedTicks, _time.GetUtcNow().UtcTicks);
        RaiseChanged(e);
    }

    private void RaiseChanged(DynamicFeaturesChanged e) =>
        Changed?.Invoke(this, e.Kind == DynamicSourceChangeKind.Reset || e.ChangedIds.Count == 0
            ? DatasetChangedEventArgs.Empty
            : new DatasetChangedEventArgs { FeatureRefs = e.ChangedIds });

    private FeatureInfo Describe(DynamicFeature feature) => Describe(_source, feature, _formatProvider);

    /// <summary>
    /// The pick report description of one of <paramref name="source"/>'s
    /// features, as its processor gives it: the source's own description when
    /// it is an <see cref="IDynamicFeatureDescriber"/>, else its motion and
    /// attributes; a vessel gets a <see cref="VesselSection"/>. For a host that
    /// draws a source without a processor, such as SoundCharts' own-ship.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="feature">One of its features.</param>
    /// <param name="formatProvider">The culture to format with; <see langword="null"/> for the current culture.</param>
    public static FeatureInfo Describe(IDynamicFeatureSource source, DynamicFeature feature, IFormatProvider? formatProvider = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(feature);
        var featureType = feature.Kind ?? source.Id;
        var view = new FeatureView(feature, featureType);
        if (source is IDynamicFeatureDescriber describer
            && describer.Describe(feature, formatProvider ?? CultureInfo.CurrentCulture) is { } description)
        {
            return new FeatureInfo
            {
                FeatureRef = feature.Id,
                FeatureType = featureType,
                FeatureTypeName = description.Title,
                FeatureTypeNameText = description.LocalizableTitle,
                Attributes = [.. description.Properties.Select((p, i) => new PickAttribute
                {
                    Code = string.Create(CultureInfo.InvariantCulture, $"property{i}"),
                    Name = p.Label,
                    NameText = p.LocalizableLabel,
                    RawValue = p.Value,
                    ValueText = p.LocalizableValue,
                })],
                Geometry = view.GeometryType,
                Sections = VesselSectionOf(feature) is { } described ? [described, .. description.Sections] : description.Sections,
            };
        }

        // P5: a vessel's motion and size are a section, not rows.
        var vessel = VesselSectionOf(feature);
        var rows = new List<PickAttribute>();
        if (vessel is null && feature.Motion is { } motion)
        {
            if (motion.CourseOverGround is { } cog)
                rows.Add(Row("courseOverGround", "Live_CourseOverGround", FormattableString.Invariant($"{cog.TotalDegrees:0.#}°")));
            if (motion.Heading is { } heading)
                rows.Add(Row("heading", "Live_Heading", FormattableString.Invariant($"{heading.TotalDegrees:0.#}°")));
            if (motion.SpeedOverGround is { } sog)
                rows.Add(Row("speedOverGround", "Live_SpeedOverGround", FormattableString.Invariant($"{sog.TotalKnots:0.#} kn")));
        }
        foreach (var attribute in view.Attributes)
            rows.Add(new PickAttribute { Code = attribute.Code, RawValue = attribute.Value ?? string.Empty });
        rows.Add(Row("lastUpdated", "Live_LastUpdated", feature.LastUpdated.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture)));

        return new FeatureInfo
        {
            FeatureRef = feature.Id,
            FeatureType = featureType,
            FeatureTypeName = source.Metadata.DisplayName,
            Attributes = rows,
            Geometry = view.GeometryType,
            Sections = vessel is null ? [] : [vessel],
        };

        static PickAttribute Row(string code, string nameKey, string value) =>
            new() { Code = code, NameText = PickText.Of(nameKey), RawValue = value };
    }

    private string FeatureTypeOf(DynamicFeature feature) => feature.Kind ?? _source.Id;

    /// <summary>
    /// The vessel section of a feature that is a vessel: one with a hull
    /// (<see cref="DynamicFeature.VesselGeometry"/>) or an MMSI. A feature that
    /// only moves, such as a drifting buoy, isn't one.
    /// </summary>
    internal static VesselSection? VesselSectionOf(DynamicFeature feature)
    {
        var mmsi = feature.Attributes.TryGetValue("mmsi", out var m) && m is not null
            ? Convert.ToString(m, CultureInfo.InvariantCulture)
            : null;
        if (feature.VesselGeometry is null && string.IsNullOrWhiteSpace(mmsi))
            return null;
        var name = feature.Attributes.TryGetValue("vesselName", out var n) && n is not null
            ? Convert.ToString(n, CultureInfo.InvariantCulture)?.Trim()
            : null;
        return new VesselSection(
            string.IsNullOrEmpty(name) ? null : name,
            string.IsNullOrWhiteSpace(mmsi) ? null : mmsi,
            feature.Motion?.CourseOverGround?.TotalDegrees,
            feature.Motion?.Heading?.TotalDegrees,
            feature.Motion?.SpeedOverGround?.TotalKnots,
            feature.VesselGeometry is { LengthMetres: > 0 } g ? g.LengthMetres : null,
            feature.VesselGeometry is { BeamMetres: > 0 } b ? b.BeamMetres : null);
    }

    private static GeographicBounds? Extent(IReadOnlyList<DynamicFeature> features)
    {
        double minLat = double.PositiveInfinity, minLon = double.PositiveInfinity;
        double maxLat = double.NegativeInfinity, maxLon = double.NegativeInfinity;
        foreach (var feature in features)
        {
            foreach (var (latitude, longitude) in feature.Coordinates)
            {
                minLat = Math.Min(minLat, latitude);
                maxLat = Math.Max(maxLat, latitude);
                minLon = Math.Min(minLon, longitude);
                maxLon = Math.Max(maxLon, longitude);
            }
        }
        return double.IsInfinity(minLat) ? null : new GeographicBounds(minLon, minLat, maxLon, maxLat);
    }

    // A dynamic feature as an IS100Feature, for the shared hit tester.
    private sealed class FeatureView(DynamicFeature feature, string featureType) : IS100Feature
    {
        public string Id => feature.Id;

        public string FeatureType => featureType;

        public S100GeometryType GeometryType => feature.GeometryType switch
        {
            VectorGeometryType.Point => S100GeometryType.Point,
            VectorGeometryType.Curve => S100GeometryType.Curve,
            VectorGeometryType.Surface => S100GeometryType.Surface,
            _ => S100GeometryType.None,
        };

        public IReadOnlyList<GeoPosition> Points =>
            feature.GeometryType == VectorGeometryType.Point ? feature.Coordinates : [];

        public IReadOnlyList<IReadOnlyList<GeoPosition>> Curves =>
            feature.GeometryType == VectorGeometryType.Curve ? [feature.Coordinates] : [];

        public IReadOnlyList<GeoPosition> ExteriorRing =>
            feature.GeometryType == VectorGeometryType.Surface ? feature.Coordinates : [];

        public IReadOnlyList<IReadOnlyList<GeoPosition>> InteriorRings => [];

        public S100AttributeSet Attributes { get; } = S100AttributeSet.FromValues(feature.Attributes
            .Where(a => a.Value is not null)
            .Select(a => KeyValuePair.Create(
                a.Key,
                Convert.ToString(a.Value, CultureInfo.InvariantCulture) ?? string.Empty)));
    }
}
