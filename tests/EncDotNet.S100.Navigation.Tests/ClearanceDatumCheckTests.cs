namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// The relation between an S-104 water level and an overhead clearance's
/// datum (<c>docs/design/clearance-water-level-adjustment.md</c> §2.2).
/// </summary>
public sealed class ClearanceDatumCheckTests
{
    private const int Lat = 23;
    private const int Mllw = 12;
    private const int Mhws = 17;
    private const int Msl = 3;
    private const int LocalDatum = 24;

    private static ClearanceDatum OnMhws(double? separation) =>
        new(Mhws, separation, ClearanceDatumOrigin.DatumDifferenceInformation);

    [Fact]
    public void Water_level_on_the_clearance_datum_applies_as_it_is()
    {
        var relation = ClearanceDatumCheck.Relate(new ClearanceDatum(LocalDatum, null, ClearanceDatumOrigin.FeatureVerticalDatum), LocalDatum, LocalDatum);

        Assert.Equal(ClearanceAdjustmentStatus.Adjusted, relation.Status);
        Assert.Equal(0.3, relation.WaterLevelAboveClearanceDatum(0.3));
        Assert.Equal(19.7, relation.AdjustedClearance(20.0, 0.3)!.Value, 6);
    }

    [Fact]
    public void Water_level_on_the_sounding_datum_takes_off_the_separation()
    {
        // Clearance 23.0 m above MHWS, MHWS 4.6 m above LAT, water 3.2 m above LAT.
        var relation = ClearanceDatumCheck.Relate(OnMhws(4.6), Lat, Lat);

        Assert.Equal(ClearanceAdjustmentStatus.Adjusted, relation.Status);
        Assert.Equal(4.6, relation.OffsetMeters);
        Assert.Equal(-1.4, relation.WaterLevelAboveClearanceDatum(3.2)!.Value, 6);
        Assert.Equal(24.4, relation.AdjustedClearance(23.0, 3.2)!.Value, 6);
        // A surge 0.7 m above MHWS takes 0.7 m off the clearance.
        Assert.Equal(22.3, relation.AdjustedClearance(23.0, 5.3)!.Value, 6);
    }

    [Theory]
    [InlineData(null, Lat, Lat, ClearanceAdjustmentStatus.ClearanceDatumNotDeclared)]
    [InlineData(4326, Lat, Lat, ClearanceAdjustmentStatus.ClearanceDatumNotDeclared)]
    [InlineData(Mhws, Lat, null, ClearanceAdjustmentStatus.WaterLevelDatumNotDeclared)]
    [InlineData(Mhws, Mllw, Lat, ClearanceAdjustmentStatus.WaterLevelDatumNotRelated)]
    [InlineData(Mhws, null, Lat, ClearanceAdjustmentStatus.WaterLevelDatumNotRelated)]
    public void Unrelated_datums_are_not_adjusted(int? clearanceDatum, int? soundingDatum, int? waterLevelDatum, ClearanceAdjustmentStatus expected)
    {
        var relation = ClearanceDatumCheck.Relate(new ClearanceDatum(clearanceDatum, 4.6, ClearanceDatumOrigin.DatumDifferenceInformation), soundingDatum, waterLevelDatum);

        Assert.Equal(expected, relation.Status);
        Assert.Null(relation.AdjustedClearance(23.0, 3.2));
    }

    [Fact]
    public void A_clearance_datum_without_a_separation_is_not_adjusted()
    {
        // FC 2.0.0: the datum is declared on the feature, but no separation.
        var relation = ClearanceDatumCheck.Relate(new ClearanceDatum(Mhws, null, ClearanceDatumOrigin.FeatureVerticalDatum), Lat, Lat);

        Assert.Equal(ClearanceAdjustmentStatus.SeparationNotGiven, relation.Status);
    }

    [Fact]
    public void A_negative_separation_for_a_high_water_datum_is_inconsistent()
    {
        Assert.Equal(ClearanceAdjustmentStatus.SeparationInconsistent, ClearanceDatumCheck.Relate(OnMhws(-4.6), Lat, Lat).Status);
        Assert.Equal(ClearanceAdjustmentStatus.SeparationInconsistent, ClearanceDatumCheck.Relate(new ClearanceDatum(Msl, -2.0, ClearanceDatumOrigin.DatumDifferenceInformation), Lat, Lat).Status);
    }

    [Fact]
    public void A_negative_separation_for_a_local_datum_applies()
    {
        var relation = ClearanceDatumCheck.Relate(new ClearanceDatum(LocalDatum, -0.5, ClearanceDatumOrigin.DatumDifferenceInformation), Lat, Lat);

        Assert.Equal(ClearanceAdjustmentStatus.Adjusted, relation.Status);
        Assert.Equal(10.0 - (1.0 + 0.5), relation.AdjustedClearance(10.0, 1.0)!.Value, 6);
    }

    [Fact]
    public void Every_status_but_adjusted_has_a_reason()
    {
        foreach (var status in Enum.GetValues<ClearanceAdjustmentStatus>())
        {
            Assert.Equal(status == ClearanceAdjustmentStatus.Adjusted, ClearanceAdjustmentText.Reason(status).Length == 0);
        }
    }
}
