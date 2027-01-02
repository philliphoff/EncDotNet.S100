using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;
using Mapsui;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The dock's Validation tab (validation-findings-ux.md): grouping (D4, D5),
/// filters (D7–D9), selection and zoom (D10), markers (D12), details (D13),
/// following the selected dataset (D2), keys (D17) and copy (D19).
/// </summary>
public sealed class ValidationTabTests
{
    private static ValidationFinding Finding(
        string rule,
        ValidationSeverity severity,
        string message = "m",
        string? featureType = null,
        string? attribute = null,
        string? feature = null,
        GeoPosition? point = null,
        string? expectedBy = null) => new()
        {
            RuleId = rule,
            Severity = severity,
            Message = message,
            FeatureType = featureType,
            Attribute = attribute,
            RelatedFeatureId = feature,
            Point = point,
            ExpectedBy = expectedBy,
        };

    private static ValidationReport ReportOf(params ValidationFinding[] findings) =>
        new(findings, RulesEvaluated: 20, RulesWithFindings: findings.Select(f => f.RuleId).Distinct().Count())
        {
            Rules =
            [
                new ValidationRuleInfo("S58-507", "Mandatory attributes must be present",
                    new ValidationCheckReference("S-58", "8.0.0", "507", "S-57 Appendix B.1")),
            ],
        };

    /// <summary>US1GLBDD's shape, small: two kinds of S58-507 and two single findings.</summary>
    private static ValidationReport Sample() => ReportOf(
        Finding("S58-507", ValidationSeverity.Critical, "LNDRGN 1 has no CATLND", "LNDRGN", "CATLND", "F1", new GeoPosition(40, -70)),
        Finding("S58-507", ValidationSeverity.Critical, "LNDRGN 2 has no CATLND", "LNDRGN", "CATLND", "F2", new GeoPosition(41, -71)),
        Finding("S58-507", ValidationSeverity.Critical, "LNDRGN 3 has no CATLND", "LNDRGN", "CATLND", "F3"),
        Finding("S58-507", ValidationSeverity.Critical, "SEAARE 4 has no CATSEA", "SEAARE", "CATSEA", "F4", new GeoPosition(42, -72)),
        Finding("S58-507", ValidationSeverity.Critical, "SEAARE 5 has no CATSEA", "SEAARE", "CATSEA", "F5", new GeoPosition(43, -73)),
        Finding("S58-1806", ValidationSeverity.Warning, "CTNARE shares an edge", point: new GeoPosition(44, -74)),
        Finding("S58-2000", ValidationSeverity.Error, "value not allowed", expectedBy: "S-65 Annex C §4.8.10"));

    private static (DatasetsViewModel Datasets, DatasetEntry Entry, ValidationViewModel Tab) Setup(ValidationReport? report = null)
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US1GLBDD.000", "S-57");
        entry.IsLoaded = true;
        entry.SetValidationReport(report ?? Sample());
        var tab = new ValidationViewModel(datasets);
        datasets.SelectDataset(entry);
        return (datasets, entry, tab);
    }

    private static ValidationGroupRowViewModel[] Groups(ValidationViewModel tab) =>
        tab.Rows.OfType<ValidationGroupRowViewModel>().ToArray();

    [Fact]
    public void Findings_group_by_kind_in_severity_then_size_order()
    {
        var (_, _, tab) = Setup();

        var groups = Groups(tab);
        Assert.Equal(4, groups.Length);
        Assert.Equal(["LNDRGN · CATLND", "SEAARE · CATSEA"], groups.Take(2).Select(g => g.ClassText));
        Assert.Equal("S58-1806", groups[2].RuleId);
        Assert.True(groups[3].IsExpected);
        Assert.Equal("Mandatory attributes must be present", groups[0].Title);
        Assert.Equal("3", groups[0].CountText);
        // Groups start closed; there's more than one.
        Assert.All(groups, g => Assert.False(g.IsExpanded));
    }

    [Fact]
    public void A_group_of_one_is_the_finding_itself()
    {
        var (_, _, tab) = Setup();

        var single = Groups(tab)[2];
        Assert.True(single.IsSingle);
        Assert.False(single.IsExpandable);
        Assert.Equal("CTNARE shares an edge", single.Title);
        Assert.Equal(string.Empty, single.CountText);
        Assert.True(single.HasLocation);
        Assert.Equal("Warning, CTNARE shares an edge", single.AccessibleName);
    }

    [Fact]
    public void A_rule_without_a_description_is_titled_by_an_example()
    {
        var (_, _, tab) = Setup(ReportOf(
            Finding("R1", ValidationSeverity.Error, "first"),
            Finding("R1", ValidationSeverity.Error, "second")));

        var group = Assert.Single(Groups(tab));
        Assert.Equal(string.Format(Strings.Validation_ExampleFormat, "first"), group.Title);
        // The only group starts open.
        Assert.True(group.IsExpanded);
        Assert.Equal(3, tab.Rows.Count);
    }

    [Fact]
    public void A_group_row_names_its_severity_title_class_and_count()
    {
        var (_, _, tab) = Setup();

        Assert.Equal(
            "Critical, Mandatory attributes must be present, LNDRGN CATLND, 3 findings",
            Groups(tab)[0].AccessibleName);
    }

    [Fact]
    public void Opening_a_group_inserts_its_findings_under_it()
    {
        var (_, _, tab) = Setup();
        var group = Groups(tab)[0];

        group.Expand();

        Assert.True(group.IsExpanded);
        var children = tab.Rows.Skip(1).Take(3).Cast<ValidationFindingRowViewModel>().ToArray();
        Assert.Equal(["F1", "F2", "F3"], children.Select(c => c.Lead));
        Assert.Equal("LNDRGN 1 has no CATLND", children[0].Muted);
        Assert.False(children[2].HasLocation);

        group.Collapse();
        Assert.Equal(4, tab.Rows.Count);
    }

    [Fact]
    public void Severity_toggles_count_every_finding_and_hide_their_kind()
    {
        var (_, _, tab) = Setup();
        var critical = tab.Toggles[(int)ValidationSeverityKind.Critical];

        Assert.Equal(5, critical.Count);
        Assert.Equal(1, tab.Toggles[(int)ValidationSeverityKind.Warning].Count);
        Assert.Equal(1, tab.Toggles[(int)ValidationSeverityKind.Expected].Count);
        Assert.False(tab.Toggles[(int)ValidationSeverityKind.Info].IsVisible);
        Assert.Equal("Critical, 5", critical.Name);
        Assert.False(tab.IsFiltered);

        critical.IsOn = false;

        Assert.Equal(2, tab.Rows.Count);
        Assert.Equal(5, critical.Count);
        Assert.True(tab.IsFiltered);
        Assert.Equal(Strings.Validation_Showing.Format(7, 2, 4, 2), tab.ShowingText);
    }

    [Fact]
    public void Search_tokens_filter_and_groups_show_a_partial_count()
    {
        var (_, _, tab) = Setup();

        tab.SearchText = "class:LNDRGN";
        Assert.Single(Groups(tab));

        tab.SearchText = "-class:LNDRGN";
        Assert.Equal(3, Groups(tab).Length);

        tab.SearchText = "LNDRGN 2";
        var group = Assert.Single(Groups(tab));
        Assert.Equal(string.Format(Strings.Validation_GroupPartialFormat, 1, 3), group.CountText);
    }

    [Fact]
    public void Filtering_to_nothing_offers_clear_filters()
    {
        var (_, _, tab) = Setup();

        tab.SearchText = "rule:NOPE";

        Assert.Empty(tab.Rows);
        Assert.True(tab.IsFilteredToNothing);
        Assert.Equal(Strings.Validation_NoMatches, tab.StateText);

        tab.ClearFiltersCommand.Execute(null);
        Assert.Equal(string.Empty, tab.SearchText);
        Assert.Equal(4, tab.Rows.Count);
        Assert.False(tab.IsEmptyState);
    }

    [Fact]
    public void The_row_menu_writes_search_tokens()
    {
        var (_, _, tab) = Setup();
        tab.SelectedRow = Groups(tab)[0];

        Assert.Equal("Show only S58-507", tab.ShowOnlyRuleText);
        Assert.Equal("Hide LNDRGN", tab.HideClassText);
        tab.HideClassCommand.Execute(null);

        Assert.Equal("-class:LNDRGN", tab.SearchText);
        Assert.DoesNotContain(Groups(tab), g => g.Group.Key.FeatureType == "LNDRGN");
    }

    [Fact]
    public void Selecting_does_not_zoom_but_zoom_to_does()
    {
        var (datasets, _, tab) = Setup();
        var zooms = new List<MRect>();
        datasets.ZoomDispatcher = zooms.Add;

        tab.SelectedRow = Groups(tab)[2];
        Assert.Empty(zooms);
        Assert.True(tab.HasSelectedRow);
        Assert.True(tab.Details!.CanZoom);

        tab.ZoomSelectedCommand.Execute(null);
        Assert.Single(zooms);
    }

    [Fact]
    public void Zoom_to_all_covers_every_located_finding_of_a_group()
    {
        var (datasets, _, tab) = Setup();
        var zooms = new List<MRect>();
        datasets.ZoomDispatcher = zooms.Add;
        var group = Groups(tab)[0];

        tab.SelectedRow = group;
        Assert.Equal(Strings.Validation_ZoomToAll, tab.Details!.ZoomText);
        Assert.Equal(string.Format(Strings.Validation_GroupSomeLocatedFormat, 2, 3), tab.Details.LocationNote);
        tab.ZoomSelectedCommand.Execute(null);

        var extent = Assert.Single(zooms);
        foreach (var finding in group.Group.Findings.Where(f => f.HasSpatialLocation))
            Assert.True(extent.Contains(finding.ResolveZoomExtent()!.Centroid));
    }

    [Fact]
    public void Details_hold_the_fields_and_say_when_there_is_no_location()
    {
        var (_, _, tab) = Setup();
        var group = Groups(tab)[0];
        group.Expand();

        tab.SelectedRow = tab.Rows[3];

        var details = tab.Details!;
        Assert.Equal("Critical · S58-507", details.HeaderText);
        Assert.Equal("Mandatory attributes must be present", details.Description);
        Assert.Equal("LNDRGN 3 has no CATLND", details.Message);
        Assert.Contains(details.Fields, f => f.Label == Strings.Validation_Field_Feature && f.Value == "F3");
        Assert.Contains(details.Fields, f => f.Label == Strings.Validation_Field_Attribute && f.Value == "CATLND");
        Assert.Contains(details.Fields, f => f.Label == Strings.Validation_Field_Check && f.Value.Contains("check 507", StringComparison.Ordinal));
        Assert.False(details.CanZoom);
        Assert.Equal(Strings.Validation_NoLocation, details.LocationNote);
        Assert.False(tab.ZoomSelectedCommand.CanExecute(null));
    }

    [Fact]
    public void Markers_follow_the_filters_only_while_the_tab_is_shown()
    {
        var (_, _, tab) = Setup();
        var raised = 0;
        tab.MarkersChanged += (_, _) => raised++;

        Assert.Null(tab.Markers);

        tab.IsTabShown = true;
        Assert.Equal(5, tab.Markers!.Count);
        tab.Toggles[(int)ValidationSeverityKind.Warning].IsOn = false;
        Assert.Equal(4, tab.Markers!.Count);

        tab.SelectedRow = Groups(tab)[0];
        Assert.Equal(2, tab.Markers!.Count(m => m.Selected));

        tab.IsTabShown = false;
        Assert.Null(tab.Markers);
        Assert.True(raised >= 4);
    }

    [Fact]
    public void The_tab_follows_the_selected_dataset_keeping_filters_and_open_groups()
    {
        var (datasets, entry, tab) = Setup();
        var other = datasets.Add("/data/US1GLBDE.000", "S-57");
        other.IsLoaded = true;
        other.SetValidationReport(Sample());
        Groups(tab)[0].Expand();
        tab.SearchText = "-rule:S58-1806";
        tab.SelectedRow = Groups(tab)[0];

        datasets.SelectDataset(other);

        Assert.Same(other, tab.Entry);
        Assert.Equal("US1GLBDE.000", tab.DatasetName);
        Assert.Null(tab.SelectedRow);
        Assert.Equal("-rule:S58-1806", tab.SearchText);
        Assert.True(Groups(tab)[0].IsExpanded);
        Assert.DoesNotContain(Groups(tab), g => g.RuleId == "S58-1806");

        datasets.SelectDataset(entry);
        Assert.Same(entry, tab.Entry);
    }

    [Fact]
    public void The_empty_states_name_the_dataset_or_ask_for_one()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var tab = new ValidationViewModel(datasets);
        Assert.Equal(Strings.Validation_SelectDataset, tab.StateText);

        var entry = datasets.Add("/data/US1GLBDD.000", "S-57");
        datasets.SelectDataset(entry);
        Assert.Equal(entry.ValidationEmptyStateMessage, tab.StateText);

        entry.IsLoaded = true;
        entry.SetValidationReport(ReportOf());
        Assert.Equal(entry.ValidationEmptyStateMessage, tab.StateText);
        Assert.True(tab.IsEmptyState);

        entry.SetValidationReport(Sample());
        Assert.False(tab.IsEmptyState);
    }

    [Fact]
    public void Keys_move_open_close_and_clear()
    {
        var (_, _, tab) = Setup();

        Assert.True(tab.MoveSelection(1));
        var group = Assert.IsType<ValidationGroupRowViewModel>(tab.SelectedRow);
        Assert.True(tab.ExpandSelected());
        Assert.True(tab.MoveSelection(1));
        Assert.IsType<ValidationFindingRowViewModel>(tab.SelectedRow);

        // Left from a finding goes to its group, then closes it.
        Assert.True(tab.CollapseSelected());
        Assert.Same(group, tab.SelectedRow);
        Assert.True(tab.CollapseSelected());
        Assert.False(group.IsExpanded);

        tab.SearchText = "LNDRGN";
        Assert.True(tab.ClearSelectionOrSearch());
        Assert.Null(tab.SelectedRow);
        Assert.True(tab.ClearSelectionOrSearch());
        Assert.Equal(string.Empty, tab.SearchText);
        Assert.False(tab.ClearSelectionOrSearch());
    }

    [Fact]
    public void Copy_gives_tab_separated_rows_with_a_header()
    {
        var (_, _, tab) = Setup();
        var copied = new List<string>();
        tab.CopyRequested += (_, text) => copied.Add(text);

        tab.SelectedRow = Groups(tab)[0];
        tab.CopySelectedCommand.Execute(null);
        tab.CopyAllCommand.Execute(null);

        var group = copied[0].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Strings.Validation_CopyHeader, group[0]);
        Assert.Equal(4, group.Length);
        Assert.Equal(["Critical", "S58-507", "LNDRGN", "CATLND", "F1", "40", "-70", "LNDRGN 1 has no CATLND"], group[1].Split('\t'));
        Assert.Equal(8, copied[1].Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Counts_in_words_skip_zeros_and_use_singulars()
    {
        Assert.Equal("101 critical, 3 warnings",
            ValidationSeverityKinds.CountsInWords(new ValidationCounts(101, 0, 3, 0, 0)));
        Assert.Equal("1 error, 1 warning, 2 expected",
            ValidationSeverityKinds.CountsInWords(new ValidationCounts(0, 1, 1, 0, 2)));
    }
}

/// <summary>The Validation tab's search box (D8).</summary>
public sealed class ValidationSearchQueryTests
{
    private static ValidationFinding Finding(string rule = "S58-507", string? type = "LNDRGN", string? attribute = "CATLND", string message = "LNDRGN has no CATLND") =>
        new() { RuleId = rule, Severity = ValidationSeverity.Critical, Message = message, FeatureType = type, Attribute = attribute };

    [Theory]
    [InlineData("", true)]
    [InlineData("rule:S58-507", true)]
    [InlineData("rule:s58-507", true)]
    [InlineData("-rule:S58-507", false)]
    [InlineData("class:SEAARE", false)]
    [InlineData("class:SEAARE class:LNDRGN", true)]
    [InlineData("attribute:CATLND", true)]
    [InlineData("-attribute:CATLND", false)]
    [InlineData("has no", true)]
    [InlineData("rule:S58-507 nothing", false)]
    [InlineData("rule:", true)]
    public void Matches_tokens_and_text(string search, bool expected)
    {
        Assert.Equal(expected, ValidationSearchQuery.Parse(search).Matches(Finding(), message: null, title: null, englishTitle: null));
    }

    [Fact]
    public void Text_also_matches_the_group_title()
    {
        var query = ValidationSearchQuery.Parse("mandatory");

        Assert.True(query.Matches(Finding(), null, "Mandatory attributes must be present", englishTitle: null));
        // In another language, the English title is found too.
        Assert.True(query.Matches(Finding(), null, "Pflichtattribute sind vorhanden", "Mandatory attributes are present"));
    }

    [Fact]
    public void Show_only_replaces_tokens_of_its_kind_and_keeps_the_text()
    {
        Assert.Equal("rule:S58-507 shares",
            ValidationSearchQuery.WithToken("rule:S58-40 -rule:S58-507 shares", ValidationTokenKind.Rule, "S58-507", showOnly: true));
    }

    [Fact]
    public void Hide_removes_the_show_token_and_is_not_repeated()
    {
        var once = ValidationSearchQuery.WithToken("class:LNDRGN", ValidationTokenKind.Class, "LNDRGN", showOnly: false);
        Assert.Equal("-class:LNDRGN", once);
        Assert.Equal(once, ValidationSearchQuery.WithToken(once, ValidationTokenKind.Class, "LNDRGN", showOnly: false));
    }

    [Fact]
    public void A_value_with_a_space_is_quoted()
    {
        var search = ValidationSearchQuery.WithToken(null, ValidationTokenKind.Class, "Own ship", showOnly: true);
        Assert.Equal("class:\"Own ship\"", search);
        Assert.Equal(["Own ship"], ValidationSearchQuery.Parse(search).Included(ValidationTokenKind.Class));
    }
}
