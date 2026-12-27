using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// The fleets of <c>s100 fleet</c> and <c>s100 mcp serve</c> (#2153): fleets
/// from a file or the tools, followed over the AIS sources given, on routes
/// read from files. Nothing is saved.
/// </summary>
internal sealed class HeadlessFleet : IFleetHost, IAsyncDisposable
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly FleetMonitor _monitor = new(new InMemoryVesselLastKnownStore());
    private readonly VoyageMonitor _voyages = new();
    private readonly FleetAlertMonitor _alerts = new();
    private readonly Dictionary<VesselKey, Voyage> _routes = [];
    private readonly Dictionary<VesselKey, RouteCheckReport> _previous = [];
    private readonly Dictionary<VesselKey, FleetVoyageRiskInput> _lastRisks = [];
    private readonly TargetTracker _noTargets = new();
    private readonly AggregatedAisFeatureSource? _ais;
    private readonly Func<RouteCheckSources>? _sources;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _checking = new(1, 1);
    private readonly ITimer? _timer;
    private (RouteCheckSources Sources, VoyageRiskEvaluator Evaluator)? _evaluator;

    /// <summary>Creates the host and starts listening.</summary>
    /// <param name="ais">The AIS source, which it owns, or <see langword="null"/>.</param>
    /// <param name="sources">The data the checks read, or <see langword="null"/> when nothing is checked.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    public HeadlessFleet(
        AggregatedAisFeatureSource? ais = null,
        Func<RouteCheckSources>? sources = null,
        TimeProvider? time = null)
    {
        _ais = ais;
        _sources = sources;
        _time = time ?? TimeProvider.System;
        _monitor.VesselBindingChanged += OnVesselBindingChanged;
        if (ais is null)
            return;
        ais.Start();
        _timer = _time.CreateTimer(_ => Sweep(), null, SweepInterval, SweepInterval);
    }

    /// <summary>The AIS providers' connections.</summary>
    public IReadOnlyList<AisProviderStatus> Providers => _ais?.ProviderStatuses ?? [];

    /// <summary>The live AIS source, when configured.</summary>
    internal AggregatedAisFeatureSource? Ais => _ais;

    /// <summary>The fleets.</summary>
    public IReadOnlyList<FleetDefinition> Fleets => _monitor.GetFleets();

    /// <summary>Adds the fleets of a file, replacing those with the same id.</summary>
    /// <param name="fleets">The fleets.</param>
    public void Add(IEnumerable<FleetDefinition> fleets)
    {
        foreach (var fleet in fleets)
            _monitor.AddOrUpdateFleet(fleet);
        Follow();
    }

    /// <summary>Puts a vessel on a route.</summary>
    /// <param name="vessel">The vessel.</param>
    /// <param name="route">The route.</param>
    /// <returns><see langword="false"/> when the route has no leg.</returns>
    public bool Assign(VesselKey vessel, RouteFile route)
    {
        if (FleetPassages.ToAssignment(route.Plan, vessel, route.Path, route.Name) is not { } assignment)
            return false;
        lock (_gate)
        {
            _routes[vessel] = new Voyage(route, assignment);
            _previous.Remove(vessel);
            _lastRisks.Remove(vessel);
            _voyages.SetAssignment(assignment);
        }

        return true;
    }

    /// <summary>Listens until every vessel is live, or for <paramref name="wait"/> at most.</summary>
    /// <param name="wait">The longest to listen.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The fleets then.</returns>
    public async Task<FleetHostSnapshot> ListenAsync(TimeSpan wait, CancellationToken ct)
    {
        var from = _time.GetTimestamp();
        while (true)
        {
            var now = Read();
            var left = wait - _time.GetElapsedTime(from);
            if (_ais is null || left <= TimeSpan.Zero
                || now.Fleets.SelectMany(f => f.Members).All(m => m.Presence == FleetVesselPresence.Live))
                return now;
            await Task.Delay(left < PollInterval ? left : PollInterval, _time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>What to know about the AIS sources after listening: those not connected, and the vessels they can't find.</summary>
    /// <param name="now">What was read last.</param>
    public IEnumerable<string> AisWarnings(FleetHostSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(now);
        foreach (var provider in Providers.Where(p => p.MessageCount == 0))
            yield return $"{provider.ProviderId}: nothing received from it.";

        var unbound = now.Fleets.SelectMany(f => f.Members)
            .Where(m => m.BindingStatus == VesselBindingStatus.Unbound)
            .Select(now.NameOf).Distinct().ToList();
        if (_ais is null || unbound.Count == 0)
            yield break;

        // An online feed sends only the MMSIs asked for, so it can't tell which MMSI an IMO number has.
        var why = Providers.Any(p => p.ProviderId.StartsWith(FleetAis.ReceiverId, StringComparison.Ordinal))
            ? "no static data with its IMO number was received"
            : "an online feed can't find a vessel by IMO number";
        yield return $"No MMSI known for {string.Join(", ", unbound)}: {why}. Add the MMSI to the fleet to follow it.";
    }

    /// <inheritdoc/>
    public Task<FleetHostSnapshot> ReadAsync(CancellationToken ct = default) => Task.FromResult(Read());

    /// <summary>The fleets, their vessels' status and their voyages now.</summary>
    public FleetHostSnapshot Read()
    {
        Follow();
        var now = _time.GetUtcNow();
        var fleets = _monitor.Evaluate(Tracker, now);
        var names = new Dictionary<uint, string>();
        foreach (var data in _ais?.GetStaticVoyageData() ?? [])
        {
            if (!string.IsNullOrWhiteSpace(data.VesselName))
                names[data.Mmsi] = data.VesselName;
        }

        KeyValuePair<VesselKey, Voyage>[] routes;
        FleetVoyageRiskInput[] risks;
        lock (_gate)
        {
            routes = [.. _routes];
            risks = [.. _lastRisks.Values];
        }

        var members = fleets.SelectMany(f => f.Members).DistinctBy(m => m.Profile.Key).ToDictionary(m => m.Profile.Key);
        FleetVoyage[] voyages =
        [
            .. routes.Where(r => members.ContainsKey(r.Key)).Select(r => new FleetVoyage(
                r.Key,
                r.Value.Route.Path,
                r.Value.Route.Name,
                _voyages.Evaluate(r.Value.Assignment, members[r.Key].TrackedTarget, now))),
        ];
        VoyageAssessment[] assessments = [.. voyages.Where(v => v.Assessment is not null).Select(v => v.Assessment!)];
        var alerts = _alerts.Evaluate(now, fleets, assessments, risks);
        return new FleetHostSnapshot
        {
            Time = now,
            Sources = [.. Providers.Select(p => p.ProviderId)],
            Fleets = fleets,
            ReportedNames = names,
            Voyages = voyages,
            Alerts = alerts,
        };
    }

    /// <inheritdoc/>
    public Task<FleetDefinition> SaveFleetAsync(FleetChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var existing = change.Id is { } id ? _monitor.GetFleet(id) : null;
            return Task.FromResult(Save(new FleetDefinition
            {
                Id = existing?.Id ?? "fleet:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8],
                Name = change.Name,
                ShortLabel = change.ShortLabel,
                ColourKey = existing?.ColourKey,
                Vessels = change.Vessels ?? existing?.Vessels ?? [],
            }));
        }
    }

    /// <inheritdoc/>
    public Task<FleetDefinition> SaveVesselAsync(string fleetId, VesselProfile vessel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        lock (_gate)
        {
            var fleet = _monitor.GetFleet(fleetId) ?? throw new KeyNotFoundException($"Fleet '{fleetId}' does not exist.");
            var vessels = fleet.Vessels.ToList();
            var at = vessels.FindIndex(v => v.Key == vessel.Key);
            if (at < 0)
                vessels.Add(vessel);
            else
                vessels[at] = vessel;
            return Task.FromResult(Save(new FleetDefinition
            {
                Id = fleet.Id,
                Name = fleet.Name,
                ShortLabel = fleet.ShortLabel,
                ColourKey = fleet.ColourKey,
                Vessels = vessels,
            }));
        }
    }

    /// <inheritdoc/>
    public Task<ToolResult<FleetVoyage?>> AssignVoyageAsync(VesselKey vessel, string? route, CancellationToken ct = default)
    {
        if (route is null)
        {
            lock (_gate)
                Drop(vessel);
            return Task.FromResult(ToolResult<FleetVoyage?>.Ok(null));
        }

        RouteFile file;
        try
        {
            file = RouteFileReader.Read(route);
        }
        catch (Exception ex) when (ex is RouteFileException or IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(ToolResult<FleetVoyage?>.Err(new InvalidArgument("route", ex.Message)));
        }

        return Task.FromResult(Assign(vessel, file)
            ? ToolResult<FleetVoyage?>.Ok(Read().Voyages.FirstOrDefault(v => v.Vessel == vessel))
            : ToolResult<FleetVoyage?>.Err(new InvalidArgument("route", $"the route in {route} has no leg")));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<FleetVesselRisk>> CheckRisksAsync(IReadOnlyList<VesselKey> vessels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vessels);
        await _checking.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = Read();
            return await Task.Run(() => vessels.Select(v => Check(v, now, ct)).ToList(), ct).ConfigureAwait(false);
        }
        finally
        {
            _checking.Release();
        }
    }

    /// <inheritdoc/>
    public Task<FleetAlertSnapshot> GetFleetAlertsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Read().Alerts);
    }

    /// <inheritdoc/>
    public Task<ToolResult<FleetAlertAcknowledgeOutcome>> AcknowledgeFleetAlertAsync(string alertId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(alertId);
        _ = Read();
        var now = _time.GetUtcNow();
        var changed = _alerts.Acknowledge(alertId, now);
        var alert = _alerts.Current.Alerts.FirstOrDefault(a => string.Equals(a.AlertId, alertId, StringComparison.Ordinal));
        return Task.FromResult(alert is null
            ? ToolResult<FleetAlertAcknowledgeOutcome>.Err(new FleetAlertNotFound(alertId))
            : ToolResult<FleetAlertAcknowledgeOutcome>.Ok(new FleetAlertAcknowledgeOutcome(alert, changed)));
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _monitor.VesselBindingChanged -= OnVesselBindingChanged;
        if (_timer is not null)
            await _timer.DisposeAsync().ConfigureAwait(false);
        if (_ais is not null)
            await _ais.DisposeAsync().ConfigureAwait(false);
        _checking.Dispose();
    }

    private TargetTracker Tracker => _ais?.Tracker ?? _noTargets;

    private FleetVesselRisk Check(VesselKey vessel, FleetHostSnapshot now, CancellationToken ct)
    {
        Voyage? voyage;
        RouteCheckReport? previous;
        lock (_gate)
        {
            voyage = _routes.GetValueOrDefault(vessel);
            previous = _previous.GetValueOrDefault(vessel);
        }

        if (voyage is null || now.Find(vessel) is not { } member)
            return new FleetVesselRisk(vessel, FleetRiskState.NoVoyage);
        if (_sources is null)
            return new FleetVesselRisk(vessel, FleetRiskState.NotChecked);

        ct.ThrowIfCancellationRequested();
        try
        {
            var assessment = now.Voyages.FirstOrDefault(v => v.Vessel == vessel)?.Assessment;
            var remaining = FleetPassages.Remaining(
                voyage.Route.Plan, assessment, member.TrackedTarget, now.Time, FleetPassages.LimitsOf(member.Profile));
            if (remaining is null)
                return new FleetVesselRisk(vessel, FleetRiskState.Arrived);

            var delta = Evaluator(_sources()).Evaluate(remaining, new RouteCheckSettings { At = remaining.Departure ?? now.Time }, previous, ct);
            lock (_gate)
            {
                // The vessel may have been put on another route meanwhile.
                if (ReferenceEquals(_routes.GetValueOrDefault(vessel), voyage))
                {
                    _previous[vessel] = delta.CurrentReport;
                    if (delta.PreviousReport is not null)
                    {
                        _lastRisks[vessel] = ToRiskInput(vessel, voyage, delta, now.Time, member.LastKnown?.Position);
                    }
                    else
                    {
                        _lastRisks.Remove(vessel);
                    }
                }
            }

            return new FleetVesselRisk(vessel, FleetRiskState.Checked)
            {
                CheckedAt = now.Time,
                Delta = delta,
                Start = member.TrackedTarget is null || assessment is { Status: VoyageStatus.BeforeStart }
                    ? FleetRiskStart.RouteStart
                    : FleetRiskStart.Position,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new FleetVesselRisk(vessel, FleetRiskState.Failed) { Error = ex.Message };
        }
    }

    private VoyageRiskEvaluator Evaluator(RouteCheckSources sources)
    {
        if (_evaluator is { } current && ReferenceEquals(current.Sources, sources))
            return current.Evaluator;
        var evaluator = new VoyageRiskEvaluator(sources);
        _evaluator = (sources, evaluator);
        return evaluator;
    }

    private FleetDefinition Save(FleetDefinition fleet)
    {
        _monitor.AddOrUpdateFleet(fleet);
        var members = _monitor.GetFleets().SelectMany(f => f.Vessels).Select(v => v.Key).ToHashSet();
        foreach (var gone in _routes.Keys.Where(k => !members.Contains(k)).ToList())
            Drop(gone);
        Follow();
        return fleet;
    }

    private void Drop(VesselKey vessel)
    {
        _routes.Remove(vessel);
        _previous.Remove(vessel);
        _lastRisks.Remove(vessel);
        _voyages.RemoveAssignment(vessel);
    }

    private void OnVesselBindingChanged(object? sender, VesselBindingChangedEventArgs e)
    {
        var fleets = _monitor.GetFleets();
        string? name = null;
        var fleetIds = new List<string>();
        foreach (var fleet in fleets)
        {
            foreach (var v in fleet.Vessels)
            {
                if (v.Key == e.VesselKey)
                {
                    name ??= v.Name;
                    fleetIds.Add(fleet.Id);
                    break;
                }
            }
        }

        _alerts.RecordBindingChange(e, name, fleetIds);
    }

    private static FleetVoyageRiskInput ToRiskInput(
        VesselKey vessel,
        Voyage voyage,
        VoyageRiskDelta delta,
        DateTimeOffset evaluatedAt,
        DataModel.GeoPosition? position)
    {
        var minSeverity = FleetAlertOptions.Default.MinimumRiskSeverity;
        var addedKeys = new List<string>();
        FleetAlertSeverity? worstAdded = null;
        foreach (var finding in delta.Added)
        {
            var severity = MapSeverity(finding.Group);
            if (severity < minSeverity)
                continue;
            addedKeys.Add(FindingKey(finding));
            if (worstAdded is null || severity > worstAdded.Value)
                worstAdded = severity;
        }

        var worsenedKeys = new List<string>();
        FleetAlertSeverity? worstWorsened = null;
        foreach (var change in delta.Worsened)
        {
            var severity = MapSeverity(change.Current.Group);
            if (severity < minSeverity)
                continue;
            worsenedKeys.Add(FindingKey(change.Current));
            if (worstWorsened is null || severity > worstWorsened.Value)
                worstWorsened = severity;
        }

        var worst = worstAdded is { } wa && worstWorsened is { } ww
            ? (wa > ww ? wa : ww)
            : worstAdded ?? worstWorsened ?? FleetAlertSeverity.Info;

        return new FleetVoyageRiskInput
        {
            VesselKey = vessel,
            EvaluatedAt = evaluatedAt,
            RouteId = voyage.Route.Path,
            RouteName = voyage.Route.Name,
            AddedFindingKeys = addedKeys,
            WorsenedFindingKeys = worsenedKeys,
            AddedCount = addedKeys.Count,
            WorsenedCount = worsenedKeys.Count,
            WorstSeverity = worst,
            WorstAddedSeverity = worstAdded,
            WorstWorsenedSeverity = worstWorsened,
            Position = position,
        };
    }

    private static FleetAlertSeverity MapSeverity(RouteFindingGroup group) => group switch
    {
        RouteFindingGroup.MustReview => FleetAlertSeverity.Critical,
        RouteFindingGroup.Check => FleetAlertSeverity.Warning,
        _ => FleetAlertSeverity.Info,
    };

    private static string FindingKey(RouteFinding finding) =>
        finding.Feature is { } feature
            ? $"{finding.Code.Value}:{feature.DatasetId}:{feature.FeatureId}"
            : !string.IsNullOrWhiteSpace(finding.Id)
                ? $"{finding.Code.Value}:{finding.Id}"
                : $"{finding.Code.Value}:{finding.Title}";

    // Takes in what the vessels say about themselves, so an IMO number finds
    // its MMSI, then asks the feeds for the MMSIs known now.
    private void Follow()
    {
        if (_ais is null)
            return;
        foreach (var data in _ais.GetStaticVoyageData())
        {
            _monitor.IngestStaticMetadata(new VesselStaticMetadata
            {
                Mmsi = data.Mmsi,
                Imo = data.ImoNumber is { } number && number <= int.MaxValue && ImoNumber.TryCreate((int)number, out var imo) ? imo : null,
                Name = data.VesselName,
                CallSign = data.CallSign,
                Draught = data.DraughtMetres is > 0 and var draught && double.IsFinite(draught) ? Depth.FromMetres(draught) : null,
                Destination = data.Destination,
                ObservedAt = data.Timestamp,
            });
        }

        const string prefix = "ais:";
        uint[] mmsis =
        [
            .. _monitor.GetPinnedTargetIds()
                .Where(t => t.Value.StartsWith(prefix, StringComparison.Ordinal))
                .Select(t => uint.Parse(t.Value.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture)),
        ];
        _ais.UpdatePinnedMmsis(mmsis);
    }

    private void Sweep()
    {
        try
        {
            _ais?.Sweep();
            Follow();
        }
        catch (ObjectDisposedException)
        {
            // Closing.
        }
    }

    private sealed record Voyage(RouteFile Route, VoyageAssignment Assignment);
}
