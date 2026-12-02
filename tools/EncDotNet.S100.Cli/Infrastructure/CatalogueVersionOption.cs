using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// The <c>--catalogue-version</c> option shared by <c>render</c>, <c>tiles</c>,
/// <c>info</c> and <c>validate</c>: which bundled catalogue edition draws each
/// chart of a product that bundles several (S-101 today). Its values and report
/// wording match the viewer's Edition chooser (design note
/// <c>catalogue-versions-ux.md</c> §6).
/// </summary>
internal static class CatalogueVersionOption
{
    /// <summary>The option's template.</summary>
    public const string Template = "--catalogue-version <VERSION>";

    /// <summary>The option's help text.</summary>
    public const string Description =
        "Which bundled catalogue edition draws S-101 charts: latest (default; older charts are converted forward), " +
        "match (each chart's own edition by major.minor, else latest) or a bundled version such as 2.0.0 " +
        "(drawn as-is; a newer chart isn't converted back). Applies to every product that bundles several editions.";

    /// <summary>The option's default.</summary>
    public const string Default = "latest";

    /// <summary>Checks an option value.</summary>
    /// <param name="value">The value given.</param>
    /// <returns>Success, or an error that names the accepted values and the bundled versions, newest first.</returns>
    public static ValidationResult Validate(string? value)
    {
        if (value is null)
            return ValidationResult.Success();

        if (!CatalogueEditionPolicy.TryParse(value, out var policy))
            return ValidationResult.Error($"Invalid --catalogue-version value '{value}'. Use latest, match or {DescribeBundled()}.");

        if (policy.PinnedVersion is { } version && !BundledVersions().Contains(version))
            return ValidationResult.Error($"Catalogue version {version} isn't bundled. Use latest, match or {DescribeBundled()}.");

        return ValidationResult.Success();
    }

    /// <summary>Resolves an option value that <see cref="Validate"/> accepted.</summary>
    /// <param name="value">The value given.</param>
    /// <returns>The policy; <see cref="CatalogueEditionPolicy.Latest"/> when none was given.</returns>
    public static CatalogueEditionPolicy Resolve(string? value) =>
        CatalogueEditionPolicy.TryParse(value, out var policy) ? policy : CatalogueEditionPolicy.Latest;

    /// <summary>
    /// Says which edition draws a chart, e.g. <c>"S-101 2.1.0 (converted from 2.0.0)"</c>
    /// or <c>"S-101 2.0.0 (made for 2.1.0)"</c>.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="choice">The processor's choice.</param>
    /// <param name="policy">The policy that made it, to name a pinned version that isn't bundled.</param>
    /// <returns>The description, or <see langword="null"/> when the product isn't versioned.</returns>
    public static string? Describe(string product, CatalogueEditionChoice choice, CatalogueEditionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (choice.Edition is not { } edition)
            return null;

        var notes = new List<string>();
        if (choice.Reason == CatalogueEditionReason.PinUnavailable && policy.PinnedVersion is { } pinned)
            notes.Add($"{pinned} isn't bundled");
        if (choice.Reason == CatalogueEditionReason.MatchFallback && choice.Declared is { } unmatched)
            notes.Add($"{unmatched.Major}.{unmatched.Minor} isn't bundled");
        if (choice.IsConverted && choice.Declared is { } older)
            notes.Add($"converted from {older}");
        if (choice.IsOlderThanChart && choice.Declared is { } newer)
            notes.Add($"made for {newer}");

        return notes.Count == 0 ? $"{product} {edition}" : $"{product} {edition} ({string.Join("; ", notes)})";
    }

    private static IEnumerable<SpecVersion> BundledVersions() =>
        CatalogueEditions.VersionedProducts.SelectMany(CatalogueEditions.GetBundledVersions).Distinct();

    // "a bundled version: 2.1.0, 2.0.0" (newest first, as the viewer's Included list).
    private static string DescribeBundled() =>
        "a bundled version: " + string.Join(", ", BundledVersions().OrderDescending());
}
