using EncDotNet.S100.Datasets.S57.Validation;

namespace EncDotNet.S100.Datasets.S57;

/// <summary>An S-101 feature class dropped by an S-65 Annex C rule.</summary>
/// <param name="S101Code">The S-101 feature class code.</param>
/// <param name="Clause">The Annex C clause that drops it.</param>
public readonly record struct S101FeatureDrop(string S101Code, string Clause);

/// <summary>An S-101 attribute dropped by an S-65 Annex C rule.</summary>
/// <param name="S101Code">The S-101 attribute code.</param>
/// <param name="Clause">The Annex C clause that drops it.</param>
public readonly record struct S101AttributeDrop(string S101Code, string Clause);

/// <summary>An S-101 attribute with no conversion rule on a feature class.</summary>
/// <param name="S101FeatureCode">The S-101 feature class (or information type) carrying it.</param>
/// <param name="S101AttributeCode">The S-101 attribute code.</param>
public readonly record struct S101UnmappedAttribute(string S101FeatureCode, string S101AttributeCode);

/// <summary>A mandatory S-57 attribute written empty because the S-101 source had no value.</summary>
/// <param name="ObjectClass">The S-57 object class acronym.</param>
/// <param name="Attribute">The S-57 attribute acronym.</param>
public readonly record struct S57AttributeNulled(string ObjectClass, string Attribute);

/// <summary>An enumerate value S-58 check 2000 doesn't allow on an S-57 object class, dropped by the translator.</summary>
/// <param name="ObjectClass">The S-57 object class acronym.</param>
/// <param name="Attribute">The S-57 attribute acronym.</param>
/// <param name="Value">The value dropped.</param>
public readonly record struct S58ValueDrop(string ObjectClass, string Attribute, string Value);

/// <summary>
/// A DSPM datum subfield written as 0 because nothing in the S-101 dataset
/// states the datum.
/// </summary>
/// <param name="Subfield">The DSPM subfield: <c>SDAT</c> or <c>VDAT</c>.</param>
/// <param name="Clause">The Annex C clause that converts the datum: 3.9 or 3.10.</param>
public readonly record struct S57DatumNotStated(string Subfield, string Clause);

/// <summary>
/// Optional diagnostics for
/// <see cref="S101ToS57Translator.Translate(EncDotNet.S100.Datasets.S101.S101Document, S101ToS57TranslationDiagnostics?)"/>:
/// aggregate counts of what the translation read, wrote, dropped, folded and
/// truncated, with the S-65 Annex C clause where a rule caused it. It mirrors
/// <see cref="S57TranslationDiagnostics"/> for the forward direction.
/// </summary>
/// <remarks>
/// Create a fresh instance per translation. Passing <c>null</c> to the
/// translator turns collection off.
/// </remarks>
public sealed class S101ToS57TranslationDiagnostics
{
    private readonly Dictionary<S101FeatureDrop, int> _droppedFeatures = new();
    private readonly Dictionary<string, int> _unmappedFeatures = new(StringComparer.Ordinal);
    private readonly Dictionary<S101AttributeDrop, int> _droppedAttributes = new();
    private readonly Dictionary<S101UnmappedAttribute, int> _unmappedAttributes = new();
    private readonly Dictionary<string, int> _foldedIntoInform = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _truncatedToFirst = new(StringComparer.Ordinal);
    private readonly Dictionary<S57AttributeNulled, int> _mandatoryNulled = new();
    private readonly Dictionary<string, int> _featuresSynthesised = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _unmappedInformationTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<S101FeatureDrop, int> _restructured = new();
    private readonly Dictionary<string, int> _primitivesChanged = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _skinOfTheEarthCuts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _movedToNational = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _unencodableText = new(StringComparer.Ordinal);
    private readonly List<S57DatumNotStated> _datumsNotStated = [];
    private readonly Dictionary<S58ValueDrop, int> _check2000Dropped = new();

    /// <summary>Number of S-101 feature records read.</summary>
    public int FeaturesRead { get; internal set; }

    /// <summary>Number of S-57 feature records written, including synthesised ones.</summary>
    public int FeaturesWritten { get; internal set; }

    /// <summary>Number of <c>INFORM</c>/<c>NINFOM</c> values longer than the configured maximum.</summary>
    public int InformOverLength { get; internal set; }

    /// <summary>
    /// Number of S-101 Boolean values that were neither <c>true</c>/<c>1</c> nor
    /// <c>false</c>/<c>0</c>, read as false as the S-100 Lua framework reads them.
    /// </summary>
    public int NonBooleanValues { get; internal set; }

    /// <summary>S-101 feature classes dropped by an Annex C rule, with the clause.</summary>
    public IReadOnlyDictionary<S101FeatureDrop, int> DroppedFeatures => _droppedFeatures;

    /// <summary>S-101 feature classes with no conversion rule.</summary>
    public IReadOnlyDictionary<string, int> UnmappedFeatureClasses => _unmappedFeatures;

    /// <summary>S-101 attributes dropped by an Annex C rule, with the clause.</summary>
    public IReadOnlyDictionary<S101AttributeDrop, int> DroppedAttributes => _droppedAttributes;

    /// <summary>S-101 attributes with no conversion rule, by owning class.</summary>
    public IReadOnlyDictionary<S101UnmappedAttribute, int> UnmappedAttributes => _unmappedAttributes;

    /// <summary>
    /// Text strings folded into <c>INFORM</c>/<c>NINFOM</c>, by source (for
    /// example <c>information</c>, <c>NauticalInformation</c> or
    /// <c>multiplicityOfFeatures</c>).
    /// </summary>
    public IReadOnlyDictionary<string, int> FoldedIntoInform => _foldedIntoInform;

    /// <summary>
    /// S-57 attributes of type Enumerated, by acronym, that kept only the first
    /// of several S-101 values (Annex C §2.4.1).
    /// </summary>
    public IReadOnlyDictionary<string, int> TruncatedToFirst => _truncatedToFirst;

    /// <summary>Mandatory S-57 attributes written empty for lack of a source value (Annex C §2.4.3).</summary>
    public IReadOnlyDictionary<S57AttributeNulled, int> MandatoryAttributesNulled => _mandatoryNulled;

    /// <summary>
    /// S-57 objects created from part of an S-101 feature, by acronym: a
    /// <c>TOPMAR</c> from a <c>topmark</c> (Annex C §18.1), or a further
    /// <c>LIGHTS</c> for each extra sector of a <c>LightSectored</c>.
    /// </summary>
    public IReadOnlyDictionary<string, int> FeaturesSynthesised => _featuresSynthesised;

    /// <summary>Information types linked to a feature that Phase 1 does not fold into <c>INFORM</c>.</summary>
    public IReadOnlyDictionary<string, int> UnmappedInformationTypes => _unmappedInformationTypes;

    /// <summary>
    /// S-101 features converted by other features rather than as an object of
    /// their own, by class and clause: a <c>Bridge</c> by its spans (§6.6), a
    /// <c>PhysicalAISAidToNavigation</c> as text on its structure (§21.2).
    /// </summary>
    public IReadOnlyDictionary<S101FeatureDrop, int> Restructured => _restructured;

    /// <summary>
    /// ATTF values outside ISO 8859-1 moved to their NATF counterpart
    /// (<c>OBJNAM</c> to <c>NOBJNM</c>, <c>INFORM</c> to <c>NINFOM</c>,
    /// <c>TXTDSC</c> to <c>NTXTDS</c>), by the ATTF acronym (S-57 Part 3 §2.4).
    /// </summary>
    public IReadOnlyDictionary<string, int> MovedToNational => _movedToNational;

    /// <summary>
    /// Values dropped because no S-57 lexical level can encode them: ATTF
    /// text outside ISO 8859-1 with no free NATF counterpart, or text outside
    /// the Basic Multilingual Plane, by S-57 acronym.
    /// </summary>
    public IReadOnlyDictionary<string, int> UnencodableText => _unencodableText;

    /// <summary>
    /// Features whose geometric primitive changed because S-57 doesn't allow
    /// the S-101 one (Annex C Table 2-1), by S-101 class.
    /// </summary>
    public IReadOnlyDictionary<string, int> PrimitivesChanged => _primitivesChanged;

    /// <summary>
    /// Skin-of-the-earth objects cut around a <c>FLODOC</c>, <c>HULKES</c> or
    /// <c>PONTON</c> area (§2.5.1.1), by S-57 class.
    /// </summary>
    public IReadOnlyDictionary<string, int> SkinOfTheEarthCuts => _skinOfTheEarthCuts;

    /// <summary>
    /// Information types not converted, with the Annex C clause that says so
    /// (§24.2 Service Hours, §24.3 Non-standard Working Day).
    /// </summary>
    public IReadOnlyDictionary<S101FeatureDrop, int> DroppedInformationTypes => _droppedInformationTypes;

    private readonly Dictionary<S101FeatureDrop, int> _droppedInformationTypes = new();

    /// <summary>
    /// DSPM datums the translator wrote as 0 because the S-101 dataset states
    /// none: no <c>SoundingDatum</c> feature or vertical CRS datum for
    /// <c>SDAT</c> (S-65 Annex C §3.9), no <c>VerticalDatumOfData</c> feature
    /// for <c>VDAT</c> (§3.10). The producer must set them; S-58 checks 1510a
    /// and 1504a report them.
    /// </summary>
    public IReadOnlyList<S57DatumNotStated> DatumsNotStated => _datumsNotStated;

    internal void RecordDatumNotStated(string subfield, string clause) => _datumsNotStated.Add(new S57DatumNotStated(subfield, clause));

    internal void RecordDroppedInformationType(string s101Code, string clause) => Increment(_droppedInformationTypes, new S101FeatureDrop(s101Code, clause));

    internal void RecordRestructured(string s101Code, string clause) => Increment(_restructured, new S101FeatureDrop(s101Code, clause));

    internal void RecordPrimitiveChanged(string s101Code) => Increment(_primitivesChanged, s101Code);

    internal void RecordSkinOfTheEarthCut(string s57Acronym) => Increment(_skinOfTheEarthCuts, s57Acronym);

    internal void RecordDroppedFeature(string s101Code, string clause) => Increment(_droppedFeatures, new S101FeatureDrop(s101Code, clause));

    internal void RecordUnmappedFeature(string s101Code) => Increment(_unmappedFeatures, s101Code);

    internal void RecordDroppedAttribute(string s101Code, string clause) => Increment(_droppedAttributes, new S101AttributeDrop(s101Code, clause));

    internal void RecordUnmappedAttribute(string owner, string s101Code) => Increment(_unmappedAttributes, new S101UnmappedAttribute(owner, s101Code));

    internal void RecordFoldedIntoInform(string source) => Increment(_foldedIntoInform, source);

    internal void RecordTruncatedToFirst(string s57Acronym) => Increment(_truncatedToFirst, s57Acronym);

    internal void RecordMandatoryNulled(string objectClass, string attribute) => Increment(_mandatoryNulled, new S57AttributeNulled(objectClass, attribute));

    internal void RecordSynthesised(string s57Acronym) => Increment(_featuresSynthesised, s57Acronym);

    internal void RecordUnmappedInformationType(string s101Code) => Increment(_unmappedInformationTypes, s101Code);

    internal void RecordMovedToNational(string s57Acronym) => Increment(_movedToNational, s57Acronym);

    internal void RecordUnencodableText(string s57Acronym) => Increment(_unencodableText, s57Acronym);

    /// <summary>
    /// Values dropped because S-58 Ed 8.0.0 check 2000 (§3.5) doesn't allow
    /// them on the S-57 object class and no S-65 Annex C clause tells
    /// producers to keep them.
    /// </summary>
    public IReadOnlyDictionary<S58ValueDrop, int> Check2000Dropped => _check2000Dropped;

    /// <summary>
    /// The check 2000 findings the written cell will cause that an S-65
    /// Annex C clause tells producers to ignore (for example <c>STATUS</c>
    /// on a <c>RAILWY</c>, §6.14). Pass it to
    /// <see cref="S58Rules.For(S58ExpectedFindings)"/> to mark them expected.
    /// </summary>
    public S58ExpectedFindings ExpectedS58Findings { get; } = new();

    internal void RecordCheck2000Dropped(string objectClass, string attribute, string value) => Increment(_check2000Dropped, new S58ValueDrop(objectClass, attribute, value));

    private static void Increment<TKey>(Dictionary<TKey, int> map, TKey key) where TKey : notnull
        => map[key] = map.TryGetValue(key, out var n) ? n + 1 : 1;
}
