using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Mcp.Watch;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The shore watch tools (#2051): the Watch panel's areas, encounters, reports and anchored vessels, and vessel tags.</summary>
internal sealed class WatchMcpToolGroup : IViewerMcpToolGroup
{
    private readonly IShoreWatch _watch;
    private readonly IVesselTagging _tagging;

    public WatchMcpToolGroup(IShoreWatch watch, IVesselTagging tagging)
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(tagging);
        _watch = watch;
        _tagging = tagging;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Watch;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() => McpToolsets.AssignDefault(Toolset, WatchMcpTools.Create(_watch, _tagging));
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
    public IReadOnlyList<VesselTagInfo> Tags => [.. _state.Current.Definitions.Select(Info)];

    /// <inheritdoc />
    public VesselTagEntryInfo? Find(uint mmsi)
    {
        var snapshot = _state.Current;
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
