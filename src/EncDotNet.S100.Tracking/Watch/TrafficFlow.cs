namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// The direction of vessels passing a reference point, such as a reporting
/// point: the <c>trafficFlow</c> attribute of S-101 FC 2.0.0/2.1.0 and
/// S-127 FC 2.0.0, and S-57 <c>TRAFIC</c>, with the same codes.
/// </summary>
public enum TrafficFlow
{
    /// <summary>Vessels pass inbound (code 1).</summary>
    Inbound = 1,

    /// <summary>Vessels pass outbound (code 2).</summary>
    Outbound = 2,

    /// <summary>Vessels pass one way only (code 3).</summary>
    OneWay = 3,

    /// <summary>Vessels pass both ways (code 4).</summary>
    TwoWay = 4,
}
