using System.Diagnostics.CodeAnalysis;

namespace EncDotNet.S100.Core;

/// <summary>How a product's catalogue edition is chosen when several are bundled.</summary>
public enum CatalogueEditionPolicyKind
{
    /// <summary>The newest bundled edition draws every chart; older charts are converted forward.</summary>
    Latest,

    /// <summary>
    /// Each chart is drawn with the bundled edition of its own major.minor
    /// (S-100 Part 2 §6: clarifications are interchangeable), or the newest
    /// when that isn't bundled or the chart declares no edition.
    /// </summary>
    MatchChart,

    /// <summary>One bundled edition draws every chart.</summary>
    Pinned,
}

/// <summary>
/// The rule for choosing which bundled feature and portrayal catalogue edition
/// draws a product's charts: <see cref="Latest"/> (the default),
/// <see cref="MatchChart"/> or <see cref="Pin"/> a version.
/// </summary>
/// <remarks>
/// The text form, read by <see cref="TryParse"/> and written by
/// <see cref="ToString"/>, is <c>latest</c>, <c>match</c> or a version such as
/// <c>2.0.0</c>: the values of the CLI's <c>--catalogue-version</c> option and
/// the MCP <c>catalogueVersion</c> argument.
/// </remarks>
public readonly record struct CatalogueEditionPolicy
{
    private CatalogueEditionPolicy(CatalogueEditionPolicyKind kind, SpecVersion? pinnedVersion)
    {
        Kind = kind;
        PinnedVersion = pinnedVersion;
    }

    /// <summary>How the edition is chosen.</summary>
    public CatalogueEditionPolicyKind Kind { get; }

    /// <summary>The version for <see cref="CatalogueEditionPolicyKind.Pinned"/>; otherwise <see langword="null"/>.</summary>
    public SpecVersion? PinnedVersion { get; }

    /// <summary>The newest bundled edition draws every chart. The default.</summary>
    public static CatalogueEditionPolicy Latest => default;

    /// <summary>Each chart is drawn with the bundled edition matching its own.</summary>
    public static CatalogueEditionPolicy MatchChart { get; } = new(CatalogueEditionPolicyKind.MatchChart, null);

    /// <summary>Always draw with <paramref name="version"/>.</summary>
    /// <param name="version">The catalogue version.</param>
    /// <returns>The pinned policy.</returns>
    public static CatalogueEditionPolicy Pin(SpecVersion version) => new(CatalogueEditionPolicyKind.Pinned, version);

    /// <summary>
    /// Reads <c>latest</c>, <c>match</c> (case-insensitive) or a version such as
    /// <c>2.0.0</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="policy">The policy read, or <see cref="Latest"/> when the text isn't one.</param>
    /// <returns>Whether <paramref name="text"/> is a policy.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, out CatalogueEditionPolicy policy)
    {
        policy = Latest;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return false;
        if (string.Equals(trimmed, "latest", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(trimmed, "match", StringComparison.OrdinalIgnoreCase))
        {
            policy = MatchChart;
            return true;
        }
        if (SpecVersion.TryParse(trimmed, out var version))
        {
            policy = Pin(version);
            return true;
        }
        return false;
    }

    /// <summary>The text form: <c>latest</c>, <c>match</c> or the pinned version.</summary>
    /// <returns>The text form.</returns>
    public override string ToString() => Kind switch
    {
        CatalogueEditionPolicyKind.MatchChart => "match",
        CatalogueEditionPolicyKind.Pinned when PinnedVersion is { } version => version.ToString(),
        _ => "latest",
    };
}
