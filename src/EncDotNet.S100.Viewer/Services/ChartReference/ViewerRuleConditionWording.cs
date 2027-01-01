using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.ChartReference;

/// <summary>A rule's conditions in the UI language, for the Chart reference and Why this symbol.</summary>
internal sealed class ViewerRuleConditionWording : RuleConditionWording
{
    private ViewerRuleConditionWording()
        : base(Strings.UiCulture)
    {
    }

    /// <summary>The wording. It follows the UI language.</summary>
    public static ViewerRuleConditionWording Instance { get; } = new();

    /// <inheritdoc />
    protected override string GetWords(LocalizableText text) => LocalizedText.Of(text);
}
