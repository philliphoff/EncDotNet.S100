using System.Globalization;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Validation rule titles in the app's language (#2253): the rule id and the English title stay.</summary>
public sealed class LocalizedRuleTitlesTests : IDisposable
{
    private const string English = "Depth contours don't cross each other";

    private readonly CultureInfo _before = Strings.Culture;
    private readonly CultureInfo _threadBefore = CultureInfo.CurrentUICulture;

    public LocalizedRuleTitlesTests()
    {
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");
        CultureInfo.CurrentUICulture = Strings.Culture;
    }

    public void Dispose()
    {
        Strings.Culture = _before;
        CultureInfo.CurrentUICulture = _threadBefore;
    }

    private static ValidationReport Report()
    {
        static ValidationFinding Finding(string rule, string feature) =>
            new() { RuleId = rule, Severity = ValidationSeverity.Critical, Message = "m", RelatedFeatureId = feature };

        return new([Finding("S58-77", "F1"), Finding("S58-77", "F2"), Finding("MY-1", "F1"), Finding("MY-1", "F2")], RulesEvaluated: 2, RulesWithFindings: 2)
        {
            Rules = [new ValidationRuleInfo("S58-77", English), new ValidationRuleInfo("MY-1", "Names are short")],
        };
    }

    private static (DatasetsViewModel Datasets, ValidationViewModel Tab) Setup()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US1GLBDD.000", "S-57");
        entry.IsLoaded = true;
        entry.SetValidationReport(Report());
        var tab = new ValidationViewModel(datasets);
        datasets.SelectDataset(entry);
        return (datasets, tab);
    }

    private static ValidationGroupRowViewModel[] Groups(ValidationViewModel tab) => [.. tab.Rows.OfType<ValidationGroupRowViewModel>()];

    [Fact]
    public void A_title_is_translated_and_the_rule_id_and_English_title_stay()
    {
        var (_, tab) = Setup();

        var ours = Groups(tab).Single(g => g.RuleId == "S58-77");
        Assert.StartsWith("[", ours.Title, StringComparison.Ordinal);
        Assert.NotEqual(English, ours.Title);
        var details = ValidationDetailsViewModel.For(ours)!;
        Assert.Equal(ours.Title, details.Description);
        Assert.Contains("S58-77", details.HeaderText, StringComparison.Ordinal);
        Assert.Equal(English, details.Fields.Single(f => f.Label == Strings.Validation_Field_EnglishTitle).Value);

        var another = Groups(tab).Single(g => g.RuleId == "MY-1");
        Assert.Equal("Names are short", another.Title);
        Assert.DoesNotContain(ValidationDetailsViewModel.For(another)!.Fields, f => f.Label == Strings.Validation_Field_EnglishTitle);
    }

    [Theory]
    [InlineData("S58-77")]
    [InlineData("rule:S58-77")]
    [InlineData("contours don't cross")]
    public void Search_finds_the_rule_id_and_the_English_title(string search)
    {
        var (_, tab) = Setup();

        tab.SearchText = search;

        Assert.Equal("S58-77", Assert.Single(Groups(tab)).RuleId);
    }

    [Fact]
    public async Task Mcp_gives_the_titles_in_English()
    {
        var (datasets, _) = Setup();
        var tool = new GetValidationGroupsTool(new ViewerDatasetStateController(datasets, new MapSplitControllerAccessor(), action =>
        {
            action();
            return Task.CompletedTask;
        }));

        var result = await tool.InvokeAsync(new GetValidationGroupsRequest(null, null, null, false, null), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var groups));
        Assert.Equal(["Names are short", English], groups!.Groups.Select(g => g.Title));
    }
}
