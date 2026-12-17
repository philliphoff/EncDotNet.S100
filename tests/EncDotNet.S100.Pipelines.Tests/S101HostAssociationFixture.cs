using EncDotNet.S100.Datasets.S101;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Builds the synthetic S-101 cell <c>tests/datasets/S101/Synthetic/101AA00HA0001.000</c>,
/// which pins how the Lua host answers association queries (S-100 Part 13
/// §13-8.2.1) on S-101 data (#2115).
/// </summary>
/// <remarks>
/// <para>
/// <b>Spatial information associations.</b> Two depth contours. The curve of
/// the first carries a <c>SpatialQuality</c> information association
/// (<c>SpatialAssociation</c> / <c>theQualityInformation</c>, S-101 FC) with
/// <c>qualityOfHorizontalMeasurement</c> 4 (approximated); the curve of the
/// second one with value 1 (surveyed). DEPCNT03 draws the first dashed and
/// the second solid.
/// </para>
/// <para>
/// <b>Role-filtered associations.</b> A <c>LightAllAround</c> on a
/// <c>Pile</c> also supports a <c>FogSignal</c>, so it has
/// <c>StructureEquipment</c> associations under both of the association's
/// roles: <c>theStructure</c> (the pile) and <c>theEquipment</c> (the fog
/// signal). The pile has a <c>TextAssociation</c> to a <c>TextPlacement</c>
/// with <c>textType</c> 1 and 2. When the light places its description,
/// PortrayalModel.lua asks for its <c>StructureEquipment</c> /
/// <c>theEquipment</c> associations: the fog signal only, which has no text
/// placement, so the description stays on the light. A host that ignored
/// the role would also return the pile and move the description to the
/// pile's text placement.
/// </para>
/// </remarks>
internal static class S101HostAssociationFixture
{
    /// <summary>The fixture's path under <c>tests/datasets</c>.</summary>
    public const string RelativePath = "S101/Synthetic/101AA00HA0001.000";

    /// <summary>The record id of the low-accuracy depth contour.</summary>
    public const uint LowAccuracyContourId = 2;

    /// <summary>The record id of the depth contour on a surveyed curve.</summary>
    public const uint SurveyedContourId = 3;

    /// <summary>The record id of the pile.</summary>
    public const uint PileId = 4;

    /// <summary>The record id of the light on the pile.</summary>
    public const uint LightId = 5;

    /// <summary>The record id of the fog signal on the light.</summary>
    public const uint FogSignalId = 6;

    /// <summary>The record id of the pile's text placement.</summary>
    public const uint TextPlacementId = 7;

    private const double Factor = 10_000_000;

    // Feature type codes (FTCS).
    private const ushort DataCoverageCode = 1;
    private const ushort DepthContourCode = 2;
    private const ushort PileCode = 3;
    private const ushort LightAllAroundCode = 4;
    private const ushort FogSignalCode = 5;
    private const ushort TextPlacementCode = 6;

    // Information type codes (ITCS).
    private const ushort SpatialQualityCode = 1;

    // Attribute codes (ATCS).
    private const ushort MinimumDisplayScaleCode = 1;
    private const ushort MaximumDisplayScaleCode = 2;
    private const ushort ValueOfDepthContourCode = 3;
    private const ushort QualityOfHorizontalMeasurementCode = 4;
    private const ushort ColourCode = 5;
    private const ushort RhythmOfLightCode = 6;
    private const ushort LightCharacteristicCode = 7;
    private const ushort TextTypeCode = 8;
    private const ushort CategoryOfFogSignalCode = 9;

    // Association codes (IACS, FACS) and roles (ARCS).
    private const ushort SpatialAssociationCode = 1;
    private const ushort StructureEquipmentCode = 1;
    private const ushort TextAssociationCode = 2;
    private const ushort TheQualityInformationRole = 1;
    private const ushort TheStructureRole = 2;
    private const ushort TheEquipmentRole = 3;
    private const ushort TheCartographicTextRole = 4;

    // RCNM values (S-100 Part 10a).
    private const byte PointName = 110;
    private const byte CurveName = 120;
    private const byte SurfaceName = 130;

    /// <summary>Builds the fixture's document.</summary>
    public static S101Document Build()
    {
        const double west = 10.0, south = 55.0, east = 10.04, north = 55.03;

        var points = new Dictionary<uint, S101PointRecord>
        {
            [1] = Point(1, west, south),
            [2] = Point(2, 10.005, 55.010),
            [3] = Point(3, 10.035, 55.010),
            [4] = Point(4, 10.005, 55.020),
            [5] = Point(5, 10.035, 55.020),
            [6] = Point(6, 10.020, 55.015),
            [7] = Point(7, 10.022, 55.017),
        };

        var curves = new Dictionary<uint, S101CurveSegmentRecord>
        {
            [1] = new()
            {
                RecordId = 1,
                PointAssociations = [new(PointName, 1, 1), new(PointName, 1, 2)],
                IntermediateCoordinates = [(Scaled(north), Scaled(west)), (Scaled(north), Scaled(east)), (Scaled(south), Scaled(east))],
                RecordVersion = 1,
                UpdateInstruction = S101UpdateInstruction.Insert,
            },
            [2] = Curve(2, 2, 3, (55.011, 10.020), new S101InformationAssociation(SpatialAssociationCode, 1, TheQualityInformationRole)),
            [3] = Curve(3, 4, 5, (55.021, 10.020), new S101InformationAssociation(SpatialAssociationCode, 2, TheQualityInformationRole)),
        };

        var surfaces = new Dictionary<uint, S101SurfaceRecord>
        {
            [1] = new()
            {
                RecordId = 1,
                RingAssociations = [new S101RingAssociation(CurveName, 1, 1, 1)],
                RecordVersion = 1,
                UpdateInstruction = S101UpdateInstruction.Insert,
            },
        };

        var information = new Dictionary<uint, S101InformationRecord>
        {
            [1] = SpatialQuality(1, "4"),
            [2] = SpatialQuality(2, "1"),
        };

        List<S101FeatureRecord> features =
        [
            Feature(1, DataCoverageCode, new(SurfaceName, 1, 1),
                [new(MinimumDisplayScaleCode, 1, "90000"), new(MaximumDisplayScaleCode, 1, "5000")]),
            Feature(LowAccuracyContourId, DepthContourCode, new(CurveName, 2, 1),
                [new(ValueOfDepthContourCode, 1, "10")]),
            Feature(SurveyedContourId, DepthContourCode, new(CurveName, 3, 1),
                [new(ValueOfDepthContourCode, 1, "20")]),
            Feature(PileId, PileCode, new(PointName, 6, 1), [],
                [
                    new(StructureEquipmentCode, LightId, TheEquipmentRole),
                    new(TextAssociationCode, TextPlacementId, TheCartographicTextRole),
                ]),
            Feature(LightId, LightAllAroundCode, new(PointName, 6, 1),
                [
                    new(ColourCode, 1, "4"),
                    new(RhythmOfLightCode, 1, ""),
                    new(LightCharacteristicCode, 1, "2", 2),
                ],
                [
                    new(StructureEquipmentCode, PileId, TheStructureRole),
                    new(StructureEquipmentCode, FogSignalId, TheEquipmentRole),
                ]),
            Feature(FogSignalId, FogSignalCode, new(PointName, 6, 1),
                [new(CategoryOfFogSignalCode, 1, "3")],
                [new(StructureEquipmentCode, LightId, TheStructureRole)]),
            Feature(TextPlacementId, TextPlacementCode, new(PointName, 7, 1),
                [new(TextTypeCode, 1, "1"), new(TextTypeCode, 2, "2")]),
        ];

        return new S101Document
        {
            Identification = new S101DatasetIdentification
            {
                RecordName = 10,
                RecordId = 1,
                EncodingSpecification = "S-100 Part 10a",
                EncodingSpecificationEdition = "5.2",
                ProductSpecification = "INT.IHO.S-101.2.0",
                ProductSpecificationEdition = "2.0.0",
                ApplicationProfile = "1",
                DatasetName = "101AA00HA0001.000",
                DatasetTitle = "Synthetic host association fixture",
                DatasetReferenceDate = "20261217",
                DatasetLanguage = "eng",
                DatasetAbstract = "Synthetic. Not for navigation.",
                DatasetEdition = "1",
            },
            StructureInfo = new S101DatasetStructureInfo
            {
                CoordinateMultiplicationFactorX = (uint)Factor,
                CoordinateMultiplicationFactorY = (uint)Factor,
                CoordinateMultiplicationFactorZ = 10,
            },
            FeatureTypeCatalogue = new Dictionary<ushort, string>
            {
                [DataCoverageCode] = "DataCoverage",
                [DepthContourCode] = "DepthContour",
                [PileCode] = "Pile",
                [LightAllAroundCode] = "LightAllAround",
                [FogSignalCode] = "FogSignal",
                [TextPlacementCode] = "TextPlacement",
            },
            AttributeTypeCatalogue = new Dictionary<ushort, string>
            {
                [MinimumDisplayScaleCode] = "minimumDisplayScale",
                [MaximumDisplayScaleCode] = "maximumDisplayScale",
                [ValueOfDepthContourCode] = "valueOfDepthContour",
                [QualityOfHorizontalMeasurementCode] = "qualityOfHorizontalMeasurement",
                [ColourCode] = "colour",
                [RhythmOfLightCode] = "rhythmOfLight",
                [LightCharacteristicCode] = "lightCharacteristic",
                [TextTypeCode] = "textType",
                [CategoryOfFogSignalCode] = "categoryOfFogSignal",
            },
            InformationTypeCatalogue = new Dictionary<ushort, string> { [SpatialQualityCode] = "SpatialQuality" },
            InformationAssociationCatalogue = new Dictionary<ushort, string> { [SpatialAssociationCode] = "SpatialAssociation" },
            FeatureAssociationCatalogue = new Dictionary<ushort, string>
            {
                [StructureEquipmentCode] = "StructureEquipment",
                [TextAssociationCode] = "TextAssociation",
            },
            RoleCatalogue = new Dictionary<ushort, string>
            {
                [TheQualityInformationRole] = "theQualityInformation",
                [TheStructureRole] = "theStructure",
                [TheEquipmentRole] = "theEquipment",
                [TheCartographicTextRole] = "theCartographicText",
            },
            Points = points,
            CurveSegments = curves,
            CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>(),
            Surfaces = surfaces,
            Features = features,
            InformationTypes = information,
        };
    }

    /// <summary>Encodes the fixture (S-100 Part 10a).</summary>
    public static byte[] Encode() => S101DocumentWriter.Write(Build());

    /// <summary>Writes the fixture to <paramref name="path"/>.</summary>
    /// <param name="path">The file to write.</param>
    public static void WriteToFile(string path) => S101DocumentWriter.WriteToFile(path, Build());

    private static S101PointRecord Point(uint id, double lon, double lat) => new()
    {
        RecordId = id,
        X = Scaled(lon),
        Y = Scaled(lat),
        RecordVersion = 1,
        UpdateInstruction = S101UpdateInstruction.Insert,
    };

    // A two-segment curve between two nodes through one intermediate vertex,
    // with one information association (INAS).
    private static S101CurveSegmentRecord Curve(uint id, uint begin, uint end, (double Lat, double Lon) via, S101InformationAssociation quality) => new()
    {
        RecordId = id,
        PointAssociations = [new(PointName, begin, 1), new(PointName, end, 2)],
        IntermediateCoordinates = [(Scaled(via.Lat), Scaled(via.Lon))],
        InformationAssociations = [quality],
        RecordVersion = 1,
        UpdateInstruction = S101UpdateInstruction.Insert,
    };

    private static S101InformationRecord SpatialQuality(uint id, string qualityOfHorizontalMeasurement) => new()
    {
        RecordId = id,
        InformationTypeCode = SpatialQualityCode,
        Attributes = [new(QualityOfHorizontalMeasurementCode, 1, qualityOfHorizontalMeasurement)],
        RecordVersion = 1,
        UpdateInstruction = S101UpdateInstruction.Insert,
    };

    private static S101FeatureRecord Feature(
        uint id,
        ushort code,
        S101SpatialAssociation spatial,
        S101Attribute[] attributes,
        S101FeatureAssociation[]? associations = null) => new()
        {
            RecordId = id,
            FeatureTypeCode = code,
            ProducingAgency = 550,
            FeatureIdentificationNumber = id,
            FeatureIdentificationSubdivision = 1,
            Attributes = attributes,
            SpatialAssociations = [spatial],
            FeatureAssociations = associations ?? [],
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };

    private static int Scaled(double degrees) => (int)Math.Round(degrees * Factor, MidpointRounding.AwayFromZero);
}
