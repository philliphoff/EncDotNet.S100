using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Synthetic S-104 and S-111 files with a 10 × 10 grid of 0.01° cells whose
/// west edge can be anywhere, 180° included.
/// </summary>
internal static class OutOfRangeGrids
{
    private const int Size = 10;
    private const double Step = 0.01;
    private const double South = 50;

    /// <summary>Writes the file of <paramref name="product"/> (<c>S-104</c> or <c>S-111</c>) and returns its bytes.</summary>
    public static byte[] Write(string product, double west)
    {
        var (root, feature) = product == "S-104" ? (WaterLevels(), "WaterLevel") : (Currents(), "SurfaceCurrent");

        // The writers refuse a grid out of range, so it's moved afterwards.
        var instance = root.Group(feature).Group($"{feature}.01").SetAttribute("gridOriginLongitude", west + (Step / 2));
        foreach (var group in new[] { root, instance })
        {
            group.SetAttribute("westBoundLongitude", (float)Math.Max(west, -180))
                .SetAttribute("eastBoundLongitude", (float)Math.Min(west + (Size * Step), 180));
        }

        using var stream = new MemoryStream();
        PureHdfWriter.Write(root, stream);
        return stream.ToArray();
    }

    private static Hdf5WriteGroup WaterLevels() => S104GriddedWriter.Encode(new S104Dataset
    {
        HorizontalCRS = 4326,
        VerticalDatum = 23,
        IssueDate = "20260101",
        IssueTime = "000000Z",
        WaterLevelTrendThreshold = 0.1,
        DataDynamicity = 5,
        GeographicIdentifier = "SYNTHETIC",
        Coverages =
        [
            .. Enumerable.Range(0, 2).Select(step => new WaterLevelCoverage
            {
                OriginLatitude = South + (Step / 2),
                OriginLongitude = 1,
                SpacingLatitudinal = Step,
                SpacingLongitudinal = Step,
                NumPointsLatitudinal = Size,
                NumPointsLongitudinal = Size,
                TimePoint = Time(step),
                Values = [.. Enumerable.Repeat(new WaterLevelValue(1, 3), Size * Size)],
            }),
        ],
    });

    private static Hdf5WriteGroup Currents() => S111GriddedWriter.Encode(new S111Dataset
    {
        HorizontalCRS = 4326,
        IssueDate = "20260101",
        IssueTime = "000000Z",
        DepthTypeIndex = 1,
        SurfaceCurrentDepth = -4.5f,
        VerticalDatum = 48,
        DataDynamicity = 5,
        GeographicIdentifier = "SYNTHETIC",
        Coverages =
        [
            .. Enumerable.Range(0, 2).Select(step => new SurfaceCurrentCoverage
            {
                OriginLatitude = South + (Step / 2),
                OriginLongitude = 1,
                SpacingLatitudinal = Step,
                SpacingLongitudinal = Step,
                NumPointsLatitudinal = Size,
                NumPointsLongitudinal = Size,
                TimePoint = Time(step),
                Values = [.. Enumerable.Repeat(new SurfaceCurrentValue(1, 90), Size * Size)],
            }),
        ],
    });

    private static DateTime Time(int step) => new(2026, 1, 1, step, 0, 0, DateTimeKind.Utc);
}
