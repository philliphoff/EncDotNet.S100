using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Writing;

/// <summary>
/// Cuts an S-102 grid down to the cells that overlap a geographic box, for
/// writing part of a survey.
/// </summary>
public static class S102GridCrop
{
    // Points sampled along each edge when projecting the box to UTM or UPS: a
    // latitude/longitude rectangle's edges are curves in a projected CRS.
    private const int EdgeSamples = 32;

    // A fraction of a cell, in grid index units.
    private const double IndexTolerance = 1e-9;

    private static readonly double[] CardinalLongitudes = [-180, -90, 0, 90, 180];

    /// <summary>
    /// Returns a copy of a one-coverage dataset with only the grid cells
    /// that overlap a box.
    /// </summary>
    /// <param name="dataset">
    /// The dataset, with one coverage on a geographic CRS, a UTM zone on
    /// WGS 84, NAD83 or ETRS89, or WGS 84 UPS. Cropping doesn't need a CRS
    /// from S-102 Ed 3.0.0 Table 5-1; writing does
    /// (<see cref="S102DatasetWriter.Encode"/>). Grid points
    /// are cell centres (S-102 Ed 3.0.0 §4.2.1.1.6), so a cell spans half a
    /// spacing either side of its point.
    /// </param>
    /// <param name="bounds">
    /// The box in decimal degrees, west of east. For a UTM grid it is
    /// projected along its edges and the cells overlapping the projected
    /// box's rectangle are kept, which can be slightly more than the box;
    /// likewise for a UPS grid.
    /// The degrees are taken on the CRS's own geographic base (for example
    /// NAD83 for EPSG:26918), not converted from WGS 84.
    /// </param>
    /// <returns>The cropped dataset; its other properties are unchanged.</returns>
    /// <exception cref="ArgumentException">
    /// The dataset doesn't have exactly one coverage or has an unsupported CRS,
    /// the box isn't west of east and south of north, or no cell overlaps it.
    /// </exception>
    public static S102Dataset Crop(S102Dataset dataset, BoundingBox bounds)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(bounds);
        if (dataset.Coverages.Count != 1)
        {
            throw new ArgumentException($"The dataset has {dataset.Coverages.Count} coverages; cropping needs exactly one.", nameof(dataset));
        }

        if (!(bounds.WestLongitude < bounds.EastLongitude && bounds.SouthLatitude < bounds.NorthLatitude))
        {
            throw new ArgumentException("The box must have its west edge west of its east edge and its south edge south of its north edge.", nameof(bounds));
        }

        var (minX, minY, maxX, maxY) = InGridCrs(dataset.HorizontalCRS, bounds);
        var coverage = dataset.Coverages[0];
        var (firstColumn, lastColumn) = Overlap(coverage.OriginLongitude, coverage.SpacingLongitudinal, coverage.NumPointsLongitudinal, minX, maxX);
        var (firstRow, lastRow) = Overlap(coverage.OriginLatitude, coverage.SpacingLatitudinal, coverage.NumPointsLatitudinal, minY, maxY);
        if (firstColumn > lastColumn || firstRow > lastRow)
        {
            throw new ArgumentException(
                $"No grid cell overlaps the box {Format(bounds.WestLongitude)},{Format(bounds.SouthLatitude)},{Format(bounds.EastLongitude)},{Format(bounds.NorthLatitude)}.",
                nameof(bounds));
        }

        int rows = lastRow - firstRow + 1;
        int columns = lastColumn - firstColumn + 1;
        var values = new BathymetryValue[rows * columns];
        for (int row = 0; row < rows; row++)
        {
            Array.Copy(
                coverage.Values,
                ((firstRow + row) * coverage.NumPointsLongitudinal) + firstColumn,
                values,
                row * columns,
                columns);
        }

        var cropped = new BathymetryCoverage
        {
            OriginLatitude = coverage.OriginLatitude + (firstRow * coverage.SpacingLatitudinal),
            OriginLongitude = coverage.OriginLongitude + (firstColumn * coverage.SpacingLongitudinal),
            SpacingLatitudinal = coverage.SpacingLatitudinal,
            SpacingLongitudinal = coverage.SpacingLongitudinal,
            NumPointsLatitudinal = rows,
            NumPointsLongitudinal = columns,
            StartSequence = coverage.StartSequence,
            Values = values,
        };

        return new S102Dataset
        {
            HorizontalCRS = dataset.HorizontalCRS,
            VerticalDatum = dataset.VerticalDatum,
            Epoch = dataset.Epoch,
            GeographicIdentifier = dataset.GeographicIdentifier,
            IssueDate = dataset.IssueDate,
            IssueTime = dataset.IssueTime,
            Metadata = dataset.Metadata,
            DeclaredProductSpecification = dataset.DeclaredProductSpecification,
            Coverages = [cropped],
        };
    }

    private static (double MinX, double MinY, double MaxX, double MaxY) InGridCrs(int? crs, BoundingBox bounds)
    {
        if (crs is { } code && GridProjection.TryFrom(code) is { } projection)
        {
            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double maxX = double.MinValue;
            double maxY = double.MinValue;
            void Add(GeoPosition position)
            {
                var (x, y) = projection.Forward(position);
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            for (int step = 0; step <= EdgeSamples; step++)
            {
                double fraction = (double)step / EdgeSamples;
                double longitude = bounds.WestLongitude + ((bounds.EastLongitude - bounds.WestLongitude) * fraction);
                double latitude = bounds.SouthLatitude + ((bounds.NorthLatitude - bounds.SouthLatitude) * fraction);
                GeoPosition[] edgePoints =
                [
                    new(bounds.SouthLatitude, longitude),
                    new(bounds.NorthLatitude, longitude),
                    new(latitude, bounds.WestLongitude),
                    new(latitude, bounds.EastLongitude),
                ];
                foreach (var position in edgePoints)
                {
                    Add(position);
                }
            }

            // A polar projection's x and y peak along a parallel where it
            // crosses a cardinal meridian.
            foreach (double longitude in CardinalLongitudes)
            {
                if (longitude >= bounds.WestLongitude && longitude <= bounds.EastLongitude)
                {
                    Add(new GeoPosition(bounds.SouthLatitude, longitude));
                    Add(new GeoPosition(bounds.NorthLatitude, longitude));
                }
            }

            return (minX, minY, maxX, maxY);
        }

        if (GridGeoreferencing.Classify(crs) != HorizontalCrsKind.Geographic || crs is null)
        {
            throw new ArgumentException(
                $"Horizontal CRS {(crs is null ? "(none)" : $"EPSG:{crs}")} can't be cropped; use a geographic CRS, a UTM zone on WGS 84, NAD83 or ETRS89, or WGS 84 UPS.",
                "dataset");
        }

        return (bounds.WestLongitude, bounds.SouthLatitude, bounds.EastLongitude, bounds.NorthLatitude);
    }

    /// <summary>
    /// The first and last index of the cells (each spanning half a spacing
    /// either side of its point) that overlap [min, max]; a cell that only
    /// touches the range is left out.
    /// </summary>
    private static (int First, int Last) Overlap(double origin, double spacing, int count, double min, double max)
    {
        // The tolerance keeps rounding from counting a touching cell as overlapping.
        double first = Math.Floor(((min - origin) / spacing) + 0.5 + IndexTolerance);
        double last = Math.Ceiling(((max - origin) / spacing) - 0.5 - IndexTolerance);
        return ((int)Math.Clamp(first, 0, count), (int)Math.Clamp(last, -1, count - 1));
    }

    private static string Format(double value) => value.ToString("G", CultureInfo.InvariantCulture);
}
