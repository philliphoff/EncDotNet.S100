using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Features.Tests;

/// <summary>
/// Tests for <see cref="FeatureCatalogue"/> as an
/// <see cref="ITypeInformationResolver"/>: the answers to the S-100 Part 13
/// type information functions (§13-8.2.2), including attribute bindings
/// inherited from supertypes (Part 5 §5-4.2.1).
/// </summary>
public sealed class FeatureCatalogueTypeInformationTests
{
    private static AttributeBinding Binding(string code, int lower, int? upper, bool sequential = false) =>
        new() { AttributeRef = code, Multiplicity = new Multiplicity { Lower = lower, Upper = upper }, Sequential = sequential };

    private static FeatureCatalogue Create() => new()
    {
        Name = "Test",
        VersionNumber = "1.0.0",
        VersionDate = "2026-12-16",
        FeatureTypes =
        [
            new FeatureType { Code = "FeatureType", Name = "Feature type", IsAbstract = true, AttributeBindings = [Binding("featureName", 0, null), Binding("status", 0, 1)] },
            new FeatureType { Code = "Berth", Name = "Berth", SuperType = "FeatureType", AttributeBindings = [Binding("status", 1, 3, sequential: true), Binding("depth", 0, 1)] },
            new FeatureType { Code = "Loop", Name = "Loop", SuperType = "Loop", AttributeBindings = [Binding("depth", 0, 1)] },
        ],
        InformationTypes =
        [
            new InformationType { Code = "AbstractInformation", Name = "Abstract", IsAbstract = true, AttributeBindings = [Binding("source", 0, 1)] },
            new InformationType { Code = "Note", Name = "Note", SuperType = "AbstractInformation", AttributeBindings = [Binding("text", 1, 1)] },
        ],
        SimpleAttributes =
        [
            new SimpleAttribute { Code = "status", Name = "Status", ValueType = "enumeration", ListedValues = [new ListedValue { Label = "permanent", Code = "1" }] },
        ],
        ComplexAttributes =
        [
            new ComplexAttribute
            {
                Code = "featureName",
                Name = "Feature name",
                SubAttributeBindings = [new SubAttributeBinding { AttributeRef = "name", Multiplicity = new Multiplicity { Lower = 1, Upper = 1 } }],
            },
        ],
        Roles = [new Role { Code = "theInformation", Name = "The information" }],
    };

    [Fact]
    public void GetCodes_ListsEachKindInCatalogueOrder()
    {
        var catalogue = Create();

        Assert.Equal(["FeatureType", "Berth", "Loop"], catalogue.GetCodes(CatalogueItemKind.FeatureType));
        Assert.Equal(["AbstractInformation", "Note"], catalogue.GetCodes(CatalogueItemKind.InformationType));
        Assert.Equal(["theInformation"], catalogue.GetCodes(CatalogueItemKind.Role));
        Assert.Empty(catalogue.GetCodes(CatalogueItemKind.FeatureAssociation));
    }

    [Fact]
    public void GetFeatureType_IncludesInheritedBindings_NearestFirst()
    {
        var berth = Create().GetFeatureType("berth");

        Assert.NotNull(berth);
        Assert.Equal("Berth", berth.Code);
        Assert.False(berth.IsAbstract);
        Assert.Equal(["status", "depth", "featureName"], berth.AttributeBindings.Select(b => b.AttributeCode));
        // The subtype's own binding of status wins over the supertype's.
        Assert.Equal(new AttributeBindingInformation("status", 1, 3, true), berth.AttributeBindings[0]);
        Assert.Equal(new AttributeBindingInformation("featureName", 0, null, false), berth.AttributeBindings[2]);
    }

    [Fact]
    public void GetFeatureType_StopsAtACyclicSupertypeChain()
    {
        var loop = Create().GetFeatureType("Loop");

        Assert.NotNull(loop);
        Assert.Equal(["depth"], loop.AttributeBindings.Select(b => b.AttributeCode));
    }

    [Fact]
    public void GetInformationType_IncludesInheritedBindings()
    {
        var note = Create().GetInformationType("Note");

        Assert.NotNull(note);
        Assert.Equal(["text", "source"], note.AttributeBindings.Select(b => b.AttributeCode));
    }

    [Fact]
    public void Attributes_ReturnTheirDefinitions()
    {
        var catalogue = Create();

        var status = catalogue.GetSimpleAttribute("status");
        Assert.NotNull(status);
        Assert.Equal("enumeration", status.ValueType);
        Assert.Equal([new ListedValueInformation("permanent", "1")], status.ListedValues);

        var name = catalogue.GetComplexAttribute("featureName");
        Assert.NotNull(name);
        Assert.Equal([new AttributeBindingInformation("name", 1, 1, false)], name.SubAttributeBindings);
    }

    [Fact]
    public void UnknownCodes_ReturnNull()
    {
        var catalogue = Create();

        Assert.Null(catalogue.GetFeatureType("Missing"));
        Assert.Null(catalogue.GetInformationType("Berth"));
        Assert.Null(catalogue.GetSimpleAttribute("missing"));
        Assert.Null(catalogue.GetComplexAttribute("status"));
    }
}
