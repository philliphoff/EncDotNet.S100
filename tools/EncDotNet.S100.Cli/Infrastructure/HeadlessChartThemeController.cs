using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Themes;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// <c>s100 mcp serve</c>'s <see cref="IChartThemeController"/>, behind
/// <c>set_chart_theme</c>: switches the <see cref="ChartTheme"/> on the
/// session's <see cref="BundledDatasetProcessorFactory"/> and reopens S-101
/// and S-57 datasets in the <see cref="HeadlessMutableCatalog"/>, keeping
/// their ids, so the next render draws them with the new theme.
/// </summary>
internal sealed class HeadlessChartThemeController : IChartThemeController
{
    private readonly BundledDatasetProcessorFactory _processors;
    private readonly HeadlessMutableCatalog _catalog;

    /// <summary>Creates the controller.</summary>
    /// <param name="processors">The session's processor factory.</param>
    /// <param name="catalog">The session's datasets.</param>
    public HeadlessChartThemeController(BundledDatasetProcessorFactory processors, HeadlessMutableCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(processors);
        ArgumentNullException.ThrowIfNull(catalog);
        _processors = processors;
        _catalog = catalog;
    }

    /// <inheritdoc />
    public ChartTheme CurrentTheme => _processors.ChartTheme;

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> SetThemeAsync(ChartTheme theme, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        static bool IsThemed(IDatasetProcessor processor) =>
            SpecName.TryNormalize(processor.Spec.Name, out var spec)
            && (ChartThemeOverlay.SupportsTheme(spec) || string.Equals(spec, "S-57", StringComparison.Ordinal));

        // Setting the active theme reopens nothing: report the open S-101 / S-57 charts as drawn now.
        var datasets = _processors.SetChartTheme(theme)
            ? _catalog.Reopen(IsThemed)
            : _catalog.ProcessorsWhere(IsThemed);

        IReadOnlyList<string> ids = [.. datasets.Select(d => d.Id.Value)];
        return Task.FromResult(ids);
    }
}
