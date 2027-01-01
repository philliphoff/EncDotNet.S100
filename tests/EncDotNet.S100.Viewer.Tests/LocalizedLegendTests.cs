using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Legends;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Legends;
using EncDotNet.S100.Viewer.Views;
using Mapsui.Layers;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Legend wording from the libraries in the app's language (#2253), with
/// English kept as what names a row between panels and to an agent.
/// </summary>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed class LocalizedLegendTests : IDisposable
{
    private readonly CultureInfo _before = Strings.Culture;

    public LocalizedLegendTests() => Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");

    public void Dispose() => Strings.Culture = _before;

    internal static async Task<(LegendServiceTests.Fixture Fixture, LegendService Service)> StormAsync()
    {
        var processor = new TropicalCycloneDatasetProcessor(TropicalCycloneFixtures.IanForecast);
        var result = await processor.BuildVectorPortrayalAsync(new RenderContext(), TestContext.Current.CancellationToken);
        var fixture = new LegendServiceTests.Fixture();
        fixture.Loader.SetEntries([.. result.SubLayers.Select(l => new LayerStackEntry(
            new MemoryLayer(processor.FileName),
            new SubLayerStackItem(new VectorStackPayload(result, l), l.Plane, l.WithinPlanePriority, processor.FileName, l.SourceFeatureType)))]);
        return (fixture, fixture.Create());
    }

    private static LegendViewModel Tab(LegendService service) =>
        new(service, new ClockViewTime(new FakeTimeProvider()), new LegendTabTests.FixedFormat(TimeFormat.Utc), find: null);

    [AvaloniaFact]
    public async Task The_legend_tab_shows_the_app_s_language_and_finds_a_row_by_its_English_name()
    {
        var (_, service) = await StormAsync();
        using var _service = service;
        using var tab = Tab(service);
        tab.ScopeIndex = LegendViewModel.AllLoadedScope;

        var section = Assert.Single(tab.Sections);
        Assert.NotEmpty(section.Rows);
        Assert.All(section.Rows, r => Assert.StartsWith("[", r.Label, StringComparison.Ordinal));
        Assert.All(section.Rows, r => Assert.DoesNotContain('[', r.Key));
        Assert.All(section.Groups, g => Assert.StartsWith("[", g.Title, StringComparison.Ordinal));

        service.Show(section.Id, "Forecast track");

        Assert.Equal("Forecast track", Assert.Single(section.Rows, r => r.IsHighlighted).Key);

        using var host = ViewHost.Show(new LegendView { DataContext = tab }, width: 360, height: 900);
        Assert.True(host.IsShown("Legend.Section.TC"));
    }

    [Fact]
    public async Task An_agent_reads_the_legend_in_English()
    {
        var (fixture, service) = await StormAsync();
        using var _service = service;

        var result = await LegendMcpToolTests.Tool(fixture, service).InvokeAsync(ct: TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var dto));
        var groups = Assert.Single(dto.Sections).Groups;
        Assert.All(groups, g => Assert.DoesNotContain('[', g.Title));
        Assert.Contains("Forecast track", groups.SelectMany(g => g.Rows).Select(r => r.Label));
    }

    [Fact]
    public void A_weather_field_s_section_is_named_in_the_app_s_language_and_in_English_for_an_agent()
    {
        var name = WeatherCoverageStyle.NameOfLayer("weather.wave.height")!;
        var fixture = new LegendServiceTests.Fixture();
        fixture.Loader.SetEntries(LegendServiceTests.VectorEntry(
            "waves.nc", "GRIB2", "weather.wave.height", "Wave height: waves.nc", S98DisplayPlane.OtherChartOverlays,
            [new SwatchLegendEntry("#000000", TropicalCycloneStyle.PastTrackName)], name));
        using var service = fixture.Create();

        var section = Assert.Single(service.Sections);

        Assert.StartsWith("[", section.Title, StringComparison.Ordinal);
        Assert.Equal("Wave height", Assert.Single(Strings.InEnglish(service.ReadSections)).Title);
        Assert.Equal(section.Title, DatasetLoaderService.ResolveSubLayerDisplayName("weather.wave.height"));
        Assert.Equal("not.a.layer", DatasetLoaderService.ResolveSubLayerDisplayName("not.a.layer"));
    }

    [Fact]
    public void A_pick_s_legend_line_shows_the_app_s_language_and_opens_the_row_by_its_English_name()
    {
        var row = new SwatchLegendEntry("#000000", TropicalCycloneStyle.PastTrackName);
        var section = new LegendSection { Id = "TC", Spec = "TC", Title = "Storms", Source = "a", DatasetIds = [], IsInView = true, IsExpanded = true, Plane = S98DisplayPlane.OtherChartOverlays, Groups = [] };
        string? shown = null;

        var line = new PickLegendKeyLine(new LegendRowMatch(section, row), Avalonia.Media.Brushes.White, (_, label) => shown = label);
        line.ShowInLegendCommand.Execute(null);

        Assert.Contains("[", line.Row.Label, StringComparison.Ordinal);
        Assert.Contains(line.Row.Label, line.Text, StringComparison.Ordinal);
        Assert.Equal("Past track", shown);
    }
}
