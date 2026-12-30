using EncDotNet.S100.Addins.Protocol.Routes.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Checks an add-in's <c>routes.provider.v1</c> service for the behaviour the
/// host relies on but the <c>.proto</c> file doesn't state.
/// </summary>
/// <remarks>
/// <para>The checks:</para>
/// <list type="bullet">
/// <item><description><c>GetCapabilities</c> answers without options and names the provider;</description></item>
/// <item><description>a call whose first command isn't <c>subscribe</c> ends with <c>INVALID_ARGUMENT</c>;</description></item>
/// <item><description>the first message of <c>Stream</c> carries a status;</description></item>
/// <item><description>a route snapshot or an error status arrives;</description></item>
/// <item><description>each contributed route, waypoint, and leg is well formed;</description></item>
/// <item><description>sending <c>Refresh</c> doesn't end the call.</description></item>
/// </list>
/// </remarks>
public static class RouteProviderConformance
{
    private const int MaxIdLength = 128;
    private const int MaxNameLength = 200;

    /// <summary>Runs the checks.</summary>
    /// <param name="channel">The channel to the add-in.</param>
    /// <param name="options">How to talk to the add-in; the defaults when <c>null</c>.</param>
    /// <param name="cancellationToken">Stops the checks.</param>
    /// <returns>The report.</returns>
    public static async Task<AddinConformanceReport> RunAsync(
        ChannelBase channel,
        AddinConformanceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        options ??= new AddinConformanceOptions();
        var client = new RouteTestClient(channel);
        var run = new ConformanceRun("routes.provider.v1");

        await run.CheckAsync("GetCapabilities answers without options and names the provider", async () =>
        {
            var capabilities = await client.GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(capabilities.ProviderName))
            {
                return "provider_name is empty.";
            }

            return capabilities.RecommendedSyncIntervalSeconds < 0
                ? $"recommended_sync_interval_seconds is {capabilities.RecommendedSyncIntervalSeconds}; it must not be negative."
                : null;
        }).ConfigureAwait(false);

        await run.CheckAsync("A call that doesn't subscribe first ends with INVALID_ARGUMENT", async () =>
        {
            await using var badStream = client.Open();
            await RouteTestClient.RefreshAsync(badStream, "conformance", cancellationToken).ConfigureAwait(false);
            return await ConformanceChecks.ExpectInvalidArgumentAsync(badStream, options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await using var stream = await client.SubscribeAsync(options.Config, cancellationToken).ConfigureAwait(false);
        RouteServerEvent? first = null;
        await run.CheckAsync("The first message carries a status", async () =>
        {
            first = await stream.NextAsync(options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
            return first switch
            {
                null => $"Nothing arrived in {options.ResponseTimeout}.",
                { Status: null } => "The first message has no status.",
                _ => null,
            };
        }).ConfigureAwait(false);

        static bool HasSnapshotOrError(RouteServerEvent evt) =>
            evt.IsFullSnapshot || evt.Routes.Count > 0 || evt.Status is { State: RouteStreamState.Error };

        var events = first is not null && HasSnapshotOrError(first)
            ? await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false)
            : await ConformanceChecks.ObserveAsync(stream, options, HasSnapshotOrError, cancellationToken).ConfigureAwait(false);
        List<RouteServerEvent> all = first is null ? [.. events] : [first, .. events];

        var hasSnapshot = all.Any(evt => evt.IsFullSnapshot || evt.Routes.Count > 0);
        var failed = all.LastOrDefault(evt => evt.Status is not null)?.Status is { State: RouteStreamState.Error };
        await run.CheckAsync("A route snapshot or error status arrives", () => Task.FromResult(
            hasSnapshot || failed ? null
            : $"Neither a route snapshot nor an error status arrived in {options.ObserveFor + options.ResponseTimeout}.")).ConfigureAwait(false);

        await run.CheckAsync("Each route, waypoint and leg is well formed", () => Task.FromResult(CheckEvents(all))).ConfigureAwait(false);

        await run.CheckAsync("Sending Refresh doesn't end the call", async () =>
        {
            await RouteTestClient.RefreshAsync(stream, "conformance", cancellationToken).ConfigureAwait(false);
            try
            {
                await stream.ReadForAsync(options.SettleTime, cancellationToken).ConfigureAwait(false);
            }
            catch (RpcException ex)
            {
                return $"The call ended with {ex.StatusCode}: {ex.Status.Detail}";
            }

            return stream.IsCompleted ? "The call ended." : null;
        }).ConfigureAwait(false);

        return run.ToReport();
    }

    private static string? CheckEvents(IReadOnlyList<RouteServerEvent> events)
    {
        foreach (var evt in events)
        {
            foreach (var route in evt.Routes)
            {
                if (CheckRoute(route) is { } problem)
                {
                    return problem;
                }
            }
        }

        return null;
    }

    private static string? CheckRoute(ContributedRouteProto route)
    {
        if (string.IsNullOrWhiteSpace(route.RouteId) || route.RouteId.Length > MaxIdLength)
        {
            return $"A route's route_id has {route.RouteId.Length} characters; it must have from 1 to {MaxIdLength}.";
        }

        if (string.IsNullOrWhiteSpace(route.Name) || route.Name.Length > MaxNameLength)
        {
            return $"Route '{route.RouteId}' has a name of {route.Name.Length} characters; it must have from 1 to {MaxNameLength}.";
        }

        if (route.HasEdition && route.Edition < 0)
        {
            return $"Route '{route.RouteId}' has negative edition {route.Edition}.";
        }

        var hasWaypoints = route.Waypoints.Count > 0;
        var hasRtz = route.HasRtzXml && !string.IsNullOrWhiteSpace(route.RtzXml);
        var hasS421 = route.HasS421Payload && route.S421Payload.Length > 0;

        if (!hasWaypoints && !hasRtz && !hasS421)
        {
            return $"Route '{route.RouteId}' supplies no waypoints, rtz_xml, or s421_payload.";
        }

        if (hasWaypoints && route.Waypoints.Count < 2)
        {
            return $"Route '{route.RouteId}' has fewer than 2 waypoints.";
        }

        if (route.Legs.Count > 0 && route.Legs.Count != route.Waypoints.Count - 1)
        {
            return $"Route '{route.RouteId}' has {route.Legs.Count} legs for {route.Waypoints.Count} waypoints.";
        }

        if (route.Defaults is { } d)
        {
            if (CheckOptionalPositive(d.HasPlannedSpeedKn, d.PlannedSpeedKn, "planned_speed_kn") is { } s) return $"Route '{route.RouteId}' defaults: {s}";
            if (CheckOptionalNonNegative(d.HasPortXtdM, d.PortXtdM, "port_xtd_m") is { } px) return $"Route '{route.RouteId}' defaults: {px}";
            if (CheckOptionalNonNegative(d.HasStarboardXtdM, d.StarboardXtdM, "starboard_xtd_m") is { } sx) return $"Route '{route.RouteId}' defaults: {sx}";
            if (CheckOptionalNonNegative(d.HasDraftM, d.DraftM, "draft_m") is { } dr) return $"Route '{route.RouteId}' defaults: {dr}";
            if (CheckOptionalNonNegative(d.HasSquatM, d.SquatM, "squat_m") is { } sq) return $"Route '{route.RouteId}' defaults: {sq}";
            if (CheckOptionalNonNegative(d.HasRequiredUkcM, d.RequiredUkcM, "required_ukc_m") is { } ukc) return $"Route '{route.RouteId}' defaults: {ukc}";
            if (CheckOptionalNonNegative(d.HasAirDraftM, d.AirDraftM, "air_draft_m") is { } ad) return $"Route '{route.RouteId}' defaults: {ad}";
            if (CheckOptionalNonNegative(d.HasRequiredAirGapM, d.RequiredAirGapM, "required_air_gap_m") is { } ag) return $"Route '{route.RouteId}' defaults: {ag}";
        }

        for (var i = 0; i < route.Waypoints.Count; i++)
        {
            var wp = route.Waypoints[i];
            if (!ConformanceChecks.IsValidPosition(wp.Latitude, wp.Longitude))
            {
                return $"Route '{route.RouteId}' waypoint {i} is at ({wp.Latitude}, {wp.Longitude}), out of range.";
            }

            if (CheckOptionalNonNegative(wp.HasTurnRadiusNm, wp.TurnRadiusNm, "turn_radius_nm") is { } tr)
            {
                return $"Route '{route.RouteId}' waypoint {i}: {tr}";
            }
        }

        for (var i = 0; i < route.Legs.Count; i++)
        {
            var leg = route.Legs[i];
            if (CheckOptionalPositive(leg.HasPlannedSpeedKn, leg.PlannedSpeedKn, "planned_speed_kn") is { } s) return $"Route '{route.RouteId}' leg {i}: {s}";
            if (CheckOptionalNonNegative(leg.HasPortXtdM, leg.PortXtdM, "port_xtd_m") is { } px) return $"Route '{route.RouteId}' leg {i}: {px}";
            if (CheckOptionalNonNegative(leg.HasStarboardXtdM, leg.StarboardXtdM, "starboard_xtd_m") is { } sx) return $"Route '{route.RouteId}' leg {i}: {sx}";
            if (CheckOptionalNonNegative(leg.HasPortChannelLimitM, leg.PortChannelLimitM, "port_channel_limit_m") is { } pcl) return $"Route '{route.RouteId}' leg {i}: {pcl}";
            if (CheckOptionalNonNegative(leg.HasStarboardChannelLimitM, leg.StarboardChannelLimitM, "starboard_channel_limit_m") is { } scl) return $"Route '{route.RouteId}' leg {i}: {scl}";
            if (CheckOptionalNonNegative(leg.HasSafetyContourM, leg.SafetyContourM, "safety_contour_m") is { } sc) return $"Route '{route.RouteId}' leg {i}: {sc}";
            if (CheckOptionalNonNegative(leg.HasSafetyDepthM, leg.SafetyDepthM, "safety_depth_m") is { } sd) return $"Route '{route.RouteId}' leg {i}: {sd}";
            if (CheckOptionalNonNegative(leg.HasSogMinKn, leg.SogMinKn, "sog_min_kn") is { } smin) return $"Route '{route.RouteId}' leg {i}: {smin}";
            if (CheckOptionalPositive(leg.HasSogMaxKn, leg.SogMaxKn, "sog_max_kn") is { } smax) return $"Route '{route.RouteId}' leg {i}: {smax}";
            if (CheckOptionalNonNegative(leg.HasDraftM, leg.DraftM, "draft_m") is { } dr) return $"Route '{route.RouteId}' leg {i}: {dr}";
            if (CheckOptionalNonNegative(leg.HasStaticUkcM, leg.StaticUkcM, "static_ukc_m") is { } su) return $"Route '{route.RouteId}' leg {i}: {su}";
            if (CheckOptionalNonNegative(leg.HasDynamicUkcM, leg.DynamicUkcM, "dynamic_ukc_m") is { } du) return $"Route '{route.RouteId}' leg {i}: {du}";
            if (CheckOptionalNonNegative(leg.HasSafetyMarginM, leg.SafetyMarginM, "safety_margin_m") is { } sm) return $"Route '{route.RouteId}' leg {i}: {sm}";
        }

        return null;
    }

    private static string? CheckOptionalPositive(bool hasValue, double value, string name) =>
        hasValue && (!double.IsFinite(value) || value <= 0)
            ? $"{name} is {value}; it must be finite and positive."
            : null;

    private static string? CheckOptionalNonNegative(bool hasValue, double value, string name) =>
        hasValue && (!double.IsFinite(value) || value < 0)
            ? $"{name} is {value}; it must be finite and non-negative."
            : null;
}
