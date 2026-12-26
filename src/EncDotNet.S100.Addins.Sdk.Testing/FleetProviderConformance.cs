using System.Globalization;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Checks an add-in's <c>fleet.provider.v1</c> service for the behaviour the
/// host relies on but the <c>.proto</c> file doesn't state.
/// </summary>
/// <remarks>
/// <para>The checks:</para>
/// <list type="bullet">
/// <item><description><c>GetCapabilities</c> answers without options and names the provider;</description></item>
/// <item><description>a call whose first command isn't <c>subscribe</c> ends with <c>INVALID_ARGUMENT</c>;</description></item>
/// <item><description>the first message of <c>Stream</c> carries a status;</description></item>
/// <item><description>a fleet snapshot or an error status arrives;</description></item>
/// <item><description>each fleet, vessel profile, and voyage assignment is well formed;</description></item>
/// <item><description>sending <c>Refresh</c> doesn't end the call.</description></item>
/// </list>
/// </remarks>
public static class FleetProviderConformance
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
        var client = new FleetTestClient(channel);
        var run = new ConformanceRun("fleet.provider.v1");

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
            await FleetTestClient.RefreshAsync(badStream, "conformance", cancellationToken).ConfigureAwait(false);
            return await ConformanceChecks.ExpectInvalidArgumentAsync(badStream, options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await using var stream = await client.SubscribeAsync(options.Config, cancellationToken).ConfigureAwait(false);
        FleetServerEvent? first = null;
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

        static bool HasSnapshotOrError(FleetServerEvent evt) =>
            evt.IsFullSnapshot || evt.Fleets.Count > 0 || evt.Status is { State: FleetStreamState.Error };

        var events = first is not null && HasSnapshotOrError(first)
            ? await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false)
            : await ConformanceChecks.ObserveAsync(stream, options, HasSnapshotOrError, cancellationToken).ConfigureAwait(false);
        List<FleetServerEvent> all = first is null ? [.. events] : [first, .. events];

        var hasSnapshot = all.Any(evt => evt.IsFullSnapshot || evt.Fleets.Count > 0);
        var failed = all.LastOrDefault(evt => evt.Status is not null)?.Status is { State: FleetStreamState.Error };
        await run.CheckAsync("A fleet snapshot or error status arrives", () => Task.FromResult(
            hasSnapshot || failed ? null
            : $"Neither a fleet snapshot nor an error status arrived in {options.ObserveFor + options.ResponseTimeout}.")).ConfigureAwait(false);

        await run.CheckAsync("Each fleet, vessel and voyage is well formed", () => Task.FromResult(CheckEvents(all))).ConfigureAwait(false);

        await run.CheckAsync("Sending Refresh doesn't end the call", async () =>
        {
            await FleetTestClient.RefreshAsync(stream, "conformance", cancellationToken).ConfigureAwait(false);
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

    private static string? CheckEvents(IReadOnlyList<FleetServerEvent> events)
    {
        foreach (var evt in events)
        {
            foreach (var fleet in evt.Fleets)
            {
                if (CheckFleet(fleet) is { } fleetProblem)
                {
                    return fleetProblem;
                }
            }

            foreach (var voyage in evt.Voyages)
            {
                if (CheckVoyage(voyage) is { } voyageProblem)
                {
                    return voyageProblem;
                }
            }
        }

        return null;
    }

    private static string? CheckFleet(FleetDefinitionProto fleet)
    {
        if (string.IsNullOrWhiteSpace(fleet.Id) || fleet.Id.Length > MaxIdLength)
        {
            return $"A fleet's id has {fleet.Id.Length} characters; it must have from 1 to {MaxIdLength}.";
        }

        if (string.IsNullOrWhiteSpace(fleet.Name) || fleet.Name.Length > MaxNameLength)
        {
            return $"Fleet '{fleet.Id}' has a name of {fleet.Name.Length} characters; it must have from 1 to {MaxNameLength}.";
        }

        for (var i = 0; i < fleet.Vessels.Count; i++)
        {
            if (CheckVessel(fleet.Id, i, fleet.Vessels[i]) is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    private static string? CheckVessel(string fleetId, int index, FleetVesselProfileProto vessel)
    {
        if (!vessel.HasImo && !vessel.HasBoundMmsi)
        {
            return $"Vessel {index} in fleet '{fleetId}' has neither imo nor bound_mmsi.";
        }

        if (vessel.HasImo && !IsValidImo(vessel.Imo))
        {
            return $"Vessel {index} in fleet '{fleetId}' has invalid IMO '{vessel.Imo}'.";
        }

        if (vessel.HasBoundMmsi && vessel.BoundMmsi <= 0)
        {
            return $"Vessel {index} in fleet '{fleetId}' has invalid bound_mmsi '{vessel.BoundMmsi}'.";
        }

        if (CheckOptionalNonNegative(vessel.HasLengthOverallM, vessel.LengthOverallM, "length_overall_m") is { } loa)
        {
            return $"Vessel {index} in fleet '{fleetId}': {loa}";
        }

        if (CheckOptionalNonNegative(vessel.HasBeamM, vessel.BeamM, "beam_m") is { } beam)
        {
            return $"Vessel {index} in fleet '{fleetId}': {beam}";
        }

        if (CheckOptionalNonNegative(vessel.HasDesignDraughtM, vessel.DesignDraughtM, "design_draught_m") is { } draught)
        {
            return $"Vessel {index} in fleet '{fleetId}': {draught}";
        }

        if (CheckOptionalNonNegative(vessel.HasSquatAllowanceM, vessel.SquatAllowanceM, "squat_allowance_m") is { } squat)
        {
            return $"Vessel {index} in fleet '{fleetId}': {squat}";
        }

        if (CheckOptionalNonNegative(vessel.HasRequiredUkcM, vessel.RequiredUkcM, "required_ukc_m") is { } ukc)
        {
            return $"Vessel {index} in fleet '{fleetId}': {ukc}";
        }

        if (CheckOptionalNonNegative(vessel.HasAirDraftM, vessel.AirDraftM, "air_draft_m") is { } airDraft)
        {
            return $"Vessel {index} in fleet '{fleetId}': {airDraft}";
        }

        if (CheckOptionalNonNegative(vessel.HasRequiredAirGapM, vessel.RequiredAirGapM, "required_air_gap_m") is { } airGap)
        {
            return $"Vessel {index} in fleet '{fleetId}': {airGap}";
        }

        if (CheckOptionalNonNegative(vessel.HasMaxWindMps, vessel.MaxWindMps, "max_wind_mps") is { } maxWind)
        {
            return $"Vessel {index} in fleet '{fleetId}': {maxWind}";
        }

        if (CheckOptionalNonNegative(vessel.HasMaxWaveM, vessel.MaxWaveM, "max_wave_m") is { } maxWave)
        {
            return $"Vessel {index} in fleet '{fleetId}': {maxWave}";
        }

        return null;
    }

    private static string? CheckVoyage(FleetVoyageAssignmentProto voyage)
    {
        if (!IsValidVesselKey(voyage.VesselKey))
        {
            return $"Voyage has invalid vessel_key '{voyage.VesselKey}'.";
        }

        if (string.IsNullOrWhiteSpace(voyage.RouteId) || voyage.RouteId.Length > MaxIdLength)
        {
            return $"Voyage for '{voyage.VesselKey}' has a route_id of {voyage.RouteId.Length} characters; it must have from 1 to {MaxIdLength}.";
        }

        for (var i = 0; i < voyage.Waypoints.Count; i++)
        {
            var wp = voyage.Waypoints[i];
            if (!ConformanceChecks.IsValidPosition(wp.Latitude, wp.Longitude))
            {
                return $"Voyage '{voyage.RouteId}' waypoint {i} is at ({wp.Latitude}, {wp.Longitude}), out of range.";
            }

            if (wp.HasPlannedSpeedKn && (!double.IsFinite(wp.PlannedSpeedKn) || wp.PlannedSpeedKn <= 0))
            {
                return $"Voyage '{voyage.RouteId}' waypoint {i} has non-positive planned_speed_kn {wp.PlannedSpeedKn}.";
            }

            if (CheckOptionalNonNegative(wp.HasLegXtdPortM, wp.LegXtdPortM, "leg_xtd_port_m") is { } port)
            {
                return $"Voyage '{voyage.RouteId}' waypoint {i}: {port}";
            }

            if (CheckOptionalNonNegative(wp.HasLegXtdStbdM, wp.LegXtdStbdM, "leg_xtd_stbd_m") is { } stbd)
            {
                return $"Voyage '{voyage.RouteId}' waypoint {i}: {stbd}";
            }
        }

        return null;
    }

    private static string? CheckOptionalNonNegative(bool hasValue, double value, string name) =>
        hasValue && (!double.IsFinite(value) || value < 0)
            ? $"{name} is {value}; it must be finite and non-negative."
            : null;

    private static bool IsValidImo(int value)
    {
        if (value is < 1_000_000 or > 9_999_999)
        {
            return false;
        }

        var checkDigit = value % 10;
        var remaining = value / 10;
        var sum = 0;
        for (var weight = 2; weight <= 7; weight++)
        {
            sum += (remaining % 10) * weight;
            remaining /= 10;
        }

        return (sum % 10) == checkDigit;
    }

    private static bool IsValidVesselKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith("imo:", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(trimmed[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var imo) && IsValidImo(imo);
        }

        if (trimmed.StartsWith("mmsi:", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(trimmed[5..], NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi) && mmsi > 0;
        }

        return false;
    }
}
