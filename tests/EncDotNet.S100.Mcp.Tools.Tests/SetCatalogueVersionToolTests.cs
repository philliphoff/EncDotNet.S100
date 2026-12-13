using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Mutable;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// <c>set_catalogue_version</c>: the MCP counterpart of
/// <c>s100 --catalogue-version</c> and the viewer's Edition setting (design
/// note <c>catalogue-versions-ux.md</c> §6).
/// </summary>
public sealed class SetCatalogueVersionToolTests
{
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V210 = new(2, 1, 0);

    [Fact]
    public async Task Sets_the_S101_policy_by_default_and_returns_the_previous_one()
    {
        var host = new FakeEditions();
        var tool = new SetCatalogueVersionTool(new StaticCapabilityAccessor<ICatalogueEditionController>(host));

        var result = await tool.InvokeAsync(new SetCatalogueVersionRequest("2.0.0"), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        Assert.NotNull(value);
        Assert.Equal("S-101", value.Spec);
        Assert.Equal("2.0.0", value.CatalogueVersion);
        Assert.Equal("latest", value.Previous);
        Assert.Equal(["2.1.0", "2.0.0"], value.Bundled);
        Assert.Equal(CatalogueEditionPolicy.Pin(V200), host.GetPolicy("S-101"));
        var chart = Assert.Single(value.Datasets);
        Assert.Equal("chart", chart.DatasetId);
        Assert.Equal(V200, chart.Choice.Edition);
    }

    [Theory]
    [InlineData("match", "S101")]
    [InlineData(" Latest ", "s-101")]
    public async Task Accepts_the_shared_values_and_spec_spellings(string catalogueVersion, string spec)
    {
        var host = new FakeEditions();
        var tool = new SetCatalogueVersionTool(new StaticCapabilityAccessor<ICatalogueEditionController>(host));

        var result = await tool.InvokeAsync(new SetCatalogueVersionRequest(catalogueVersion, spec), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        Assert.Equal("S-101", value?.Spec);
        Assert.Equal(catalogueVersion.Trim().ToLowerInvariant(), value?.CatalogueVersion);
    }

    [Theory]
    [InlineData("newest", "isn't one of those; use 'latest', 'match' or a bundled version: 2.1.0, 2.0.0")]
    [InlineData("1.2.0", "S-101 1.2.0 isn't bundled; use 'latest', 'match' or a bundled version: 2.1.0, 2.0.0")]
    public async Task Refuses_a_value_naming_the_bundled_versions_newest_first(string catalogueVersion, string reason)
    {
        var host = new FakeEditions();
        var tool = new SetCatalogueVersionTool(new StaticCapabilityAccessor<ICatalogueEditionController>(host));

        var result = await tool.InvokeAsync(new SetCatalogueVersionRequest(catalogueVersion), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        var invalid = Assert.IsType<InvalidArgument>(error);
        Assert.Equal("catalogueVersion", invalid.Parameter);
        Assert.Contains(reason, invalid.Reason, StringComparison.Ordinal);
        Assert.Equal(0, host.SetCount);
    }

    [Fact]
    public async Task Refuses_a_product_bundled_at_one_edition()
    {
        var host = new FakeEditions();
        var tool = new SetCatalogueVersionTool(new StaticCapabilityAccessor<ICatalogueEditionController>(host));

        var result = await tool.InvokeAsync(new SetCatalogueVersionRequest("latest", "S-102"), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        var invalid = Assert.IsType<InvalidArgument>(error);
        Assert.Equal("spec", invalid.Parameter);
        Assert.Contains("'S-101' is bundled at several", invalid.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_host_not_ready_before_the_controller_attaches()
    {
        var tool = new SetCatalogueVersionTool(new NullAccessor());

        var result = await tool.InvokeAsync(new SetCatalogueVersionRequest("latest"), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        Assert.IsType<HostNotReady>(error);
    }

    private sealed class NullAccessor : ICapabilityAccessor<ICatalogueEditionController>
    {
        public ICatalogueEditionController? Current => null;
    }

    private sealed class FakeEditions : ICatalogueEditionController
    {
        private CatalogueEditionPolicy _policy;

        public int SetCount { get; private set; }

        public IReadOnlyList<string> VersionedProducts { get; } = ["S-101"];

        public IReadOnlyList<SpecVersion> GetBundledVersions(string product) => product == "S-101" ? [V200, V210] : [];

        public CatalogueEditionPolicy GetPolicy(string product) => _policy;

        public Task<IReadOnlyList<CatalogueEditionInUse>> SetPolicyAsync(
            string product, CatalogueEditionPolicy policy, CancellationToken cancellationToken = default)
        {
            SetCount++;
            _policy = policy;
            var choice = CatalogueEditionChoice.Resolve(policy, [V200, V210], V210);
            return Task.FromResult<IReadOnlyList<CatalogueEditionInUse>>([new CatalogueEditionInUse("chart", choice)]);
        }
    }
}
