using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Has the AIS layer also ask for the water around own ship while own ship is
/// on and close approaches alert or there's an active route, whose Traffic
/// ahead needs it too. Panning or zooming away then doesn't drop the traffic
/// near it.
/// </summary>
internal sealed class OwnShipWatchAreaExtension : ISourceHostExtension
{
    private readonly IOwnShipPositionProvider _ownShip;
    private readonly Func<bool> _isOwnShipOn;
    private readonly VesselTrafficState _traffic;
    private readonly Func<bool> _hasActiveRoute;
    private event EventHandler? Switched;

    /// <summary>Creates the extension.</summary>
    /// <param name="ownShip">Own ship's position.</param>
    /// <param name="isOwnShipOn">Whether own ship is on. Call <see cref="Refresh"/> when it changes.</param>
    /// <param name="traffic">The user's vessel settings.</param>
    /// <param name="hasActiveRoute">
    /// Whether a route is active, safe to call from any thread. Call
    /// <see cref="Refresh"/> when it changes.
    /// </param>
    public OwnShipWatchAreaExtension(
        IOwnShipPositionProvider ownShip,
        Func<bool> isOwnShipOn,
        VesselTrafficState traffic,
        Func<bool> hasActiveRoute)
    {
        ArgumentNullException.ThrowIfNull(ownShip);
        ArgumentNullException.ThrowIfNull(isOwnShipOn);
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(hasActiveRoute);
        _ownShip = ownShip;
        _isOwnShipOn = isOwnShipOn;
        _traffic = traffic;
        _hasActiveRoute = hasActiveRoute;
    }

    /// <inheritdoc />
    public string SourceId => AisSource.Id;

    private bool IsWanted => _isOwnShipOn() && (_traffic.Current.AlertsEnabled || _hasActiveRoute());

    /// <summary>Asks again whether own ship is on and a route is active.</summary>
    public void Refresh() => Switched?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc />
    public IDisposable Attach(DatasetEntry entry, IDatasetProcessor processor) => new WatchArea(this);

    private sealed class WatchArea : ISourceWatchArea, IDisposable
    {
        private readonly OwnShipWatchAreaExtension _owner;
        private readonly Lock _lock = new();
        private (double Latitude, double Longitude)? _centre;
        private volatile IReadOnlyList<GeographicBounds> _areas = [];

        public WatchArea(OwnShipWatchAreaExtension owner)
        {
            _owner = owner;
            owner._ownShip.Updated += OnFix;
            owner._traffic.Changed += OnSwitched;
            owner.Switched += OnSwitched;
            Update();
        }

        public IReadOnlyList<GeographicBounds> Areas => _areas;

        public event EventHandler? AreasChanged;

        private void OnFix(object? sender, OwnShipPosition fix) => Update();

        private void OnSwitched(object? sender, EventArgs e) => Update();

        private void Update()
        {
            lock (_lock)
            {
                var fix = _owner.IsWanted ? _owner._ownShip.Current : null;
                if (fix is null ? _centre is null : _centre is { } centre && OwnShipWatchBox.StillCovers(centre, fix))
                    return;
                _centre = fix is null ? null : (fix.Latitude, fix.Longitude);
                _areas = fix is null ? [] : [OwnShipWatchBox.Around(fix.Latitude, fix.Longitude)];
            }

            AreasChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            _owner._ownShip.Updated -= OnFix;
            _owner._traffic.Changed -= OnSwitched;
            _owner.Switched -= OnSwitched;
        }
    }
}

/// <summary>The box asked for around own ship.</summary>
internal static class OwnShipWatchBox
{
    /// <summary>
    /// How far own ship moves before the box follows it. The box is that much
    /// wider than the range encounters are assessed in, so it always holds it.
    /// </summary>
    internal const double SlackNauticalMiles = 2.5;

    private static readonly double HalfWidthNauticalMiles =
        EncounterThresholds.Default.BroadPhaseRange.TotalNauticalMiles + SlackNauticalMiles;

    /// <summary>Whether the box around <paramref name="centre"/> still does for own ship's position.</summary>
    /// <param name="centre">The position the box was made for.</param>
    /// <param name="fix">Own ship's position now.</param>
    public static bool StillCovers((double Latitude, double Longitude) centre, OwnShipPosition fix)
    {
        var north = (fix.Latitude - centre.Latitude) * 60;
        var east = Math.IEEERemainder(fix.Longitude - centre.Longitude, 360) * 60 * Math.Cos(double.DegreesToRadians(fix.Latitude));
        return Math.Sqrt((north * north) + (east * east)) <= SlackNauticalMiles;
    }

    /// <summary>The box around a position. Its edges may lie beyond ±180°.</summary>
    /// <param name="latitude">The latitude in degrees.</param>
    /// <param name="longitude">The longitude in degrees.</param>
    public static GeographicBounds Around(double latitude, double longitude)
    {
        var halfHeight = HalfWidthNauticalMiles / 60;
        var south = Math.Max(-90, latitude - halfHeight);
        var north = Math.Min(90, latitude + halfHeight);
        // A degree of longitude is shortest at the edge nearest the pole.
        var cosine = Math.Cos(double.DegreesToRadians(Math.Max(Math.Abs(south), Math.Abs(north))));
        var halfWidth = cosine * 180 <= halfHeight ? 180 : halfHeight / cosine;
        return halfWidth >= 180
            ? new GeographicBounds(-180, south, 180, north)
            : new GeographicBounds(longitude - halfWidth, south, longitude + halfWidth, north);
    }
}
