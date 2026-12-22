using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The id and severity of a rule that implements an IHO S-158 check, and
/// the findings it writes about an ISO 8211 dataset (S-100 Part 10a).
/// Shared by <see cref="S158Part100Rules"/> and <see cref="S101DatasetRules"/>.
/// </summary>
internal sealed record S158CheckRule(string RuleId, ValidationSeverity Severity)
{
    /// <summary>A finding about a feature, located at its geometry.</summary>
    public ValidationFinding Finding(S101DatasetView view, S101FeatureView feature, string message)
        => Create(view, message, feature.FoidKey).At(view.Locate(feature));

    /// <summary>
    /// A finding about one attribute of a feature, located at its geometry. It
    /// carries the feature type and the attribute, so findings that need the
    /// same fix can be grouped.
    /// </summary>
    public ValidationFinding AttributeFinding(S101DatasetView view, S101FeatureView feature, string attribute, string message)
        => Finding(view, feature, message) with { FeatureType = feature.FeatureTypeAcronym, Attribute = attribute };

    /// <summary>A finding about a spatial record, located at its geometry.</summary>
    public ValidationFinding SpatialFinding(S101DatasetView view, byte recordName, uint recordId, string message)
        => Create(view, message, S101DatasetView.SpatialRelatedId(new S101SpatialAssociation(recordName, recordId, 1)))
            .At(view.LocateSpatial(recordName, recordId));

    /// <summary>A finding about a record that has no location, such as an information record.</summary>
    public ValidationFinding RecordFinding(S101DatasetView view, string relatedId, string message)
        => Create(view, message, relatedId);

    /// <summary>A finding about the dataset as a whole.</summary>
    public ValidationFinding DatasetFinding(S101DatasetView view, string message, S101FindingLocation location = default)
        => Create(view, message, null).At(location);

    /// <summary>The severity of an S-158 check class.</summary>
    public static ValidationSeverity SeverityOf(S158CheckClassification classification) => classification switch
    {
        S158CheckClassification.CriticalError => ValidationSeverity.Critical,
        S158CheckClassification.Error => ValidationSeverity.Error,
        _ => ValidationSeverity.Warning,
    };

    /// <summary>
    /// Builds a rule over <see cref="S101DatasetView"/> with the given id,
    /// severity, description and source check.
    /// </summary>
    public static IValidationRule<S101DatasetView> Build(
        S158CheckRule rule,
        string description,
        ValidationCheckReference source,
        Func<S101DatasetView, S158CheckRule, IEnumerable<ValidationFinding>> evaluate)
        => ValidationRuleBuilder.RuleFor<S101DatasetView>(rule.RuleId)
            .WithDescription(description)
            .WithSeverity(rule.Severity)
            .WithSourceCheck(source)
            .Yield((view, _) => evaluate(view, rule))
            .Build();

    private ValidationFinding Create(S101DatasetView view, string message, string? relatedId) => new()
    {
        RuleId = RuleId,
        Severity = Severity,
        Message = message,
        DatasetId = view.Raw.Identification.DatasetName,
        RelatedFeatureId = relatedId,
    };
}

/// <summary>Finding helpers.</summary>
internal static class S158FindingExtensions
{
    /// <summary>
    /// Returns <paramref name="finding"/> carrying <paramref name="location"/>
    /// so the finding can be drawn on a map.
    /// </summary>
    public static ValidationFinding At(this ValidationFinding finding, S101FindingLocation location)
        => finding with { Point = location.Point, BoundingBox = location.BoundingBox };
}
