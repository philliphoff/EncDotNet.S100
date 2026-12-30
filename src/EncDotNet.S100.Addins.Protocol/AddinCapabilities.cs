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

    /// <summary>Capability identifier for the bi-directional gRPC own-ship position provider service (<c>position_provider.v1</c>).</summary>
    public const string PositionProviderV1 = "position.provider.v1";

    /// <summary>Capability identifier for the gRPC sonar provider service (<c>sonar_provider.v1</c>).</summary>
    public const string SonarProviderV1 = "sonar.provider.v1";

    /// <summary>Capability identifier of an alerts provider: the add-in raises alerts that the host shows.</summary>
    public const string AlertsProviderV1 = "alerts.provider.v1";

    /// <summary>Capability identifier for the bi-directional gRPC fleet provider service (<c>fleet_provider.v1</c>).</summary>
    public const string FleetProviderV1 = "fleet.provider.v1";

    /// <summary>Capability identifier for the bi-directional gRPC route provider service (<c>route_provider.v1</c>).</summary>
    public const string RouteProviderV1 = "routes.provider.v1";

    /// <summary>
    /// Standard environment variable passed to local child-process add-ins
    /// specifying the Unix Domain Socket path to bind their gRPC server to.
    /// </summary>
    public const string UnixSocketEnvironmentVariable = "S100_ADDIN_UDS_PATH";

    /// <summary>
    /// Standard environment variable passed to local child-process add-ins
    /// specifying a dedicated writable data directory outside the add-in's
    /// install folder, so runtime state does not invalidate its integrity hash.
    /// </summary>
    public const string DataDirectoryEnvironmentVariable = "S100_ADDIN_DATA_DIR";

    /// <summary>
    /// Prefix for host-scoped environment variables that may supply secrets or
    /// configuration for a specific add-in (<c>S100_ADDIN_&lt;ID&gt;_&lt;OPTION&gt;</c>).
    /// </summary>
    public const string ScopedEnvironmentVariablePrefix = "S100_ADDIN_";

    /// <summary>
    /// Standard readiness prefix printed on stdout by a child-process add-in
    /// once its gRPC listener is accepting connections.
    /// </summary>
    public const string ReadyPrefix = "READY";
}
