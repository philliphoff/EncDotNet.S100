using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Decides which S-124 warning parts each map draws at its own time (#993,
/// split map step 3 §2.2) and hides the rest through each open map's
/// <see cref="DatasetEntry.HiddenFeaturesIn"/> (or
/// <see cref="DatasetEntry.HiddenFeatures"/> while no map is open), so the map, the
/// Navigational warnings panel, the Warning card, MCP and route findings
/// agree on one status (<see cref="NavigationalWarningSet"/>).
/// </summary>
/// <remarks>
/// <para>
/// S-98 Edition 2.0.0 §12.12: an ended or cancelled warning is never drawn
/// (§12.12.3); one not yet in force is drawn from its publication time only
/// when <see cref="ShowNotYetInForce"/> is on (§12.12.2 Example 1). See
/// <see cref="NavigationalWarningSet.IsDrawnAt"/>.
/// </para>
/// <para>
/// Only a warning the mariner classifies On chart (the default) is drawn by
/// those rules; Off chart and Information warnings aren't drawn, and neither
/// are their affected areas and texts (S-98 §12.12.2; #996). They stay listed.
/// </para>
/// <para>
/// Above those rules sits the Display controls' Navigational warnings switch
/// (<see cref="ShowNavigationalWarnings"/>; S-98 §6.1.1, §12.12.2; #995): off
/// draws no warning at all, not even the open card's, and hides a warning's
/// pick highlight (<see cref="IsHighlightHidden"/>).
/// </para>
/// <para>
/// The warning on the open Warning card stays drawn whatever its status, so
/// Zoom to and the pick highlight have something to show, until the card
/// closes (<see cref="SetOpenWarning"/>).
/// </para>
/// <para>
/// The parts are judged again in a map when its view time moves, and in every
/// map when the warnings change, a setting changes, the open card changes,
/// and once a minute so a live view picks up a warning starting or ending. A
/// map that opens is judged at its seeded time before its session catches up.
/// Only datasets whose hidden parts change re-render, and only in that map.
/// </para>
/// </remarks>
internal sealed class NavigationalWarningDrawingService : INotifyPropertyChanged, IDisposable
{
    private readonly NavigationalWarningsService _warnings;
    private readonly MapTimes _times;
    private readonly ViewerSettings? _settings;
    private readonly Action<Action> _dispatch;
    private readonly ITimer? _clock;
    private readonly EcdisDisplayState _display;
    private (string DatasetId, string FeatureRef, MapViewId? Map)? _open;
    private bool _showNotYetInForce;

    /// <param name="warnings">The loaded warnings and their set.</param>
    /// <param name="times">Each map's time, and the maps.</param>
    /// <param name="settings">Where <see cref="ShowNotYetInForce"/> is kept; <see langword="null"/> keeps it in memory.</param>
    /// <param name="loader">The loader, asked to hide parts before a dataset's first render; <see langword="null"/> skips that.</param>
    /// <param name="time">The clock for the once-a-minute check; <see langword="null"/> for none.</param>
    /// <param name="dispatch">Runs the minute check on the UI thread.</param>
    /// <param name="display">Where the Navigational warnings switch lives.</param>
    public NavigationalWarningDrawingService(
        NavigationalWarningsService warnings,
        MapTimes times,
        ViewerSettings? settings,
        IDatasetLoaderService? loader,
        TimeProvider? time,
        Action<Action> dispatch,
        EcdisDisplayState display)
    {
        ArgumentNullException.ThrowIfNull(warnings);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(display);
        _warnings = warnings;
        _times = times;
        _settings = settings;
        _dispatch = dispatch;
        _showNotYetInForce = settings?.ShowWarningsNotYetInForce ?? false;
        _display = display;
        _display.NavigationalWarningsChanged += OnShowNavigationalWarningsChanged;
        _warnings.Changed += (_, _) => Apply();
        _times.TimeChanged += OnTimeChanged;
        _times.Range.RangeChanged += Apply;
        _times.Views.ViewSeeding += OnViewSeeding;
        loader?.SetHiddenFeaturesOnLoad(HiddenOnLoad);
        if (time is not null)
            _clock = time.CreateTimer(_ => _dispatch(Apply), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Apply();
    }

    /// <summary>
    /// Whether warnings not yet in force are drawn too, from their
    /// publication time ("Show warnings not yet in force"; off by default,
    /// kept across restarts).
    /// </summary>
    public bool ShowNotYetInForce
    {
        get => _showNotYetInForce;
        set
        {
            if (_showNotYetInForce == value)
                return;
            _showNotYetInForce = value;
            if (_settings is not null)
            {
                _settings.ShowWarningsNotYetInForce = value;
                _settings.Save();
            }
            Apply(force: true);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowNotYetInForce)));
            ShowNotYetInForceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The Display controls' Navigational warnings switch (on by default,
    /// kept across restarts with the display settings): off, the map draws no
    /// S-124 warning, whatever its status or open card say (#995). The panel,
    /// the cards and route findings don't depend on it.
    /// </summary>
    public bool ShowNavigationalWarnings
    {
        get => _display.ShowNavigationalWarnings;
        set => _display.SetShowNavigationalWarnings(value);
    }

    private void OnShowNavigationalWarningsChanged()
    {
        Apply(force: true);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowNavigationalWarnings)));
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after <see cref="ShowNotYetInForce"/> changes.</summary>
    public event EventHandler? ShowNotYetInForceChanged;

    /// <summary>Raised after the drawn parts, <see cref="ShowNotYetInForce"/> or <see cref="ShowNavigationalWarnings"/> change.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Keeps the part on the open Warning card drawn, or ends that with
    /// <see langword="null"/>s when the card closes. The card belongs to the
    /// map it was picked in: only that map draws the part for it, so another
    /// pane at a time the part isn't in force still ghosts the pick (split
    /// map design note D10, step 3 §2.8).
    /// </summary>
    /// <param name="datasetId">The card's dataset id (<see cref="NavigationalWarningEntry.DatasetId"/>).</param>
    /// <param name="featureRef">The card's part.</param>
    /// <param name="map">The map the card was picked in; <see langword="null"/> for every map (a card opened from no map).</param>
    public void SetOpenWarning(string? datasetId, string? featureRef, MapViewId? map)
    {
        (string, string, MapViewId?)? open = datasetId is null || featureRef is null ? null : (datasetId, featureRef, map);
        if (_open == open)
            return;
        _open = open;
        Apply();
    }

    /// <summary>
    /// Follows Object Information's open Warning card
    /// (<see cref="ObjectInformationSelection.OpenWarning"/>), which stays
    /// drawn while it is open.
    /// </summary>
    /// <param name="selection">What Object Information shows.</param>
    public void Follow(ObjectInformationSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        void Update() => SetOpenWarning(selection.OpenWarning?.DatasetFileName, selection.OpenWarning?.FeatureRef, selection.OpenWarningMap);
        selection.OpenWarningChanged += (_, _) => Update();
        Update();
    }

    /// <summary>
    /// The time map <paramref name="map"/> draws warnings at: its view time.
    /// The Navigational warnings panel asks for the active map, a Warning card
    /// for the map it was picked in.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The time.</returns>
    public DateTimeOffset DrawTime(MapViewId? map) => _times.CurrentOf(map);

    /// <summary>Whether map <paramref name="map"/> draws <paramref name="entry"/> at its <see cref="DrawTime"/>.</summary>
    /// <param name="entry">The warning part.</param>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns><see langword="true"/> when that map draws it.</returns>
    public bool IsDrawn(NavigationalWarningEntry entry, MapViewId? map)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return IsDrawnAt(entry, DrawTime(map), map ?? _times.ActiveMap);
    }

    /// <summary>
    /// Whether map <paramref name="map"/> draws <paramref name="entry"/>
    /// because its card is open, though it wouldn't otherwise.
    /// </summary>
    /// <param name="entry">The warning part.</param>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns><see langword="true"/> when the open card alone draws it there.</returns>
    public bool IsDrawnForCard(NavigationalWarningEntry entry, MapViewId? map)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return ShowNavigationalWarnings && IsOpen(entry, map ?? _times.ActiveMap) && !IsDrawnByRules(entry, DrawTime(map));
    }

    /// <summary>
    /// Whether the map leaves out <paramref name="hit"/>'s pick highlight: it
    /// is an S-124 feature and <see cref="ShowNavigationalWarnings"/> is off.
    /// </summary>
    public bool IsHighlightHidden(PickHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return !ShowNavigationalWarnings
            && (hit.NavigationalWarning is not null || NavigationalWarningsService.IsWarningProduct(hit.ProductSpec));
    }

    /// <summary>Judges every part again in every map and hides those not drawn.</summary>
    public void Apply() => Apply(force: false);

    private void Apply(bool force) => Apply(Targets(map: null, everyMap: true), force);

    // One map's time moved (null: the time while no map is open).
    private void OnTimeChanged(object? sender, MapViewId? map) =>
        Apply(Targets(map, everyMap: false), force: false);

    // A map opening takes its parts from its own (seeded) time before its
    // session catches up.
    private void OnViewSeeding(object? sender, IMapViewCapabilities view) =>
        Apply(Targets(view.Id, everyMap: false), force: false);

    // Every open map, or the one named; with no map open, the value every
    // map starts from (null).
    private IReadOnlyList<MapViewId?> Targets(MapViewId? map, bool everyMap)
    {
        var open = _times.Views.All.Select(view => (MapViewId?)view.Id).ToList();
        if (map is not null && !open.Contains(map))
            open.Add(map); // a map being seeded isn't in the list yet
        if (open.Count == 0)
            return [null];
        return everyMap ? open : map is null ? [] : [map];
    }

    private void Apply(IReadOnlyList<MapViewId?> maps, bool force)
    {
        var changed = force;
        foreach (var map in maps)
        {
            var time = DrawTime(map);
            foreach (var group in _warnings.Warnings.GroupBy(w => w.Dataset))
            {
                var hidden = group.Where(w => !IsDrawnAt(w, time, map)).Select(w => w.FeatureRef).ToHashSet(StringComparer.Ordinal);
                var before = map is { } id ? group.Key.HiddenFeaturesIn(id) : group.Key.HiddenFeatures;
                changed |= !(before is null ? hidden.Count == 0 : before.SetEquals(hidden));
                if (map is { } one)
                    group.Key.SetHiddenFeaturesIn(one, hidden);
                else
                    group.Key.HiddenFeatures = hidden;
            }
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    // The map is the one drawing (null while no map is open).
    private bool IsDrawnAt(NavigationalWarningEntry entry, DateTimeOffset time, MapViewId? map) =>
        ShowNavigationalWarnings && (IsOpen(entry, map) || IsDrawnByRules(entry, time));

    // On chart and drawn by the in-force rules (#993, #996).
    private bool IsDrawnByRules(NavigationalWarningEntry entry, DateTimeOffset time) =>
        _warnings.ClassificationOf(entry) == NavigationalWarningClassification.OnChart
        && _warnings.Set.IsDrawnAt(entry.Warning, time, _showNotYetInForce);

    // The open card keeps its part drawn in the map it was picked in (every
    // map when it names none, or while no map is open).
    private bool IsOpen(NavigationalWarningEntry entry, MapViewId? map) =>
        _open is { } open
        && (open.Map is null || map is null || open.Map == map)
        && string.Equals(open.DatasetId, entry.DatasetId, StringComparison.Ordinal)
        && string.Equals(open.FeatureRef, entry.FeatureRef, StringComparison.Ordinal);

    // Before a dataset's first render, so a warning not in force never
    // flashes up. Judged against the warnings already loaded; the refresh
    // after the load judges every dataset with this one included.
    private IReadOnlySet<string>? HiddenOnLoad(DatasetEntry entry, IDatasetProcessor processor, MapViewId? map)
    {
        if (!NavigationalWarningsService.IsWarningProduct(processor.Spec.Name))
            return null;
        IReadOnlyList<NavigationalWarningFeature> parts;
        try
        {
            parts = processor.GetNavigationalWarnings();
        }
        catch (Exception)
        {
            return null;
        }
        var time = DrawTime(map);
        var show = ShowNavigationalWarnings;
        return parts
            .Where(p => !show
                || _warnings.ClassificationOf(p.Warning, entry.DisplayName, p.FeatureRef) != NavigationalWarningClassification.OnChart
                || !_warnings.Set.IsDrawnAt(p.Warning, time, _showNotYetInForce))
            .Select(p => p.FeatureRef)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _display.NavigationalWarningsChanged -= OnShowNavigationalWarningsChanged;
        _times.TimeChanged -= OnTimeChanged;
        _times.Range.RangeChanged -= Apply;
        _times.Views.ViewSeeding -= OnViewSeeding;
        _clock?.Dispose();
    }
}
