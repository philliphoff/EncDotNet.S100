using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.Tracking.Watch;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

public sealed class ChartComplianceZoneSourceTests
{
    [Fact]
    public void S101_extracts_TSS_parts_restricted_areas_speed_limits_and_dimension_limits()
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSurface("TrafficSeparationSchemeLanePart", Box(50.0, 0.0, 50.1, 0.1), [],
            FeatureAttribute.FeatureName("Northbound Lane"),
            FeatureAttribute.Number("orientationValue", 15),
            new FeatureAttribute("vesselSpeedLimit", "",
                [new FeatureAttribute("speedLimit", "12"), new FeatureAttribute("speedUnits", "4"), new FeatureAttribute("vesselClass", "Tankers")]));
        builder.AddSurface("TrafficSeparationSchemeLanePart", Box(50.1, 0.0, 50.2, 0.1), []); // omnidirectional
        builder.AddSurface("SeparationZoneOrLine", Box(50.0, 0.1, 50.2, 0.12), []);
        builder.AddCurve("SeparationZoneOrLine", [new GeoPosition(50.0, 0.13), new GeoPosition(50.2, 0.13)]); // curve ignored
        builder.AddSurface("TrafficSeparationSchemeCrossing", Box(50.2, 0.0, 50.25, 0.1), []);
        builder.AddSurface("TrafficSeparationSchemeRoundabout", Box(50.25, 0.0, 50.3, 0.1), []);
        builder.AddSurface("PrecautionaryArea", Box(50.3, 0.0, 50.35, 0.1), []);
        builder.AddSurface("InshoreTrafficZone", Box(50.0, 0.15, 50.2, 0.2), []);
        builder.AddSurface("RestrictedAreaNavigational", Box(50.4, 0.0, 50.45, 0.1), [],
            new FeatureAttribute("restriction", "7"),
            new FeatureAttribute("categoryOfRestrictedArea", "1"),
            new FeatureAttribute("fixedDateRange", "", [new FeatureAttribute("dateStart", "2026-01-01"), new FeatureAttribute("dateEnd", "2026-12-31")]),
            new FeatureAttribute("periodicDateRange", "", [new FeatureAttribute("dateStart", "--05-01"), new FeatureAttribute("dateEnd", "--08-31")]));
        builder.AddSurface("Fairway", Box(50.45, 0.0, 50.5, 0.1), [],
            new FeatureAttribute("vesselSpeedLimit", "", [new FeatureAttribute("speedLimit", "18"), new FeatureAttribute("speedUnits", "2")]),
            new FeatureAttribute("vesselSpeedLimit", "", [new FeatureAttribute("speedLimit", "10"), new FeatureAttribute("speedUnits", "3")]));
        builder.AddSurface("Fairway", Box(50.5, 0.0, 50.55, 0.1), []); // plain fairway without compliance attributes -> skipped
        builder.AddSurface("MooringArea", Box(50.55, 0.0, 50.6, 0.1), [],
            FeatureAttribute.Number("maximumPermittedDraught", 9.5),
            FeatureAttribute.Number("maximumPermittedVesselLength", 180));

        var source = ChartComplianceZoneSource.FromDatasets([LoadedS101("enc1", builder, new BoundingBox(50.0, 0.0, 50.6, 0.2))]);
        var zones = source.GetZones().Zones;

        var directedLane = Assert.Single(zones, z => z.Kind == ComplianceZoneKind.TssLane && !z.IsOmnidirectional);
        Assert.Equal("Northbound Lane", directedLane.Name);
        Assert.Equal(15.0, directedLane.Orientation!.Value.TotalDegrees, 6);
        var laneLimit = Assert.Single(directedLane.SpeedLimits);
        Assert.Equal(12.0, laneLimit.MaximumSpeed.TotalKnots, 6);
        Assert.Equal("Tankers", laneLimit.VesselClass);

        var omniLane = Assert.Single(zones, z => z.Kind == ComplianceZoneKind.TssLane && z.IsOmnidirectional);
        Assert.Null(omniLane.Orientation);

        Assert.Single(zones, z => z.Kind == ComplianceZoneKind.SeparationZone);
        Assert.Single(zones, z => z.Kind == ComplianceZoneKind.TssCrossing);
        Assert.Single(zones, z => z.Kind == ComplianceZoneKind.TssRoundabout);
        Assert.Single(zones, z => z.Kind == ComplianceZoneKind.PrecautionaryArea);
        Assert.Single(zones, z => z.Kind == ComplianceZoneKind.InshoreTrafficZone);

        var legacyRestricted = Assert.Single(zones, z => z.Source?.FeatureType == "RestrictedArea");
        Assert.Equal(ComplianceZoneKind.RestrictedArea, legacyRestricted.Kind);
        Assert.Equal([7], legacyRestricted.Restrictions);
        Assert.Equal([1], legacyRestricted.Categories);
        Assert.Equal(new S100DateRange("2026-01-01", "2026-12-31"), legacyRestricted.FixedDateRange);
        Assert.Equal([new S100DateRange("--05-01", "--08-31")], legacyRestricted.PeriodicDateRanges);

        var speedFairway = Assert.Single(zones, z => z.Kind == ComplianceZoneKind.SpeedZone);
        Assert.Equal(2, speedFairway.SpeedLimits.Count);
        Assert.Equal(Speed.FromKilometresPerHour(18).TotalMetresPerSecond, speedFairway.SpeedLimits[0].MaximumSpeed.TotalMetresPerSecond, 6);
        Assert.Equal(10 * 1609.344 / 3600.0, speedFairway.SpeedLimits[1].MaximumSpeed.TotalMetresPerSecond, 6);

        var mooring = Assert.Single(zones, z => z.Source?.FeatureType == "MooringArea");
        Assert.Equal(9.5, mooring.MaximumPermittedDraught!.Value.TotalMetres, 6);
        Assert.Equal(180.0, mooring.MaximumPermittedLength!.Value.TotalMetres, 6);

        // Plain fairway and curve SeparationZoneOrLine must not appear.
        Assert.Single(zones, z => z.Source?.FeatureType == "Fairway");
    }

    [Fact]
    public void S101_overlapping_scale_bands_deduplicate_by_finest_cell_rank()
    {
        var coarseBuilder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        coarseBuilder.AddSurface("DataCoverage", Box(50.0, 0.0, 51.0, 1.0), [],
            new FeatureAttribute("minimumDisplayScale", "350000"),
            new FeatureAttribute("maximumDisplayScale", "90000"));
        coarseBuilder.AddSurface("TrafficSeparationSchemeLanePart", Box(50.2, 0.2, 50.3, 0.3), [],
            FeatureAttribute.FeatureName("Coarse Lane"),
            FeatureAttribute.Number("orientationValue", 90));
        coarseBuilder.AddSurface("RestrictedArea", Box(50.7, 0.7, 50.8, 0.8), [],
            FeatureAttribute.FeatureName("Coarse Only Area"),
            new FeatureAttribute("restriction", "7"));
        coarseBuilder.AddSurface("PrecautionaryArea", Box(50.35, 0.35, 50.6, 0.6), [],
            FeatureAttribute.FeatureName("Straddling Coarse Area"));

        var fineBuilder = new S101DocumentBuilder(agency: 550, subdivision: 2);
        fineBuilder.AddSurface("DataCoverage", Box(50.1, 0.1, 50.4, 0.4), [],
            new FeatureAttribute("minimumDisplayScale", "22000"),
            new FeatureAttribute("maximumDisplayScale", "4000"));
        fineBuilder.AddSurface("TrafficSeparationSchemeLanePart", Box(50.2, 0.2, 50.3, 0.3), [],
            FeatureAttribute.FeatureName("Fine Lane"),
            FeatureAttribute.Number("orientationValue", 90));

        var coarse = LoadedS101("101COARSE", coarseBuilder, new BoundingBox(50.0, 0.0, 51.0, 1.0));
        var fine = LoadedS101("101FINE", fineBuilder, new BoundingBox(50.1, 0.1, 50.4, 0.4));

        var source = ChartComplianceZoneSource.FromDatasets([coarse, fine]);
        var all = source.GetZones().Zones;

        // Coarse lane wholly inside fine cell is suppressed; fine lane, coarse-only area, and straddling area remain.
        Assert.DoesNotContain(all, z => z.Name == "Coarse Lane");
        Assert.Contains(all, z => z.Name == "Fine Lane");
        Assert.Contains(all, z => z.Name == "Coarse Only Area");
        Assert.Contains(all, z => z.Name == "Straddling Coarse Area");

        // At a position inside the fine cell, only fine cell zones apply (even the straddling coarse area is suppressed there).
        var atOverlap = source.GetZonesAt(new GeoPosition(50.38, 0.38));
        Assert.DoesNotContain(atOverlap, z => z.Name == "Straddling Coarse Area");

        // Outside the fine cell, the straddling coarse area applies.
        var outsideFine = source.GetZonesAt(new GeoPosition(50.5, 0.5));
        Assert.Contains(outsideFine, z => z.Name == "Straddling Coarse Area");
    }

    [Fact]
    public void S122_extracts_holes_multivalued_restrictions_applicability_and_rxn_summary()
    {
        const string gml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <S122:Dataset gml:id="DS_MPA"
                xmlns:S122="http://www.iho.int/S122/1.0"
                xmlns:S100="http://www.iho.int/s100gml/5.0"
                xmlns:gml="http://www.opengis.net/gml/3.2"
                xmlns:xlink="http://www.w3.org/1999/xlink">
                <gml:boundedBy>
                    <gml:Envelope srsName="EPSG:4326">
                        <gml:lowerCorner>50 0</gml:lowerCorner>
                        <gml:upperCorner>52 2</gml:upperCorner>
                    </gml:Envelope>
                </gml:boundedBy>
                <S122:members>
                    <S122:MarineProtectedArea gml:id="MPA1">
                        <S122:featureName>
                            <S122:language>eng</S122:language>
                            <S122:name>Whale Sanctuary</S122:name>
                            <S122:nameUsage>1</S122:nameUsage>
                        </S122:featureName>
                        <S122:restriction>1</S122:restriction>
                        <S122:restriction>27</S122:restriction>
                        <S122:categoryOfRestrictedArea>4</S122:categoryOfRestrictedArea>
                        <S122:categoryOfRestrictedArea>27</S122:categoryOfRestrictedArea>
                        <S122:geometry>
                            <S100:surfaceProperty>
                                <gml:Polygon srsName="EPSG:4326">
                                    <gml:exterior>
                                        <gml:LinearRing>
                                            <gml:posList>50 0 50 2 52 2 52 0 50 0</gml:posList>
                                        </gml:LinearRing>
                                    </gml:exterior>
                                    <gml:interior>
                                        <gml:LinearRing>
                                            <gml:posList>50.5 0.5 51.5 0.5 51.5 1.5 50.5 1.5 50.5 0.5</gml:posList>
                                        </gml:LinearRing>
                                    </gml:interior>
                                </gml:Polygon>
                            </S100:surfaceProperty>
                        </S122:geometry>
                        <S122:theRxN xlink:href="#REG1"/>
                    </S122:MarineProtectedArea>
                    <S122:Regulations gml:id="REG1">
                        <S122:periodicDateRange>
                            <S122:dateStart>--06-01</S122:dateStart>
                            <S122:dateEnd>--09-30</S122:dateEnd>
                        </S122:periodicDateRange>
                        <S122:rxNCode>
                            <S122:categoryOfRxN>4</S122:categoryOfRxN>
                            <S122:actionOrActivity>8</S122:actionOrActivity>
                            <S122:headline>Whale protection zone</S122:headline>
                        </S122:rxNCode>
                        <S122:textContent>
                            <S122:information>
                                <S122:text>Mandatory slow-down to 10 kt.</S122:text>
                            </S122:information>
                        </S122:textContent>
                        <S122:isApplicableTo xlink:href="#APP1"/>
                    </S122:Regulations>
                    <S122:Applicability gml:id="APP1">
                        <S122:inBallast>false</S122:inBallast>
                        <S122:categoryOfVessel>3</S122:categoryOfVessel>
                        <S122:categoryOfCargo>7</S122:categoryOfCargo>
                        <S122:vesselMeasurementsSpecification>
                            <S122:comparisonOperator>2</S122:comparisonOperator>
                            <S122:vesselsCharacteristics>1</S122:vesselsCharacteristics>
                            <S122:vesselsCharacteristicsValue>20</S122:vesselsCharacteristicsValue>
                            <S122:vesselsCharacteristicsUnit>1</S122:vesselsCharacteristicsUnit>
                        </S122:vesselMeasurementsSpecification>
                        <S122:vesselMeasurementsSpecification>
                            <S122:comparisonOperator>2</S122:comparisonOperator>
                            <S122:vesselsCharacteristics>10</S122:vesselsCharacteristics>
                            <S122:vesselsCharacteristicsValue>300</S122:vesselsCharacteristicsValue>
                            <S122:vesselsCharacteristicsUnit>6</S122:vesselsCharacteristicsUnit>
                        </S122:vesselMeasurementsSpecification>
                    </S122:Applicability>
                </S122:members>
            </S122:Dataset>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(gml));
        var dataset = new LoadedDataset(
            new DatasetId("s122-mpa"),
            SpecRef.Parse("S-122/2.0.0"),
            new BoundingBox(50, 0, 52, 2),
            null,
            new S122DatasetData(S122Dataset.Open(stream)));

        var zone = Assert.Single(ChartComplianceZoneSource.FromDatasets([dataset]).GetZones().Zones);
        Assert.Equal(ComplianceZoneKind.MarineProtectedArea, zone.Kind);
        Assert.Equal("S-122", zone.SourceProduct);
        Assert.Equal("Whale Sanctuary", zone.Name);
        Assert.Equal([1, 27], zone.Restrictions);
        Assert.Equal([4, 27], zone.Categories);
        Assert.Equal([new S100DateRange("--06-01", "--09-30")], zone.PeriodicDateRanges);
        Assert.True(zone.Contains(new GeoPosition(50.2, 0.2)));
        Assert.False(zone.Contains(new GeoPosition(51.0, 1.0))); // inside hole
        Assert.Contains("Whale protection zone", zone.Summary);
        Assert.Contains("Mandatory slow-down to 10 kt.", zone.Summary);

        Assert.NotNull(zone.Applicability);
        Assert.False(zone.Applicability.InBallast);
        Assert.Equal(20.0, zone.Applicability.MinimumLength!.Value.TotalMetres, 6);
        Assert.Equal(300.0, zone.Applicability.MinimumGrossTonnage!.Value, 6);
        Assert.Contains(80, zone.Applicability.ShipTypes); // tanker
        Assert.Equal([7], zone.Applicability.CargoCategories);
    }

    [Fact]
    public void S124_filters_withdrawn_warnings_preserves_holes_and_classifies_closures()
    {
        var activeClosure = LoadedS124("w-active", BuildS124Warning(
            number: 101,
            year: 2026,
            published: "2026-05-01T00:00:00Z",
            restriction: 7,
            typeCode: 120,
            typeLabel: "Firing Exercise",
            dateStart: "2026-05-01",
            dateEnd: "2026-05-10",
            includeHole: true));

        var activeCaution = LoadedS124("w-caution", BuildS124Warning(
            number: 102,
            year: 2026,
            published: "2026-05-01T00:00:00Z",
            restriction: null,
            typeCode: 65,
            typeLabel: "Cable Operations",
            dateStart: "2026-05-01",
            dateEnd: "2026-05-10",
            includeHole: false));

        var cancelledWarning = LoadedS124("w-cancelled", BuildS124Warning(
            number: 103,
            year: 2026,
            published: "2026-05-01T00:00:00Z",
            restriction: 7,
            typeCode: 111,
            typeLabel: "Exclusion Zone",
            dateStart: "2026-05-01",
            dateEnd: "2026-05-10",
            includeHole: false));

        var cancellation = LoadedS124("w-cancel-103", BuildS124Cancellation(
            number: 104,
            year: 2026,
            published: "2026-05-03T00:00:00Z",
            cancelsNumber: 103,
            cancelsYear: 2026));

        var source = ChartComplianceZoneSource.FromDatasets([activeClosure, activeCaution, cancelledWarning, cancellation]);

        // Before cancellation publication time, all 3 warnings are active.
        var beforeCancel = source.GetZones(at: new DateTimeOffset(2026, 5, 2, 12, 0, 0, TimeSpan.Zero)).Zones;
        Assert.Equal(3, beforeCancel.Count);

        // After cancellation publication time, warning 103 is withdrawn.
        var afterCancel = source.GetZones(at: new DateTimeOffset(2026, 5, 4, 12, 0, 0, TimeSpan.Zero)).Zones;
        Assert.Equal(2, afterCancel.Count);
        Assert.DoesNotContain(afterCancel, z => z.Source?.DatasetId == "w-cancelled");

        var closure = Assert.Single(afterCancel, z => z.Source?.DatasetId == "w-active");
        Assert.Equal(ComplianceZoneKind.NavigationalWarning, closure.Kind);
        Assert.True(closure.IsClosureWarning);
        Assert.Equal([7], closure.Restrictions);
        Assert.Equal(120, closure.NavwarnTypeCode);
        Assert.Equal("NAVAREA I 101/26", closure.WarningLabel);
        Assert.True(closure.Contains(new GeoPosition(50.2, 0.2)));
        Assert.False(closure.Contains(new GeoPosition(51.0, 1.0))); // inside hole

        var caution = Assert.Single(afterCancel, z => z.Source?.DatasetId == "w-caution");
        Assert.False(caution.IsClosureWarning);
        Assert.Equal(65, caution.NavwarnTypeCode);
        Assert.Empty(caution.Restrictions);
    }

    [Fact]
    public void S124WarningInfo_populates_Restrictions_and_NavwarnTypeCode()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(BuildS124Warning(
            number: 205,
            year: 2026,
            published: "2026-05-01T00:00:00Z",
            restriction: 14,
            typeCode: 111,
            typeLabel: "Exclusion Zone",
            dateStart: "2026-05-01",
            dateEnd: "2026-05-10",
            includeHole: true)));
        var typed = EncDotNet.S100.Datasets.S124.DataModel.S124NavigationalWarning.From(S124Dataset.Open(stream), out _);
        var info = EncDotNet.S100.Datasets.Pipelines.S124WarningInfo.From(typed, Assert.Single(typed.Parts));

        Assert.Equal(111, info.NavwarnTypeCode);
        Assert.Equal([14], info.Restrictions);
    }

    private static LoadedDataset LoadedS101(string id, S101DocumentBuilder builder, BoundingBox bounds)
    {
        var document = builder.Build(new S101DatasetIdentification
        {
            DatasetName = $"{id}.000",
            DatasetTitle = "Synthetic compliance cell. Not for navigation.",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
        });
        return new LoadedDataset(
            new DatasetId(id),
            SpecRef.Parse("S-101/2.0.0"),
            bounds,
            null,
            new S101DatasetData(S101Dataset.FromDocument(document)));
    }

    private static LoadedDataset LoadedS124(string id, string gml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(gml));
        return new LoadedDataset(
            new DatasetId(id),
            SpecRef.Parse("S-124/2.0.0"),
            new BoundingBox(50, 0, 52, 2),
            null,
            new S124DatasetData(S124Dataset.Open(stream)));
    }

    private static string BuildS124Warning(
        int number,
        int year,
        string published,
        int? restriction,
        int typeCode,
        string typeLabel,
        string dateStart,
        string dateEnd,
        bool includeHole)
    {
        var restrictionXml = restriction is { } r ? $"<S124:restriction>{r}</S124:restriction>" : string.Empty;
        var holeXml = includeHole
            ? """
              <gml:interior>
                  <gml:LinearRing>
                      <gml:posList>50.5 0.5 51.5 0.5 51.5 1.5 50.5 1.5 50.5 0.5</gml:posList>
                  </gml:LinearRing>
              </gml:interior>
              """
            : string.Empty;

        return $$"""
            <?xml version="1.0" encoding="UTF-8"?>
            <S124:Dataset gml:id="DS_{{number}}"
                xmlns:S124="http://www.iho.int/S124/2.0"
                xmlns:S100="http://www.iho.int/s100gml/5.0"
                xmlns:gml="http://www.opengis.net/gml/3.2"
                xmlns:xlink="http://www.w3.org/1999/xlink">
                <gml:boundedBy>
                    <gml:Envelope srsName="EPSG:4326">
                        <gml:lowerCorner>50 0</gml:lowerCorner>
                        <gml:upperCorner>52 2</gml:upperCorner>
                    </gml:Envelope>
                </gml:boundedBy>
                <S124:imembers>
                    <S124:NavwarnPreamble gml:id="PRE_{{number}}">
                        <S124:messageSeriesIdentifier>
                            <S124:agencyResponsibleForProduction>UKHO</S124:agencyResponsibleForProduction>
                            <S124:nameOfSeries>NAVAREA I</S124:nameOfSeries>
                            <S124:warningNumber>{{number}}</S124:warningNumber>
                            <S124:warningType code="4">NAVAREA Navigational Warning</S124:warningType>
                            <S124:year>{{year}}</S124:year>
                        </S124:messageSeriesIdentifier>
                        <S124:publicationTime>{{published}}</S124:publicationTime>
                    </S124:NavwarnPreamble>
                </S124:imembers>
                <S124:members>
                    <S124:NavwarnPart gml:id="PART_{{number}}">
                        {{restrictionXml}}
                        <S124:fixedDateRange>
                            <S124:dateStart><S100:date>{{dateStart}}</S100:date></S124:dateStart>
                            <S124:dateEnd><S100:date>{{dateEnd}}</S100:date></S124:dateEnd>
                        </S124:fixedDateRange>
                        <S124:warningInformation>
                            <S124:information>
                                <S124:language>eng</S124:language>
                                <S124:text>Warning {{number}} details.</S124:text>
                            </S124:information>
                            <S124:navwarnTypeDetails code="{{typeCode}}">{{typeLabel}}</S124:navwarnTypeDetails>
                        </S124:warningInformation>
                        <S124:geometry>
                            <S100:surfaceProperty>
                                <gml:Polygon srsName="EPSG:4326">
                                    <gml:exterior>
                                        <gml:LinearRing>
                                            <gml:posList>50 0 50 2 52 2 52 0 50 0</gml:posList>
                                        </gml:LinearRing>
                                    </gml:exterior>
                                    {{holeXml}}
                                </gml:Polygon>
                            </S100:surfaceProperty>
                        </S124:geometry>
                    </S124:NavwarnPart>
                </S124:members>
            </S124:Dataset>
            """;
    }

    private static string BuildS124Cancellation(int number, int year, string published, int cancelsNumber, int cancelsYear) => $$"""
        <?xml version="1.0" encoding="UTF-8"?>
        <S124:Dataset gml:id="DS_CANCEL_{{number}}"
            xmlns:S124="http://www.iho.int/S124/2.0"
            xmlns:S100="http://www.iho.int/s100gml/5.0"
            xmlns:gml="http://www.opengis.net/gml/3.2">
            <S124:imembers>
                <S124:NavwarnPreamble gml:id="PRE_{{number}}">
                    <S124:messageSeriesIdentifier>
                        <S124:agencyResponsibleForProduction>UKHO</S124:agencyResponsibleForProduction>
                        <S124:nameOfSeries>NAVAREA I</S124:nameOfSeries>
                        <S124:warningNumber>{{number}}</S124:warningNumber>
                        <S124:warningType code="4">NAVAREA Navigational Warning</S124:warningType>
                        <S124:year>{{year}}</S124:year>
                    </S124:messageSeriesIdentifier>
                    <S124:publicationTime>{{published}}</S124:publicationTime>
                </S124:NavwarnPreamble>
                <S124:References gml:id="REF_{{number}}">
                    <S124:referenceCategory code="1">Warning Cancellation</S124:referenceCategory>
                    <S124:messageSeriesIdentifier>
                        <S124:nameOfSeries>NAVAREA I</S124:nameOfSeries>
                        <S124:warningNumber>{{cancelsNumber}}</S124:warningNumber>
                        <S124:year>{{cancelsYear}}</S124:year>
                    </S124:messageSeriesIdentifier>
                </S124:References>
            </S124:imembers>
        </S124:Dataset>
        """;

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];
}
