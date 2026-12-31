using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.Tests;

public sealed class DatasetSummaryTextTests
{
    [Fact]
    public void The_line_has_only_the_facts_the_dataset_gives()
    {
        Assert.Equal("1 feature", DatasetSummaryText.Line(new PortrayalSummary { FeatureCount = 1 }));
        Assert.Equal("8 features", DatasetSummaryText.Line(new PortrayalSummary { FeatureCount = 8, DrawnFeatureCount = 8 }));
        Assert.Equal("3 stations · 24 times", DatasetSummaryText.Line(new PortrayalSummary { StationCount = 3, TimeStepCount = 24 }));
        Assert.Equal("120 × 80 grid", DatasetSummaryText.Line(new PortrayalSummary { GridColumns = 120, GridRows = 80 }));
        Assert.Equal(string.Empty, DatasetSummaryText.Line(new PortrayalSummary()));
    }

    [Fact]
    public void The_line_says_what_is_left_out_old_or_not_for_navigation()
    {
        Assert.Equal(
            "12 of 13 features drawn · Stale · Not for navigation",
            DatasetSummaryText.Line(new PortrayalSummary
            {
                FeatureCount = 13,
                DrawnFeatureCount = 12,
                IsStale = true,
                IsNotForNavigation = true,
            }));
    }

    [Fact]
    public void A_file_that_draws_needs_no_more_than_its_name()
        => Assert.Equal(string.Empty, DatasetSummaryText.Opened(new PortrayalSummary { FeatureCount = 8 }));

    [Fact]
    public void Opening_says_when_the_data_is_not_for_navigation()
        => Assert.Equal("Not for navigation", DatasetSummaryText.Opened(new PortrayalSummary { FeatureCount = 8, IsNotForNavigation = true }));

    [Fact]
    public void Opening_says_why_nothing_is_drawn()
    {
        Assert.Equal("It has no data at the time shown.", DatasetSummaryText.Opened(summary: null));
        Assert.Equal("It has no features.", DatasetSummaryText.Opened(new PortrayalSummary { FeatureCount = 0 }));
        Assert.Equal(
            "None of its warnings is in force at the time shown.",
            DatasetSummaryText.Opened(new PortrayalSummary { FeatureCount = 5, NothingDrawn = NothingDrawnReason.NoWarningInForce }));
    }

    [Fact]
    public void Every_reason_has_its_own_text_in_both_places()
    {
        var texts = Enum.GetValues<NothingDrawnReason>()
            .Select(reason => new PortrayalSummary { FeatureCount = 5, NothingDrawn = reason })
            .Select(summary => (Opened: DatasetSummaryText.Opened(summary), Line: DatasetSummaryText.Line(summary)))
            .ToArray();

        Assert.All(texts, t => Assert.NotEmpty(t.Opened));
        Assert.All(texts, t => Assert.EndsWith(t.Opened, t.Line, StringComparison.Ordinal));
        Assert.Equal(texts.Length, texts.Select(t => t.Opened).Distinct().Count());
    }
}
