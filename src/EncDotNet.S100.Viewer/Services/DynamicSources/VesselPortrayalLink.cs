using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Keeps the vessels on the map drawn as the user's vessel settings and the
/// selected vessel ask for: the course vectors of own ship and of the loaded
/// AIS layer, and the layer's past tracks. A change redraws both at once.
/// </summary>
internal sealed class VesselPortrayalLink : ISourceHostExtension, IDisposable
{
    private readonly VesselTrafficState _traffic;
    private readonly SelectedVessel _selected;
    private readonly PortrayedDynamicFeatureRenderer? _ownShipRenderer;
    private readonly OwnShipSource? _ownShip;
    private readonly Lock _gate = new();
    private readonly List<DynamicSourceProcessor> _layers = [];
    private VesselPortrayalOptions _options;

    /// <summary>Creates the link and draws own ship as the settings ask for.</summary>
    /// <param name="traffic">The user's vessel settings.</param>
    /// <param name="selected">The selected vessel.</param>
    /// <param name="ownShipRenderer">What draws own ship, or <see langword="null"/> when nothing does.</param>
    /// <param name="ownShip">The own ship layer.</param>
    public VesselPortrayalLink(
        VesselTrafficState traffic,
        SelectedVessel selected,
        PortrayedDynamicFeatureRenderer? ownShipRenderer = null,
        OwnShipSource? ownShip = null)
    {
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(selected);
        _traffic = traffic;
        _selected = selected;
        _ownShipRenderer = ownShipRenderer;
        _ownShip = ownShip;
        _options = ToOptions();
        DrawOwnShip(_options);
        _traffic.Changed += OnChanged;
        _selected.Changed += OnChanged;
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
            CourseVectorLength = settings.ToTrafficOptions().PredictionHorizon,
            PastTracks = tracks,
            // The selection only matters, and so only redraws, for this choice.
            SelectedFeatureId = tracks == VesselPastTracks.SelectedAndAlerts && _selected.Mmsi is { } mmsi
                ? TargetId.ForMmsi(mmsi).Value
                : null,
            AlertText = new VesselAlertText
            {
                MmsiFormat = Strings.RouteTraffic_MmsiFormat,
                ApproachFormat = Strings.Map_VesselApproachFormat,
                ApproachNowFormat = Strings.Map_VesselApproachNowFormat,
                LinkFormat = Strings.Map_VesselLinkFormat,
                FormatProvider = CultureInfo.CurrentCulture,
            },
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _traffic.Changed -= OnChanged;
        _selected.Changed -= OnChanged;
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
