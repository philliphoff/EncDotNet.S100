using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S125;
using EncDotNet.S100.Datasets.S129;
using EncDotNet.S100.Datasets.S201;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Pipelines.Vector.Xslt;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests.PortrayalWorkarounds;

/// <summary>
/// The registered portrayal workarounds (encoding-independent portrayal design
/// note §6.1) against the bundled catalogues. Each workaround has a test here,
/// or in its product's tests, that fails once the bundled catalogue no longer
/// has the defect: that failure is the cue to delete the workaround.
/// </summary>
public sealed class PortrayalWorkaroundRegistryTests
{
    /// <summary>
    /// The workarounds whose defect only shows at run time or in the data,
    /// each with its sentinel below or in the named test class.
    /// </summary>
    private static readonly HashSet<string> RuntimeChecked = new(StringComparer.Ordinal)
    {
        "s101.feature-name-usage",             // Upstream_GetFeatureNameStillRequiresNameUsage
        "s101.span-clearance-guard",           // Upstream_SpanFixedStillIndexesAMissingClearance
        "s401.waterway-profile-entry-point",   // S401PortrayalPatchTests
        "s401.communication-area-viewing-group", // S401PortrayalPatchTests
        "s101.legacy-feature-names",           // Bundled_S101FeatureCatalogueStillLacksTheLegacyNames
        "s101.safcon-label-merge",             // Upstream_SafetyContourLabelsAreStillDigitSymbols
        "s201.listed-value-codes",             // Upstream_S201RulesStillCompareCodes
    };

    /// <summary>Every workaround registered on a built-in product, by id.</summary>
    public static TheoryData<string> CheckedWorkarounds
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var workaround in Registered().Where(w => w.Hook.DefectCheck is not null))
                data.Add(workaround.Id);
            return data;
        }
    }

    [Fact]
    public void Every_workaround_has_a_defect_test()
    {
        var untested = Registered()
            .Where(w => w.Hook.DefectCheck is null && !RuntimeChecked.Contains(w.Id))
            .Select(w => w.Id)
            .ToList();

        Assert.Empty(untested);
        Assert.Equal(Registered().Count(), Registered().Select(w => w.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(CheckedWorkarounds))]
    public async Task Bundled_catalogue_still_has_the_defect(string id)
    {
        var workaround = Registered().Single(w => w.Id == id);
        var product = workaround.Scope.Products.First(Specification.HasPortrayalCatalogue);
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource(product), cancellationToken: TestContext.Current.CancellationToken);
        var profile = S100Products.All.First(r => r.PortrayalProfile?.Workarounds.Contains(workaround) == true).PortrayalProfile;
        var catalogue = new VectorPortrayalCatalogue(provider, product);

        var set = await PortrayalWorkaroundSet.MatchAsync(
            [workaround],
            PortrayalWorkaroundContext.For(catalogue, entryRule: profile?.EntryRule),
            TestContext.Current.CancellationToken);

        var outcome = Assert.Single(set.Outcomes);
        Assert.True(
            outcome.IsApplied,
            $"{id}: {outcome.Status} on the bundled {product} catalogue. If the defect is fixed upstream, delete the workaround.");
    }

    [Fact]
    public async Task Upstream_GetFeatureNameStillRequiresNameUsage()
    {
        foreach (var product in new[] { "S-101", "S-401" })
        {
            var source = await ReadRuleAsync(product, "PortrayalModel.lua");
            Assert.True(
                source.Contains("featureName.name and featureName.nameUsage then", StringComparison.Ordinal),
                $"{product} GetFeatureName no longer requires nameUsage: delete s101.feature-name-usage for it.");
        }
    }

    [Fact]
    public async Task Upstream_SpanFixedStillIndexesAMissingClearance()
    {
        var source = await ReadRuleAsync("S-101", "SpanFixed.lua");
        Assert.True(
            source.Contains("feature.verticalClearanceFixed.verticalClearanceValue == nil or", StringComparison.Ordinal),
            "SpanFixed checks for a missing verticalClearanceFixed upstream: delete s101.span-clearance-guard.");
    }

    [Fact]
    public async Task Upstream_SafetyContourLabelsAreStillDigitSymbols()
    {
        var source = await ReadRuleAsync("S-101", "SAFCON01.lua");
        Assert.True(
            source.Contains("'PointInstruction:SAFCON'", StringComparison.Ordinal),
            "SAFCON01 no longer draws labels as digit symbols: delete s101.safcon-label-merge.");
    }

    [Fact]
    public void Bundled_S101FeatureCatalogueStillLacksTheLegacyNames()
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-101")
            ?? throw new InvalidOperationException("S-101 feature catalogue not bundled.");
        var featureCatalogue = FeatureCatalogueReader.Read(stream);

        // A cell from FC 1.x or 2.0.0 still names classes the bundled FC drops.
        Assert.Null(featureCatalogue.GetFeatureType("BuoyLateral"));
        Assert.Null(featureCatalogue.GetFeatureType("SweptArea"));
        Assert.Equal("LateralBuoy", S101LegacyFeatureNames.Normalize("BuoyLateral"));
    }

    [Fact]
    public async Task Upstream_S201RulesStillCompareCodes()
    {
        var source = await ReadRuleAsync("S-201", "BuoyLateral_PAPER_CHART.xsl");
        Assert.True(
            source.Contains("buoyShape=1", StringComparison.Ordinal),
            "The S-201 rules no longer compare listed values by code: review s201.listed-value-codes.");
        Assert.Equal("s201.listed-value-codes", Assert.Single(S201PortrayalWorkarounds.All).Id);
    }

    [Fact]
    public async Task Upstream_S123DisplayModesStillLeaveOutTheRuleGroups()
    {
        var catalogue = new VectorPortrayalCatalogue(await OpenBundledAsync("S-123"), "S-123");

        // Every feature rule draws in 31020, labels add 11 and 32, Default.lua
        // draws in 21010 and S100Scripting.lua adds 90020-90022; the
        // catalogue's display modes hold only 38010. Upstream:
        // https://github.com/iho-ohi/S-123-Product-Specification-Development/issues/45
        var unshown = await ViewingGroupCoverage.FindUnshownAsync(catalogue, TestContext.Current.CancellationToken);

        Assert.True(
            unshown.Count > 0,
            "Every viewing group the S-123 rules emit is in a display mode upstream "
            + "(iho-ohi/S-123-Product-Specification-Development#45 fixed): delete s123.viewing-group-layer.");
        Assert.Equal([11, 32, 21010, 31020, 90020, 90021, 90022], unshown);
    }

    [Fact]
    public async Task S123_overlay_puts_the_rule_groups_in_every_display_mode()
    {
        var catalogue = new VectorPortrayalCatalogue(await OpenBundledAsync("S-123"), "S-123");

        var set = await PortrayalProfiles.S123.MatchWorkaroundsAsync(catalogue, null, TestContext.Current.CancellationToken);

        Assert.Equal(["s123.viewing-group-layer"], set.Applied.Select(w => w.Id));
        Assert.Equal("s123.viewing-group-layer", set.Key);
        Assert.NotNull(set.Overlay.Document);
        Assert.Equal(
            ["38010", "11", "32", "21010", "31020", "90020", "90021", "90022"],
            catalogue.Document.ViewingGroupLayers.Single(l => l.Id == S123PortrayalWorkaroundsLayerId).ViewingGroupIds);
        foreach (var mode in new[] { "DisplayBase", "StandardDisplay", "OtherInformation" })
        {
            Assert.Superset(
                new HashSet<int> { 11, 32, 21010, 31020, 38010, 90020, 90021, 90022 },
                new HashSet<int>(DisplayModeMembership.Resolve(catalogue.Document, mode)));
        }

        // The upstream document is untouched.
        Assert.Equal(["38010"], (await OpenBundledAsync("S-123")).Catalogue.ViewingGroupLayers.Single().ViewingGroupIds);
    }

    [Fact]
    public async Task S129_areas_draw_filled_without_a_workaround()
    {
        // The S-129 area-fill fallback was retired: the bundled 2.0.0 rules
        // fill every non-navigable (RED) and almost non-navigable (GOLDN) area
        // (AreaSimpleColorFillTemplate), so the fallback never fired.
        var path = Path.Combine(DatasetsRoot(), "S129", "12900MCTDS130TS.gml");
        var dataset = S129Dataset.Open(path);
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource("S-129"), cancellationToken: TestContext.Current.CancellationToken);
        var catalogue = new VectorPortrayalCatalogue(provider, "S-129");
        var executor = new XsltRuleExecutor(
            new FeatureXmlWriter(new GmlPortrayalDataView(dataset.Features, [])), catalogue, catalogue.SelectEngine().EntryRule);

        var areas = (await executor.ExecuteAsync(MarinerSettings.Default, TestContext.Current.CancellationToken))
            .OfType<AreaInstruction>()
            .ToList();

        Assert.NotEmpty(areas);
        Assert.DoesNotContain(areas, a => a.FillColor is null && a.AreaFillReference is null);
        Assert.Contains(areas, a => a.FillColor == "RED");
        Assert.Contains(areas, a => a.FillColor == "GOLDN");
    }

    [Fact]
    public async Task S125_aids_pass_workarounds_match_only_the_S101_catalogue()
    {
        var s101 = new VectorPortrayalCatalogue(await OpenBundledAsync("S-101"), "S-101");
        var s125 = new VectorPortrayalCatalogue(await OpenBundledAsync("S-125"), "S-125");

        var aids = PortrayalWorkaroundSet.Match(S125PortrayalWorkarounds.AidsPass, PortrayalWorkaroundContext.For(s101));
        var own = PortrayalWorkaroundSet.Match(S125PortrayalWorkarounds.AidsPass, PortrayalWorkaroundContext.For(s125));

        Assert.Equal([S101LuaPortrayal.FeatureNamePatch], aids.PreludeScripts);
        Assert.Empty(own.Applied);
    }

    [Fact]
    public async Task Processor_reports_its_workarounds_and_keys_its_content_scope_on_them()
    {
        using var portrayals = new PortrayalCatalogueManager();
        portrayals.SetSource("S-201", Specification.CreatePortrayalCatalogueSource("S-201"));
        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var factory = new DatasetPipelineFactory(
            portrayals, TestLuaEngine.Create(), new Crs.ProjNet.ProjNetCrsTransformFactory(), features,
            new Datasets.Pipelines.Interoperability.DisplayPlaneAuthorityProvider());
        var processor = factory.CreateProcessor(Path.Combine(DatasetsRoot(), "S201", "aton_ais.gml"));
        try
        {
            var source = Assert.IsAssignableFrom<IPortrayalWorkaroundSource>(processor);
            var workarounds = await source.GetPortrayalWorkaroundsAsync(TestContext.Current.CancellationToken);
            Assert.Equal(["s201.listed-value-codes"], workarounds.Applied.Select(w => w.Id));
            Assert.IsType<S201ListedValueDataView>(workarounds.Decorate(new GmlPortrayalDataView([], [])));

            var result = await Assert.IsAssignableFrom<IVectorPortrayalSource>(processor)
                .BuildVectorPortrayalAsync(new RenderContext(), TestContext.Current.CancellationToken);
            Assert.EndsWith("|wa:s201.listed-value-codes", result.ContentScope);
        }
        finally
        {
            (processor as IDisposable)?.Dispose();
        }
    }

    // S123PortrayalWorkarounds.LayerId, which is internal to the S-123 library.
    private const string S123PortrayalWorkaroundsLayerId = "1";

    private static Task<PortrayalCatalogueProvider> OpenBundledAsync(string product) =>
        PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource(product), cancellationToken: TestContext.Current.CancellationToken);

    private static string DatasetsRoot([CallerFilePath] string callerFilePath = "") =>
        Path.Combine(Path.GetDirectoryName(callerFilePath) ?? ".", "..", "..", "datasets");

    private static IEnumerable<PortrayalWorkaround> Registered() =>
        S100Products.All
            .SelectMany(r => r.PortrayalProfile?.Workarounds ?? [])
            .Distinct();

    private static async Task<string> ReadRuleAsync(string product, string fileName)
    {
        using var source = Specification.CreatePortrayalCatalogueSource(product);
        using var stream = await source.OpenAsync($"Rules/{fileName}", TestContext.Current.CancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
    }
}
