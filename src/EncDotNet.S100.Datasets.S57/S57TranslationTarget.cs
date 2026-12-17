using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S57;

/// <summary>
/// The S-100 product an S-57 dataset is translated into by
/// <see cref="S57ToS101Translator"/>: whose bundled Feature Catalogue the
/// translation checks enumerate values and complex-attribute bindings against,
/// and which product specification the translated document declares.
/// </summary>
/// <remarks>
/// <para>
/// S-101 and S-401 (IEHG inland ENC) share the S-101 in-memory document model,
/// so one translator serves both; only the catalogue it validates against, the
/// mapping it resolves object classes with, and the product it stamps on the
/// output differ. A maritime ENC targets <see cref="S101"/>; an inland ENC
/// targets <see cref="S401"/> (issue #608).
/// </para>
/// </remarks>
public sealed record S57TranslationTarget
{
    /// <summary>
    /// Translation into S-101, validated against the latest bundled S-101
    /// Feature Catalogue and declaring that edition.
    /// </summary>
    /// <remarks>
    /// The edition comes from the bundled catalogue, because the mapping and the
    /// binding lookups follow the latest one: FC 2.1.0, for example, renames
    /// <c>SweptArea</c> to <c>HighConfidenceDepthArea</c> and binds
    /// <c>orientationValue</c> directly on <c>TidalStreamFloodEbb</c>, so the
    /// output isn't a valid 2.0.0 dataset.
    /// </remarks>
    public static S57TranslationTarget S101 { get; } = new()
    {
        Spec = "S-101",
        Edition = (Specification.GetLatestCatalogueVersion("S-101")
            ?? throw new InvalidOperationException(
                "Bundled S-101 Feature Catalogue not found in EncDotNet.S100.Specifications.")).ToString(),
    };

    /// <summary>
    /// Translation into S-401 (IEHG inland ENC), validated against the bundled
    /// S-401 Feature Catalogue (edition 1.3.0), for S-57 inland ENCs.
    /// </summary>
    public static S57TranslationTarget S401 { get; } = new()
    {
        Spec = "S-401",
        Edition = "1.3.0",
        InlineTextualInformation = true,
    };

    /// <summary>
    /// The target product specification (e.g. <c>"S-101"</c>). Names the bundled
    /// Feature Catalogue the translation is checked against, and is declared as
    /// the translated document's <c>DSID</c> product specification.
    /// </summary>
    public required string Spec { get; init; }

    /// <summary>
    /// The product specification edition the translated document declares (its
    /// <c>DSID</c> product specification edition). It must be the edition of the
    /// latest Feature Catalogue bundled for <see cref="Spec"/>, which is the one
    /// the translation is checked against; validation reads the output against
    /// the edition declared here.
    /// </summary>
    public required string Edition { get; init; }

    /// <summary>
    /// Whether the S-57 textual attributes (<c>INFORM</c>, <c>NINFOM</c>,
    /// <c>TXTDSC</c>, <c>NTXTDS</c>) become <c>information</c> complex attributes
    /// on the feature itself, one instance per attribute, where its class binds
    /// <c>information</c>. When <see langword="false"/>, or where the class
    /// doesn't bind it, they go into a <c>NauticalInformation</c> record
    /// associated with the feature.
    /// </summary>
    /// <remarks>
    /// The IEHG S-57 to S-401 conversion guidance makes the inline attribute the
    /// default automated conversion, and the S-401 portrayal rules read it from
    /// the feature (for example the <c>NoticeMark</c> text panel).
    /// </remarks>
    public bool InlineTextualInformation { get; init; }
}
