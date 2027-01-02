using EncDotNet.S100.Features;

namespace EncDotNet.S100.Validation;

/// <summary>
/// Builds the validation rule that reports geometry properties given by
/// reference (S-100 Part 10b §10b-10.1.4) whose <c>xlink:href</c> the reader
/// could not resolve (<see cref="GmlGeometryStore.ResolveReferences"/>).
/// GML products add it to their rule pack.
/// </summary>
/// <remarks>
/// The rule id is <c>{product}-GML-GEOM-REF</c> (for example
/// <c>S127-GML-GEOM-REF</c>), following the convention for findings that
/// come from the encoding rather than a product-specification clause. Findings
/// are <see cref="ValidationSeverity.Error"/> by default: the feature has no
/// geometry where the producer meant it to have one, so it is not drawn and
/// spatial queries miss it. A product whose specification asks for every check
/// to be a warning (S-412 while in development) passes
/// <see cref="ValidationSeverity.Warning"/>.
/// </remarks>
public static class GmlGeometryReferenceRules
{
    private const string Description =
        "Geometry given by reference (xlink:href) names a geometry instance in the dataset (S-100 Part 10b §10b-10.1.4).";

    /// <summary>
    /// The rule id for <paramref name="productName"/> (e.g. <c>"S-127"</c>
    /// gives <c>"S127-GML-GEOM-REF"</c>).
    /// </summary>
    /// <param name="productName">The product, e.g. <c>"S-127"</c>.</param>
    public static string RuleIdFor(string productName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        return $"{productName.Replace("-", string.Empty, StringComparison.Ordinal)}-GML-GEOM-REF";
    }

    /// <summary>
    /// Creates the rule for a product's typed model.
    /// </summary>
    /// <typeparam name="TModel">The product's validation model.</typeparam>
    /// <param name="productName">The product, e.g. <c>"S-127"</c>.</param>
    /// <param name="unresolved">Gets the reader's unresolved references from the model.</param>
    /// <param name="datasetId">Gets the dataset identifier from the model, for the findings.</param>
    /// <param name="severity">The severity of the findings; <see cref="ValidationSeverity.Error"/> by default.</param>
    public static IValidationRule<TModel> UnresolvedReferences<TModel>(
        string productName,
        Func<TModel, IReadOnlyList<GmlUnresolvedGeometryReference>> unresolved,
        Func<TModel, string?> datasetId,
        ValidationSeverity severity = ValidationSeverity.Error)
    {
        ArgumentNullException.ThrowIfNull(unresolved);
        ArgumentNullException.ThrowIfNull(datasetId);
        var ruleId = RuleIdFor(productName);

        return ValidationRuleBuilder.RuleFor<TModel>(ruleId)
            .WithDescription(Description)
            .WithSeverity(severity)
            .Yield((model, _) => unresolved(model)
                .Select(reference => ValidationFinding.Create(
                    ruleId,
                    severity,
                    reference.FeatureId is null
                        ? (ValidationMessage)$"Geometry reference '{reference.Href}' on {reference.PropertyName} cannot be resolved: {reference.Reason}."
                        : (ValidationMessage)$"Feature '{reference.FeatureId}' ({reference.FeatureType}) has geometry reference '{reference.Href}' on {reference.PropertyName} that cannot be resolved: {reference.Reason}.") with
                {
                    RelatedFeatureId = reference.FeatureId,
                    FeatureType = reference.FeatureType,
                    DatasetId = datasetId(model),
                })
                .ToList())
            .Build();
    }
}
