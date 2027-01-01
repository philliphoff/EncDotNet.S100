using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Mutable;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// <c>set_chart_theme</c>: switches S-101 / S-57 portrayal between standard
/// ECDIS and the IHO S-4 / INT 1 paper-chart overlay.
/// </summary>
public sealed class SetChartThemeToolTests
{
    [Fact]
    public async Task Sets_paper_theme_and_returns_previous_and_datasets()
    {
        var host = new FakeChartTheme();
        var tool = new SetChartThemeTool(new StaticCapabilityAccessor<IChartThemeController>(host));

        var result = await tool.InvokeAsync(new SetChartThemeRequest("paper"), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        Assert.NotNull(value);
        Assert.Equal("paper", value.ChartTheme);
        Assert.Equal("ecdis", value.Previous);
        Assert.Equal(["101AA00DS0022.000", "US5WA22M.000"], value.Datasets);
        Assert.Equal(ChartTheme.PaperChart, host.CurrentTheme);
        Assert.Equal(1, host.SetCount);
    }

    [Theory]
    [InlineData("paper", ChartTheme.PaperChart, "paper")]
    [InlineData("paper-chart", ChartTheme.PaperChart, "paper")]
    [InlineData("PaperChart", ChartTheme.PaperChart, "paper")]
    [InlineData(" ECDIS ", ChartTheme.Ecdis, "ecdis")]
    public async Task Accepts_shared_theme_spellings(string input, ChartTheme expectedTheme, string expectedWire)
    {
        var host = new FakeChartTheme();
        var tool = new SetChartThemeTool(new StaticCapabilityAccessor<IChartThemeController>(host));

        var result = await tool.InvokeAsync(new SetChartThemeRequest(input), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        Assert.Equal(expectedWire, value?.ChartTheme);
        Assert.Equal(expectedTheme, host.CurrentTheme);
    }

    [Theory]
    [InlineData("sepia")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Refuses_unknown_theme_without_mutating_host(string input)
    {
        var host = new FakeChartTheme();
        var tool = new SetChartThemeTool(new StaticCapabilityAccessor<IChartThemeController>(host));

        var result = await tool.InvokeAsync(new SetChartThemeRequest(input), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        var invalid = Assert.IsType<InvalidArgument>(error);
        Assert.Equal("chartTheme", invalid.Parameter);
        Assert.Equal(0, host.SetCount);
    }

    [Fact]
    public async Task Reports_host_not_ready_before_controller_attaches()
    {
        var tool = new SetChartThemeTool(new NullAccessor());

        var result = await tool.InvokeAsync(new SetChartThemeRequest("paper"), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        Assert.IsType<HostNotReady>(error);
    }

    private sealed class NullAccessor : ICapabilityAccessor<IChartThemeController>
    {
        public IChartThemeController? Current => null;
    }

    private sealed class FakeChartTheme : IChartThemeController
    {
        public int SetCount { get; private set; }

        public ChartTheme CurrentTheme { get; private set; } = ChartTheme.Ecdis;

        public Task<IReadOnlyList<string>> SetThemeAsync(ChartTheme theme, CancellationToken cancellationToken = default)
        {
            SetCount++;
            CurrentTheme = theme;
            return Task.FromResult<IReadOnlyList<string>>(["101AA00DS0022.000", "US5WA22M.000"]);
        }
    }
}
