using System.Collections.Frozen;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The generic IHO S-158:100 Ed 1.0.0 checks for a GML dataset (S-100 Part
/// 10b). Every GML product's rule pack includes them (<see cref="For"/>).
/// </summary>
/// <remarks>
/// <para>
/// Each rule implements one check. Its id is <c>S158-100-</c> plus the check
/// id (<c>S158-100-100_0183</c>), its severity is the check's class (Critical
/// Error → <see cref="ValidationSeverity.Critical"/>, Error, Warning) and its
/// <see cref="IValidationRule{TModel}.SourceCheck"/> cites the check and the
/// S-100 clause. The finding messages are our own; the IHO text isn't
/// reproduced. The rules report from the <see cref="GmlEncodingInspection"/>
/// the reader made, so a dataset built in memory has no findings.
/// </para>
/// <para>
/// The checks were written for the current S-100 GML profile. How each treats
/// data of an older or non-IHO form (<see cref="GmlEncodingForm"/>):
/// </para>
/// <list type="bullet">
///   <item><description><see cref="GmlEncodingForm.S100Edition4"/>: checked
///   for what S-100 Edition 4.0.0 Part 10b also asks. Not checked for an
///   association title (<c>100_0175</c>, <c>100_0176</c>), the role on a
///   spatial object's association (<c>100_0177</c>), the notation of
///   <c>srsName</c> (<c>100_0184</c>) or the root element's name
///   (<c>100_0185</c>). The identification header may be absent and has only
///   the Edition 4.0.0 fields (<c>100_0179</c>), and <c>srsName</c> values
///   differ only when they name different CRSs (<c>100_0181</c>).</description></item>
///   <item><description><see cref="GmlEncodingForm.NonS100"/>: only the
///   coordinates are checked (<c>100_0182</c>, <c>100_0183</c>); the other
///   checks are about the S-100 GML profile.</description></item>
/// </list>
/// <para>
/// An update dataset (<see cref="GmlEncodingInspection.IsUpdate"/>) isn't
/// checked for references to objects it doesn't hold (<c>100_0167</c>,
/// <c>100_0178</c>): they may be in the base dataset. See
/// <c>docs/design/enc-validation-checks.md</c>.
/// </para>
/// </remarks>
public static class S158Part100GmlRules
{
    private const string AssociationBindingCheck = "100_0176";

    // Check id → what the rule asks of the data, in our own words.
    private static readonly (string CheckId, string Description)[] Checks =
    [
        ("100_0163", "Elements don't use the standard GML object properties the S-100 GML profile prohibits"),
        ("100_0165", "Curve interpolation is one the S-100 GML profile permits"),
        ("100_0166", "A geometry property has inline geometry or a reference, not both"),
        ("100_0167", "A mask reference names a spatial object in the dataset"),
        ("100_0168", "A mask reference says whether the geometry is truncated or suppressed"),
        ("100_0169", "A mask reference has only the xlink:href and xlink:role attributes"),
        ("100_0170", "A mask reference has the form '#' plus a gml:id"),
        ("100_0171", "Arcs and circles by centre point use the S-100 elements, not the GML ones"),
        ("100_0172", "An association's reference has the form '#' plus a gml:id"),
        ("100_0173", "An association's xlink:arcrole is an absolute IRI"),
        ("100_0174", "An association has no xlink:show, xlink:actuate or xlink:type"),
        ("100_0175", "An association names itself in xlink:title"),
        (AssociationBindingCheck, "An association's role and title are bound to the object in the feature catalogue"),
        ("100_0177", "A spatial object's information association names its role in xlink:arcrole"),
        ("100_0178", "An association refers to a feature or information type in the dataset"),
        ("100_0179", "The dataset identification header is present and complete"),
        ("100_0180", "The coordinate reference system is given on the dataset's envelope or on every geometry"),
        ("100_0181", "Every srsName in the dataset is the same"),
        ("100_0182", "Coordinate counts fit the CRS dimension and the geometry"),
        ("100_0183", "Coordinates are numbers within the range of the CRS"),
        ("100_0184", "srsName is an OGC CRS URI"),
        ("100_0185", "The root element is named Dataset"),
    ];

    /// <summary>The check catalogue these rules implement.</summary>
    public const string Standard = S158Part100Checks.Standard;

    /// <summary>The S-158:100 edition these rules implement.</summary>
    public const string Edition = S158Part100Checks.Edition;

    /// <summary>The rule ids of <see cref="For"/>, in check-id order.</summary>
    public static IReadOnlyList<string> RuleIds { get; } =
        [.. Checks.Select(c => S158Part100Checks.Get(c.CheckId).RuleId)];

    /// <summary>
    /// The Part 10b checks that aren't implemented, by check id, with the
    /// reason.
    /// </summary>
    public static IReadOnlyDictionary<string, string> NotImplemented { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["100_0164"] = "Needs validation against the product's GML application schema (XSD), which the library doesn't bundle or run.",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// How many of the S-158:100 Ed 1.0.0 Part 10b data checks
    /// <see cref="For"/> implements, by class.
    /// </summary>
    public static ValidationCatalogueCoverage CheckCoverage => LazyCheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyCheckCoverage = new(() => S158Part100Checks.Coverage(
        nameof(S158Part100GmlRules),
        S158Part100Checks.ForParts("10b"),
        Checks.Select(c => S158Part100Checks.Get(c.CheckId).ToReference()),
        []));

    /// <summary>Creates the rules for a product's typed model.</summary>
    /// <typeparam name="TModel">The product's validation model.</typeparam>
    /// <param name="encoding">Gets the reader's encoding inspection from the model.</param>
    /// <param name="datasetId">Gets the dataset identifier from the model, for the findings.</param>
    /// <returns>One rule per check, in check-id order.</returns>
    public static IReadOnlyList<IValidationRule<TModel>> For<TModel>(
        Func<TModel, GmlEncodingInspection?> encoding,
        Func<TModel, string?> datasetId)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        ArgumentNullException.ThrowIfNull(datasetId);
        return [.. Checks.Select(c => CreateRule(S158Part100Checks.Get(c.CheckId), c.Description, encoding, datasetId))];
    }

    private static IValidationRule<TModel> CreateRule<TModel>(
        S158Part100Check check,
        string description,
        Func<TModel, GmlEncodingInspection?> encoding,
        Func<TModel, string?> datasetId) =>
        ValidationRuleBuilder.RuleFor<TModel>(check.RuleId)
            .WithDescription($"{description} (S-100 Part 10b {check.ClauseReference}).")
            .WithSeverity(check.Severity)
            .WithSourceCheck(check.ToReference())
            .Yield((model, context) =>
            {
                if (encoding(model) is not { } inspection)
                    return [];

                var issues = check.CheckId == AssociationBindingCheck
                    ? UnboundAssociations(inspection, context)
                    : inspection.Issues.Where(i => i.CheckId == check.CheckId);
                return [.. issues.Select(issue => ValidationFinding.Create(
                    check.RuleId,
                    check.Severity,
                    issue.Message) with
                {
                    Point = issue.Point,
                    RelatedFeatureId = issue.ObjectId,
                    FeatureType = issue.ObjectType,
                    DatasetId = datasetId(model),
                })];
            })
            .Build();

    // 100_0176: needs the feature catalogue, which the host supplies.
    private static IEnumerable<GmlEncodingIssue> UnboundAssociations(GmlEncodingInspection inspection, ValidationContext context)
    {
        if (context.AssociationBindings is not { } bindings)
            yield break;

        foreach (var use in inspection.Associations)
        {
            if (bindings.IsAssociationBound(use.OwnerType, use.Role, use.Association, use.TargetType) != false)
                continue;
            var owner = use.OwnerId is null ? use.OwnerType : $"{use.OwnerType} '{use.OwnerId}'";
            yield return new GmlEncodingIssue(
                AssociationBindingCheck,
                use.TargetType is null
                    ? (ValidationMessage)$"{owner} has association '{use.Association}' with role '{use.Role}', which the feature catalogue doesn't bind to {use.OwnerType}."
                    : $"{owner} has association '{use.Association}' with role '{use.Role}' to {use.TargetType}, which the feature catalogue doesn't bind to {use.OwnerType}.",
                use.OwnerId,
                use.OwnerType);
        }
    }
}
