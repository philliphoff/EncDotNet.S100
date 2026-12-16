using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S127.Tests;

/// <summary>
/// The S-127 Lua host: the generic <see cref="PortrayalLuaDataProvider"/>
/// over a <see cref="GmlPortrayalDataView"/> of S-127 GML (S-100 Part 13
/// §13-8.2.1; Part 10b), called the way the S-127 Edition 2.0.0 rules and
/// their framework scripts call it (for example
/// <c>GetInformationAssociation('AdditionalInformation', 'theInformation', …)</c>
/// in <c>S100Scripting.lua</c>).
/// </summary>
/// <remarks>
/// In <c>marine_relationships.gml</c> the Lua ids are the five features
/// (pbp1 1, vts1 2, ra1 3, ss1 4, ps1 5) followed by the four information
/// types (auth1 6, cd1 7, sh1 8, ni1 9).
/// </remarks>
public class S127LuaHostTests
{
    private static readonly Lazy<FeatureCatalogue> Catalogue = new(() =>
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-127")
            ?? throw new InvalidOperationException("S-127 FC not bundled.");
        return FeatureCatalogueReader.Read(stream);
    });

    private static Dictionary<string, object?> Host(string fileName)
    {
        var dataset = S127Dataset.Open(Path.Combine(AppContext.BaseDirectory, "TestData", fileName));
        var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, Catalogue.Value);
        var provider = new PortrayalLuaDataProvider(view, Catalogue.Value, trace: _ => { });
        var context = new Capture();
        provider.RegisterHostFunctions(context);
        return context.Globals;
    }

    private static Func<double, string, string?, List<object>> InformationIds(Dictionary<string, object?> host) =>
        (Func<double, string, string?, List<object>>)host["HostFeatureGetAssociatedInformationIDs"]!;

    private static Func<double, string, string?, List<object>> FeatureIds(Dictionary<string, object?> host) =>
        (Func<double, string, string?, List<object>>)host["HostFeatureGetAssociatedFeatureIDs"]!;

    [Fact]
    public void InformationTypes_FollowTheFeatures()
    {
        var host = Host("marine_relationships.gml");
        var code = (Func<double, string>)host["HostInformationTypeGetCode"]!;

        Assert.Equal("Authority", code(6));
        Assert.Equal("ContactDetails", code(7));
        Assert.Equal("ServiceHours", code(8));
        Assert.Equal("NauticalInformation", code(9));
        Assert.Equal("PilotService", ((Func<double, string>)host["HostFeatureGetCode"]!)(5));
    }

    [Fact]
    public void AdditionalInformation_BoundOnTheAbstractFeatureType_IsAnswered()
    {
        // FC 2.0.0 binds theInformation → AdditionalInformation on the
        // abstract FeatureType, which PilotBoardingPlace inherits; it is the
        // association S100Scripting.lua's ProcessNauticalInformation asks for.
        var information = InformationIds(Host("marine_relationships.gml"));

        Assert.Equal([9.0], information(1, "AdditionalInformation", "theInformation"));
        Assert.Equal([7.0], information(1, "ServiceContact", "theContactDetails"));
        Assert.Empty(information(1, "AdditionalInformation", "theContactDetails"));
    }

    [Fact]
    public void InformationAssociations_InheritedThroughSupervisedArea_AreAnswered()
    {
        // PilotService → ReportableServiceArea → SupervisedArea, which binds
        // controlAuthority → ServiceControl; PilotService binds
        // theServiceHours → LocationHours itself.
        var information = InformationIds(Host("marine_relationships.gml"));

        Assert.Equal([6.0], information(5, "ServiceControl", "controlAuthority"));
        Assert.Equal([6.0], information(5, "ServiceControl", null));
        Assert.Equal([8.0], information(5, "LocationHours", "theServiceHours"));
        Assert.Equal([6.0], information(2, "ServiceControl", "controlAuthority"));

        // ra1 names a missing authority: nothing to return.
        Assert.Empty(information(3, "ServiceControl", "controlAuthority"));
    }

    [Fact]
    public void FeatureAssociations_AreAnswered_AndUnknownAssociationsAreEmpty()
    {
        // PortrayalModel.lua asks every named feature for TextAssociation and
        // StructureEquipment (an S-101 association S-127 doesn't define);
        // both must answer an empty list rather than fail.
        var features = FeatureIds(Host("marine_relationships.gml"));

        Assert.Equal([1.0], features(5, "ServiceProvisionArea", "serviceArea"));
        Assert.Empty(features(5, "TextAssociation", null));
        Assert.Empty(features(2, "StructureEquipment", "theEquipment"));
        Assert.Empty(features(5, "ServiceControl", "controlAuthority"));
    }

    [Fact]
    public void InformationTypeAttributes_AreReadable()
    {
        var host = Host("marine_relationships.gml");
        var simple = (Func<double, string, string, List<object>>)host["HostInformationTypeGetSimpleAttribute"]!;
        var count = (Func<double, string, string, double>)host["HostInformationTypeGetComplexAttributeCount"]!;

        Assert.Equal(["4"], simple(6, "", "categoryOfAuthority"));
        Assert.Equal(1, count(8, "", "information"));
        Assert.Equal(["Pilots available 0600-2200 local time."], simple(8, "information:1", "text"));
    }

    private sealed class Capture : ILuaContext
    {
        public Dictionary<string, object?> Globals { get; } = new(StringComparer.Ordinal);

        public void Execute(string source)
        {
        }

        public void SetModuleLoader(Func<string, string?> loader)
        {
        }

        public void SetGlobal(string name, object? value) => Globals[name] = value;

        public object? GetGlobal(string name) => Globals.GetValueOrDefault(name);

        public object? Call(string functionName, params object?[] args) => null;

        public object?[] CallMultiReturn(string functionName, params object?[] args) => [];

        public string DescribeError(Exception exception) => exception.Message;

        public void Dispose()
        {
        }
    }
}
