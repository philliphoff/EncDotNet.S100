namespace EncDotNet.S100.Addins.Protocol;

/// <summary>
/// Well-known capability identifiers and protocol version constants shared
/// between out-of-process add-ins and <c>EncDotNet.S100.Addins.Host</c>.
/// </summary>
public static class AddinCapabilities
{
    /// <summary>Current major version of the core add-in host protocol.</summary>
    public const uint CurrentProtocolVersion = 1;

    /// <summary>Capability identifier for the bi-directional gRPC AIS provider service (<c>ais_provider.v1</c>).</summary>
    public const string AisProviderV1 = "ais.provider.v1";

    /// <summary>
    /// Standard environment variable passed to local child-process add-ins
    /// specifying the Unix Domain Socket path to bind their gRPC server to.
    /// </summary>
    public const string UnixSocketEnvironmentVariable = "S100_ADDIN_UDS_PATH";

    /// <summary>
    /// Standard readiness prefix printed on stdout by a child-process add-in
    /// once its gRPC listener is accepting connections.
    /// </summary>
    public const string ReadyPrefix = "READY";
}
