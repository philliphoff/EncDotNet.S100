using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Validation;

/// <summary>
/// A single finding emitted by an <see cref="IValidationRule{TModel}"/>.
/// </summary>
/// <remarks>
/// <para>
/// Findings are intended to be both machine-actionable (via <see cref="RuleId"/>)
/// and human-readable (via <see cref="Message"/>). Rule identifiers should
/// trace back to a clause of the relevant IHO product specification — for
/// example <c>"S421-R-3.1"</c> for clause 3.1 of S-421 — so that consumers
/// can cite the normative requirement that has been violated.
/// </para>
/// <para>
/// Either <see cref="Point"/> or <see cref="BoundingBox"/> (or neither) may
/// be populated to give the finding a spatial location. This enables
/// downstream consumers — such as the viewer's finding layer or an MCP
/// agent — to surface findings spatially.
/// </para>
/// <para>
/// A finding that a standard says to expect carries
/// <see cref="ExpectedBy"/>; it is reported but doesn't fail validation.
/// </para>
/// </remarks>
public sealed record ValidationFinding
{
    /// <summary>
    /// Stable identifier for the rule that emitted this finding, traceable
    /// to a spec clause (e.g. <c>"S421-R-3.1"</c>).
    /// </summary>
    public required string RuleId { get; init; }

    /// <summary>The severity assigned to this finding.</summary>
    public required ValidationSeverity Severity { get; init; }

    /// <summary>Human-readable description of the finding.</summary>
    public required string Message { get; init; }

    /// <summary>
    /// <see cref="Message"/> as a sentence with its values apart, so a host can
    /// show it in its user's language, or <see langword="null"/> when the rule
    /// doesn't give it. <see cref="Message"/> is always in English.
    /// </summary>
    public ValidationMessage? LocalizableMessage { get; init; }

    /// <summary>
    /// Optional point location associated with the finding (e.g. the
    /// position of a waypoint outside the legal lat/lon range).
    /// </summary>
    public GeoPosition? Point { get; init; }

    /// <summary>
    /// Optional bounding rectangle associated with the finding (e.g. the
    /// envelope of an out-of-range coverage extent). Set on findings whose
    /// natural spatial extent is an area rather than a single point.
    /// </summary>
    public BoundingBox? BoundingBox { get; init; }

    /// <summary>
    /// Identifier of the dataset the finding relates to, when the rule was
    /// evaluated in a context that has a dataset identity.
    /// </summary>
    public string? DatasetId { get; init; }

    /// <summary>
    /// Identifier of the feature, information type, or other addressable
    /// object within the dataset the finding relates to (typically a
    /// <c>gml:id</c>).
    /// </summary>
    public string? RelatedFeatureId { get; init; }

    /// <summary>
    /// The other datasets the finding is about, when a rule compares several:
    /// for example the ENC whose sounding datum an S-102 surface doesn't
    /// match. Empty for a finding about one dataset.
    /// </summary>
    /// <remarks>
    /// <see cref="DatasetId"/> and <see cref="RelatedFeatureId"/> name the
    /// dataset to look at first. A host can show the finding for each dataset
    /// it names, but counts it once. See
    /// <c>docs/design/s158-98-interoperability-checks.md</c> §4.
    /// </remarks>
    public IReadOnlyList<ValidationDatasetReference> RelatedDatasets { get; init; } = [];

    /// <summary>
    /// Catalogue code of the feature or information type the finding is about
    /// (e.g. <c>"LNDRGN"</c> in S-57, <c>"LandRegion"</c> in S-101), or
    /// <see langword="null"/> when the rule doesn't report by type.
    /// </summary>
    /// <remarks>
    /// A rule sets this and <see cref="Attribute"/> when they change what has to
    /// be fixed. Findings with the same rule, severity, type and attribute are
    /// the same kind of problem, and a host can show them as one group.
    /// </remarks>
    public string? FeatureType { get; init; }

    /// <summary>
    /// Catalogue code of the attribute the finding is about (e.g.
    /// <c>"CATLND"</c>), or <see langword="null"/> when it isn't about one
    /// attribute. See <see cref="FeatureType"/>.
    /// </summary>
    public string? Attribute { get; init; }

    /// <summary>
    /// The clause that says to expect this finding, or <see langword="null"/>
    /// for an ordinary finding. For example, S-65 Annex C §4.8.10 tells
    /// producers of S-101 → S-57 conversions to ignore some S-58 Check 2000
    /// errors, so the converter marks those findings
    /// <c>"S-65 Annex C §4.8.10"</c>.
    /// </summary>
    /// <remarks>
    /// Expected findings are counted apart from their severity
    /// (<see cref="ValidationCounts.Expected"/>) and never make a report fail.
    /// See <c>docs/design/enc-validation-checks.md</c> §4.5.
    /// </remarks>
    public string? ExpectedBy { get; init; }

    /// <summary><see langword="true"/> when <see cref="ExpectedBy"/> is set.</summary>
    public bool IsExpected => ExpectedBy is not null;

    /// <summary>
    /// Creates a finding whose message a host can show in its user's language:
    /// <see cref="Message"/> is <paramref name="message"/> in English and
    /// <see cref="LocalizableMessage"/> is <paramref name="message"/> itself.
    /// </summary>
    /// <param name="ruleId">The <see cref="RuleId"/>.</param>
    /// <param name="severity">The <see cref="Severity"/>.</param>
    /// <param name="message">The message, as an interpolated string.</param>
    /// <returns>The finding. Add its location and the rest with a <c>with</c> expression.</returns>
    public static ValidationFinding Create(string ruleId, ValidationSeverity severity, ValidationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new ValidationFinding
        {
            RuleId = ruleId,
            Severity = severity,
            Message = message.ToString(),
            LocalizableMessage = message,
        };
    }
}
