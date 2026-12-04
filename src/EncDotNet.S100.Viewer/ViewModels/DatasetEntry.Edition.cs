using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels;

internal sealed partial class DatasetEntry
{
    private CatalogueEditionChoice? _catalogueEdition;
    private int _valuesNotInEdition;
    private SpecVersion? _translatedEdition;

    /// <summary>
    /// Which bundled catalogue edition draws the dataset and why, for a product
    /// bundled at several editions (design note <c>catalogue-versions-ux.md</c>
    /// D7); null for any other product or before it loads.
    /// </summary>
    public CatalogueEditionChoice? CatalogueEdition => _catalogueEdition;

    /// <summary>
    /// How many values the chart's edition has that the edition drawing it
    /// doesn't, so they are left out (D7, D9); 0 unless it was converted.
    /// </summary>
    public int ValuesNotInEdition => _valuesNotInEdition;

    /// <summary>Records which catalogue edition drew the dataset, from its processor.</summary>
    /// <param name="choice">The choice, or null for a product bundled at one edition.</param>
    /// <param name="valuesNotInEdition">How many of the chart's values the drawing edition doesn't have.</param>
    public void SetCatalogueEdition(CatalogueEditionChoice? choice, int valuesNotInEdition = 0)
    {
        if (choice is { Edition: null })
            choice = null;
        if (choice is not { IsConverted: true })
            valuesNotInEdition = 0;
        if (Equals(_catalogueEdition, choice) && _valuesNotInEdition == valuesNotInEdition)
            return;
        _catalogueEdition = choice;
        _valuesNotInEdition = valuesNotInEdition;
        OnPropertyChanged(nameof(ValuesNotInEdition));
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
    /// The edition of <see cref="PortrayalSpec"/> that draws a translated
    /// S-57 cell, when that product is bundled at several editions: always the
    /// latest, whatever the Edition setting. Null for any other dataset.
    /// </summary>
    public SpecVersion? TranslatedEdition => _translatedEdition;

    /// <summary>Records which edition draws a translated S-57 cell, from its processor.</summary>
    /// <param name="edition">The edition, or null when its portrayal product is bundled at one edition.</param>
    public void SetTranslatedEdition(SpecVersion? edition)
    {
        if (_translatedEdition == edition)
            return;
        _translatedEdition = edition;
        OnPropertyChanged(nameof(TranslatedEdition));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(SubtitleTooltip));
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
            ? Join(string.Format(CultureInfo.CurrentCulture, Strings.Catalogues_DrawnWith_ConvertedFormat, declared), DroppedValues)
            : null;

    // "N values that 2.1.0 no longer has are left out." after a converted
    // chart's tooltip and inspector line (D7, D9); null when none are.
    private string? DroppedValues => (_catalogueEdition, _valuesNotInEdition) switch
    {
        ({ IsConverted: true, Edition: not null }, 1) =>
            string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_DroppedOne, _catalogueEdition.Edition),
        ({ IsConverted: true, Edition: { } edition }, > 1) =>
            string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_DroppedManyFormat, edition, _valuesNotInEdition),
        _ => null,
    };

    private static string Join(string text, string? more) => more is null ? text : text + " " + more;

    /// <summary>True when <see cref="DrawnWithConversion"/> has a line.</summary>
    public bool HasDrawnWithConversion => DrawnWithConversion is not null;

    // The row's second line with the edition (D7), or null when the product
    // isn't bundled at several editions.
    private string? EditionSubtitle => _translatedEdition is { } translated
        ? string.Format(CultureInfo.CurrentCulture, Strings.Datasets_Edition_TranslatedFormat, ProductSpec, PortrayalSpec, translated)
        : _catalogueEdition switch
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
    private string? EditionTooltip => _translatedEdition is { } translated
        ? string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_TranslatedFormat, ProductSpec, PortrayalSpec, translated)
        : _catalogueEdition switch
        {
            { Edition: not { } } or null => null,
            { Edition: { } edition, Declared: null } =>
                string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_UnknownFormat, ProductSpec, edition),
            { IsConverted: true, Edition: { } edition, Declared: { } declared } =>
                Join(string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_Edition_ConvertedFormat, ProductSpec, declared, edition), DroppedValues),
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
