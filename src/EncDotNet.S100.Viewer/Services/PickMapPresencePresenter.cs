using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Fills Object information's "Shown in" chips and "Other maps" rows while
/// the map is split (split map design note D11, #1733). The report itself is
/// at the picked map's time; each Other maps row gives another map's time
/// and, for a time-varying value, the value then (step 3 §2.8). The picked map is the one the pick names
/// (<see cref="PickReportViewModel.PickedMap"/>, #1763), which need not be
/// active: an MCP <c>pick_features</c> with <c>select</c> and a <c>map</c>
/// doesn't activate it. A pick that names no map is reported at the map
/// active when it was made.
/// </summary>
internal sealed class PickMapPresencePresenter : IDisposable
{
    private readonly PickReportViewModel _report;
    private readonly MapSplitServices _split;
    private readonly ITimeFormatProvider _timeFormat;
    private readonly Action<string> _selectDataset;
    private readonly Action<Action> _dispatch;
    private IMapViewCapabilities? _pickedView;
    private bool _disposed;

    /// <param name="report">Object information.</param>
    /// <param name="split">The maps and panes.</param>
    /// <param name="timeFormat">The Local/UTC setting, for the other maps' times.</param>
    /// <param name="selectDataset">Selects a dataset row in Datasets, by its session id (a hidden chip's click).</param>
    /// <param name="dispatch">
    /// Runs an update on the UI thread. A map's session can change what it
    /// draws on any thread (<see cref="PickPresence.Changed"/>).
    /// </param>
    public PickMapPresencePresenter(
        PickReportViewModel report,
        MapSplitServices split,
        ITimeFormatProvider timeFormat,
        Action<string> selectDataset,
        Action<Action> dispatch)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(timeFormat);
        ArgumentNullException.ThrowIfNull(selectDataset);
        ArgumentNullException.ThrowIfNull(dispatch);
        _dispatch = dispatch;
        _report = report;
        _split = split;
        _timeFormat = timeFormat;
        _selectDataset = selectDataset;

        _report.PropertyChanged += OnReportChanged;
        _split.Split.LayoutChanged += OnChanged;
        _timeFormat.TimeFormatChanged += OnTimeFormatChanged;
        // A dataset shown or hidden in a pane changes the chips without a new pick.
        _split.Picks.Changed += OnPresenceChanged;
        Update();
    }

    private void OnReportChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PickReportViewModel.Location) or nameof(PickReportViewModel.PickedMap):
                // A new pick: the map it names, else the active map.
                _pickedView = PickedView();
                Update();
                break;
            case nameof(PickReportViewModel.SelectedHit) or nameof(PickReportViewModel.HasPick):
                Update();
                break;
        }
    }

    private IMapViewCapabilities? PickedView() =>
        _report.PickedMap is { } map && _split.Views.Find(map.Value) is { } view
            ? view
            : _split.Views.Active;

    private void OnChanged(object? sender, EventArgs e) => Update();

    private void OnTimeFormatChanged(TimeFormat format) => Update();

    private void OnPresenceChanged(object? sender, EventArgs e) => _dispatch(Update);

    /// <summary>Recomputes the chips and rows from the current pick and panes.</summary>
    public void Update()
    {
        if (_disposed)
            return;
        var panes = _split.Split.Panes;
        if (!_split.Split.IsSplit || !_report.HasPick || _report.SelectedHit is not { } hit)
        {
            _report.SetMapPresence([], []);
            return;
        }

        var chips = new List<PickShownInChip>(panes.Count);
        foreach (var pane in panes)
        {
            var shown = PickPresence.Draws(pane.View, hit);
            var format = shown ? Strings.SplitMap_ShownInFormat : Strings.SplitMap_HiddenInFormat;
            var command = !shown && hit.DatasetId is { Length: > 0 } datasetId
                ? new RelayCommand(() => _selectDataset(datasetId))
                : null;
            chips.Add(new PickShownInChip(
                string.Format(CultureInfo.CurrentCulture, format, pane.Label),
                shown,
                $"PickReport.ShownIn.{pane.Id.Value}",
                command));
        }

        // Other maps at a time other than the picked map's, with the value
        // at that map's time (step 3 §2.8). With times linked at no offset
        // there are none.
        var picked = _pickedView is { } view && panes.Any(p => ReferenceEquals(p.View, view))
            ? view
            : _split.Views.Active;
        var pickedTime = picked?.DatasetSession.GetTimeSnapshot().Current;
        var rows = new List<PickOtherMapRow>();
        foreach (var pane in panes)
        {
            if (ReferenceEquals(pane.View, picked)
                || pane.View.DatasetSession.GetTimeSnapshot().Current is not { } time
                || time == pickedTime)
            {
                continue;
            }
            var clock = TimeFormatting.FormatClock(time, _timeFormat.Current);
            var text = ValueAt(pane.View, hit, time) is { } value
                ? string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_OtherMapValueFormat, pane.Label, clock, value)
                : string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_OtherMapAtFormat, pane.Label, clock);
            rows.Add(new PickOtherMapRow(text, $"PickReport.OtherMaps.{pane.Id.Value}"));
        }

        _report.SetMapPresence(chips, rows);
    }

    // The attributes whose value changes with time and is worth a row: the
    // water level (S-104 §10.2) and the current (S-111 §10.2).
    private static readonly string[] TimeVaryingCodes = ["waterLevelHeight", "surfaceCurrentSpeed", "surfaceCurrentDirection"];

    private const string StationFeatureRefPrefix = "station:";

    /// <summary>
    /// The picked feature's value in <paramref name="view"/> at its
    /// <paramref name="time"/> (D11): whether a warning is in force there,
    /// "No data" when the dataset has no sample then, or the water level or
    /// current sampled from the same processor at that time (coverage picks
    /// are stateless, step 3 slice 0b). <see langword="null"/> when the
    /// feature has no time-varying value, or the map doesn't draw its dataset.
    /// </summary>
    private string? ValueAt(IMapViewCapabilities view, PickHit hit, DateTime time)
    {
        var presence = PickPresence.Judge(view, hit);
        if (presence == PickPresenceKind.DatasetHidden)
            return null;
        if (hit.NavigationalWarning is not null || NavigationalWarningsService.IsWarningProduct(hit.ProductSpec))
            return presence == PickPresenceKind.NotInForce ? Strings.SplitMap_NotInForce : Strings.SplitMap_InForce;
        if (presence == PickPresenceKind.NoData)
            return Strings.SplitMap_NoData;
        if (hit.OwningProcessor is not { } processor || hit.FeatureRef is not { Length: > 0 } featureRef
            || !hit.Attributes.Any(a => TimeVaryingCodes.Contains(a.Code)))
        {
            return null;
        }

        FeatureInfo? info;
        try
        {
            // A station answers at the sample nearest the time; a grid cell is
            // sampled again at the pick's location, and must be the same cell.
            info = featureRef.StartsWith(StationFeatureRefPrefix, StringComparison.Ordinal)
                ? processor.GetFeatureInfo(featureRef, time)
                : _report.Location is { } at
                    && processor.GetCoverageInfo(at.Latitude, at.Longitude, time) is { } sampled
                    && string.Equals(sampled.FeatureRef, featureRef, StringComparison.Ordinal)
                    ? sampled
                    : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A grid that can't be read leaves the row with its time only.
            return null;
        }

        if (info is null)
            return null;
        var values = TimeVaryingCodes
            .Select(code => info.Attributes.FirstOrDefault(a => a.Code == code))
            .Select(a => a?.ValueText is { } text ? LocalizedText.Of(text) : a?.DisplayValue)
            .Where(v => v is { Length: > 0 })
            .ToList();
        return values.Count == 0 ? null : string.Join(" ", values);
    }

    /// <summary>Unsubscribes. Idempotent.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _report.PropertyChanged -= OnReportChanged;
        _split.Split.LayoutChanged -= OnChanged;
        _timeFormat.TimeFormatChanged -= OnTimeFormatChanged;
        _split.Picks.Changed -= OnPresenceChanged;
    }
}
