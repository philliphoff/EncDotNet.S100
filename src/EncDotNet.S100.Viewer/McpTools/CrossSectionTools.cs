using System.ComponentModel;
using System.Text.Json;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.CrossSections;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>The depth the shown section is measured against.</summary>
[Description("The needed depth and what it's made of.")]
internal sealed record CrossSectionNeedDto(
    [property: Description("The needed depth in metres. It doesn't change with the water level.")] double NeededDepthMetres,
    [property: Description("crossed_leg (the active route's leg the line crosses), deepest_leg (it crosses none) or safety_depth (no active route with a draft).")] string Source,
    [property: Description("The route leg, such as \"2 → 3\", or null.")] string? Leg,
    [property: Description("The draft in metres, or null for the Safety Depth.")] double? DraftMetres,
    [property: Description("The squat in metres, or null for the Safety Depth.")] double? SquatMetres,
    [property: Description("The required under-keel clearance in metres, or null when none is set.")] double? RequiredUkcMetres,
    [property: Description("True when a value set for this section replaces the route's or the Safety Depth.")] bool Edited);

/// <summary>A stretch of the shown section that's deep enough.</summary>
[Description("A stretch that's deep enough. Stretches are never added together.")]
internal sealed record CrossSectionStretchDto(
    [property: Description("Its first sample's distance from A in metres.")] double StartMetres,
    [property: Description("Its last sample's distance from A in metres.")] double EndMetres,
    [property: Description("Its width along the line, rounded down to a whole metre.")] double WidthMetres,
    [property: Description("True when the real width may be more: it ends at a gap or the end of the line, or its depths are the minimums of S-101 areas.")] bool IsAtLeast,
    [property: Description("The least depth in it with the water level, in metres.")] double ShallowestDepthMetres);

/// <summary>A charted danger beside the shown section.</summary>
[Description("A charted danger within 50 m of the line.")]
internal sealed record CrossSectionDangerDto(
    [property: Description("The feature class, such as Wreck.")] string FeatureType,
    [property: Description("Its distance from A along the line, in metres.")] double DistanceMetres,
    [property: Description("Its distance from the line, in metres.")] double OffsetMetres,
    [property: Description("Its charted depth in metres, or null when unknown.")] double? ChartedDepthMetres,
    [property: Description("deep_enough, too_shallow or unknown_depth; null outside the water-level data.")] string? Judgement);

/// <summary>The water level of the shown section.</summary>
[Description("The water level the section uses.")]
internal sealed record CrossSectionWaterLevelDto(
    [property: Description("True when a water level is applied on any of the line.")] bool Applied,
    [property: Description("Why it isn't applied on all of it: no_coverage, before_start, after_end, no_data or datum_mismatch, as sample_cross_section gives them. For no_coverage, no_data and datum_mismatch, depths there are at chart datum.")] IReadOnlyList<string> Reasons,
    [property: Description("True when the view time is outside the water-level data: there's no width.")] bool OutsideData,
    [property: Description("True when it's a tide prediction, which leaves out wind, pressure and river flow.")] bool Predicted,
    [property: Description("True when a vertical datum isn't declared; the level is applied anyway.")] bool DatumUnconfirmed,
    [property: Description("The lowest level applied along the line, in metres above chart datum, or null.")] double? LowestMetres,
    [property: Description("The highest level applied along the line, in metres above chart datum, or null.")] double? HighestMetres,
    [property: Description("High water for the day shown, in metres above chart datum; null when the data doesn't cover the whole day.")] double? HighWaterMetres,
    [property: Description("Low water for the day shown, in metres above chart datum; null when the data doesn't cover the whole day.")] double? LowWaterMetres,
    [property: Description("The datasets and stations it comes from.")] IReadOnlyList<string> Sources);

/// <summary>The cross section SoundCharts shows (#2126).</summary>
[Description("The cross section on the map and in the Cross section tab. Depths are metres, positive down.")]
internal sealed record ShownCrossSectionDto(
    [property: Description("False when there's no section; the rest is then null or empty.")] bool Shown,
    [property: Description("True while the Cross section map tool is on.")] bool ToolActive,
    [property: Description("End A, on the left of the section.")] RangeBearingPositionDto? A,
    [property: Description("End B, on the right.")] RangeBearingPositionDto? B,
    [property: Description("The line's length in metres.")] double? LengthMetres,
    [property: Description("The line's true bearing at A, in degrees.")] double? BearingDegrees,
    [property: Description("The active map's view time, which the section is at.")] DateTimeOffset? Time,
    [property: Description("The needed depth.")] CrossSectionNeedDto? Need,
    [property: Description("The navigable width in metres: the longest single stretch. 0 when none is deep enough, null outside the water-level data.")] double? NavigableWidthMetres,
    [property: Description("True when the navigable width may be more.")] bool IsAtLeast,
    [property: Description("The width with the S-102 uncertainty taken off, in metres.")] double? NavigableWidthLessUncertaintyMetres,
    [property: Description("How much water is missing at the deepest point when no stretch is deep enough, in metres; null otherwise.")] double? ShortfallMetres,
    [property: Description("The greatest depth along the line with the water level, in metres.")] double? DeepestDepthMetres,
    [property: Description("The stretches that are deep enough, from A to B.")] IReadOnlyList<CrossSectionStretchDto> Stretches,
    [property: Description("The dangers beside the line.")] IReadOnlyList<CrossSectionDangerDto> Dangers,
    [property: Description("The water level.")] CrossSectionWaterLevelDto? WaterLevel,
    [property: Description("The distance between samples in metres.")] double? SampleSpacingMetres,
    [property: Description("The datasets the depths come from.")] IReadOnlyList<string> DepthDatasets,
    [property: Description("Why the section couldn't be worked out, or null.")] string? Error);

/// <summary>Reads the section SoundCharts shows.</summary>
internal sealed class GetCrossSectionTool
{
    public const string Name = "get_cross_section";

    private readonly CrossSectionService _service;
    private readonly IRouteEditInvoker _invoker;

    public GetCrossSectionTool(CrossSectionService service, IRouteEditInvoker invoker)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(invoker);
        _service = service;
        _invoker = invoker;
    }

    public async Task<ToolResult<ShownCrossSectionDto>> InvokeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await ReadAsync(_service, _invoker, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the section is worked out, and reads it.</summary>
    internal static async Task<ToolResult<ShownCrossSectionDto>> ReadAsync(CrossSectionService service, IRouteEditInvoker invoker, CancellationToken cancellationToken)
    {
        var idle = await invoker.InvokeAsync(service.WhenIdle).ConfigureAwait(false);
        await idle.WaitAsync(cancellationToken).ConfigureAwait(false);
        return ToolResult<ShownCrossSectionDto>.Ok(await invoker.InvokeAsync(() => Dto(service)).ConfigureAwait(false));
    }

    internal static ShownCrossSectionDto Dto(CrossSectionService service)
    {
        var state = service.State;
        var current = service.IsStale ? null : service.Current;
        var section = current?.Section;
        var evaluation = current?.Active;
        var need = current?.Need ?? service.Need;
        var levels = evaluation?.Points.Where(p => p.WaterLevelHeight is not null).Select(p => p.WaterLevelHeight!.Value.TotalMetres).ToList() ?? [];
        return new ShownCrossSectionDto(
            state.Line is not null,
            state.IsToolActive,
            Position(state.A),
            Position(state.B),
            section?.Length.TotalMetres,
            section?.Bearing.TotalDegrees,
            evaluation?.Time,
            need is null ? null : new CrossSectionNeedDto(
                need.Needed.TotalMetres,
                need.Source switch
                {
                    CrossSectionNeedSource.CrossedLeg => "crossed_leg",
                    CrossSectionNeedSource.DeepestLeg => "deepest_leg",
                    _ => "safety_depth",
                },
                need.LegName,
                need.Draft?.TotalMetres,
                need.Draft is null ? null : need.Squat.TotalMetres,
                need.RequiredUkc?.TotalMetres,
                need.IsEdited),
            evaluation?.NavigableWidth?.TotalMetres,
            evaluation is not null && CrossSectionText.Widest(evaluation) is { IsAtLeast: true },
            evaluation?.NavigableWidthLessUncertainty?.TotalMetres,
            evaluation?.Shortfall?.TotalMetres,
            evaluation?.DeepestDepth?.TotalMetres,
            evaluation is null ? [] : [.. evaluation.Stretches.Select(s => new CrossSectionStretchDto(
                s.Start.TotalMetres, s.End.TotalMetres, s.Width.TotalMetres, s.IsAtLeast, s.ShallowestDepth.TotalMetres))],
            section is null ? [] : [.. section.Dangers.Select((d, i) => new CrossSectionDangerDto(
                d.Feature.FeatureType,
                d.Distance.TotalMetres,
                d.Offset.TotalMetres,
                d.ChartedDepth?.TotalMetres,
                evaluation is null || evaluation.IsOutsideWaterLevelTime ? null : evaluation.Dangers[i].Judgement switch
                {
                    CrossSectionDangerJudgement.DeepEnough => "deep_enough",
                    CrossSectionDangerJudgement.TooShallow => "too_shallow",
                    _ => "unknown_depth",
                }))],
            evaluation is null ? null : new CrossSectionWaterLevelDto(
                evaluation.HasSurface,
                [.. evaluation.WaterLevelReasons.Select(r => JsonNamingPolicy.SnakeCaseLower.ConvertName(r.ToString()))],
                evaluation.IsOutsideWaterLevelTime,
                evaluation.IsPredicted,
                evaluation.IsDatumUnconfirmed,
                levels.Count == 0 ? null : levels.Min(),
                levels.Count == 0 ? null : levels.Max(),
                current!.HighWater?.Height.TotalMetres,
                current.LowWater?.Height.TotalMetres,
                [.. evaluation.WaterLevelSources.Select(s => s.StationLabel is { } station ? $"{s.DatasetId} {station}" : s.DatasetId).Distinct(StringComparer.Ordinal)]),
            section?.SampleSpacing.TotalMetres,
            section?.DepthDatasets ?? [],
            service.Error);
    }

    private static RangeBearingPositionDto? Position(GeoPosition? p) =>
        p is { } q ? new RangeBearingPositionDto(q.Latitude, q.Longitude, LatLonFormatter.Format(q.Latitude, q.Longitude)) : null;
}

/// <summary>Shows a section, or changes the one shown, as placing its ends and typing in its tab do.</summary>
internal sealed class SetCrossSectionTool
{
    public const string Name = "set_cross_section";

    private readonly CrossSectionService _service;
    private readonly IRouteEditInvoker _invoker;

    public SetCrossSectionTool(CrossSectionService service, IRouteEditInvoker invoker)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(invoker);
        _service = service;
        _invoker = invoker;
    }

    public async Task<ToolResult<ShownCrossSectionDto>> InvokeAsync(
        JsonElement? a,
        JsonElement? b,
        double? draft,
        double? squat,
        double? requiredUkc,
        double? neededDepth,
        bool? reset,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Validate everything before changing anything.
        if (!TryEnd(a, out var first, out var error))
            return Err("a", error);
        if (!TryEnd(b, out var second, out error))
            return Err("b", error);
        foreach (var (name, value, isPositive) in new[]
        {
            ("draft", draft, true),
            ("squat", squat, false),
            ("required_ukc", requiredUkc, false),
            ("needed_depth", neededDepth, true),
        })
        {
            if (value is { } v && (!double.IsFinite(v) || v < 0 || (isPositive && v == 0)))
                return Err(name, isPositive ? $"value {v} must be more than 0 metres" : $"value {v} must be 0 metres or more");
        }

        var refused = await _invoker.InvokeAsync<InvalidArgument?>(() =>
        {
            var state = _service.State;
            var from = first ?? state.A;
            var to = second ?? state.B;
            if (from is not { } start || to is not { } end)
                return new InvalidArgument(from is null ? "a" : "b", "there's no section yet, so both ends are needed");
            if (start == end)
                return new InvalidArgument("b", "A and B must be different points");
            var hasDraft = _service.NeedFor(start, end).Draft is not null;
            if (hasDraft && neededDepth is not null)
                return new InvalidArgument("needed_depth", "the active route has a draft; set draft, squat and required_ukc instead");
            if (!hasDraft && (draft ?? squat ?? requiredUkc) is not null)
                return new InvalidArgument("draft", "there's no active route with a draft; set needed_depth instead");

            if (first is not null || second is not null)
                state.SetLine(start, end);
            var edits = reset == true ? CrossSectionEdits.None : _service.Edits;
            _service.SetEdits(edits with
            {
                Draft = Metres(draft) ?? edits.Draft,
                Squat = Metres(squat) ?? edits.Squat,
                RequiredUkc = Metres(requiredUkc) ?? edits.RequiredUkc,
                Needed = Metres(neededDepth) ?? edits.Needed,
            });
            return null;
        }).ConfigureAwait(false);
        if (refused is not null)
            return ToolResult<ShownCrossSectionDto>.Err(refused);
        return await GetCrossSectionTool.ReadAsync(_service, _invoker, cancellationToken).ConfigureAwait(false);

        static Depth? Metres(double? value) => value is { } v ? Depth.FromMetres(v) : null;
        static ToolResult<ShownCrossSectionDto> Err(string name, string reason) =>
            ToolResult<ShownCrossSectionDto>.Err(new InvalidArgument(name, reason));
    }

    private static bool TryEnd(JsonElement? element, out GeoPosition? position, out string error)
    {
        position = null;
        error = string.Empty;
        return element is not { } e
            || e.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            || SetRangeBearingTool.TryPosition(e, out position, out error);
    }
}

/// <summary>Closes the section SoundCharts shows.</summary>
internal sealed class ClearCrossSectionTool
{
    public const string Name = "clear_cross_section";

    private readonly CrossSectionService _service;
    private readonly IRouteEditInvoker _invoker;

    public ClearCrossSectionTool(CrossSectionService service, IRouteEditInvoker invoker)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(invoker);
        _service = service;
        _invoker = invoker;
    }

    public Task<ToolResult<ShownCrossSectionDto>> InvokeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _invoker.InvokeAsync(() =>
        {
            _service.State.Close();
            return ToolResult<ShownCrossSectionDto>.Ok(GetCrossSectionTool.Dto(_service));
        });
    }
}

/// <summary>Wraps the cross section tools as <see cref="McpServerTool"/>s.</summary>
internal static class CrossSectionMcpAdapters
{
    public static McpServerTool Create(GetCrossSectionTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) => McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(ct));
        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = GetCrossSectionTool.Name,
            Description =
                "Returns the depth cross section SoundCharts shows: its ends, the view time, the needed depth and where it " +
                "comes from, the navigable width (the longest single stretch deep enough, with the water level), the other " +
                "stretches, the charted dangers beside the line and the water level used. Waits until the section is " +
                "worked out. Set it with set_cross_section, and the time with set_view_time. sample_cross_section reads " +
                "any line, at any time or over a period, without showing it.",
            SerializerOptions = McpAdapterShared.Options,
        });
    }

    public static McpServerTool Create(SetCrossSectionTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("End A, on the left: a position string (\"47°36.000'N 122°25.200'W\", \"47.6, -122.42\"), {\"latitude\", \"longitude\"} or [lat, lon]. Omit to keep it.")] JsonElement? a = null,
            [Description("End B, on the right, in the same forms. Omit to keep it.")] JsonElement? b = null,
            [Description("The draft in metres for this section only. Needs an active route with a draft. Omit to keep it.")] double? draft = null,
            [Description("The squat in metres for this section only. Needs an active route with a draft. Omit to keep it.")] double? squat = null,
            [Description("The required under-keel clearance in metres for this section only. Needs an active route with a draft. Omit to keep it.")] double? required_ukc = null,
            [Description("The needed depth in metres for this section only, in place of the Safety Depth. Only without an active route with a draft. Omit to keep it.")] double? needed_depth = null,
            [Description("True drops the values set for this section first, as Reset does.")] bool? reset = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(a, b, draft, squat, required_ukc, needed_depth, reset, ct));
        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = SetCrossSectionTool.Name,
            Description =
                "Shows a depth cross section between two points in SoundCharts, or changes the one shown: draws the line on " +
                "the map and opens the Cross section tab, as placing its ends does. Values for the needed depth apply to this " +
                "section only. Returns what get_cross_section returns.",
            SerializerOptions = McpAdapterShared.Options,
        });
    }

    public static McpServerTool Create(ClearCrossSectionTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) => McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(ct));
        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = ClearCrossSectionTool.Name,
            Description =
                "Closes the cross section SoundCharts shows: removes its line from the map and closes the Cross section tab, " +
                "going back to the tab that was open before. Does nothing without one.",
            SerializerOptions = McpAdapterShared.Options,
        });
    }
}
