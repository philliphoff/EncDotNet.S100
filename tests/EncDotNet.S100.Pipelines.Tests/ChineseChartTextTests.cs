using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;
using EncDotNet.S57;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Follows Chinese names from a cell's bytes to its drawing instructions
/// (issue #2283), for S-101 and for S-57, which is translated to S-101.
/// </summary>
public sealed class ChineseChartTextTests
{
    private static readonly SpecVersion Edition20 = new(2, 0, 0);
    private static readonly SpecVersion Edition21 = new(2, 1, 0);

    public static TheoryData<string> Editions => ["2.0.0", "2.1.0"];

    [Fact]
    public void Committed_cells_are_what_the_fixture_builds()
    {
        AssertCommitted(ChineseChartTextFixture.S57RelativePath, ChineseChartTextFixture.EncodeS57());
        AssertCommitted(ChineseChartTextFixture.S57GbkRelativePath, ChineseChartTextFixture.EncodeS57(gbkInObjnam: true));
        AssertCommitted(ChineseChartTextFixture.S101RelativePath, ChineseChartTextFixture.EncodeS101());
    }

    [Fact]
    public void S57_level_2_national_text_is_read()
    {
        var document = S57DocumentReader.Read(new MemoryStream(ChineseChartTextFixture.EncodeS57()));

        Assert.Equal(2, document.DataSetIdentification!.NatfLexicalLevel);
        Assert.Equal(
            ChineseChartTextFixture.Names.Select(n => n.Chinese),
            document.FeatureRecords.SelectMany(f => f.NationalAttributes).Where(a => a.AttributeCode == 301).Select(a => a.Value));
    }

    [Fact]
    public void S101_UTF_8_text_is_read()
    {
        var names = Values(S101Dataset.Open(new MemoryStream(ChineseChartTextFixture.EncodeS101())).Document, "name");

        Assert.Equal(ChineseChartTextFixture.Names.SelectMany(n => new[] { n.English, n.Chinese }), names);
    }

    /// <summary>S-100 Part 10a character data is UTF-8, so writing a cell must keep it.</summary>
    [Fact]
    public void S101_writer_keeps_Chinese_text()
    {
        var written = S101DocumentWriter.Write(ChineseChartTextFixture.BuildS101());

        var names = Values(S101Dataset.Open(new MemoryStream(written)).Document, "name");
        Assert.Equal(ChineseChartTextFixture.Names.SelectMany(n => new[] { n.English, n.Chinese }), names);
    }

    /// <summary>
    /// The second instance of a complex attribute has <c>ATIX</c> 2: the
    /// position "in the sequence of attributes with the same code and the same
    /// parent (starting with 1)" (S-101 Ed 2.0.0 Annex B, <c>ATTR</c> field).
    /// </summary>
    [Fact]
    public void S101_portrayal_view_counts_every_instance_of_a_repeated_complex_attribute()
    {
        using var fcStream = Specification.TryOpenFeatureCatalogue("S-101")!;
        var view = new S101PortrayalDataView(S101Dataset.FromDocument(ChineseChartTextFixture.BuildS101()), FeatureCatalogueReader.Read(fcStream));

        Assert.True(view.TryGetFeatureHandle(10, out var harbour));
        Assert.Equal(2, view.GetComplexAttributeCount(harbour, null, "featureName"));
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public async Task S101_names_labelled_zho_are_drawn_when_Chinese_is_preferred(string edition)
    {
        var text = await TextInstructionsAsync(S101Dataset.Open(new MemoryStream(ChineseChartTextFixture.EncodeS101())), edition, "zho");

        AssertDrawn(text, n => n.Chinese);
    }

    /// <summary>Real cells label national names <c>und</c> too, e.g. the French trial S-101 cells.</summary>
    [Theory]
    [MemberData(nameof(Editions))]
    public async Task S101_names_labelled_und_are_drawn_when_Chinese_is_preferred(string edition)
    {
        var text = await TextInstructionsAsync(S101Dataset.FromDocument(ChineseChartTextFixture.BuildS101("und")), edition, "zho");

        AssertDrawn(text, n => n.Chinese);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public async Task S57_national_names_are_drawn_when_Chinese_is_preferred(string edition)
    {
        var text = await TextInstructionsAsync(TranslatedS57(), edition, "zho");

        AssertDrawn(text, n => n.Chinese);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public async Task S57_English_names_are_drawn_when_English_or_nothing_is_preferred(string edition)
    {
        AssertDrawn(await TextInstructionsAsync(TranslatedS57(), edition, "eng"), n => n.English);
        AssertDrawn(await TextInstructionsAsync(TranslatedS57(), edition, ""), n => n.English);
    }

    private static List<string> Values(S101Document document, string code) =>
        [.. document.Features.SelectMany(f => f.Attributes)
            .Where(a => document.AttributeTypeCatalogue[a.NumericCode] == code)
            .Select(a => a.Value)];

    private static S101Dataset TranslatedS57() => S101Dataset.FromDocument(
        new S57ToS101Translator().Translate(S57DocumentReader.Read(new MemoryStream(ChineseChartTextFixture.EncodeS57()))));

    private static void AssertDrawn(string text, Func<(string English, string Chinese), string> name)
        => Assert.All(ChineseChartTextFixture.Names, n => Assert.True(text.Contains(name(n), StringComparison.Ordinal), $"{name(n)} not in:\n{text}"));

    private static async Task<string> TextInstructionsAsync(S101Dataset dataset, string edition, string languages)
    {
        var version = edition == "2.0.0" ? Edition20 : Edition21;
        var ct = TestContext.Current.CancellationToken;
        await using var fcStream = Specification.TryOpenFeatureCatalogue("S-101", version)
            ?? throw new InvalidOperationException($"S-101 {version} feature catalogue not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);
        using var pcSource = Specification.CreatePortrayalCatalogueSource("S-101", version);
        var catalogue = new VectorPortrayalCatalogue(await PortrayalCatalogueProvider.OpenAsync(pcSource, cancellationToken: ct), "S-101");
        await catalogue.SwitchPaletteAsync(PaletteType.Day, ct);

        Assert.True(PreferredLanguages.TryParse(languages, out var preferred));
        var emitted = await S101LuaPortrayal.CreateRuleExecutor(TestLuaEngine.Create(), dataset, catalogue, fc)
            .ExecuteRawAsync(MarinerSettings.Default with { PreferredLanguages = preferred });
        return string.Join("\n", emitted.Select(e => e.InstructionString).Where(s => s.Contains("TextInstruction:", StringComparison.Ordinal)));
    }

    // Set S100_WRITE_FIXTURES=1 to rewrite the committed cells.
    private static void AssertCommitted(string relativePath, byte[] expected, [CallerFilePath] string caller = "")
    {
        var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(caller) ?? ".", "..", "datasets", relativePath));
        if (Environment.GetEnvironmentVariable("S100_WRITE_FIXTURES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, expected);
        }

        Assert.Equal(expected, File.ReadAllBytes(path));
    }
}
