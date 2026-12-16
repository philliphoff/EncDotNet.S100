using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Spec;
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Mcp.Tools.Tests;

public class FeatureNamesTests
{
    private static S122Feature Feature(
        IDictionary<string, string>? attributes = null,
        IEnumerable<S100Attribute>? complex = null)
        => new()
        {
            Id = "f1",
            FeatureType = "MarineProtectedArea",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues((attributes ?? new Dictionary<string, string>()).ToDictionary()).Concat((complex ?? []).ToArray())),
        };

    [Fact]
    public void Surfaces_simple_name_attributes()
    {
        var feature = Feature(new Dictionary<string, string>
        {
            ["OBJNAM"] = "North Light",
            ["categoryOfLight"] = "8",
        });

        var names = FeatureNames.Enumerate(feature).ToList();

        var match = Assert.Single(names);
        Assert.Equal("OBJNAM", match.Source);
        Assert.Equal("North Light", match.Value);
    }

    [Fact]
    public void Surfaces_complex_featureName_sub_attributes()
    {
        var feature = Feature(complex: new[]
        {
            S100Attribute.CreateComplex("featureName", S100AttributeSet.FromValues(new Dictionary<string, string> { ["name"] = "Harbour Entrance", ["displayName"] = "true" })),
        });

        var names = FeatureNames.Enumerate(feature).ToList();

        Assert.Contains(names, n => n.Source == "featureName.name" && n.Value == "Harbour Entrance");
        // displayName is a recognised name sub-key; "true" is non-empty so it is surfaced too.
        Assert.Contains(names, n => n.Source == "featureName.displayName");
    }

    [Fact]
    public void Ignores_non_name_attributes_and_empty_values()
    {
        var feature = Feature(
            new Dictionary<string, string>
            {
                ["objectName"] = "  ",
                ["scaleMinimum"] = "12000",
            },
            new[]
            {
                S100Attribute.CreateComplex("fixedDateRange", S100AttributeSet.FromValues(new Dictionary<string, string> { ["name"] = "ignored" })),
            });

        Assert.Empty(FeatureNames.Enumerate(feature));
    }
}
