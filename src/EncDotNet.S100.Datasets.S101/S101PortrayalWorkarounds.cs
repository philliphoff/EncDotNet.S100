using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// The portrayal workarounds of the S-101 Lua portrayal (S-100 Part 9a), used
/// for S-101, S-401 and S-57 cells (encoding-independent portrayal design
/// note §6.1). Each names a defect in the upstream S-101 or IEHG S-401
/// catalogue, or in the data it receives, and the hook that adapts it; the
/// bundled catalogues stay byte-identical.
/// </summary>
/// <remarks>
/// <para>
/// The Lua preludes (hook H2) check for their defect at run time, as design
/// note §6 asks: a patch that finds the rule already fixed leaves it alone.
/// None of these workarounds reads the catalogue to match, so
/// <see cref="PortrayalWorkaroundSet.Match"/> matches them synchronously.
/// </para>
/// <para>
/// A test per workaround fails once the bundled catalogue no longer has the
/// defect (<c>S101PortrayalWorkaroundTests</c>, <c>S401PortrayalPatchTests</c>);
/// that failure is the cue to delete it.
/// </para>
/// </remarks>
public static class S101PortrayalWorkarounds
{
    private static readonly Uri IehgIssue40 = new("https://github.com/IEHG/Portrayal-Catalogue/issues/40");
    private static readonly Uri IehgIssue41 = new("https://github.com/IEHG/Portrayal-Catalogue/issues/41");

    /// <summary>
    /// H2: <c>PortrayalModel.lua</c>'s <c>GetFeatureName</c> needs
    /// <c>nameUsage</c> on every <c>featureName</c>, which the S-101 Feature
    /// Catalogue binds <c>0..1</c>, so a name without it draws no label. The
    /// prelude reimplements it with a missing <c>nameUsage</c> read as 1
    /// (default name display). It also reads names and texts labelled
    /// <c>und</c> as national ones.
    /// </summary>
    public static PortrayalWorkaround FeatureNameUsage { get; } = new(
        "s101.feature-name-usage",
        "GetFeatureName requires nameUsage, which the S-101 FC declares 0..1; names without it draw no label.",
        null,
        CatalogueMatch.Lua("S-101", "S-401"),
        ["S-101 PC 2.0.0", "S-101 PC 2.1.0", "S-401 PC 1.3.0"],
        new EnginePreludeHook(S101LuaPortrayal.FeatureNamePatch));

    /// <summary>
    /// H2: the S-101 PC 2.1.0 <c>SpanFixed</c> and <c>SpanOpening</c> rules
    /// index <c>verticalClearanceFixed</c> / <c>verticalClearanceClosed</c>
    /// without checking that it is present, so a span without it falls back
    /// to DEFAULT symbology. The prelude gives the rule an empty complex
    /// attribute in its place; a catalogue whose rule doesn't index it is
    /// unaffected.
    /// </summary>
    public static PortrayalWorkaround SpanClearanceGuard { get; } = new(
        "s101.span-clearance-guard",
        "SpanFixed/SpanOpening (PC 2.1.0) index a vertical clearance without checking it is present.",
        null,
        CatalogueMatch.Lua("S-101", "S-401"),
        ["S-101 PC 2.1.0"],
        new EnginePreludeHook(S101LuaPortrayal.SpanClearanceGuard));

    /// <summary>
    /// H2: IEHG Portrayal-Catalogue issue #40. <c>WaterwayProfile.lua</c>
    /// defines <c>WaterwayAxis</c> instead of <c>WaterwayProfile</c>, so every
    /// WaterwayProfile feature fails.
    /// </summary>
    public static PortrayalWorkaround S401WaterwayProfileEntryPoint { get; } = new(
        "s401.waterway-profile-entry-point",
        "WaterwayProfile.lua defines WaterwayAxis instead of WaterwayProfile.",
        IehgIssue40,
        CatalogueMatch.Lua("S-401"),
        ["S-401 PC 1.3.0"],
        new EnginePreludeHook(S401PortrayalPatches.WaterwayProfileEntryPoint));

    /// <summary>
    /// H2: IEHG Portrayal-Catalogue issue #41. <c>CommunicationArea.lua</c>
    /// returns a viewing group it never assigns, so <c>main.lua</c> rejects
    /// every CommunicationArea; the prelude supplies viewing group 38010.
    /// </summary>
    public static PortrayalWorkaround S401CommunicationAreaViewingGroup { get; } = new(
        "s401.communication-area-viewing-group",
        "CommunicationArea.lua returns no viewing group.",
        IehgIssue41,
        CatalogueMatch.Lua("S-401"),
        ["S-401 PC 1.3.0"],
        new EnginePreludeHook(S401PortrayalPatches.CommunicationAreaViewingGroup));

    /// <summary>
    /// H3: a cell authored against an earlier S-101 Feature Catalogue names
    /// feature classes the catalogue in use no longer defines, so the Lua
    /// dispatcher finds no rule module (S-100 Part 9a §9a-13). The view reads
    /// each such name as its later equivalent (<see cref="S101LegacyFeatureNames"/>).
    /// A data defect, not a catalogue one: it applies to every S-101 and S-401
    /// Lua catalogue, and changes only the features that carry a legacy name.
    /// The view also finds the <c>orientationValue</c> of a stream where earlier
    /// editions nest it.
    /// </summary>
    public static PortrayalWorkaround LegacyFeatureNames { get; } = new(
        "s101.legacy-feature-names",
        "Cells from earlier S-101 FC editions use feature class names the catalogue in use doesn't define.",
        null,
        CatalogueMatch.Lua("S-101", "S-401"),
        ["S-101 FC 1.x", "S-101 FC 2.0.0", "S-101 FC 2.1.0"],
        new DataViewDecoratorHook(static (view, context) =>
            context.FeatureCatalogue is { } featureCatalogue ? new S101LegacyFeatureNameView(view, featureCatalogue) : view));

    /// <summary>
    /// H5: the S-101 rules draw depth-contour and sounding labels as runs of
    /// <c>SAFCONxy</c> digit symbols (<c>SAFCON01.lua</c>); the transform
    /// merges each run into one text instruction
    /// (<see cref="S101SafconLabelMerger"/>), so the label declutters and
    /// scales as one. A presentation choice of this library rather than a
    /// catalogue defect; it applies whenever the rules emit SAFCON runs.
    /// </summary>
    public static PortrayalWorkaround SafetyContourLabels { get; } = new(
        "s101.safcon-label-merge",
        "Depth labels arrive as runs of SAFCON digit symbols; merged into one text instruction per label.",
        null,
        CatalogueMatch.Lua("S-101", "S-401"),
        ["S-101 PC 2.0.0", "S-101 PC 2.1.0", "S-401 PC 1.3.0"],
        new InstructionTransformHook(static _ => new S101SafconTransform()));

    /// <summary>
    /// Every S-101 Lua portrayal workaround, in the order the preludes run:
    /// the S-101 preludes, then the S-401 ones. The registrations of S-101,
    /// S-401 and S-57 carry this list; scope picks the S-401 entries.
    /// </summary>
    public static IReadOnlyList<PortrayalWorkaround> All { get; } =
    [
        FeatureNameUsage,
        SpanClearanceGuard,
        S401WaterwayProfileEntryPoint,
        S401CommunicationAreaViewingGroup,
        LegacyFeatureNames,
        SafetyContourLabels,
    ];

    /// <summary>
    /// Matches <see cref="All"/> against a loaded S-101 or S-401 Lua catalogue.
    /// </summary>
    /// <param name="catalogue">The S-101 or S-401 portrayal catalogue.</param>
    /// <param name="featureCatalogue">The feature catalogue the rules are written against.</param>
    /// <returns>The matched set.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">The catalogue has no single entry rule.</exception>
    public static PortrayalWorkaroundSet Match(VectorPortrayalCatalogue catalogue, ITypeInformationResolver featureCatalogue)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(featureCatalogue);
        return PortrayalWorkaroundSet.Match(All, PortrayalWorkaroundContext.For(catalogue, featureCatalogue));
    }

    /// <summary>
    /// Matches <see cref="All"/> for a host that has no portrayal catalogue
    /// at hand: the catalogue is taken to be the Lua catalogue of
    /// <paramref name="product"/>.
    /// </summary>
    /// <param name="product">The catalogue's product, <c>S-101</c> or <c>S-401</c>.</param>
    /// <param name="featureCatalogue">The feature catalogue the rules are written against.</param>
    /// <returns>The matched set.</returns>
    public static PortrayalWorkaroundSet Match(string product, ITypeInformationResolver featureCatalogue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(product);
        ArgumentNullException.ThrowIfNull(featureCatalogue);
        return PortrayalWorkaroundSet.Match(All, new PortrayalWorkaroundContext(product, PortrayalRuleType.Lua, featureCatalogue));
    }
}
