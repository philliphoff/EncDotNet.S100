using System.Diagnostics;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Styles;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

public sealed class MapsuiDynamicCoverageTests
{
    private static readonly GeoPosition PugetSound = new(47.6100, -122.3500);
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 15, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DirtyTileRepaint_OnlyRepaintsTouchedTilesAndPreservesUnchangedTiles()
    {
        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 16 },
        });
        using var layer = new MapsuiDynamicCoverageLayer(source);

        // First ping north of origin populates tile set A.
        var batch1 = source.IngestPing(new SonarPing(
            "bow",
            new SonarVesselPose(PugetSound, Angle.FromDegrees(0), BaseTime),
            new SonarTransducerOffsets(),
            60.0,
            60.0,
            [new SonarBeamReturn(10.0, 0.0, 12.0f)]));
        var repainted1 = layer.ApplyUpdates(batch1.DirtyTiles, batch1.EvictedTiles);
        Assert.Equal(1, repainted1);
        Assert.Equal(1, layer.CachedTileCount);

        // Second ping 100 m east populates a distinct tile B without touching tile A.
        var eastPos = GeodesicHelper.DirectProblem(PugetSound.Latitude, PugetSound.Longitude, 90.0, 100.0);
        var batch2 = source.IngestPing(new SonarPing(
            "bow",
            new SonarVesselPose(eastPos, Angle.FromDegrees(0), BaseTime.AddSeconds(1)),
            new SonarTransducerOffsets(),
            60.0,
            60.0,
            [new SonarBeamReturn(10.0, 0.0, 14.0f)]));
        var repainted2 = layer.ApplyUpdates(batch2.DirtyTiles, batch2.EvictedTiles);

        Assert.Equal(1, repainted2);
        Assert.Equal(2, layer.CachedTileCount);
        Assert.Equal(2, layer.TileRepaintCount);

        // Applying the same unchanged dirty key again is a no-op because the revision matches.
        var repaintedAgain = layer.ApplyUpdates(batch2.DirtyTiles, []);
        Assert.Equal(0, repaintedAgain);
        Assert.Equal(2, layer.TileRepaintCount);
    }

    [Fact]
    public void UpdateRenderOptions_SwitchesPaletteAndTracesLocalizedSafetyContours()
    {
        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 64 },
        });

        // Build a dense depth ramp across 4 m .. 16 m so every 2 m Mercator cell is populated
        // and the 10 m safety contour crosses cleanly inside a tile.
        var returns = new List<SonarBeamReturn>();
        for (var fwd = 2.0; fwd <= 40.0; fwd += 0.5)
        {
            for (var stbd = -16.0; stbd <= 16.0; stbd += 0.5)
            {
                var depth = (float)(4.0 + ((fwd - 2.0) / 38.0) * 12.0);
                returns.Add(new SonarBeamReturn(fwd, stbd, depth));
            }
        }

        source.IngestPing(new SonarPing(
            "bow",
            new SonarVesselPose(PugetSound, Angle.FromDegrees(0), BaseTime),
            new SonarTransducerOffsets(),
            40.0,
            90.0,
            returns));

        var dayOptions = new DynamicCoverageRenderOptions
        {
            ColorScheme = DynamicCoverageColorSchemes.CreateBathymetryScheme(MarinerSettings.Default, PaletteType.Day),
            Palette = PaletteType.Day,
            ReliefShading = ReliefShading.Default,
            SafetyContourMetres = 10.0,
            DrawSwathBoundary = true,
        };

        using var layer = new MapsuiDynamicCoverageLayer(source, dayOptions);
        layer.ApplyUpdates(source.ActiveTileKeys, []);

        var dayFeatures = layer.Features.ToList();
        var dayRaster = Assert.IsType<RasterFeature>(dayFeatures.First(f => f is RasterFeature));
        var dayImage = Assert.IsType<SmoothRasterStyle>(dayRaster.Styles.Single()).Image;
        var daySample = SampleNonTransparentPixel(dayImage);
        Assert.True(daySample.Alpha > 0);
        // Localized 10 m safety contour isoline(s) should be traced as GeometryFeature LineStrings.
        Assert.Contains(dayFeatures, f => f is GeometryFeature);

        // Switch to Night palette without re-ingesting pings.
        layer.UpdateRenderOptions(new DynamicCoverageRenderOptions
        {
            ColorScheme = DynamicCoverageColorSchemes.CreateBathymetryScheme(MarinerSettings.Default, PaletteType.Night),
            Palette = PaletteType.Night,
            SafetyContourMetres = 10.0,
            DrawSwathBoundary = false,
        });

        var nightRaster = Assert.IsType<RasterFeature>(layer.Features.First(f => f is RasterFeature));
        var nightImage = Assert.IsType<SmoothRasterStyle>(nightRaster.Styles.Single()).Image;
        var nightSample = SampleNonTransparentPixel(nightImage);
        Assert.True(nightSample.Alpha > 0);
        Assert.NotEqual(daySample, nightSample);
    }

    [Fact]
    public void ChartDifferenceMode_HighlightsShoalAnomaliesWithDistinctColourAndDiagonalHatch()
    {
        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 32 },
        });

        // Fill a 20×20 m patch at 7.0 m observed depth where chart reference is 12.0 m (Δ = -5.0 m severe shoal anomaly).
        var returns = new List<SonarBeamReturn>();
        for (var fwd = 4.0; fwd <= 24.0; fwd += 1.0)
        {
            for (var stbd = -10.0; stbd <= 10.0; stbd += 1.0)
            {
                returns.Add(new SonarBeamReturn(fwd, stbd, 7.0f));
            }
        }

        source.IngestPing(new SonarPing(
            "bow",
            new SonarVesselPose(PugetSound, Angle.FromDegrees(0), BaseTime),
            new SonarTransducerOffsets(),
            30.0,
            90.0,
            returns));

        using var layer = new MapsuiDynamicCoverageLayer(source, new DynamicCoverageRenderOptions
        {
            Mode = DynamicCoverageRenderMode.ChartDifference,
            ReferenceDepthProvider = _ => 12.0f,
            AnomalyThresholdMetres = 0.5f,
            DrawSwathBoundary = false,
        });

        layer.ApplyUpdates(source.ActiveTileKeys, []);
        var raster = Assert.IsType<RasterFeature>(layer.Features.First(f => f is RasterFeature));
        var image = Assert.IsType<SmoothRasterStyle>(raster.Styles.Single()).Image;

        var colors = CollectDistinctNonTransparentColors(image);
        // Shoal anomaly cells must emit both the crimson fill AND the darker diagonal hatch colour (non-colour cue).
        Assert.True(colors.Count >= 2, $"Expected distinct anomaly fill + diagonal hatch colours, found {colors.Count}.");
        Assert.Contains(colors, c => c.Red > c.Blue && c.Red > c.Green);
    }

    [Fact]
    public async Task S98PlanePlacement_DrawsAboveStaticS102BelowBaseChartOverAndDoesNotSuppressS101()
    {
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = new MapsuiDatasetLayerSession(
            new MapsuiLayerBands(map),
            owner,
            new MapsuiDatasetRenderer(new IdentityCrsTransformFactory()),
            new InteroperabilityAuthorityProvider(new InteroperabilityAuthority()));

        // Register S-101 BaseChartUnder (DepthArea) and BaseChartOver (BeaconLateral),
        // plus a static S-102 layer on Bathymetry (priority 0) in a second check below.
        var encUnderId = new MapDatasetId("enc-s101-under");
        var encUnderProcessor = new StubProcessor(encUnderId.Value)
        {
            ProductSpec = "S-101",
            Plane = S98DisplayPlane.BaseChartUnder,
            FeatureType = "DepthArea",
        };
        Assert.True(owner.TryRegister(encUnderId, encUnderProcessor));
        session.SetDataset(CreateTestDataset(encUnderId, "S-101"));
        await session.RenderAsync(encUnderId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var encOverId = new MapDatasetId("enc-s101-over");
        var encOverProcessor = new StubProcessor(encOverId.Value)
        {
            ProductSpec = "S-101",
            Plane = S98DisplayPlane.BaseChartOver,
            FeatureType = "BeaconLateral",
        };
        Assert.True(owner.TryRegister(encOverId, encOverProcessor));
        session.SetDataset(CreateTestDataset(encOverId, "S-101"));
        await session.RenderAsync(encOverId, MapPresentationState.Default, TestContext.Current.CancellationToken);

        // Attach a live forward sonar dynamic coverage via MapsuiDynamicCoverageHost targeting the session.
        using var sonarSource = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 32 },
        });
        using var coverageHost = new MapsuiDynamicCoverageHost(
            (IS100DynamicCoveragePlaneHost)session,
            coalesceWindow: TimeSpan.Zero);
        using var reg = coverageHost.Register(sonarSource);

        var sonarLayer = coverageHost.GetLayer(sonarSource.Id);
        Assert.NotNull(sonarLayer);

        // Verify S-98 plane order: BaseChartUnder -> Live Sonar (Bathymetry) -> BaseChartOver.
        var stackEntries = session.GetLayerStackEntries();
        var underIndex = IndexOfLayer(stackEntries, entry => entry.SourceDatasetId == encUnderId.Value);
        var sonarIndex = IndexOfLayer(stackEntries, entry => ReferenceEquals(entry.Layer, sonarLayer));
        var overIndex = IndexOfLayer(stackEntries, entry => entry.SourceDatasetId == encOverId.Value);

        Assert.True(underIndex >= 0, "Expected S-101 BaseChartUnder layer in stack.");
        Assert.True(sonarIndex > underIndex, "Live sonar must draw above BaseChartUnder.");
        Assert.True(overIndex > sonarIndex, "Live sonar must draw strictly below BaseChartOver (AtoNs/dangers/labels).");

        // Verify live sonar alone did NOT trigger R-101-102-B suppression on the S-101 DepthArea.
        var underEntry = stackEntries[underIndex];
        Assert.True(underEntry.SuppressedFeatures is null or { Count: 0 });

        // Add a static S-102 layer (Bathymetry, priority 0) and confirm live sonar (priority 100) draws ABOVE it
        // while still remaining strictly BELOW BaseChartOver.
        var s102Id = new MapDatasetId("static-s102");
        var s102Processor = new StubProcessor(s102Id.Value)
        {
            ProductSpec = "S-102",
            Plane = S98DisplayPlane.Bathymetry,
        };
        Assert.True(owner.TryRegister(s102Id, s102Processor));
        session.SetDataset(CreateTestDataset(s102Id, "S-102"));
        await session.RenderAsync(s102Id, MapPresentationState.Default, TestContext.Current.CancellationToken);

        var updatedEntries = session.GetLayerStackEntries();
        var s102Index = IndexOfLayer(updatedEntries, entry => entry.SourceDatasetId == s102Id.Value);
        var updatedSonarIndex = IndexOfLayer(updatedEntries, entry => ReferenceEquals(entry.Layer, sonarLayer));
        var updatedOverIndex = IndexOfLayer(updatedEntries, entry => entry.SourceDatasetId == encOverId.Value);
        Assert.True(s102Index >= 0);
        Assert.True(updatedSonarIndex > s102Index, "Live sonar must draw above static S-102 within Bathymetry plane.");
        Assert.True(updatedOverIndex > updatedSonarIndex, "Live sonar must remain strictly below BaseChartOver.");

        // Verify high-rate pings repaint dirty tiles in-place with ZERO stack recomposes!
        var composesBeforePings = session.StackComputeCount;
        var simulator = new ForwardSonarSimulator(
            options: new ForwardSonarSimulatorOptions
            {
                MaxRangeMetres = 50.0,
                MinRangeMetres = 5.0,
                BeamCount = 15,
                RangeStepMetres = 5.0,
                OmitUnchartedReturns = false,
                FallbackDepthMetres = 12.0,
            });

        for (var i = 0; i < 10; i++)
        {
            var pos = GeodesicHelper.DirectProblem(PugetSound.Latitude, PugetSound.Longitude, 0.0, i * 3.0);
            simulator.EmitPing(sonarSource, new SonarVesselPose(pos, Angle.FromDegrees(0), BaseTime.AddMilliseconds(i * 100)));
        }

        Assert.Equal(composesBeforePings, session.StackComputeCount);
        Assert.True(sonarLayer.CachedTileCount > 0);
        Assert.True(sonarLayer.TileRepaintCount > 0);
    }

    [Fact]
    public void ForwardSonarFeatureRenderer_DrawsFanSurfaceAndDistinctHazardShapesInOverlayHost()
    {
        using var map = new Map();
        var bands = new MapsuiLayerBands(map);
        var renderer = new ForwardSonarFeatureRenderer();

        using var host = new S100DynamicSourceHost(
            bands,
            key => key == ForwardSonarFeatureRenderer.RendererKey ? renderer : null,
            coalesceWindow: TimeSpan.Zero);

        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            HazardDepthThresholdMetres = 5.0,
            GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 32 },
        });
        using var reg = host.Register(source);

        source.IngestPing(new SonarPing(
            "bow",
            new SonarVesselPose(PugetSound, Angle.FromDegrees(30), BaseTime),
            new SonarTransducerOffsets(),
            100.0,
            90.0,
            [
                new SonarBeamReturn(20.0, 0.0, 3.0f, IsInWaterTarget: true),
                new SonarBeamReturn(35.0, 5.0, 4.2f, IsInWaterTarget: false),
            ]));

        var overlay = Assert.IsType<MemoryLayer>(Assert.Single(map.Layers));
        var features = overlay.Features.Cast<GeometryFeature>().ToList();
        Assert.Equal(3, features.Count);

        var fan = Assert.Single(features, f => f.Geometry is NetTopologySuite.Geometries.Polygon);
        Assert.Single(fan.Styles);

        var markers = features.Where(f => f.Geometry is NetTopologySuite.Geometries.Point).ToList();
        Assert.Equal(2, markers.Count);
        var symbols = markers.Select(m => Assert.IsType<SymbolStyle>(m.Styles.Single()).SymbolType).ToHashSet();
        // In-water target (Triangle) vs shallow seabed (Ellipse): distinct shapes, not colour alone.
        Assert.Contains(SymbolType.Triangle, symbols);
        Assert.Contains(SymbolType.Ellipse, symbols);
    }

    [Fact]
    public void Sustained10HzSwathUpdates_CompleteWithinFrameBudget()
    {
        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 64, MaxTiles = 64 },
        });
        using var map = new Map();
        using var host = new MapsuiDynamicCoverageHost(
            new MapsuiLayerBands(map),
            coalesceWindow: TimeSpan.Zero);
        using var reg = host.Register(source);

        var simulator = new ForwardSonarSimulator(
            options: new ForwardSonarSimulatorOptions
            {
                MaxRangeMetres = 100.0,
                MinRangeMetres = 5.0,
                BeamCount = 31,
                RangeStepMetres = 3.0,
                OmitUnchartedReturns = false,
                FallbackDepthMetres = 14.0,
            });

        // 50 pings = 5 seconds of continuous 10 Hz steaming at ~5 m/s (~10 knots).
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++)
        {
            var pos = GeodesicHelper.DirectProblem(PugetSound.Latitude, PugetSound.Longitude, 0.0, i * 0.5);
            simulator.EmitPing(source, new SonarVesselPose(pos, Angle.FromDegrees(0), BaseTime.AddMilliseconds(i * 100)));
        }

        sw.Stop();
        var layer = host.GetLayer(source.Id);
        Assert.NotNull(layer);
        Assert.True(layer.CachedTileCount > 0);
        // 5 seconds of 10 Hz data must easily finish well under 5 seconds of wall-clock time (generous CI margin: < 4000 ms).
        Assert.True(sw.ElapsedMilliseconds < 4000, $"50 pings at 10 Hz took {sw.ElapsedMilliseconds} ms.");
    }

    private static int IndexOfLayer(IReadOnlyList<LayerStackEntry> entries, Func<LayerStackEntry, bool> predicate)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (predicate(entries[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static SKColor SampleNonTransparentPixel(SKImage image)
    {
        using var bmp = SKBitmap.FromImage(image);
        for (var y = 0; y < bmp.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.Alpha > 0)
                {
                    return c;
                }
            }
        }

        return SKColors.Transparent;
    }

    private static HashSet<SKColor> CollectDistinctNonTransparentColors(SKImage image)
    {
        var set = new HashSet<SKColor>();
        using var bmp = SKBitmap.FromImage(image);
        for (var y = 0; y < bmp.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.Alpha > 0)
                {
                    set.Add(c);
                }
            }
        }

        return set;
    }

    private static MapDataset CreateTestDataset(MapDatasetId id, string productSpec) =>
        new(
            id,
            $"{id.Value}.dat",
            new DatasetMetadata
            {
                Spec = new SpecRef(productSpec, new SpecVersion(2, 0, 0)),
                Extent = new BoundingBox(47.5, -122.4, 47.7, -122.2),
            },
            isVisible: true,
            isActive: true);
}
