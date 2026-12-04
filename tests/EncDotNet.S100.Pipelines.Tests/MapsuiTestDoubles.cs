using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>Identity CRS factory for tests that need no reprojection.</summary>
internal sealed class IdentityCrsTransformFactory : ICrsTransformFactory
{
    public ICrsTransform Create(string sourceCrs, string targetCrs) =>
        IdentityCrsTransform.Instance;
}

/// <summary>
/// Awaitable that stays pending until <c>cancellationToken</c> is cancelled,
/// then resumes its awaiter synchronously on the cancelling thread. It
/// completes <c>parked</c> only once the awaiter is attached, so a test knows
/// that a later cancellation resumes the parked code inline. Callers further
/// up the chain may still resume asynchronously (for example through a
/// <c>Task.Run</c> unwrap proxy that is not yet attached).
/// </summary>
internal readonly struct ParkUntilCancelled(
    CancellationToken cancellationToken,
    TaskCompletionSource parked) : INotifyCompletion
{
    public ParkUntilCancelled GetAwaiter() => this;

    public bool IsCompleted => false;

    public void OnCompleted(Action continuation)
    {
        cancellationToken.Register(continuation);
        parked.TrySetResult();
    }

    public void GetResult() => cancellationToken.ThrowIfCancellationRequested();
}

/// <summary>
/// Configurable dataset processor test double: renders one or more vector
/// sub-layers, can be made time-aware, can throw on render, and counts
/// disposals. Shared by the reusable-session and AddS100 facade tests.
/// </summary>
internal class StubProcessor :
    IDatasetProcessor,
    ITimeAwareDatasetProcessor,
    IVectorPortrayalSource,
    IDisposable
{
    private int _disposeCount;

    public StubProcessor(string datasetId)
    {
        DatasetId = datasetId;
    }

    public string DatasetId { get; }

    public int Version { get; set; } = 1;

    public IReadOnlyList<DateTime> AvailableTimes { get; set; } = [];

    public DateTime? IssueTime { get; set; }

    public DateTime? NextIssueTime { get; set; }

    private TimeSemantics? _timeSemantics;

    private DatasetForecastRun? _forecastRun;

    private bool _forecastRunSet;

    /// <summary>
    /// The time semantics; unless set, the real processor's for
    /// <see cref="ProductSpec"/> (S-104 and S-411 hold, others snap to the nearest step).
    /// </summary>
    public TimeSemantics TimeSemantics
    {
        get => _timeSemantics ?? ProductSpec switch
        {
            "S-104" => S104DatasetProcessor.WaterLevelTimeSemantics,
            "S-411" => S411DatasetProcessor.SeaIceTimeSemantics,
            _ => TimeSemantics.Default,
        };
        set => _timeSemantics = value;
    }

    /// <summary>The forecast run; unless set, an S-111 run for an S-111 stub, as the real processor reports.</summary>
    public DatasetForecastRun? ForecastRun
    {
        get => _forecastRunSet ? _forecastRun : ProductSpec == "S-111" ? new DatasetForecastRun("S-111") : null;
        set
        {
            _forecastRun = value;
            _forecastRunSet = true;
        }
    }

    public RenderContext? LastContext { get; private set; }

    public int RenderCount { get; private set; }

    public bool ThrowOnRender { get; set; }

    public int SubLayerCount { get; set; } = 1;

    public int? CellMinimumDisplayScale { get; set; }

    public int? CellCompilationScale { get; set; }

    public int? CellOptimumDisplayScale { get; set; }

    public int? CellOverlapCutoffScale { get; set; }

    public IReadOnlyList<CoverageArea> CoverageAreas { get; set; } = [];

    /// <summary>
    /// When set, flows to the portrayal result's
    /// <c>GeographicExtent</c> so the rendered entry gets a controllable
    /// Web-Mercator extent (used to exercise viewport-gated refresh).
    /// </summary>
    public GeographicBounds? GeographicExtent { get; set; }

    public TimeSpan Delay { get; set; }

    /// <summary>
    /// When set, a render that starts blocks until
    /// <see cref="ReleaseDelayedRender"/> completes or the render is
    /// cancelled. Unlike <see cref="Delay"/> there is no timer, so a test the
    /// runner holds up can't find the render already finished (#1684).
    /// </summary>
    public bool HoldUntilReleased { get; set; }

    public TaskCompletionSource? RenderStarted { get; set; }

    public TaskCompletionSource ReleaseDelayedRender { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// When set, awaited at the start of every render with the render's
    /// cancellation token, so a test can control how the render blocks.
    /// </summary>
    public Func<CancellationToken, Task>? RenderHook { get; set; }

    public string ProductSpec { get; set; } = "S-101";

    public string? FeatureType { get; set; }

    /// <summary>
    /// When set, gives each render's <see cref="VectorPortrayalResult.DrawnFeatures"/>
    /// from the render's number (1 for the first render).
    /// </summary>
    public Func<int, IDrawnFeatureInfoSource?>? DrawnFeatures { get; set; }

    /// <summary>The portrayal result's content scope, which keys its tile disk namespace; null for none.</summary>
    public string? ContentScope { get; set; }

    public S98DisplayPlane Plane { get; set; } = S98DisplayPlane.BaseChartUnder;

    public int DisposeCount => Volatile.Read(ref _disposeCount);

    public SpecRef Spec =>
        new(ProductSpec, new SpecVersion(1, 0, 0));

    /// <summary>Configurable geographic hits returned by <see cref="HitTestFeatures"/>.</summary>
    public IReadOnlyList<FeatureGeometryHit> Hits { get; set; } = [];

    /// <summary>When set, returned by <see cref="GetCoverageInfo"/> (coverage stub).</summary>
    public FeatureInfo? CoverageInfo { get; set; }

    /// <summary>
    /// When set, returned by <see cref="GetFeatureGeometryAt"/> for any in-range
    /// hit ordinal (pick-geometry stub).
    /// </summary>
    public S100FeatureGeometry? FeatureGeometry { get; set; }

    public FeatureInfo? GetFeatureInfo(string featureRef) => null;

    public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal) =>
        Hits.Any(h => h.Ordinal == ordinal) ? FeatureGeometry : null;

    /// <summary>
    /// When set, <see cref="HitTestFeatures"/> returns <see cref="Hits"/> only
    /// for longitudes it accepts (and nothing otherwise).
    /// </summary>
    public Func<double, bool>? HitsAtLongitude { get; set; }

    /// <summary>The raw extent reported through <see cref="Metadata"/>.</summary>
    public BoundingBox? Extent { get; set; }

    public DatasetMetadata Metadata => new() { Spec = Spec, Extent = Extent };

    public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(
        double latitude, double longitude, double radiusMeters) =>
        HitsAtLongitude is null || HitsAtLongitude(longitude) ? Hits : [];

    public FeatureInfo? GetFeatureInfoAt(int ordinal)
    {
        var hit = Hits.FirstOrDefault(h => h.Ordinal == ordinal);
        return hit is null
            ? null
            : new FeatureInfo
            {
                FeatureRef = hit.FeatureRef,
                FeatureType = hit.FeatureType,
                Attributes = [],
            };
    }

    public FeatureInfo? GetCoverageInfo(double latitude, double longitude, DateTime? time) =>
        CoverageInfo;

    public async Task<VectorPortrayalResult> BuildVectorPortrayalAsync(
        RenderContext? context = null,
        CancellationToken cancellationToken = default)
    {
        LastContext = context;
        RenderCount++;
        if (ThrowOnRender)
            throw new InvalidOperationException("Render failed.");
        var version = Version;
        var delay = Delay;
        var hold = HoldUntilReleased;
        RenderStarted?.TrySetResult();
        if (RenderHook is { } hook)
            await hook(cancellationToken);
        if (hold)
        {
            await ReleaseDelayedRender.Task.WaitAsync(cancellationToken);
        }
        else if (delay > TimeSpan.Zero)
        {
            await Task.WhenAny(
                Task.Delay(delay, cancellationToken),
                ReleaseDelayedRender.Task);
            cancellationToken.ThrowIfCancellationRequested();
        }

        var subLayers = Enumerable.Range(0, SubLayerCount)
            .Select(index => new VectorSubLayer
            {
                LayerKey = $"layer-{index}",
                LayerName = SubLayerCount == 1
                    ? $"{DatasetId}-v{version}"
                    : $"{DatasetId}-{index}-v{version}",
                Instructions =
                [
                    new AreaInstruction
                    {
                        FeatureReference = $"{index + 1}",
                        FillColor = "TEST_FILL",
                    },
                ],
                Plane = Plane,
            })
            .ToArray();
        return new VectorPortrayalResult
        {
            SubLayers = subLayers,
            Palette = new ColorPalette(
                "Test",
                new Dictionary<string, string>
                {
                    ["TEST_FILL"] = "#336699",
                }),
            GeometryProvider = new StubGeometryProvider(),
            Product = ProductSpec,
            Spec = Spec,
            SourceDatasetId = DatasetId,
            Info = DatasetId,
            LayerNames = subLayers.Select(layer => layer.LayerKey).ToArray(),
            FeatureTags = FeatureType is null
                ? null
                : new Dictionary<long, VectorFeatureTag>
                {
                    [1] = new(FeatureType, null),
                },
            CellMinimumDisplayScale = CellMinimumDisplayScale,
            CellCompilationScale = CellCompilationScale,
            CellOptimumDisplayScale = CellOptimumDisplayScale,
            CellOverlapCutoffScale = CellOverlapCutoffScale,
            CoverageAreas = CoverageAreas,
            GeographicExtent = GeographicExtent,
            ContentScope = ContentScope,
            DrawnFeatures = DrawnFeatures?.Invoke(RenderCount),
        };
    }

    public void Dispose() => Interlocked.Increment(ref _disposeCount);
}

/// <summary>Supplies a fixed unit-square surface geometry for stub features.</summary>
internal sealed class StubGeometryProvider : IFeatureGeometryProvider
{
    public FeatureGeometry? GetGeometry(string featureReference) =>
        new()
        {
            Type = GeometryType.Surface,
            Coordinates =
            [
                new GeoPosition(0, 0),
                new GeoPosition(0, 1),
                new GeoPosition(1, 1),
                new GeoPosition(1, 0),
                new GeoPosition(0, 0),
            ],
        };
}

/// <summary>A <see cref="StubProcessor"/> whose portrayal follows <see cref="RenderContext.DepthAdjustment"/>.</summary>
internal sealed class DepthAdjustableStubProcessor(string datasetId) : StubProcessor(datasetId), IDepthAdjustableProcessor
{
}
