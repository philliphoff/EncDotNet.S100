using System.Text;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S412;

/// <summary>
/// The portrayal workarounds of S-412 (encoding-independent portrayal design
/// note §6.1). The bundled draft catalogue is byte-identical to the upstream
/// commit recorded in <c>content/S412/README.md</c>.
/// </summary>
public static class S412PortrayalWorkarounds
{
    /// <summary>The rule file <c>main.xsl</c> includes and the manifest names.</summary>
    internal const string IncludedFileName = "SignificantWaveHeightWarning.xsl";

    /// <summary>The upstream file that holds the rule.</summary>
    internal const string UpstreamFileName = "WaveHeightWarning.xsl";

    /// <summary>
    /// H1: the draft catalogue's significant wave height rule (upstream commit
    /// <c>1e4fe55</c>). <c>main.xsl</c> and the manifest name
    /// <c>SignificantWaveHeightWarning.xsl</c>, but the file is
    /// <c>WaveHeightWarning.xsl</c>, and it matches <c>WaveHeightWarning</c>
    /// features by <c>waveHeightWarningThreshold</c>, names the Feature
    /// Catalogue doesn't use. The overlay serves
    /// <c>SignificantWaveHeightWarning.xsl</c>: the upstream file with the
    /// Feature Catalogue's names in their place (<see cref="RenameWaveHeightRule"/>).
    /// Applies while the catalogue lacks the file the manifest names.
    /// </summary>
    public static PortrayalWorkaround WaveHeightRule { get; } = new(
        "s412.wave-height-rule",
        "main.xsl includes SignificantWaveHeightWarning.xsl, but the catalogue ships WaveHeightWarning.xsl under the old names.",
        new Uri("https://github.com/iho-ohi/S-412-Product-Specification/commit/1e4fe558984b3b5492a6ad13abf2e6fa588379f2"),
        CatalogueMatch.Xslt("S-412"),
        ["S-412 PC 0.0.0 (draft, 1e4fe55)"],
        new CatalogueOverlayHook(
            [new CatalogueOverlayEntry(IncludedFileName, ReadRenamedRuleAsync)],
            PortrayalDefectChecks.RuleFileMissing(IncludedFileName, UpstreamFileName)));

    /// <summary>Every S-412 workaround.</summary>
    public static IReadOnlyList<PortrayalWorkaround> All { get; } = [WaveHeightRule];

    /// <summary>
    /// Rewrites the upstream rule's feature and attribute names to the
    /// Feature Catalogue's. Names that are already right are untouched.
    /// </summary>
    /// <param name="upstream">The upstream rule's bytes.</param>
    /// <returns>The corrected rule's bytes.</returns>
    internal static byte[] RenameWaveHeightRule(byte[] upstream)
    {
        // The upstream rules declare encoding="ISO-8859-1" but are ASCII.
        var text = Encoding.Latin1.GetString(upstream);
        var patched = text
            .Replace("match=\"WaveHeightWarning[", "match=\"SignificantWaveHeightWarning[", StringComparison.Ordinal)
            .Replace(" waveHeightWarningThreshold=", " significantWaveHeightWarningThreshold=", StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(patched);
    }

    private static async ValueTask<byte[]> ReadRenamedRuleAsync(PortrayalWorkaroundContext context, CancellationToken cancellationToken)
    {
        var upstream = await context.RequireCatalogue().ReadRuleFileAsync(UpstreamFileName, cancellationToken).ConfigureAwait(false)
            ?? throw new FileNotFoundException($"The catalogue has no {UpstreamFileName}.", UpstreamFileName);
        return RenameWaveHeightRule(upstream);
    }
}
