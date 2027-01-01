using System.Collections.Specialized;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Keeps each time-aware dataset row's layer time current (#709, handoff D2,
/// D3): what it draws at the view time, "no data · last …" with a jump to
/// its nearest data, or "drawing…" while its refresh is under way.
/// </summary>
internal sealed class LayerTimeCoordinator
{
    private readonly ActiveViewTime _time;
    private readonly DatasetsViewModel _datasets;
    private readonly TimeRefreshProgress _progress;
    private readonly ITimeFormatProvider? _format;
    private readonly TimeProvider _clock;
    private readonly Action<Action> _dispatch;
    private readonly Func<ILibraryTimeSource?>? _library;

    /// <summary>Keeps <paramref name="datasets"/>' layer times at the active map's time (D6).</summary>
    /// <param name="time">The active map's view time; a row's jump to data sets it.</param>
    /// <param name="datasets">The rows.</param>
    /// <param name="progress">Which layers are still drawing.</param>
    /// <param name="clock">What now is.</param>
    /// <param name="format">Local or UTC.</param>
    /// <param name="dispatch">Runs an update on the UI thread.</param>
    /// <param name="library">The Library, for a tile's run.</param>
    public LayerTimeCoordinator(
        ActiveViewTime time,
        DatasetsViewModel datasets,
        TimeRefreshProgress progress,
        TimeProvider clock,
        ITimeFormatProvider? format,
        Action<Action> dispatch,
        Func<ILibraryTimeSource?>? library)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(dispatch);
        _time = time;
        _datasets = datasets;
        _progress = progress;
        _clock = clock;
        _format = format;
        _dispatch = dispatch;
        _library = library;

        _time.Changed += (_, _) => Update();
        _progress.Changed += () => _dispatch(Update);
        ((INotifyCollectionChanged)_datasets.Entries).CollectionChanged += (_, _) => Update();
        if (_format is not null)
            _format.TimeFormatChanged += _ => Update();
        Update();
    }

    /// <summary>Recomputes every row's layer time.</summary>
    internal void Update()
    {
        var view = _time.Time;
        var all = _time.Range.TimedDatasets;
        var timed = all
            .Where(d => d.DatasetId is not null)
            .GroupBy(d => d.DatasetId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var format = _format?.Current ?? TimeFormat.Local;
        var zone = format == TimeFormat.Utc ? TimeZoneInfo.Utc : _clock.LocalTimeZone;
        foreach (var entry in _datasets.Entries.ToArray())
        {
            if (view is { } at && timed.TryGetValue(entry.Id.Value, out var dataset))
            {
                // The Library knows the run of a tile it loaded (#720); resolved
                // only once a layer needs it, so startup stays as it was.
                var run = ForecastRunNames.RunOf(dataset, _library?.Invoke()?.Entries);
                LayerTime Describe() =>
                    LayerTimes.Describe(dataset, at, _progress.IsDatasetDrawing(entry.Id.Value), format, zone, run, all, _clock.GetUtcNow().UtcDateTime);
                entry.SetLayerTime(Describe() with { EnglishText = Strings.InEnglish(() => Describe().Text) }, _time.SetTime);
            }
            else
            {
                entry.SetLayerTime(null, null);
            }
        }
    }
}
