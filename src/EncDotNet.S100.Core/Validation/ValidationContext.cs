using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Validation;

/// <summary>
/// Per-run state available to validation rules during evaluation.
/// </summary>
/// <remarks>
/// <para>
/// The context is intentionally small. Most rules are pure functions of the
/// dataset being validated and do not need anything from the context. The
/// two ambient pieces of state worth surfacing are:
/// </para>
/// <list type="bullet">
///   <item>
///     <description><see cref="ReferenceTime"/> — the "now" against which
///     time-sensitive rules (e.g. a navigational warning whose expiry
///     date is in the past) should evaluate. Defaults to
///     <see cref="DateTimeOffset.UtcNow"/> but can be pinned for
///     reproducible test runs.</description>
///   </item>
///   <item>
///     <description><see cref="Services"/> — an optional service provider
///     for cross-dataset (Tier 3) rules that need to reach a sibling
///     dataset catalogue or other host-provided service. Single-dataset
///     (Tier 1/2) rules ignore this property entirely. Keeping the hook
///     here means cross-dataset support can be added without breaking the
///     <see cref="IValidationRule{TModel}"/> signature.</description>
///   </item>
/// </list>
/// </remarks>
public sealed class ValidationContext
{
    /// <summary>
    /// The reference time used by time-sensitive rules. Defaults to
    /// <see cref="DateTimeOffset.UtcNow"/>; override to make tests
    /// deterministic.
    /// </summary>
    public DateTimeOffset ReferenceTime { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Optional service provider through which Tier-3 cross-dataset rules
    /// can resolve host-provided services (for example, an
    /// <c>IDatasetCatalog</c> exposing sibling datasets). Null in
    /// single-dataset contexts.
    /// </summary>
    public IServiceProvider? Services { get; init; }

    /// <summary>
    /// Optional CRS transform factory that coverage rules use to reproject a
    /// projected grid (e.g. an S-102 tile in WGS 84 / UTM) to WGS 84 when
    /// checking its georeferencing (see <see cref="GridGeoreferencing"/>).
    /// When null, those rules fall back to checks in the grid's native CRS.
    /// </summary>
    public ICrsTransformFactory? CrsTransformFactory { get; init; }

    /// <summary>
    /// Optional feature catalogue bindings that the GML rules use to check
    /// each association's role and title (<see cref="S158Part100GmlRules"/>,
    /// S-158:100 check <c>100_0176</c>). Supply the catalogue of the edition
    /// the dataset declares: another edition may bind other associations.
    /// When null, that check is skipped.
    /// </summary>
    public IAssociationBindingResolver? AssociationBindings { get; init; }

    private Action<ValidationNotChecked>? _notCheckedSink;

    /// <summary>
    /// Records that a rule couldn't make a check, and why
    /// (<see cref="ValidationReport.NotChecked"/>). Call it from
    /// <see cref="IValidationRule{TModel}.Evaluate"/>. It does nothing when
    /// the rule isn't run by a <see cref="ValidationRuleSet{TModel}"/>.
    /// </summary>
    /// <param name="notChecked">The check and the reason.</param>
    public void ReportNotChecked(ValidationNotChecked notChecked)
    {
        ArgumentNullException.ThrowIfNull(notChecked);
        _notCheckedSink?.Invoke(notChecked);
    }

    /// <summary>This context for one run, whose unmade checks go to <paramref name="sink"/>.</summary>
    internal ValidationContext ForRun(Action<ValidationNotChecked> sink)
    {
        var context = (ValidationContext)MemberwiseClone();
        context._notCheckedSink = sink;
        return context;
    }

    /// <summary>A default context using the current UTC time and no service provider.</summary>
    public static ValidationContext Default { get; } = new();
}
