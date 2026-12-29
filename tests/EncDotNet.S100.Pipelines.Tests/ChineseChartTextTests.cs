using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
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

    /// <summary>
    /// The producing agency settles the language (S-57 has no field for it), so
    /// a mariner who prefers another one isn't shown Chinese.
    /// </summary>
    [Theory]
    [InlineData(null, "zho", "zho")]
    [InlineData(70, "zho", "zho")]
    [InlineData(70, "jpn", "eng")]
    [InlineData(550, "jpn", "zho")] // und: could be Japanese
    public async Task S57_national_names_follow_the_producing_agency(int? agency, string preferred, string drawn)
    {
        var text = await TextInstructionsAsync(TranslatedS57(agency), "2.1.0", preferred);

        AssertDrawn(text, n => drawn == "zho" ? n.Chinese : n.English);
    }

    /// <summary>English ranked below another language doesn't hide the national name; ranked first, it wins.</summary>
    [Theory]
    [InlineData("zho,eng", true)]
    [InlineData("eng,zho", false)]
    public async Task S57_undetermined_names_follow_the_order_of_the_languages(string preferred, bool chinese)
    {
        var text = await TextInstructionsAsync(TranslatedS57(), "2.1.0", preferred);

        AssertDrawn(text, n => chinese ? n.Chinese : n.English);
    }

    /// <summary>Both names, and the national note, reach Object Information.</summary>
    [Fact]
    public void S57_pick_report_lists_both_names_and_the_national_note()
    {
        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        var processor = new S57DatasetProcessor(
            CommittedPath(ChineseChartTextFixture.S57RelativePath),
            catalogues,
            TestLuaEngine.Create(),
            new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue));

        var infos = processor.EnumerateFeatures().Select(f => processor.GetFeatureInfoAt(f.Ordinal)!).ToList();

        var names = infos.SelectMany(i => i.Attributes).Where(a => a.Code == "featureName")
            .Select(a => a.Children.Single(c => c.Code == "name").RawValue);
        Assert.Equal(ChineseChartTextFixture.Names.SelectMany(n => new[] { n.English, n.Chinese }), names);
        Assert.Contains(infos.SelectMany(i => i.Attributes).SelectMany(Descendants), a => a.Code == "text" && a.RawValue == "未经许可禁止系泊");

        static IEnumerable<PickAttribute> Descendants(PickAttribute attribute) =>
            attribute.Children.SelectMany(c => Descendants(c).Prepend(c));
    }

    [Fact]
    public void S57_stated_language_wins_over_the_agency()
    {
        var document = new S57ToS101Translator().Translate(S57Cell(70), diagnostics: null, nationalLanguage: "yue");

        Assert.Equal(["eng", "yue"], Values(document, "language").Distinct());
    }

    /// <summary><c>GetInformationText</c>, which the traffic lane rule draws, chooses as names do.</summary>
    [Theory]
    [InlineData("2.0.0", "zho", "中文")]
    [InlineData("2.0.0", "eng", "English")]
    [InlineData("2.0.0", "", "English")]
    [InlineData("2.1.0", "zho", "中文")]
    [InlineData("2.1.0", "zho,eng", "中文")]
    [InlineData("2.1.0", "eng,zho", "English")]
    public async Task Undetermined_information_text_is_national(string edition, string preferred, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        using var source = Specification.CreatePortrayalCatalogueSource("S-101", edition == "2.0.0" ? Edition20 : Edition21);
        await using var stream = await source.OpenAsync("Rules/PortrayalModel.lua", ct);
        var rule = await new StreamReader(stream).ReadToEndAsync(ct);
        var upstream = rule[rule.IndexOf("function GetInformationText", StringComparison.Ordinal)..rule.IndexOf("function GetFeatureName", StringComparison.Ordinal)];
        var parameter = edition == "2.0.0" ? "NationalLanguage" : "PreferredLanguage";
        using var lua = TestLuaEngine.Create().CreateContext();

        string? drawn = null;
        lua.SetGlobal("Report", (Action<string>)(value => drawn = value));
        lua.Execute(upstream);
        lua.Execute(S101LuaPortrayal.FeatureNamePatch);
        lua.Execute($$"""
            Report(GetInformationText(
                { information = { { text = 'English', language = 'eng' }, { text = '中文', language = 'und' } } },
                { {{parameter}} = '{{preferred}}', _underlyingTable = { {{parameter}} = '{{preferred}}' } }))
            """);

        Assert.Equal(expected, drawn);
    }

    private static List<string> Values(S101Document document, string code) =>
        [.. document.Features.SelectMany(f => f.Attributes)
            .Where(a => document.AttributeTypeCatalogue[a.NumericCode] == code)
            .Select(a => a.Value)];

    private static S57Document S57Cell(int? agency)
    {
        var document = S57DocumentReader.Read(new MemoryStream(ChineseChartTextFixture.EncodeS57()));
        return agency is { } code
            ? document with { DataSetIdentification = document.DataSetIdentification! with { ProducingAgency = code } }
            : document;
    }

    private static S101Dataset TranslatedS57(int? agency = null) =>
        S101Dataset.FromDocument(new S57ToS101Translator().Translate(S57Cell(agency)));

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

    private static string CommittedPath(string relativePath, [CallerFilePath] string caller = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(caller) ?? ".", "..", "datasets", relativePath));

    // Set S100_WRITE_FIXTURES=1 to rewrite the committed cells.
    private static void AssertCommitted(string relativePath, byte[] expected, [CallerFilePath] string caller = "")
    {
        var path = CommittedPath(relativePath, caller);
        if (Environment.GetEnvironmentVariable("S100_WRITE_FIXTURES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, expected);
        }

        Assert.Equal(expected, File.ReadAllBytes(path));
    }
}
