using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Mcp.Watch;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The shore watch and chart compliance tools (#2051, #2221): the Watch panel's areas, encounters, reports, anchored vessels, vessel tags, compliance zones and violations.</summary>
internal sealed class WatchMcpToolGroup : IViewerMcpToolGroup
{
    private readonly IShoreWatch _watch;
    private readonly IVesselTagging _tagging;
    private readonly IComplianceHost? _compliance;

    public WatchMcpToolGroup(IShoreWatch watch, IVesselTagging tagging, IComplianceHost? compliance = null)
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(tagging);
        _watch = watch;
        _tagging = tagging;
        _compliance = compliance;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Watch;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() =>
        McpToolsets.AssignDefault(Toolset, WatchMcpTools.Create(_watch, _tagging, _compliance));
}

/// <summary>
/// SoundCharts' shore watch as the watch tools read it: the operator's areas
/// from <see cref="WatchAreaState"/> and what the encounter, reporting and
/// anchor services found. Changes go through the same workflows as the Watch
/// panel, on the UI thread.
/// </summary>
internal sealed class ViewerShoreWatch : IShoreWatch
{
    private readonly WatchAreaState _areas;
    private readonly WatchAreaWorkflow _workflow;
    private readonly ChartWatchFeatures _features;
    private readonly WatchEncounterService _encounters;
    private readonly WatchReportingService _reports;
    private readonly WatchAnchorService _anchors;
    private readonly AisLayerSession _ais;
    private readonly TimeProvider _time;
    private readonly Func<Action, Task> _invoke;

    /// <summary>Creates the adapter.</summary>
    /// <param name="services">The watch's services.</param>
    /// <param name="invoke">Runs an action on the UI thread.</param>
    public ViewerShoreWatch(ViewerShoreWatchServices services, Func<Action, Task> invoke)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(invoke);
        _areas = services.Areas;
        _workflow = services.Workflow;
        _features = services.Features;
        _encounters = services.Encounters;
        _reports = services.Reports;
        _anchors = services.Anchors;
        _ais = services.Ais;
        _time = services.Time;
        _invoke = invoke;
    }

    /// <inheritdoc />
    public ShoreWatchSnapshot Read()
    {
        var areas = _areas.Current;
        var traffic = _encounters.Current;
        var names = new Dictionary<TargetId, string>();
        foreach (var vessel in _ais.Current?.GetReportedVessels() ?? [])
        {
            if (!string.IsNullOrWhiteSpace(vessel.Vessel.Name))
                names[vessel.Vessel.Id] = vessel.Vessel.Name.Trim();
        }

        return new ShoreWatchSnapshot
        {
            Time = _time.GetUtcNow(),
            IsWatching = _ais.Current is not null,
            Areas = areas.Areas,
            MySectors = areas.MySectors,
            QuietServicePairs = areas.QuietServicePairs,
            Encounters = [.. traffic.Encounters, .. traffic.Quiet],
            IgnoredPairs = traffic.Ignored,
            Reports = [.. _reports.Current.Reports.Select(r => r.Item)],
            Anchored = [.. _anchors.Current.Vessels.Select(v => v.Vessel)],
            VesselNames = names,
        };
    }

    /// <inheritdoc />
    public async Task<WatchAreaMade> WatchFeatureAsync(string? datasetId, string featureId, string? featureType, WatchLimitsPreset? limits, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(featureId);

        // Reading the charts' watch features can take seconds: not on the UI thread.
        var source = await Task.Run(() => _features.Current, ct).ConfigureAwait(false);
        var feature = (datasetId is not null ? source.Find(datasetId, featureId) : null)
            ?? source.Features.FirstOrDefault(f => f.FeatureId == featureId
                && (datasetId is null || f.DatasetId == datasetId)
                && (featureType is null || f.FeatureType == featureType));
        if (feature is null || (featureType is not null && feature.FeatureType != featureType))
            return new WatchAreaMade(null, _features.Unread);

        // The area's limits and reporting lines come from every chart in it, read or not.
        var unread = await _features.ReadAsync(feature.Bounds, ct).ConfigureAwait(false);
        _ = await Task.Run(() => _features.Current, ct).ConfigureAwait(false);

        WatchArea? area = null;
        await _invoke(() =>
        {
            if (_workflow.Watch(feature.DatasetId, feature.FeatureId, feature.FeatureType) is not { } id
                || _areas.Current.Find(id) is not { } entry)
            {
                return;
            }

            area = entry.Area;
            if (limits is { } preset && area.Limits.Preset != preset)
            {
                area = new WatchArea(area) { Limits = WatchLimits.FromPreset(preset) };
                _areas.Put(area, entry.Colour);
            }
        }).ConfigureAwait(false);
        return new WatchAreaMade(area, unread);
    }

    /// <inheritdoc />
    public async Task<WatchAreaMade> AddAreaAsync(string? name, IReadOnlyList<GeoPosition> ring, WatchLimitsPreset? limits, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ring);
        var unread = await _features.ReadAsync(new WatchArea("new", "new", ring).Bounds, ct).ConfigureAwait(false);
        _ = await Task.Run(() => _features.Current, ct).ConfigureAwait(false);

        WatchArea? added = null;
        await _invoke(() =>
        {
            var id = _areas.NewAreaId();
            var areaName = name ?? string.Format(CultureInfo.CurrentCulture, Strings.Watch_NewAreaNameFormat, _areas.Current.Entries.Count + 1);
            var drawn = new WatchArea(id, areaName, ring);
            var area = _features.AddReportingLines(new WatchArea(drawn)
            {
                Limits = limits is { } preset ? WatchLimits.FromPreset(preset) : _features.SuggestLimits(drawn),
            });
            _areas.Put(area, _areas.NextColour());
            added = area;
        }).ConfigureAwait(false);
        return new WatchAreaMade(added ?? throw new InvalidOperationException("The area wasn't added."), unread);
    }

    /// <inheritdoc />
    public async Task<ReportItem?> AnswerReportAsync(string itemId, ReportAnswer answer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        if (_reports.Current.Reports.All(r => r.Item.Id != itemId))
            return null;
        await _invoke(() => _reports.Answer(itemId, answer)).ConfigureAwait(false);
        return _reports.Current.Reports.FirstOrDefault(r => r.Item.Id == itemId)?.Item;
    }
}

/// <summary>The services <see cref="ViewerShoreWatch"/> reads.</summary>
internal sealed class ViewerShoreWatchServices
{
    /// <summary>The watch areas.</summary>
    public required WatchAreaState Areas { get; init; }

    /// <summary>Watch this area.</summary>
    public required WatchAreaWorkflow Workflow { get; init; }

    /// <summary>The loaded charts' watch features.</summary>
    public required ChartWatchFeatures Features { get; init; }

    /// <summary>The encounters between vessels.</summary>
    public required WatchEncounterService Encounters { get; init; }

    /// <summary>The reporting items.</summary>
    public required WatchReportingService Reports { get; init; }

    /// <summary>The vessels at anchor.</summary>
    public required WatchAnchorService Anchors { get; init; }

    /// <summary>The loaded AIS layer, for the vessels' names.</summary>
    public required AisLayerSession Ais { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }
}

/// <summary>SoundCharts' vessel tags as <c>tag_vessel</c> sets them, through <see cref="VesselTagState"/>.</summary>
internal sealed class ViewerVesselTagging : IVesselTagging
{
    private readonly VesselTagState _state;
    private readonly Func<Action, Task> _invoke;

    /// <summary>Creates the adapter.</summary>
    /// <param name="state">The tags and notes.</param>
    /// <param name="invoke">Runs an action on the UI thread.</param>
    public ViewerVesselTagging(VesselTagState state, Func<Action, Task> invoke)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(invoke);
        _state = state;
        _invoke = invoke;
    }

    /// <inheritdoc />
    public IReadOnlyList<VesselTagInfo> Tags => [.. English().Definitions.Select(Info)];

    // The built-in tags are named when a snapshot is made.
    private VesselTagSnapshot English() => Strings.InEnglish(() => new VesselTagSnapshot(_state.Current.Settings));

    /// <inheritdoc />
    public VesselTagEntryInfo? Find(uint mmsi)
    {
        var snapshot = English();
        if (_state.Entry(mmsi) is not { } entry)
            return null;
        return new VesselTagEntryInfo(
            mmsi,
            [.. entry.Tags.Select(snapshot.Definition).OfType<VesselTagDefinition>().Select(Info)],
            entry.Note,
            entry.Expiry switch
            {
                VesselTagExpiry.TwelveHours => VesselTagLifetime.TwelveHours,
                VesselTagExpiry.Never => VesselTagLifetime.Never,
                _ => VesselTagLifetime.EndOfShift,
            },
            entry.ExpiresAt);
    }

    /// <inheritdoc />
    public async Task<VesselTagEntryInfo?> SetAsync(uint mmsi, VesselTagChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _invoke(() =>
        {
            var ids = change.TagIds.Concat(change.NewTagNames.Select(n => _state.AddCustomTag(n).Id)).ToList();
            var automaticOff = _state.Entry(mmsi)?.AutomaticOff ?? [];
            _state.SetVessel(mmsi, ids, automaticOff, change.Note, change.Expiry switch
            {
                VesselTagLifetime.TwelveHours => VesselTagExpiry.TwelveHours,
                VesselTagLifetime.Never => VesselTagExpiry.Never,
                _ => VesselTagExpiry.EndOfShift,
            });
        }).ConfigureAwait(false);
        return Find(mmsi);
    }

    private static VesselTagInfo Info(VesselTagDefinition definition) =>
        new(definition.Id, definition.Name, definition.Id.StartsWith("custom:", StringComparison.Ordinal));
}

/// <summary>
/// SoundCharts' chart compliance host for the MCP compliance tools (#2220, #2221),
/// delegating live violations and rule updates to <see cref="IWatchCompliance"/>
/// (and persisted <see cref="ViewerSettingsService"/>) when supplied, with a
/// standalone fallback for headless unit tests.
/// </summary>
internal sealed class ViewerComplianceHost : IComplianceHost
{
    private const string AisPrefix = "ais:";

    private readonly IDatasetCatalog _catalog;
    private readonly AisLayerSession _ais;
    private readonly FleetState _fleets;
    private readonly WatchAreaState _areas;
    private readonly TimeProvider _time;
    private readonly IWatchCompliance? _compliance;
    private readonly ViewerSettingsService? _settings;
    private readonly Func<Action, Task>? _invoke;
    private readonly ComplianceMonitor _monitor = new();
    private readonly Lock _gate = new();

    private IReadOnlyList<LoadedDataset>? _cachedDatasets;
    private ChartComplianceZoneSource? _cachedSource;
    private bool _enabled = true;
    private ComplianceOptions _options = ComplianceOptions.Default;

    /// <summary>Creates the Viewer compliance host.</summary>
    /// <param name="catalog">Loaded dataset catalog.</param>
    /// <param name="ais">Active AIS layer session.</param>
    /// <param name="fleets">Managed fleet state for vessel profiles and fleet memberships.</param>
    /// <param name="areas">Watch areas for location enrichment.</param>
    /// <param name="time">Clock; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="compliance">Optional live Watch compliance service to share state with the Watch panel.</param>
    /// <param name="settings">Optional viewer settings service to persist rule changes from MCP.</param>
    /// <param name="invoke">Optional UI-thread dispatcher for settings and service updates.</param>
    public ViewerComplianceHost(
        IDatasetCatalog catalog,
        AisLayerSession ais,
        FleetState fleets,
        WatchAreaState areas,
        TimeProvider? time = null,
        IWatchCompliance? compliance = null,
        ViewerSettingsService? settings = null,
        Func<Action, Task>? invoke = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(ais);
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(areas);
        _catalog = catalog;
        _ais = ais;
        _fleets = fleets;
        _areas = areas;
        _time = time ?? TimeProvider.System;
        _compliance = compliance;
        _settings = settings;
        _invoke = invoke;
    }

    /// <inheritdoc />
    public Task<ComplianceHostSnapshot> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = _time.GetUtcNow();

        if (_compliance is not null)
        {
            var (_, liveNames) = CollectVessels();
            return Task.FromResult(new ComplianceHostSnapshot
            {
                Time = now,
                Enabled = _compliance.IsEnabled,
                Options = _compliance.Options,
                Violations = _compliance.IsEnabled ? _compliance.Current : [],
                VesselNames = liveNames,
            });
        }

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

        var source = GetZoneSource();
        var zones = source.GetZones(now);
        var areas = _areas.Current.Areas;
        var (vessels, names) = CollectVessels();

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
            _monitor.Areas = areas;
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
    public async Task<ComplianceRuleConfig> SetRulesAsync(bool enabled, ComplianceOptions options, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(options);

        if (_compliance is not null)
        {
            var nextSettings = ToSettings(enabled, options, _settings?.WatchCompliance);
            void Apply()
            {
                if (_settings is not null)
                {
                    _settings.UpdateWatchCompliance(_ => nextSettings);
                }
                else
                {
                    _compliance.UpdateSettings(nextSettings);
                }
            }

            if (_invoke is not null)
            {
                await _invoke(Apply).ConfigureAwait(false);
            }
            else
            {
                Apply();
            }

            return new ComplianceRuleConfig(_compliance.IsEnabled, _compliance.Options);
        }

        lock (_gate)
        {
            _enabled = enabled;
            _options = options;
            _monitor.Options = enabled ? options : options with { EnabledRules = ComplianceRuleKind.None };
            if (!enabled)
            {
                _monitor.Clear();
            }

            return new ComplianceRuleConfig(_enabled, _options);
        }
    }

    private static ComplianceSettings ToSettings(bool enabled, ComplianceOptions options, ComplianceSettings? existing = null) =>
        (existing ?? new ComplianceSettings()) with
        {
            Enabled = enabled,
            TssWrongWay = (options.EnabledRules & ComplianceRuleKind.TssWrongWay) != 0,
            TssObliqueCrossing = (options.EnabledRules & ComplianceRuleKind.TssObliqueCrossing) != 0,
            SeparationZoneIncursion = (options.EnabledRules & ComplianceRuleKind.SeparationZoneIncursion) != 0,
            SpeedLimit = (options.EnabledRules & ComplianceRuleKind.SpeedLimit) != 0,
            EntryProhibited = (options.EnabledRules & ComplianceRuleKind.EntryProhibited) != 0,
            AnchoringOrStoppingProhibited = (options.EnabledRules & ComplianceRuleKind.AnchoringOrStoppingProhibited) != 0,
            FishingProhibited = (options.EnabledRules & ComplianceRuleKind.FishingProhibited) != 0,
            NavigationalWarning = (options.EnabledRules & ComplianceRuleKind.NavigationalWarning) != 0,
            DimensionLimit = (options.EnabledRules & ComplianceRuleKind.DimensionLimit) != 0,
            EntryRestricted = (options.EnabledRules & ComplianceRuleKind.EntryRestricted) != 0,
            UnderKeelClearance = (options.EnabledRules & ComplianceRuleKind.UnderKeelClearance) != 0,
            GroundingAhead = (options.EnabledRules & ComplianceRuleKind.GroundingAhead) != 0,
            SpeedLimitMarginKnots = options.SpeedLimitMargin.TotalKnots,
            DefaultMpaSpeedLimitKnots = options.DefaultMpaSpeedLimit?.TotalKnots,
            AlertCautionWarnings = options.AlertCautionWarnings,
            ExemptServiceCraft = options.ExemptServiceCraft,
        };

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
        if (_ais.Current is not { } ais)
        {
            return ([], new Dictionary<TargetId, string>());
        }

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
            Tracking.Fleet.VesselProfile? profile = null;
            IReadOnlyList<string> fleetIds = [];
            if (TryParseMmsi(target.Id, out var mmsi))
            {
                staticByMmsi.TryGetValue(mmsi, out staticData);
                profile = _fleets.FindProfile(mmsi);
                var memberships = _fleets.GetFleetMemberships(mmsi);
                if (memberships.Count > 0)
                {
                    fleetIds = [.. memberships.Select(f => f.Id)];
                }
            }

            var vesselName = !string.IsNullOrWhiteSpace(staticData?.VesselName)
                ? staticData.VesselName.Trim()
                : !string.IsNullOrWhiteSpace(profile?.Name)
                    ? profile.Name.Trim()
                    : null;
            if (!string.IsNullOrWhiteSpace(vesselName))
            {
                names[target.Id] = vesselName;
            }

            int? navStatus = navStatusById.TryGetValue(target.Id, out var status) ? (int)status : null;
            var draught = staticData?.DraughtMetres is > 0 and var d && double.IsFinite(d)
                ? Depth.FromMetres(d)
                : profile?.Draft;
            var length = staticData?.Dimensions is { LengthMetres: > 0 } dimsLen
                ? Length.FromMetres(dimsLen.LengthMetres)
                : profile?.Length;
            var beam = staticData?.Dimensions is { BeamMetres: > 0 } dimsBeam
                ? Length.FromMetres(dimsBeam.BeamMetres)
                : profile?.Beam;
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
                FleetIds = fleetIds,
            });
        }

        return (vessels, names);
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
}
