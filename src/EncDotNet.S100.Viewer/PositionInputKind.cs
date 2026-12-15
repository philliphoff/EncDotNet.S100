namespace EncDotNet.S100.Viewer;

/// <summary>Where an own-ship position input's fixes come from.</summary>
public enum PositionInputKind
{
    /// <summary>NMEA 0183 over UDP, TCP, serial, or a replay recording.</summary>
    NmeaReceiver,

    /// <summary>A <c>gpsd</c> TCP JSON daemon (default <c>localhost:2947</c>).</summary>
    Gpsd,

    /// <summary>A remote gRPC endpoint offering <c>position.provider.v1</c>.</summary>
    Remote,

    /// <summary>A local out-of-process add-in offering <c>position.provider.v1</c>.</summary>
    Addin,

    /// <summary>Built-in local device OS location service (macOS CoreLocation, Windows, Linux GeoClue2).</summary>
    DeviceLocation,
}
