using System.Globalization;
using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 checks against the S-57 Ed 3.1 Appendix A object catalogue as
// Supplement No. 3 amends it: 547 (attribute sets) and 26b (attribute value
// ranges). The facts are in the generated S57AppendixA table.
public static partial class S58Rules
{
    /// <summary>
    /// <c>S58-547</c> (C, §3.2): every attribute of a feature is in its object
    /// class's attribute set, the union of the Attribute_A, B and C sets in
    /// S-57 Appendix A Chapter 1 as Supplement No. 3 amends them (ENC PS §3.2).
    /// </summary>
    /// <remarks>
    /// National attributes (NATF) count too. An object class or attribute
    /// code that isn't in the catalogue is left to checks 545 and 546. A cell
    /// of another product specification (inland ENC, AML) is skipped: their
    /// catalogues extend the IHO attribute sets.
    /// </remarks>
    public static IValidationRule<S57Document> AttributesAllowedOnClass { get; } = Rule("547", (doc, rule) =>
    {
        var findings = new List<ValidationFinding>();
        if (!UsesIhoCatalogue(doc)) return findings;
        foreach (var feature in doc.FeatureRecords)
        {
            if (!S57ObjectCatalogue.Iho.TryGetObjectClass((int)feature.ObjectCode, out var objectClass)
                || !S57AppendixA.AttributeSets.TryGetValue(objectClass.Acronym, out var allowed)) continue;
            foreach (var attribute in feature.Attributes.Concat(feature.NationalAttributes))
            {
                if (!S57ObjectCatalogue.Iho.TryGetAttribute(attribute.AttributeCode, out var definition)) continue;
                if (!allowed.Contains(definition.Acronym))
                    findings.Add(rule.AttributeFinding(doc, feature, definition.Acronym, $"{Describe(feature)} has {definition.Acronym}, which S-57 Appendix A doesn't allow on {objectClass.Acronym}."));
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-26b</c> (E, §3.1): the value of a float (<c>F</c>) or integer
    /// (<c>I</c>) attribute is one number of its type, within the minimum and
    /// maximum S-57 Appendix A Chapter 2 gives it. The resolution of a float
    /// isn't checked, as S-58 says.
    /// </summary>
    /// <remarks>
    /// An empty (unknown) value isn't checked. Enumerated and list values
    /// are check 2000's. Like 547, it skips cells of other product
    /// specifications.
    /// </remarks>
    public static IValidationRule<S57Document> AttributeValuesInRange { get; } = Rule("26b", (doc, rule) =>
    {
        var findings = new List<ValidationFinding>();
        if (!UsesIhoCatalogue(doc)) return findings;
        foreach (var feature in doc.FeatureRecords)
        {
            foreach (var attribute in feature.Attributes)
            {
                if (string.IsNullOrWhiteSpace(attribute.Value)
                    || !S57ObjectCatalogue.Iho.TryGetAttribute(attribute.AttributeCode, out var definition)
                    || !S57AppendixA.AttributeTypes.TryGetValue(definition.Acronym, out var type)
                    || type is not ('F' or 'I')) continue;
                if (NumericProblem(feature, definition.Acronym, type, attribute.Value) is { } message)
                    findings.Add(rule.AttributeFinding(doc, feature, definition.Acronym, message));
            }
        }
        return findings;
    });

    // Appendix A is the IHO catalogue; a cell without a DSID is taken as an ENC.
    private static bool UsesIhoCatalogue(S57Document doc)
        => doc.DataSetIdentification is not { } dsid || ReferenceEquals(S57ObjectCatalogue.For(dsid), S57ObjectCatalogue.Iho);

    // What is wrong with a float or integer attribute value, or null.
    private static ValidationMessage? NumericProblem(S57FeatureRecord feature, string acronym, char type, string value)
    {
        var styles = type == 'I' ? NumberStyles.AllowLeadingSign : NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!double.TryParse(value.Trim(), styles, CultureInfo.InvariantCulture, out var number))
            return type == 'I'
                ? (ValidationMessage)$"{Describe(feature)} has {acronym} = '{value}', which isn't an integer."
                : $"{Describe(feature)} has {acronym} = '{value}', which isn't a real number.";
        if (!S57AppendixA.ValueLimits.TryGetValue(acronym, out var limits)) return null;
        if (limits.Min is { } min && number < min) return $"{Describe(feature)} has {acronym} = '{value}', below its minimum of {min}.";
        if (limits.Max is { } max && number > max) return $"{Describe(feature)} has {acronym} = '{value}', above its maximum of {max}.";
        return null;
    }

    private static IValidationRule<S57Document>[] AppendixARules =>
    [
        AttributesAllowedOnClass,
        AttributeValuesInRange,
    ];
}
