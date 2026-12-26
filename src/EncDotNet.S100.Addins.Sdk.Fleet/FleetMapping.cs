using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using Google.Protobuf;

namespace EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>Turns the SDK's fleet types into protobuf messages.</summary>
internal static class FleetMapping
{
    public static FleetStreamStatusProto ToProto(FleetProviderState state, string? message, DateTimeOffset? lastSyncedAt)
    {
        var proto = new FleetStreamStatusProto
        {
            State = state switch
            {
                FleetProviderState.Connecting => FleetStreamState.Connecting,
                FleetProviderState.Syncing => FleetStreamState.Syncing,
                FleetProviderState.Synced => FleetStreamState.Synced,
                _ => FleetStreamState.Error,
            },
            Message = message ?? string.Empty,
        };
        if (lastSyncedAt is { } synced)
        {
            proto.LastSyncedUnixMs = synced.ToUnixTimeMilliseconds();
        }

        return proto;
    }

    public static FleetServerEvent ToSnapshotEvent(
        IReadOnlyList<FleetDefinition> fleets,
        IReadOnlyList<FleetVoyageAssignment>? voyages,
        DateTimeOffset syncedAt)
    {
        var evt = new FleetServerEvent
        {
            IsFullSnapshot = true,
            Status = ToProto(FleetProviderState.Synced, null, syncedAt),
        };
        foreach (var fleet in fleets)
        {
            evt.Fleets.Add(ToProto(fleet));
        }

        if (voyages is not null)
        {
            foreach (var voyage in voyages)
            {
                evt.Voyages.Add(ToProto(voyage));
            }
        }

        return evt;
    }

    public static FleetServerEvent ToUpdateEvent(FleetDelta delta, DateTimeOffset syncedAt)
    {
        var evt = new FleetServerEvent
        {
            IsFullSnapshot = false,
            Status = ToProto(FleetProviderState.Synced, null, syncedAt),
        };
        foreach (var fleet in delta.UpsertedFleets)
        {
            evt.Fleets.Add(ToProto(fleet));
        }

        foreach (var id in delta.RemovedFleetIds)
        {
            evt.RemovedFleetIds.Add(id);
        }

        foreach (var voyage in delta.UpsertedVoyages)
        {
            evt.Voyages.Add(ToProto(voyage));
        }

        foreach (var key in delta.RemovedVoyageVesselKeys)
        {
            evt.RemovedVoyageVesselKeys.Add(key);
        }

        return evt;
    }

    public static FleetDefinitionProto ToProto(FleetDefinition fleet)
    {
        var proto = new FleetDefinitionProto
        {
            Id = fleet.Id,
            Name = fleet.Name,
            ShortLabel = fleet.ShortLabel ?? string.Empty,
            ColourKey = fleet.ColourKey ?? string.Empty,
        };
        foreach (var vessel in fleet.Vessels)
        {
            proto.Vessels.Add(ToProto(vessel));
        }

        return proto;
    }

    public static FleetVesselProfileProto ToProto(FleetVesselProfile vessel)
    {
        var proto = new FleetVesselProfileProto
        {
            Name = vessel.Name ?? string.Empty,
            CallSign = vessel.CallSign ?? string.Empty,
            Notes = vessel.Notes ?? string.Empty,
        };
        if (vessel.Imo is { } imo)
        {
            proto.Imo = imo;
        }

        if (vessel.BoundMmsi is { } mmsi)
        {
            proto.BoundMmsi = mmsi;
        }

        if (vessel.ShipType is { } shipType)
        {
            proto.ShipType = shipType;
        }

        if (vessel.LengthOverallMetres is { } loa)
        {
            proto.LengthOverallM = loa;
        }

        if (vessel.BeamMetres is { } beam)
        {
            proto.BeamM = beam;
        }

        if (vessel.DesignDraughtMetres is { } draught)
        {
            proto.DesignDraughtM = draught;
        }

        if (vessel.SquatAllowanceMetres is { } squat)
        {
            proto.SquatAllowanceM = squat;
        }

        if (vessel.RequiredUkcMetres is { } ukc)
        {
            proto.RequiredUkcM = ukc;
        }

        if (vessel.AirDraftMetres is { } airDraft)
        {
            proto.AirDraftM = airDraft;
        }

        if (vessel.RequiredAirGapMetres is { } airGap)
        {
            proto.RequiredAirGapM = airGap;
        }

        if (vessel.MaxWindMetresPerSecond is { } maxWind)
        {
            proto.MaxWindMps = maxWind;
        }

        if (vessel.MaxWaveMetres is { } maxWave)
        {
            proto.MaxWaveM = maxWave;
        }

        foreach (var (key, value) in vessel.Metadata)
        {
            proto.Metadata[key] = value;
        }

        return proto;
    }

    public static FleetVoyageAssignmentProto ToProto(FleetVoyageAssignment voyage)
    {
        var proto = new FleetVoyageAssignmentProto
        {
            VesselKey = voyage.VesselKey,
            RouteId = voyage.RouteId,
            RouteName = voyage.RouteName ?? string.Empty,
        };
        foreach (var wp in voyage.Waypoints)
        {
            proto.Waypoints.Add(ToProto(wp));
        }

        if (!string.IsNullOrEmpty(voyage.RtzXml))
        {
            proto.RtzXml = voyage.RtzXml;
        }

        if (!voyage.S421Payload.IsEmpty)
        {
            proto.S421Payload = ByteString.CopyFrom(voyage.S421Payload.Span);
        }

        return proto;
    }

    public static FleetWaypointProto ToProto(FleetWaypoint waypoint)
    {
        var proto = new FleetWaypointProto
        {
            Latitude = waypoint.Latitude,
            Longitude = waypoint.Longitude,
            Name = waypoint.Name ?? string.Empty,
        };
        if (waypoint.PlannedSpeedKnots is { } speed)
        {
            proto.PlannedSpeedKn = speed;
        }

        if (waypoint.PlannedEta is { } eta)
        {
            proto.PlannedEtaUnixMs = eta.ToUnixTimeMilliseconds();
        }

        if (waypoint.PortCrossTrackLimitMetres is { } port)
        {
            proto.LegXtdPortM = port;
        }

        if (waypoint.StarboardCrossTrackLimitMetres is { } stbd)
        {
            proto.LegXtdStbdM = stbd;
        }

        return proto;
    }
}
