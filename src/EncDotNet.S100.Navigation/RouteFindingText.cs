using System.Globalization;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// The words for the chart codes a route finding names: an area's
/// restrictions and categories, and the kind of a hazard. They read as part
/// of a finding's title or meta line (<see cref="RouteFindingFormatter"/>),
/// in English or in any language the library is translated to.
/// </summary>
/// <remarks>
/// The labels are those of the S-101 Edition 2.0.0 Feature Catalogue, in lower
/// case. A code it doesn't list has no text.
/// </remarks>
public static class RouteFindingText
{
    /// <summary>A <c>restriction</c> code (S-101 and S-122), such as "entry prohibited" for 7.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The text, or <c>null</c> for a code without one.</returns>
    public static LocalizableText? GetRestriction(int code) => OfCode("Restriction_", code);

    /// <summary>
    /// A category code, by the area's kind:
    /// <c>categoryOfMilitaryPracticeArea</c>, <c>categoryOfAnchorage</c>, or
    /// <c>categoryOfRestrictedArea</c> for any other.
    /// </summary>
    /// <param name="kind">The area's kind.</param>
    /// <param name="code">The code.</param>
    /// <returns>The text, or <c>null</c> for a code without one.</returns>
    public static LocalizableText? GetCategory(RouteAreaKind kind, int code) => OfCode(
        kind switch
        {
            RouteAreaKind.MilitaryPracticeArea => "MilitaryPracticeAreaCategory_",
            RouteAreaKind.AnchorageArea => "AnchorageCategory_",
            _ => "RestrictedAreaCategory_",
        },
        code);

    /// <summary>
    /// A hazard's feature type in words, such as "Lateral buoy" for
    /// <c>LateralBuoy</c>: the types whose S-101 or S-401 portrayal raises the
    /// <c>NavHazard</c> alert, apart from wrecks, obstructions, rocks and soundings.
    /// </summary>
    /// <param name="featureType">The feature type.</param>
    /// <returns>The text, or <c>null</c> for a type without one.</returns>
    public static LocalizableText? GetHazardKind(string featureType)
    {
        ArgumentNullException.ThrowIfNull(featureType);
        return NavigationText.TryGet("Hazard_" + featureType, out var text) ? text : null;
    }

    private static LocalizableText? OfCode(string prefix, int code) =>
        NavigationText.TryGet(prefix + code.ToString(CultureInfo.InvariantCulture), out var text) ? text : null;
}
