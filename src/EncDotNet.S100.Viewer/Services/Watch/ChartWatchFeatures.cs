using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// The loaded charts' watch features (<see cref="ChartWatchFeatureSource"/>):
/// one source per set of loaded datasets, built again when the set changes,
/// so each is read once however often it is asked.
/// </summary>
internal sealed class ChartWatchFeatures
{
    private readonly IDatasetCatalog _catalog;
    private readonly Lock _lock = new();
    private (IReadOnlyList<LoadedDataset> Datasets, ChartWatchFeatureSource Source)? _cached;

    /// <summary>Creates the service over a catalog.</summary>
    /// <param name="catalog">The loaded datasets.</param>
    public ChartWatchFeatures(IDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>The watch features of the datasets loaded now.</summary>
    public ChartWatchFeatureSource Current
    {
        get
        {
            var datasets = _catalog.Datasets;
            lock (_lock)
            {
                if (_cached is { } cached && ReferenceEquals(cached.Datasets, datasets))
                    return cached.Source;
                var source = ChartWatchFeatureSource.FromDatasets(datasets);
                _cached = (datasets, source);
                return source;
            }
        }
    }

    /// <summary>The limits a new area starts at, from the charted water it covers.</summary>
    /// <param name="area">The new area.</param>
    public WatchLimits SuggestLimits(WatchArea area) => Current.SuggestLimits(area);

    /// <summary>
    /// An area with the reporting lines of the charted calling-in points in
    /// it added. Unnamed ones are numbered, so the operator can tell them apart.
    /// </summary>
    /// <param name="area">The area.</param>
    public WatchArea AddReportingLines(WatchArea area) => WithNames(Current.AddReportingLines(area));

    /// <summary>Names the lines that are named after their feature type: "Calling-in point 2".</summary>
    /// <param name="area">The area.</param>
    internal static WatchArea WithNames(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        if (!area.ReportingLines.Any(IsUnnamed))
            return area;
        var names = area.ReportingLines.Select(l => l.Name).ToHashSet(StringComparer.CurrentCulture);
        var lines = new List<ReportingLine>();
        foreach (var line in area.ReportingLines)
        {
            if (!IsUnnamed(line))
            {
                lines.Add(line);
                continue;
            }

            var n = 1;
            string name;
            do
            {
                name = string.Format(CultureInfo.CurrentCulture, Strings.Watch_Line_UnnamedFormat, n++);
            }
            while (!names.Add(name));
            lines.Add(new ReportingLine(line) { Name = name });
        }

        return new WatchArea(area) { ReportingLines = lines };
    }

    private static bool IsUnnamed(ReportingLine line) => line.Source is { } source && line.Name == source.FeatureType;
}
