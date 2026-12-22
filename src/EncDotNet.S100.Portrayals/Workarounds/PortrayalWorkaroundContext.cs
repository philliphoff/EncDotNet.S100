using System.Security.Cryptography;
using System.Text;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// The catalogue load a <see cref="PortrayalWorkaround"/> is matched against:
/// the catalogue's product, the engine its rule files call for, the feature
/// catalogue the rules are written against and, when the host has it, the
/// loaded portrayal catalogue itself.
/// </summary>
/// <param name="product">The portrayal catalogue's product, e.g. <c>"S-401"</c>.</param>
/// <param name="engine">The engine its rule files call for (S-100 Part 9 §9-13.3.31).</param>
/// <param name="featureCatalogue">The feature catalogue, when the host has it; otherwise <see langword="null"/>.</param>
/// <param name="catalogue">
/// The loaded portrayal catalogue, or <see langword="null"/> when the host
/// builds a provider without one (a defect check that reads the catalogue
/// then fails, and its workaround is not applied).
/// </param>
public sealed class PortrayalWorkaroundContext(
    string product,
    PortrayalRuleType engine,
    ITypeInformationResolver? featureCatalogue = null,
    VectorPortrayalCatalogue? catalogue = null)
{
    /// <summary>The portrayal catalogue's product, e.g. <c>"S-401"</c>.</summary>
    public string Product { get; } = string.IsNullOrWhiteSpace(product)
        ? throw new ArgumentException("The context needs the catalogue's product.", nameof(product))
        : product;

    /// <summary>The loaded portrayal catalogue, or <see langword="null"/>.</summary>
    public VectorPortrayalCatalogue? Catalogue { get; } = catalogue;

    /// <summary>The engine the catalogue's rule files call for.</summary>
    public PortrayalRuleType Engine { get; } = engine;

    /// <summary>The feature catalogue, or <see langword="null"/> when the host has none.</summary>
    public ITypeInformationResolver? FeatureCatalogue { get; } = featureCatalogue;

    /// <summary>The loaded portrayal catalogue, for a defect check that reads it.</summary>
    /// <exception cref="InvalidOperationException">The host matched without a catalogue.</exception>
    public VectorPortrayalCatalogue RequireCatalogue() =>
        Catalogue ?? throw new InvalidOperationException("This defect check reads the portrayal catalogue, which the host didn't supply.");

    /// <summary>
    /// Creates the context for <paramref name="catalogue"/>, with the engine its
    /// rule files call for.
    /// </summary>
    /// <param name="catalogue">The loaded portrayal catalogue.</param>
    /// <param name="featureCatalogue">The feature catalogue, or <see langword="null"/>.</param>
    /// <param name="entryRule">The product's default entry rule, or <see langword="null"/>.</param>
    /// <returns>The context.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">The catalogue mixes rule languages or has no entry rule.</exception>
    public static PortrayalWorkaroundContext For(
        VectorPortrayalCatalogue catalogue, ITypeInformationResolver? featureCatalogue = null, string? entryRule = null)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        return new PortrayalWorkaroundContext(catalogue.Spec.Name, catalogue.SelectEngine(entryRule).Engine, featureCatalogue, catalogue);
    }
}

/// <summary>
/// Load-time defect checks for <see cref="PortrayalHook.DefectCheck"/> that read
/// the upstream catalogue files (never an overlay).
/// </summary>
public static class PortrayalDefectChecks
{
    /// <summary>
    /// The defect is present while the upstream rule file
    /// <paramref name="fileName"/> has the SHA-256 <paramref name="sha256"/>
    /// (lower-case hex): the file the workaround replaces is unchanged.
    /// </summary>
    /// <param name="fileName">The rule file, e.g. <c>main.xsl</c>.</param>
    /// <param name="sha256">The SHA-256 of the defective file, lower-case hex.</param>
    public static PortrayalDefectCheck RuleFileHash(string fileName, string sha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        return async (context, cancellationToken) =>
            await context.RequireCatalogue().ReadRuleFileAsync(fileName, cancellationToken).ConfigureAwait(false) is { } bytes
            && string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The defect is present while the catalogue has no rule file
    /// <paramref name="missing"/> and has <paramref name="present"/>: the
    /// workaround supplies the missing file from the present one.
    /// </summary>
    /// <param name="missing">The file the rules expect but the catalogue lacks.</param>
    /// <param name="present">The file the workaround derives it from.</param>
    public static PortrayalDefectCheck RuleFileMissing(string missing, string present)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(missing);
        ArgumentException.ThrowIfNullOrWhiteSpace(present);
        return async (context, cancellationToken) =>
            await context.RequireCatalogue().ReadRuleFileAsync(missing, cancellationToken).ConfigureAwait(false) is null
            && await context.RequireCatalogue().ReadRuleFileAsync(present, cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>
    /// The defect is present while any of the upstream rule files
    /// <paramref name="fileNames"/> contains <paramref name="text"/> (ordinal).
    /// </summary>
    /// <param name="text">The text that marks the defect.</param>
    /// <param name="fileNames">The rule files to search.</param>
    public static PortrayalDefectCheck RuleFileContains(string text, params string[] fileNames)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        ArgumentNullException.ThrowIfNull(fileNames);
        return async (context, cancellationToken) =>
        {
            foreach (var fileName in fileNames)
            {
                if (await context.RequireCatalogue().ReadRuleFileAsync(fileName, cancellationToken).ConfigureAwait(false) is { } bytes
                    && Encoding.UTF8.GetString(bytes).Contains(text, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        };
    }

    /// <summary>
    /// The defect is present while a viewing group that the upstream Lua rules
    /// emit is in no display mode of the upstream catalogue document, nor in
    /// its <c>Chart text</c> layer, so no ECDIS display category but All shows
    /// it (S-100 Part 9 §9-11.1.3, §9-13.3.16, §9-13.3.18). The emitted groups
    /// come from a static scan of the rule files
    /// (<see cref="ViewingGroupCoverage.FindUnshownAsync"/>).
    /// </summary>
    public static PortrayalDefectCheck ViewingGroupsOutsideDisplayModes() =>
        async (context, cancellationToken) =>
            (await ViewingGroupCoverage.FindUnshownAsync(context.RequireCatalogue(), cancellationToken).ConfigureAwait(false)).Count > 0;

    /// <summary>
    /// The defect is present while any rule file the catalogue declares
    /// contains <paramref name="text"/> (ordinal).
    /// </summary>
    /// <param name="text">The text that marks the defect.</param>
    public static PortrayalDefectCheck AnyRuleFileContains(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return async (context, cancellationToken) =>
        {
            foreach (var fileName in context.RequireCatalogue().Rules.Select(r => r.FileName).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (await context.RequireCatalogue().ReadRuleFileAsync(fileName, cancellationToken).ConfigureAwait(false) is { } bytes
                    && Encoding.UTF8.GetString(bytes).Contains(text, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        };
    }
}
