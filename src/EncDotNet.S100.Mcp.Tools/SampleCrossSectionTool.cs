using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.Pipelines.Time;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>Request payload for <see cref="SampleCrossSectionTool"/>.</summary>
/// <param name="A">The start of the line, in WGS-84.</param>
/// <param name="B">The end of the line, in WGS-84.</param>
/// <param name="NeededDepthMeters">The depth the vessel needs; instead of <paramref name="DraftMeters"/>.</param>
/// <param name="DraftMeters">The draft: the needed depth is this plus <paramref name="SquatMeters"/> and <paramref name="RequiredUkcMeters"/>.</param>
/// <param name="SquatMeters">With a draft, the squat allowance; default 0.</param>
/// <param name="RequiredUkcMeters">With a draft, the required under-keel clearance; default 0.</param>
/// <param name="Time">
/// The time of the water level. <c>null</c> follows the host's map; a host
/// with no map takes the first water-level time step on the line, or now
/// where no dataset has one.
/// </param>
/// <param name="Times">
/// A range or series for the width over time, beside the section at
/// <paramref name="Time"/>; an instant stands in for <paramref name="Time"/>.
/// </param>
/// <param name="OutOfRange">Handling of a time outside the water-level data; see <see cref="SampleCoverageRequest.OutOfRange"/>.</param>
/// <param name="MaxSamples">The most samples to return; 0 returns none. The widths always use every sample.</param>
/// <param name="Map">A host with several maps: the map whose time to follow when no time is given; <c>null</c> follows the active map.</param>
public sealed record SampleCrossSectionRequest(
    [property: Description("The start of the line (the left end of the section), WGS-84.")] GeoPosition A,
    [property: Description("The end of the line (the right end of the section), WGS-84.")] GeoPosition B,
    [property: Description("The depth the vessel needs, in metres; instead of DraftMeters.")] double? NeededDepthMeters = null,
    [property: Description("Draft in metres: the needed depth is draft + squat + required UKC.")] double? DraftMeters = null,
    [property: Description("With a draft, the squat allowance in metres; default 0.")] double? SquatMeters = null,
    [property: Description("With a draft, the required under-keel clearance in metres; default 0.")] double? RequiredUkcMeters = null,
    [property: Description("UTC ISO-8601 time of the water level; null follows the host's map, else the first water-level step.")] DateTimeOffset? Time = null,
    [property: Description("Optional TimeQuery: a range or series adds the width over time; an instant stands in for 'Time'.")] TimeQuery? Times = null,
    [property: Description("Handling of a time outside the water-level data: Error (default) or Nearest.")] TimeOutOfRangePolicy OutOfRange = TimeOutOfRangePolicy.Error,
    [property: Description("The most samples to return (default 50; 0 for none).")] int MaxSamples = SampleCrossSectionTool.DefaultMaxSamples,
    [property: Description("A host with several maps: the map (an id from list_maps) whose time to follow when no time is given; null follows the active map.")] string? Map = null);

/// <summary>A cross section at one time, from <see cref="CrossSection"/> and <see cref="CrossSectionEvaluation"/>.</summary>
/// <param name="LengthMeters">The line's length.</param>
/// <param name="BearingDegrees">The initial true bearing from A to B.</param>
/// <param name="Time">The time the section is for.</param>
/// <param name="TimeBasis">Where the time came from.</param>
/// <param name="TimeStatus">Whether the requested time had data.</param>
/// <param name="NeededDepthMeters">The needed depth.</param>
/// <param name="NavigableWidthMeters">The longest stretch's width.</param>
/// <param name="IsAtLeast">Whether the real width may be more.</param>
/// <param name="NavigableWidthLessUncertaintyMeters">The width with the S-102 uncertainty taken off.</param>
/// <param name="ShortfallMeters">How much water is missing when no stretch is deep enough.</param>
/// <param name="Stretches">The stretches deep enough.</param>
/// <param name="StretchCount">How many stretches there are.</param>
/// <param name="Gaps">The runs that aren't counted.</param>
/// <param name="GapCount">How many gaps there are.</param>
/// <param name="Dangers">The charted dangers near the line.</param>
/// <param name="DangerCount">How many dangers there are.</param>
/// <param name="Confidence">The lower-confidence reasons.</param>
/// <param name="WaterLevelReasons">Why the water level isn't applied at some samples.</param>
/// <param name="DepthSources">The datasets that supplied depths.</param>
/// <param name="WaterLevelSources">The water-level sources read.</param>
/// <param name="SampleSpacingMeters">The distance between the samples the widths use.</param>
/// <param name="IsSpacingLimited">Whether the sample limit made the spacing coarser than the data.</param>
/// <param name="SampleCount">How many samples the widths use.</param>
/// <param name="ReturnedEveryMeters">The stretch each returned sample stands for.</param>
/// <param name="Samples">The returned samples.</param>
/// <param name="Widths">The width over time.</param>
/// <param name="WidthStepSeconds">The step of <paramref name="Widths"/>.</param>
public sealed record SampleCrossSectionResult(
    [property: Description("The line's length in metres, along the WGS-84 geodesic.")] double LengthMeters,
    [property: Description("The initial bearing from A to B, degrees true. Widths are along the line, so a line that isn't square to the channel overstates them.")] double BearingDegrees,
    [property: Description("The time the section is for, UTC.")] DateTimeOffset Time,
    [property: Description("Where the time came from: \"requested\", \"map\" (the host's map time), \"first_step\" (the first water-level step on the line) or \"now\" (no map and no water-level dataset).")] string TimeBasis,
    [property: Description("\"in_range\", or \"before_start\" / \"after_end\" when outOfRange=nearest moved the time to the nearest one with data.")] string TimeStatus,
    [property: Description("The needed depth in metres, as given or draft + squat + required UKC. A missing or refused water level never changes it.")] double NeededDepthMeters,
    [property: Description("The navigable width: the longest single stretch at least the needed depth, rounded down to a whole metre; 0 when none is. Stretches are never added.")] double NavigableWidthMeters,
    [property: Description("True when the real width may be more: the widest stretch ends at a gap in the data or the end of the line, or its depths are S-101 area minimums.")] bool IsAtLeast,
    [property: Description("The navigable width with each S-102 depth's uncertainty taken off.")] double? NavigableWidthLessUncertaintyMeters,
    [property: Description("When no stretch is deep enough: how many metres of water are missing at the deepest sample; null otherwise.")] double? ShortfallMeters,
    [property: Description("The stretches deep enough, from A to B; the widest 100.")] IReadOnlyList<CrossSectionStretchSummary> Stretches,
    [property: Description("How many stretches there are, returned or not.")] int StretchCount,
    [property: Description("The runs of samples that aren't counted, with why, from A to B; the longest 100.")] IReadOnlyList<CrossSectionGapSummary> Gaps,
    [property: Description("How many gaps there are, returned or not.")] int GapCount,
    [property: Description("The charted wrecks, obstructions and rocks within 50 m of the line, from A to B; at most 100, those that end a stretch first.")] IReadOnlyList<CrossSectionDangerSummary> Dangers,
    [property: Description("How many dangers there are, returned or not.")] int DangerCount,
    [property: Description("Lower-confidence reasons, as check_route gives them: charted_depth_from_s101, datum_unconfirmed, water_level_predicted. Empty at full confidence.")] IReadOnlyList<string> Confidence,
    [property: Description("Why the water level isn't applied at some samples: \"datum_mismatch\", \"no_coverage\", \"no_data\", \"before_start\", \"after_end\". For the first three the depth there is at chart datum. Empty when it's applied everywhere.")] IReadOnlyList<string> WaterLevelReasons,
    [property: Description("The datasets that supplied charted depths, in order of first use.")] IReadOnlyList<CrossSectionDepthSource> DepthSources,
    [property: Description("The water-level sources read, also when one wasn't applied.")] IReadOnlyList<CrossSectionWaterLevelSource> WaterLevelSources,
    [property: Description("The distance between the samples the widths, stretches and gaps use, in metres.")] double SampleSpacingMeters,
    [property: Description("True when the limit of 2,000 samples made the spacing coarser than the data; use a shorter line.")] bool IsSpacingLimited,
    [property: Description("How many samples the widths use.")] int SampleCount,
    [property: Description("The length of line each returned sample stands for, in metres: equal to sampleSpacingMeters when none is thinned; null when none is returned.")] double? ReturnedEveryMeters,
    [property: Description("The samples from A to B, thinned to maxSamples: the first, the last and the shallowest of each run between.")] IReadOnlyList<CrossSectionSampleSummary> Samples,
    [property: Description("With a range or series 'times': the navigable width at each step.")] IReadOnlyList<CrossSectionWidthSummary>? Widths = null,
    [property: Description("The step of 'widths', in seconds.")] double? WidthStepSeconds = null)
{
    /// <summary>Datasets on the line the host has open but couldn't read, so their depths and dangers aren't in the section; <c>null</c> when there are none.</summary>
    [Description("Datasets on the line the host has open but couldn't read, so their depths and dangers aren't in the section; null when there are none.")]
    public UnreadDatasets? DatasetsNotRead { get; init; }
}

/// <summary>A run of samples that are all deep enough (<see cref="CrossSectionStretch"/>).</summary>
/// <param name="StartMeters">The first sample's distance from A.</param>
/// <param name="EndMeters">The last sample's distance from A.</param>
/// <param name="WidthMeters">The width.</param>
/// <param name="IsAtLeast">Whether the real width may be more.</param>
/// <param name="StartLimit">What ends it towards A.</param>
/// <param name="EndLimit">What ends it towards B.</param>
/// <param name="FromDepthAreas">Whether any depth is an S-101 area minimum.</param>
/// <param name="ShallowestDepthMeters">The least depth in it.</param>
public sealed record CrossSectionStretchSummary(
    [property: Description("Distance from A to the first deep-enough sample, in metres.")] double StartMeters,
    [property: Description("Distance from A to the last deep-enough sample, in metres.")] double EndMeters,
    [property: Description("The stretch's width, rounded down to a whole metre.")] double WidthMeters,
    [property: Description("True when the real width may be more.")] bool IsAtLeast,
    [property: Description("What ends it towards A: \"too_shallow\", \"danger\", \"gap\" or \"line_end\".")] string StartLimit,
    [property: Description("What ends it towards B: \"too_shallow\", \"danger\", \"gap\" or \"line_end\".")] string EndLimit,
    [property: Description("True when any of its depths is the minimum of an S-101 depth or dredged area.")] bool FromDepthAreas,
    [property: Description("The least depth in it, with the water level, in metres.")] double ShallowestDepthMeters);

/// <summary>A run of samples that aren't counted (<see cref="CrossSectionGap"/>).</summary>
/// <param name="Reason">Why.</param>
/// <param name="StartMeters">The first sample's distance from A.</param>
/// <param name="EndMeters">The last sample's distance from A.</param>
/// <param name="DangerIndex">The danger, for that reason.</param>
public sealed record CrossSectionGapSummary(
    [property: Description("Why: \"no_charted_depth\" (land or off the chart), \"sounding_only\" (one nearby sounding doesn't describe the seabed), \"outside_water_level_time\" or \"danger\".")] string Reason,
    [property: Description("Distance from A to its first sample, in metres.")] double StartMeters,
    [property: Description("Distance from A to its last sample, in metres.")] double EndMeters,
    [property: Description("For \"danger\", the 'index' of the danger in 'dangers'.")] int? DangerIndex = null);

/// <summary>A charted danger near the line (<see cref="CrossSectionDanger"/>) at the section's time.</summary>
/// <param name="Index">Its index, from A.</param>
/// <param name="DatasetId">The cell.</param>
/// <param name="FeatureId">The feature's record id.</param>
/// <param name="FeatureType">The feature type.</param>
/// <param name="Latitude">The latitude of its point nearest the line.</param>
/// <param name="Longitude">The longitude of its point nearest the line.</param>
/// <param name="DistanceMeters">Its distance from A along the line.</param>
/// <param name="OffsetMeters">Its distance from the line.</param>
/// <param name="Judgement">How it compares with the needed depth.</param>
/// <param name="ChartedDepthMeters">Its charted depth.</param>
/// <param name="DepthIsDefault">Whether that depth is the S-101 default clearance depth.</param>
/// <param name="DepthMeters">Its depth with the water level.</param>
public sealed record CrossSectionDangerSummary(
    [property: Description("Its index among the dangers, ordered from A.")] int Index,
    [property: Description("The cell that charts it.")] string DatasetId,
    [property: Description("Its record id, for describe_feature.")] string FeatureId,
    [property: Description("Wreck, Obstruction or UnderwaterAwashRock.")] string FeatureType,
    [property: Description("Latitude of its point nearest the line, decimal degrees WGS-84.")] double Latitude,
    [property: Description("Longitude of its point nearest the line, decimal degrees WGS-84.")] double Longitude,
    [property: Description("Its distance from A along the line, in metres.")] double DistanceMeters,
    [property: Description("Its distance from the line, in metres; 0 when the line crosses it.")] double OffsetMeters,
    [property: Description("\"deep_enough\", \"too_shallow\" or \"unknown_depth\"; the last two end the stretch they stand in.")] string Judgement,
    [property: Description("The charted depth it's judged by, in metres; null when unknown.")] double? ChartedDepthMeters = null,
    [property: Description("True when that depth is the S-101 defaultClearanceDepth, a stand-in for judging it, not a sounding.")] bool DepthIsDefault = false,
    [property: Description("Its charted depth plus the water level where one applies, in metres; null when unknown.")] double? DepthMeters = null);

/// <summary>A dataset that supplied charted depths.</summary>
/// <param name="DatasetId">The dataset or cell.</param>
/// <param name="Kinds">The kinds of depth it supplied.</param>
/// <param name="VerticalDatum">Its vertical datum.</param>
public sealed record CrossSectionDepthSource(
    [property: Description("The dataset or cell.")] string DatasetId,
    [property: Description("The kinds of depth it supplied: \"bathymetry\" (S-102), \"dredged_area\", \"depth_area\" or \"sounding\".")] IReadOnlyList<string> Kinds,
    [property: Description("The depths' vertical datum; null when not declared.")] CheckRouteDatum? VerticalDatum);

/// <summary>A water-level source read for the section.</summary>
/// <param name="DatasetId">The dataset, or <c>tide-predictions</c>.</param>
/// <param name="SourceKind"><c>grid</c>, <c>station</c> or <c>prediction</c>.</param>
/// <param name="VerticalDatum">Its vertical datum.</param>
/// <param name="StationId">The S-104 station.</param>
/// <param name="StationName">The S-104 station's name.</param>
/// <param name="Source">For a prediction, the station and the caveat.</param>
public sealed record CrossSectionWaterLevelSource(
    [property: Description("The dataset, or \"tide-predictions\" for a prediction.")] string DatasetId,
    [property: Description("\"grid\" or \"station\" (S-104), or \"prediction\".")] string SourceKind,
    [property: Description("The heights' vertical datum; null when not declared.")] CheckRouteDatum? VerticalDatum,
    [property: Description("The station, for a station series or a prediction.")] string? StationId = null,
    [property: Description("The station's name, when known.")] string? StationName = null,
    [property: Description("For a prediction, the station and the caveat to quote with the width; null for S-104.")] SampleSource? Source = null);

/// <summary>One sample of the section at its time (<see cref="CrossSectionSample"/>, <see cref="CrossSectionPoint"/>).</summary>
/// <param name="DistanceMeters">The distance from A.</param>
/// <param name="State">Whether it's deep enough.</param>
/// <param name="Gap">Why it isn't counted.</param>
/// <param name="ChartedDepthMeters">The charted depth.</param>
/// <param name="Kind">The kind of charted depth.</param>
/// <param name="DepthRangeMaximumMeters">For an area, its maximum depth.</param>
/// <param name="WaterLevelMeters">The applied water level.</param>
/// <param name="WaterLevelStatus">Whether a water level is applied.</param>
/// <param name="DepthMeters">The charted depth plus the applied water level.</param>
public sealed record CrossSectionSampleSummary(
    [property: Description("Distance from A along the line, in metres.")] double DistanceMeters,
    [property: Description("\"navigable\", \"too_shallow\" or \"gap\".")] string State,
    [property: Description("For a gap, why: as in 'gaps'.")] string? Gap,
    [property: Description("Charted depth in metres, positive down (an area's minimum depth); null where none is charted.")] double? ChartedDepthMeters,
    [property: Description("\"bathymetry\" (S-102), \"dredged_area\", \"depth_area\" or \"sounding\".")] string? Kind,
    [property: Description("For an area, its maximum depth in metres when charted.")] double? DepthRangeMaximumMeters,
    [property: Description("The water level added, in metres above the datum; null when none is applied.")] double? WaterLevelMeters,
    [property: Description("\"applied\", \"datum_mismatch\", \"no_coverage\", \"before_start\", \"after_end\" or \"no_data\".")] string WaterLevelStatus,
    [property: Description("Charted depth plus the water level, or the charted depth alone where none is applied, in metres; null where it isn't known.")] double? DepthMeters);

/// <summary>The navigable width at one time.</summary>
/// <param name="Time">The time.</param>
/// <param name="NavigableWidthMeters">The width, or <c>null</c> outside the water-level data.</param>
/// <param name="IsAtLeast">Whether the real width may be more.</param>
/// <param name="HasSurface">Whether a water level was applied.</param>
public sealed record CrossSectionWidthSummary(
    [property: Description("The time, UTC.")] DateTimeOffset Time,
    [property: Description("The navigable width in metres; null when the time is outside the water-level data.")] double? NavigableWidthMeters,
    [property: Description("True when the real width may be more.")] bool IsAtLeast,
    [property: Description("True when a water level is applied on some of the line; false means the width is at chart datum, or unknown.")] bool HasSurface);

/// <summary>
/// The <c>sample_cross_section</c> MCP tool: the depth along a straight line
/// between two positions, the water surface at a time and the navigable
/// width, from <see cref="CrossSection"/>
/// (<c>docs/design/cross-section.md</c>).
/// </summary>
/// <remarks>
/// It reads the host's route-check sources, so its depths and water levels
/// are those of <c>sample</c> and <c>check_route</c> for the same point and
/// time. Not for navigation.
/// </remarks>
public sealed class SampleCrossSectionTool
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "sample_cross_section";

    /// <summary>The samples returned when a request doesn't say.</summary>
    public const int DefaultMaxSamples = 50;

    /// <summary>The most times one request gives a width at.</summary>
    public const int MaxWidthTimes = 500;

    /// <summary>The step between widths for a range with no step of its own: 30 minutes.</summary>
    public static TimeSpan DefaultWidthStep { get; } = TimeSpan.FromMinutes(30);

    private const int MaxListed = 100;

    private readonly IDatasetCatalog _catalog;
    private readonly RouteCheckSourceCache _sources;
    private readonly TimeProvider _time;
    private readonly EncDotNet.S100.Hosting.ICapabilityAccessor<IMapDrawState>? _drawStates;

    /// <summary>Creates the tool.</summary>
    /// <param name="catalog">The catalog of loaded datasets.</param>
    /// <param name="sources">The host's route-check sources.</param>
    /// <param name="time">The clock, for a request with no time where no dataset has a water level.</param>
    /// <param name="drawStates">What the host's maps draw, so a request with no time follows the map's time; <c>null</c> for a host with no map.</param>
    public SampleCrossSectionTool(
        IDatasetCatalog catalog,
        RouteCheckSourceCache sources,
        TimeProvider time,
        EncDotNet.S100.Hosting.ICapabilityAccessor<IMapDrawState>? drawStates = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(time);
        _catalog = catalog;
        _sources = sources;
        _time = time;
        _drawStates = drawStates;
    }

    /// <summary>Executes the tool.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the sampling.</param>
    /// <returns>The section, or the error.</returns>
    public async Task<ToolResult<SampleCrossSectionResult>> InvokeAsync(SampleCrossSectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (Validate(request) is { } invalid)
        {
            return ToolResult<SampleCrossSectionResult>.Err(invalid);
        }

        IMapDrawState? drawState = null;
        if (_drawStates is not null)
        {
            if (MapTargets.TryResolve(_drawStates, request.Map, out drawState) is { } mapError)
            {
                return ToolResult<SampleCrossSectionResult>.Err(mapError);
            }
        }
        else if (!string.IsNullOrWhiteSpace(request.Map))
        {
            return ToolResult<SampleCrossSectionResult>.Err(new MapNotFound(request.Map, []));
        }

        var mapTime = drawState?.Time;

        // The host may not have read every chart on the line yet.
        var reader = new CatalogAreaReader(_catalog);
        await reader.ReadWithStationsAsync(RouteReadArea.Along(request.A, request.B), _sources, cancellationToken).ConfigureAwait(false);
        var unread = UnreadDatasets.From(reader.Unread);
        var sources = _sources.Get(_catalog.Datasets);
        var result = await Task.Run(() => Run(request, sources, mapTime, cancellationToken), cancellationToken).ConfigureAwait(false);
        return result.TryGetError(out var error)
            ? ToolResult<SampleCrossSectionResult>.Err(error with { DatasetsNotRead = unread })
            : result.TryGetValue(out var section) ? ToolResult<SampleCrossSectionResult>.Ok(section with { DatasetsNotRead = unread }) : result;
    }

    private ToolResult<SampleCrossSectionResult> Run(
        SampleCrossSectionRequest request,
        RouteCheckSources sources,
        DateTimeOffset? mapTime,
        CancellationToken cancellationToken)
    {
        var section = CrossSection.Build(request.A, request.B, sources, cancellationToken);
        var needed = Depth.FromMetres(request.NeededDepthMeters
            ?? (request.DraftMeters!.Value + (request.SquatMeters ?? 0) + (request.RequiredUkcMeters ?? 0)));

        var timeParameter = request.Times is TimeQuery.Instant ? "times" : "time";
        var (time, basis) = (request.Times as TimeQuery.Instant)?.Value is { } instant ? (instant, "requested")
            : request.Time is { } requested ? (requested, "requested")
            : mapTime is { } followed ? (followed, "map")
            : section.WaterLevelTimeRange() is { } range ? (Utc(range.Start), "first_step")
            : (_time.GetUtcNow(), "now");
        time = time.ToUniversalTime();

        var evaluation = section.Evaluate(time, needed);
        var timeStatus = "in_range";
        if (evaluation.IsOutsideWaterLevelTime)
        {
            var miss = OutOfRange(section, timeParameter, time, time, time);
            if (request.OutOfRange == TimeOutOfRangePolicy.Error)
            {
                return ToolResult<SampleCrossSectionResult>.Err(miss);
            }

            evaluation = section.Evaluate(miss.NearestStep, needed);
            if (evaluation.IsOutsideWaterLevelTime)
            {
                return ToolResult<SampleCrossSectionResult>.Err(miss);
            }

            timeStatus = miss.NearestStep > time ? "before_start" : "after_end";
            time = miss.NearestStep;
        }

        IReadOnlyList<CrossSectionWidthSummary>? widths = null;
        double? widthStep = null;
        if (Window(request.Times) is { } window)
        {
            // One evaluation at a time: a section has up to 2,000 points.
            var list = new List<CrossSectionWidthSummary>(window.EstimatedCount);
            foreach (var at in window.Enumerate())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var e = section.Evaluate(at, needed);
                list.Add(new CrossSectionWidthSummary(at.ToUniversalTime(), e.NavigableWidth?.TotalMetres, Widest(e)?.IsAtLeast ?? false, e.HasSurface));
            }

            // As a window in 'sample': refused only when none of it has data.
            if (list.TrueForAll(w => w.NavigableWidthMeters is null))
            {
                return ToolResult<SampleCrossSectionResult>.Err(OutOfRange(section, "times", null, window.From, window.To));
            }

            widths = list;
            widthStep = window.Step.TotalSeconds;
        }

        return ToolResult<SampleCrossSectionResult>.Ok(Result(section, evaluation, time, basis, timeStatus, request.MaxSamples, widths, widthStep));
    }

    private SampleCrossSectionResult Result(
        CrossSection section,
        CrossSectionEvaluation evaluation,
        DateTimeOffset time,
        string basis,
        string timeStatus,
        int maxSamples,
        IReadOnlyList<CrossSectionWidthSummary>? widths,
        double? widthStep)
    {
        var (samples, every) = Thin(section, evaluation, maxSamples);
        var dangers = section.Dangers.Select((danger, i) => (Danger: danger, State: evaluation.Dangers[i], Index: i)).ToList();
        var spacing = section.SampleSpacing.TotalMetres;
        return new SampleCrossSectionResult(
            Round(section.Length.TotalMetres, 1),
            Round(section.Bearing.TotalDegrees, 1),
            time,
            basis,
            timeStatus,
            Round(evaluation.NeededDepth.TotalMetres, 3),
            evaluation.NavigableWidth?.TotalMetres ?? 0,
            Widest(evaluation)?.IsAtLeast ?? false,
            evaluation.NavigableWidthLessUncertainty?.TotalMetres,
            evaluation.Shortfall is { } shortfall ? Round(shortfall.TotalMetres, 3) : null,
            Most(evaluation.Stretches, s => s.Width.TotalMetres).Select(Stretch).ToList(),
            evaluation.Stretches.Count,
            Most(evaluation.Gaps, g => (g.End - g.Start).TotalMetres)
                .Select(g => new CrossSectionGapSummary(Snake(g.Reason), Round(g.Start.TotalMetres, 1), Round(g.End.TotalMetres, 1), g.DangerIndex)).ToList(),
            evaluation.Gaps.Count,
            Most(dangers, d => d.State.Judgement == CrossSectionDangerJudgement.DeepEnough ? 0 : 1).Select(d => Danger(d.Danger, d.State, d.Index)).ToList(),
            dangers.Count,
            CheckRouteResult.ConfidenceCodes(Confidence(section, evaluation)),
            evaluation.WaterLevelReasons.Select(SampleTool.Snake).ToList(),
            DepthSources(section),
            WaterLevelSources(evaluation),
            Round(spacing, 2),
            section.IsSpacingLimited,
            section.Samples.Count,
            samples.Count == 0 ? null : Round(every * spacing, 2),
            samples,
            widths,
            widthStep);
    }

    private static InvalidArgument? Validate(SampleCrossSectionRequest request)
    {
        if (ValidatePosition("a", request.A) is { } a)
        {
            return a;
        }

        if (ValidatePosition("b", request.B) is { } b)
        {
            return b;
        }

        if (!(EncDotNet.S100.Geodesy.Wgs84Geodesy.GeodesicDistanceMetres(request.A, request.B) > 0))
        {
            return new InvalidArgument("b", "must differ from a");
        }

        if ((request.NeededDepthMeters is null) == (request.DraftMeters is null))
        {
            return new InvalidArgument("neededDepthMeters", "give neededDepthMeters, or draftMeters with optional squatMeters and requiredUkcMeters");
        }

        if (Arguments.NotPositive(request.NeededDepthMeters))
        {
            return new InvalidArgument("neededDepthMeters", "must be a positive number of metres");
        }

        if (Arguments.NotPositive(request.DraftMeters))
        {
            return new InvalidArgument("draftMeters", "must be a positive number of metres");
        }

        foreach (var (name, value) in new[] { ("squatMeters", request.SquatMeters), ("requiredUkcMeters", request.RequiredUkcMeters) })
        {
            if (value is not null && request.DraftMeters is null)
            {
                return new InvalidArgument(name, "goes with draftMeters");
            }

            if (Arguments.Negative(value))
            {
                return new InvalidArgument(name, "must be zero or more metres");
            }
        }

        if (request.MaxSamples is < 0 or 1 or > CrossSection.MaxSamples)
        {
            return new InvalidArgument("maxSamples", $"must be 0, or 2 to {CrossSection.MaxSamples.ToString(CultureInfo.InvariantCulture)}");
        }

        if (Window(request.Times) is { EstimatedCount: > MaxWidthTimes and var count } window)
        {
            var step = Math.Ceiling((window.To - window.From).TotalSeconds / (MaxWidthTimes - 1));
            return new InvalidArgument(
                "times",
                FormattableString.Invariant($"gives {count} times, more than {MaxWidthTimes}; use a series with stepSeconds of at least {step:0}"));
        }

        return null;
    }

    private static InvalidArgument? ValidatePosition(string name, GeoPosition position) =>
        !double.IsFinite(position.Latitude) || Math.Abs(position.Latitude) > 90 ? new InvalidArgument(name, "latitude must be in [-90, 90]")
        : !double.IsFinite(position.Longitude) || Math.Abs(position.Longitude) > 180 ? new InvalidArgument(name, "longitude must be in [-180, 180]")
        : null;

    private static TimeQuery.Series? Window(TimeQuery? times) => times switch
    {
        TimeQuery.Range range => new TimeQuery.Series(range.From, range.To, DefaultWidthStep),
        TimeQuery.Series series => series,
        _ => null,
    };

    // The time_out_of_range a sample at the line's points would give: every
    // water-level dataset on the line, and the end of its range nearest the
    // time. A prediction has no range.
    private static TimeOutOfRange OutOfRange(CrossSection section, string parameter, DateTimeOffset? requested, DateTimeOffset from, DateTimeOffset to)
    {
        var candidates = section.Samples
            .Select(s => s.Series)
            .Distinct(ReferenceEqualityComparer.Instance)
            .Cast<IReadOnlyList<IWaterLevelSeries>>()
            .SelectMany(s => s)
            .Where(s => !s.Source.IsPredicted)
            .Select(s => new DatasetTimeRange(new DatasetId(s.Source.DatasetId), Utc(s.Start), Utc(s.End), null))
            .Distinct()
            .ToList();

        // A series that covers the instant (on another datum, say) isn't the
        // one that's missing. A window's steps can also fall either side of a
        // short range.
        var (nearest, step) = candidates
            .Where(c => from != to || c.ValidTo < from || c.ValidFrom > to)
            .Select(c => (Candidate: c, Step: c.ValidTo < from ? c.ValidTo : c.ValidFrom > from ? c.ValidFrom : from))
            .MinBy(c => c.Step < from ? from - c.Step : c.Step > to ? c.Step - to : TimeSpan.Zero);
        return new TimeOutOfRange(parameter, requested, from, to, nearest.DatasetId, nearest.ValidFrom, nearest.ValidTo, step, null, candidates);
    }

    private static DateTimeOffset Utc(DateTime time) =>
        new(time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime());

    private static CrossSectionStretch? Widest(CrossSectionEvaluation evaluation) =>
        evaluation.Stretches.MaxBy(s => s.Width.TotalMetres);

    // The items that matter most, up to the limit, in their own order.
    private static IEnumerable<T> Most<T>(IReadOnlyList<T> items, Func<T, double> weight) =>
        items.Count <= MaxListed
            ? items
            : items.Select((item, i) => (Item: item, Index: i))
                .OrderByDescending(x => weight(x.Item))
                .Take(MaxListed)
                .OrderBy(x => x.Index)
                .Select(x => x.Item);

    // The first and last samples, and of each run between them the
    // shallowest, so thinning never hides a shoal.
    private static (IReadOnlyList<CrossSectionSampleSummary> Samples, int Every) Thin(CrossSection section, CrossSectionEvaluation evaluation, int max)
    {
        if (max == 0)
        {
            return ([], 0);
        }

        var last = section.Samples.Count - 1;
        var between = last - 1;
        var every = between <= 0 ? 1
            : max == 2 ? last
            : (int)Math.Ceiling(between / (double)(max - 2));
        var kept = new List<int> { 0 };
        if (max > 2)
        {
            for (var i = 1; i < last; i += every)
            {
                kept.Add(Enumerable.Range(i, Math.Min(every, last - i))
                    .MinBy(k => evaluation.Points[k].Depth?.TotalMetres ?? section.Samples[k].Depth?.DepthMeters ?? double.PositiveInfinity));
            }
        }

        kept.Add(last);
        return (kept.Select(i => Sample(section.Samples[i], evaluation.Points[i])).ToList(), every);
    }

    private static CrossSectionSampleSummary Sample(CrossSectionSample sample, CrossSectionPoint point)
    {
        var depth = sample.Depth is { } charted ? SampleTool.ToValue(charted) : null;
        return new CrossSectionSampleSummary(
            Round(sample.Distance.TotalMetres, 1),
            point.State switch
            {
                CrossSectionPointState.Navigable => "navigable",
                CrossSectionPointState.TooShallow => "too_shallow",
                _ => "gap",
            },
            point.Gap is { } gap ? Snake(gap) : null,
            depth is null ? null : Round(depth.DepthMeters, 3),
            depth?.Kind,
            depth?.DepthRangeMaximumMeters,
            point.WaterLevelHeight is { } height ? Round(height.TotalMetres, 3) : null,
            SampleTool.Snake(point.WaterLevel.Status),
            point.Depth is { } available ? Round(available.TotalMetres, 3) : null);
    }

    private static CrossSectionStretchSummary Stretch(CrossSectionStretch stretch) => new(
        Round(stretch.Start.TotalMetres, 1),
        Round(stretch.End.TotalMetres, 1),
        stretch.Width.TotalMetres,
        stretch.IsAtLeast,
        Snake(stretch.StartLimit),
        Snake(stretch.EndLimit),
        stretch.FromDepthAreas,
        Round(stretch.ShallowestDepth.TotalMetres, 3));

    private static CrossSectionDangerSummary Danger(CrossSectionDanger danger, CrossSectionDangerState state, int index) => new(
        index,
        danger.Feature.Cell.DatasetId,
        danger.Feature.FeatureId,
        danger.Feature.FeatureType,
        Round(danger.Position.Latitude, 7),
        Round(danger.Position.Longitude, 7),
        Round(danger.Distance.TotalMetres, 1),
        Round(danger.Offset.TotalMetres, 1),
        state.Judgement switch
        {
            CrossSectionDangerJudgement.DeepEnough => "deep_enough",
            CrossSectionDangerJudgement.TooShallow => "too_shallow",
            _ => "unknown_depth",
        },
        danger.ChartedDepth is { } charted ? Round(charted.TotalMetres, 3) : null,
        danger.ChartedDepth is not null && danger.Feature.DepthIsDefault,
        state.Depth is { } depth ? Round(depth.TotalMetres, 3) : null);

    private static ConfidenceReasons Confidence(CrossSection section, CrossSectionEvaluation evaluation)
    {
        var reasons = ConfidenceReasons.None;
        if (section.Samples.Any(s => s.Depth?.IsLowConfidence == true))
        {
            reasons |= ConfidenceReasons.ChartedDepthFromS101;
        }

        if (evaluation.IsDatumUnconfirmed)
        {
            reasons |= ConfidenceReasons.DatumUnconfirmed;
        }

        if (evaluation.IsPredicted)
        {
            reasons |= ConfidenceReasons.WaterLevelPredicted;
        }

        return reasons;
    }

    private static List<CrossSectionDepthSource> DepthSources(CrossSection section) => section.Samples
        .Select(s => s.Depth is { DatasetId: { } id } depth ? (Id: id, Kind: SampleTool.Snake(depth.Kind), Datum: depth.VerticalDatum) : default)
        .Where(d => d.Id is not null)
        .GroupBy(d => (d.Id, d.Datum))
        .Select(g => new CrossSectionDepthSource(g.Key.Id, g.Select(d => d.Kind).Distinct().ToList(), Datum(g.Key.Datum)))
        .ToList();

    // A grid is one source however many of its cells the line crosses.
    private List<CrossSectionWaterLevelSource> WaterLevelSources(CrossSectionEvaluation evaluation) => evaluation.WaterLevelSources
        .DistinctBy(s => (s.DatasetId, s.Kind, s.StationId))
        .Select(s => new CrossSectionWaterLevelSource(
            s.DatasetId,
            SampleTool.Snake(s.Kind),
            Datum(s.VerticalDatum),
            s.StationId,
            s.StationName,
            s.IsPredicted ? SampleTool.PredictionSource(s, _sources.TidePredictions?.Retrieved) : null))
        .ToList();

    private static CheckRouteDatum? Datum(int? code) => code is { } c ? new CheckRouteDatum(c, VerticalDatums.GetLabel(c)) : null;

    private static string Snake(CrossSectionGapReason reason) => reason switch
    {
        CrossSectionGapReason.NoChartedDepth => "no_charted_depth",
        CrossSectionGapReason.SoundingOnly => "sounding_only",
        CrossSectionGapReason.OutsideWaterLevelTime => "outside_water_level_time",
        _ => "danger",
    };

    private static string Snake(CrossSectionLimit limit) => limit switch
    {
        CrossSectionLimit.TooShallow => "too_shallow",
        CrossSectionLimit.Danger => "danger",
        CrossSectionLimit.Gap => "gap",
        _ => "line_end",
    };

    private static double Round(double value, int digits) => Math.Round(value, digits);
}
