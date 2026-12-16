using System.Diagnostics;
using EncDotNet.S100.Diagnostics;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Portrayals;

/// <summary>Whether a <see cref="PortrayalWorkaround"/> applies to a catalogue load, and if not, why.</summary>
public enum PortrayalWorkaroundStatus
{
    /// <summary>In scope and its defect is present: it applies.</summary>
    Applied,

    /// <summary>In scope, but the catalogue doesn't have its defect: skipped.</summary>
    DefectAbsent,

    /// <summary>The catalogue is another product's, or the hook needs the other rule language: skipped.</summary>
    OutOfScope,

    /// <summary>The defect check failed (it threw): skipped, and the error is in <see cref="PortrayalWorkaroundOutcome.Detail"/>.</summary>
    CheckFailed,
}

/// <summary>What matching decided for one <see cref="PortrayalWorkaround"/>.</summary>
/// <param name="workaround">The workaround.</param>
/// <param name="status">Whether it applies.</param>
/// <param name="detail">Why the check failed, for <see cref="PortrayalWorkaroundStatus.CheckFailed"/>; otherwise <see langword="null"/>.</param>
public sealed class PortrayalWorkaroundOutcome(PortrayalWorkaround workaround, PortrayalWorkaroundStatus status, string? detail = null)
{
    /// <summary>The workaround.</summary>
    public PortrayalWorkaround Workaround { get; } = workaround ?? throw new ArgumentNullException(nameof(workaround));

    /// <summary>Whether it applies.</summary>
    public PortrayalWorkaroundStatus Status { get; } = status;

    /// <summary>Why the check failed, or <see langword="null"/>.</summary>
    public string? Detail { get; } = detail;

    /// <summary>Whether the workaround applies.</summary>
    public bool IsApplied => Status == PortrayalWorkaroundStatus.Applied;

    /// <inheritdoc/>
    public override string ToString() => $"{Workaround.Id}: {Status}";
}

/// <summary>
/// The portrayal workarounds matched against one catalogue load
/// (encoding-independent portrayal design note §6): which apply, which were
/// skipped and why, and the hooks of those that apply, ready for the pipeline.
/// </summary>
/// <remarks>
/// <para>
/// A set is built once per catalogue load by <see cref="MatchAsync"/> and is
/// read-only afterwards. <see cref="Key"/> names the applied workarounds; it is
/// part of the instruction-cache key, so a cached display list is never reused
/// under a different set.
/// </para>
/// <para>
/// Each applied hook is used where its stage runs: <see cref="Overlay"/>
/// (H1) by <see cref="VectorPortrayalCatalogue.ApplyOverlay"/>,
/// <see cref="CreateInput"/> (H0) for the XSLT input,
/// <see cref="PreludeScripts"/> (H2) after the Lua host shims,
/// <see cref="Decorate"/> (H3) on the data view,
/// <see cref="ApplyContextParameters"/> (H4) on the Lua bindings and
/// <see cref="CreateTransforms"/> (H5) on the emitted instructions.
/// </para>
/// </remarks>
public sealed class PortrayalWorkaroundSet
{
    private readonly PortrayalWorkaroundContext? _context;
    private readonly PortrayalWorkaround[] _applied;

    /// <summary>The set with no workarounds.</summary>
    public static PortrayalWorkaroundSet Empty { get; } = new(null, [], CatalogueOverlay.Empty);

    private PortrayalWorkaroundSet(
        PortrayalWorkaroundContext? context,
        IReadOnlyList<PortrayalWorkaroundOutcome> outcomes,
        CatalogueOverlay overlay)
    {
        _context = context;
        Outcomes = outcomes;
        _applied = [.. outcomes.Where(o => o.IsApplied).Select(o => o.Workaround)];
        Overlay = overlay;
        Key = string.Join(',', _applied.Select(w => w.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>Every workaround considered, in registration order, with what matching decided.</summary>
    public IReadOnlyList<PortrayalWorkaroundOutcome> Outcomes { get; }

    /// <summary>The workarounds that apply, in registration order.</summary>
    public IReadOnlyList<PortrayalWorkaround> Applied => _applied;

    /// <summary>
    /// The ids of the applied workarounds, sorted and comma-separated; empty
    /// when none applies. Part of the instruction-cache key.
    /// </summary>
    public string Key { get; }

    /// <summary>The files the applied H1 workarounds serve above the upstream catalogue.</summary>
    public CatalogueOverlay Overlay { get; }

    /// <summary>
    /// The Lua scripts of the applied H2 workarounds, in registration order,
    /// to run after the standard host shims.
    /// </summary>
    public IReadOnlyList<string> PreludeScripts =>
        [.. Hooks<EnginePreludeHook>().Select(h => h.Script)];

    /// <summary>
    /// Builds the XSLT input of the first applied H0 workaround that gives
    /// one, or returns <see langword="null"/> for the Part 9 §9-7 FeatureXML.
    /// </summary>
    /// <param name="input">The render's view and the dataset's source document.</param>
    public IFeatureXmlSource? CreateInput(PortrayalInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        foreach (var hook in Hooks<InputFormHook>())
        {
            if (hook.CreateInput(input) is { } source)
                return source;
        }

        return null;
    }

    /// <summary>Wraps <paramref name="view"/> in the applied H3 decorators, in registration order.</summary>
    /// <param name="view">The dataset's view.</param>
    /// <returns>The view the engines read; <paramref name="view"/> itself when no decorator applies.</returns>
    public IPortrayalDataView Decorate(IPortrayalDataView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (_context is not { } context)
            return view;
        foreach (var hook in Hooks<DataViewDecoratorHook>())
            view = hook.Decorate(view, context);
        return view;
    }

    /// <summary>
    /// Replaces the bindings of the parameters the applied H4 workarounds
    /// override; the others are kept, in order.
    /// </summary>
    /// <param name="bindings">The shared bindings.</param>
    /// <returns>The bindings to run with; <paramref name="bindings"/> itself when nothing is overridden.</returns>
    public IReadOnlyList<LuaContextParameterBinding> ApplyContextParameters(IReadOnlyList<LuaContextParameterBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var overrides = Hooks<ContextParameterOverrideHook>().Select(h => h.Binding).ToList();
        if (overrides.Count == 0)
            return bindings;

        var result = new List<LuaContextParameterBinding>(bindings.Count + overrides.Count);
        foreach (var binding in bindings)
        {
            if (!overrides.Any(o => string.Equals(o.DeclaredId, binding.DeclaredId, StringComparison.Ordinal)))
                result.Add(binding);
        }

        result.AddRange(overrides);
        return result;
    }

    /// <summary>Builds the applied H5 transforms for <paramref name="view"/>, in registration order.</summary>
    /// <param name="view">The data view the rules read.</param>
    public IReadOnlyList<IDrawingInstructionTransform> CreateTransforms(IPortrayalDataView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return [.. Hooks<InstructionTransformHook>().Select(h => h.CreateTransform(view))];
    }

    private IEnumerable<THook> Hooks<THook>()
        where THook : PortrayalHook =>
        _applied.Select(w => w.Hook).OfType<THook>();

    /// <summary>
    /// Matches <paramref name="workarounds"/> against a catalogue load: each
    /// one in scope (product and rule language) whose defect is present
    /// applies. Materialises the H1 overlay files and logs the outcome.
    /// </summary>
    /// <param name="workarounds">The product's registered workarounds.</param>
    /// <param name="context">The catalogue load.</param>
    /// <param name="cancellationToken">Cancels the matching.</param>
    /// <returns>The set.</returns>
    public static async ValueTask<PortrayalWorkaroundSet> MatchAsync(
        IReadOnlyList<PortrayalWorkaround> workarounds,
        PortrayalWorkaroundContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workarounds);
        ArgumentNullException.ThrowIfNull(context);
        if (workarounds.Count == 0)
            return Empty;

        var product = context.Product;
        var outcomes = new List<PortrayalWorkaroundOutcome>(workarounds.Count);
        var overlayFiles = new List<(string, byte[], string?)>();
        foreach (var workaround in workarounds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hook = workaround.Hook;
            if (!workaround.Scope.Matches(product, context.Engine)
                || (hook.RequiredEngine is { } required && required != context.Engine))
            {
                outcomes.Add(new PortrayalWorkaroundOutcome(workaround, PortrayalWorkaroundStatus.OutOfScope));
                continue;
            }

            try
            {
                if (!await hook.IsDefectPresentAsync(context, cancellationToken).ConfigureAwait(false))
                {
                    outcomes.Add(new PortrayalWorkaroundOutcome(workaround, PortrayalWorkaroundStatus.DefectAbsent));
                    continue;
                }

                if (hook is CatalogueOverlayHook overlay)
                {
                    foreach (var entry in overlay.Entries)
                    {
                        var content = await entry.Content(context, cancellationToken).ConfigureAwait(false);
                        overlayFiles.Add((entry.FileName, content, entry.RuleId));
                    }
                }

                outcomes.Add(new PortrayalWorkaroundOutcome(workaround, PortrayalWorkaroundStatus.Applied));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcomes.Add(new PortrayalWorkaroundOutcome(workaround, PortrayalWorkaroundStatus.CheckFailed, ex.Message));
            }
        }

        var applied = outcomes.Where(o => o.IsApplied).Select(o => o.Workaround.Id).Order(StringComparer.Ordinal);
        var set = new PortrayalWorkaroundSet(context, outcomes, CatalogueOverlay.Create(overlayFiles, string.Join(',', applied)));
        Log(product, set);
        return set;
    }

    /// <summary>
    /// Matches synchronously, for workarounds whose defect checks complete
    /// without waiting (no check, or one over an in-memory catalogue), such
    /// as the S-101 Lua workarounds. Use <see cref="MatchAsync"/> otherwise.
    /// </summary>
    /// <param name="workarounds">The product's registered workarounds.</param>
    /// <param name="context">The catalogue load.</param>
    /// <returns>The set.</returns>
    /// <exception cref="InvalidOperationException">A defect check had to wait.</exception>
    public static PortrayalWorkaroundSet Match(IReadOnlyList<PortrayalWorkaround> workarounds, PortrayalWorkaroundContext context)
    {
        var pending = MatchAsync(workarounds, context);
        return pending.IsCompletedSuccessfully
            ? pending.Result
            : throw new InvalidOperationException("A portrayal workaround's defect check has to wait; match the workarounds with MatchAsync.");
    }

    // Applied and skipped workarounds go to the trace, the current activity and
    // the workaround counter, once per catalogue load.
    private static void Log(string product, PortrayalWorkaroundSet set)
    {
        var activity = Activity.Current;
        foreach (var outcome in set.Outcomes)
        {
            Diagnostics.Telemetry.WorkaroundMatch.Add(
                1,
                new KeyValuePair<string, object?>(TelemetryTags.Product, product),
                new KeyValuePair<string, object?>("s100.workaround.id", outcome.Workaround.Id),
                new KeyValuePair<string, object?>("s100.workaround.status", outcome.Status.ToString()));
            activity?.AddEvent(new ActivityEvent("s100.portrayal.workaround", tags: new ActivityTagsCollection
            {
                [TelemetryTags.Product] = product,
                ["s100.workaround.id"] = outcome.Workaround.Id,
                ["s100.workaround.status"] = outcome.Status.ToString(),
            }));
            if (outcome.Status != PortrayalWorkaroundStatus.OutOfScope)
            {
                Trace.TraceInformation(
                    "{0} portrayal workaround {1}: {2}{3}",
                    product,
                    outcome.Workaround.Id,
                    outcome.Status,
                    outcome.Detail is null ? string.Empty : $" ({outcome.Detail})");
            }
        }
    }
}
