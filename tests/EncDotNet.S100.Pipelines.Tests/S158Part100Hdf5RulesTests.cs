using System.Runtime.InteropServices;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Validation;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Tests of <see cref="S158Part100Hdf5Rules"/> on small synthetic files: each
/// starts as a file the S-102, S-104 or S-111 writer makes, which has no
/// findings, and gets one defect.
/// </summary>
public class S158Part100Hdf5RulesTests
{
    private const string Bathymetry = "BathymetryCoverage";
    private const string Quality = "QualityOfBathymetryCoverage";
    private static readonly DateTime Start = new(2026, 5, 28, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>What each defect is and the check that must report it.</summary>
    private static readonly (string Check, string Defect, Func<Hdf5WriteGroup> File, Action<Hdf5WriteGroup> Break)[] Defects =
    [
        ("0188", "64-bit integer attribute", S102, r => r.SetAttribute("horizontalCRS", 4326L)),
        ("0188", "64-bit integer dataset", S102, r => Instance(r, Bathymetry).SetDataset("extent", new long[] { 0, 0, 3, 2 }, 2, 2)),
        ("0188", "64-bit integer component", S104, r => Values(r, "WaterLevel", 2).SetDataset("values", Repeat(new WideTrend { waterLevelHeight = 1, waterLevelTrend = 1 }, 6), 2, 3)),

        ("0189", "depth too large", S102, r => SetDepth(r, 5, new Depth { depth = 12_000, uncertainty = 1 })),
        ("0189", "NaN depth", S102, r => SetDepth(r, 5, new Depth { depth = float.NaN, uncertainty = 1 })),
        ("0189", "negative uncertainty", S102, r => SetDepth(r, 5, new Depth { depth = 5, uncertainty = -1 })),
        ("0189", "direction of 360 degrees", S111, r => Values(r, "SurfaceCurrent", 1).SetDataset("values", Repeat(new Current { surfaceCurrentSpeed = 1, surfaceCurrentDirection = 360 }, 6), 2, 3)),
        ("0189", "negative speed at a station", S111Stations, r => Values(r, "SurfaceCurrent", 1).SetDataset("values", Repeat(new Current { surfaceCurrentSpeed = -1, surfaceCurrentDirection = 0 }, 3))),

        ("0190", "unknown feature type", S102, r => r.RenameGroup(Bathymetry, "Soundings")),
        ("0190", "letter case of featureCode", S104, r => r.Group("Group_F").SetDataset("featureCode", ["waterLevel"])),
        ("0190", "unknown attribute in Group_F", S104, r => Describe(r, "WaterLevel", Row("waterLevelHeight"), Row("waterLevelTrend"), Row("tide"))),
        ("0190", "unknown component", S111, r => Values(r, "SurfaceCurrent", 1).SetDataset("values", Repeat(default(ShortNames), 6), 2, 3)),

        ("0191", "no Group_F", S102, r => r.RemoveGroup("Group_F")),
        ("0191", "no container", S102, r => r.RemoveGroup(Bathymetry)),
        ("0191", "no instance", S104, r => r.Group("WaterLevel").RemoveGroup("WaterLevel.01")),
        ("0191", "odd child of a container", S104, r => r.Group("WaterLevel").Group("Extra")),
        ("0191", "no values group", S102, r => Instance(r, Bathymetry).RemoveGroup("Group_001")),

        ("0195", "values group name", S104, r => Instance(r, "WaterLevel").RenameGroup("Group_002", "Step_002")),
        ("0195", "two digits", S104, r => Instance(r, "WaterLevel").RenameGroup("Group_002", "Group_02")),
        ("0196", "1000 values groups", S111Stations, r => AddGroups(Instance(r, "SurfaceCurrent"), 1000)),

        ("0197", "unknown root attribute", S102, r => r.SetAttribute("producer", "ZZ")),
        ("0198", "float64 bound", S102, r => r.SetAttribute("westBoundLongitude", 10.0)),
        ("0198", "text CRS", S102, r => r.SetAttribute("horizontalCRS", "4326")),
        ("0199", "no issue date", S102, r => r.RemoveAttribute("issueDate")),
        ("0199", "no issue time in S-104", S104, r => r.RemoveAttribute("issueTime")),
        ("0199", "extended date", S102, r => r.SetAttribute("issueDate", "2026-05-28")),
        ("0199", "impossible date", S102, r => r.SetAttribute("issueDate", "20260231")),
        ("0199", "extended time", S102, r => r.SetAttribute("issueTime", "12:00:00Z")),
        ("0199", "CRS the product doesn't allow", S102, r => r.SetAttribute("horizontalCRS", 26917)),
        ("0199", "another product", S102, r => r.SetAttribute("productSpecification", "INT.IHO.S-104.3.0.0")),
        ("0199", "vertical datum code", S102, r => r.SetAttribute("verticalDatum", (ushort)99)),
        ("0199", "latitude", S102, r => r.SetAttribute("northBoundLatitude", 95f)),
        ("0199", "south above north", S102, r => r.SetAttribute("southBoundLatitude", 60f)),
        ("0199", "no vertical datum with depthTypeIndex 1", S111, r => r.RemoveAttribute("verticalDatum")),
        ("0200", "horizontalCS", UserDefinedCrs, r => r.SetAttribute("horizontalCS", 4400)),
        ("0201", "horizontalDatum", UserDefinedCrs, r => r.SetAttribute("horizontalDatum", -5)),
        ("0201", "spheroid", UserDefinedCrs, r => r.SetAttribute("horizontalDatum", -1).SetAttribute("primeMeridian", 8901).SetAttribute("spheroid", 0)),
        ("0202", "projectionMethod", UserDefinedCrs, r => r.SetAttribute("projectionMethod", 1234)),
        ("0203", "user-defined CRS attribute", S104, r => r.SetAttribute("spheroid", 7030)),

        ("0204", "no featureCode", S102, r => r.Group("Group_F").RemoveDataset("featureCode")),
        ("0204", "no description", S102, r => r.Group("Group_F").RemoveDataset(Bathymetry)),
        ("0205", "numeric featureCode", S102, r => r.Group("Group_F").SetDataset("featureCode", [1, 2])),
        ("0205", "missing components", S102, r => r.Group("Group_F").SetDataset(Bathymetry, new[] { new ShortDescription { code = "depth" } })),
        ("0206", "attribute on Group_F", S102, r => r.Group("Group_F").SetAttribute("note", "x")),
        ("0207", "text fill value", S104, r => Describe(r, "WaterLevel", Row("waterLevelHeight") with { fillValue = "none" }, Row("waterLevelTrend"))),
        ("0208", "container not in featureCode", S102WithQuality, r => r.Group("Group_F").SetDataset("featureCode", [Bathymetry])),
        ("0209", "mandatory attribute not described", S104, r => Describe(r, "WaterLevel", Row("waterLevelHeight"))),
        ("0210", "optional attribute used but not described", S102, r => Describe(r, Bathymetry, Row("depth"))),

        ("0211", "no dimension", S102, r => r.Group(Bathymetry).RemoveAttribute("dimension")),
        ("0211", "no axisNames", S102, r => r.Group(Bathymetry).RemoveDataset("axisNames")),
        ("0211", "no featureAttributeTable", S102WithQuality, r => r.Group(Quality).RemoveDataset("featureAttributeTable")),
        ("0212", "uint32 dimension", S102, r => r.Group(Bathymetry).SetAttribute("dimension", 2u)),
        ("0212", "three axis names", S102, r => r.Group(Bathymetry).SetDataset("axisNames", ["Longitude", "Latitude", "Depth"])),
        ("0213", "unknown container attribute", S104, r => r.Group("WaterLevel").SetAttribute("model", "x")),
        ("0214", "data coding format 3 in S-104", S104, r => r.Group("WaterLevel").SetEnumAttribute("dataCodingFormat", (Code)3)),
        ("0214", "numInstances", S104, r => r.Group("WaterLevel").SetAttribute("numInstances", 2u)),
        ("0214", "scan direction", S102, r => r.Group(Bathymetry).SetAttribute("sequencingRule.scanDirection", "Easting, Northing")),
        ("0214", "dataOffsetCode 3", S104, r => r.Group("WaterLevel").SetEnumAttribute("dataOffsetCode", (Code)3)),
        ("0214", "minimum above maximum", S104, r => r.Group("WaterLevel").SetAttribute("minDatasetHeight", 9f)),
        ("0215", "identifier 0", S102WithQuality, r => SetTable(r, 0, 1, 2)),
        ("0216", "unused identifier", S102WithQuality, r => SetTable(r, 1, 2, 3)),
        ("0217", "no other column", S102WithQuality, r => r.Group(Quality).SetDataset("featureAttributeTable", new[] { new OnlyId { id = 1 }, new OnlyId { id = 2 } })),
        ("0218", "unknown column", S102WithQuality, r => r.Group(Quality).SetDataset("featureAttributeTable", new[] { new OddColumn { id = 1 }, new OddColumn { id = 2 } })),
        ("0219", "compound column", S102WithQuality, r => r.Group(Quality).SetDataset("featureAttributeTable", new[] { new NestedColumn { id = 1 }, new NestedColumn { id = 2 } })),

        ("0220", "no numGRP", S102, r => Instance(r, Bathymetry).RemoveAttribute("numGRP")),
        ("0220", "no extent", S102, r => RemoveBounds(Instance(r, Bathymetry))),
        ("0220", "no numberOfStations", S111Stations, r => Instance(r, "SurfaceCurrent").RemoveAttribute("numberOfStations")),
        ("0221", "float32 origin", S102, r => Instance(r, Bathymetry).SetAttribute("gridOriginLongitude", 10.5f)),
        ("0221", "plain extent", S102, r => Instance(r, Bathymetry).SetDataset("extent", new[] { 0, 0, 3, 2 }, 2, 2)),
        ("0222", "date-time", S104, r => Instance(r, "WaterLevel").SetAttribute("dateTimeOfFirstRecord", "2026-05-28T00:00:00Z")),
        ("0222", "first after last", S104, r => Instance(r, "WaterLevel").SetAttribute("dateTimeOfFirstRecord", "20270101T000000Z")),
        ("0222", "startSequence", S102, r => Instance(r, Bathymetry).SetAttribute("startSequence", "0")),
        ("0222", "incomplete bounding box", S102, r => Instance(r, Bathymetry).RemoveAttribute("eastBoundLongitude")),
        ("0223", "unknown instance attribute", S104, r => Instance(r, "WaterLevel").SetAttribute("model", "x")),
        ("0224", "box outside the CRS", S102, r => Instance(r, Bathymetry).SetAttribute("eastBoundLongitude", 190f)),
        ("0225", "east of west", S102, r => Instance(r, Bathymetry).SetAttribute("eastBoundLongitude", 5f)),
        ("0225", "no height", S102, r => Instance(r, Bathymetry).SetAttribute("northBoundLatitude", BoundOf(r, Bathymetry, "southBoundLatitude"))),
        ("0226", "box outside the dataset's", S102, r => r.SetAttribute("westBoundLongitude", 10.7f)),
        ("0226", "projected box outside the dataset's", S102Utm, r => r.SetAttribute("southBoundLatitude", 42.4f).SetAttribute("northBoundLatitude", 42.5f)),
        ("0227", "origin outside the CRS", S102, r => Instance(r, Bathymetry).SetAttribute("gridOriginLatitude", 95.0)),
        ("0227", "origin outside the box", S102, r => Instance(r, Bathymetry).SetAttribute("gridOriginLongitude", 9.0)),
        ("0227", "degrees in a UTM grid", S102Utm, r => Instance(r, Bathymetry).SetAttribute("gridOriginLongitude", -83.1)),
        ("0228", "zero spacing", S102, r => Instance(r, Bathymetry).SetAttribute("gridSpacingLongitudinal", 0.0)),
        ("0229", "spacing larger than the box", S102, r => Instance(r, Bathymetry).SetAttribute("gridSpacingLongitudinal", 5.0)),
        ("0230", "no columns", S102, r => Instance(r, Bathymetry).SetAttribute("numPointsLongitudinal", 0u)),
        ("0231", "too many columns for the box", S102, r => Instance(r, Bathymetry).SetAttribute("numPointsLongitudinal", 40u)),
        ("0231", "too few rows for the box", S102, r => Instance(r, Bathymetry).SetAttribute("numPointsLatitudinal", 1u)),
        ("0232", "origin at the far corner", S102, r => Instance(r, Bathymetry).SetAttribute("gridOriginLongitude", 10.8)),
        ("0233", "start at the far end", S102, r => Instance(r, Bathymetry).SetAttribute("startSequence", "3,0")),
        ("0233", "reversed axis starting at 0", S102, r => r.Group(Bathymetry).SetAttribute("sequencingRule.scanDirection", "Longitude, -Latitude")),

        ("0234", "one tile", S102, r => AddTiling(r, 1)),
        ("0236", "no tiles", S102, r => Instance(r, Bathymetry).Group("Group_TL").SetAttribute("numTiles", 2u)),
        ("0237", "empty Group_IDX", S102, r => Instance(r, Bathymetry).Group("Group_IDX")),
        ("0238", "no geometryValues", S111Stations, r => Positioning(r).RemoveDataset("geometryValues")),
        ("0239", "component names", S111Stations, r => Positioning(r).SetDataset("geometryValues", new ShortPosition[2])),
        ("0239", "number of positions", S111Stations, r => Positioning(r).SetDataset("geometryValues", new Position[3])),
        ("0239", "plain numbers", S111Nodes, r => Positioning(r).SetDataset("geometryValues", new float[8], 4, 2)),
        ("0240", "attribute on Positioning", S111Stations, r => Positioning(r).SetAttribute("note", "x")),
        ("0241", "no Positioning", S111Stations, r => Instance(r, "SurfaceCurrent").RemoveGroup("Positioning")),
        ("0241", "Positioning on a grid", S104, r => Instance(r, "WaterLevel").Group("Positioning").SetDataset("geometryValues", new Position[6])),

        ("0242", "no values", S102, r => Values(r, Bathymetry, 1).RemoveDataset("values")),
        ("0242", "no timePoint", S104, r => Values(r, "WaterLevel", 2).RemoveAttribute("timePoint")),
        ("0242", "no depth component", S102, r => Values(r, Bathymetry, 1).SetDataset("values", new OnlyUncertainty[12], 3, 4)),
        ("0242", "no timeIntervalIndex", S111Stations, r => Values(r, "SurfaceCurrent", 1).RemoveAttribute("timeIntervalIndex")),
        ("0243", "float64 minimumDepth", S102, r => Values(r, Bathymetry, 1).SetAttribute("minimumDepth", 1.0)),
        ("0243", "integer depth", S102, r => Values(r, Bathymetry, 1).SetDataset("values", new IntegerDepth[12], 3, 4)),
        ("0243", "transposed values", S102, r => Values(r, Bathymetry, 1).SetDataset("values", new Depth[12], 4, 3)),
        ("0243", "values of a station", S111Stations, r => Values(r, "SurfaceCurrent", 1).SetDataset("values", new Current[2])),
        ("0243", "float quality identifiers", S102WithQuality, r => Values(r, Quality, 1).SetDataset("values", new float[12], 3, 4)),
        ("0244", "timePoint", S102, r => Values(r, Bathymetry, 1).SetAttribute("timePoint", "20260101T000000Z")),
        ("0244", "minimum above maximum", S102, r => Values(r, Bathymetry, 1).SetAttribute("minimumDepth", 900f)),
        ("0244", "end before start", S111Stations, r => Values(r, "SurfaceCurrent", 1).SetAttribute("endDateTime", "20200101T000000Z")),
        ("0245", "numberOfTimes", S104, r => Instance(r, "WaterLevel").SetAttribute("numberOfTimes", 7u)),
        ("0245", "times out of order", S104, r => Values(r, "WaterLevel", 3).SetAttribute("timePoint", "20260528T000000Z")),
        ("0246", "gap in the numbers", S104, r => Instance(r, "WaterLevel").RenameGroup("Group_003", "Group_004")),
        ("0247", "numGRP", S104, r => Instance(r, "WaterLevel").SetAttribute("numGRP", 9u)),
        ("0248", "unknown values group attribute", S104, r => Values(r, "WaterLevel", 1).SetAttribute("note", "x")),
        ("0249", "zero interval", S104, r => Instance(r, "WaterLevel").SetAttribute("timeRecordInterval", (ushort)0)),
        ("0249", "zero interval of a station", S111Stations, r => Values(r, "SurfaceCurrent", 2).SetAttribute("timeRecordInterval", (ushort)0)),
        ("0250", "identifier not in the table", S102WithQuality, r => SetTable(r, 1, 7)),
        ("0251", "malformed reference", S102, r => r.SetAttribute("metadata", "extObjRef:102TEST.h5")),
    ];

    public static TheoryData<int, string> DefectCases
    {
        get
        {
            var data = new TheoryData<int, string>();
            for (int i = 0; i < Defects.Length; i++)
            {
                data.Add(i, $"{Defects[i].Check}: {Defects[i].Defect}");
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(DefectCases))]
    public void Defect_IsReportedByItsCheck(int index, string name)
    {
        var (check, _, file, breakIt) = Defects[index];
        var id = $"S158-100-100_{check}";
        var root = file();
        Assert.DoesNotContain(Run(root).Findings, f => f.RuleId == id);

        breakIt(root);

        var finding = Run(root).Findings.FirstOrDefault(f => f.RuleId == id);
        Assert.True(finding is not null, $"{name} wasn't reported");
        Assert.Equal(S158Part100Checks.Get($"100_{check}").Severity, finding.Severity);
        Assert.StartsWith("/", finding.RelatedFeatureId, StringComparison.Ordinal);
        Assert.StartsWith($"{finding.RelatedFeatureId}: ", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryRule_HasADefect()
    {
        Assert.Equal(
            S158Part100Hdf5Rules.Default.Rules.Select(r => r.RuleId),
            Defects.Select(d => $"S158-100-100_{d.Check}").Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryPart10cCheck_IsImplementedOrListed()
    {
        var applicable = S158Part100Checks.ForParts("10c");
        var implemented = S158Part100Hdf5Rules.Default.Rules.Select(r => r.RuleId["S158-100-".Length..]).ToList();

        Assert.Empty(implemented.Intersect(S158Part100Hdf5Rules.NotImplemented.Keys));
        Assert.Equal(
            applicable.Select(c => c.CheckId).Order(StringComparer.Ordinal),
            implemented.Concat(S158Part100Hdf5Rules.NotImplemented.Keys).Order(StringComparer.Ordinal));
        Assert.All(
            applicable.Where(c => c.Severity == ValidationSeverity.Critical && S158Part100Hdf5Rules.NotImplemented.ContainsKey(c.CheckId)),
            c => Assert.StartsWith("Critical.", S158Part100Hdf5Rules.NotImplemented[c.CheckId], StringComparison.Ordinal));
        Assert.Equal(60, implemented.Count);
        Assert.Equal(66, applicable.Count);
    }

    [Theory]
    [InlineData("S-102")]
    [InlineData("S-102 UTM")]
    [InlineData("S-102 quality")]
    [InlineData("S-104")]
    [InlineData("S-104 user-defined CRS")]
    [InlineData("S-111")]
    [InlineData("S-111 stations")]
    [InlineData("S-111 nodes")]
    public void ConformingFile_HasNoFindings(string kind)
    {
        var root = kind switch
        {
            "S-102" => S102(),
            "S-102 UTM" => S102Utm(),
            "S-102 quality" => S102WithQuality(),
            "S-104" => S104(),
            "S-104 user-defined CRS" => UserDefinedCrs(),
            "S-111" => S111(),
            "S-111 stations" => S111Stations(),
            _ => S111Nodes(),
        };

        Assert.Empty(Run(root).Findings.Select(f => $"{f.RuleId} {f.Message}"));
    }

    [Fact]
    public void S104StationFile_IsReportedOnlyForItsFormat()
    {
        // S-104 Ed 2.0.0 Table 12-2 allows data coding format 2 only.
        var finding = Assert.Single(Run(S104Stations()).Findings);

        Assert.Equal("S158-100-100_0214", finding.RuleId);
        Assert.Equal("dataCodingFormat", finding.Attribute);
    }

    [Fact]
    public void CellCentreGrid_WithTheReducedShape_HasNoShapeFinding()
    {
        var root = S104();
        root.Group("WaterLevel").SetEnumAttribute("dataOffsetCode", (Code)5);
        for (int step = 1; step <= 3; step++)
        {
            Values(root, "WaterLevel", step).SetDataset("values", Repeat(new Level { waterLevelHeight = 1, waterLevelTrend = Trend.Steady }, 2), 1, 2);
        }

        Assert.DoesNotContain(Run(root).Findings, f => f.RuleId == "S158-100-100_0243");
    }

    [Fact]
    public void FillValues_AreNotOutOfRange()
    {
        var root = S102();
        SetDepth(root, 0, new Depth { depth = 1_000_000, uncertainty = 1_000_000 });

        Assert.DoesNotContain(Run(root).Findings, f => f.RuleId == "S158-100-100_0189");
    }

    [Fact]
    public void ProblemInEveryValuesGroup_IsOneFinding()
    {
        var root = S104();
        for (int step = 1; step <= 3; step++)
        {
            Values(root, "WaterLevel", step).SetAttribute("note", "x");
        }

        var finding = Assert.Single(Run(root).Findings);

        Assert.Equal("/WaterLevel/WaterLevel.01/Group_001", finding.RelatedFeatureId);
        Assert.Contains("2 other values groups", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReprojectedBox_TouchingTheDatasetsAtTwoCorners_IsInside()
    {
        // As NOAA's S-102 files do: the root's box from the south-west and north-east corners of the UTM box.
        var root = S102Utm();
        var instance = Instance(root, Bathymetry);
        float Bound(string name) => (float)instance.Attributes[name];
        var georeferencing = GridGeoreferencing.For(32617, Context);
        Assert.True(georeferencing.TryGetGeographicBounds(Bound("westBoundLongitude"), Bound("southBoundLatitude"), Bound("westBoundLongitude"), Bound("southBoundLatitude"), out var southWest));
        Assert.True(georeferencing.TryGetGeographicBounds(Bound("eastBoundLongitude"), Bound("northBoundLatitude"), Bound("eastBoundLongitude"), Bound("northBoundLatitude"), out var northEast));
        Assert.NotNull(southWest);
        Assert.NotNull(northEast);
        root.SetAttribute("westBoundLongitude", (float)southWest.WestLongitude)
            .SetAttribute("southBoundLatitude", (float)southWest.SouthLatitude)
            .SetAttribute("eastBoundLongitude", (float)northEast.EastLongitude)
            .SetAttribute("northBoundLatitude", (float)northEast.NorthLatitude);

        Assert.Empty(Run(root).Findings);
    }

    [Fact]
    public void OlderEdition_RunsOnlyTheRulesForEveryEdition()
    {
        var root = S102()
            .SetAttribute("productSpecification", "INT.IHO.S-102.2.1")
            .SetAttribute("horizontalDatumValue", 4326)
            .RemoveAttribute("horizontalCRS")
            .RemoveAttribute("verticalCS");
        Assert.Empty(Run(root).Findings);

        SetDepth(root, 0, new Depth { depth = 12_000, uncertainty = 1 });

        Assert.Equal(["S158-100-100_0189"], Run(root).Findings.Select(f => f.RuleId));
    }

    [Theory]
    [InlineData("INT.IHO.S-102.4.0.0")]
    [InlineData("nonsense")]
    public void NewerOrUnreadableEdition_RunsEveryRule(string specification)
    {
        var root = S102().SetAttribute("productSpecification", specification).SetAttribute("producer", "ZZ");

        Assert.Contains(Run(root).Findings, f => f.RuleId == "S158-100-100_0197");
    }

    [Theory]
    [InlineData("S-102")]
    [InlineData("S-104")]
    [InlineData("S-111")]
    public async Task Profile_HasTheFeatureCataloguesFeaturesAndAttributes(string product)
    {
        var (profile, specification) = product switch
        {
            "S-102" => (S102Hdf5Profile.Default, "S-102"),
            "S-104" => (S104Hdf5Profile.Default, "S-104"),
            _ => (S111Hdf5Profile.Default, "S-111"),
        };
        await using var stream = await Specifications.Specification.OpenFeatureCatalogueAsync(specification, TestContext.Current.CancellationToken);
        var catalogue = Features.FeatureCatalogueReader.Read(stream);

        Assert.Equal(
            catalogue.FeatureTypes.Where(f => !f.IsAbstract).Select(f => f.Code).Order(StringComparer.Ordinal),
            profile.Features.Select(f => f.Code).Order(StringComparer.Ordinal));
        foreach (var feature in profile.Features)
        {
            var type = catalogue.FeatureTypes.Single(f => f.Code == feature.Code);
            Assert.Equal(
                type.AttributeBindings.Select(b => (b.AttributeRef, b.Multiplicity.Lower > 0)),
                feature.Attributes.Select(a => (a.Code, a.IsMandatory)));
        }
    }

    [Fact]
    public void Processor_ReportsAFileItCantOpenAgain()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".h5");
        PureHdfWriter.Write(S104(), path);
        S104DatasetProcessor processor;
        try
        {
            processor = new S104DatasetProcessor(path, new ProjNetCrsTransformFactory());
        }
        finally
        {
            File.Delete(path);
        }

        var finding = Assert.Single(Assert.IsType<ValidationReport>(processor.Validate()).Findings);

        Assert.Equal("S104-PROJ-REOPEN", finding.RuleId);
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
    }

    // ── Files ───────────────────────────────────────────────────────────

    private static ValidationContext Context { get; } = new() { CrsTransformFactory = new ProjNetCrsTransformFactory() };

    private static ValidationReport Run(Hdf5WriteGroup root)
    {
        using var stream = new MemoryStream();
        PureHdfWriter.Write(root, stream);
        stream.Position = 0;
        using var file = PureHdfFile.Open(stream);
        // The feature description tells the products apart whatever a test did to productSpecification.
        return root.Attributes.ContainsKey("depthTypeIndex") ? S111SurfaceCurrentRules.ValidateFile(file, Context)
            : root.Attributes.ContainsKey("waterLevelTrendThreshold") ? S104DatasetRules.ValidateFile(file, Context)
            : S102DatasetRules.ValidateFile(file, Context);
    }

    private static Hdf5WriteGroup S102() => S102DatasetWriter.Encode(Survey(4326, 10.5, 50.5, 0.1));

    private static Hdf5WriteGroup S102Utm() => S102DatasetWriter.Encode(Survey(32617, 322_000, 4_685_000, 100));

    private static S102Dataset Survey(int crs, double x, double y, double spacing) => new()
    {
        HorizontalCRS = crs,
        VerticalDatum = 12,
        IssueDate = "20260528",
        IssueTime = "120000Z",
        Coverages =
        [
            new BathymetryCoverage
            {
                OriginLongitude = x,
                OriginLatitude = y,
                SpacingLongitudinal = spacing,
                SpacingLatitudinal = spacing,
                NumPointsLongitudinal = 4,
                NumPointsLatitudinal = 3,
                Values = [.. Enumerable.Range(1, 12).Select(i => new BathymetryValue(i, 0.5f))],
            },
        ],
    };

    /// <summary>An S-102 file with a quality coverage on the bathymetry's grid, which the writer can't make.</summary>
    private static Hdf5WriteGroup S102WithQuality()
    {
        var root = S102();
        root.Group("Group_F").SetDataset("featureCode", [Bathymetry, Quality]);
        Describe(root, Quality, new Description { code = "iD", name = "ID", fillValue = "0", datatype = "H5T_INTEGER", lower = "1", upper = "", closure = "geSemiInterval" });
        var source = S102();
        var container = root.Group(Quality);
        CopyAttributes(source.Group(Bathymetry), container);
        container.SetEnumAttribute("dataCodingFormat", (Code)9).SetDataset("axisNames", ["Longitude", "Latitude"]);
        var instance = container.Group($"{Quality}.01");
        CopyAttributes(Instance(source, Bathymetry), instance);
        instance.Group("Group_001").SetDataset("values", new uint[] { 0, 1, 1, 1, 2, 2, 2, 2, 1, 1, 1, 0 }, 3, 4);
        SetTable(root, 1, 2);
        return root;
    }

    private static Hdf5WriteGroup S104() => S104GriddedWriter.Encode(new S104Dataset
    {
        HorizontalCRS = 4326,
        VerticalDatum = 12,
        DataCodingFormat = 2,
        IssueDate = "20260528",
        IssueTime = "120000Z",
        WaterLevelTrendThreshold = 0.2,
        DataDynamicity = 5,
        MethodWaterLevelProduct = "Synthetic",
        Coverages = [.. Enumerable.Range(0, 3).Select(step => new WaterLevelCoverage
        {
            OriginLatitude = 50.5,
            OriginLongitude = 10.5,
            SpacingLatitudinal = 0.1,
            SpacingLongitudinal = 0.1,
            NumPointsLatitudinal = 2,
            NumPointsLongitudinal = 3,
            TimePoint = Start.AddHours(step),
            Values = Repeat(new WaterLevelValue(1.5f, 3), 6),
        })],
    });

    private static Hdf5WriteGroup S104Stations() => S104StationSeriesWriter.Encode(new S104StationSeriesDataset
    {
        HorizontalCRS = 4326,
        VerticalDatum = 12,
        IssueDate = "20260528",
        IssueTime = "120000Z",
        WaterLevelTrendThreshold = 0.2,
        DataDynamicity = 2,
        Stations =
        [
            new WaterLevelStation
            {
                Identifier = "A",
                Latitude = 50.5,
                Longitude = 10.5,
                StartTime = Start,
                EndTime = Start.AddHours(2),
                TimeRecordInterval = TimeSpan.FromHours(1),
                NumberOfTimes = 3,
                Heights = [1, 2, 3],
                Trends = [2, 2, 2],
            },
        ],
    });

    /// <summary>S-104 on a user-defined geodetic CRS.</summary>
    private static Hdf5WriteGroup UserDefinedCrs() => S104()
        .SetAttribute("horizontalCRS", -1)
        .SetAttribute("nameOfHorizontalCRS", "Test")
        .SetEnumAttribute("typeOfHorizontalCRS", (Code)1)
        .SetAttribute("horizontalCS", 6422)
        .SetAttribute("horizontalDatum", 6326);

    private static Hdf5WriteGroup S111() => S111GriddedWriter.Encode(new S111Dataset
    {
        HorizontalCRS = 4326,
        DataCodingFormat = 2,
        IssueDate = "20260528",
        IssueTime = "120000Z",
        DepthTypeIndex = 1,
        SurfaceCurrentDepth = -4.5f,
        VerticalDatum = 48,
        DataDynamicity = 5,
        Coverages = [.. Enumerable.Range(0, 3).Select(step => new SurfaceCurrentCoverage
        {
            OriginLatitude = 50.5,
            OriginLongitude = 10.5,
            SpacingLatitudinal = 0.1,
            SpacingLongitudinal = 0.1,
            NumPointsLatitudinal = 2,
            NumPointsLongitudinal = 3,
            TimePoint = Start.AddHours(step),
            Values = Repeat(new SurfaceCurrentValue(1.5f, 90), 6),
        })],
    });

    private static Hdf5WriteGroup S111Stations() => S111StationSeriesWriter.Encode(Series(2));

    private static Hdf5WriteGroup S111Nodes() => S111UngeorectifiedGridWriter.Encode(Series(4, dataCodingFormat: 3));

    private static S111StationSeriesDataset Series(int count, int dataCodingFormat = 8) => new()
    {
        DataCodingFormat = dataCodingFormat,
        HorizontalCRS = 4326,
        IssueDate = "20260528",
        IssueTime = "120000Z",
        DepthTypeIndex = 1,
        SurfaceCurrentDepth = -4.5f,
        VerticalDatum = 48,
        DataDynamicity = 2,
        Stations = [.. Enumerable.Range(1, count).Select(i => new SurfaceCurrentStation
        {
            Identifier = $"S{i}",
            Latitude = 50 + (0.1 * i),
            Longitude = 10 + (0.1 * (i % 3)),
            StartTime = Start,
            EndTime = Start.AddHours(2),
            TimeRecordInterval = TimeSpan.FromHours(1),
            NumberOfTimes = 3,
            SpeedsKnots = [1, 2, 3],
            DirectionsDegreesTrue = [0, 90, 359.9f],
        })],
    };

    // ── Defects ─────────────────────────────────────────────────────────

    private static Hdf5WriteGroup Instance(Hdf5WriteGroup root, string feature) => root.Group(feature).Group($"{feature}.01");

    private static Hdf5WriteGroup Values(Hdf5WriteGroup root, string feature, int number) => Instance(root, feature).Group($"Group_{number:000}");

    private static Hdf5WriteGroup Positioning(Hdf5WriteGroup root) => Instance(root, "SurfaceCurrent").Group("Positioning");

    private static float BoundOf(Hdf5WriteGroup root, string feature, string name) => (float)Instance(root, feature).Attributes[name];

    private static T[] Repeat<T>(T value, int count) => [.. Enumerable.Repeat(value, count)];

    private static void SetDepth(Hdf5WriteGroup root, int index, Depth value)
    {
        var values = Repeat(new Depth { depth = 5, uncertainty = 0.5f }, 12);
        values[index] = value;
        Values(root, Bathymetry, 1).SetDataset("values", values, 3, 4);
    }

    private static void Describe(Hdf5WriteGroup root, string feature, params Description[] rows) => root.Group("Group_F").SetDataset(feature, rows);

    private static Description Row(string code) => new()
    {
        code = code,
        name = code,
        uom = "metre",
        fillValue = "-9999",
        datatype = "H5T_FLOAT",
        lower = "-99.99",
        upper = "99.99",
        closure = "closedInterval",
    };

    private static void SetTable(Hdf5WriteGroup root, params int[] identifiers) =>
        root.Group(Quality).SetDataset("featureAttributeTable", identifiers.Select(i => new QualityRow { id = (uint)i, bathyCoverage = 1 }).ToArray());

    private static void RemoveBounds(Hdf5WriteGroup instance)
    {
        foreach (var name in new[] { "westBoundLongitude", "eastBoundLongitude", "southBoundLatitude", "northBoundLatitude" })
        {
            instance.RemoveAttribute(name);
        }
    }

    private static void AddGroups(Hdf5WriteGroup instance, int count)
    {
        for (int i = 1; i <= count; i++)
        {
            instance.Group($"Group_{i:000}");
        }
    }

    private static void AddTiling(Hdf5WriteGroup root, int tiles) => Instance(root, Bathymetry).Group("Group_TL")
        .SetAttribute("numTiles", (uint)tiles)
        .SetEnumAttribute("tilingScheme", (Code)1)
        .SetDataset("tiles", new Tile[tiles]);

    private static void CopyAttributes(Hdf5WriteGroup from, Hdf5WriteGroup to)
    {
        foreach (var (name, value) in from.Attributes)
        {
            _ = value switch
            {
                string v => to.SetAttribute(name, v),
                byte v => to.SetAttribute(name, v),
                uint v => to.SetAttribute(name, v),
                float v => to.SetAttribute(name, v),
                double v => to.SetAttribute(name, v),
                Enum v => to.SetEnumAttribute(name, (Code)Convert.ToByte(v, System.Globalization.CultureInfo.InvariantCulture)),
                _ => throw new NotSupportedException(value.GetType().Name),
            };
        }
    }

    // The fields are named as the components in the file.
#pragma warning disable IDE1006, CS0649, SA1307
    private enum Code : byte
    {
        One = 1, Two, Three, Four, Five, Nine = 9,
    }

    private enum Trend : byte
    {
        Unknown, Decreasing, Increasing, Steady,
    }

    private struct Depth
    {
        public float depth;
        public float uncertainty;
    }

    private struct IntegerDepth
    {
        public int depth;
        public float uncertainty;
    }

    private struct OnlyUncertainty
    {
        public float uncertainty;
    }

    private struct Level
    {
        public float waterLevelHeight;
        public Trend waterLevelTrend;
    }

    private struct WideTrend
    {
        public float waterLevelHeight;
        public long waterLevelTrend;
    }

    private struct Current
    {
        public float surfaceCurrentSpeed;
        public float surfaceCurrentDirection;
    }

    private struct ShortNames
    {
        public float speed;
        public float direction;
    }

    private struct Position
    {
        public float latitude;
        public float longitude;
    }

    private struct ShortPosition
    {
        public float lat;
        public float lon;
    }

    private struct ShortDescription
    {
        public string code;
    }

    private struct Description
    {
        public string code;
        public string name;
        [Hdf5Member("uom.name")]
        public string uom;
        public string fillValue;
        public string datatype;
        public string lower;
        public string upper;
        public string closure;
    }

    private struct QualityRow
    {
        public uint id;
        public byte bathyCoverage;
    }

    private struct OnlyId
    {
        public uint id;
    }

    private struct OddColumn
    {
        public uint id;
        public byte colour;
    }

    private struct NestedColumn
    {
        public uint id;
        public Depth bathyCoverage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Tile
    {
        public float westBoundLongitude;
        public float eastBoundLongitude;
        public float southBoundLatitude;
        public float northBoundLatitude;
        public int tileID;
    }
#pragma warning restore IDE1006, CS0649, SA1307
}
