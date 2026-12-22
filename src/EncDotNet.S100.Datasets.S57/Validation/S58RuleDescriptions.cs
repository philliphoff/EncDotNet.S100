using System.Collections.Frozen;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// What each S-58 check asks for, in our own words, for
/// <see cref="EncDotNet.S100.Validation.IValidationRule{TModel}.Description"/>.
/// A host uses it to title a group of findings, so it states the requirement
/// and leaves out the check id and clause, which the rule's source check has.
/// </summary>
/// <remarks>
/// S-58's own text is IHO prose and isn't reproduced
/// (<c>docs/design/enc-validation-checks.md</c> §4.2). The checks that real
/// cells fail most often come first; the rest have no description yet.
/// </remarks>
internal static class S58RuleDescriptions
{
    private static readonly FrozenDictionary<string, string> ByCheckId = new Dictionary<string, string>
    {
        ["19"] = "Area edges on the data limit are marked as truncated",
        ["26b"] = "Numeric attribute values are valid and in range",
        ["40"] = "Lines that meet end to end with the same class and attributes are one feature",
        ["44a"] = "A depth area's shallow limit is a depth contour in the cell",
        ["44b"] = "A depth area's deep limit is a depth contour in the cell",
        ["44c"] = "An isolated shallow area's shallow limit is a contour or its shallowest sounding",
        ["44d"] = "An isolated deep area's deep limit is a contour or its deepest sounding",
        ["65"] = "Lights with the same character at one position don't have overlapping sectors",
        ["507"] = "Mandatory attributes are present",
        ["509"] = "Attributes an object is meaningless without have a value",
        ["511"] = "Attributes an ENC must not use are absent",
        ["546"] = "Attributes are in the object catalogue",
        ["547"] = "Attributes are allowed on the object class",
        ["571"] = "Edge vertices are at least 0.3 mm apart at the compilation scale",
        ["1516"] = "Periodic or intermittent features have a period",
        ["1565"] = "Land area edges are shared with a coastline, construction or water area",
        ["1670"] = "A danger area has the depth attributes of the shallowest danger in it",
        ["1806"] = "Caution areas don't share an edge with a depth contour",
        ["1809a"] = "Vertical and sounding datums differ where a depth area dries",
        ["2000"] = "Attribute values are allowed on the object class",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The check ids that have a description.</summary>
    public static IReadOnlyCollection<string> CheckIds => ByCheckId.Keys;

    /// <summary>The description of check <paramref name="checkId"/>, or an empty string when it has none yet.</summary>
    public static string For(string checkId) => ByCheckId.GetValueOrDefault(checkId, string.Empty);
}
