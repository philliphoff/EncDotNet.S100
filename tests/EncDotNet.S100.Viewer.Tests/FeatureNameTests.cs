using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

public class FeatureNameTests
{
    private static PickAttribute Leaf(string code, string value, string? name = null) =>
        new() { Code = code, Name = name, RawValue = value, DisplayValue = null, Children = [] };

    [Fact]
    public void Derive_SimpleName_ReturnsValue()
    {
        var name = FeatureName.Derive([Leaf("name", "Number 10")], PreferredLanguages.Empty);
        Assert.Equal("Number 10", name);
    }

    [Fact]
    public void Derive_ComplexFeatureName_ReadsChildName()
    {
        var complex = new PickAttribute
        {
            Code = "featureName",
            Name = "Feature Name",
            RawValue = "",
            DisplayValue = null,
            Children = [Leaf("name", "Number 10"), Leaf("language", "eng")],
        };

        Assert.Equal("Number 10", FeatureName.Derive([complex], PreferredLanguages.Empty));
    }

    [Fact]
    public void Derive_PrefersFeatureNameOverSimpleName()
    {
        var attrs = new[]
        {
            Leaf("name", "Fallback"),
            new PickAttribute
            {
                Code = "featureName",
                RawValue = "",
                Children = [Leaf("name", "Preferred")],
            },
        };

        Assert.Equal("Preferred", FeatureName.Derive(attrs, PreferredLanguages.Empty));
    }

    [Fact]
    public void Derive_NoNameAttribute_ReturnsNull()
    {
        Assert.Null(FeatureName.Derive([Leaf("DRVAL1", "10.0")], PreferredLanguages.Empty));
    }

    [Fact]
    public void Derive_EmptyOrNull_ReturnsNull()
    {
        Assert.Null(FeatureName.Derive([], PreferredLanguages.Empty));
        Assert.Null(FeatureName.Derive(null, PreferredLanguages.Empty));
    }

    [Fact]
    public void Derive_BlankValue_IsIgnored()
    {
        Assert.Null(FeatureName.Derive([Leaf("name", "   ")], PreferredLanguages.Empty));
    }

    private static PickAttribute Named(string name, string language, string usage) => new()
    {
        Code = "featureName",
        RawValue = "",
        Children = [Leaf("name", name), Leaf("language", language), Leaf("nameUsage", usage)],
    };

    [Theory]
    [InlineData("", "North Bay")]
    [InlineData("eng", "North Bay")]
    [InlineData("zho", "北湾")]
    [InlineData("fra", "North Bay")]
    public void Derive_FollowsThePreferredLanguage(string preferred, string expected)
    {
        Assert.True(PreferredLanguages.TryParse(preferred, out var languages));

        Assert.Equal(expected, FeatureName.Derive([Named("North Bay", "eng", "1"), Named("北湾", "zho", "2")], languages));
        // The default name leads whichever comes first in the record.
        Assert.Equal(expected, FeatureName.Derive([Named("北湾", "zho", "2"), Named("North Bay", "eng", "1")], languages));
    }

    [Fact]
    public void Derive_ReadsAnUndeterminedNameAsNational()
        => Assert.Equal("北湾", FeatureName.Derive([Named("North Bay", "eng", "1"), Named("北湾", "und", "2")], PreferredLanguages.Of("zho")));

    [Fact]
    public void Derive_NeverShowsANameThatIsntForDisplay()
        => Assert.Equal("North Bay", FeatureName.Derive([Named("北湾", "zho", "3"), Named("North Bay", "eng", "1")], PreferredLanguages.Of("zho")));
}
