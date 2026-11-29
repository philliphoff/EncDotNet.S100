using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// How a map shows a picked feature (split map design note D10, step 3
/// §2.8): drawn, or why not.
/// </summary>
internal enum PickPresenceKind
{
    /// <summary>The map draws the feature.</summary>
    Drawn,

    /// <summary>The map doesn't draw the feature's dataset: it's hidden or inactive there (step 2).</summary>
    DatasetHidden,

    /// <summary>The feature, an S-124 warning part, isn't in force at the map's time (step 3).</summary>
    NotInForce,

    /// <summary>The feature's dataset has no sample at the map's time, so it hides there (step 3).</summary>
    NoData,
}

/// <summary>
/// Which maps of a split draw a picked feature (split map design note D10,
/// D11, architecture §2.4): a map draws it when its own dataset session holds
/// the feature's dataset, active and visible there (split map step 2 §2.6),
/// and draws the feature at its own time (step 3 §2.8). A map that doesn't,
/// while another map does, shows the pick as a ghost with the reason.
/// </summary>
/// <remarks>
/// Each map's session carries its own time and its own S-124 hidden parts
/// (step 3 slice 2), so the answer is read from the session alone. Date
/// dependent S-101 features aren't judged by time (step 3 Q5).
/// </remarks>
internal sealed class PickPresence : IDisposable
{
    private readonly MapViews _views;
    private readonly ITimeFormatProvider _timeFormat;
    private readonly HashSet<IMapViewCapabilities> _watched = [];

    /// <param name="views">Every map.</param>
    /// <param name="timeFormat">The Local/UTC setting, for the time in a ghost's tag.</param>
    public PickPresence(MapViews views, ITimeFormatProvider timeFormat)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(timeFormat);
        _views = views;
        _timeFormat = timeFormat;
        _views.ViewAdded += OnViewAdded;
        _views.ViewRemoved += OnViewRemoved;
        _timeFormat.TimeFormatChanged += OnTimeFormatChanged;
        foreach (var view in _views.All)
            Watch(view);
    }

    /// <summary>
    /// Raised when a map's session changes what it draws or its time, so
    /// <see cref="Judge(IMapViewCapabilities, string?, string?)"/> and
    /// <see cref="GhostReason"/> may answer differently. It can be raised off
    /// the UI thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Stops watching the maps' sessions.</summary>
    public void Dispose()
    {
        _views.ViewAdded -= OnViewAdded;
        _views.ViewRemoved -= OnViewRemoved;
        _timeFormat.TimeFormatChanged -= OnTimeFormatChanged;
        foreach (var view in _watched)
            Unwatch(view);
        _watched.Clear();
    }

    private void OnViewAdded(object? sender, IMapViewCapabilities view) => Watch(view);

    private void OnViewRemoved(object? sender, IMapViewCapabilities view)
    {
        if (_watched.Remove(view))
            Unwatch(view);
        // The ghost compares against the other maps, so it can change too.
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Watch(IMapViewCapabilities view)
    {
        if (!_watched.Add(view))
            return;
        view.DatasetSession.LayersChanged += OnLayersChanged;
        view.DatasetSession.CurrentTimeChanged += OnCurrentTimeChanged;
    }

    private void Unwatch(IMapViewCapabilities view)
    {
        view.DatasetSession.LayersChanged -= OnLayersChanged;
        view.DatasetSession.CurrentTimeChanged -= OnCurrentTimeChanged;
    }

    private void OnLayersChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    // A scrub moves the ghost before the re-render lands (step 3 §2.8).
    private void OnCurrentTimeChanged(object? sender, EncDotNet.S100.Renderers.Mapsui.MapSessionCurrentTimeEventArgs e) =>
        Changed?.Invoke(this, EventArgs.Empty);

    private void OnTimeFormatChanged(TimeFormat format) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Whether <paramref name="view"/> draws <paramref name="hit"/>'s feature:
    /// <see cref="Judge(IMapViewCapabilities, PickHit)"/> says
    /// <see cref="PickPresenceKind.Drawn"/>.
    /// </summary>
    /// <param name="view">A map.</param>
    /// <param name="hit">The picked feature.</param>
    /// <returns>True when the map draws it.</returns>
    public static bool Draws(IMapViewCapabilities view, PickHit hit) => Judge(view, hit) == PickPresenceKind.Drawn;

    /// <summary>How <paramref name="view"/> shows <paramref name="hit"/>'s feature.</summary>
    /// <param name="view">A map.</param>
    /// <param name="hit">The picked feature.</param>
    /// <returns>Drawn, or why not.</returns>
    public static PickPresenceKind Judge(IMapViewCapabilities view, PickHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return Judge(view, hit.DatasetId, hit.FeatureRef);
    }

    /// <summary>
    /// How <paramref name="view"/> shows a feature. Its session must hold the
    /// dataset, active and visible (else <see cref="PickPresenceKind.DatasetHidden"/>);
    /// the feature mustn't be one of the dataset's hidden features there,
    /// which are the S-124 parts not in force at the map's time (else
    /// <see cref="PickPresenceKind.NotInForce"/>); and a dataset with time
    /// steps must draw a sample at the map's time (else
    /// <see cref="PickPresenceKind.NoData"/>). A feature with no dataset
    /// (an overlay source such as own ship) is drawn by every map.
    /// </summary>
    /// <param name="view">A map.</param>
    /// <param name="datasetId">The feature's dataset id, or <see langword="null"/> for an overlay feature.</param>
    /// <param name="featureRef">The feature's id in its dataset, or <see langword="null"/>.</param>
    /// <returns>Drawn, or why not.</returns>
    public static PickPresenceKind Judge(IMapViewCapabilities view, string? datasetId, string? featureRef)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (datasetId is not { Length: > 0 } id)
            return PickPresenceKind.Drawn;
        var session = view.DatasetSession;
        if (session.GetDataset(new MapDatasetId(id)) is not { Dataset: { IsActive: true, IsVisible: true } dataset })
            return PickPresenceKind.DatasetHidden;
        if (featureRef is { Length: > 0 } feature && dataset.HiddenFeatures?.Contains(feature) == true)
            return PickPresenceKind.NotInForce;

        var time = session.GetTimeSnapshot();
        if (time.Current is { } current
            && time.Datasets.FirstOrDefault(d => string.Equals(d.DatasetId, id, StringComparison.Ordinal)) is { Samples.Count: > 0 } timed
            && timed.DrawnSampleAt(current, time.Datasets) is null)
        {
            return PickPresenceKind.NoData;
        }

        return PickPresenceKind.Drawn;
    }

    /// <summary>
    /// The reason <paramref name="view"/> shows <paramref name="hit"/> as a
    /// ghost, or <see langword="null"/> when it shows the pick as usual:
    /// it draws the feature, or no map does (so there is nothing to compare).
    /// </summary>
    /// <param name="view">A map.</param>
    /// <param name="hit">The picked feature.</param>
    /// <returns>The ghost's tag text, such as "S-57 hidden in this map" or "Not in force at 08:06", or <see langword="null"/>.</returns>
    public string? GhostReason(IMapViewCapabilities view, PickHit hit)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(hit);
        var kind = Judge(view, hit);
        if (kind == PickPresenceKind.Drawn || !_views.All.Any(other => !ReferenceEquals(other, view) && Draws(other, hit)))
            return null;
        if (kind is PickPresenceKind.NotInForce or PickPresenceKind.NoData
            && view.DatasetSession.GetTimeSnapshot().Current is { } time)
        {
            var format = kind == PickPresenceKind.NotInForce
                ? Strings.SplitMap_GhostNotInForceFormat
                : Strings.SplitMap_GhostNoDataFormat;
            return string.Format(CultureInfo.CurrentCulture, format, TimeFormatting.FormatClock(time, _timeFormat.Current));
        }

        var what = hit.ProductSpec is { Length: > 0 } spec ? spec : hit.DatasetFileName ?? hit.DatasetId;
        return string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_GhostHiddenFormat, what);
    }
}
