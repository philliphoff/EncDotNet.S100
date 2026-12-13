using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S57.Validation;

namespace EncDotNet.S100.Datasets.S57.Tests;

// S-58 check 2000 on the reverse translation: values S-58 disallows are
// dropped unless an S-65 Annex C clause says to keep them, and the kept ones
// are recorded as expected check 2000 findings.
public partial class S101ToS57TranslatorTests
{
    private const int AttlStatus = 149;

    private static S101Document RailwayWithStatus(string status)
    {
        var b = new DocumentBuilder();
        b.Point(1, 0, 0);
        b.Point(2, 0, 100);
        b.Feature("Railway", (120, b.Curve(7, 1, 2)), [R("status", status)]);
        return b.Build();
    }

    [Fact]
    public void Check2000_AnnexCSanctionedValue_IsKeptAndExpected()
    {
        // §6.14: Railway status 13 isn't allowed on RAILWY (S-58 check 2000),
        // and Annex C tells producers to ignore the error.
        var diagnostics = new S101ToS57TranslationDiagnostics();
        var result = new S101ToS57Translator().Translate(RailwayWithStatus("13"), diagnostics);

        var railway = Single(result);
        Assert.Equal("13", Value(railway, AttlStatus));
        Assert.Empty(diagnostics.Check2000Dropped);
        Assert.Equal(1, diagnostics.ExpectedS58Findings.Count);

        var report = S58Rules.For(diagnostics.ExpectedS58Findings).Run(result);
        var finding = Assert.Single(report.Findings, f => f.RuleId == "S58-2000");
        Assert.Equal("S-65 Annex C §6.14", finding.ExpectedBy);
        Assert.Equal(0, report.Counts.Error);
    }

    [Fact]
    public void Check2000_AllowedValue_IsKeptWithNoExpectedFinding()
    {
        var diagnostics = new S101ToS57TranslationDiagnostics();
        var result = new S101ToS57Translator().Translate(RailwayWithStatus("1"), diagnostics);

        Assert.Equal("1", Value(Single(result), AttlStatus));
        Assert.Equal(0, diagnostics.ExpectedS58Findings.Count);
        Assert.DoesNotContain(S58Rules.Validate(result).Findings, f => f.RuleId == "S58-2000");
    }

    [Fact]
    public void Check2000_UnsanctionedValue_IsDropped()
    {
        // A Helipad's status 7 isn't allowed on the S-57 class it becomes, and
        // its Annex C clause doesn't tell producers to keep it.
        var diagnostics = new S101ToS57TranslationDiagnostics();
        var result = new S101ToS57Translator().Translate(PointFeature("Helipad", R("status", "7")), diagnostics);

        Assert.All(result.FeatureRecords, f => Assert.NotEqual("7", Value(f, AttlStatus)));
        Assert.NotEmpty(diagnostics.Check2000Dropped);
        Assert.All(diagnostics.Check2000Dropped, d => Assert.Equal(("STATUS", "7"), (d.Key.Attribute, d.Key.Value)));
        Assert.DoesNotContain(S58Rules.Validate(result).Findings, f => f.RuleId == "S58-2000");
    }
}
