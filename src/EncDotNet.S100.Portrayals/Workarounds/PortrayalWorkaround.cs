using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// A named, scoped correction for a known defect in an upstream portrayal
/// catalogue, or in the data a product receives, applied through one of the
/// portrayal hooks H0–H5 (encoding-independent portrayal design note §6).
/// The catalogue files stay byte-identical; the workaround adapts them, or
/// what the rules read and emit, while its defect is present.
/// </summary>
/// <remarks>
/// <para>
/// A workaround applies while its defect is present, on any catalogue
/// edition: <see cref="PortrayalHook.DefectCheck"/> looks for the defect, not
/// for an edition, so a catalogue that fixes it switches the workaround off
/// and a new edition gets exactly the workarounds whose defects it still has.
/// <see cref="TestedEditions"/> only records what it was written and tested
/// against.
/// </para>
/// <para>
/// Workarounds are matched once per catalogue load
/// (<see cref="PortrayalWorkaroundSet.MatchAsync"/>), not per feature. The
/// applied set is part of the instruction-cache key and is listed, with the
/// skipped ones, in logs, the viewer's dataset inspector and the MCP dataset
/// information.
/// </para>
/// </remarks>
/// <param name="id">A stable, lower-case dotted identifier, e.g. <c>s401.waterway-profile-entry-point</c>.</param>
/// <param name="reason">One line describing the defect, shown in diagnostics.</param>
/// <param name="upstreamIssue">The upstream issue or commit that records the defect, or <see langword="null"/>.</param>
/// <param name="scope">The catalogues the workaround applies to: product and rule language.</param>
/// <param name="testedEditions">The catalogue editions it was written and tested against; documentation only.</param>
/// <param name="hook">The hook it acts through, carrying its defect check.</param>
public sealed class PortrayalWorkaround(
    string id,
    string reason,
    Uri? upstreamIssue,
    CatalogueMatch scope,
    IReadOnlyList<string> testedEditions,
    PortrayalHook hook)
{
    /// <summary>The stable identifier, e.g. <c>s401.waterway-profile-entry-point</c>.</summary>
    public string Id { get; } = string.IsNullOrWhiteSpace(id)
        ? throw new ArgumentException("A workaround needs an id.", nameof(id))
        : id;

    /// <summary>One line describing the defect, shown in diagnostics.</summary>
    public string Reason { get; } = string.IsNullOrWhiteSpace(reason)
        ? throw new ArgumentException("A workaround needs a reason.", nameof(reason))
        : reason;

    /// <summary>The upstream issue or commit that records the defect, or <see langword="null"/>.</summary>
    public Uri? UpstreamIssue { get; } = upstreamIssue;

    /// <summary>The catalogues the workaround applies to.</summary>
    public CatalogueMatch Scope { get; } = scope ?? throw new ArgumentNullException(nameof(scope));

    /// <summary>
    /// The catalogue editions the workaround was written and tested against.
    /// It doesn't decide whether the workaround applies.
    /// </summary>
    public IReadOnlyList<string> TestedEditions { get; } = testedEditions ?? throw new ArgumentNullException(nameof(testedEditions));

    /// <summary>The hook the workaround acts through.</summary>
    public PortrayalHook Hook { get; } = hook ?? throw new ArgumentNullException(nameof(hook));

    /// <inheritdoc/>
    public override string ToString() => $"{Id} ({Hook.Kind})";
}

/// <summary>
/// The catalogues a <see cref="PortrayalWorkaround"/> applies to: the products
/// whose portrayal catalogue is loaded and, optionally, its rule language
/// (S-100 Part 9 XSLT or Part 9a Lua).
/// </summary>
/// <remarks>
/// A product is the catalogue's, not the dataset's: S-125's aids are drawn by
/// a second pass over the S-101 catalogue, so a workaround for that pass is
/// scoped to <c>S-101</c> and registered on the S-125 product. S-401 shares
/// the S-101 Lua portrayal model, so a defect in both catalogues is one
/// workaround scoped to both.
/// </remarks>
public sealed class CatalogueMatch
{
    /// <summary>Creates the scope.</summary>
    /// <param name="engine">The rule language, or <see langword="null"/> for either.</param>
    /// <param name="products">The catalogues' products, e.g. <c>"S-401"</c>; compared case-insensitively.</param>
    /// <exception cref="ArgumentException"><paramref name="products"/> is empty.</exception>
    public CatalogueMatch(PortrayalRuleType? engine, params string[] products)
    {
        ArgumentNullException.ThrowIfNull(products);
        if (products.Length == 0 || products.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("A workaround scope names at least one product.", nameof(products));
        Engine = engine;
        Products = [.. products];
    }

    /// <summary>The catalogues' products, e.g. <c>"S-401"</c>.</summary>
    public IReadOnlyList<string> Products { get; }

    /// <summary>The rule language, or <see langword="null"/> for either.</summary>
    public PortrayalRuleType? Engine { get; }

    /// <summary>Whether a catalogue of <paramref name="product"/> run by <paramref name="engine"/> is in scope.</summary>
    /// <param name="product">The loaded catalogue's product.</param>
    /// <param name="engine">The engine the catalogue's rule files call for.</param>
    public bool Matches(string product, PortrayalRuleType engine) =>
        Products.Contains(product, StringComparer.OrdinalIgnoreCase)
        && (Engine is null || Engine == engine);

    /// <summary>An XSLT catalogue of any of <paramref name="products"/> (S-100 Part 9).</summary>
    /// <param name="products">The products.</param>
    public static CatalogueMatch Xslt(params string[] products) => new(PortrayalRuleType.Xslt, products);

    /// <summary>A Lua catalogue of any of <paramref name="products"/> (S-100 Part 9a).</summary>
    /// <param name="products">The products.</param>
    public static CatalogueMatch Lua(params string[] products) => new(PortrayalRuleType.Lua, products);

    /// <summary>A catalogue of any of <paramref name="products"/>, in either rule language.</summary>
    /// <param name="products">The products.</param>
    public static CatalogueMatch Any(params string[] products) => new(null, products);

    /// <inheritdoc/>
    public override string ToString() =>
        string.Join('/', Products) + (Engine is { } engine ? $" ({engine})" : string.Empty);
}
