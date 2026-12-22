using System.Collections.ObjectModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Tests for the view the S-101 Lua rules read
/// (<see cref="S101LuaPortrayal.CreateDataView"/>): legacy feature names mapped
/// to the catalogue's (the <see cref="S101PortrayalWorkarounds.LegacyFeatureNames"/>
/// workaround, hook H3), the water level applied to depths, clearances and
/// soundings (S-98 Appendix D-3.1), and the generic Part 13 host over it
/// (S-100 Part 13 §13-8.2.1).
/// </summary>
public sealed class S101LuaPortrayalDataViewTests
{
    private const ushort ValueOfDepthContour = 1;
    private const ushort VerticalClearanceFixed = 2;
    private const ushort VerticalClearanceValue = 3;

    [Fact]
    public void FeatureCodes_AreMappedToTheCataloguesNames()
    {
        var view = S101LuaPortrayal.CreateDataView(Dataset(), FeatureCatalogue());
        var encoded = new S101PortrayalDataView(Dataset(), FeatureCatalogue());

        // 1.x → 2.0.0, then 2.0.0 → 2.1.0 because the catalogue defines only the new name.
        Assert.Equal("BuoyLateral", encoded.GetCode(0));
        Assert.Equal("LateralBuoy", view.GetCode(0));
        Assert.Equal("HighConfidenceDepthArea", view.GetCode(1));
        Assert.Equal("DepthContour", view.GetCode(2));

        // Information types keep their codes; identifiers pass through.
        Assert.Equal("ContactDetails", view.GetCode(4));
        Assert.Equal("22", view.GetExternalId(1));
        Assert.True(view.TryGetHandle("24", out var bridge));
        Assert.Equal(3, bridge);
    }

    [Fact]
    public void WithoutAWaterLevel_ValuesAreAsEncoded()
    {
        var view = S101LuaPortrayal.CreateDataView(Dataset(), FeatureCatalogue());

        Assert.Equal(["10"], view.GetSimpleAttribute(2, null, "valueOfDepthContour"));
        Assert.Equal(["23.0"], view.GetSimpleAttribute(3, "verticalClearanceFixed:1", "verticalClearanceValue"));
        var soundings = Assert.IsType<SpatialMultiPoint>(view.GetSpatial(new SpatialId(SpatialType.MultiPoint, 5)));
        Assert.Equal([12.5, 3.0], soundings.Z);
    }

    [Fact]
    public void AWaterLevel_ShiftsDepthsClearancesAndSoundings()
    {
        var shift = new S101VerticalShift(
            new Dictionary<uint, double> { [23] = 1.5 },
            (latitude, _) => latitude > 50.5 ? 0.4 : null,
            new Dictionary<(uint, string), double> { [(24, "verticalClearanceFixed")] = 1.4 });
        var view = S101LuaPortrayal.CreateDataView(Dataset(), FeatureCatalogue(), shift);

        // Depths: more water. Clearances: less clearance (§2.5).
        Assert.Equal(["11.5"], view.GetSimpleAttribute(2, null, "valueOfDepthContour"));
        Assert.Equal(["21.6"], view.GetSimpleAttribute(3, "verticalClearanceFixed:1", "verticalClearanceValue"));

        // Each sounding gets the water level at its own position.
        var soundings = Assert.IsType<SpatialMultiPoint>(view.GetSpatial(new SpatialId(SpatialType.MultiPoint, 5)));
        Assert.Equal([12.5, 3.4], soundings.Z);
        Assert.Equal(2, soundings.Positions.Count);
    }

    [Fact]
    public void AWaterLevel_ShiftsTheVisitedDepthsAndClearancesToo()
    {
        var shift = new S101VerticalShift(
            new Dictionary<uint, double> { [23] = 1.5 },
            (_, _) => null,
            new Dictionary<(uint, string), double> { [(24, "verticalClearanceFixed")] = 1.4 });
        var view = S101LuaPortrayal.CreateDataView(Dataset(), FeatureCatalogue(), shift);

        var contour = new RecordingVisitor();
        view.VisitAttributes(2, contour);
        var bridge = new RecordingVisitor();
        view.VisitAttributes(3, bridge);

        Assert.Equal(["valueOfDepthContour=11.5"], contour.Events);
        Assert.Equal(["(verticalClearanceFixed", "verticalClearanceValue=21.6", ")"], bridge.Events);
    }

    [Fact]
    public void LuaHost_NamesFeatures1ToN_AndEmitsRecordIds()
    {
        var provider = S101LuaPortrayal.CreateDataProvider(Dataset(), FeatureCatalogue());
        var context = new RecordingLuaContext();
        provider.RegisterHostFunctions(context);

        var ids = Assert.IsType<Func<List<object>>>(context.Globals["HostGetFeatureIDs"])();
        Assert.Equal([1.0, 2.0, 3.0, 4.0], ids);
        var getCode = Assert.IsType<Func<double, string>>(context.Globals["HostFeatureGetCode"]);
        Assert.Equal("LateralBuoy", getCode(1));

        Assert.True(provider.TryGetLuaFeatureId("22", out var luaId));
        Assert.Equal(2.0, luaId);
        Assert.False(provider.TryGetLuaFeatureId("150:30", out _));

        var emit = Assert.IsType<Func<string, string, string, bool>>(context.Globals["HostPortrayalEmit"]);
        emit("2", "PointInstruction:QUESMRK1", "");
        Assert.Equal("22", Assert.Single(provider.EmittedInstructions).FeatureRef);
    }

    [Fact]
    public void WithoutTheLegacyNameWorkaround_CodesAreAsEncoded()
    {
        var view = S101LuaPortrayal.CreateDataView(Dataset(), FeatureCatalogue(), workarounds: PortrayalWorkaroundSet.Empty);

        Assert.Equal("BuoyLateral", view.GetCode(0));
        Assert.Equal("SweptArea", view.GetCode(1));
    }

    [Fact]
    public void DataProvider_RunsTheS101Preludes()
    {
        var provider = S101LuaPortrayal.CreateDataProvider(Dataset(), FeatureCatalogue());

        Assert.Equal(
            [.. EncDotNet.S100.Pipelines.Vector.Lua.PortrayalLuaShims.Standard, S101LuaPortrayal.FeatureNamePatch, S101LuaPortrayal.SpanClearanceGuard],
            provider.PostLoadScripts);
    }

    private sealed class RecordingVisitor : IPortrayalAttributeVisitor
    {
        public List<string> Events { get; } = [];

        public void SimpleAttribute(string code, string value) => Events.Add($"{code}={value}");

        public void BeginComplexAttribute(string code) => Events.Add($"({code}");

        public void EndComplexAttribute() => Events.Add(")");
    }

    private static FeatureCatalogue FeatureCatalogue() => new()
    {
        Name = "S-101 test",
        ProductId = "S-101",
        VersionNumber = "2.1.0",
        VersionDate = "2025-01-01",
        FeatureTypes =
        [
            new FeatureType { Code = "LateralBuoy", Name = "Lateral buoy" },
            new FeatureType { Code = "HighConfidenceDepthArea", Name = "High confidence depth area" },
            new FeatureType { Code = "DepthContour", Name = "Depth contour" },
            new FeatureType { Code = "Bridge", Name = "Bridge" },
        ],
        ComplexAttributes = [new ComplexAttribute { Name = "Vertical clearance fixed", Code = "verticalClearanceFixed" }],
    };

    // Lateral buoy 21 (a 1.x name), swept area 22 (a 2.0.0 name), depth
    // contour 23, bridge 24, and soundings at 50° and 51° N. COMF 10^7, SOMF 10.
    private static S101Dataset Dataset() => S101Dataset.FromDocument(new S101Document
    {
        Identification = new S101DatasetIdentification { DatasetName = "ADJUSTED.000" },
        StructureInfo = new S101DatasetStructureInfo
        {
            CoordinateMultiplicationFactorX = 10_000_000,
            CoordinateMultiplicationFactorY = 10_000_000,
            CoordinateMultiplicationFactorZ = 10,
        },
        FeatureTypeCatalogue = Map<ushort>((1, "BuoyLateral"), (2, "SweptArea"), (3, "DepthContour"), (4, "Bridge")),
        AttributeTypeCatalogue = Map<ushort>(
            (ValueOfDepthContour, "valueOfDepthContour"),
            (VerticalClearanceFixed, "verticalClearanceFixed"),
            (VerticalClearanceValue, "verticalClearanceValue")),
        Points = ReadOnlyDictionary<uint, S101PointRecord>.Empty,
        MultiPoints = new Dictionary<uint, S101MultiPointRecord>
        {
            [5] = new() { RecordId = 5, Points = [(500_000_000, -10_000_000, 125), (510_000_000, -10_000_000, 30)] },
        },
        CurveSegments = ReadOnlyDictionary<uint, S101CurveSegmentRecord>.Empty,
        CompositeCurves = ReadOnlyDictionary<uint, S101CompositeCurveRecord>.Empty,
        Surfaces = ReadOnlyDictionary<uint, S101SurfaceRecord>.Empty,
        Features =
        [
            new S101FeatureRecord { RecordId = 21, FeatureTypeCode = 1 },
            new S101FeatureRecord { RecordId = 22, FeatureTypeCode = 2 },
            new S101FeatureRecord
            {
                RecordId = 23,
                FeatureTypeCode = 3,
                Attributes = [new S101Attribute(ValueOfDepthContour, 1, "10")],
            },
            new S101FeatureRecord
            {
                RecordId = 24,
                FeatureTypeCode = 4,
                Attributes =
                [
                    new S101Attribute(VerticalClearanceFixed, 1, ""),
                    new S101Attribute(VerticalClearanceValue, 1, "23.0", 1),
                ],
            },
        ],
        InformationTypes = new Dictionary<uint, S101InformationRecord>
        {
            [30] = new() { RecordId = 30, InformationTypeCode = 1 },
        },
        InformationTypeCatalogue = Map<ushort>((1, "ContactDetails")),
        InformationAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        FeatureAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        RoleCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
    });

    private static ReadOnlyDictionary<TKey, string> Map<TKey>(params (TKey Key, string Value)[] entries)
        where TKey : notnull =>
        new(entries.ToDictionary(e => e.Key, e => e.Value));

    /// <summary>Records the host functions a provider registers, without a Lua engine.</summary>
    private sealed class RecordingLuaContext : ILuaContext
    {
        public Dictionary<string, object?> Globals { get; } = [];

        public void Execute(string source) { }

        public void SetModuleLoader(Func<string, string?> loader) { }

        public void SetGlobal(string name, object? value) => Globals[name] = value;

        public object? GetGlobal(string name) => Globals.GetValueOrDefault(name);

        public object? Call(string functionName, params object?[] args) => null;

        public object?[] CallMultiReturn(string functionName, params object?[] args) => [];

        public string DescribeError(Exception exception) => exception.Message;

        public void Dispose() { }
    }
}
