using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>What a validation finding says, in the app's language (#2253): its values and the English text stay.</summary>
public sealed class LocalizedFindingMessagesTests : IDisposable
{
    private const string English = "Curve 7 intersects itself.";

    private readonly CultureInfo _before = Strings.Culture;
    private readonly CultureInfo _threadBefore = CultureInfo.CurrentUICulture;

    public LocalizedFindingMessagesTests() => Use("qps-ploc");

    public void Dispose()
    {
        Strings.Culture = _before;
        CultureInfo.CurrentUICulture = _threadBefore;
    }

    private static void Use(string language)
    {
        Strings.Culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.CurrentUICulture = Strings.Culture;
    }

    private static ValidationFinding Finding(string rule, ValidationMessage message) =>
        new() { RuleId = rule, Severity = ValidationSeverity.Critical, Message = message.ToString(), LocalizableMessage = message };

    private static (DatasetsViewModel Datasets, ValidationViewModel Tab) Setup()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/101AA00DS0003.000", "S-101");
        entry.IsLoaded = true;
        entry.SetValidationReport(new ValidationReport(
            [Finding("S158-100_0013", $"Curve {7} intersects itself."), Finding("MY-1", $"Name {7} is too short for us.")],
            RulesEvaluated: 2, RulesWithFindings: 2));
        var tab = new ValidationViewModel(datasets);
        datasets.SelectDataset(entry);
        return (datasets, tab);
    }

    private static ValidationGroupRowViewModel Row(ValidationViewModel tab, string rule) =>
        tab.Rows.OfType<ValidationGroupRowViewModel>().Single(g => g.RuleId == rule);

    [Fact]
    public void A_message_is_translated_and_its_values_and_English_text_stay()
    {
        var (_, tab) = Setup();

        var ours = Row(tab, "S158-100_0013");
        Assert.StartsWith("[", ours.Title, StringComparison.Ordinal);
        Assert.Contains("7", ours.Title, StringComparison.Ordinal);
        var details = ValidationDetailsViewModel.For(ours)!;
        Assert.Equal(ours.Title, details.Message);
        Assert.Equal(English, details.Fields.Single(f => f.Label == Strings.Validation_Field_EnglishMessage).Value);
        Assert.Contains(ours.Title, ValidationCopyText.Of([ours.Single!]), StringComparison.Ordinal);

        var another = Row(tab, "MY-1");
        Assert.Equal("Name 7 is too short for us.", another.Title);
        Assert.DoesNotContain(ValidationDetailsViewModel.For(another)!.Fields, f => f.Label == Strings.Validation_Field_EnglishMessage);
    }

    [Fact]
    public void A_record_name_in_an_S57_message_is_translated_with_it()
    {
        ValidationMessage edge = $"Edge {12}";
        var finding = Finding("S58-32", $"{edge} isn't referenced by any feature.");

        var shown = new ValidationFindingViewModel(finding).Message;

        Assert.Equal("Edge 12 isn't referenced by any feature.", finding.Message);
        Assert.StartsWith("[", shown, StringComparison.Ordinal);
        Assert.Contains("12", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("Edge", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void In_English_the_message_is_shown_once()
    {
        Use("en");
        var (_, tab) = Setup();

        var details = ValidationDetailsViewModel.For(Row(tab, "S158-100_0013"))!;

        Assert.Equal(English, details.Message);
        Assert.DoesNotContain(details.Fields, f => f.Label == Strings.Validation_Field_EnglishMessage);
    }

    [Fact]
    public void Search_finds_the_English_message_and_the_one_shown()
    {
        var (_, tab) = Setup();
        var shown = Row(tab, "S158-100_0013").Title;

        foreach (var search in new[] { "intersects itself", shown })
        {
            tab.SearchText = search;
            Assert.Equal("S158-100_0013", Assert.Single(tab.Rows.OfType<ValidationGroupRowViewModel>()).RuleId);
        }
    }

    [Fact]
    public async Task Mcp_gives_the_messages_in_English()
    {
        var (datasets, _) = Setup();
        var tool = new GetValidationGroupsTool(new ViewerDatasetStateController(datasets, new MapSplitControllerAccessor(), action =>
        {
            action();
            return Task.CompletedTask;
        }));

        var result = await tool.InvokeAsync(new GetValidationGroupsRequest(null, null, null, true, null), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var groups));
        Assert.Contains(English, groups!.Groups.SelectMany(g => g.Findings!).Select(f => f.Message));
    }

    [Fact]
    public void Every_part_of_a_message_made_of_others_is_translated()
    {
        ValidationMessage ring = $"interior ring [{2}]";
        var finding = Finding("S131-R-5.1", $"Feature '{"F1"}' ({"Berth"}) {ring} has only {3} vertex/vertices; a closed ring requires at least 4.");

        var shown = new ValidationFindingViewModel(finding).Message;

        Assert.Equal("Feature 'F1' (Berth) interior ring [2] has only 3 vertex/vertices; a closed ring requires at least 4.", finding.Message);
        Assert.DoesNotContain("interior", shown, StringComparison.Ordinal);
        Assert.Contains("F1", shown, StringComparison.Ordinal);
        Assert.Contains("Berth", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void The_warning_about_swapped_positions_is_translated()
    {
        var entry = new DatasetsViewModel(new FakeDatasetLoaderService()).Add("/data/warnings.gml", "S-124");
        entry.SetAxisOrder(new AxisOrderAssessment
        {
            Outcome = AxisOrderOutcome.Swapped,
            Evidence = AxisOrderEvidence.PhysicalBounds,
            PositionCount = 12,
            OutOfPhysicalBounds = 9,
            Normalized = true,
        });

        var shown = entry.DatasetWarningTooltip;

        Assert.NotNull(shown);
        Assert.StartsWith("[", shown, StringComparison.Ordinal);
        Assert.Contains("12", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("Positions", shown, StringComparison.Ordinal);
        Use("en");
        Assert.Equal(
            "Positions are encoded longitude first: 9 of 12 have a latitude beyond ±90°. Latitude and longitude were swapped for the whole dataset.",
            entry.DatasetWarningTooltip);
    }
}
