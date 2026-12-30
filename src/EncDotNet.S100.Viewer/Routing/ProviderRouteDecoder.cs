using System.Text;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Datasets.S421.DataModel;
using EncDotNet.S100.Routes.Rtz;

namespace EncDotNet.S100.Viewer.Routing;

/// <summary>
/// Shared decoder turning external provider route payloads (structured
/// waypoints/legs, raw RTZ XML, or raw S-421 GML bytes) into viewer
/// <see cref="Route"/> instances. Used by both <c>RouteSyncService</c>
/// (<c>routes.provider.v1</c>) and <c>VoyageBindingService</c>
/// (<c>fleet.provider.v1</c> voyage assignments).
/// </summary>
internal static class ProviderRouteDecoder
{
    /// <summary>Builds the deterministic viewer <see cref="Route.Id"/> for a provider route.</summary>
    public static string BuildRouteId(string providerId, string routeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(routeId);
        return $"provider:{providerId}:{routeId}";
    }

    /// <summary>
    /// Decodes an <see cref="AddinContributedRoute"/> into a read-only viewer
    /// <see cref="Route"/> marked with <see cref="RouteSourceKind.Provider"/>,
    /// or <see langword="null"/> when the payload cannot be decoded into at
    /// least two waypoints.
    /// </summary>
    public static Route? Decode(
        string providerId,
        string providerName,
        AddinContributedRoute contributed,
        DateTimeOffset? syncedAt,
        bool isStale = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentNullException.ThrowIfNull(contributed);

        var viewerRouteId = BuildRouteId(providerId, contributed.RouteId);
        var category = contributed.Category == AddinRouteCategory.Unspecified
            ? null
            : contributed.Category.ToString();

        Route? route;
        string format;
        string? formatVersion = null;
        int? edition = contributed.Edition;
        int? status = null;

        if (contributed.Waypoints.Count >= 2)
        {
            route = DecodeStructured(viewerRouteId, contributed);
            format = RouteSourceFormats.Provider;
        }
        else if (!string.IsNullOrWhiteSpace(contributed.RtzXml)
            && TryDecodeRtzInternal(contributed.RtzXml, viewerRouteId, contributed.Name) is { } rtzDecoded)
        {
            route = rtzDecoded.Route;
            format = RouteSourceFormats.Rtz;
            formatVersion = rtzDecoded.Version;
            OverlayCatalogFields(route, contributed);
        }
        else if (!contributed.S421Payload.IsEmpty
            && TryDecodeS421Internal(contributed.S421Payload, viewerRouteId, contributed.Name) is { } s421Decoded)
        {
            route = s421Decoded.Route;
            format = RouteSourceFormats.S421;
            formatVersion = s421Decoded.FormatVersion ?? "1.0";
            edition ??= s421Decoded.Edition;
            status = s421Decoded.Status;
            OverlayCatalogFields(route, contributed);
        }
        else
        {
            return null;
        }

        if (route.Waypoints.Count < 2)
            return null;

        var source = RouteSource.ForProvider(
            providerId: providerId,
            providerName: string.IsNullOrWhiteSpace(providerName) ? providerId : providerName,
            routeId: contributed.RouteId,
            format: format,
            formatVersion: formatVersion,
            edition: edition,
            status: status,
            group: contributed.Group,
            category: category,
            tags: contributed.Tags,
            fleetIds: contributed.FleetIds,
            isBidirectional: contributed.IsBidirectional,
            lastSyncedAt: syncedAt,
            isStale: isStale,
            updatedAt: contributed.UpdatedAt);

        route.MarkReceived(source, RouteDisplayMode.Planning);
        return route;
    }

    /// <summary>Decodes raw RTZ XML into an editable <see cref="Route"/>, or <see langword="null"/> on failure.</summary>
    public static Route? TryDecodeRtzXml(string? rtzXml, string routeId, string? fallbackName = null)
        => string.IsNullOrWhiteSpace(rtzXml)
            ? null
            : TryDecodeRtzInternal(rtzXml, routeId, fallbackName)?.Route;

    /// <summary>Decodes raw S-421 GML bytes into an editable <see cref="Route"/>, or <see langword="null"/> on failure.</summary>
    public static Route? TryDecodeS421Payload(ReadOnlyMemory<byte> payload, string routeId, string? fallbackName = null)
        => payload.IsEmpty
            ? null
            : TryDecodeS421Internal(payload, routeId, fallbackName)?.Route;

    private static Route DecodeStructured(string viewerRouteId, AddinContributedRoute contributed)
    {
        var route = new Route(viewerRouteId, contributed.Name);
        route.Info.Author = contributed.Author;
        route.Info.Description = contributed.Description;
        route.Info.DeparturePortId = contributed.DeparturePortId;
        route.Info.ArrivalPortId = contributed.ArrivalPortId;
        route.Info.ValidityStart = contributed.ValidityStart;
        route.Info.ValidityEnd = contributed.ValidityEnd;

        ApplyDefaults(route.Passage, contributed.Defaults, overwriteExisting: true);

        foreach (var wp in contributed.Waypoints)
        {
            var waypoint = route.AppendWaypoint(wp.Position);
            waypoint.Number = wp.Number;
            waypoint.Name = wp.Name;
            waypoint.Fixed = wp.Fixed;
            waypoint.TurnRadiusNm = wp.TurnRadiusNm;
        }

        var legCount = Math.Min(route.Legs.Count, contributed.Legs.Count);
        for (var i = 0; i < legCount; i++)
        {
            var src = contributed.Legs[i];
            var leg = route.Legs[i];
            leg.GeometryType = src.Geometry == AddinRouteLegGeometry.Geodesic
                ? RouteLegGeometryType.Geodesic
                : RouteLegGeometryType.Loxodrome;
            leg.PortChannelLimitMeters = src.PortChannelLimitMetres;
            leg.StarboardChannelLimitMeters = src.StarboardChannelLimitMetres;
            leg.SafetyContourMeters = src.SafetyContourMetres;
            leg.SafetyDepthMeters = src.SafetyDepthMetres;
            leg.SpeedOverGroundMinKnots = src.SogMinKnots;
            leg.SpeedOverGroundMaxKnots = src.SogMaxKnots;
            leg.DynamicUnderKeelClearanceMeters = src.DynamicUkcMetres;
            leg.SafetyMarginMeters = src.SafetyMarginMetres;
            leg.Note = src.Note;

            SetOverrideIfDistinct(route, i, RoutePassageField.Speed, src.PlannedSpeedKnots);
            SetOverrideIfDistinct(route, i, RoutePassageField.PortCrossTrack, src.PortCrossTrackMetres);
            SetOverrideIfDistinct(route, i, RoutePassageField.StarboardCrossTrack, src.StarboardCrossTrackMetres);
            SetOverrideIfDistinct(route, i, RoutePassageField.Draft, src.DraftMetres);
            SetOverrideIfDistinct(route, i, RoutePassageField.RequiredUkc, src.StaticUkcMetres);
        }

        return route;
    }

    private static (Route Route, string? Version)? TryDecodeRtzInternal(string rtzXml, string routeId, string? fallbackName)
    {
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(rtzXml));
            var rtz = RtzReader.Read(stream);
            var route = RouteRtzMapping.FromRtz(rtz, routeId);
            if (route.Waypoints.Count < 2)
                return null;
            if (!string.IsNullOrWhiteSpace(fallbackName) && string.IsNullOrWhiteSpace(route.Name))
                route.Name = fallbackName;
            route.Preserved = RouteRtzMapping.Preserve(rtz);
            return (route, rtz.Version);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or InvalidOperationException or System.Xml.XmlException)
        {
            return null;
        }
    }

    private static (Route Route, string? FormatVersion, int? Edition, int? Status)? TryDecodeS421Internal(
        ReadOnlyMemory<byte> payload,
        string routeId,
        string? fallbackName)
    {
        try
        {
            using var stream = new MemoryStream(payload.ToArray(), writable: false);
            var dataset = S421Dataset.Open(stream);
            var s421 = S421RoutePlan.From(dataset, out _).Route;
            if (s421.Waypoints.Count < 2)
                return null;
            var route = RouteS421Mapping.FromS421(s421, routeId);
            if (!string.IsNullOrWhiteSpace(fallbackName) && string.IsNullOrWhiteSpace(route.Name))
                route.Name = fallbackName;
            route.Preserved = RouteS421Mapping.Preserve(s421);
            return (route, s421.FormatVersion, s421.EditionNumber, s421.Info?.Status);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or InvalidOperationException or System.Xml.XmlException)
        {
            return null;
        }
    }

    private static void OverlayCatalogFields(Route route, AddinContributedRoute contributed)
    {
        if (!string.IsNullOrWhiteSpace(contributed.Name))
            route.Info.Name = contributed.Name;
        if (!string.IsNullOrWhiteSpace(contributed.Author))
            route.Info.Author = contributed.Author;
        if (!string.IsNullOrWhiteSpace(contributed.Description))
            route.Info.Description = contributed.Description;
        if (!string.IsNullOrWhiteSpace(contributed.DeparturePortId))
            route.Info.DeparturePortId = contributed.DeparturePortId;
        if (!string.IsNullOrWhiteSpace(contributed.ArrivalPortId))
            route.Info.ArrivalPortId = contributed.ArrivalPortId;
        if (contributed.ValidityStart.HasValue)
            route.Info.ValidityStart = contributed.ValidityStart;
        if (contributed.ValidityEnd.HasValue)
            route.Info.ValidityEnd = contributed.ValidityEnd;

        ApplyDefaults(route.Passage, contributed.Defaults, overwriteExisting: false);
    }

    private static void ApplyDefaults(RoutePassage passage, AddinRoutePassageDefaults? defaults, bool overwriteExisting)
    {
        if (defaults is null)
            return;

        if (defaults.PlannedSpeedKnots.HasValue && (overwriteExisting || passage.SpeedKnots is null))
            passage.SpeedKnots = defaults.PlannedSpeedKnots;
        if (defaults.PortCrossTrackMetres.HasValue && (overwriteExisting || passage.PortCrossTrackMeters is null))
            passage.PortCrossTrackMeters = defaults.PortCrossTrackMetres;
        if (defaults.StarboardCrossTrackMetres.HasValue && (overwriteExisting || passage.StarboardCrossTrackMeters is null))
            passage.StarboardCrossTrackMeters = defaults.StarboardCrossTrackMetres;
        if (defaults.DraftMetres.HasValue && (overwriteExisting || passage.DraftMeters is null))
            passage.DraftMeters = defaults.DraftMetres;
        if (defaults.SquatMetres.HasValue && (overwriteExisting || passage.SquatMeters is null))
            passage.SquatMeters = defaults.SquatMetres;
        if (defaults.RequiredUkcMetres.HasValue && (overwriteExisting || passage.RequiredUkcMeters is null))
            passage.RequiredUkcMeters = defaults.RequiredUkcMetres;
        if (defaults.AirDraftMetres.HasValue && (overwriteExisting || passage.AirDraftMeters is null))
            passage.AirDraftMeters = defaults.AirDraftMetres;
        if (defaults.RequiredAirGapMetres.HasValue && (overwriteExisting || passage.RequiredAirGapMeters is null))
            passage.RequiredAirGapMeters = defaults.RequiredAirGapMetres;
    }

    private static void SetOverrideIfDistinct(Route route, int legIndex, RoutePassageField field, double? value)
    {
        if (!value.HasValue)
            return;
        if (route.Passage.Get(field) == value)
            return;
        route.Legs[legIndex].SetOverride(field, value);
    }
}
