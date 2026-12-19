using System.Text.Json.Serialization;
using EncDotNet.S100.Portrayals.Application;

namespace EncDotNet.S100.Viewer;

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
