using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Mcp.Tools.Fleet;

/// <summary>Lists the fleets (MCP <c>list_fleets</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class ListFleetsTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_fleets";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Lists them.</summary>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<ListFleetsResult>> InvokeAsync(CancellationToken ct = default)
    {
        var now = await _host.ReadAsync(ct).ConfigureAwait(false);
        return ToolResult<ListFleetsResult>.Ok(new ListFleetsResult([.. now.Fleets.Select(f => FleetDtos.Fleet(f, now))]));
    }
}

/// <summary>Creates or changes a fleet (MCP <c>upsert_fleet</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class UpsertFleetTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "upsert_fleet";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Writes it.</summary>
    /// <param name="fleetId">The fleet to change, or <see langword="null"/> to create one.</param>
    /// <param name="name">Its name; needed to create one.</param>
    /// <param name="shortLabel">Its short label, or <see langword="null"/> to leave it.</param>
    /// <param name="vessels">All its vessels, or <see langword="null"/> to leave them.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<UpsertFleetResult>> InvokeAsync(
        string? fleetId,
        string? name,
        string? shortLabel,
        IReadOnlyList<FleetVesselArgument>? vessels,
        CancellationToken ct = default)
    {
        FleetDefinition? existing = null;
        if (!string.IsNullOrWhiteSpace(fleetId))
        {
            existing = (await _host.ReadAsync(ct).ConfigureAwait(false)).Fleets.FirstOrDefault(f => f.Fleet.Id == fleetId.Trim())?.Fleet;
            if (existing is null)
                return ToolResult<UpsertFleetResult>.Err(new FleetNotFound(fleetId.Trim()));
            if (existing.IsReadOnly)
                return ToolResult<UpsertFleetResult>.Err(new InvalidArgument("fleetId", $"'{existing.Name}' can't be changed"));
        }

        var newName = string.IsNullOrWhiteSpace(name) ? existing?.Name : name.Trim();
        if (newName is null)
            return ToolResult<UpsertFleetResult>.Err(new InvalidArgument("name", "a new fleet needs a name"));

        List<VesselProfile>? profiles = null;
        if (vessels is not null)
        {
            profiles = [];
            foreach (var argument in vessels)
            {
                if (FleetVessels.TryApply(argument, existing?.Vessels ?? [], out var profile) is { } invalid)
                    return ToolResult<UpsertFleetResult>.Err(invalid);
                if (profiles.Any(p => p.Key == profile!.Key))
                    return ToolResult<UpsertFleetResult>.Err(new InvalidArgument("vessels", $"'{profile!.Key}' is in the list twice"));
                profiles.Add(profile!);
            }
        }

        var saved = await _host.SaveFleetAsync(
            new FleetChange(existing?.Id, newName, shortLabel is null ? existing?.ShortLabel : NullIfBlank(shortLabel), profiles), ct).ConfigureAwait(false);
        return ToolResult<UpsertFleetResult>.Ok(new UpsertFleetResult(existing is null, FleetDtos.Saved(saved, await _host.ReadAsync(ct).ConfigureAwait(false))));
    }

    private static string? NullIfBlank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Adds a vessel to a fleet, or changes one in it (MCP <c>add_fleet_vessel</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class AddFleetVesselTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "add_fleet_vessel";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Writes it.</summary>
    /// <param name="fleetId">The fleet.</param>
    /// <param name="vessel">The vessel; omitted values keep what it already has.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<AddFleetVesselResult>> InvokeAsync(string fleetId, FleetVesselArgument vessel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (string.IsNullOrWhiteSpace(fleetId))
            return ToolResult<AddFleetVesselResult>.Err(new InvalidArgument("fleetId", "give a fleet's id"));
        var id = fleetId.Trim();
        var fleet = (await _host.ReadAsync(ct).ConfigureAwait(false)).Fleets.FirstOrDefault(f => f.Fleet.Id == id)?.Fleet;
        if (fleet is null)
            return ToolResult<AddFleetVesselResult>.Err(new FleetNotFound(id));
        if (fleet.IsReadOnly)
            return ToolResult<AddFleetVesselResult>.Err(new InvalidArgument("fleetId", $"'{fleet.Name}' can't be changed"));
        if (FleetVessels.TryApply(vessel, fleet.Vessels, out var profile) is { } invalid)
            return ToolResult<AddFleetVesselResult>.Err(invalid);

        var key = profile!.Key;
        var isNew = fleet.Vessels.All(v => v.Key != key);
        var saved = await _host.SaveVesselAsync(id, profile, ct).ConfigureAwait(false);
        var written = saved.Vessels.FirstOrDefault(v => v.Key == key) ?? profile;
        return ToolResult<AddFleetVesselResult>.Ok(new AddFleetVesselResult(isNew, id, FleetDtos.Vessel(written, await _host.ReadAsync(ct).ConfigureAwait(false))));
    }
}

/// <summary>Reports every fleet vessel's AIS status (MCP <c>get_fleet_status</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class GetFleetStatusTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_fleet_status";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Reports it.</summary>
    /// <param name="fleetId">One fleet, or <see langword="null"/> for all of them.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<FleetStatusResult>> InvokeAsync(string? fleetId, CancellationToken ct = default)
    {
        var now = await _host.ReadAsync(ct).ConfigureAwait(false);
        return FleetVessels.InFleet(now, fleetId, out var fleets) is { } missing
            ? ToolResult<FleetStatusResult>.Err(missing)
            : ToolResult<FleetStatusResult>.Ok(new FleetStatusResult(now.Time, now.Sources, [.. fleets.Select(f => FleetDtos.Status(f, now))]));
    }
}

/// <summary>Puts a fleet vessel on a route (MCP <c>assign_voyage</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class AssignVoyageTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "assign_voyage";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Assigns it.</summary>
    /// <param name="vessel">The vessel: a key, IMO number, MMSI or name.</param>
    /// <param name="route">The route, as the host names it.</param>
    /// <param name="clear">True to take the vessel off its route instead.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<AssignVoyageResult>> InvokeAsync(string vessel, string? route, bool? clear, CancellationToken ct = default)
    {
        var hasRoute = !string.IsNullOrWhiteSpace(route);
        if (hasRoute == (clear ?? false))
            return ToolResult<AssignVoyageResult>.Err(new InvalidArgument("route", "give a route, or clear: true to take the vessel off its route"));
        if (FleetVessels.Find(await _host.ReadAsync(ct).ConfigureAwait(false), vessel, out var member) is { } missing)
            return ToolResult<AssignVoyageResult>.Err(missing);

        var key = member!.Profile.Key;
        var result = await _host.AssignVoyageAsync(key, hasRoute ? route!.Trim() : null, ct).ConfigureAwait(false);
        if (result.TryGetError(out var error))
            return ToolResult<AssignVoyageResult>.Err(error!);
        result.TryGetValue(out var voyage);
        return ToolResult<AssignVoyageResult>.Ok(new AssignVoyageResult(key.Value, voyage is null ? null : FleetDtos.Voyage(voyage, await _host.ReadAsync(ct).ConfigureAwait(false))));
    }
}

/// <summary>Reports the fleet vessels' voyages (MCP <c>get_voyage_status</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class GetVoyageStatusTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_voyage_status";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Reports them.</summary>
    /// <param name="fleetId">One fleet, or <see langword="null"/> for all of them.</param>
    /// <param name="vessel">One vessel, or <see langword="null"/> for all of them.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<GetVoyageStatusResult>> InvokeAsync(string? fleetId, string? vessel, CancellationToken ct = default)
    {
        var now = await _host.ReadAsync(ct).ConfigureAwait(false);
        if (FleetVessels.Select(now, fleetId, vessel, out var members) is { } missing)
            return ToolResult<GetVoyageStatusResult>.Err(missing);
        var voyages = now.Voyages.ToDictionary(v => v.Vessel);
        return ToolResult<GetVoyageStatusResult>.Ok(new GetVoyageStatusResult(
            now.Time,
            [.. members.Where(m => voyages.ContainsKey(m.Profile.Key)).Select(m => FleetDtos.Voyage(voyages[m.Profile.Key], now))],
            [.. members.Where(m => !voyages.ContainsKey(m.Profile.Key)).Select(m => m.Profile.Key.Value)]));
    }
}

/// <summary>Reports what lies ahead of the fleet vessels (MCP <c>check_fleet_risks</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class CheckFleetRisksTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "check_fleet_risks";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Reports it.</summary>
    /// <param name="fleetId">One fleet, or <see langword="null"/> for all of them.</param>
    /// <param name="vessel">One vessel, or <see langword="null"/> for all of them.</param>
    /// <param name="includeInfo">Whether to list info findings too.</param>
    /// <param name="ct">Cancels the checks.</param>
    public async Task<ToolResult<CheckFleetRisksResult>> InvokeAsync(string? fleetId, string? vessel, bool? includeInfo, CancellationToken ct = default)
    {
        if (FleetVessels.Select(await _host.ReadAsync(ct).ConfigureAwait(false), fleetId, vessel, out var members) is { } missing)
            return ToolResult<CheckFleetRisksResult>.Err(missing);
        var risks = await _host.CheckRisksAsync([.. members.Select(m => m.Profile.Key)], ct).ConfigureAwait(false);
        return ToolResult<CheckFleetRisksResult>.Ok(FleetDtos.Risks(risks, await _host.ReadAsync(ct).ConfigureAwait(false), includeInfo ?? false));
    }
}

/// <summary>Reports active proactive fleet and voyage alerts (MCP <c>get_fleet_alerts</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class GetFleetAlertsTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_fleet_alerts";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Lists active fleet alerts, optionally filtered by fleet, vessel, acknowledgement state, or severity.</summary>
    /// <param name="fleetId">One fleet, or <see langword="null"/> for all of them.</param>
    /// <param name="vessel">One vessel (key, IMO number, MMSI, or name), or <see langword="null"/> for all of them.</param>
    /// <param name="unacknowledgedOnly">True to return only unacknowledged (<c>new</c>) alerts; default false.</param>
    /// <param name="minSeverity">Minimum severity: <c>info</c>, <c>warning</c>, or <c>critical</c>.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<GetFleetAlertsResult>> InvokeAsync(
        string? fleetId,
        string? vessel,
        bool? unacknowledgedOnly,
        string? minSeverity,
        CancellationToken ct = default)
    {
        FleetAlertSeverity? minimum = null;
        if (!string.IsNullOrWhiteSpace(minSeverity))
        {
            if (!TryParseSeverity(minSeverity, out var parsed))
                return ToolResult<GetFleetAlertsResult>.Err(new InvalidArgument("minSeverity", "must be 'info', 'warning' or 'critical'"));
            minimum = parsed;
        }

        var now = await _host.ReadAsync(ct).ConfigureAwait(false);
        var snapshot = await _host.GetFleetAlertsAsync(ct).ConfigureAwait(false);

        HashSet<VesselKey>? allowedVessels = null;
        string? normalizedFleetId = null;
        if (!string.IsNullOrWhiteSpace(fleetId) || !string.IsNullOrWhiteSpace(vessel))
        {
            if (FleetVessels.Select(now, fleetId, vessel, out var members) is { } missing)
                return ToolResult<GetFleetAlertsResult>.Err(missing);
            allowedVessels = [.. members.Select(m => m.Profile.Key)];
            normalizedFleetId = string.IsNullOrWhiteSpace(fleetId) ? null : fleetId.Trim();
        }

        var filtered = new List<FleetAlert>(snapshot.Alerts.Count);
        foreach (var alert in snapshot.Alerts)
        {
            if (allowedVessels is not null
                && !allowedVessels.Contains(alert.VesselKey)
                && (normalizedFleetId is null || !alert.FleetIds.Contains(normalizedFleetId, StringComparer.Ordinal)))
            {
                continue;
            }

            if (unacknowledgedOnly == true && alert.State != FleetAlertState.New)
                continue;

            if (minimum is { } min && alert.Severity < min)
                continue;

            filtered.Add(alert);
        }

        var generatedAt = snapshot.GeneratedAt > DateTimeOffset.MinValue ? snapshot.GeneratedAt : now.Time;
        return ToolResult<GetFleetAlertsResult>.Ok(FleetDtos.Alerts(filtered, generatedAt, now));
    }

    private static bool TryParseSeverity(string value, out FleetAlertSeverity severity)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "info":
                severity = FleetAlertSeverity.Info;
                return true;
            case "warning":
                severity = FleetAlertSeverity.Warning;
                return true;
            case "critical":
                severity = FleetAlertSeverity.Critical;
                return true;
            default:
                severity = default;
                return false;
        }
    }
}

/// <summary>Acknowledges an active fleet or voyage alert (MCP <c>acknowledge_fleet_alert</c>).</summary>
/// <param name="host">The host's fleets.</param>
public sealed class AcknowledgeFleetAlertTool(IFleetHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "acknowledge_fleet_alert";

    private readonly IFleetHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Acknowledges the alert with <paramref name="alertId"/>.</summary>
    /// <param name="alertId">The alert id from <c>get_fleet_alerts</c>.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<AcknowledgeFleetAlertResult>> InvokeAsync(string alertId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(alertId))
            return ToolResult<AcknowledgeFleetAlertResult>.Err(new InvalidArgument("alertId", "give an alert id from get_fleet_alerts"));

        var outcome = await _host.AcknowledgeFleetAlertAsync(alertId.Trim(), ct).ConfigureAwait(false);
        if (outcome.TryGetError(out var error))
            return ToolResult<AcknowledgeFleetAlertResult>.Err(error!);
        outcome.TryGetValue(out var value);
        var now = await _host.ReadAsync(ct).ConfigureAwait(false);
        return ToolResult<AcknowledgeFleetAlertResult>.Ok(
            new AcknowledgeFleetAlertResult(value!.Acknowledged, FleetDtos.Alert(value.Alert, now)));
    }
}

/// <summary>Reads the tools' vessel arguments, and finds the vessels they name.</summary>
internal static class FleetVessels
{
    private const double LongestMetres = 1000;

    /// <summary>The fleets asked for, or that there's no such fleet.</summary>
    public static FleetNotFound? InFleet(FleetHostSnapshot now, string? fleetId, out IReadOnlyList<FleetSnapshot> fleets)
    {
        fleets = now.Fleets;
        if (string.IsNullOrWhiteSpace(fleetId))
            return null;
        fleets = [.. now.Fleets.Where(f => f.Fleet.Id == fleetId.Trim())];
        return fleets.Count == 0 ? new FleetNotFound(fleetId.Trim()) : null;
    }

    /// <summary>The vessels asked for, each once, or what's missing.</summary>
    public static ToolError? Select(FleetHostSnapshot now, string? fleetId, string? vessel, out IReadOnlyList<FleetMemberSnapshot> members)
    {
        members = [];
        if (InFleet(now, fleetId, out var fleets) is { } missing)
            return missing;
        if (string.IsNullOrWhiteSpace(vessel))
        {
            members = [.. fleets.SelectMany(f => f.Members).DistinctBy(m => m.Profile.Key)];
            return null;
        }

        if (Find(now with { Fleets = fleets }, vessel, out var member) is { } unknown)
            return unknown;
        members = [member!];
        return null;
    }

    /// <summary>The vessel <paramref name="text"/> names: a key, IMO number, MMSI or name.</summary>
    public static ToolError? Find(FleetHostSnapshot now, string? text, out FleetMemberSnapshot? member)
    {
        member = null;
        if (string.IsNullOrWhiteSpace(text))
            return new InvalidArgument("vessel", "give a vessel's key, IMO number, MMSI or name");
        var wanted = text.Trim();
        var all = now.Fleets.SelectMany(f => f.Members).DistinctBy(m => m.Profile.Key).ToList();
        if (VesselKey.TryParse(wanted, out var key))
        {
            member = all.FirstOrDefault(m => m.Profile.Key == key)
                ?? all.FirstOrDefault(m => key.Imo is { } i && m.Profile.Imo == i || key.Mmsi is { } b && m.BoundMmsi == b);
        }
        else if (ImoNumber.TryParse(wanted, out var imo))
        {
            member = all.FirstOrDefault(m => (m.Profile.Imo ?? m.Profile.Key.Imo) == imo);
        }
        else if (uint.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi))
        {
            member = all.FirstOrDefault(m => m.BoundMmsi == mmsi || m.Profile.Key.Mmsi == mmsi);
        }

        if (member is null)
        {
            var named = all.Where(m => string.Equals(now.NameOf(m), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count > 1)
                return new InvalidArgument("vessel", $"{named.Count} vessels are named '{wanted}': use a key ({string.Join(", ", named.Select(m => m.Profile.Key))})");
            member = named.SingleOrDefault();
        }

        return member is null ? new FleetVesselNotFound(wanted) : null;
    }

    /// <summary>The argument as a profile, over the vessel it names in <paramref name="existing"/>, or what's wrong with it.</summary>
    public static InvalidArgument? TryApply(FleetVesselArgument argument, IReadOnlyList<VesselProfile> existing, out VesselProfile? profile)
    {
        profile = null;
        ImoNumber? imo = null;
        if (argument.Imo is { } number)
        {
            if (!ImoNumber.TryCreate(number, out var parsed))
                return new InvalidArgument("imo", $"'{number.ToString(CultureInfo.InvariantCulture)}' isn't a valid IMO number (7 digits, the last a check digit)");
            imo = parsed;
        }

        if (argument.Mmsi is { } given && given is 0 or > 999_999_999)
            return new InvalidArgument("mmsi", "must be up to 9 digits");
        if (imo is null && argument.Mmsi is null)
            return new InvalidArgument("imo", "give imo, mmsi or both");
        foreach (var (name, value, most) in new (string, double?, double)[]
        {
            ("lengthMetres", argument.LengthMetres, LongestMetres),
            ("beamMetres", argument.BeamMetres, LongestMetres),
            ("draftMetres", argument.DraftMetres, LongestMetres),
            ("squatMetres", argument.SquatMetres, LongestMetres),
            ("requiredUkcMetres", argument.RequiredUkcMetres, LongestMetres),
            ("airDraftMetres", argument.AirDraftMetres, LongestMetres),
            ("requiredAirGapMetres", argument.RequiredAirGapMetres, LongestMetres),
            ("maxWindKnots", argument.MaxWindKnots, 300),
            ("maxWaveMetres", argument.MaxWaveMetres, 100),
        })
        {
            if (value is { } v && !(v >= 0 && v <= most))
                return new InvalidArgument(name, string.Create(CultureInfo.InvariantCulture, $"must be from 0 to {most}"));
        }

        // A vessel keeps the key it was added with, so its voyage stays with it.
        var current = (imo is { } i ? existing.FirstOrDefault(v => (v.Imo ?? v.Key.Imo) == i) : null)
            ?? (argument.Mmsi is { } m
                ? existing.FirstOrDefault(v => (v.BoundMmsi ?? v.Key.Mmsi) == m && (imo is null || (v.Imo ?? v.Key.Imo) is null))
                : null);
        profile = new VesselProfile
        {
            Key = current?.Key ?? VesselKey.FromIdentity(imo, argument.Mmsi),
            Imo = imo ?? current?.Imo,
            BoundMmsi = argument.Mmsi ?? current?.BoundMmsi,
            Name = argument.Name?.Trim() ?? current?.Name,
            CallSign = argument.CallSign?.Trim() ?? current?.CallSign,
            Length = Length(argument.LengthMetres) ?? current?.Length,
            Beam = Length(argument.BeamMetres) ?? current?.Beam,
            Draft = Depth(argument.DraftMetres) ?? current?.Draft,
            Squat = Depth(argument.SquatMetres) ?? current?.Squat,
            RequiredUkc = Depth(argument.RequiredUkcMetres) ?? current?.RequiredUkc,
            AirDraft = Length(argument.AirDraftMetres) ?? current?.AirDraft,
            RequiredAirGap = Length(argument.RequiredAirGapMetres) ?? current?.RequiredAirGap,
            MaxWindSpeed = argument.MaxWindKnots is { } knots ? Speed.FromKnots(knots) : current?.MaxWindSpeed,
            MaxWaveHeight = Length(argument.MaxWaveMetres) ?? current?.MaxWaveHeight,
            Notes = argument.Notes ?? current?.Notes,
            Metadata = current?.Metadata ?? new Dictionary<string, string>(),
        };
        return null;
    }

    private static Length? Length(double? metres) => metres is { } m ? Quantities.Length.FromMetres(m) : null;

    private static Depth? Depth(double? metres) => metres is { } m ? Quantities.Depth.FromMetres(m) : null;
}
