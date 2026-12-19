using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Datasets.S102.Tests;

public sealed class LiveBathymetryGridTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Snapping_MatchesSoundingBinnerAcrossPositiveAndNegativeCoordinates()
    {
        const double cellSize = 2.0;
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = cellSize,
            TileSize = 8,
            UpdateMode = LiveBathymetryUpdateMode.Shoalest,
        });

        // Test coordinates spanning negative and positive cell indices, including half-cell boundaries.
        var samples = new (double X, double Y, float Depth)[]
        {
            (-5.4, -3.6, 10.5f),
            (-1.1, 0.4, 8.2f),
            (0.9, -0.9, 6.4f),
            (15.0, 16.0, 12.1f),
        };

        var binnerSoundings = samples.Select(s => new Sounding(s.X, s.Y, s.Depth, 0.2f)).ToArray();
        var staticGrid = SoundingBinner.Bin(binnerSoundings, cellSize, SoundingStatistic.Shoalest);

        var observations = samples
            .Select(s => new LiveBathymetryObservation(s.X, s.Y, s.Depth, 0.2f, 1f, BaseTime))
            .ToArray();
        var batch = grid.Ingest(observations);

        Assert.Equal(samples.Length, batch.AcceptedObservations);
        Assert.Equal(samples.Length, batch.CommittedCells);

        foreach (var (x, y, expectedDepth) in samples)
        {
            var col = (int)Math.Round((LiveBathymetryGrid.GlobalCellIndex(x, cellSize) * cellSize - staticGrid.OriginX) / cellSize);
            var row = (int)Math.Round((LiveBathymetryGrid.GlobalCellIndex(y, cellSize) * cellSize - staticGrid.OriginY) / cellSize);
            var binnerDepth = staticGrid.Depth[row * staticGrid.Columns + col];

            var liveSample = grid.TrySampleNative(x, y);
            Assert.NotNull(liveSample);
            Assert.Equal(binnerDepth, liveSample.Value.Depth);
            Assert.Equal(expectedDepth, liveSample.Value.Depth);
        }
    }

    [Fact]
    public void UpdateModes_AggregateMultipleObservationsPerCell()
    {
        var shoalest = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 16,
            UpdateMode = LiveBathymetryUpdateMode.Shoalest,
        });
        var mean = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 16,
            UpdateMode = LiveBathymetryUpdateMode.Mean,
        });
        var weighted = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 16,
            UpdateMode = LiveBathymetryUpdateMode.ConfidenceWeighted,
        });

        var obs = new[]
        {
            new LiveBathymetryObservation(3.1, 4.2, 10.0f, 0.5f, 0.25f, BaseTime),
            new LiveBathymetryObservation(3.2, 4.1, 6.0f, 0.2f, 0.75f, BaseTime.AddSeconds(1)),
        };

        shoalest.Ingest(obs);
        mean.Ingest(obs);
        weighted.Ingest(obs);

        var sSample = shoalest.TrySampleNative(3.0, 4.0);
        var mSample = mean.TrySampleNative(3.0, 4.0);
        var wSample = weighted.TrySampleNative(3.0, 4.0);

        Assert.NotNull(sSample);
        Assert.NotNull(mSample);
        Assert.NotNull(wSample);

        Assert.Equal(6.0f, sSample.Value.Depth);
        Assert.Equal(0.2f, sSample.Value.Uncertainty);
        Assert.Equal(2, sSample.Value.HitCount);

        Assert.Equal(8.0f, mSample.Value.Depth, 3);
        Assert.Equal(0.5f, mSample.Value.Uncertainty);

        // (10 * 0.25 + 6 * 0.75) / (0.25 + 0.75) = 7.0
        Assert.Equal(7.0f, wSample.Value.Depth, 3);
    }

    [Fact]
    public void MinPersistenceHits_FiltersSinglePingFalseEchoesUntilConfirmed()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 16,
            MinPersistenceHits = 3,
            UpdateMode = LiveBathymetryUpdateMode.Shoalest,
        });

        var ping1 = grid.Ingest([new LiveBathymetryObservation(10.0, 10.0, 2.5f, 0.2f, 0.9f, BaseTime)]);
        Assert.Equal(1, ping1.AcceptedObservations);
        Assert.Equal(0, ping1.CommittedCells);
        Assert.Empty(ping1.DirtyTiles);
        Assert.Null(grid.TrySampleNative(10.0, 10.0));
        Assert.Empty(grid.GetActiveTileKeys());

        var ping2 = grid.Ingest([new LiveBathymetryObservation(10.0, 10.0, 2.7f, 0.2f, 0.9f, BaseTime.AddSeconds(1))]);
        Assert.Equal(0, ping2.CommittedCells);
        Assert.Null(grid.TrySampleNative(10.0, 10.0));

        var ping3 = grid.Ingest([new LiveBathymetryObservation(10.0, 10.0, 2.6f, 0.2f, 0.9f, BaseTime.AddSeconds(2))]);
        Assert.Equal(1, ping3.CommittedCells);
        Assert.Single(ping3.DirtyTiles);

        var committed = grid.TrySampleNative(10.0, 10.0);
        Assert.NotNull(committed);
        Assert.Equal(2.5f, committed.Value.Depth);
        Assert.Equal(3, committed.Value.HitCount);
    }

    [Fact]
    public void MinConfidence_RejectsLowConfidenceReturns()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 8,
            MinConfidence = 0.5f,
        });

        var rejected = grid.Ingest([new LiveBathymetryObservation(1.0, 1.0, 5.0f, 0.3f, 0.2f, BaseTime)]);
        Assert.Equal(0, rejected.AcceptedObservations);
        Assert.Null(grid.TrySampleNative(1.0, 1.0));

        var accepted = grid.Ingest([new LiveBathymetryObservation(1.0, 1.0, 5.0f, 0.3f, 0.8f, BaseTime)]);
        Assert.Equal(1, accepted.AcceptedObservations);
        Assert.NotNull(grid.TrySampleNative(1.0, 1.0));
    }

    [Fact]
    public void LruEviction_CapsResidentTileCountAndReportsEvictedKeys()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 8,
            MaxTiles = 3,
        });

        // Populate tiles (0,0), (1,0), (2,0).
        grid.Ingest([new LiveBathymetryObservation(0.0, 0.0, 10f, 0.1f, 1f, BaseTime)]);
        grid.Ingest([new LiveBathymetryObservation(8.0, 0.0, 11f, 0.1f, 1f, BaseTime.AddSeconds(1))]);
        grid.Ingest([new LiveBathymetryObservation(16.0, 0.0, 12f, 0.1f, 1f, BaseTime.AddSeconds(2))]);
        Assert.Equal(3, grid.TileCount);

        // Touch tile (0,0) so (1,0) becomes the least recently used.
        grid.Ingest([new LiveBathymetryObservation(1.0, 0.0, 9.5f, 0.1f, 1f, BaseTime.AddSeconds(3))]);

        // Add tile (3,0) -> (1,0) must be evicted.
        var result = grid.Ingest([new LiveBathymetryObservation(24.0, 0.0, 13f, 0.1f, 1f, BaseTime.AddSeconds(4))]);
        Assert.Equal(3, grid.TileCount);
        Assert.Equal([new DynamicCoverageTileKey(1, 0)], result.EvictedTiles);
        Assert.Null(grid.GetTileSnapshot(new DynamicCoverageTileKey(1, 0)));
        Assert.NotNull(grid.GetTileSnapshot(new DynamicCoverageTileKey(0, 0)));
        Assert.NotNull(grid.GetTileSnapshot(new DynamicCoverageTileKey(3, 0)));
    }

    [Fact]
    public void IngestLocalFrame_RotatesByHeadingAndAppliesScale()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 32,
        });

        // Heading 090° (due East): forward -> +X, starboard -> -Y.
        var headingRad = Math.PI / 2.0;
        const double scale = 1.5;
        grid.IngestLocalFrame(
            originX: 100.0,
            originY: 200.0,
            headingRadians: headingRad,
            soundings: [new LocalFrameSounding(ForwardMetres: 10.0, StarboardMetres: 4.0, Depth: 7.5f, Uncertainty: 0.2f)],
            observedUtc: BaseTime,
            metersToNativeScale: scale);

        // Expected native coords: X = 100 + 10 * 1.5 = 115, Y = 200 - 4 * 1.5 = 194.
        var sample = grid.TrySampleNative(115.0, 194.0);
        Assert.NotNull(sample);
        Assert.Equal(7.5f, sample.Value.Depth);
    }

    [Fact]
    public async Task ConcurrentReadsAndWrites_RemainThreadSafe()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions
        {
            CellSize = 1.0,
            TileSize = 16,
            MaxTiles = 32,
        });

        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var writerTask = Task.Run(() =>
        {
            var batch = new LiveBathymetryObservation[32];
            for (var step = 0; step < 150; step++)
            {
                for (var i = 0; i < batch.Length; i++)
                {
                    batch[i] = new LiveBathymetryObservation(
                        step * 0.5 + i,
                        i * 0.5,
                        10f - (i * 0.1f),
                        0.2f,
                        0.9f,
                        BaseTime.AddMilliseconds(step * 100));
                }

                grid.Ingest(batch);
            }
        }, ct);

        var readerTask = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                var keys = grid.GetActiveTileKeys();
                foreach (var key in keys)
                {
                    var snapshot = grid.GetTileSnapshot(key);
                    if (snapshot is not null)
                    {
                        Assert.Equal(16 * 16, snapshot.Depth.Count);
                    }
                }

                _ = grid.TrySampleNative(10.0, 5.0);
            }
        }, ct);

        await writerTask;
        cts.Cancel();
        await readerTask;

        Assert.True(grid.TotalAcceptedObservations > 0);
        Assert.True(grid.TileCount <= 32);
    }

    [Fact]
    public void ConfirmedDepth_NeedsSeparatePingsAtOrAboveIt()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 8 });
        void Ping(int second, params float[] depths) =>
            grid.Ingest(depths.Select(d => new LiveBathymetryObservation(1, 1, d, 0.2f, 0.9f, BaseTime.AddSeconds(second))).ToArray());

        // Several beams of one ping are one observation.
        Ping(0, 10.2f, 10.1f, 10.4f);
        Assert.Null(grid.TrySampleNative(1, 1)?.ConfirmedDepth);

        // A single false echo takes over Depth, but is never confirmed.
        Ping(1, 1.0f);
        Ping(2, 10.0f);
        Ping(3, 10.3f);
        Ping(4, 10.3f);
        Assert.Equal(1.0f, grid.TrySampleNative(1, 1)?.Depth);
        Assert.Equal(10.1f, grid.TrySampleNative(1, 1)?.ConfirmedDepth);

        // A real shoal is confirmed by its third ping, despite the false echo.
        Ping(5, 4.2f);
        Assert.Equal(10.0f, grid.TrySampleNative(1, 1)?.ConfirmedDepth);
        Ping(6, 4.1f, 4.0f);
        Assert.Equal(4.2f, grid.TrySampleNative(1, 1)?.ConfirmedDepth);
    }

    [Fact]
    public void ConfirmedDepth_CanBeTurnedOff()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 8, ConfirmationPings = 0 });
        for (var i = 0; i < 5; i++)
        {
            grid.Ingest([new LiveBathymetryObservation(1, 1, 5f, 0.2f, 0.9f, BaseTime.AddSeconds(i))]);
        }

        Assert.Null(grid.TrySampleNative(1, 1)?.ConfirmedDepth);
        Assert.Equal(5, grid.TrySampleNative(1, 1)?.HitCount);
    }

    [Fact]
    public void ChangedVerticalReference_RestartsTheTileInsteadOfRelabellingIt()
    {
        var grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 8 });
        grid.Ingest([new LiveBathymetryObservation(1, 1, 5f, 0.2f, 0.9f, BaseTime)], DynamicCoverageVerticalReferenceKind.Unreduced);

        var batch = grid.Ingest([new LiveBathymetryObservation(3, 3, 4f, 0.2f, 0.9f, BaseTime.AddSeconds(1))], DynamicCoverageVerticalReferenceKind.VerticalDatum, 12);

        Assert.Single(batch.DirtyTiles);
        Assert.Null(grid.TrySampleNative(1, 1));
        Assert.Equal(12, grid.TrySampleNative(3, 3)?.VerticalDatumCode);
        Assert.Equal(1, grid.GetTileSnapshot(new DynamicCoverageTileKey(0, 0))?.PopulatedCellCount);
    }
}
