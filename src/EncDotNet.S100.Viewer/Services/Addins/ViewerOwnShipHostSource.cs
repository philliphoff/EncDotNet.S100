using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>
/// Own ship as SoundCharts knows it, for <c>host.ownship.v1</c>: the fix own
/// ship shows, where it came from, and the vessel's dimensions.
/// </summary>
/// <remarks>
/// Own ship's services are resolved when an add-in first reads them, not when
/// the add-in host is built: position inputs depend on the add-in host, so
/// resolving own ship then would be circular.
/// </remarks>
internal sealed class ViewerOwnShipHostSource : IHostOwnShipSource
{
    private readonly Lazy<Parts> _parts;
    private readonly Lock _gate = new();
    private EventHandler? _changed;
    private bool _hooked;

    /// <summary>Creates the source.</summary>
    /// <param name="services">The viewer's services, from which own ship is resolved when first read.</param>
    public ViewerOwnShipHostSource(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _parts = new Lazy<Parts>(() => new Parts(
            services.GetRequiredService<IOwnShipPositionProvider>(),
            services.GetService<IOwnShipSourceController>(),
            services.GetRequiredService<IOwnShipVesselGeometryProvider>(),
            services.GetRequiredService<ViewerSettingsService>(),
            IsAddinInputOf(services.GetService<PositionInputService>())));
    }

    /// <summary>Creates the source over own ship's parts directly.</summary>
    /// <param name="position">Own ship's fix.</param>
    /// <param name="controller">Whether the fix comes from a position input, and which.</param>
    /// <param name="geometry">The vessel's dimensions.</param>
    /// <param name="settings">Whether own ship is on.</param>
    /// <param name="isAddinInput">Whether a position input id is an add-in's.</param>
    internal ViewerOwnShipHostSource(
        IOwnShipPositionProvider position,
        IOwnShipSourceController? controller,
        IOwnShipVesselGeometryProvider geometry,
        ViewerSettingsService settings,
        Func<string, bool> isAddinInput)
    {
        _parts = new Lazy<Parts>(new Parts(position, controller, geometry, settings, isAddinInput));
    }

    /// <inheritdoc />
    public event EventHandler? Changed
    {
        add
        {
            lock (_gate)
            {
                _changed += value;
                if (!_hooked)
                {
                    _hooked = true;
                    Hook(_parts.Value);
                }
            }
        }

        remove
        {
            lock (_gate)
            {
                _changed -= value;
            }
        }
    }

    /// <inheritdoc />
    public HostOwnShip Read()
    {
        var parts = _parts.Value;
        var geometry = parts.Geometry.Current;
        var vessel = geometry is null
            ? null
            : new HostOwnShipVessel
            {
                Length = Length.FromMetres(geometry.LengthMetres),
                Beam = Length.FromMetres(geometry.BeamMetres),
                BowOffset = Length.FromMetres(geometry.BowOffsetMetres),
                PortOffset = Length.FromMetres(geometry.PortOffsetMetres),
            };

        // Own ship that's switched off has no position to share.
        if (!parts.Settings.OwnShipOverlayEnabled || parts.Position.Current is not { } fix)
        {
            return new HostOwnShip { Vessel = vessel };
        }

        var isPositionInput = parts.Controller?.IsPositionInput == true;
        var sourceId = isPositionInput ? fix.ProviderId ?? parts.Controller?.ActiveProviderId : null;
        var sourceName = isPositionInput ? fix.ProviderName ?? parts.Controller?.ActiveProviderName : null;
        var fromAddin = sourceId is not null && parts.IsAddinInput(sourceId);

        return new HostOwnShip
        {
            Fix = new HostOwnShipFix
            {
                Timestamp = fix.Timestamp,
                Latitude = fix.Latitude,
                Longitude = fix.Longitude,
                CourseOverGround = fix.CourseOverGround,
                SpeedOverGround = fix.SpeedOverGround,
                Heading = fix.Heading,
                RateOfTurnDegreesPerMinute = fix.RateOfTurnDegPerMin,
                HorizontalAccuracy = fix.HorizontalAccuracy,
                IsSimulated = !isPositionInput,
                IsStale = fix.IsStale || (isPositionInput && parts.Controller?.IsLiveFixStale == true),
                SourceId = sourceId,
                SourceName = sourceName,
                SourceAddinId = fromAddin ? sourceId : null,
            },
            Vessel = vessel,
        };
    }

    private void Hook(Parts parts)
    {
        parts.Position.Updated += (_, _) => Raise();
        parts.Geometry.Changed += (_, _) => Raise();
        parts.Settings.OwnShipOverlayEnabledChanged += _ => Raise();
        if (parts.Controller is { } controller)
        {
            controller.SourceChanged += (_, _) => Raise();
        }
    }

    private void Raise()
    {
        EventHandler? handlers;
        lock (_gate)
        {
            handlers = _changed;
        }

        handlers?.Invoke(this, EventArgs.Empty);
    }

    private sealed record Parts(
        IOwnShipPositionProvider Position,
        IOwnShipSourceController? Controller,
        IOwnShipVesselGeometryProvider Geometry,
        ViewerSettingsService Settings,
        Func<string, bool> IsAddinInput);

    // An add-in position input's id is the add-in's id.
    private static Func<string, bool> IsAddinInputOf(PositionInputService? inputs) =>
        id => inputs?.Inputs.Any(i => i.Kind == PositionInputKind.Addin && string.Equals(i.Id, id, StringComparison.Ordinal)) == true;
}
