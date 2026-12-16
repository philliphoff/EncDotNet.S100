namespace EncDotNet.S100.Core;

/// <summary>Why a chart is drawn with the catalogue edition in its <see cref="CatalogueEditionChoice"/>.</summary>
public enum CatalogueEditionReason
{
    /// <summary>The product is bundled at fewer than two editions, so there is nothing to choose; its one catalogue draws.</summary>
    NotVersioned,

    /// <summary>The policy is <see cref="CatalogueEditionPolicy.Latest"/>.</summary>
    Latest,

    /// <summary>The policy is <see cref="CatalogueEditionPolicy.MatchChart"/> and the chart's edition is bundled.</summary>
    MatchedChart,

    /// <summary>
    /// The policy is <see cref="CatalogueEditionPolicy.MatchChart"/> but no
    /// bundled edition has the chart's major.minor, so the newest draws.
    /// </summary>
    MatchFallback,

    /// <summary>
    /// The policy is <see cref="CatalogueEditionPolicy.MatchChart"/> but the
    /// chart declares no edition, so the newest draws.
    /// </summary>
    NoDeclaredEdition,

    /// <summary>The policy pins a bundled version.</summary>
    Pinned,

    /// <summary>The policy pins a version that isn't bundled, so the newest draws.</summary>
    PinUnavailable,
}

/// <summary>
/// The catalogue edition chosen to draw one chart: which bundled edition, the
/// edition the chart declares, and why.
/// </summary>
/// <param name="Edition">
/// The bundled catalogue edition that draws, or <see langword="null"/> when the
/// product is bundled at fewer than two editions.
/// </param>
/// <param name="Declared">The product specification edition the chart declares, or <see langword="null"/>.</param>
/// <param name="Reason">Why <paramref name="Edition"/> was chosen.</param>
public sealed record CatalogueEditionChoice(SpecVersion? Edition, SpecVersion? Declared, CatalogueEditionReason Reason)
{
    /// <summary>
    /// Whether the chart is drawn with a newer edition than it was made for
    /// (by major.minor), so it is converted forward.
    /// </summary>
    public bool IsConverted => Compare() < 0;

    /// <summary>
    /// Whether the chart is drawn with an older edition than it was made for
    /// (by major.minor). It is drawn as-is: feature types and values new in its
    /// edition get the default symbology or aren't shown.
    /// </summary>
    public bool IsOlderThanChart => Compare() > 0;

    /// <summary>
    /// Says which edition draws the chart, in the wording the viewer, the
    /// <c>s100</c> CLI and MCP share (design note <c>catalogue-versions-ux.md</c>
    /// §6), e.g. <c>"S-101 2.1.0 (converted from 2.0.0)"</c> or
    /// <c>"S-101 2.0.0 (made for 2.1.0)"</c>.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="policy">The policy that made the choice, to name a pinned version that isn't bundled.</param>
    /// <returns>The description, or <see langword="null"/> when the product isn't versioned.</returns>
    public string? Describe(string product, CatalogueEditionPolicy policy)
    {
        if (Edition is not { } edition)
            return null;

        var notes = new List<string>();
        if (Reason == CatalogueEditionReason.PinUnavailable && policy.PinnedVersion is { } pinned)
            notes.Add($"{pinned} isn't bundled");
        if (Reason == CatalogueEditionReason.MatchFallback && Declared is { } unmatched)
            notes.Add($"{unmatched.Major}.{unmatched.Minor} isn't bundled");
        if (IsConverted && Declared is { } older)
            notes.Add($"converted from {older}");
        if (IsOlderThanChart && Declared is { } newer)
            notes.Add($"made for {newer}");

        return notes.Count == 0 ? $"{product} {edition}" : $"{product} {edition} ({string.Join("; ", notes)})";
    }

    /// <summary>
    /// Chooses the edition that draws a chart.
    /// </summary>
    /// <param name="policy">The product's policy.</param>
    /// <param name="bundled">The product's bundled catalogue versions, in any order; empty when it has none.</param>
    /// <param name="declared">The edition the chart declares, or <see langword="null"/>.</param>
    /// <returns>The choice.</returns>
    /// <remarks>
    /// <see cref="CatalogueEditionPolicy.MatchChart"/> compares major.minor only:
    /// clarifications are interchangeable (S-100 Part 2 §6), so a 2.0.1 chart is
    /// drawn with 2.0.0, and the newest clarification wins when several are
    /// bundled.
    /// </remarks>
    public static CatalogueEditionChoice Resolve(
        CatalogueEditionPolicy policy, IReadOnlyCollection<SpecVersion> bundled, SpecVersion? declared)
    {
        ArgumentNullException.ThrowIfNull(bundled);
        if (bundled.Count == 0)
            return new(null, declared, CatalogueEditionReason.NotVersioned);

        var latest = bundled.Max();
        switch (policy.Kind)
        {
            case CatalogueEditionPolicyKind.Pinned when policy.PinnedVersion is { } pin:
                return bundled.Contains(pin)
                    ? new(pin, declared, CatalogueEditionReason.Pinned)
                    : new(latest, declared, CatalogueEditionReason.PinUnavailable);

            case CatalogueEditionPolicyKind.MatchChart:
                if (declared is not { } chart)
                    return new(latest, null, CatalogueEditionReason.NoDeclaredEdition);
                var matches = bundled.Where(v => v.Major == chart.Major && v.Minor == chart.Minor).ToList();
                return matches.Count > 0
                    ? new(matches.Max(), declared, CatalogueEditionReason.MatchedChart)
                    : new(latest, declared, CatalogueEditionReason.MatchFallback);

            default:
                return new(latest, declared, CatalogueEditionReason.Latest);
        }
    }

    // Edition against Declared by major.minor: <0 when the edition is newer.
    private int Compare()
    {
        if (Edition is not { } edition || Declared is not { } declared)
            return 0;
        var major = declared.Major.CompareTo(edition.Major);
        return major != 0 ? major : declared.Minor.CompareTo(edition.Minor);
    }
}
