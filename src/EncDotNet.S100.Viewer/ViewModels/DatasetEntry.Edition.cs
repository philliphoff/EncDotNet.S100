using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels;

internal sealed partial class DatasetEntry
{
    private CatalogueEditionChoice? _catalogueEdition;

    /// <summary>
    /// Which bundled catalogue edition draws the dataset and why, for a product
    /// bundled at several editions (design note <c>catalogue-versions-ux.md</c>
    /// D7); null for any other product or before it loads.
    /// </summary>
    public CatalogueEditionChoice? CatalogueEdition => _catalogueEdition;

    /// <summary>Records which catalogue edition drew the dataset, from its processor.</summary>
    /// <param name="choice">The choice, or null for a product bundled at one edition.</param>
    public void SetCatalogueEdition(CatalogueEditionChoice? choice)
    {
        if (choice is { Edition: null })
            choice = null;
        if (Equals(_catalogueEdition, choice))
            return;
        _catalogueEdition = choice;
        OnPropertyChanged(nameof(CatalogueEdition));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(SubtitleTooltip));
        OnPropertyChanged(nameof(NeedsAttention));
        OnPropertyChanged(nameof(VersionWarningTooltip));
        OnPropertyChanged(nameof(DatasetWarningTooltip));
        OnPropertyChanged(nameof(Edition));
        OnPropertyChanged(nameof(DrawnWithConversion));
        OnPropertyChanged(nameof(HasDrawnWithConversion));
    }

    /// <summary>
    /// The edition the dataset declares (DSID), shown in the inspector (D9);
    /// null when it declares none or its product is bundled at one edition.
    /// </summary>
    public string? Edition => _catalogueEdition?.Declared?.ToString();

    /// <summary>
    /// The inspector's second Drawn with line when the chart was converted
    /// forward (D9), e.g. "Converted from 2.0.0 when it loaded."; null otherwise.
    /// </summary>
    public string? DrawnWithConversion =>
        _catalogueEdition is { IsConverted: true, Declared: { } declared }
            ? string.Format(CultureInfo.CurrentCulture, Strings.Catalogues_DrawnWith_ConvertedFormat, declared)
            : null;

    /// <summary>True when <see cref="DrawnWithConversion"/> has a line.</summary>
    public bool HasDrawnWithConversion => DrawnWithConversion is not null;

    // The row's second line with the edition (D7), or null when the product
    // isn't bundled at several editions.
    private string? EditionSubtitle => _catalogueEdition switch
    {
        { Edition: not { } } => null,
        { Edition: { } edition, Declared: null } =>
            string.Format(CultureInfo.CurrentCulture, Strings.Datasets_Edition_UnknownFormat, ProductSpec, edition),
        { Edition: { } edition } choice when !choice.IsConverted && !choice.IsOlderThanChart =>
            string.Format(CultureInfo.CurrentCulture, Strings.Datasets_Edition_SameFormat, ProductSpec, edition),
        { Edition: { } edition, Declared: { } declared } =>
            string.Format(CultureInfo.CurrentCulture, Strings.Datasets_Edition_DifferentFormat, ProductSpec, declared, edition),
        null => null,
    };

    // The subtitle's tooltip, saying why that edition draws it (D7).
    private string? EditionTooltip => _catalogueEdition switch
    {
        { Edition: not { } } or null => null,
        { Edition: { } edition, Declared: null } =>
            string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_UnknownFormat, ProductSpec, edition),
        { IsConverted: true, Edition: { } edition, Declared: { } declared } =>
            string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_ConvertedFormat, ProductSpec, declared, edition),
        { IsOlderThanChart: true, Edition: { } edition, Declared: { } declared } =>
            string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_OlderFormat, ProductSpec, declared, edition),
        { Edition: { } edition } =>
            string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_MatchedFormat, ProductSpec, edition),
    };

    // True when the chart is drawn with an older catalogue than it was made
    // for: it is drawn as-is, so the subtitle stands out (D7, §9.2).
    private bool IsDrawnWithOlderEdition => _catalogueEdition?.IsOlderThanChart == true;

    // The version warning (D8) for a chart made for an edition SoundCharts
    // doesn't include, naming the catalogue that drew it; null otherwise.
    private string? EditionNotIncludedWarning =>
        _catalogueEdition is { Edition: { } edition, Declared: { } declared }
        && !CatalogueEditions.GetBundledVersions(ProductSpec).Any(v => v.Major == declared.Major && v.Minor == declared.Minor)
            ? string.Format(CultureInfo.CurrentCulture, Strings.Datasets_VersionWarning_NotIncludedFormat, ProductSpec, declared, edition)
            : null;
}
