using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Navigation;
using NetTopologySuite.Geometries;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// Applies a water level to an S-101 feature's vertical clearances
/// (<c>docs/design/clearance-water-level-adjustment.md</c>): finds each
/// clearance's datum, relates the water level to it, and gives the clearance
/// under the feature at that water level.
/// </summary>
/// <remarks>
/// <para>
/// A clearance's datum is read from its own <c>datumDifferenceInformation</c>
/// (S-101 FC 2.1.0), then the feature's <c>verticalDatum</c> (FC 2.0.0), then
/// the <c>VerticalDatumOfData</c> meta feature covering the feature (§2.2).
/// </para>
/// <para>
/// More water means less clearance, so a feature gets the highest water level
/// above its clearance datum over its geometry, rounded up to 0.1 m, and is
/// adjusted only when it lies wholly inside the water level's footprint (§2.3).
/// </para>
/// </remarks>
internal static class S101ClearanceAdjustment
{
    private const double Bucket = 0.1;
    private const int Lattice = 8;

    /// <summary>One clearance of a feature and what the water level did to it.</summary>
    /// <param name="Clearance">The charted clearance.</param>
    /// <param name="Datum">Its vertical datum.</param>
    /// <param name="Status">Whether it was adjusted, and if not, why.</param>
    /// <param name="WaterLevel">The water level used, on its own datum, when one was read.</param>
    /// <param name="AboveClearanceDatum">The water level above the clearance datum, rounded up to 0.1 m, when adjusted.</param>
    /// <param name="AdjustedMeters">The clearance at that water level, when adjusted and the clearance has a value.</param>
    public sealed record Row(
        S101VerticalClearance Clearance,
        ClearanceDatum Datum,
        ClearanceAdjustmentStatus Status,
        DepthAdjustmentSample? WaterLevel,
        double? AboveClearanceDatum,
        double? AdjustedMeters);

    /// <summary>The datum of one clearance, in the order of §2.2.</summary>
    /// <param name="clearance">The clearance.</param>
    /// <param name="featureDatum">The feature's own FC 2.0.0 <c>verticalDatum</c>, or <see langword="null"/>.</param>
    /// <param name="dataDatum">The <c>VerticalDatumOfData</c> code at the feature, or <see langword="null"/>.</param>
    /// <returns>The datum.</returns>
    public static ClearanceDatum DatumOf(S101VerticalClearance clearance, int? featureDatum, int? dataDatum)
    {
        ArgumentNullException.ThrowIfNull(clearance);
        if (clearance.DatumCode is { } own)
        {
            return new ClearanceDatum(own, clearance.DatumSeparationMeters, ClearanceDatumOrigin.DatumDifferenceInformation, clearance.DatumStationName);
        }

        if (featureDatum is { } feature)
        {
            return new ClearanceDatum(feature, null, ClearanceDatumOrigin.FeatureVerticalDatum);
        }

        return dataDatum is { } data
            ? new ClearanceDatum(data, null, ClearanceDatumOrigin.VerticalDatumOfData)
            : ClearanceDatum.NotDeclared;
    }

    /// <summary>
    /// Applies the adjustment's water level to a feature's clearances, or
    /// <see langword="null"/> when the feature has none or lies wholly outside
    /// the footprint.
    /// </summary>
    /// <param name="geometry">The feature's geometry.</param>
    /// <param name="footprint">The adjustment's footprint.</param>
    /// <param name="clearances">The feature's clearances (<see cref="S101VerticalClearances.Read"/>).</param>
    /// <param name="featureDatum">The feature's own FC 2.0.0 <c>verticalDatum</c>, or <see langword="null"/>.</param>
    /// <param name="dataDatumAt">The <c>VerticalDatumOfData</c> code at a position (latitude, longitude), or <see langword="null"/>.</param>
    /// <param name="soundingDatumAt">The sounding datum at a position (latitude, longitude), or <see langword="null"/>.</param>
    /// <param name="adjustment">The water level adjustment.</param>
    /// <returns>One row per clearance, or <see langword="null"/>.</returns>
    public static IReadOnlyList<Row>? Apply(
        NtsGeometry geometry,
        NtsGeometry footprint,
        IReadOnlyList<S101VerticalClearance> clearances,
        int? featureDatum,
        Func<double, double, int?> dataDatumAt,
        Func<double, double, int?> soundingDatumAt,
        IDepthAdjustment adjustment)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(footprint);
        ArgumentNullException.ThrowIfNull(clearances);
        ArgumentNullException.ThrowIfNull(dataDatumAt);
        ArgumentNullException.ThrowIfNull(soundingDatumAt);
        ArgumentNullException.ThrowIfNull(adjustment);
        if (clearances.Count == 0 || geometry.IsEmpty || !geometry.Intersects(footprint))
        {
            return null;
        }

        var anchor = geometry.Coordinates[0];
        var dataDatum = dataDatumAt(anchor.Y, anchor.X);
        var whollyInside = footprint.Covers(geometry);
        var points = whollyInside ? SamplePoints(geometry) : [];
        var rows = new List<Row>(clearances.Count);
        foreach (var clearance in clearances)
        {
            var datum = DatumOf(clearance, featureDatum, dataDatum);
            rows.Add(whollyInside
                ? Evaluate(clearance, datum, points, soundingDatumAt, adjustment)
                : new Row(clearance, datum, ClearanceAdjustmentStatus.PartlyOutsideWaterLevel, null, null, null));
        }

        return rows;
    }

    // The highest water level above the clearance datum over the sample
    // points. Every point must have a water level that can be related; the
    // first that can't gives the status.
    private static Row Evaluate(
        S101VerticalClearance clearance,
        ClearanceDatum datum,
        IReadOnlyList<Coordinate> points,
        Func<double, double, int?> soundingDatumAt,
        IDepthAdjustment adjustment)
    {
        double? highest = null;
        DepthAdjustmentSample? used = null;
        foreach (var point in points)
        {
            var soundingDatum = soundingDatumAt(point.Y, point.X);
            if (adjustment.ClearanceWaterLevelAt(point.Y, point.X, soundingDatum) is not { } sample)
            {
                return new Row(clearance, datum, ClearanceAdjustmentStatus.NoWaterLevel, null, null, null);
            }

            var relation = ClearanceDatumCheck.Relate(datum, soundingDatum, sample.VerticalDatum);
            if (relation.WaterLevelAboveClearanceDatum(sample.HeightMeters) is not { } above)
            {
                return new Row(clearance, datum, relation.Status, sample, null, null);
            }

            if (highest is not { } h || above > h)
            {
                highest = above;
                used = sample;
            }
        }

        if (highest is not { } top)
        {
            return new Row(clearance, datum, ClearanceAdjustmentStatus.NoWaterLevel, null, null, null);
        }

        var rounded = Math.Round(Math.Ceiling(Math.Round(top / Bucket, 6)) * Bucket, 1);
        var adjusted = clearance.ValueMeters is { } charted ? Math.Round(charted - rounded, 2) : (double?)null;
        return new Row(clearance, datum, ClearanceAdjustmentStatus.Adjusted, used, rounded, adjusted);
    }

    // The vertices, and for a surface a lattice over its envelope inside it,
    // as the depth adjustment samples an area.
    private static IReadOnlyList<Coordinate> SamplePoints(NtsGeometry geometry)
    {
        var points = new List<Coordinate>(geometry.Coordinates);
        if (geometry.Dimension == Dimension.Surface)
        {
            var factory = geometry.Factory;
            var env = geometry.EnvelopeInternal;
            for (var i = 0; i <= Lattice; i++)
            {
                for (var j = 0; j <= Lattice; j++)
                {
                    var c = new Coordinate(env.MinX + (env.Width * i / Lattice), env.MinY + (env.Height * j / Lattice));
                    if (geometry.Covers(factory.CreatePoint(c)))
                    {
                        points.Add(c);
                    }
                }
            }
        }

        return points;
    }
}
