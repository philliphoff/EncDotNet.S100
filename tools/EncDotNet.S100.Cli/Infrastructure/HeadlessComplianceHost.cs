using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Headless <see cref="IComplianceHost"/> for <c>s100 mcp serve</c> and
/// <c>s100 fleet status --compliance</c> (#2221): extracts compliance zones
/// from the loaded <see cref="IDatasetCatalog"/> via
/// <see cref="ChartComplianceZoneSource"/> and evaluates tracked AIS / fleet
/// vessels through <see cref="ComplianceMonitor"/>.
/// </summary>
internal sealed class HeadlessComplianceHost : IComplianceHost
{
    private const string AisPrefix = "ais:";

    private readonly IDatasetCatalog _catalog;
    private readonly HeadlessFleet? _fleet;
    private readonly WatchAreaSet _watchAreas;
    private readonly TimeProvider _time;
    private readonly ComplianceMonitor _monitor;
    private readonly Lock _gate = new();

    private IReadOnlyList<LoadedDataset>? _cachedDatasets;
    private ChartComplianceZoneSource? _cachedSource;
    private bool _enabled = true;
    private ComplianceOptions _options;

    /// <summary>Creates a headless compliance host over <paramref name="catalog"/>.</summary>
    /// <param name="catalog">The loaded dataset catalog.</param>
    /// <param name="fleet">Optional headless fleet providing live AIS targets and fleet memberships.</param>
    /// <param name="watchAreas">Optional watch areas used to enrich violations with location context.</param>
    /// <param name="options">Optional initial compliance options; defaults to <see cref="ComplianceOptions.Default"/>.</param>
    /// <param name="time">Optional clock; defaults to <see cref="TimeProvider.System"/>.</param>
    public HeadlessComplianceHost(
        IDatasetCatalog catalog,
        HeadlessFleet? fleet = null,
        WatchAreaSet? watchAreas = null,
        ComplianceOptions? options = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _fleet = fleet;
        _watchAreas = watchAreas ?? WatchAreaSet.Empty;
        _options = options ?? ComplianceOptions.Default;
        _time = time ?? TimeProvider.System;
        _monitor = new ComplianceMonitor(ComplianceZoneSet.Empty, _watchAreas, _options);
    }

    /// <inheritdoc />
    public Task<ComplianceHostSnapshot> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = _time.GetUtcNow();
        var source = GetZoneSource();

        bool enabled;
        ComplianceOptions options;
        lock (_gate)
        {
            enabled = _enabled;
            options = _options;
        }

        if (!enabled)
        {
            return Task.FromResult(new ComplianceHostSnapshot
            {
                Time = now,
                Enabled = false,
                Options = options,
                Violations = [],
            });
        }

        var (vessels, names) = CollectVessels();
        var zones = source.GetZones(now);

        IReadOnlyList<ComplianceViolation> violations;
        lock (_gate)
        {
            if (!_enabled)
            {
                return Task.FromResult(new ComplianceHostSnapshot
                {
                    Time = now,
                    Enabled = false,
                    Options = _options,
                    Violations = [],
                });
            }

            _monitor.Zones = zones;
            _monitor.Options = _options;
            violations = _monitor.Update(now, vessels);
            options = _options;
        }

        return Task.FromResult(new ComplianceHostSnapshot
        {
            Time = now,
            Enabled = true,
            Options = options,
            Violations = violations,
            VesselNames = names,
        });
    }

    /// <inheritdoc />
    public Task<ComplianceZoneSet> GetZonesAsync(BoundingBox? extent = null, DateTimeOffset? at = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var source = GetZoneSource();
        var zones = extent is not null ? source.GetZones(extent, at) : source.GetZones(at);
        return Task.FromResult(zones);
    }

    /// <inheritdoc />
    public Task<ComplianceRuleConfig> SetRulesAsync(bool enabled, ComplianceOptions options, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(options);
        lock (_gate)
        {
            _enabled = enabled;
            _options = options;
            _monitor.Options = enabled ? options : options with { EnabledRules = ComplianceRuleKind.None };
            if (!enabled)
            {
                _monitor.Clear();
            }

            return Task.FromResult(new ComplianceRuleConfig(_enabled, _options));
        }
    }

    private ChartComplianceZoneSource GetZoneSource()
    {
        var current = _catalog.Datasets;
        lock (_gate)
        {
            if (_cachedSource is not null && SameDatasets(_cachedDatasets, current))
            {
                return _cachedSource;
            }

            var snapshot = current.ToArray();
            var compiled = ChartComplianceZoneSource.FromDatasets(snapshot);
            _cachedDatasets = snapshot;
            _cachedSource = compiled;
            return compiled;
        }
    }

    private (IReadOnlyList<ComplianceVessel> Vessels, IReadOnlyDictionary<TargetId, string> Names) CollectVessels()
    {
        if (_fleet?.Ais is not { } ais)
        {
            return ([], new Dictionary<TargetId, string>());
        }

        var fleetSnapshot = _fleet.Read();
        var fleetMeta = BuildFleetMetadata(fleetSnapshot);

        var staticByMmsi = new Dictionary<uint, AisStaticVoyageData>();
        foreach (var data in ais.GetStaticVoyageData())
        {
            staticByMmsi[data.Mmsi] = data;
        }

        var navStatusById = new Dictionary<TargetId, AisNavigationStatus>();
        foreach (var reported in ais.GetReportedVessels())
        {
            if (reported.NavigationStatus is { } status)
            {
                navStatusById[reported.Vessel.Id] = status;
            }
        }

        var targets = ais.Tracker.GetSnapshot();
        var vessels = new List<ComplianceVessel>(targets.Count);
        var names = new Dictionary<TargetId, string>();

        foreach (var target in targets)
        {
            if (target.LifecycleState == TargetLifecycleState.Silent)
            {
                continue;
            }

            AisStaticVoyageData? staticData = null;
            if (TryParseMmsi(target.Id, out var mmsi))
            {
                staticByMmsi.TryGetValue(mmsi, out staticData);
            }

            fleetMeta.TryGetValue(target.Id, out var meta);
            var vesselName = !string.IsNullOrWhiteSpace(staticData?.VesselName)
                ? staticData.VesselName.Trim()
                : meta?.Name;
            if (!string.IsNullOrWhiteSpace(vesselName))
            {
                names[target.Id] = vesselName;
            }

            int? navStatus = navStatusById.TryGetValue(target.Id, out var status) ? (int)status : null;
            var draught = staticData?.DraughtMetres is > 0 and var d && double.IsFinite(d)
                ? Depth.FromMetres(d)
                : meta?.Draft;
            var length = staticData?.Dimensions is { LengthMetres: > 0 } dimsLen
                ? Length.FromMetres(dimsLen.LengthMetres)
                : meta?.Length;
            var beam = staticData?.Dimensions is { BeamMetres: > 0 } dimsBeam
                ? Length.FromMetres(dimsBeam.BeamMetres)
                : meta?.Beam;
            int? shipType = staticData is { ShipType: not AisShipType.NotAvailable } ? (int)staticData.ShipType : null;

            vessels.Add(new ComplianceVessel
            {
                Id = target.Id,
                Name = vesselName,
                Position = target.LastPosition,
                ReportedAt = target.LastObserved,
                SpeedOverGround = target.SpeedOverGround,
                CourseOverGround = target.CourseOverGround,
                Heading = target.Heading,
                Draught = draught,
                Beam = beam,
                Length = length,
                ShipType = shipType,
                NavigationStatus = navStatus,
                IsAnchored = navStatus == (int)AisNavigationStatus.AtAnchor,
                IsStopped = target.IsStationary
                    || navStatus is (int)AisNavigationStatus.Moored or (int)AisNavigationStatus.Aground
                    || target.SpeedOverGround is { TotalKnots: < 0.3 },
                FleetIds = meta?.FleetIds ?? [],
            });
        }

        return (vessels, names);
    }

    private static Dictionary<TargetId, FleetVesselMetadata> BuildFleetMetadata(Mcp.Tools.Fleet.FleetHostSnapshot snapshot)
    {
        var map = new Dictionary<TargetId, FleetVesselMetadata>();
        foreach (var fleet in snapshot.Fleets)
        {
            foreach (var member in fleet.Members)
            {
                if (member.BoundMmsi is not { } mmsi)
                {
                    continue;
                }

                var id = TargetId.ForMmsi(mmsi);
                if (!map.TryGetValue(id, out var entry))
                {
                    entry = new FleetVesselMetadata
                    {
                        Name = !string.IsNullOrWhiteSpace(member.Profile.Name) ? member.Profile.Name.Trim() : null,
                        Draft = member.Profile.Draft,
                        Length = member.Profile.Length,
                        Beam = member.Profile.Beam,
                    };
                    map[id] = entry;
                }

                if (!entry.FleetIds.Contains(fleet.Fleet.Id, StringComparer.Ordinal))
                {
                    entry.FleetIds.Add(fleet.Fleet.Id);
                }
            }
        }

        return map;
    }

    private static bool SameDatasets(IReadOnlyList<LoadedDataset>? previous, IReadOnlyList<LoadedDataset> current)
    {
        if (previous is null || previous.Count != current.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(previous[i], current[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseMmsi(TargetId id, out uint mmsi)
    {
        if (id.Value.StartsWith(AisPrefix, StringComparison.Ordinal))
        {
            return uint.TryParse(id.Value.AsSpan(AisPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out mmsi);
        }

        mmsi = 0;
        return false;
    }

    private sealed class FleetVesselMetadata
    {
        public string? Name { get; init; }

        public Depth? Draft { get; init; }

        public Length? Length { get; init; }

        public Length? Beam { get; init; }

        public List<string> FleetIds { get; } = [];
    }
}
