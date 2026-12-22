using System.Reflection;
using System.Xml.Linq;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// The portrayal hooks a <see cref="PortrayalWorkaround"/> acts through, in
/// pipeline order (encoding-independent portrayal design note §6).
/// </summary>
public enum PortrayalHookKind
{
    /// <summary>H0: replaces the Part 9 §9-7 FeatureXML with another XSLT input, such as the dataset's source GML. XSLT only.</summary>
    InputForm = 0,

    /// <summary>
    /// H1: adds or replaces catalogue files by name in a layer above the
    /// upstream files: XSLT rule files and their includes, or the catalogue
    /// document's viewing groups, layers and display modes (either engine).
    /// </summary>
    CatalogueOverlay = 1,

    /// <summary>H2: Lua run after the standard host shims and before the rules (S-100 Part 9a). Lua only.</summary>
    EnginePrelude = 2,

    /// <summary>H3: wraps the <see cref="IPortrayalDataView"/> both engines read.</summary>
    DataViewDecorator = 3,

    /// <summary>H4: replaces the shared binding of one declared context parameter (Part 9 §9-13.3.22). Lua only.</summary>
    ContextParameterOverride = 4,

    /// <summary>H5: transforms the drawing instructions the rules emit.</summary>
    InstructionTransform = 5,
}

/// <summary>
/// Decides at catalogue load whether a workaround's defect is present in the
/// catalogue (or, for a data defect, whether it can be); see
/// <see cref="PortrayalHook.DefectCheck"/>.
/// </summary>
/// <param name="context">The loaded catalogue and its engine.</param>
/// <param name="cancellationToken">Cancels the check.</param>
/// <returns><see langword="true"/> when the defect is present and the workaround applies.</returns>
public delegate ValueTask<bool> PortrayalDefectCheck(PortrayalWorkaroundContext context, CancellationToken cancellationToken);

/// <summary>
/// The hook a <see cref="PortrayalWorkaround"/> acts through (H0–H5) and the
/// check for its defect.
/// </summary>
/// <remarks>
/// The check depends on the hook (design note §6): H1 checks a hash or the
/// content of the upstream file it replaces, or the absence of the file it
/// supplies; H2 runs a check inside its script, at run time; H0, H3 and H5 act
/// on a condition in the data or output, so they are installed whenever they
/// are in scope and leave alone what doesn't show the defect; H4 applies when
/// the catalogue declares the parameter. Any hook can also carry a
/// <see cref="DefectCheck"/> that reads the catalogue at load.
/// </remarks>
public abstract class PortrayalHook
{
    private protected PortrayalHook(PortrayalHookKind kind, PortrayalDefectCheck? defectCheck)
    {
        Kind = kind;
        DefectCheck = defectCheck;
    }

    /// <summary>Which hook this is.</summary>
    public PortrayalHookKind Kind { get; }

    /// <summary>
    /// The load-time check for the defect, or <see langword="null"/> when the
    /// hook itself acts only where the defect shows (in the data, the output or
    /// at run time).
    /// </summary>
    public PortrayalDefectCheck? DefectCheck { get; }

    /// <summary>
    /// The rule language the hook needs, or <see langword="null"/> when it
    /// works with either: H0 needs XSLT; H2 and H4 need Lua.
    /// </summary>
    public virtual PortrayalRuleType? RequiredEngine => null;

    // The load-time decision: the hook's own check, then DefectCheck.
    internal virtual ValueTask<bool> IsDefectPresentAsync(PortrayalWorkaroundContext context, CancellationToken cancellationToken) =>
        DefectCheck is { } check ? check(context, cancellationToken) : ValueTask.FromResult(true);
}

/// <summary>
/// The input an <see cref="InputFormHook"/> chooses from for one render.
/// </summary>
/// <param name="view">The data view the render portrays (decorated and filtered).</param>
/// <param name="sourceDocument">The dataset's source GML, when the product keeps it; otherwise <see langword="null"/>.</param>
public sealed class PortrayalInput(IPortrayalDataView view, XDocument? sourceDocument)
{
    /// <summary>The data view the render portrays.</summary>
    public IPortrayalDataView View { get; } = view ?? throw new ArgumentNullException(nameof(view));

    /// <summary>The dataset's source GML, or <see langword="null"/> when the product doesn't keep it.</summary>
    public XDocument? SourceDocument { get; } = sourceDocument;
}

/// <summary>
/// H0: gives XSLT rules an input other than the Part 9 §9-7 FeatureXML, for a
/// catalogue whose rules are written against the encoding (S-411 matches
/// <c>ice:IceDataSet</c>).
/// </summary>
/// <param name="createInput">
/// Builds the input, or returns <see langword="null"/> to use the FeatureXML
/// (for example when the dataset has no source document).
/// </param>
/// <param name="defectCheck">The load-time check that the rules are written against the encoding.</param>
public sealed class InputFormHook(Func<PortrayalInput, IFeatureXmlSource?> createInput, PortrayalDefectCheck? defectCheck = null)
    : PortrayalHook(PortrayalHookKind.InputForm, defectCheck)
{
    /// <summary>Builds the input for one render, or <see langword="null"/> for the FeatureXML.</summary>
    public Func<PortrayalInput, IFeatureXmlSource?> CreateInput { get; } = createInput ?? throw new ArgumentNullException(nameof(createInput));

    /// <inheritdoc/>
    public override PortrayalRuleType? RequiredEngine => PortrayalRuleType.Xslt;
}

/// <summary>
/// One file of a <see cref="CatalogueOverlayHook"/>: served by name above the
/// upstream catalogue files, so a rule's <c>xsl:include</c> or
/// <c>xsl:import</c> of that name finds it. An entry named
/// <see cref="CatalogueOverlay.CatalogueDocumentFileName"/> replaces the
/// catalogue document's viewing groups, foundation mode, viewing-group layers
/// and display modes instead (S-100 Part 9 §9-13.3.12 to §9-13.3.18).
/// </summary>
/// <param name="fileName">The file name it is served under, e.g. <c>main.xsl</c> or <c>portrayal_catalogue.xml</c>.</param>
/// <param name="content">Produces the file's bytes at catalogue load; it may read the upstream files.</param>
/// <param name="ruleId">
/// The rule this file is compiled for instead of the rule's own file, or
/// <see langword="null"/>. Upstream files stay reachable by their own names,
/// so an adapter can <c>xsl:import</c> the rule it wraps.
/// </param>
public sealed class CatalogueOverlayEntry(
    string fileName,
    Func<PortrayalWorkaroundContext, CancellationToken, ValueTask<byte[]>> content,
    string? ruleId = null)
{
    /// <summary>The file name the entry is served under.</summary>
    public string FileName { get; } = string.IsNullOrWhiteSpace(fileName)
        ? throw new ArgumentException("An overlay file needs a name.", nameof(fileName))
        : fileName;

    /// <summary>Produces the file's bytes at catalogue load.</summary>
    public Func<PortrayalWorkaroundContext, CancellationToken, ValueTask<byte[]>> Content { get; } =
        content ?? throw new ArgumentNullException(nameof(content));

    /// <summary>The rule compiled from this file instead of its own, or <see langword="null"/>.</summary>
    public string? RuleId { get; } = ruleId;

    /// <summary>
    /// Whether the entry replaces the catalogue document
    /// (<see cref="CatalogueOverlay.CatalogueDocumentFileName"/>) rather than
    /// serving a rule file.
    /// </summary>
    public bool IsCatalogueDocument => CatalogueOverlay.IsCatalogueDocument(FileName);

    /// <summary>An entry whose bytes are an embedded resource of <paramref name="assembly"/>.</summary>
    /// <param name="assembly">The assembly holding the resource.</param>
    /// <param name="resourceName">The manifest resource name.</param>
    /// <param name="fileName">The file name it is served under.</param>
    /// <param name="ruleId">The rule compiled from it instead of the rule's own file, or <see langword="null"/>.</param>
    /// <returns>The entry.</returns>
    public static CatalogueOverlayEntry FromResource(Assembly assembly, string resourceName, string fileName, string? ruleId = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        return new CatalogueOverlayEntry(fileName, (_, _) => ValueTask.FromResult(ReadResource(assembly, resourceName)), ruleId);
    }

    private static byte[] ReadResource(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' not found in {assembly.GetName().Name}.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}

/// <summary>
/// H1: adds or replaces catalogue files by name in a layer above the upstream
/// catalogue, whose bytes stay untouched. Serves XSLT rule files and their
/// includes (Lua rules are adapted through <see cref="EnginePreludeHook"/>),
/// and the catalogue document <c>portrayal_catalogue.xml</c>, whose viewing
/// groups, layers and display modes apply to either engine.
/// </summary>
/// <param name="entries">The files of the layer.</param>
/// <param name="defectCheck">
/// The load-time check: a hash or content check of the upstream file the
/// overlay replaces, or the absence of the file it supplies.
/// </param>
public sealed class CatalogueOverlayHook(IReadOnlyList<CatalogueOverlayEntry> entries, PortrayalDefectCheck? defectCheck = null)
    : PortrayalHook(PortrayalHookKind.CatalogueOverlay, defectCheck)
{
    /// <summary>The files of the layer.</summary>
    public IReadOnlyList<CatalogueOverlayEntry> Entries { get; } = entries ?? throw new ArgumentNullException(nameof(entries));

    /// <inheritdoc/>
    /// <remarks>
    /// XSLT, unless every entry is the catalogue document: only XSLT rules are
    /// read through the overlay, while the document's display metadata
    /// (Part 9 §9-13.3.12 to §9-13.3.18) is the same for both engines.
    /// </remarks>
    public override PortrayalRuleType? RequiredEngine =>
        Entries.Count > 0 && Entries.All(e => e.IsCatalogueDocument) ? null : PortrayalRuleType.Xslt;
}

/// <summary>
/// H2: Lua run after the standard host shims (<see cref="PortrayalLuaShims.Standard"/>)
/// and before the catalogue's rules (S-100 Part 9a), to correct a rule. The
/// script checks for its defect itself and does nothing when it is absent.
/// </summary>
/// <param name="script">The Lua source.</param>
/// <param name="defectCheck">An optional load-time check, in addition to the script's own.</param>
public sealed class EnginePreludeHook(string script, PortrayalDefectCheck? defectCheck = null)
    : PortrayalHook(PortrayalHookKind.EnginePrelude, defectCheck)
{
    /// <summary>The Lua source.</summary>
    public string Script { get; } = string.IsNullOrWhiteSpace(script)
        ? throw new ArgumentException("A prelude needs a script.", nameof(script))
        : script;

    /// <inheritdoc/>
    public override PortrayalRuleType? RequiredEngine => PortrayalRuleType.Lua;
}

/// <summary>
/// H3: wraps the data view both engines read, to rename, translate or project
/// data. The decorator leaves alone what doesn't show its defect.
/// </summary>
/// <param name="decorate">Wraps a view; the context gives the loaded catalogue and feature catalogue.</param>
/// <param name="defectCheck">An optional load-time check.</param>
public sealed class DataViewDecoratorHook(
    Func<IPortrayalDataView, PortrayalWorkaroundContext, IPortrayalDataView> decorate,
    PortrayalDefectCheck? defectCheck = null)
    : PortrayalHook(PortrayalHookKind.DataViewDecorator, defectCheck)
{
    /// <summary>Wraps a view.</summary>
    public Func<IPortrayalDataView, PortrayalWorkaroundContext, IPortrayalDataView> Decorate { get; } =
        decorate ?? throw new ArgumentNullException(nameof(decorate));
}

/// <summary>
/// H4: replaces the shared binding of one context parameter
/// (<see cref="LuaContextParameterBindings.All"/>) for this product. Applies
/// when the catalogue declares the parameter (Part 9 §9-13.3.22).
/// </summary>
/// <param name="binding">The binding that replaces the shared one.</param>
public sealed class ContextParameterOverrideHook(LuaContextParameterBinding binding)
    : PortrayalHook(PortrayalHookKind.ContextParameterOverride, null)
{
    /// <summary>The binding that replaces the shared one.</summary>
    public LuaContextParameterBinding Binding { get; } = binding ?? throw new ArgumentNullException(nameof(binding));

    /// <inheritdoc/>
    public override PortrayalRuleType? RequiredEngine => PortrayalRuleType.Lua;

    internal override ValueTask<bool> IsDefectPresentAsync(PortrayalWorkaroundContext context, CancellationToken cancellationToken) =>
        ValueTask.FromResult(context.RequireCatalogue().ContextParameters.Any(
            p => string.Equals(p.Id, Binding.DeclaredId, StringComparison.Ordinal)));
}

/// <summary>
/// H5: transforms the drawing instructions the rules emit
/// (<see cref="IDrawingInstructionTransform"/>). The transform leaves alone the
/// instructions that don't show its defect.
/// </summary>
/// <param name="createTransform">Builds the transform for a dataset's data view (built once per catalogue load).</param>
/// <param name="defectCheck">An optional load-time check.</param>
public sealed class InstructionTransformHook(
    Func<IPortrayalDataView, IDrawingInstructionTransform> createTransform,
    PortrayalDefectCheck? defectCheck = null)
    : PortrayalHook(PortrayalHookKind.InstructionTransform, defectCheck)
{
    /// <summary>Builds the transform for a dataset's data view.</summary>
    public Func<IPortrayalDataView, IDrawingInstructionTransform> CreateTransform { get; } =
        createTransform ?? throw new ArgumentNullException(nameof(createTransform));
}
