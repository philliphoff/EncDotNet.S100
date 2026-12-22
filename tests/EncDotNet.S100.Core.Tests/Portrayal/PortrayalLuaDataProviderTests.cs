using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Core.Tests.Portrayal;

/// <summary>
/// Tests for <see cref="PortrayalLuaDataProvider"/>, the Part 13 host
/// functions over a portrayal data view (S-100 Part 13 §13-8.2), called the
/// way the Lua rules call them.
/// </summary>
public sealed class PortrayalLuaDataProviderTests
{
    private static readonly SpatialId SharedPoint = new(SpatialType.Point, 7);
    private static readonly SpatialId Line = new(SpatialType.Curve, 8);
    private static readonly SpatialId LineStart = new(SpatialType.Point, 9);
    private static readonly SpatialId LineEnd = new(SpatialType.Point, 10);

    [Fact]
    public void FeatureIds_AreOneBased_InDatasetOrder()
    {
        var (_, host) = Create();

        Assert.Equal([1.0, 2.0, 3.0], host.Get<Func<List<object>>>("HostGetFeatureIDs")());
        var code = host.Get<Func<double, string>>("HostFeatureGetCode");
        Assert.Equal("Bollard", code(1));
        Assert.Equal("Berth", code(3));
        Assert.Equal("", code(4));   // an information type
        Assert.Equal("", code(0));
        Assert.Equal("", code(1.5));
        Assert.Equal("AdditionalInformation", host.Get<Func<double, string>>("HostInformationTypeGetCode")(4));
        Assert.Equal("", host.Get<Func<double, string>>("HostInformationTypeGetCode")(1));
    }

    [Fact]
    public void SimpleAttribute_ReturnsEveryValue()
    {
        var (_, host) = Create();
        var get = host.Get<Func<double, string, string, List<object>>>("HostFeatureGetSimpleAttribute");

        Assert.Equal(["1", "4"], get(1, "", "colour"));
        Assert.Empty(get(2, "", "colour"));
        Assert.Empty(get(99, "", "colour"));
        Assert.Equal(["See notes"], host.Get<Func<double, string, string, List<object>>>("HostInformationTypeGetSimpleAttribute")(4, "", "information"));
    }

    [Fact]
    public void Emit_ReplacesTheLuaIdWithTheExternalId()
    {
        var (provider, host) = Create();
        var emit = host.Get<Func<string, string, string, bool>>("HostPortrayalEmit");

        emit("2", "PointInstruction:BOYGEN03", "");
        emit("2.0", "PointInstruction:BOYGEN04", "");
        emit("unknown", "PointInstruction:QUESMRK1", "");

        Assert.Equal(["buoy", "buoy", "unknown"], provider.EmittedInstructions.Select(e => e.FeatureRef));
    }

    [Theory]
    [InlineData("1", "Bollard")]
    [InlineData("1.0", "Bollard")]
    [InlineData("berth", "Berth")]
    [InlineData("4", null)]          // an information type
    [InlineData("info", null)]
    [InlineData("99999", null)]
    [InlineData("not-a-number", null)]
    [InlineData("", null)]
    public void GetFeatureTypeCode_ResolvesLuaAndExternalIds(string featureRef, string? expected)
    {
        var (provider, _) = Create();

        Assert.Equal(expected, provider.GetFeatureTypeCode(featureRef));
    }

    [Theory]
    [InlineData("buoy", 2.0)]
    [InlineData("berth", 3.0)]
    [InlineData("info", null)]      // an information type
    [InlineData("2", null)]         // a Lua id, not an external id
    [InlineData("unknown", null)]
    public void TryGetLuaFeatureId_MapsTheExternalId(string featureRef, double? expected)
    {
        var (provider, _) = Create();

        Assert.Equal(expected is not null, provider.TryGetLuaFeatureId(featureRef, out var luaId));
        if (expected is { } id)
            Assert.Equal(id, luaId);
    }

    [Fact]
    public void Associations_SelectByKindAssociationAndRole()
    {
        var (_, host) = Create();
        var features = host.Get<Func<double, string, string?, List<object>>>("HostFeatureGetAssociatedFeatureIDs");
        var information = host.Get<Func<double, string, string?, List<object>>>("HostFeatureGetAssociatedInformationIDs");

        Assert.Equal([2.0], features(3, "StructureEquipment", null));
        Assert.Equal([2.0], features(3, "StructureEquipment", "theEquipment"));
        Assert.Empty(features(3, "StructureEquipment", "theStructure"));
        Assert.Equal([4.0], information(3, "AdditionalInformation", "theInformation"));
        Assert.Empty(information(3, "TextAssociation", null));
    }

    [Theory]
    [InlineData("AdditionalInformation", "theInformation", "AdditionalInformation", "theInformation", true)]
    [InlineData("AdditionalInformation", "theInformation", "AdditionalInformation", null, true)]
    [InlineData("AdditionalInformation", "theInformation", "TextAssociation", null, false)]
    [InlineData("AdditionalInformation", "theInformation", "AdditionalInformation", "theOrganisation", false)]
    [InlineData(null, "AdditionalInformation", "AdditionalInformation", null, true)] // element named after the association
    [InlineData(null, "customRole", "SomeAssociation", "customRole", true)]           // unbound role, named by the rule
    [InlineData(null, "customRole", "SomeAssociation", null, false)]
    public void MatchesAssociation(string? association, string role, string asked, string? askedRole, bool expected)
    {
        var candidate = new PortrayalAssociation(PortrayalAssociationKind.Information, association, role, 0);

        Assert.Equal(expected, PortrayalLuaDataProvider.MatchesAssociation(candidate, asked, askedRole));
    }

    [Fact]
    public void SpatialAccess_ReturnsRecordShapes()
    {
        var (_, host) = Create();

        var associations = Assert.IsType<List<object>>(host.Get<Func<double, object?>>("HostFeatureGetSpatialAssociations")(1));
        var association = Assert.IsType<Dictionary<string, object?>>(Assert.Single(associations));
        Assert.Equal("110:7", association["SpatialID"]);
        Assert.Equal("Point", association["SpatialType"]);
        Assert.Equal("Forward", association["Orientation"]);
        Assert.Null(host.Get<Func<double, object?>>("HostFeatureGetSpatialAssociations")(4));

        var data = host.Get<Func<string, object?>>("HostGetSpatialData");
        var point = Assert.IsType<Dictionary<string, object?>>(data("110:7"));
        Assert.Equal("Point", point["RecordType"]);
        Assert.Equal("-76.25", point["X"]);
        Assert.Equal("36.5", point["Y"]);

        var curve = Assert.IsType<Dictionary<string, object?>>(data("120:8"));
        Assert.Equal("Curve", curve["RecordType"]);
        Assert.Equal("110:9", curve["StartPointID"]);
        Assert.Equal("110:10", curve["EndPointID"]);
        Assert.Single(Assert.IsType<List<object>>(curve["ControlPoints"]));

        Assert.Null(data("120:999"));
        Assert.Null(data("garbage"));

        Assert.Equal([1.0, 2.0], host.Get<Func<string, List<object>>>("HostSpatialGetAssociatedFeatureIDs")("110:7"));
        Assert.Equal([4.0], host.Get<Func<string, string, string?, List<object>>>("HostSpatialGetAssociatedInformationIDs")("120:8", "SpatialQuality", null));
    }

    [Fact]
    public void TypeInformation_ComesFromTheCatalogue()
    {
        var (_, host) = Create();

        Assert.Equal(["Bollard", "Berth"], host.Get<Func<List<object>>>("HostGetFeatureTypeCodes")());

        var berth = host.Get<Func<string, IReadOnlyDictionary<string, object?>>>("HostGetFeatureTypeInfo")("Berth");
        Assert.Equal("FeatureType", berth["Type"]);
        var bindings = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(berth["AttributeBindings"]);
        var colour = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(bindings["colour"]);
        Assert.Equal(1.0, colour["LowerMultiplicity"]);
        Assert.Null(colour["UpperMultiplicity"]);
        Assert.Equal(true, colour["Sequential"]);

        var information = host.Get<Func<string, IReadOnlyDictionary<string, object?>>>("HostGetInformationTypeInfo")("AdditionalInformation");
        Assert.Equal("InformationType", information["Type"]);

        var simple = host.Get<Func<string, IReadOnlyDictionary<string, object?>>>("HostGetSimpleAttributeTypeInfo")("colour");
        var listed = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(simple["ListedValues"]);
        var white = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(listed["1"]);
        Assert.Equal("white", white["Label"]);
        Assert.Equal(1.0, white["Code"]);

        Assert.Empty(host.Get<Func<string, IReadOnlyDictionary<string, object?>>>("HostGetFeatureTypeInfo")("Unknown"));
    }

    [Fact]
    public void PostLoadScripts_AreTheStandardShimsThenTheProductScripts()
    {
        var view = new InMemoryPortrayalDataView();

        Assert.Equal(PortrayalLuaShims.Standard, new PortrayalLuaDataProvider(view, new Catalogue()).PostLoadScripts);
        Assert.Equal(
            [.. PortrayalLuaShims.Standard, "-- patch"],
            new PortrayalLuaDataProvider(view, new Catalogue(), postLoadScripts: ["-- patch"]).PostLoadScripts);
    }

    private static (PortrayalLuaDataProvider Provider, HostFunctionCapture Host) Create()
    {
        var view = new InMemoryPortrayalDataView();
        var shared = new SpatialAssociation(SharedPoint, SpatialOrientation.Forward);
        var bollard = view.AddFeature("Bollard", "bollard", shared);
        var buoy = view.AddFeature("MooringBuoy", "buoy", shared);
        var berth = view.AddFeature("Berth", "berth", new SpatialAssociation(Line, SpatialOrientation.Forward));
        var info = view.AddInformation("AdditionalInformation", "info");

        view.SetAttribute(bollard, "colour", "1", "4");
        view.SetAttribute(info, "information", "See notes");
        view.AddAssociation(berth, new PortrayalAssociation(PortrayalAssociationKind.Feature, "StructureEquipment", "theEquipment", buoy));
        view.AddAssociation(berth, new PortrayalAssociation(PortrayalAssociationKind.Information, "AdditionalInformation", "theInformation", info));

        view.AddRecord(new SpatialPoint { Id = SharedPoint, Position = new GeoPosition(36.5, -76.25) });
        view.AddRecord(new SpatialPoint { Id = LineStart, Position = new GeoPosition(36.5, -76.0) });
        view.AddRecord(new SpatialPoint { Id = LineEnd, Position = new GeoPosition(36.6, -76.0) });
        view.AddRecord(new SpatialCurve
        {
            Id = Line,
            StartPoint = LineStart,
            EndPoint = LineEnd,
            ControlPoints = [new GeoPosition(36.55, -76.1)],
            InformationAssociations = [new PortrayalAssociation(PortrayalAssociationKind.Information, "SpatialQuality", "theQualityInformation", info)],
        });

        var provider = new PortrayalLuaDataProvider(view, new Catalogue(), trace: _ => { });
        var host = new HostFunctionCapture();
        provider.RegisterHostFunctions(host);
        return (provider, host);
    }

    private sealed class Catalogue : ITypeInformationResolver
    {
        private static readonly AttributeBindingInformation Colour = new("colour", 1, null, true);

        public IReadOnlyList<string> GetCodes(CatalogueItemKind kind) =>
            kind == CatalogueItemKind.FeatureType ? ["Bollard", "Berth"] : [];

        public ObjectTypeInformation? GetFeatureType(string code) =>
            code is "Bollard" or "Berth" ? new ObjectTypeInformation { Code = code, Name = code, AttributeBindings = [Colour] } : null;

        public ObjectTypeInformation? GetInformationType(string code) =>
            code == "AdditionalInformation" ? new ObjectTypeInformation { Code = code, Name = "Additional information" } : null;

        public SimpleAttributeInformation? GetSimpleAttribute(string code) =>
            code == "colour"
                ? new SimpleAttributeInformation { Code = code, Name = "Colour", ValueType = "enumeration", ListedValues = [new("white", "1")] }
                : null;

        public ComplexAttributeInformation? GetComplexAttribute(string code) => null;
    }
}
