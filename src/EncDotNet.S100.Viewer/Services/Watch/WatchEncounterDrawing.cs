using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>The pair selected in the Watch panel's Encounters tab, which the map draws both course vectors of.</summary>
internal sealed class SelectedEncounter
{
    /// <summary>The pair, or <see langword="null"/> when none is selected.</summary>
    public TargetPair? Pair { get; private set; }

    /// <summary>Raised after <see cref="Pair"/> changes, on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Selects a pair. Call it on the UI thread.</summary>
    /// <param name="pair">The pair, or <see langword="null"/> for none.</param>
    public void Select(TargetPair? pair)
    {
        if (Pair == pair)
            return;
        Pair = pair;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// The watch's close approaches as the map draws them: a ring on both vessels
/// and a labelled line between their predicted positions, grey in other
/// operators' sectors. <see cref="Provider"/> is replaced only when what's
/// drawn changes, since that redraws every vessel.
/// </summary>
internal sealed class WatchEncounterDrawing : IDisposable
{
    // About 10 m, so the noise in each second's prediction doesn't redraw the map.
    private const int PositionDecimals = 4;

    private readonly ITrafficAlertService _alerts;
    private readonly SelectedEncounter _selected;
    private readonly ITimeFormatProvider _timeFormat;
    private IReadOnlyList<Drawn> _drawn = [];

    /// <summary>Creates the drawing.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="selected">The selected pair.</param>
    /// <param name="timeFormat">The user's Local/UTC setting.</param>
    public WatchEncounterDrawing(ITrafficAlertService alerts, SelectedEncounter selected, ITimeFormatProvider timeFormat)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(timeFormat);
        _alerts = alerts;
        _selected = selected;
        _timeFormat = timeFormat;
        _alerts.Changed += OnChanged;
        _selected.Changed += OnChanged;
        _timeFormat.TimeFormatChanged += OnTimeFormatChanged;
        Update();
    }

    /// <summary>Gives each vessel's close approaches, or <see langword="null"/> when there are none.</summary>
    public VesselApproachProvider? Provider { get; private set; }

    /// <summary>Raised after <see cref="Provider"/> is replaced, on the UI thread.</summary>
    public event EventHandler? Changed;

    private void OnChanged(object? sender, EventArgs e) => Update();

    private void OnTimeFormatChanged(TimeFormat format) => Update();

    private void Update()
    {
        Drawn[] drawn = [.. _alerts.Alerts.Concat(_alerts.OtherSectorAlerts).Where(a => a.Watch is not null).Select(ToDrawn)];
        if (drawn.SequenceEqual(_drawn))
            return;
        _drawn = drawn;
        Provider = drawn.Length == 0 ? null : ToProvider(drawn);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private Drawn ToDrawn(TrafficAlert alert)
    {
        var assessment = alert.Assessment;
        return new Drawn(
            assessment.ReferenceId,
            assessment.TargetId,
            Rounded(assessment.ReferencePositionAtCpa),
            Rounded(assessment.TargetPositionAtCpa),
            VesselText.Join(
                TrafficAlertText.Distance(alert),
                TimeFormatting.FormatClock((assessment.EvaluatedAt + assessment.Tcpa).UtcDateTime, _timeFormat.Current)),
            alert.Watch is { IsMine: false },
            alert.Subject.Pair == _selected.Pair);
    }

    private static DataModel.GeoPosition Rounded(DataModel.GeoPosition position) => new(
        Math.Round(position.Latitude, PositionDecimals),
        Math.Round(position.Longitude, PositionDecimals));

    private static VesselApproachProvider ToProvider(Drawn[] drawn)
    {
        var byVessel = drawn
            .SelectMany(d => new (string Id, VesselApproach Approach)[]
            {
                (d.First.Value, new VesselApproach(d.FirstPosition, d.SecondPosition)
                {
                    LinkLabel = d.Label,
                    IsSubdued = d.IsSubdued,
                    IsSelected = d.IsSelected,
                }),
                (d.Second.Value, new VesselApproach(d.SecondPosition, d.FirstPosition)
                {
                    IsSubdued = d.IsSubdued,
                    IsSelected = d.IsSelected,
                }),
            })
            .GroupBy(v => v.Id, v => v.Approach, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, IReadOnlyList<VesselApproach> (g) => [.. g], StringComparer.Ordinal);
        return feature => byVessel.GetValueOrDefault(feature.Id) ?? [];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _alerts.Changed -= OnChanged;
        _selected.Changed -= OnChanged;
        _timeFormat.TimeFormatChanged -= OnTimeFormatChanged;
    }

    private sealed record Drawn(
        TargetId First,
        TargetId Second,
        DataModel.GeoPosition FirstPosition,
        DataModel.GeoPosition SecondPosition,
        string Label,
        bool IsSubdued,
        bool IsSelected);
}
