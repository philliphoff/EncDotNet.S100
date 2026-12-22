namespace EncDotNet.S100.Viewer;

/// <summary>
/// Own ship's saved helm state (own-ship UX design P2): position, ordered
/// course, the speed Resume restores and the turn rate. Persisted as part
/// of <see cref="ViewerSettings"/>; the source it follows is saved beside it
/// in <see cref="ViewerSettings.OwnShipPositionSource"/>. On launch own ship
/// comes back held here (decision Q2).
/// </summary>
public sealed class OwnShipStateSettings
{
    /// <summary>WGS-84 latitude in decimal degrees.</summary>
    public double Latitude { get; set; }

    /// <summary>WGS-84 longitude in decimal degrees.</summary>
    public double Longitude { get; set; }

    /// <summary>Ordered course over ground, degrees true.</summary>
    public double CourseDegrees { get; set; }

    /// <summary>The last ordered speed, in metres per second: what Resume restores.</summary>
    public double SpeedMetresPerSecond { get; set; }

    /// <summary>How fast own ship turns toward an ordered course, in degrees per second.</summary>
    public double TurnRateDegreesPerSecond { get; set; }

    /// <summary>
    /// The engine order Resume returns to (<c>DeadSlow</c>, <c>Slow</c>,
    /// <c>Half</c> or <c>Full</c>), or <see langword="null"/> to take the order
    /// nearest <see cref="SpeedMetresPerSecond"/>.
    /// </summary>
    public string? EngineOrder { get; set; }

    /// <summary>The trim on <see cref="EngineOrder"/>, in knots.</summary>
    public double TrimKnots { get; set; }

    /// <summary>
    /// How own ship steers: <c>Heading</c>, or <c>Track</c> along
    /// <see cref="RouteId"/> (own-ship UX design P6, #2032). <see langword="null"/>
    /// (settings saved before Track was saved) is Heading.
    /// </summary>
    public string? SteerBy { get; set; }

    /// <summary>The id of the route own ship follows by Track, or <see langword="null"/>.</summary>
    public string? RouteId { get; set; }
}
