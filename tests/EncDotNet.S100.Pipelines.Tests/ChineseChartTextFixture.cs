using System.Text;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S57;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Synthetic S-57 and S-101 cells with Chinese names (issue #2283). Not for
/// navigation, and not derived from any real chart.
/// </summary>
/// <remarks>
/// Both cells are the same small harbour: one depth area, and three named
/// features. The S-101 cell labels its Chinese names <c>zho</c>. The S-57 cell
/// carries them in <c>NOBJNM</c> (S-57 Part 3 §2.4, lexical level 2), which
/// doesn't record a language.
/// </remarks>
internal static class ChineseChartTextFixture
{
    public const string S57RelativePath = "S57/Synthetic/AA5ZHO01.000";
    public const string S57GbkRelativePath = "S57/Synthetic/AA5ZHO02.000";
    public const string S101RelativePath = "S101/Synthetic/101AA00ZH0001.000";

    /// <summary>The features' English and Chinese names.</summary>
    public static readonly IReadOnlyList<(string English, string Chinese)> Names =
    [
        ("Test Harbour", "测试港"),
        ("North Bay", "北湾"),
        ("Lantern Island", "灯笼岛"),
    ];

    public const string EnglishRemark = "Mooring by permission only";
    public const string ChineseRemark = "未经许可禁止系泊";

    private const double West = 10.0, South = 55.0, East = 10.04, North = 55.03;
    private const double Factor = 10_000_000;

    private static readonly (double Lon, double Lat)[] Positions =
        [(10.010, 55.022), (10.028, 55.015), (10.014, 55.008)];

    private const int Drval1 = 87, Drval2 = 88, Catcov = 18, Objnam = 116, Inform = 102, Ninfom = 300, Nobjnm = 301;
    private const int Depare = 42, Seaare = 119, Lndrgn = 73, Mcovr = 302;

    private static int Scaled(double degrees) => (int)Math.Round(degrees * Factor);

    /// <summary>
    /// The S-57 cell. With <paramref name="gbkInObjnam"/> false it conforms:
    /// English in <c>OBJNAM</c>, Chinese in <c>NOBJNM</c> as UCS-2. With it
    /// true, the Chinese names are GBK bytes in <c>OBJNAM</c> of a cell that
    /// declares ISO 8859-1, which S-57 Part 3 §2.4 doesn't allow.
    /// </summary>
    public static byte[] EncodeS57(bool gbkInObjnam = false)
    {
        string Gbk(string text)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.Latin1.GetString(Encoding.GetEncoding("gbk").GetBytes(text));
        }

        S57RecordName Name(int code, int id) => new() { RecordNameCode = code, RecordId = id };

        S57VectorRecord Node(int code, int id, double lon, double lat) => new()
        {
            RecordName = Name(code, id),
            RecordVersion = 1,
            UpdateInstruction = S57UpdateInstruction.Insert,
            Coordinates2D = [new S57Coordinate2D { X = Scaled(lon), Y = Scaled(lat) }],
        };

        S57FeatureRecord Feature(int id, int objectClass, S57GeometricPrimitive primitive, S57RecordName spatial, S57AttributeValue[] attributes, S57AttributeValue[] national) => new()
        {
            RecordName = new S57RecordName { RecordNameCode = S57RecordNameCodes.Feature, RecordId = id, AgencyCode = 65535, FeatureId = id, FeatureSubdivision = 1 },
            RecordVersion = 1,
            UpdateInstruction = S57UpdateInstruction.Insert,
            Primitive = primitive,
            Group = objectClass is Depare ? 1 : 2,
            ObjectCode = (S57ObjectCode)objectClass,
            Attributes = attributes,
            NationalAttributes = national,
            SpatialPointers =
            [
                new S57SpatialPointer
                {
                    Name = spatial,
                    Orientation = primitive == S57GeometricPrimitive.Area ? S57Orientation.Forward : S57Orientation.NotApplicable,
                    Usage = primitive == S57GeometricPrimitive.Area ? S57UsageIndicator.Exterior : S57UsageIndicator.NotApplicable,
                    Mask = primitive == S57GeometricPrimitive.Area ? S57MaskingIndicator.Show : S57MaskingIndicator.NotApplicable,
                },
            ],
            FeaturePointers = [],
        };

        var edge = Name(S57RecordNameCodes.Edge, 1);
        var vectors = new List<S57VectorRecord>
        {
            Node(S57RecordNameCodes.ConnectedNode, 1, West, South),
            new()
            {
                RecordName = edge,
                RecordVersion = 1,
                UpdateInstruction = S57UpdateInstruction.Insert,
                VectorPointers =
                [
                    new S57VectorPointer { Name = Name(S57RecordNameCodes.ConnectedNode, 1), Topology = S57TopologyIndicator.Beginning },
                    new S57VectorPointer { Name = Name(S57RecordNameCodes.ConnectedNode, 1), Topology = S57TopologyIndicator.End },
                ],
                Coordinates2D =
                [
                    new S57Coordinate2D { X = Scaled(West), Y = Scaled(North) },
                    new S57Coordinate2D { X = Scaled(East), Y = Scaled(North) },
                    new S57Coordinate2D { X = Scaled(East), Y = Scaled(South) },
                ],
            },
        };
        var features = new List<S57FeatureRecord>
        {
            Feature(1, Mcovr, S57GeometricPrimitive.Area, edge, [new(Catcov, "1")], []),
            Feature(2, Depare, S57GeometricPrimitive.Area, edge, [new(Drval1, "10"), new(Drval2, "20")], []),
        };
        for (int i = 0; i < Names.Count; i++)
        {
            var (english, chinese) = Names[i];
            vectors.Add(Node(S57RecordNameCodes.IsolatedNode, 10 + i, Positions[i].Lon, Positions[i].Lat));
            bool land = i == 2;
            S57AttributeValue[] attributes = [new(Objnam, gbkInObjnam ? Gbk(chinese) : english), .. land ? [new S57AttributeValue(Inform, EnglishRemark)] : Array.Empty<S57AttributeValue>()];
            S57AttributeValue[] national = gbkInObjnam ? [] : [new(Nobjnm, chinese), .. land ? [new S57AttributeValue(Ninfom, ChineseRemark)] : Array.Empty<S57AttributeValue>()];
            features.Add(Feature(10 + i, land ? Lndrgn : Seaare, S57GeometricPrimitive.Point, Name(S57RecordNameCodes.IsolatedNode, 10 + i), attributes, national));
        }

        return S57DocumentWriter.Write(new S57Document
        {
            DataSetIdentification = new S57DataSetIdentification
            {
                RecordName = Name(S57RecordNameCodes.DataSetGeneralInfo, 1),
                DataSetName = gbkInObjnam ? "AA5ZHO02.000" : "AA5ZHO01.000",
                EditionNumber = "1",
                UpdateNumber = "0",
                IssueDate = "20261228",
                Comment = "Synthetic. Not for navigation.",
                AttfLexicalLevel = 1,
                NatfLexicalLevel = gbkInObjnam ? 1 : 2,
            },
            DataSetParameters = new S57DataSetParameters
            {
                RecordName = Name(S57RecordNameCodes.DataSetGeoReference, 1),
                CompilationScale = 25_000,
                CoordinateMultiplicationFactor = (int)Factor,
                SoundingMultiplicationFactor = 10,
            },
            FeatureRecords = features,
            VectorRecords = vectors,
        });
    }

    /// <summary>The S-101 cell, with the Chinese names in <paramref name="language"/>.</summary>
    public static S101Document BuildS101(string language = "zho") => BuildS101(null, language);

    private static S101Document BuildS101(IReadOnlyList<S101FeatureRecord>? replacement, string language = "zho")
    {
        const byte pointName = 110, curveName = 120, surfaceName = 130;
        string[] featureTypes = ["DataCoverage", "DepthArea", "SeaAreaNamedWaterArea", "LandRegion"];
        string[] attributeTypes = ["minimumDisplayScale", "maximumDisplayScale", "depthRangeMinimumValue", "depthRangeMaximumValue", "featureName", "name", "language", "nameUsage"];
        ushort F(string code) => (ushort)(Array.IndexOf(featureTypes, code) + 1);
        ushort A(string code) => (ushort)(Array.IndexOf(attributeTypes, code) + 1);
        S101FeatureRecord Feature(uint id, string type, S101SpatialAssociation spatial, List<S101Attribute> attributes) => new()
        {
            RecordId = id,
            FeatureTypeCode = F(type),
            ProducingAgency = 65535,
            FeatureIdentificationNumber = id,
            FeatureIdentificationSubdivision = 1,
            SpatialAssociations = [spatial],
            Attributes = attributes,
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };
        S101PointRecord Point(uint id, double lon, double lat) => new() { RecordId = id, X = Scaled(lon), Y = Scaled(lat), RecordVersion = 1, UpdateInstruction = S101UpdateInstruction.Insert };

        var points = new Dictionary<uint, S101PointRecord> { [1] = Point(1, West, South) };
        var features = new List<S101FeatureRecord>
        {
            Feature(1, "DataCoverage", new(surfaceName, 1, 1), [new(A("minimumDisplayScale"), 1, "90000"), new(A("maximumDisplayScale"), 1, "5000")]),
            Feature(2, "DepthArea", new(surfaceName, 1, 1), [new(A("depthRangeMinimumValue"), 1, "10"), new(A("depthRangeMaximumValue"), 1, "20")]),
        };
        for (int i = 0; i < Names.Count; i++)
        {
            uint id = (uint)(10 + i);
            points[id] = Point(id, Positions[i].Lon, Positions[i].Lat);
            features.Add(Feature(id, i == 2 ? "LandRegion" : "SeaAreaNamedWaterArea", new(pointName, id, 1),
            [
                new(A("featureName"), 1, ""),
                new(A("name"), 1, Names[i].English, 1),
                new(A("language"), 1, "eng", 1),
                new(A("nameUsage"), 1, "1", 1),
                new(A("featureName"), 2, ""),
                new(A("name"), 1, Names[i].Chinese, 5),
                new(A("language"), 1, language, 5),
                new(A("nameUsage"), 1, "2", 5),
            ]));
        }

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
                DatasetName = "101AA00ZH0001.000",
                DatasetTitle = "Synthetic Chinese chart text fixture",
                DatasetReferenceDate = "20261228",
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
            FeatureTypeCatalogue = featureTypes.Select((c, i) => (c, i)).ToDictionary(p => (ushort)(p.i + 1), p => p.c),
            AttributeTypeCatalogue = attributeTypes.Select((c, i) => (c, i)).ToDictionary(p => (ushort)(p.i + 1), p => p.c),
            InformationTypeCatalogue = new Dictionary<ushort, string>(),
            InformationAssociationCatalogue = new Dictionary<ushort, string>(),
            FeatureAssociationCatalogue = new Dictionary<ushort, string>(),
            RoleCatalogue = new Dictionary<ushort, string>(),
            Points = points,
            CurveSegments = new Dictionary<uint, S101CurveSegmentRecord>
            {
                [1] = new()
                {
                    RecordId = 1,
                    PointAssociations = [new(pointName, 1, 1), new(pointName, 1, 2)],
                    IntermediateCoordinates = [(Scaled(North), Scaled(West)), (Scaled(North), Scaled(East)), (Scaled(South), Scaled(East))],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            },
            CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>(),
            Surfaces = new Dictionary<uint, S101SurfaceRecord>
            {
                [1] = new() { RecordId = 1, RingAssociations = [new(curveName, 1, 1, 1)], RecordVersion = 1, UpdateInstruction = S101UpdateInstruction.Insert },
            },
            Features = replacement ?? features,
            InformationTypes = new Dictionary<uint, S101InformationRecord>(),
        };
    }

    /// <summary>
    /// The S-101 cell's bytes, with the names in UTF-8 as S-100 Part 10a
    /// requires. <see cref="S101DocumentWriter"/> writes characters outside
    /// ASCII as <c>?</c>, so each name is written as a placeholder of the same
    /// byte length and then replaced.
    /// </summary>
    public static byte[] EncodeS101()
    {
        var document = BuildS101();
        var placeholders = Names.Select((n, i) => (n.Chinese, Token: new string((char)('A' + i), Encoding.UTF8.GetByteCount(n.Chinese)))).ToList();
        var features = document.Features.Select(f => new S101FeatureRecord
        {
            RecordId = f.RecordId,
            FeatureTypeCode = f.FeatureTypeCode,
            ProducingAgency = f.ProducingAgency,
            FeatureIdentificationNumber = f.FeatureIdentificationNumber,
            FeatureIdentificationSubdivision = f.FeatureIdentificationSubdivision,
            SpatialAssociations = f.SpatialAssociations,
            Attributes = [.. f.Attributes.Select(a => a with { Value = placeholders.FirstOrDefault(p => p.Chinese == a.Value).Token ?? a.Value })],
            RecordVersion = f.RecordVersion,
            UpdateInstruction = f.UpdateInstruction,
        }).ToList();
        var bytes = S101DocumentWriter.Write(BuildS101(features));
        foreach (var (chinese, token) in placeholders)
        {
            int at = bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(token));
            Encoding.UTF8.GetBytes(chinese).CopyTo(bytes, at);
        }

        return bytes;
    }
}
