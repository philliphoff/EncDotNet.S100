using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Validates that <see cref="FeatureInfoBuilder"/> produces the
/// FC-decorated <see cref="PickAttribute"/> tree shape expected by the
/// pick / object-info side panel. Uses the bundled S-101 feature
/// catalogue from <see cref="EncDotNet.S100.Specifications"/> as a
/// realistic decoder.
/// </summary>
public class FeatureInfoBuilderTests
{
    private static FeatureCatalogueDecoder LoadDecoder()
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-101");
        Assert.NotNull(stream);
        var fc = FeatureCatalogueReader.Read(stream!);
        return new FeatureCatalogueDecoder(fc);
    }

    private static string FirstSimpleAttributeCode(FeatureCatalogueDecoder d)
        => d.Catalogue.SimpleAttributes[0].Code;

    private static EncDotNet.S100.Features.ComplexAttribute FirstComplex(
        FeatureCatalogueDecoder d)
        => System.Linq.Enumerable.First(
            d.Catalogue.ComplexAttributes, c => c.SubAttributeBindings.Count > 0);

    private static S100Attribute Row(string code, IEnumerable<KeyValuePair<string, string>> subAttributes)
        => S100Attribute.CreateComplex(code, S100AttributeSet.FromValues(subAttributes));

    private static S100AttributeSet Set(
        IEnumerable<KeyValuePair<string, string>> simple,
        IEnumerable<S100Attribute>? complex = null)
        => new(S100AttributeSet.FromValues(simple).Concat(complex ?? []));

    [Fact]
    public void Build_FlatAttributes_ProducesLeavesWithDecodedNames()
    {
        var decoder = LoadDecoder();
        var code = FirstSimpleAttributeCode(decoder);
        var simple = new Dictionary<string, string>
        {
            [code] = "Test value",
        };

        var result = FeatureInfoBuilder.Build(Set(simple), decoder);

        Assert.Single(result);
        Assert.Equal(code, result[0].Code);
        Assert.False(string.IsNullOrWhiteSpace(result[0].Name));
        Assert.Equal("Test value", result[0].RawValue);
        Assert.Empty(result[0].Children);
    }

    [Fact]
    public void Build_NestsComplexAttributesAndKeepsRepeats()
    {
        // S-124 Edition 2.0.0 nests warningInformation/information/text (#921)
        // and repeats information per language (#932).
        using var stream = Specification.TryOpenFeatureCatalogue("S-124");
        Assert.NotNull(stream);
        var decoder = new FeatureCatalogueDecoder(FeatureCatalogueReader.Read(stream!));
        S100Attribute Information(string text, string language) => S100Attribute.CreateComplex(
            "information",
            new S100AttributeSet([S100Attribute.CreateSimple("text", text), S100Attribute.CreateSimple("language", language)]));
        var attributes = new S100AttributeSet(
        [
            S100Attribute.CreateComplex("warningInformation", new S100AttributeSet(
            [
                Information("SECURITE", "eng"),
                Information("SECURITE", "fra"),
                S100Attribute.CreateSimple("navwarnTypeDetails", "21", label: "Cable Operations"),
            ])),
        ]);

        var result = FeatureInfoBuilder.Build(attributes, decoder);

        var children = Assert.Single(result).Children;
        Assert.Equal(["information", "information", "navwarnTypeDetails"], children.Select(c => c.Code));
        Assert.Equal("Information", children[0].Name);
        Assert.Equal(["Text", "Language"], children[0].Children.Select(c => c.Name));
        Assert.Equal("fra", children[1].Children[1].RawValue);
        Assert.Equal("Navwarn Type Details", children[2].Name);
        Assert.Equal("21", children[2].RawValue);
        Assert.False(string.IsNullOrWhiteSpace(children[2].DisplayValue));
    }

    [Fact]
    public void Build_ShowsTheDatasetLabelWhenTheCatalogueDoesNotDecodeTheCode()
    {
        // S-100 Part 10b §10b-8.2.4: code and label of a listed value.
        var attributes = new S100AttributeSet([S100Attribute.CreateSimple("someEnumeration", "3", label: "storm force")]);

        var leaf = Assert.Single(FeatureInfoBuilder.Build(attributes, decoder: null));

        Assert.Equal("3", leaf.RawValue);
        Assert.Equal("storm force", leaf.DisplayValue);
    }

    [Fact]
    public void Build_FiltersWhitespaceAndEmptyValues()
    {
        var decoder = LoadDecoder();
        var code = FirstSimpleAttributeCode(decoder);
        var simple = new Dictionary<string, string>
        {
            [code] = "kept",
            ["__empty__"] = "",
            ["__ws__"] = "   ",
        };

        var result = FeatureInfoBuilder.Build(Set(simple), decoder);

        Assert.Single(result);
        Assert.Equal(code, result[0].Code);
    }

    [Fact]
    public void Build_ComplexAttribute_ProducesParentWithChildren()
    {
        var decoder = LoadDecoder();
        var ca = FirstComplex(decoder);
        var subCodes = System.Linq.Enumerable.ToList(
            System.Linq.Enumerable.Select(ca.SubAttributeBindings, b => b.AttributeRef));
        var simple = System.Array.Empty<KeyValuePair<string, string>>();
        var subDict = new Dictionary<string, string>();
        for (int i = 0; i < subCodes.Count; i++)
        {
            subDict[subCodes[i]] = $"v{i}";
        }
        var complex = new[]
        {
            Row(ca.Code, subDict),
        };

        var result = FeatureInfoBuilder.Build(Set(simple, complex), decoder);

        Assert.Single(result);
        var parent = result[0];
        Assert.Equal(ca.Code, parent.Code);
        Assert.Equal(string.Empty, parent.RawValue);
        Assert.Equal(subCodes.Count, parent.Children.Count);
    }

    [Fact]
    public void Build_ComplexWithAllEmptyChildren_IsSkipped()
    {
        var decoder = LoadDecoder();
        var ca = FirstComplex(decoder);
        var simple = System.Array.Empty<KeyValuePair<string, string>>();
        var subDict = new Dictionary<string, string>();
        foreach (var b in ca.SubAttributeBindings)
        {
            subDict[b.AttributeRef] = "   ";
        }
        var complex = new[]
        {
            Row(ca.Code, subDict),
        };

        var result = FeatureInfoBuilder.Build(Set(simple, complex), decoder);

        Assert.Empty(result);
    }

    [Fact]
    public void Build_NullDecoder_ProducesRawCodesWithoutNames()
    {
        var simple = new Dictionary<string, string>
        {
            ["anything"] = "X",
        };

        var result = FeatureInfoBuilder.Build(Set(simple), decoder: null);

        Assert.Single(result);
        Assert.Equal("anything", result[0].Code);
        Assert.Null(result[0].Name);
        Assert.Null(result[0].DisplayValue);
    }

    [Fact]
    public void BuildFlat_DecodesEnumeratedListedValueWhenAvailable()
    {
        var decoder = LoadDecoder();
        var fc = decoder.Catalogue;

        // Pick any enumerated attribute from the bundled FC and decode its
        // first listed value through BuildFlat.
        var enumerated = System.Linq.Enumerable.FirstOrDefault(
            fc.SimpleAttributes, sa => sa.ListedValues.Count > 0);
        Assert.NotNull(enumerated);
        var lv = enumerated!.ListedValues[0];

        var attrs = new[]
        {
            new KeyValuePair<string, string?>(enumerated.Code, lv.Code),
        };

        var result = FeatureInfoBuilder.BuildFlat(attrs, decoder);

        Assert.Single(result);
        Assert.Equal(enumerated.Code, result[0].Code);
        Assert.Equal(lv.Code, result[0].RawValue);
        Assert.Equal(lv.Label, result[0].DisplayValue);
    }

    [Fact]
    public void ResolveFileReferences_PopulatesExternalTextForFileReferenceLeaf()
    {
        var attrs = FeatureInfoBuilder.BuildFlat(
            new[] { new KeyValuePair<string, string?>("fileReference", "CAUTION.TXT") },
            decoder: null);

        var resolved = FeatureInfoBuilder.ResolveFileReferences(
            attrs, name => name == "CAUTION.TXT" ? "Beware of strong currents." : null);

        Assert.Single(resolved);
        Assert.Equal("fileReference", resolved[0].Code);
        Assert.Equal("CAUTION.TXT", resolved[0].RawValue);
        Assert.True(resolved[0].HasExternalText);
        Assert.Equal("Beware of strong currents.", resolved[0].ExternalText);
    }

    [Theory]
    [InlineData("TXTDSC")]
    [InlineData("NTXTDS")]
    [InlineData("filereference")]
    public void ResolveFileReferences_MatchesAliasesCaseInsensitively(string code)
    {
        var attrs = FeatureInfoBuilder.BuildFlat(
            new[] { new KeyValuePair<string, string?>(code, "DOC.TXT") },
            decoder: null);

        var resolved = FeatureInfoBuilder.ResolveFileReferences(attrs, _ => "content");

        Assert.Equal("content", resolved[0].ExternalText);
    }

    [Fact]
    public void ResolveFileReferences_LeavesUnresolvedFileNull()
    {
        var attrs = FeatureInfoBuilder.BuildFlat(
            new[] { new KeyValuePair<string, string?>("fileReference", "MISSING.TXT") },
            decoder: null);

        var resolved = FeatureInfoBuilder.ResolveFileReferences(attrs, _ => null);

        Assert.False(resolved[0].HasExternalText);
        Assert.Null(resolved[0].ExternalText);
    }

    [Fact]
    public void ResolveFileReferences_DoesNotTouchNonFileReferenceAttributes()
    {
        var attrs = FeatureInfoBuilder.BuildFlat(
            new[] { new KeyValuePair<string, string?>("objectName", "Buoy 12") },
            decoder: null);

        var resolved = FeatureInfoBuilder.ResolveFileReferences(attrs, _ => "should-not-apply");

        Assert.Same(attrs, resolved);
        Assert.False(resolved[0].HasExternalText);
    }

    [Fact]
    public void ResolveFileReferences_ResolvesNestedComplexAttributeChild()
    {
        // `fileReference` is bound as a sub-attribute of the S-101
        // `information` / `textContent` complex attributes, so the resolver
        // must walk children.
        var complex = new[]
        {
            Row(
                "information",
                new[]
                {
                    new KeyValuePair<string, string>("headline", "Caution"),
                    new KeyValuePair<string, string>("fileReference", "PANEL.TXT"),
                }),
        };

        var attrs = FeatureInfoBuilder.Build(Set([], complex), decoder: null);

        var resolved = FeatureInfoBuilder.ResolveFileReferences(
            attrs, name => name == "PANEL.TXT" ? "Tidal stream data." : null);

        var parent = Assert.Single(resolved);
        var child = System.Linq.Enumerable.Single(
            parent.Children, c => c.Code == "fileReference");
        Assert.Equal("Tidal stream data.", child.ExternalText);
    }

    [Fact]
    public void CollectResolvedFileReferences_ReturnsOnlyResolvedFileRefs()
    {
        var attrs = FeatureInfoBuilder.ResolveFileReferences(
            FeatureInfoBuilder.BuildFlat(
                new[]
                {
                    new KeyValuePair<string, string?>("objectName", "Caution Area"),
                    new KeyValuePair<string, string?>("fileReference", "A.TXT"),
                    new KeyValuePair<string, string?>("TXTDSC", "B.TXT"),
                },
                decoder: null),
            name => name == "A.TXT" ? "Alpha." : name == "B.TXT" ? "Bravo." : null);

        var refs = FeatureInfoBuilder.CollectResolvedFileReferences(attrs);

        Assert.Equal(2, refs.Count);
        Assert.Equal("A.TXT", refs[0].RawValue);
        Assert.Equal("Alpha.", refs[0].ExternalText);
        Assert.Equal("B.TXT", refs[1].RawValue);
    }

    [Fact]
    public void WithoutResolvedFileReferences_RemovesResolvedFileRefLeaves()
    {
        var attrs = FeatureInfoBuilder.ResolveFileReferences(
            FeatureInfoBuilder.BuildFlat(
                new[]
                {
                    new KeyValuePair<string, string?>("objectName", "Caution Area"),
                    new KeyValuePair<string, string?>("fileReference", "A.TXT"),
                },
                decoder: null),
            _ => "Alpha.");

        var pruned = FeatureInfoBuilder.WithoutResolvedFileReferences(attrs);

        var row = Assert.Single(pruned);
        Assert.Equal("objectName", row.Code);
    }

    [Fact]
    public void WithoutResolvedFileReferences_KeepsUnresolvedFileRef()
    {
        var attrs = FeatureInfoBuilder.BuildFlat(
            new[] { new KeyValuePair<string, string?>("fileReference", "MISSING.TXT") },
            decoder: null);

        var pruned = FeatureInfoBuilder.WithoutResolvedFileReferences(attrs);

        Assert.Same(attrs, pruned);
        Assert.Equal("fileReference", Assert.Single(pruned).Code);
    }

    [Fact]
    public void WithoutResolvedFileReferences_DropsComplexParentLeftEmpty()
    {
        var complex = new[]
        {
            Row(
                "information",
                new[] { new KeyValuePair<string, string>("fileReference", "PANEL.TXT") }),
        };

        var attrs = FeatureInfoBuilder.ResolveFileReferences(
            FeatureInfoBuilder.Build(Set([], complex), decoder: null),
            _ => "Tidal stream data.");

        var pruned = FeatureInfoBuilder.WithoutResolvedFileReferences(attrs);

        Assert.Empty(pruned);
    }

    [Fact]
    public void WithoutResolvedFileReferences_KeepsComplexParentWithSurvivingChildren()
    {
        var complex = new[]
        {
            Row(
                "information",
                new[]
                {
                    new KeyValuePair<string, string>("headline", "Caution"),
                    new KeyValuePair<string, string>("fileReference", "PANEL.TXT"),
                }),
        };

        var attrs = FeatureInfoBuilder.ResolveFileReferences(
            FeatureInfoBuilder.Build(Set([], complex), decoder: null),
            _ => "Tidal stream data.");

        var pruned = FeatureInfoBuilder.WithoutResolvedFileReferences(attrs);

        var parent = Assert.Single(pruned);
        var child = Assert.Single(parent.Children);
        Assert.Equal("headline", child.Code);
    }

    // ── BuildTree: ISO 8211 attribute rows (ATTR with PAIX, #1156) ──

    [Fact]
    public void BuildTree_KeepsEveryValueOfARepeatedAttribute()
    {
        // A yellow-and-black buoy with a black topmark: the topmark's colour
        // is its own row under the topmark, not an overwrite.
        var rows = new FeatureInfoBuilder.AttributeRow[]
        {
            new("colour", "6", 0),
            new("colour", "2", 0),
            new("topmark", "", 0),
            new("colour", "2", 3),
            new("topmarkDaymarkShape", "13", 3),
        };

        var result = FeatureInfoBuilder.BuildTree(rows, LoadDecoder());

        Assert.Equal(["colour", "colour", "topmark"], result.Select(r => r.Code));
        Assert.Equal(["Yellow", "Black"], result.Take(2).Select(r => r.DisplayValue));
        var topmark = result[2];
        Assert.Equal("Topmark", topmark.Name);
        Assert.Equal(["colour", "topmarkDaymarkShape"], topmark.Children.Select(c => c.Code));
        Assert.Equal("Black", topmark.Children[0].DisplayValue);
    }

    [Fact]
    public void BuildTree_NestsComplexAttributesToAnyDepth()
    {
        var rows = new FeatureInfoBuilder.AttributeRow[]
        {
            new("tidalStreamPanelValues", "", 0),
            new("tidalStreamValue", "", 1),
            new("speedMaximum", "1.5", 2),
            new("tidalStreamValue", "", 1),
            new("speedMaximum", "2.5", 4),
        };

        var result = FeatureInfoBuilder.BuildTree(rows, decoder: null);

        var panel = Assert.Single(result);
        Assert.Equal(2, panel.Children.Count);
        Assert.All(panel.Children, hour => Assert.Equal("speedMaximum", Assert.Single(hour.Children).Code));
        Assert.Equal(["1.5", "2.5"], panel.Children.Select(h => h.Children[0].RawValue));
    }

    [Fact]
    public void BuildTree_DropsEmptyValuesAndEmptyComplexAttributes()
    {
        var rows = new FeatureInfoBuilder.AttributeRow[]
        {
            new("featureName", "", 0),
            new("name", " ", 1),
            new("scaleMinimum", "", 0),
            new("height", "12", 0),
        };

        var result = FeatureInfoBuilder.BuildTree(rows, decoder: null);

        Assert.Equal("height", Assert.Single(result).Code);
    }

    [Fact]
    public void BuildTree_TreatsAForwardOrMissingParentAsTopLevel()
    {
        var rows = new FeatureInfoBuilder.AttributeRow[]
        {
            new("height", "12", 2),
            new("elevation", "5", 9),
            new("heightLengthUnits", "1", 3),
        };

        var result = FeatureInfoBuilder.BuildTree(rows, decoder: null);

        Assert.Equal(["height", "elevation", "heightLengthUnits"], result.Select(r => r.Code));
    }
}
