using EncDotNet.S100.Interoperability;

namespace EncDotNet.S100.Datasets.Pipelines.Interoperability;

/// <summary>
/// Default <see cref="IInteroperabilityAuthority"/> implementation.
/// Resolves the per-product default plane through an
/// <see cref="IDisplayPlaneAuthority"/> (the product registry's table, derived
/// from S-98 Main §9.2.1 / MSC.530(106)/Rev.1 §Appendix 2
/// "priority of information"); sorts entries by
/// <c>(Plane, WithinPlanePriority, scale denominator descending, input order)</c>.
/// </summary>
/// <remarks>
/// <para>
/// PR-L1 deliberately ships <em>no</em> inter-product suppression,
/// replacement, or hybridisation logic. The five v1 rules described
/// in <c>docs/design/s98-interoperability.md</c> §3 are expressed
/// purely as default plane assignments — no IC parsing, no
/// per-feature filters, no Level 2 predefined combinations. Those
/// land in PR-L2 once a normative S-100 Part 16 schema is
/// available.
/// </para>
/// <para>
/// Recognised <c>featureTypeOrLayerKind</c> values for products that
/// emit multiple layer kinds:
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///     S-101: <c>"area"</c> → <see cref="S98DisplayPlane.BaseChartUnder"/>
///     for area fills; anything else (or <c>null</c>) →
///     <see cref="S98DisplayPlane.BaseChartOver"/> for line work,
///     points, symbols, text.
///     </description>
///   </item>
///   <item>
///     <description>
///     S-104: <c>"s104.isolines"</c> →
///     <see cref="S98DisplayPlane.OnDemandSurface"/>;
///     <c>"s104.stations"</c> → <see cref="S98DisplayPlane.OtherChartOverlays"/>.
///     S-111: grid arrows (<c>"s111.arrows"</c>) and station / mesh
///     arrows (<c>"s111.stations"</c>) →
///     <see cref="S98DisplayPlane.DynamicArrows"/>. (S-111
///     Ed 2.0.0 has no colour-band sub-layer: the bundled
///     portrayal catalogue at
///     <c>content/S111/2.0.0/pc/Rules/select_arrow.xsl</c> defines
///     arrow symbology only.)
///     </description>
///   </item>
/// </list>
/// </remarks>
public sealed class InteroperabilityAuthority : IInteroperabilityAuthority
{
    private readonly IDisplayPlaneAuthority _planes;

    /// <summary>
    /// Creates an authority that knows no product's default planes
    /// (<see cref="DefaultDisplayPlaneAuthority.Empty"/>): every
    /// <see cref="GetDefaultPlane"/> answer is
    /// <see cref="S98DisplayPlane.OtherChartOverlays"/>. Sub-layers carry their
    /// own plane, so sorting is unaffected; hosts that ask for default planes
    /// pass the product registry's authority instead.
    /// </summary>
    public InteroperabilityAuthority()
        : this(DefaultDisplayPlaneAuthority.Empty)
    {
    }

    /// <summary>
    /// Creates an authority whose <see cref="GetDefaultPlane"/> delegates to
    /// <paramref name="planes"/>, usually <c>ProductRegistry.DisplayPlanes</c>.
    /// </summary>
    /// <param name="planes">The default-plane table.</param>
    public InteroperabilityAuthority(IDisplayPlaneAuthority planes)
    {
        System.ArgumentNullException.ThrowIfNull(planes);
        _planes = planes;
    }

    /// <inheritdoc />
    public S98DisplayPlane GetDefaultPlane(string productSpec, string? featureTypeOrLayerKind = null)
        => _planes.GetDefaultPlane(productSpec, featureTypeOrLayerKind);

    /// <inheritdoc />
    public IReadOnlyList<SubLayerStackItem> Sort(IEnumerable<SubLayerStackItem> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        // OrderBy is documented as a stable sort in LINQ-to-Objects,
        // so entries that share (Plane, WithinPlanePriority, scale) retain
        // their input order — that's the dataset-load-order tiebreaker
        // required by §4.3.2 of the design note.
        //
        // The scale tiebreaker (issue #464) orders overlapping cells of
        // different navigational-purpose bands deterministically: a smaller
        // denominator is a larger-scale (finer) cell, which must paint on top,
        // so we sort by denominator DESCENDING (coarse first / bottom, fine
        // last / top). Items with no known scale (null) are treated as coarsest
        // (int.MaxValue): they keep their relative load order AMONG THEMSELVES,
        // but a known-scale (finer) item in the same plane/priority now sorts
        // ABOVE them where previously the two would have been decided purely by
        // load order. Products that carry no cell-wide scale at all (all GML and
        // coverage items are null) are therefore unaffected relative to each
        // other; only mixed null/known groups shift.
        return entries
            .OrderBy(e => (int)e.Plane)
            .ThenBy(e => e.WithinPlanePriority)
            .ThenByDescending(e => e.SourceScaleDenominator ?? int.MaxValue)
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<SubLayerStackItem> ApplyRules(
        IReadOnlyList<SubLayerStackItem> sortedStack,
        IReadOnlyList<LoadedDatasetInfo> loadedDatasets,
        EncDotNet.S100.Pipelines.MarinerSettings? mariner = null,
        IReadOnlyCollection<S98InteroperabilityRule>? rules = null)
    {
        ArgumentNullException.ThrowIfNull(sortedStack);
        ArgumentNullException.ThrowIfNull(loadedDatasets);

        var ruleSet = rules ?? S98DefaultRules.Default;
        if (ruleSet.Count == 0)
        {
            return sortedStack;
        }

        var context = new S98RuleContext(loadedDatasets, mariner);
        IReadOnlyList<SubLayerStackItem> current = sortedStack;
        foreach (var rule in ruleSet)
        {
            if (rule.Condition(context))
            {
                current = rule.Effect(current, context);
            }
        }
        return current;
    }
}
