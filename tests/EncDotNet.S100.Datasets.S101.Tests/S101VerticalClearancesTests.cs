using System.Collections.ObjectModel;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Reading vertical clearance complexes and their datum information from
/// ISO 8211 attribute rows (S-101 FC 2.0.0 and 2.1.0; PAIX, S-100 Part 10a).
/// </summary>
public sealed class S101VerticalClearancesTests
{
    private static readonly string[] Codes =
    [
        "verticalClearanceFixed", "verticalClearanceValue", "verticalUncertainty", "uncertaintyFixed",
        "datumDifferenceInformation", "verticalDatum", "datumSeparationValue", "stationName",
        "verticalClearanceOpen", "verticalClearanceUnlimited", "verticalClearanceClosed", "horizontalClearanceFixed",
        "horizontalClearanceValue",
    ];

    private static ushort Code(string name) => (ushort)(Array.IndexOf(Codes, name) + 1);

    private static S101Attribute Row(string code, string value = "", ushort parent = 0) => new(Code(code), 1, value, parent);

    [Fact]
    public void Reads_a_2_1_0_clearance_with_its_datum_difference_information()
    {
        // Rows (1-based): 1 vcf, 2 value, 3 uncertainty, 4 fixed, 5 ddi, 6 datum, 7 separation, 8 station.
        var (document, feature) = Cell(
            Row("verticalClearanceFixed"),
            Row("verticalClearanceValue", "23.0", 1),
            Row("verticalUncertainty", "", 1),
            Row("uncertaintyFixed", "0.2", 3),
            Row("datumDifferenceInformation", "", 1),
            Row("verticalDatum", "17", 5),
            Row("datumSeparationValue", "4.6", 5),
            Row("stationName", "Gauge A", 5));

        var clearance = Assert.Single(S101VerticalClearances.Read(document, feature));

        Assert.Equal(new S101VerticalClearance("verticalClearanceFixed", 23.0, null, 0.2, 17, 4.6, "Gauge A"), clearance);
        Assert.Null(S101VerticalClearances.FeatureVerticalDatum(document, feature));
    }

    [Fact]
    public void Reads_each_clearance_of_an_opening_span_and_ignores_horizontal_clearance()
    {
        var (document, feature) = Cell(
            Row("horizontalClearanceFixed"),
            Row("horizontalClearanceValue", "40", 1),
            Row("verticalClearanceClosed"),
            Row("verticalClearanceValue", "6.5", 3),
            Row("verticalClearanceOpen"),
            Row("verticalClearanceUnlimited", "1", 5));

        var clearances = S101VerticalClearances.Read(document, feature);

        Assert.Equal(
            [new S101VerticalClearance("verticalClearanceClosed", 6.5), new S101VerticalClearance("verticalClearanceOpen", null, Unlimited: true)],
            clearances);
    }

    [Fact]
    public void Reads_the_2_0_0_feature_vertical_datum()
    {
        var (document, feature) = Cell(
            Row("verticalClearanceFixed"),
            Row("verticalClearanceValue", "18", 1),
            Row("verticalDatum", "17"));

        Assert.Equal(17, S101VerticalClearances.FeatureVerticalDatum(document, feature));
        Assert.Null(Assert.Single(S101VerticalClearances.Read(document, feature)).DatumCode);
    }

    [Fact]
    public void A_feature_without_clearances_reads_none() =>
        Assert.Empty(S101VerticalClearances.Read(Cell(Row("horizontalClearanceFixed")).Document, Cell(Row("horizontalClearanceFixed")).Feature));

    private static (S101Document Document, S101FeatureRecord Feature) Cell(params S101Attribute[] rows)
    {
        var feature = new S101FeatureRecord { RecordId = 1, FeatureTypeCode = 1, Attributes = rows };
        var document = new S101Document
        {
            Identification = new S101DatasetIdentification { DatasetName = "CLEARANCE.000" },
            StructureInfo = new S101DatasetStructureInfo(),
            FeatureTypeCatalogue = new ReadOnlyDictionary<ushort, string>(new Dictionary<ushort, string> { [1] = "SpanFixed" }),
            AttributeTypeCatalogue = new ReadOnlyDictionary<ushort, string>(Codes.Select((c, i) => (c, i)).ToDictionary(x => (ushort)(x.i + 1), x => x.c)),
            Points = ReadOnlyDictionary<uint, S101PointRecord>.Empty,
            CurveSegments = ReadOnlyDictionary<uint, S101CurveSegmentRecord>.Empty,
            CompositeCurves = ReadOnlyDictionary<uint, S101CompositeCurveRecord>.Empty,
            Surfaces = ReadOnlyDictionary<uint, S101SurfaceRecord>.Empty,
            Features = [feature],
            InformationTypes = ReadOnlyDictionary<uint, S101InformationRecord>.Empty,
            InformationTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            InformationAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            FeatureAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            RoleCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        };
        return (document, feature);
    }
}
