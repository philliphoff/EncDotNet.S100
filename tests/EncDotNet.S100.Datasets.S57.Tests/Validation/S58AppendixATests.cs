using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Tests for the S-57 Appendix A table (<c>S57AppendixA</c>) and the checks
/// that read it: 547 (attribute sets) and 26b (attribute value limits).
/// </summary>
public class S58AppendixATests
{
    [Fact]
    public void Every_iho_object_class_has_an_attribute_set()
    {
        var missing = S57ObjectCatalogue.Iho.ObjectClasses
            .Where(c => c.Category != S57ObjectClassCategory.Unknown && !S57AppendixA.AttributeSets.ContainsKey(c.Acronym))
            .Select(c => c.Acronym);

        Assert.Empty(missing);
    }

    [Fact]
    public void Every_attribute_in_a_set_has_a_type()
        => Assert.DoesNotContain(S57AppendixA.AttributeSets.Values.SelectMany(s => s), a => !S57AppendixA.AttributeTypes.ContainsKey(a));

    [Fact]
    public void Supplement_3_sets_replace_chapter_1()
    {
        // Supplement No. 3 §2.1 adds PEREND and PERSTA to FOGSIG.
        Assert.Contains("PERSTA", (IReadOnlySet<string>)S57AppendixA.AttributeSets["FOGSIG"]);
        Assert.Contains("CLSNAM", (IReadOnlySet<string>)S57AppendixA.AttributeSets["NEWOBJ"]);
        Assert.DoesNotContain("DATSTA", (IReadOnlySet<string>)S57AppendixA.AttributeSets["HRBARE"]);
    }

    [Fact]
    public void Check_547_allows_national_attributes_in_the_set()
    {
        var cell = Conformant();
        var landmark = cell.Of(S57ObjectCode.LNDMRK);
        cell.Features[cell.Features.IndexOf(landmark)] = landmark with { NationalAttributes = [new S57AttributeValue { AttributeCode = 301, Value = "Tour" }] };

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-547");
    }

    [Fact]
    public void Checks_547_and_26b_skip_an_inland_cell()
    {
        var cell = Conformant();
        var landmark = cell.Of(S57ObjectCode.LNDMRK);
        cell.Features[cell.Features.IndexOf(landmark)] = landmark with { Attributes = [.. landmark.Attributes, Value("DRVAL1", "5"), Value("HEIGHT", "-3")] };
        var doc = cell.Build();
        var inland = doc with { DataSetIdentification = doc.DataSetIdentification! with { ProductSpecification = 10 } };

        Assert.Contains(S58Rules.Default.Run(doc).Findings, f => f.RuleId == "S58-547");
        Assert.DoesNotContain(S58Rules.Default.Run(inland).Findings, f => f.RuleId is "S58-547" or "S58-26b");
    }

    [Theory]
    [InlineData("ORIENT", "360", false)]
    [InlineData("ORIENT", "360.5", true)]
    [InlineData("SCAMIN", "0", true)]
    [InlineData("SCAMIN", "4000,5000", true)]
    [InlineData("SCAMIN", "12.5", true)]
    [InlineData("HEIGHT", "30,10", true)]
    [InlineData("HEIGHT", "12.3", false)]
    [InlineData("HEIGHT", "", false)]
    public void Check_26b_tests_type_and_limits(string acronym, string value, bool fires)
    {
        var cell = Conformant();
        var landmark = cell.Of(S57ObjectCode.LNDMRK);
        cell.Features[cell.Features.IndexOf(landmark)] = landmark with { Attributes = [.. landmark.Attributes, Value(acronym, value)] };

        Assert.Equal(fires, S58Rules.Default.Run(cell.Build()).Findings.Any(f => f.RuleId == "S58-26b"));
    }

    private static S57AttributeValue Value(string acronym, string value)
        => new() { AttributeCode = Attr(acronym, value).Attl, Value = value };
}
