using System.Diagnostics;
using EncDotNet.S100.Diagnostics;
using EncDotNet.S100.Pipelines.Vector.Xslt;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Vector portrayal pipeline (S-100 Part 9). The pipeline runs the one
/// <see cref="IVectorRuleExecutor"/> the catalogue's engine selection built and
/// applies the shared post-processing stage:
/// <list type="number">
///   <item>Rule execution — the XSLT engine (<see cref="XsltRuleExecutor"/>,
///     Part 9 §9-10) or the Lua engine (<see cref="Lua.LuaRuleExecutor"/>,
///     Part 9a §9a-10), whichever <see cref="PortrayalEngineSelector"/> chose
///     from the catalogue's rule files.</item>
///   <item>Priority sorting of the instructions, then viewing-group and
///     display-plane filtering.</item>
/// </list>
/// </summary>
/// <remarks>
/// A catalogue runs on one engine (Part 9a §9a-13 replaces the XSLT rules with
/// Lua, it doesn't add to them), so the pipeline holds one executor. A product
/// that portrays a dataset with a second catalogue, such as S-125 with the
/// S-101 rules for its aids, runs a second pipeline with that catalogue's own
/// selection. Instructions are sorted by
/// <c>(Plane, DrawingPriority, TypeSortOrder)</c>; the sort is stable, so the
/// executor's emission order breaks ties.
/// </remarks>
public class VectorPipeline
{
    private readonly IVectorRuleExecutor _executor;

    /// <summary>Creates a vector pipeline over one rule executor.</summary>
    /// <param name="executor">
    /// The rule executor of the catalogue's selected engine (see
    /// <see cref="PortrayalEngineSelector"/>).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="executor"/> is <see langword="null"/>.</exception>
    public VectorPipeline(IVectorRuleExecutor executor)
    {
        ArgumentNullException.ThrowIfNull(executor);
        _executor = executor;
    }

    /// <summary>
    /// Runs the portrayal rules and returns the filtered, priority-sorted
    /// display list.
    /// </summary>
    /// <param name="catalogue">
    /// The portrayal catalogue whose
    /// <see cref="IVectorPortrayalCatalogue.ViewingGroups"/> and
    /// <see cref="IVectorPortrayalCatalogue.DisplayPlanes"/> controllers
    /// filter the output.
    /// </param>
    /// <param name="mariner">
    /// Mariner display preferences passed to the rule executor; when
    /// <see langword="null"/> a default <see cref="MarinerSettings"/> is used.
    /// </param>
    /// <param name="cancellationToken">Signals that the render has been cancelled.</param>
    /// <returns>
    /// A layer whose <see cref="IVectorLayer.Instructions"/> are the rule
    /// output, filtered by viewing group and display plane and sorted by
    /// display plane, drawing priority and instruction type.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="catalogue"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled.
    /// </exception>
    public async Task<IVectorLayer> ProcessAsync(
        IVectorPortrayalCatalogue catalogue,
        MarinerSettings? mariner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        using var activity = Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.process");
        activity?.SetTag(TelemetryTags.PipelineStage, "portray");
        var start = Stopwatch.GetTimestamp();
        var stageTag = new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, "vector");

        // GC delta snapshots — process-wide, so there is noise from other
        // threads; useful for orders-of-magnitude comparisons, not precision.
        int gc0Before = GC.CollectionCount(0);
        int gc1Before = GC.CollectionCount(1);
        int gc2Before = GC.CollectionCount(2);

        try
        {
            var sorted = await ExecuteRulesCoreAsync(mariner, activity, cancellationToken)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            var filtered = ApplyDisplayFilters(sorted, catalogue);

            PipelineMetrics.InstructionsOut.Record(filtered.Count, stageTag);
            activity?.SetTag("s100.pipeline.instructions.count", filtered.Count);

            IVectorLayer layer = new DefaultVectorLayer
            {
                Instructions = filtered,
            };

            return layer;
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
        finally
        {
            activity?.SetTag(TelemetryTags.GcGen0Delta, GC.CollectionCount(0) - gc0Before);
            activity?.SetTag(TelemetryTags.GcGen1Delta, GC.CollectionCount(1) - gc1Before);
            activity?.SetTag(TelemetryTags.GcGen2Delta, GC.CollectionCount(2) - gc2Before);

            PipelineMetrics.Duration.Record(
                (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency,
                stageTag);
        }
    }

    /// <summary>
    /// Runs the portrayal rules and returns the priority-sorted display list
    /// <em>before</em> viewing-group and display-plane filtering.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Filtering is a pure function of the rule output and the catalogue's
    /// <see cref="IVectorPortrayalCatalogue.ViewingGroups"/> and
    /// <see cref="IVectorPortrayalCatalogue.DisplayPlanes"/> state, so a host
    /// can keep this list and pass it to <see cref="ApplyDisplayFilters"/>
    /// when only the ECDIS display state changes (display category, viewing
    /// groups, display planes) instead of running the rules again.
    /// <c>ApplyDisplayFilters(await ExecuteRulesAsync(…), catalogue)</c>
    /// equals the instructions <see cref="ProcessAsync"/> returns.
    /// </para>
    /// <para>
    /// The XSLT rules receive the active display mode as a parameter, so when
    /// <see cref="RuleOutputDependsOnDisplayMode"/> is <see langword="true"/>
    /// the list is only reusable under the same display mode.
    /// </para>
    /// </remarks>
    /// <param name="mariner">
    /// Mariner display preferences passed to the rule executor; when
    /// <see langword="null"/> a default <see cref="MarinerSettings"/> is used.
    /// </param>
    /// <param name="cancellationToken">Signals that the render has been cancelled.</param>
    /// <returns>
    /// The rule output, sorted by display plane, drawing priority and
    /// instruction type, with nothing filtered out.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled.
    /// </exception>
    public async Task<IReadOnlyList<DrawingInstruction>> ExecuteRulesAsync(
        MarinerSettings? mariner = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.execute_rules");
        activity?.SetTag(TelemetryTags.PipelineStage, "portray");
        return await ExecuteRulesCoreAsync(mariner, activity, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Applies the catalogue's current viewing-group and display-plane state
    /// to a display list from <see cref="ExecuteRulesAsync"/>, keeping its
    /// order.
    /// </summary>
    /// <param name="instructions">The unfiltered, priority-sorted rule output.</param>
    /// <param name="catalogue">
    /// The catalogue whose <see cref="IVectorPortrayalCatalogue.ViewingGroups"/>
    /// and <see cref="IVectorPortrayalCatalogue.DisplayPlanes"/> decide what is shown.
    /// </param>
    /// <returns>The visible instructions, in their original order.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="instructions"/> or <paramref name="catalogue"/> is <see langword="null"/>.
    /// </exception>
    public static IReadOnlyList<DrawingInstruction> ApplyDisplayFilters(
        IReadOnlyList<DrawingInstruction> instructions,
        IVectorPortrayalCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        ArgumentNullException.ThrowIfNull(catalogue);

        using (Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.stage.viewing_groups"))
        {
            var stageStart = Stopwatch.GetTimestamp();
            var filtered = ApplyViewingGroups(instructions, catalogue.ViewingGroups);
            var planeFiltered = ApplyDisplayPlanes(filtered, catalogue.DisplayPlanes);
            RecordStageDuration(stageStart, "viewing_groups");
            PipelineMetrics.StageInstructionsCount.Record(
                planeFiltered.Count,
                new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, "viewing_groups"));
            return planeFiltered;
        }
    }

    /// <summary>
    /// Returns whether the output of <see cref="ExecuteRulesAsync"/> for
    /// <paramref name="catalogue"/> can depend on the active display mode. Only
    /// XSLT rules receive it (as the <c>displayMode</c> parameter); Lua rules
    /// don't, so a Lua catalogue such as S-101's yields the same rule output in
    /// every display mode.
    /// </summary>
    /// <param name="catalogue">The portrayal catalogue.</param>
    /// <returns><see langword="true"/> when the catalogue has any XSLT rule.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="catalogue"/> is <see langword="null"/>.</exception>
    public static bool RuleOutputDependsOnDisplayMode(IVectorPortrayalCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        return catalogue.Rules.Any(static r => r.Type == PortrayalRuleType.Xslt);
    }

    private async Task<IReadOnlyList<DrawingInstruction>> ExecuteRulesCoreAsync(
        MarinerSettings? mariner,
        Activity? activity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var marinerSettings = mariner ?? new MarinerSettings();

        IReadOnlyList<DrawingInstruction> instructions;
        if (_executor is XsltRuleExecutor xslt)
        {
            // The XSLT executor's own spans cover its FeatureXML, transform
            // and assembly sub-stages.
            instructions = await xslt.ExecuteAsync(marinerSettings, cancellationToken).ConfigureAwait(false);
            activity?.SetTag("s100.pipeline.feature_types.count", xslt.LastFeatureTypeCount);
        }
        else
        {
            using (Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.stage.lua"))
            {
                var stageStart = Stopwatch.GetTimestamp();
                instructions = await _executor.ExecuteAsync(marinerSettings, cancellationToken).ConfigureAwait(false);
                RecordStageDuration(stageStart, "lua");
                PipelineMetrics.StageInstructionsCount.Record(
                    instructions.Count,
                    new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, "lua"));
            }
        }

        // Priority sort. Filtering keeps order, so sorting before it gives the
        // same list as sorting after it, and lets the unfiltered list be reused.
        cancellationToken.ThrowIfCancellationRequested();
        using (Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.stage.sort"))
        {
            var sortStart = Stopwatch.GetTimestamp();
            var sorted = SortByPriority(instructions);
            RecordStageDuration(sortStart, "sort");
            PipelineMetrics.StageInstructionsCount.Record(
                sorted.Count,
                new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, "sort"));
            return sorted;
        }
    }

    private static void RecordStageDuration(long stageStart, string stageName)
    {
        PipelineMetrics.StageDuration.Record(
            (Stopwatch.GetTimestamp() - stageStart) * 1000.0 / Stopwatch.Frequency,
            new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, stageName));
    }

    // ── Post-processing: Display plane filtering ──────────────────────

    /// <summary>
    /// Removes instructions whose <see cref="DrawingInstruction.Plane"/>
    /// is hidden by the controller (S-100 Part 9 §11.6). Runs after
    /// viewing-group filtering so the input list is already reduced.
    /// </summary>
    private static IReadOnlyList<DrawingInstruction> ApplyDisplayPlanes(
        IReadOnlyList<DrawingInstruction> instructions,
        DisplayPlaneController displayPlanes)
    {
        if (displayPlanes.HiddenPlanes.Count == 0) return instructions;
        return instructions
            .Where(i => displayPlanes.IsVisible(i.Plane))
            .ToList();
    }

    // ── Post-processing: Viewing group filtering and sort ──────────────

    /// <summary>
    /// Removes instructions with any hidden viewing group — an instruction
    /// assigned several groups is drawn only when all of them are visible
    /// (S-100 Part 9 §9-11.1.3; see
    /// <see cref="ViewingGroupController.IsVisible(DrawingInstruction)"/>).
    /// </summary>
    private static IReadOnlyList<DrawingInstruction> ApplyViewingGroups(
        IReadOnlyList<DrawingInstruction> instructions,
        ViewingGroupController viewingGroups)
    {
        return instructions
            .Where(viewingGroups.IsVisible)
            .ToList();
    }

    private static IReadOnlyList<DrawingInstruction> SortByPriority(
        IReadOnlyList<DrawingInstruction> instructions)
    {
        // S-100 Part 9 sort order:
        // 1. DisplayPlane (UnderRadar before OverRadar)
        // 2. DrawingPriority (ascending)
        // 3. Type: areas (0) → lines (1) → points (2) → text (3)
        return instructions
            .OrderBy(i => i.Plane)
            .ThenBy(i => i.DrawingPriority)
            .ThenBy(i => i.TypeSortOrder)
            .ToList();
    }
}

/// <summary>
/// A styled vector layer carrying ordered drawing instructions produced
/// by portrayal rule evaluation, ready for rendering.
/// </summary>
public interface IVectorLayer : IPortrayalLayer
{
    /// <summary>Drawing instructions in back-to-front render order.</summary>
    IReadOnlyList<DrawingInstruction> Instructions { get; }
}

/// <summary>
/// The display plane a feature is drawn on (S-52/S-100 portrayal model).
/// </summary>
/// <remarks>
/// The numeric values are a persisted contract: they are written by ordinal
/// into the disk-backed portrayal cache
/// (<see cref="Caching.DrawingInstructionSerializer"/>). Do not renumber or
/// reorder existing members.
/// </remarks>
public enum DisplayPlane
{
    /// <summary>Drawn beneath the radar image.</summary>
    UnderRadar = 0,

    /// <summary>Drawn above the radar image.</summary>
    OverRadar = 1,
}

internal sealed class DefaultVectorLayer : IVectorLayer
{
    public required IReadOnlyList<DrawingInstruction> Instructions { get; init; }
}
