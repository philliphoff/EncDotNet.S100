using System.Collections.ObjectModel;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Cells written against S-101 2.0.0 portrayed with the bundled S-101 2.1.0
/// catalogues, and the 2.1.0 context parameters. Covers the feature class
/// renames (<see cref="S101LegacyFeatureNames"/>), attributes FC 2.1.0 moved out
/// of complexes, the load-time guard on the 2.1.0 bridge span rules and the
/// <c>PreferredLanguage</c> / <c>SafetyHeight</c> context parameters.
/// </summary>
public class S101Edition21CompatibilityTests
{
    private const string DefaultSymbol = "QUESMRK1";
    private const byte RcnmPoint = 110;
    private const byte RcnmCurveSegment = 120;
    private const byte RcnmSurface = 130;

    private static readonly SpecVersion Edition20 = new(2, 0, 0);
    private static readonly SpecVersion Edition21 = new(2, 1, 0);

    public static TheoryData<LuaEngineKind> Engines => [LuaEngineKind.LuaCSharp, LuaEngineKind.MoonSharp];

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task A_2_0_SweptArea_draws_as_a_HighConfidenceDepthArea_under_2_1(LuaEngineKind engine)
    {
        var dataset = Cell("SweptArea", Geometry.Surface, [("depthRangeMinimumValue", 1, "12.5", 0)]);

        var emitted = await PortrayAsync(dataset, Edition21, MarinerSettings.Default, engine);

        var instructions = Instructions(emitted);
        Assert.DoesNotContain(DefaultSymbol, instructions);
        Assert.Contains("PointInstruction:SWPARE51", instructions);
    }

    [Fact]
    public async Task SweptArea_keeps_its_own_rule_under_2_0()
    {
        var dataset = Cell("SweptArea", Geometry.Surface, [("depthRangeMinimumValue", 1, "12.5", 0)]);

        var instructions = Instructions(await PortrayAsync(dataset, Edition20, MarinerSettings.Default));

        Assert.DoesNotContain(DefaultSymbol, instructions);
        Assert.Contains("SWPARE51", instructions);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task A_2_0_stream_orientation_complex_still_rotates_the_arrow_under_2_1(LuaEngineKind engine)
    {
        // S-101 2.0.0 nests orientationValue in the orientation complex; FC
        // 2.1.0 binds it directly on TidalStreamFloodEbb.
        var dataset = Cell("TidalStreamFloodEbb", Geometry.Point,
        [
            ("categoryOfTidalStream", 1, "1", 0),
            ("orientation", 1, "", 0),
            ("orientationValue", 1, "123.5", 2),
            ("speed", 1, "", 0),
            ("speedMaximum", 1, "2.5", 4),
        ]);

        foreach (var version in new[] { Edition20, Edition21 })
        {
            var instructions = Instructions(await PortrayAsync(dataset, version, MarinerSettings.Default, engine));
            Assert.Contains("Rotation:GeographicCRS,123.5", instructions);
        }
    }

    /// <summary>
    /// A north cardinal mark is black over yellow. Its topmark's black isn't a
    /// third band, which would make it the black-yellow-black of an east mark.
    /// </summary>
    [Theory]
    [MemberData(nameof(Engines))]
    public async Task A_topmark_colour_is_not_a_band_of_the_mark(LuaEngineKind engine)
    {
        var dataset = Cell("CardinalBeacon", Geometry.Point,
        [
            ("beaconShape", 1, "5", 0),
            ("categoryOfCardinalMark", 1, "1", 0),
            ("colour", 1, "2", 0),
            ("colour", 2, "6", 0),
            ("topmark", 1, "", 0),
            ("colour", 1, "2", 5),
            ("topmarkDaymarkShape", 1, "13", 5),
        ]);

        foreach (var version in new[] { Edition20, Edition21 })
        {
            var instructions = Instructions(await PortrayAsync(dataset, version, MarinerSettings.Default, engine));
            Assert.Contains("PointInstruction:BCNGEN22", instructions);
            Assert.DoesNotContain("PointInstruction:BCNGEN23", instructions);
        }
    }

    /// <summary>Repeats are numbered 1, 2, 3 in ATIX (S-100 Part 10a §10a-5.1.1); every sector is drawn.</summary>
    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Every_sector_of_a_light_is_drawn(LuaEngineKind engine)
    {
        var rows = new List<(string, ushort, string, ushort)>
        {
            ("height", 1, "25", 0),
            ("sectorCharacteristics", 1, "", 0),
            ("lightCharacteristic", 1, "1", 2),
        };
        ushort repeat = 0;
        foreach (var (colour, from, to) in new[] { ("3", "10", "50"), ("1", "50", "90"), ("4", "90", "130") })
        {
            rows.Add(("lightSector", ++repeat, "", 2));
            var sector = (ushort)rows.Count;
            rows.Add(("colour", 1, colour, sector));
            rows.Add(("valueOfNominalRange", 1, "8", sector));
            rows.Add(("sectorLimit", 1, "", sector));
            var limit = (ushort)rows.Count;
            rows.Add(("sectorLimitOne", 1, "", limit));
            rows.Add(("sectorBearing", 1, from, (ushort)rows.Count));
            rows.Add(("sectorLimitTwo", 1, "", limit));
            rows.Add(("sectorBearing", 1, to, (ushort)rows.Count));
        }

        var dataset = Cell("LightSectored", Geometry.Point, rows);

        foreach (var version in new[] { Edition20, Edition21 })
        {
            var instructions = Instructions(await PortrayAsync(dataset, version, MarinerSettings.Default, engine));
            Assert.All(new[] { "LITRD", "LITYW", "LITGN" }, colour => Assert.Contains(colour, instructions));
        }
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task A_span_without_a_clearance_is_a_hazard_not_a_rule_failure_under_2_1(LuaEngineKind engine)
    {
        // Upstream SpanFixed indexes verticalClearanceFixed.verticalClearanceValue
        // without a nil check; the load-time guard lets the rule run.
        var dataset = Cell("SpanFixed", Geometry.Curve, []);

        var instructions = Instructions(await PortrayAsync(dataset, Edition21, MarinerSettings.Default, engine));

        Assert.DoesNotContain(DefaultSymbol, instructions);
        Assert.Contains("AlertReference:NavHazard", instructions);
        Assert.Contains("LineInstruction:_simple_", instructions);
    }

    [Theory]
    [InlineData(30.0, true)]
    [InlineData(20.0, true)]
    [InlineData(10.0, false)]
    public async Task A_span_is_a_hazard_when_its_clearance_is_at_or_below_the_safety_height(double safetyHeight, bool hazard)
    {
        var dataset = Cell("SpanFixed", Geometry.Curve,
        [
            ("verticalClearanceFixed", 1, "", 0),
            ("verticalClearanceValue", 1, "20", 1),
        ]);
        var settings = MarinerSettings.Default with { SafetyHeight = Length.FromMetres(safetyHeight) };

        var instructions = Instructions(await PortrayAsync(dataset, Edition21, settings));

        Assert.Equal(hazard, instructions.Contains("AlertReference:NavHazard", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_span_with_clearance_above_the_safety_height_is_not_a_hazard()
    {
        var dataset = Cell("SpanFixed", Geometry.Curve,
        [
            ("verticalClearanceFixed", 1, "", 0),
            ("verticalClearanceValue", 1, "45", 1),
        ]);

        var instructions = Instructions(await PortrayAsync(dataset, Edition21, MarinerSettings.Default));

        Assert.DoesNotContain("AlertReference:NavHazard", instructions);
    }

    [Theory]
    [InlineData("", "Puget Sound", "Puget Sound")]
    [InlineData("fra", "Détroit de Puget", "Détroit de Puget")]
    [InlineData("deu", "Puget Sound", "Puget Sound")]
    // 2.1.0 tries the whole list; 2.0.0 takes only the first language (NationalLanguage).
    [InlineData("deu,fra", "Détroit de Puget", "Puget Sound")]
    public async Task Names_follow_the_preferred_languages(string languages, string expected21, string expected20)
    {
        var dataset = Cell("SeaAreaNamedWaterArea", Geometry.Point,
        [
            ("featureName", 1, "", 0),
            ("name", 1, "Puget Sound", 1),
            ("language", 1, "eng", 1),
            ("nameUsage", 1, "1", 1),
            ("featureName", 1, "", 0),
            ("name", 1, "Détroit de Puget", 5),
            ("language", 1, "fra", 5),
            ("nameUsage", 1, "2", 5),
        ]);
        Assert.True(PreferredLanguages.TryParse(languages, out var preferred));
        var settings = MarinerSettings.Default with { PreferredLanguages = preferred };

        foreach (var (version, expected) in new[] { (Edition21, expected21), (Edition20, expected20) })
        {
            var instructions = Instructions(await PortrayAsync(dataset, version, settings));
            Assert.True(instructions.Contains(expected, StringComparison.Ordinal), $"{version}: {instructions}");
        }
    }

    /// <summary>
    /// Attributes in S-101 FC 2.0.0 that FC 2.1.0 removes. A cell carrying them
    /// still portrays: no 2.1.0 rule reads them (<c>numberOfFeatures</c> and
    /// <c>orientationValue</c> now bind directly and resolve at any depth).
    /// </summary>
    private static readonly HashSet<string> AttributesRemovedIn21 =
        ["multiplicityOfFeatures", "multiplicityKnown"];

    [Fact]
    public async Task Every_2_0_feature_class_resolves_to_a_2_1_class()
    {
        var fc20 = await ReadFeatureCatalogueAsync(Edition20);
        var fc21 = await ReadFeatureCatalogueAsync(Edition21);
        var defined21 = fc21.FeatureTypes.Select(f => f.Code).ToHashSet(StringComparer.Ordinal);

        var unmapped = fc20.FeatureTypes
            .Select(f => f.Code)
            .Where(code => !defined21.Contains(S101LegacyFeatureNames.Normalize(code, isDefined: defined21.Contains)))
            .ToList();

        Assert.Empty(unmapped);
    }

    [Fact]
    public async Task Every_2_0_attribute_is_in_2_1_or_known_to_be_removed()
    {
        var fc20 = await ReadFeatureCatalogueAsync(Edition20);
        var fc21 = await ReadFeatureCatalogueAsync(Edition21);
        static IEnumerable<string> Codes(FeatureCatalogue fc)
            => fc.SimpleAttributes.Select(a => a.Code).Concat(fc.ComplexAttributes.Select(a => a.Code));
        var defined21 = Codes(fc21).ToHashSet(StringComparer.Ordinal);

        var missing = Codes(fc20).Where(c => !defined21.Contains(c)).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(AttributesRemovedIn21.Order(StringComparer.Ordinal), missing);
    }

    private static async Task<FeatureCatalogue> ReadFeatureCatalogueAsync(SpecVersion version)
    {
        await using var stream = Specification.TryOpenFeatureCatalogue("S-101", version)
            ?? throw new InvalidOperationException($"S-101 {version} feature catalogue not bundled.");
        return FeatureCatalogueReader.Read(stream);
    }

    private enum Geometry
    {
        Point,
        Curve,
        Surface,
    }

    private static string Instructions(IReadOnlyList<EmittedInstruction> emitted)
        => string.Join(";", emitted.Where(e => e.FeatureRef == "1").Select(e => e.InstructionString));

    private static async Task<IReadOnlyList<EmittedInstruction>> PortrayAsync(
        S101Dataset dataset, SpecVersion version, MarinerSettings settings, LuaEngineKind? engine = null)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fcStream = Specification.TryOpenFeatureCatalogue("S-101", version)
            ?? throw new InvalidOperationException($"S-101 {version} feature catalogue not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);

        using var pcSource = Specification.CreatePortrayalCatalogueSource("S-101", version);
        var pcProvider = await PortrayalCatalogueProvider.OpenAsync(pcSource, cancellationToken: ct);
        var luaEngine = TestLuaEngine.Create(engine ?? TestLuaEngine.Kind);
        var catalogue = new VectorPortrayalCatalogue(pcProvider, "S-101");
        await catalogue.SwitchPaletteAsync(PaletteType.Day, ct);

        var executor = S101LuaPortrayal.CreateRuleExecutor(luaEngine, dataset, catalogue, fc);
        return await executor.ExecuteRawAsync(settings);
    }

    // One feature (record 1) of class featureCode with the given attribute
    // rows (code, index, value, parent) on a point, a curve or a square
    // surface. A row's parent is the 1-based position of its complex's row
    // (PAIX), or 0 at the top level.
    private static S101Dataset Cell(
        string featureCode, Geometry geometry, IReadOnlyList<(string Code, ushort Index, string Value, ushort Parent)> attributes)
    {
        var codes = attributes.Select(a => a.Code).Distinct(StringComparer.Ordinal)
            .Select((code, i) => (code, numeric: (ushort)(i + 1)))
            .ToDictionary(p => p.code, p => p.numeric, StringComparer.Ordinal);

        var points = new Dictionary<uint, S101PointRecord>
        {
            [1] = new() { RecordId = 1, Y = 0, X = 0 },
            [2] = new() { RecordId = 2, Y = 0, X = 10 },
        };
        var curves = new Dictionary<uint, S101CurveSegmentRecord>();
        var surfaces = new Dictionary<uint, S101SurfaceRecord>();
        S101SpatialAssociation spatial;
        switch (geometry)
        {
            case Geometry.Point:
                spatial = new S101SpatialAssociation(RcnmPoint, 1, 1);
                break;
            case Geometry.Curve:
                curves[10] = new S101CurveSegmentRecord
                {
                    RecordId = 10,
                    PointAssociations = [new S101PointAssociation(RcnmPoint, 1, 1), new S101PointAssociation(RcnmPoint, 2, 2)],
                    IntermediateCoordinates = [],
                };
                spatial = new S101SpatialAssociation(RcnmCurveSegment, 10, 1);
                break;
            default:
                curves[10] = new S101CurveSegmentRecord
                {
                    RecordId = 10,
                    PointAssociations = [new S101PointAssociation(RcnmPoint, 1, 1), new S101PointAssociation(RcnmPoint, 1, 2)],
                    IntermediateCoordinates = [(0, 10), (10, 10), (10, 0)],
                };
                surfaces[20] = new S101SurfaceRecord
                {
                    RecordId = 20,
                    RingAssociations = [new S101RingAssociation(RcnmCurveSegment, 10, 1, 1)],
                };
                spatial = new S101SpatialAssociation(RcnmSurface, 20, 1);
                break;
        }

        var document = new S101Document
        {
            Identification = new S101DatasetIdentification { DatasetName = "edition21" },
            StructureInfo = new S101DatasetStructureInfo
            {
                CoordinateMultiplicationFactorX = 1,
                CoordinateMultiplicationFactorY = 1,
                CoordinateMultiplicationFactorZ = 10,
            },
            FeatureTypeCatalogue = new Dictionary<ushort, string> { [1] = featureCode },
            AttributeTypeCatalogue = codes.ToDictionary(p => p.Value, p => p.Key),
            Points = points,
            MultiPoints = ReadOnlyDictionary<uint, S101MultiPointRecord>.Empty,
            CurveSegments = curves,
            CompositeCurves = ReadOnlyDictionary<uint, S101CompositeCurveRecord>.Empty,
            Surfaces = surfaces,
            Features =
            [
                new S101FeatureRecord
                {
                    RecordId = 1,
                    FeatureTypeCode = 1,
                    SpatialAssociations = [spatial],
                    Attributes = [.. attributes.Select(a => new S101Attribute(codes[a.Code], a.Index, a.Value, a.Parent))],
                    FeatureAssociations = [],
                    InformationAssociations = [],
                },
            ],
            InformationTypes = ReadOnlyDictionary<uint, S101InformationRecord>.Empty,
            InformationTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            InformationAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            FeatureAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            RoleCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        };
        return S101Dataset.FromDocument(document);
    }
}
