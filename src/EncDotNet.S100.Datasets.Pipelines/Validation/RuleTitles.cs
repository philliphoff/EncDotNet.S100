using System.Globalization;
using System.Resources;
using EncDotNet.S100.Core;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>
/// The titles of the libraries' validation rules as texts a host can show in
/// its user's language (#2253), from <c>RuleTitles.resx</c>.
/// </summary>
/// <remarks>
/// A rule's <see cref="IValidationRule{TModel}.Description"/> is in English,
/// and so are reports, logs, <c>s100</c> and MCP. The titles are here under
/// the rules' ids; a test keeps the two the same. A rule's id never changes
/// and isn't translated, so show it with the title.
/// </remarks>
public static class RuleTitles
{
    /// <summary>The end of the id that <see cref="AxisOrderFindings.RuleIdFor"/> gives every product.</summary>
    internal const string AxisOrderKey = "PROJ-AXIS";

    private static readonly ResourceManager Text = new(typeof(RuleTitles));

    /// <summary>
    /// The title of a rule of these libraries; any other rule's description as
    /// a <see cref="LocalizableText.Literal"/>, which is empty when it has none.
    /// </summary>
    /// <param name="rule">The rule, from <see cref="ValidationReport.Rules"/>.</param>
    public static LocalizableText Of(ValidationRuleInfo rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var key = rule.RuleId.EndsWith("-" + AxisOrderKey, StringComparison.Ordinal) ? AxisOrderKey : rule.RuleId;
        // A host's own rule may use an id of ours for something else.
        return Text.GetString(key, CultureInfo.InvariantCulture) == rule.Description
            ? new LocalizableText(Text, key)
            : LocalizableText.Literal(rule.Description);
    }
}
