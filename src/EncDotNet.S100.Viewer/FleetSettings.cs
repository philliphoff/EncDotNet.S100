using System.Text.Json.Serialization;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// Persisted proactive fleet and voyage alert preferences (#2223), stored under
/// <see cref="ViewerSettings.FleetAlerts"/>.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record FleetAlertSettings
{
    /// <summary>Master switch for proactive fleet and voyage alerts. Default <see langword="true"/>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Alert when a fleet vessel diverts from its assigned voyage. Default <see langword="true"/>.</summary>
    public bool VoyageDiverted { get; set; } = true;

    /// <summary>Alert when a fleet vessel goes off track on its assigned voyage. Default <see langword="true"/>.</summary>
    public bool VoyageOffTrack { get; set; } = true;

    /// <summary>Alert when signal is lost for a fleet vessel on an active voyage. Default <see langword="true"/>.</summary>
    public bool VoyageSignalLost { get; set; } = true;

    /// <summary>Alert when new passage risk findings appear ahead of a fleet vessel. Default <see langword="true"/>.</summary>
    public bool VoyageRiskAdded { get; set; } = true;

    /// <summary>Alert when existing passage risk findings worsen ahead of a fleet vessel. Default <see langword="true"/>.</summary>
    public bool VoyageRiskWorsened { get; set; } = true;

    /// <summary>Alert when an IMO-matched fleet vessel is rebound to a different MMSI. Default <see langword="true"/>.</summary>
    public bool MmsiRebound { get; set; } = true;

    /// <summary>Alert when a fleet vessel's ETA slips behind its planned schedule. Default <see langword="false"/>.</summary>
    public bool VoyageDelayed { get; set; }

    /// <summary>Alert when a fleet vessel's AIS draught differs from its profile draft. Default <see langword="false"/>.</summary>
    public bool DraftDiscrepancy { get; set; }

    /// <summary>Alert when a previously active fleet vessel transitions to silent. Default <see langword="false"/>.</summary>
    public bool VesselSilent { get; set; }

    /// <summary>Alert when a fleet vessel arrives at its voyage destination. Default <see langword="false"/>.</summary>
    public bool VoyageArrived { get; set; }

    /// <summary>Alert when a fleet vessel's live under-hull or look-ahead UKC falls below its required margin. Default <see langword="true"/>.</summary>
    public bool UkcBreach { get; set; } = true;

    /// <summary>Alert when charted land, drying ground, or a danger lies ahead in a fleet vessel's look-ahead corridor. Default <see langword="true"/>.</summary>
    public bool GroundingAhead { get; set; } = true;

    /// <summary>Builds <see cref="FleetAlertOptions"/> matching these settings.</summary>
    public FleetAlertOptions ToOptions()
    {
        if (!Enabled)
            return new FleetAlertOptions { EnabledKinds = new HashSet<FleetAlertKind>() };

        var kinds = new HashSet<FleetAlertKind>();
        if (VoyageDiverted) kinds.Add(FleetAlertKind.VoyageDiverted);
        if (VoyageOffTrack) kinds.Add(FleetAlertKind.VoyageOffTrack);
        if (VoyageSignalLost) kinds.Add(FleetAlertKind.VoyageSignalLost);
        if (VoyageRiskAdded) kinds.Add(FleetAlertKind.VoyageRiskAdded);
        if (VoyageRiskWorsened) kinds.Add(FleetAlertKind.VoyageRiskWorsened);
        if (MmsiRebound) kinds.Add(FleetAlertKind.MmsiRebound);
        if (VoyageDelayed) kinds.Add(FleetAlertKind.VoyageDelayed);
        if (DraftDiscrepancy) kinds.Add(FleetAlertKind.DraftDiscrepancy);
        if (VesselSilent) kinds.Add(FleetAlertKind.VesselSilent);
        if (VoyageArrived) kinds.Add(FleetAlertKind.VoyageArrived);
        if (UkcBreach) kinds.Add(FleetAlertKind.UkcBreach);
        if (GroundingAhead) kinds.Add(FleetAlertKind.GroundingAhead);
        return new FleetAlertOptions { EnabledKinds = kinds };
    }
}

/// <summary>
/// Persisted managed fleets and last-known vessel fixes, stored under
/// <see cref="ViewerSettings.Fleets"/> and read/written through
/// <see cref="Services.DynamicSources.Ais.FleetState"/>.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record FleetSettings
{
    /// <summary>The saved managed fleets in display order.</summary>
    public List<SavedFleet> Fleets { get; set; } = [];

    /// <summary>Last-known kinematic fixes for managed fleet vessels, restored as silent across restarts.</summary>
    public List<SavedVesselLastKnown> LastKnown { get; set; } = [];

    /// <summary>Configured external fleet provider sources (local add-ins and remote HTTPS endpoints).</summary>
    public List<SavedFleetSource> Sources { get; set; } = [];
}

/// <summary>Where a configured fleet provider source comes from.</summary>
internal enum FleetSourceKind
{
    /// <summary>A local out-of-process gRPC add-in offering <c>fleet.provider.v1</c>.</summary>
    LocalAddin,

    /// <summary>A remote HTTPS gRPC endpoint offering <c>fleet.provider.v1</c>.</summary>
    RemoteEndpoint,
}

/// <summary>One configured fleet provider source persisted in <see cref="FleetSettings.Sources"/>.</summary>
internal sealed record SavedFleetSource
{
    /// <summary>Stable unique source identifier (used as <see cref="SavedFleet.ProviderId"/>).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Display name shown in the Fleet Sources dialog and sync badges.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether this source is enabled and actively synced.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Whether the source is a local add-in or remote HTTPS endpoint.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<FleetSourceKind>))]
    public FleetSourceKind Kind { get; set; } = FleetSourceKind.LocalAddin;

    /// <summary>Add-in manifest id when <see cref="Kind"/> is <see cref="FleetSourceKind.LocalAddin"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AddinId { get; set; }

    /// <summary>Remote HTTPS endpoint URL when <see cref="Kind"/> is <see cref="FleetSourceKind.RemoteEndpoint"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndpointUrl { get; set; }

    /// <summary>Configured option values by name; secrets are stored as <c>sc-secret:</c> references.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Options { get; set; }

    /// <summary>Option names whose values are stored in <see cref="Services.Secrets.ISecretStore"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SecretOptionKeys { get; set; }
}

/// <summary>One persisted managed fleet.</summary>
internal sealed record SavedFleet
{
    /// <summary>Stable unique fleet identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Display name of the fleet.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional short label or abbreviation for map marks and row chips.</summary>
    public string? ShortLabel { get; set; }

    /// <summary>The fleet's badge and map-ring colour.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<VesselMarkColour>))]
    public VesselMarkColour Colour { get; set; } = VesselMarkColour.Teal;

    /// <summary>Whether the fleet definition is externally managed and read-only.</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>Stable identifier of the fleet provider source that owns this fleet, or <see langword="null"/> for user-created fleets.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderId { get; set; }

    /// <summary>Human-readable name of the owning fleet provider, when known.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderName { get; set; }

    /// <summary>UTC timestamp when this provider-owned fleet was last synced, when known.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>Whether this provider-owned fleet is currently showing cached offline data.</summary>
    public bool IsStale { get; set; }

    /// <summary>Managed vessel profiles belonging to this fleet.</summary>
    public List<SavedFleetVessel> Vessels { get; set; } = [];
}

/// <summary>One persisted managed vessel profile within a fleet.</summary>
internal sealed record SavedFleetVessel
{
    /// <summary>Canonical durable vessel key (<c>imo:&lt;7 digits&gt;</c> or <c>mmsi:&lt;digits&gt;</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Validated 7-digit IMO ship identification number, when known.</summary>
    public int? Imo { get; set; }

    /// <summary>Currently bound AIS MMSI, when known.</summary>
    public uint? BoundMmsi { get; set; }

    /// <summary>Vessel name.</summary>
    public string? Name { get; set; }

    /// <summary>Radio call sign.</summary>
    public string? CallSign { get; set; }

    /// <summary>Overall length in metres.</summary>
    public double? LengthMetres { get; set; }

    /// <summary>Extreme breadth (beam) in metres.</summary>
    public double? BeamMetres { get; set; }

    /// <summary>Design or operational static draft in metres.</summary>
    public double? DraftMetres { get; set; }

    /// <summary>Hydrodynamic squat allowance in metres.</summary>
    public double? SquatMetres { get; set; }

    /// <summary>Minimum required under-keel clearance in metres.</summary>
    public double? RequiredUkcMetres { get; set; }

    /// <summary>Air draft in metres.</summary>
    public double? AirDraftMetres { get; set; }

    /// <summary>Minimum required vertical clearance margin (air gap) in metres.</summary>
    public double? RequiredAirGapMetres { get; set; }

    /// <summary>Maximum operational wind speed limit in knots.</summary>
    public double? MaxWindKnots { get; set; }

    /// <summary>Maximum operational significant wave height limit in metres.</summary>
    public double? MaxWaveMetres { get; set; }

    /// <summary>Free-form operator notes for this vessel.</summary>
    public string? Notes { get; set; }

    /// <summary>Optional arbitrary key/value metadata preserved across round-trips.</summary>
    public Dictionary<string, string>? Metadata { get; set; }
}

/// <summary>One persisted last-known kinematic fix for a fleet vessel.</summary>
internal sealed record SavedVesselLastKnown
{
    /// <summary>Canonical durable vessel key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Bound AIS MMSI when the fix was recorded, if known.</summary>
    public uint? BoundMmsi { get; set; }

    /// <summary>Last observed WGS-84 latitude in degrees.</summary>
    public double Latitude { get; set; }

    /// <summary>Last observed WGS-84 longitude in degrees.</summary>
    public double Longitude { get; set; }

    /// <summary>UTC timestamp when the fix was observed.</summary>
    public DateTimeOffset ObservedAt { get; set; }

    /// <summary>Last observed course over ground in degrees true, when available.</summary>
    public double? CogDegrees { get; set; }

    /// <summary>Last observed true heading in degrees, when available.</summary>
    public double? HeadingDegrees { get; set; }

    /// <summary>Last observed speed over ground in knots, when available.</summary>
    public double? SogKnots { get; set; }

    /// <summary>Feed or sensor identifier that supplied this observation, when known.</summary>
    public string? SourceId { get; set; }
}
