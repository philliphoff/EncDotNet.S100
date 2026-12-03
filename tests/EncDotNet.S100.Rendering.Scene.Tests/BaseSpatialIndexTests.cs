using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Rendering.Scene;

namespace EncDotNet.S100.Rendering.Scene.Tests;

public sealed class BaseSpatialIndexTests
{
    [Fact]
    public void Query_DeduplicatesMultiCellOps_AndPreservesAscendingOrder()
    {
        var ops = new List<PaintOp>();
        // Mix large spanning areas, small localized lines, and unbounded point anchors
        // across more than 64 ops so multiple bitset words are exercised.
        for (int i = 0; i < 200; i++)
        {
            if (i % 17 == 0)
            {
                // Spans the whole extent (inserts into many grid cells).
                ops.Add(new AreaPaintOp
                {
                    FeatureReference = $"span_{i}",
                    WorldShell = [(0, 0), (1000, 0), (1000, 1000), (0, 1000)],
                    Fill = new RgbaColor(10, 20, 30, 255),
                });
            }
            else if (i % 29 == 0)
            {
                // Unbounded when indexAnchors is false -> always candidate.
                ops.Add(new PointPaintOp
                {
                    FeatureReference = $"pt_{i}",
                    World = (500, 500),
                });
            }
            else
            {
                double x = (i % 20) * 50.0;
                double y = (i / 20) * 100.0;
                ops.Add(new LinePaintOp
                {
                    FeatureReference = $"line_{i}",
                    World = [(x, y), (x + 40, y + 40)],
                    Color = new RgbaColor(0, 0, 0, 255),
                    WidthPx = 1.0,
                });
            }
        }

        var scene = new VectorScene(ops);
        var index = new BaseSpatialIndex(scene, indexAnchors: false);

        var result = index.Query(120, 120, 380, 480);

        // Verify strict ascending index order and zero duplicates.
        var indices = result.Select(op => ops.IndexOf(op)).ToList();
        Assert.Equal(indices.OrderBy(x => x).Distinct().ToList(), indices);

        // Verify exact match against brute-force bbox intersection.
        var expected = new List<PaintOp>();
        for (int i = 0; i < ops.Count; i++)
        {
            switch (ops[i])
            {
                case AreaPaintOp:
                case PointPaintOp:
                    expected.Add(ops[i]);
                    break;
                case LinePaintOp line:
                    double minX = line.World.Min(p => p.X);
                    double maxX = line.World.Max(p => p.X);
                    double minY = line.World.Min(p => p.Y);
                    double maxY = line.World.Max(p => p.Y);
                    if (maxX >= 120 && minX <= 380 && maxY >= 120 && minY <= 480)
                        expected.Add(ops[i]);
                    break;
            }
        }

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Query_DisjointFromGrid_ReturnsOnlyAlwaysCandidates_OrEmpty()
    {
        var area = new AreaPaintOp
        {
            FeatureReference = "a",
            WorldShell = [(0, 0), (10, 0), (10, 10), (0, 10)],
            Fill = new RgbaColor(1, 2, 3, 255),
        };
        var pt = new PointPaintOp
        {
            FeatureReference = "p",
            World = (5, 5),
        };

        var withoutAlways = new BaseSpatialIndex(new VectorScene([area]), indexAnchors: false);
        Assert.Empty(withoutAlways.Query(100, 100, 200, 200));

        var withAlways = new BaseSpatialIndex(new VectorScene([area, pt]), indexAnchors: false);
        Assert.Equal([pt], withAlways.Query(100, 100, 200, 200));
    }

    [Fact]
    public void Query_IsThreadSafeUnderConcurrentWorkerCalls()
    {
        var ops = new List<PaintOp>(300);
        for (int i = 0; i < 300; i++)
        {
            double x = (i * 13) % 1000;
            double y = (i * 29) % 1000;
            ops.Add(new AreaPaintOp
            {
                FeatureReference = $"a_{i}",
                WorldShell = [(x, y), (x + 120, y), (x + 120, y + 120), (x, y + 120)],
                Fill = new RgbaColor(50, 60, 70, 255),
            });
        }

        var index = new BaseSpatialIndex(new VectorScene(ops));
        var expected = index.Query(200, 200, 600, 600);

        Parallel.For(0, 64, _ =>
        {
            var actual = index.Query(200, 200, 600, 600);
            Assert.Equal(expected, actual);
        });
    }
}
