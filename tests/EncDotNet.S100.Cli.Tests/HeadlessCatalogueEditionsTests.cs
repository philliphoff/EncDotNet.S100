using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 mcp serve</c>'s <c>set_catalogue_version</c> host: a changed policy
/// reopens the product's charts under their ids, drawn with the chosen edition.
/// </summary>
public sealed class HeadlessCatalogueEditionsTests
{
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V210 = new(2, 1, 0);

    private static string Cell => Path.Combine(AppContext.BaseDirectory, "TestData", "S101", "101AA00DS0022.000");

    [Fact]
    public async Task A_pin_reopens_the_chart_under_its_id_with_that_edition()
    {
        Assert.SkipUnless(File.Exists(Cell), $"Fixture not found: {Cell}");
        var ct = TestContext.Current.CancellationToken;
        using var factory = BundledDatasetProcessorFactory.Create();
        using var catalog = new HeadlessMutableCatalog(transforms: null, factory);
        var outcome = await catalog.LoadAsync(Cell, cancellationToken: ct);
        var id = Assert.Single(outcome.Added);
        var before = Assert.Single(catalog.RenderProcessors);
        var editions = new HeadlessCatalogueEditions(factory.CatalogueEditions, catalog);

        var inUse = await editions.SetPolicyAsync("S-101", CatalogueEditionPolicy.Pin(V200), ct);

        var chart = Assert.Single(inUse);
        Assert.Equal(id.Value, chart.DatasetId);
        Assert.Equal(V200, chart.Choice.Edition);
        Assert.Equal(CatalogueEditionReason.Pinned, chart.Choice.Reason);
        Assert.Equal(id, Assert.Single(catalog.Datasets).Id);
        var after = Assert.IsType<S101DatasetProcessor>(Assert.Single(catalog.RenderProcessors));
        Assert.NotSame(before, after);
        Assert.Equal(V200, after.VersionAssessment?.Catalogue?.Version);

        using var session = new HeadlessS100Session(catalog);
        Assert.NotNull(await ((IImageRenderer)session).RenderToPngAsync(128, 128, pixelDensity: 1.0, cancellationToken: ct));
    }

    [Fact]
    public async Task Setting_the_current_policy_reopens_nothing()
    {
        Assert.SkipUnless(File.Exists(Cell), $"Fixture not found: {Cell}");
        var ct = TestContext.Current.CancellationToken;
        using var factory = BundledDatasetProcessorFactory.Create();
        using var catalog = new HeadlessMutableCatalog(transforms: null, factory);
        await catalog.LoadAsync(Cell, cancellationToken: ct);
        var before = Assert.Single(catalog.RenderProcessors);
        var editions = new HeadlessCatalogueEditions(factory.CatalogueEditions, catalog);

        var inUse = await editions.SetPolicyAsync("S101", CatalogueEditionPolicy.Latest, ct);

        Assert.Same(before, Assert.Single(catalog.RenderProcessors));
        Assert.Equal(V210, Assert.Single(inUse).Choice.Edition);
        Assert.Equal(CatalogueEditionPolicy.Latest, editions.GetPolicy("S-101"));
    }

    [Fact]
    public void Mcp_serve_takes_the_starting_value_and_refuses_one_that_is_not_bundled()
    {
        Assert.Equal("latest", new McpServeCommand.Settings().CatalogueVersion);
        Assert.False(new McpServeCommand.Settings { CatalogueVersion = "1.2.0" }.Validate().Successful);
        Assert.True(new McpServeCommand.Settings { CatalogueVersion = "match" }.Validate().Successful);
    }
}
