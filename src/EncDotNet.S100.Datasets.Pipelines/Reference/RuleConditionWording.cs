using System.Globalization;
using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines.Reference;

/// <summary>
/// The words <see cref="RuleConditionText"/> puts a rule's conditions into,
/// such as "{0} is {1}", in one language. The names of attributes, listed
/// values, display settings and feature types are the catalogue's own and
/// stay as it gives them.
/// </summary>
/// <remarks>
/// Use <see cref="English"/>, or create one for a language the library is
/// translated to. A host that renders library texts its own way overrides
/// <see cref="GetWords"/>.
/// </remarks>
public class RuleConditionWording
{
    private static readonly ResourceManager Resources = new("EncDotNet.S100.Datasets.Pipelines.ConditionText", typeof(RuleConditionWording).Assembly);

    private readonly CultureInfo _language;

    /// <summary>Creates the wording for a language.</summary>
    /// <param name="language">The language. English is used for words without a translation.</param>
    public RuleConditionWording(CultureInfo language)
    {
        ArgumentNullException.ThrowIfNull(language);
        _language = language;
    }

    /// <summary>The English wording.</summary>
    public static RuleConditionWording English { get; } = new(CultureInfo.InvariantCulture);

    /// <summary>A display setting that is on ({0}: its name): "{0} is on".</summary>
    public string On => Format("On");

    /// <summary>A display setting that is off ({0}: its name): "{0} is off".</summary>
    public string Off => Format("Off");

    /// <summary>
    /// Whether sentences are in English, which is also so for a language
    /// without a translation yet. Only then do values and settings take
    /// articles ("a withy", "the safety contour").
    /// </summary>
    internal bool IsEnglish => Is == new LocalizableText(Resources, "Is").GetFormat(CultureInfo.InvariantCulture);

    internal string FeatureType => Format("FeatureType");

    internal string Geometry => Format("Geometry");

    internal string PointGeometry => Format("PointGeometry");

    internal string MultiPointGeometry => Format("MultiPointGeometry");

    internal string CurveGeometry => Format("CurveGeometry");

    internal string SurfaceGeometry => Format("SurfaceGeometry");

    internal string Is => Format("Is");

    internal string IsNot => Format("IsNot");

    internal string LessThan => Format("LessThan");

    internal string AtMost => Format("AtMost");

    internal string GreaterThan => Format("GreaterThan");

    internal string AtLeast => Format("AtLeast");

    internal string Given => Format("Given");

    internal string NotGiven => Format("NotGiven");

    internal string No => Format("No");

    internal string Includes => Format("Includes");

    internal string Excludes => Format("Excludes");

    internal string OrJoin => Format("OrJoin");

    internal string OrMore => Format("OrMore");

    internal string Expression => Format("Expression");

    internal string ExpressionFails => Format("ExpressionFails");

    internal string Otherwise => Format("Otherwise");

    /// <summary>
    /// A condition for the middle of a sentence: "simplified symbols is on"
    /// after "When". The catalogue's names and English words start in lower
    /// case; words of another language stay as they are, since some, such as
    /// German nouns, keep their capitals.
    /// </summary>
    /// <param name="text">The condition.</param>
    /// <returns>The text.</returns>
    public TermText LowerFirst(TermText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text is { Runs: [{ IsTerm: false }, ..] } && !IsEnglish ? text : text.LowerFirst();
    }

    /// <summary>A text in this wording's language, with <c>{0}</c> and so on where names and values go.</summary>
    /// <param name="text">The text, without values.</param>
    /// <returns>The words.</returns>
    protected virtual string GetWords(LocalizableText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.GetFormat(_language);
    }

    private string Format(string key) => GetWords(new LocalizableText(Resources, key));
}
