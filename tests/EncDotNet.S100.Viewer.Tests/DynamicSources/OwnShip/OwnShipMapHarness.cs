using Avalonia;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tools;
using Mapsui;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Own ship on a flat test map: a steerable provider at 50.8° N 1.3° W on
/// 090° at 6 kn, an editor over it, and one map's gestures with a plain
/// linear projection (<see cref="PixelsPerDegree"/>), centred on own ship at
/// (500, 400).
/// </summary>
internal sealed class OwnShipMapHarness : IDisposable
{
    /// <summary>Pixels per degree of latitude and longitude.</summary>
    public const double PixelsPerDegree = 20000.0;

    public static readonly Point Centre = new(500, 400);
    public const double Latitude = 50.8;
    public const double Longitude = -1.3;

    public OwnShipMapHarness(bool shown = true, TimeSpan? vectorTime = null)
    {
        Shown = shown;
        Provider = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            Latitude, Longitude, Angle.FromDegrees(90.0), Speed.FromKnots(6.0), DateTimeOffset.UnixEpoch));
        View = new MapViewportSnapshot
        {
            MinLatitude = Latitude - 0.02,
            MaxLatitude = Latitude + 0.02,
            MinLongitude = Longitude - 0.025,
            MaxLongitude = Longitude + 0.025,
        };
        Editor = new OwnShipMapEditor(
            Provider,
            Provider,
            Provider,
            () => Shown,
            shown => Shown = shown,
            () => vectorTime ?? TimeSpan.FromMinutes(6),
            () => View,
            () => Viewport,
            () => Opened++,
            () => CanFollowRoute,
            () => FollowedRoute++,
            action => action());
        Gestures = new OwnShipMapGestures(
            Editor,
            ToGeo,
            ToScreen,
            // Web Mercator metres per pixel, so that ground metres per pixel at
            // own ship match the latitude scale of the linear projection.
            () => 111_320.0 / PixelsPerDegree / Math.Cos(Latitude * Math.PI / 180.0));
    }

    public bool Shown { get; set; }

    public int Opened { get; private set; }

    public bool CanFollowRoute { get; set; }

    public int FollowedRoute { get; private set; }

    public SteerableOwnShipPositionProvider Provider { get; }

    public MapViewportSnapshot View { get; set; }

    public RecordingViewport Viewport { get; } = new();

    public OwnShipMapEditor Editor { get; }

    public OwnShipMapGestures Gestures { get; }

    public static GeoPosition? ToGeo(Point screen) => new(
        Latitude - (screen.Y - Centre.Y) / PixelsPerDegree,
        Longitude + (screen.X - Centre.X) / PixelsPerDegree);

    public static Point? ToScreen(GeoPosition position) => new(
        Centre.X + (position.Longitude - Longitude) * PixelsPerDegree,
        Centre.Y - (position.Latitude - Latitude) * PixelsPerDegree);

    /// <summary>Where own ship is on the test map.</summary>
    public Point Hull => ToScreen(new GeoPosition(Provider.Current!.Latitude, Provider.Current!.Longitude))!.Value;

    /// <summary>Where the vector handle is on the test map.</summary>
    public Point Tip => ToScreen(Editor.VectorTip(Gestures.MetresPerPixel)!.Value)!.Value;

    /// <summary>Clicks <paramref name="at"/>: press and release without moving.</summary>
    public void Click(Point at)
    {
        Gestures.Pressed(at);
        Gestures.Released(at, snap: false);
    }

    /// <summary>Drags from <paramref name="from"/> to <paramref name="to"/> in a few steps.</summary>
    public void Drag(Point from, Point to, bool snap = false)
    {
        Gestures.Pressed(from);
        for (var i = 1; i <= 4; i++)
        {
            Gestures.Moved(new Point(from.X + (to.X - from.X) * i / 4, from.Y + (to.Y - from.Y) * i / 4), snap);
        }
        Gestures.Released(to, snap);
    }

    public void Dispose()
    {
        Editor.Dispose();
        Provider.Dispose();
    }

    /// <summary>Records where the map was centred.</summary>
    internal sealed class RecordingViewport : IMapViewportController
    {
        public List<GeoPosition> Centred { get; } = new();

        public void ZoomToExtent(MRect extent) { }

        public void SetViewportToExtent(MRect mercatorExtent) { }

        public void SetViewportToCenterAndResolution(MPoint mercatorCenter, double resolution) { }

        public void SetRotation(double degrees) { }

        public void CenterOn(double latitudeWgs84, double longitudeWgs84, long durationMs = 300)
            => Centred.Add(new GeoPosition(latitudeWgs84, longitudeWgs84));

        public GeoPosition? TryGetViewportCenterWgs84() => null;
    }
}
