using System.Text;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S122.DataModel;

namespace EncDotNet.S100.Datasets.S122.Tests;

/// <summary>
/// Tests for the strongly-typed
/// <see cref="S122MarineProtectedAreaDataset"/> projection that sits
/// alongside the feature-bag <see cref="S122Dataset"/>. Mirrors the
/// shape of the typed-model tests for S-124 / S-125 / S-128 / S-201.
/// </summary>
public class DataModelTests
{
    private const string TestDataDir = "TestData";
    private const string SampleFile = "122TESTDATASET.gml";

    private static S122Dataset Parse(string gml)
    {
        var bytes = Encoding.UTF8.GetBytes(gml);
        using var stream = new MemoryStream(bytes);
        return S122Dataset.Open(stream);
    }

    private static string Wrap(string memberFragments) => $$"""
        <?xml version="1.0" encoding="UTF-8"?>
        <S122:Dataset gml:id="ds1"
            xmlns:S122="http://www.iho.int/S122/1.0"
            xmlns:S100="http://www.iho.int/s100gml/5.0"
            xmlns:gml="http://www.opengis.net/gml/3.2"
            xmlns:xlink="http://www.w3.org/1999/xlink">
            <gml:boundedBy>
                <gml:Envelope srsName="EPSG:4326">
                    <gml:lowerCorner>-90 -180</gml:lowerCorner>
                    <gml:upperCorner>90 180</gml:upperCorner>
                </gml:Envelope>
            </gml:boundedBy>
            <S100:DatasetIdentificationInformation>
                <S100:productIdentifier>INT.IHO.S-122.1.0.0</S100:productIdentifier>
            </S100:DatasetIdentificationInformation>
            <S122:members>
                {{memberFragments}}
            </S122:members>
        </S122:Dataset>
        """;

    private const string MpaWithAuthorityRef = """
        <S122:MarineProtectedArea gml:id="MPA1">
            <S122:categoryOfMarineProtectedArea>1</S122:categoryOfMarineProtectedArea>
            <S122:restriction>3</S122:restriction>
            <S122:status>5</S122:status>
            <S122:jurisdiction>National</S122:jurisdiction>
            <S122:designation>RAMSAR</S122:designation>
            <S122:geometry>
                <S100:surfaceProperty>
                    <gml:Polygon srsName="EPSG:4326">
                        <gml:exterior>
                            <gml:LinearRing>
                                <gml:posList>0 0 0 1 1 1 1 0 0 0</gml:posList>
                            </gml:LinearRing>
                        </gml:exterior>
                    </gml:Polygon>
                </S100:surfaceProperty>
            </S122:geometry>
            <S122:theAuthority xlink:href="#AUTH1"/>
        </S122:MarineProtectedArea>
        <S122:Authority gml:id="AUTH1">
            <S122:categoryOfAuthority>2</S122:categoryOfAuthority>
            <S122:textContent>Port Authority</S122:textContent>
        </S122:Authority>
        """;

    [Fact]
    public void From_KeepsTheHolesOfASurface()
    {
        var ds = Parse(Wrap("""
            <S122:RestrictedArea gml:id="RA1">
                <S122:restriction>7</S122:restriction>
                <S122:geometry>
                    <S100:surfaceProperty>
                        <gml:Polygon srsName="EPSG:4326">
                            <gml:exterior>
                                <gml:LinearRing>
                                    <gml:posList>0 0 0 4 4 4 4 0 0 0</gml:posList>
                                </gml:LinearRing>
                            </gml:exterior>
                            <gml:interior>
                                <gml:LinearRing>
                                    <gml:posList>1 1 3 1 3 3 1 3 1 1</gml:posList>
                                </gml:LinearRing>
                            </gml:interior>
                        </gml:Polygon>
                    </S100:surfaceProperty>
                </S122:geometry>
            </S122:RestrictedArea>
            """));

        var area = Assert.IsType<S122RestrictedArea>(Assert.Single(S122MarineProtectedAreaDataset.From(ds, out _).Features));

        Assert.Equal(5, area.Coordinates.Count);
        var hole = Assert.Single(area.InteriorRings);
        Assert.Equal(new GeoPosition(1, 1), hole[0]);
        Assert.Equal(new GeoPosition(3, 1), hole[1]);
        Assert.Equal(5, hole.Count);
    }

    [Fact]
    public void From_ProjectsMpaAttributes()
    {
        var ds = Parse(Wrap(MpaWithAuthorityRef));
        var typed = S122MarineProtectedAreaDataset.From(ds, out var diags);

        var mpa = Assert.Single(typed.MarineProtectedAreas);
        Assert.Equal("MPA1", mpa.Id);
        Assert.Equal(1, mpa.CategoryOfMarineProtectedArea);
        Assert.Equal(3, mpa.Restriction);
        Assert.Equal(5, mpa.Status);
        Assert.Equal("National", mpa.Jurisdiction);
        Assert.Equal("RAMSAR", mpa.Designation);
        Assert.Equal(S122GeometryKind.Surface, mpa.GeometryKind);
        Assert.NotEmpty(mpa.Coordinates);
        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void From_ResolvesAuthorityXlink()
    {
        var ds = Parse(Wrap(MpaWithAuthorityRef));
        var typed = S122MarineProtectedAreaDataset.From(ds, out _);

        var mpa = Assert.Single(typed.MarineProtectedAreas);
        var infoRef = Assert.Single(mpa.InformationReferences);
        Assert.Equal("theAuthority", infoRef.Role);
        var auth = Assert.IsType<S122Authority>(infoRef.Target);
        Assert.Equal("AUTH1", auth.Id);
        Assert.Equal(2, auth.CategoryOfAuthority);
        Assert.Equal("Port Authority", auth.TextContent);
    }

    [Fact]
    public void From_UnresolvedXlink_ReportsDiagnostic()
    {
        const string gml = """
            <S122:RestrictedArea gml:id="RA1">
                <S122:categoryOfRestrictedArea>4</S122:categoryOfRestrictedArea>
                <S122:geometry>
                    <S100:surfaceProperty>
                        <gml:Polygon srsName="EPSG:4326">
                            <gml:exterior>
                                <gml:LinearRing>
                                    <gml:posList>0 0 0 1 1 1 1 0 0 0</gml:posList>
                                </gml:LinearRing>
                            </gml:exterior>
                        </gml:Polygon>
                    </S100:surfaceProperty>
                </S122:geometry>
                <S122:theAuthority xlink:href="#MISSING"/>
            </S122:RestrictedArea>
            """;
        var ds = Parse(Wrap(gml));
        var typed = S122MarineProtectedAreaDataset.From(ds, out var diags);

        var ra = Assert.Single(typed.RestrictedAreas);
        Assert.Empty(ra.InformationReferences);
        Assert.Contains(diags, d => d.Code == "xlink.unresolved" && d.RelatedId == "RA1");
    }

    [Fact]
    public void From_UnparseableInt_ReportsDiagnosticAndPreservesRawInExtra()
    {
        const string gml = """
            <S122:RestrictedArea gml:id="RA2">
                <S122:restriction>not-a-number</S122:restriction>
            </S122:RestrictedArea>
            """;
        var ds = Parse(Wrap(gml));
        var typed = S122MarineProtectedAreaDataset.From(ds, out var diags);

        var ra = Assert.Single(typed.RestrictedAreas);
        Assert.Null(ra.Restriction);
        Assert.Contains(diags, d =>
            d.Code == "attribute.parse.int" &&
            d.RelatedId == "RA2" &&
            d.RelatedAttribute == "restriction");
    }

    [Fact]
    public void From_EmptyDataset_Throws()
    {
        const string gml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <S122:Dataset gml:id="ds_empty"
                xmlns:S122="http://www.iho.int/S122/1.0"
                xmlns:S100="http://www.iho.int/s100gml/5.0"
                xmlns:gml="http://www.opengis.net/gml/3.2"
                xmlns:xlink="http://www.w3.org/1999/xlink">
                <S100:DatasetIdentificationInformation>
                    <S100:productIdentifier>INT.IHO.S-122.1.0.0</S100:productIdentifier>
                </S100:DatasetIdentificationInformation>
                <S122:members/>
            </S122:Dataset>
            """;
        var ds = Parse(gml);
        Assert.Throws<InvalidOperationException>(() =>
            S122MarineProtectedAreaDataset.From(ds, out _));
    }

    [Fact]
    public void From_ProjectsTextPlacementAttributes()
    {
        const string gml = """
            <S122:TextPlacement gml:id="TP1">
                <S122:textOffsetBearing>45.5</S122:textOffsetBearing>
                <S122:textOffsetDistance>10.0</S122:textOffsetDistance>
                <S122:textRotation>90</S122:textRotation>
                <S122:textType>1</S122:textType>
                <S122:geometry>
                    <S100:pointProperty>
                        <gml:Point srsName="EPSG:4326">
                            <gml:pos>10 20</gml:pos>
                        </gml:Point>
                    </S100:pointProperty>
                </S122:geometry>
            </S122:TextPlacement>
            """;
        var ds = Parse(Wrap(gml));
        var typed = S122MarineProtectedAreaDataset.From(ds, out _);

        var tp = Assert.Single(typed.Features.OfType<S122TextPlacement>());
        Assert.Equal(45.5, tp.TextOffsetBearing);
        Assert.Equal(10.0, tp.TextOffsetDistance);
        Assert.Equal(90.0, tp.TextRotation);
        Assert.Equal(1, tp.TextType);
        Assert.Equal(S122GeometryKind.Point, tp.GeometryKind);
    }

    [Fact]
    public void From_ProjectsRegulationInformationType()
    {
        const string gml = """
            <S122:Regulations gml:id="REG1">
                <S122:categoryOfAuthority>3</S122:categoryOfAuthority>
                <S122:rxNCode>R-42</S122:rxNCode>
                <S122:textContent>No anchoring</S122:textContent>
            </S122:Regulations>
            """;
        var ds = Parse(Wrap(gml));
        var typed = S122MarineProtectedAreaDataset.From(ds, out _);

        var reg = Assert.Single(typed.InformationTypes.OfType<S122Regulations>());
        Assert.Equal(3, reg.CategoryOfAuthority);
        Assert.Equal("R-42", reg.RxNCode);
        Assert.Equal("No anchoring", reg.TextContent);
        Assert.Equal("Regulations", reg.TypeCode);
    }

    [Fact]
    public void From_UnknownAttributesPreservedInExtraAttributes()
    {
        const string gml = """
            <S122:RestrictedArea gml:id="RA3">
                <S122:restriction>3</S122:restriction>
                <S122:someFutureAttribute>future-value</S122:someFutureAttribute>
            </S122:RestrictedArea>
            """;
        var ds = Parse(Wrap(gml));
        var typed = S122MarineProtectedAreaDataset.From(ds, out _);

        var ra = Assert.Single(typed.RestrictedAreas);
        Assert.Equal(3, ra.Restriction);
        Assert.True(ra.ExtraAttributes.ContainsKey("someFutureAttribute"));
        Assert.Equal("future-value", ra.ExtraAttributes["someFutureAttribute"]);
    }

    [Fact]
    public void From_OfficialSample_RoundTrips()
    {
        var path = Path.Combine(TestDataDir, SampleFile);
        Assert.True(File.Exists(path), $"Test data file not found: {path}");

        var ds = S122Dataset.Open(path);
        var typed = S122MarineProtectedAreaDataset.From(ds, out var diags);

        Assert.Equal(ds.Features.Count, typed.Features.Count);
        Assert.Equal(ds.InformationTypes.Count, typed.InformationTypes.Count);
        Assert.NotNull(typed.ProductIdentifier);
        // Sample is xlink-free, so no unresolved-reference diagnostics.
        Assert.DoesNotContain(diags, d => d.Code == "xlink.unresolved");
    }

    [Fact]
    public void From_ReadsFeatureNameAndDateRangesAsComplexAttributes()
    {
        // S-122 FC 2.0.0: featureName (language, name, nameUsage),
        // fixedDateRange and periodicDateRange (dateStart, dateEnd as
        // S100_TruncatedDate, wrapped in an S-100 GML 5.0 element).
        const string gml = """
            <S122:MarineProtectedArea gml:id="MPA2">
                <S122:featureName>
                    <S122:language>fra</S122:language>
                    <S122:name>Réserve</S122:name>
                    <S122:nameUsage>2</S122:nameUsage>
                </S122:featureName>
                <S122:featureName>
                    <S122:language>eng</S122:language>
                    <S122:name>Seal Sanctuary</S122:name>
                    <S122:nameUsage>1</S122:nameUsage>
                </S122:featureName>
                <S122:fixedDateRange>
                    <S122:dateStart><S100:date>2026-01-01</S100:date></S122:dateStart>
                </S122:fixedDateRange>
                <S122:periodicDateRange>
                    <S122:dateStart><S100:gMonthDay>--03-01</S100:gMonthDay></S122:dateStart>
                    <S122:dateEnd><S100:gMonthDay>--05-31</S100:gMonthDay></S122:dateEnd>
                </S122:periodicDateRange>
                <S122:periodicDateRange>
                    <S122:dateStart>--10-01</S122:dateStart>
                    <S122:dateEnd>--10-15</S122:dateEnd>
                </S122:periodicDateRange>
                <S122:status>5</S122:status>
            </S122:MarineProtectedArea>
            """;
        var typed = S122MarineProtectedAreaDataset.From(Parse(Wrap(gml)), out var diags);

        var mpa = Assert.Single(typed.MarineProtectedAreas);
        Assert.Equal(
            [new S122FeatureName("fra", "Réserve", 2), new S122FeatureName("eng", "Seal Sanctuary", 1)],
            mpa.FeatureNames);
        Assert.Equal("Seal Sanctuary", mpa.FeatureName);
        Assert.Equal(new S122DateRange("2026-01-01", null), mpa.FixedDateRange);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), mpa.FixedDateRange!.Start);
        Assert.Equal(
            [new S122DateRange("--03-01", "--05-31"), new S122DateRange("--10-01", "--10-15")],
            mpa.PeriodicDateRanges);
        Assert.Null(mpa.PeriodicDateRanges[0].Start);
        Assert.Equal(5, mpa.Status);
        Assert.DoesNotContain("featureName", mpa.ExtraAttributes.Keys);
        Assert.Empty(diags);
    }

    [Fact]
    public void From_InformationTypeFeatureName_IsComplex()
    {
        const string gml = """
            <S122:Authority gml:id="AUTH2">
                <S122:featureName>
                    <S122:language>eng</S122:language>
                    <S122:name>Conservation Authority</S122:name>
                </S122:featureName>
                <S122:categoryOfAuthority>12</S122:categoryOfAuthority>
            </S122:Authority>
            """;
        var typed = S122MarineProtectedAreaDataset.From(Parse(Wrap(gml)), out _);

        var authority = Assert.Single(typed.InformationTypes.OfType<S122Authority>());
        Assert.Equal([new S122FeatureName("eng", "Conservation Authority", null)], authority.FeatureNames);
        Assert.Equal("Conservation Authority", authority.FeatureName);
        Assert.Equal(12, authority.CategoryOfAuthority);
    }

    [Fact]
    public void From_LegacyFeatureNameForms_AreTolerated()
    {
        // A plain-text featureName, and Edition 1.0.0's displayName flag
        // (as in the UK trial dataset) in place of nameUsage.
        const string gml = """
            <S122:RestrictedArea gml:id="RA4">
                <S122:featureName>Plain name</S122:featureName>
                <S122:restriction>3</S122:restriction>
            </S122:RestrictedArea>
            <S122:RestrictedArea gml:id="RA5">
                <S122:featureName>
                    <S122:displayName>False</S122:displayName>
                    <S122:name>MCZ</S122:name>
                </S122:featureName>
                <S122:featureName>
                    <S122:displayName>True</S122:displayName>
                    <S122:name>Offshore Overfalls</S122:name>
                </S122:featureName>
                <S122:restriction>3</S122:restriction>
            </S122:RestrictedArea>
            """;
        var typed = S122MarineProtectedAreaDataset.From(Parse(Wrap(gml)), out _);

        Assert.Equal("Plain name", typed.RestrictedAreas[0].FeatureName);
        Assert.Equal([new S122FeatureName(null, "MCZ", 3), new S122FeatureName(null, "Offshore Overfalls", 1)], typed.RestrictedAreas[1].FeatureNames);
        Assert.Equal("Offshore Overfalls", typed.RestrictedAreas[1].FeatureName);
    }

    [Fact]
    public void From_PreservesMultiValuedRestrictionsAndCategories()
    {
        const string gml = """
            <S122:MarineProtectedArea gml:id="MPA_MULTI">
                <S122:restriction>1</S122:restriction>
                <S122:restriction>3</S122:restriction>
                <S122:restriction>27</S122:restriction>
                <S122:categoryOfRestrictedArea>4</S122:categoryOfRestrictedArea>
                <S122:categoryOfRestrictedArea>27</S122:categoryOfRestrictedArea>
            </S122:MarineProtectedArea>
            <S122:RestrictedArea gml:id="RA_MULTI">
                <S122:restriction>7</S122:restriction>
                <S122:restriction>14</S122:restriction>
                <S122:categoryOfRestrictedArea>9</S122:categoryOfRestrictedArea>
                <S122:categoryOfRestrictedArea>30</S122:categoryOfRestrictedArea>
            </S122:RestrictedArea>
            """;
        var typed = S122MarineProtectedAreaDataset.From(Parse(Wrap(gml)), out var diags);

        Assert.Empty(diags);

        var mpa = Assert.Single(typed.MarineProtectedAreas);
        Assert.Equal(1, mpa.Restriction);
        Assert.Equal([1, 3, 27], mpa.Restrictions);
        Assert.Equal(4, mpa.CategoryOfRestrictedArea);
        Assert.Equal([4, 27], mpa.CategoriesOfRestrictedArea);

        var ra = Assert.Single(typed.RestrictedAreas);
        Assert.Equal(7, ra.Restriction);
        Assert.Equal([7, 14], ra.Restrictions);
        Assert.Equal(9, ra.CategoryOfRestrictedArea);
        Assert.Equal([9, 30], ra.CategoriesOfRestrictedArea);
    }

    [Fact]
    public void From_ProjectsApplicabilityCargoListsAndVesselMeasurements()
    {
        const string gml = """
            <S122:Applicability gml:id="APP1">
                <S122:inBallast>false</S122:inBallast>
                <S122:categoryOfVessel>3</S122:categoryOfVessel>
                <S122:categoryOfCargo>4</S122:categoryOfCargo>
                <S122:categoryOfCargo>7</S122:categoryOfCargo>
                <S122:categoryOfDangerousOrHazardousCargo>1</S122:categoryOfDangerousOrHazardousCargo>
                <S122:categoryOfDangerousOrHazardousCargo>3</S122:categoryOfDangerousOrHazardousCargo>
                <S122:vesselMeasurementsSpecification>
                    <S122:comparisonOperator>2</S122:comparisonOperator>
                    <S122:vesselsCharacteristics>1</S122:vesselsCharacteristics>
                    <S122:vesselsCharacteristicsValue>150</S122:vesselsCharacteristicsValue>
                    <S122:vesselsCharacteristicsUnit>1</S122:vesselsCharacteristicsUnit>
                </S122:vesselMeasurementsSpecification>
                <S122:vesselMeasurementsSpecification>
                    <S122:comparisonOperator>1</S122:comparisonOperator>
                    <S122:vesselsCharacteristics>10</S122:vesselsCharacteristics>
                    <S122:vesselsCharacteristicsValue>5000</S122:vesselsCharacteristicsValue>
                    <S122:vesselsCharacteristicsUnit>6</S122:vesselsCharacteristicsUnit>
                </S122:vesselMeasurementsSpecification>
            </S122:Applicability>
            """;
        var typed = S122MarineProtectedAreaDataset.From(Parse(Wrap(gml)), out var diags);

        Assert.Empty(diags);
        var app = Assert.Single(typed.InformationTypes.OfType<S122Applicability>());
        Assert.False(app.InBallast);
        Assert.Equal(3, app.CategoryOfVessel);
        Assert.Equal(4, app.CategoryOfCargo);
        Assert.Equal([4, 7], app.CategoriesOfCargo);
        Assert.Equal(1, app.CategoryOfDangerousOrHazardousCargo);
        Assert.Equal([1, 3], app.CategoriesOfDangerousOrHazardousCargo);
        Assert.Equal(
            [
                new S122VesselMeasurement(2, 1, 150, 1),
                new S122VesselMeasurement(1, 10, 5000, 6),
            ],
            app.VesselMeasurements);
    }

    [Fact]
    public void From_ProjectsRxNDateRangesAndStructuredCodes()
    {
        const string gml = """
            <S122:Regulations gml:id="REG1">
                <S122:fixedDateRange>
                    <S122:dateStart>2026-01-01</S122:dateStart>
                    <S122:dateEnd>2026-12-31</S122:dateEnd>
                </S122:fixedDateRange>
                <S122:periodicDateRange>
                    <S122:dateStart>--04-01</S122:dateStart>
                    <S122:dateEnd>--09-30</S122:dateEnd>
                </S122:periodicDateRange>
                <S122:rxNCode>
                    <S122:categoryOfRxN>4</S122:categoryOfRxN>
                    <S122:actionOrActivity>8</S122:actionOrActivity>
                    <S122:headline>Seasonal whale protection speed limit</S122:headline>
                </S122:rxNCode>
                <S122:textContent>
                    <S122:information>
                        <S122:text>Vessels must not exceed 10 knots.</S122:text>
                    </S122:information>
                </S122:textContent>
            </S122:Regulations>
            <S122:Restrictions gml:id="RES1">
                <S122:rxNCode>LEGACY-CODE</S122:rxNCode>
                <S122:textContent>No anchoring</S122:textContent>
            </S122:Restrictions>
            """;
        var typed = S122MarineProtectedAreaDataset.From(Parse(Wrap(gml)), out var diags);

        Assert.Empty(diags);

        var reg = Assert.Single(typed.InformationTypes.OfType<S122Regulations>());
        Assert.Equal(new S122DateRange("2026-01-01", "2026-12-31"), reg.FixedDateRange);
        Assert.Equal([new S122DateRange("--04-01", "--09-30")], reg.PeriodicDateRanges);
        Assert.Equal([new S122RxNCode(4, 8, "Seasonal whale protection speed limit")], reg.RxNCodes);
        Assert.Equal("Vessels must not exceed 10 knots.", reg.TextContent);

        var res = Assert.Single(typed.InformationTypes.OfType<S122Restrictions>());
        Assert.Equal("LEGACY-CODE", res.RxNCode);
        Assert.Empty(res.RxNCodes);
        Assert.Equal("No anchoring", res.TextContent);
    }
}
