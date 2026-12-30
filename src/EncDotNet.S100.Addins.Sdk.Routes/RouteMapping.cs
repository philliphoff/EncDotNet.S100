using EncDotNet.S100.Addins.Protocol.Routes.V1;
using Google.Protobuf;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>Maps SDK route records to <c>routes.provider.v1</c> protobuf messages.</summary>
internal static class RouteMapping
{
    public static RouteStreamStatusProto ToProto(RouteProviderState state, string? message, DateTimeOffset? lastSyncedAt)
    {
        var proto = new RouteStreamStatusProto
        {
            State = state switch
            {
                RouteProviderState.Connecting => RouteStreamState.Connecting,
                RouteProviderState.Syncing => RouteStreamState.Syncing,
                RouteProviderState.Synced => RouteStreamState.Synced,
                RouteProviderState.Error => RouteStreamState.Error,
                _ => RouteStreamState.Unknown,
            },
            Message = message ?? string.Empty,
        };

        if (lastSyncedAt is { } ts)
        {
            proto.LastSyncedUnixMs = ts.ToUnixTimeMilliseconds();
        }

        return proto;
    }

    public static RouteServerEvent ToSnapshotEvent(IReadOnlyList<ContributedRoute> routes, DateTimeOffset syncedAt)
    {
        var evt = new RouteServerEvent
        {
            IsFullSnapshot = true,
            Status = ToProto(RouteProviderState.Synced, null, syncedAt),
        };

        foreach (var route in routes)
        {
            evt.Routes.Add(ToProto(route));
        }

        return evt;
    }

    public static RouteServerEvent ToUpdateEvent(RouteDelta delta, DateTimeOffset syncedAt)
    {
        var evt = new RouteServerEvent
        {
            IsFullSnapshot = false,
            Status = ToProto(RouteProviderState.Synced, null, syncedAt),
        };

        foreach (var removedId in delta.RemovedRouteIds)
        {
            evt.RemovedRouteIds.Add(removedId);
        }

        foreach (var route in delta.UpsertedRoutes)
        {
            evt.Routes.Add(ToProto(route));
        }

        return evt;
    }

    public static ContributedRouteProto ToProto(ContributedRoute route)
    {
        var proto = new ContributedRouteProto
        {
            RouteId = route.RouteId,
            Name = route.Name,
            Group = route.Group ?? string.Empty,
            Category = route.Category switch
            {
                RouteCategory.Standard => RouteCategoryProto.RouteCategoryStandard,
                RouteCategory.Contingency => RouteCategoryProto.RouteCategoryContingency,
                RouteCategory.Corridor => RouteCategoryProto.RouteCategoryCorridor,
                RouteCategory.Recommended => RouteCategoryProto.RouteCategoryRecommended,
                _ => RouteCategoryProto.RouteCategoryUnspecified,
            },
            IsBidirectional = route.IsBidirectional,
            Author = route.Author ?? string.Empty,
            Description = route.Description ?? string.Empty,
            DeparturePortId = route.DeparturePortId ?? string.Empty,
            ArrivalPortId = route.ArrivalPortId ?? string.Empty,
        };

        if (route.Edition is { } edition)
        {
            proto.Edition = edition;
        }

        foreach (var tag in route.Tags)
        {
            if (!string.IsNullOrWhiteSpace(tag))
            {
                proto.Tags.Add(tag);
            }
        }

        foreach (var fleetId in route.FleetIds)
        {
            if (!string.IsNullOrWhiteSpace(fleetId))
            {
                proto.FleetIds.Add(fleetId);
            }
        }

        if (route.ValidityStart is { } validityStart)
        {
            proto.ValidityStartUnixMs = validityStart.ToUnixTimeMilliseconds();
        }

        if (route.ValidityEnd is { } validityEnd)
        {
            proto.ValidityEndUnixMs = validityEnd.ToUnixTimeMilliseconds();
        }

        if (route.UpdatedAt is { } updatedAt)
        {
            proto.UpdatedAtUnixMs = updatedAt.ToUnixTimeMilliseconds();
        }

        foreach (var (key, value) in route.Metadata)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                proto.Metadata[key] = value ?? string.Empty;
            }
        }

        if (route.Defaults is { } defaults)
        {
            proto.Defaults = ToProto(defaults);
        }

        foreach (var wp in route.Waypoints)
        {
            proto.Waypoints.Add(ToProto(wp));
        }

        foreach (var leg in route.Legs)
        {
            proto.Legs.Add(ToProto(leg));
        }

        if (!string.IsNullOrWhiteSpace(route.RtzXml))
        {
            proto.RtzXml = route.RtzXml;
        }

        if (!route.S421Payload.IsEmpty)
        {
            proto.S421Payload = ByteString.CopyFrom(route.S421Payload.Span);
        }

        return proto;
    }

    private static RoutePassageDefaultsProto ToProto(RoutePassageDefaults defaults)
    {
        var proto = new RoutePassageDefaultsProto();
        if (defaults.PlannedSpeedKnots is { } speed) proto.PlannedSpeedKn = speed;
        if (defaults.PortCrossTrackMetres is { } portXtd) proto.PortXtdM = portXtd;
        if (defaults.StarboardCrossTrackMetres is { } stbdXtd) proto.StarboardXtdM = stbdXtd;
        if (defaults.DraftMetres is { } draft) proto.DraftM = draft;
        if (defaults.SquatMetres is { } squat) proto.SquatM = squat;
        if (defaults.RequiredUkcMetres is { } ukc) proto.RequiredUkcM = ukc;
        if (defaults.AirDraftMetres is { } airDraft) proto.AirDraftM = airDraft;
        if (defaults.RequiredAirGapMetres is { } airGap) proto.RequiredAirGapM = airGap;
        return proto;
    }

    private static RouteWaypointProto ToProto(RouteWaypoint wp)
    {
        var proto = new RouteWaypointProto
        {
            Latitude = wp.Latitude,
            Longitude = wp.Longitude,
            Name = wp.Name ?? string.Empty,
        };
        if (wp.Number is { } number) proto.Number = number;
        if (wp.Fixed is { } isFixed) proto.Fixed = isFixed;
        if (wp.TurnRadiusNm is { } turnRadius) proto.TurnRadiusNm = turnRadius;
        return proto;
    }

    private static RouteLegProto ToProto(RouteLeg leg)
    {
        var proto = new RouteLegProto
        {
            Geometry = leg.Geometry switch
            {
                RouteLegGeometry.Loxodrome => RouteLegGeometryProto.RouteLegGeometryLoxodrome,
                RouteLegGeometry.Geodesic => RouteLegGeometryProto.RouteLegGeometryGeodesic,
                _ => RouteLegGeometryProto.RouteLegGeometryUnspecified,
            },
            Note = leg.Note ?? string.Empty,
        };
        if (leg.PlannedSpeedKnots is { } speed) proto.PlannedSpeedKn = speed;
        if (leg.PortCrossTrackMetres is { } portXtd) proto.PortXtdM = portXtd;
        if (leg.StarboardCrossTrackMetres is { } stbdXtd) proto.StarboardXtdM = stbdXtd;
        if (leg.PortChannelLimitMetres is { } portCl) proto.PortChannelLimitM = portCl;
        if (leg.StarboardChannelLimitMetres is { } stbdCl) proto.StarboardChannelLimitM = stbdCl;
        if (leg.SafetyContourMetres is { } contour) proto.SafetyContourM = contour;
        if (leg.SafetyDepthMetres is { } depth) proto.SafetyDepthM = depth;
        if (leg.SogMinKnots is { } sogMin) proto.SogMinKn = sogMin;
        if (leg.SogMaxKnots is { } sogMax) proto.SogMaxKn = sogMax;
        if (leg.DraftMetres is { } draft) proto.DraftM = draft;
        if (leg.StaticUkcMetres is { } staticUkc) proto.StaticUkcM = staticUkc;
        if (leg.DynamicUkcMetres is { } dynamicUkc) proto.DynamicUkcM = dynamicUkc;
        if (leg.SafetyMarginMetres is { } margin) proto.SafetyMarginM = margin;
        return proto;
    }
}
