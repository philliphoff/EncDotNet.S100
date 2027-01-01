using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Keeps the vessels on the map drawn as the user's vessel settings and the
/// selected vessel ask for: the course vectors of own ship and of the loaded
/// AIS layer, the layer's past tracks, the halos and labels of tagged
/// vessels, and the close approaches in the watch areas. A change redraws both at once.
/// </summary>
internal sealed class VesselPortrayalLink : ISourceHostExtension, IDisposable
{
    private readonly VesselTrafficState _traffic;
    private readonly SelectedVessel _selected;
    private readonly TimeProvider _time;
    private readonly PortrayedDynamicFeatureRenderer? _ownShipRenderer;
    private readonly OwnShipSource? _ownShip;
    private readonly VesselTagState? _tags;
    private readonly WatchEncounterDrawing? _encounters;
    private readonly FleetState? _fleets;
    private readonly Lock _gate = new();
    private readonly List<DynamicSourceProcessor> _layers = [];
    private VesselPortrayalOptions _options;
    private VesselMarkProvider? _marks;
    private Func<DynamicFeature, bool>? _emphasize;
    private IReadOnlySet<string>? _extraTrackFeatureIds;

    /// <summary>Creates the link and draws own ship as the settings ask for.</summary>
    /// <param name="traffic">The user's vessel settings.</param>
    /// <param name="selected">The selected vessel.</param>
    /// <param name="time">The clock vessels' ages are taken at.</param>
    /// <param name="ownShipRenderer">What draws own ship, or <see langword="null"/> when nothing does.</param>
    /// <param name="ownShip">The own ship layer.</param>
    /// <param name="tags">The tags on vessels, which the map marks; none without them.</param>
    /// <param name="encounters">The close approaches in the watch areas; none without them.</param>
    /// <param name="fleets">Managed fleets, for fleet marks, dimming, and extra past tracks; none without them.</param>
    public VesselPortrayalLink(
        VesselTrafficState traffic,
        SelectedVessel selected,
        TimeProvider time,
        PortrayedDynamicFeatureRenderer? ownShipRenderer = null,
        OwnShipSource? ownShip = null,
        VesselTagState? tags = null,
        WatchEncounterDrawing? encounters = null,
        FleetState? fleets = null)
    {
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(time);
        _traffic = traffic;
        _selected = selected;
        _time = time;
        _ownShipRenderer = ownShipRenderer;
        _ownShip = ownShip;
        _tags = tags;
        _encounters = encounters;
        _fleets = fleets;
        RebuildMarkAndFleetOptions();
        _options = ToOptions();
        DrawOwnShip(_options);
        _traffic.Changed += OnChanged;
        _selected.Changed += OnChanged;
        if (_tags is not null)
            _tags.Changed += OnMarksOrFleetsChanged;
        if (_encounters is not null)
            _encounters.Changed += OnChanged;
        if (_fleets is not null)
            _fleets.Changed += OnMarksOrFleetsChanged;
    }

    /// <inheritdoc />
    public string SourceId => AisSource.Id;

    /// <inheritdoc />
    public IDisposable? Attach(DatasetEntry entry, IDatasetProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        return processor is DynamicSourceProcessor layer ? Attach(layer) : null;
    }

    /// <summary>Draws <paramref name="layer"/> as the settings ask for until the result is disposed.</summary>
    /// <param name="layer">The loaded AIS layer.</param>
    internal IDisposable Attach(DynamicSourceProcessor layer)
    {
        VesselPortrayal portrayal;
        lock (_gate)
        {
            _layers.Add(layer);
            portrayal = VesselPortrayal.Ais.With(_options);
        }

        layer.Portrayal = portrayal;
        return new Attachment(this, layer);
    }

    // A new provider reads the new tags/fleets, and redraws every vessel.
    private void OnMarksOrFleetsChanged(object? sender, EventArgs e)
    {
        RebuildMarkAndFleetOptions();
        OnChanged(sender, e);
    }

    private void RebuildMarkAndFleetOptions()
    {
        _marks = _tags is not null || _fleets is not null
            ? FleetState.CreateCompositeMarkProvider(_tags?.Current, _fleets, _time)
            : null;

        if (_fleets is { IsFleetScopeActive: true } fleets)
        {
            if (fleets.DimOtherTraffic)
            {
                var activeMmsis = fleets.GetActiveScopeBoundMmsis();
                _emphasize = feature =>
                    feature.Attributes.TryGetValue(AisTargetAttributes.Mmsi, out var value)
                    && value is uint mmsi
                    && activeMmsis.Contains(mmsi);
            }
            else
            {
                _emphasize = null;
            }

            var trackIds = fleets.GetActiveTrackFeatureIds();
            _extraTrackFeatureIds = trackIds.Count > 0 ? trackIds : null;
        }
        else
        {
            _emphasize = null;
            _extraTrackFeatureIds = null;
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        var options = ToOptions();
        DynamicSourceProcessor[] layers;
        VesselPortrayalOptions previous;
        lock (_gate)
        {
            // Most settings, such as the limits, don't change how vessels are drawn.
            if (options == _options)
                return;
            previous = _options;
            _options = options;
            layers = [.. _layers];
        }

        if (previous.CourseVectorLength != options.CourseVectorLength)
            DrawOwnShip(options);
        var portrayal = VesselPortrayal.Ais.With(options);
        foreach (var layer in layers)
            layer.Portrayal = portrayal;
    }

    private void DrawOwnShip(VesselPortrayalOptions options)
    {
        if (_ownShipRenderer is null)
            return;
        _ownShipRenderer.Portrayal = VesselPortrayal.OwnShip.With(options);
        _ownShip?.Republish();
    }

    private VesselPortrayalOptions ToOptions()
    {
        var settings = _traffic.Current;
        var tracks = settings.PastTracks switch
        {
            PastTrackVessels.All => VesselPastTracks.All,
            PastTrackVessels.None => VesselPastTracks.None,
            _ => VesselPastTracks.SelectedAndAlerts,
        };
        return new VesselPortrayalOptions
        {
            Time = _time,
            CourseVectorLength = settings.ToTrafficOptions().PredictionHorizon,
            PastTracks = tracks,
            // The selection only matters, and so only redraws, for this choice.
            SelectedFeatureId = tracks == VesselPastTracks.SelectedAndAlerts && _selected.Mmsi is { } mmsi
                ? TargetId.ForMmsi(mmsi).Value
                : null,
            Marks = _marks,
            Approaches = _encounters?.Provider,
            Emphasize = _emphasize,
            ExtraTrackFeatureIds = tracks == VesselPastTracks.SelectedAndAlerts ? _extraTrackFeatureIds : null,
            AlertText = new VesselAlertText
            {
                MmsiFormat = Strings.RouteTraffic_MmsiFormat,
                ApproachFormat = Strings.Map_VesselApproachFormat,
                ApproachNowFormat = Strings.Map_VesselApproachNowFormat,
                LinkFormat = Strings.Map_VesselLinkFormat,
                AgeUnderMinute = Strings.Map_VesselAgeUnderMinute,
                AgeMinutesFormat = Strings.Map_VesselAgeMinutesFormat,
                AgeHoursFormat = Strings.Map_VesselAgeHoursFormat,
                AgeDaysFormat = Strings.Map_VesselAgeDaysFormat,
                FormatProvider = CultureInfo.CurrentCulture,
            },
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _traffic.Changed -= OnChanged;
        _selected.Changed -= OnChanged;
        if (_tags is not null)
            _tags.Changed -= OnMarksOrFleetsChanged;
        if (_encounters is not null)
            _encounters.Changed -= OnChanged;
        if (_fleets is not null)
            _fleets.Changed -= OnMarksOrFleetsChanged;
    }

    private sealed class Attachment(VesselPortrayalLink link, DynamicSourceProcessor layer) : IDisposable
    {
        public void Dispose()
        {
            lock (link._gate)
                link._layers.Remove(layer);
        }
    }
}
