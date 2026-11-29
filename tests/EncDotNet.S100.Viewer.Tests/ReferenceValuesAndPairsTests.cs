using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ChartReference;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.ChartReference;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Value symbols in attribute entries and before/after pairs in display
/// setting entries (#1722, symbol dictionary design note §4.4 C3 and C4,
/// R13c), from the committed S-101 probe results (R13a).
/// </summary>
public sealed class ReferenceValuesAndPairsTests : IDisposable
{
    private static readonly SpecRef S101 = new("S-101", default);
    private static readonly Lazy<Task<(PickHit Hit, string Path)>> Beacon = new(BeaconAsync);

    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"viewer-tests-{Guid.NewGuid():N}.json");
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public ReferenceValuesAndPairsTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        try { if (File.Exists(_settingsPath)) File.Delete(_settingsPath); }
        catch { /* best effort */ }
    }

    private static ReferenceKey Key(ReferenceKind kind, string code) => new(S101, kind, code);

    // US5MA1BO with its wreck made a red stake lateral beacon, read as an S-57 cell is picked.
    private static async Task<(PickHit Hit, string Path)> BeaconAsync()
    {
        var directory = Directory.CreateTempSubdirectory("reference-values-").FullName;
        var path = SyntheticS57Cell.WriteWithLateralBeacon(directory, "US5MA1BO.000");
        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        var processor = new S57DatasetProcessor(
            path,
            catalogues,
            TestLuaEngine.Create(),
            new FeatureCatalogueManager(spec => Specification.TryOpenFeatureCatalogue(spec)));
        await processor.BuildVectorPortrayalAsync(new RenderContext());
        var feature = processor.EnumerateFeatures().First(f => f.FeatureType == "LateralBeacon");
        var info = processor.GetFeatureInfo(feature.FeatureRef)!;
        var hit = new PickHit
        {
            FeatureType = info.FeatureType,
            FeatureRef = info.FeatureRef,
            ProductSpec = "S-57",
            DatasetFileName = "US5MA1BO.000",
            Attributes = info.Attributes,
            Geometry = info.Geometry,
        };
        return (hit, path);
    }

    private static string Fixture(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, "tests", "datasets", .. parts]);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return Path.Combine(["tests", "datasets", .. parts]);
    }

    private static ReferenceEntryViewModel Entry(
        ChartReferenceIndex index,
        ChartReferenceServiceTests.Fixture f,
        ChartReferenceGlyphCache cache,
        ReferenceKey key,
        ReferenceFeature? feature = null,
        ViewerSettingsService? settings = null)
    {
        Assert.True(index.TryGet(key, out var entry));
        var view = ReferenceEntryViewModel.Create(entry, new ReferenceEntryContext
        {
            Index = index,
            Artwork = f.Service.GetArtwork(S101),
            Glyphs = cache,
            Open = _ => { },
            Feature = feature,
            Settings = settings,
        });
        view.Start();
        return view;
    }

    [AvaloniaFact]
    public async Task Colour_opened_from_the_synthetic_lateral_beacon_shows_a_symbol_per_value_with_red_highlighted()
    {
        Assert.SkipUnless(File.Exists(Fixture("S57", "US5MA1BO", "US5MA1BO.000")), "US5MA1BO is not in tests/datasets");
        var (hit, _) = await Beacon.Value;
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var nav = new ReferenceNavigator();
        var terms = ReferenceTerms.For(f.Service, cache, nav, examiner: null, urls: null);
        Assert.NotNull(await terms.IndexAsync(S101));
        var report = TestPickReport.Create();
        report.Terms = terms;
        report.SetPicks([hit]);

        // The pick's colour term opens Colour with the beacon as its feature.
        var colour = report.AttributeRows.Single(r => r.NameKey is { Code: "colour" });
        Assert.NotSame(terms, report.FeatureTerms);
        report.FeatureTerms!.Open(colour.NameKey!.Value);
        Assert.Equal(Key(ReferenceKind.Attribute, "colour"), nav.Current);
        var feature = Assert.IsType<ReferenceFeature>(nav.CurrentFeature);
        Assert.Equal("LateralBeacon", feature.FeatureType);
        Assert.True(feature.IsPick);
        Assert.Equal("3", ProbeValues.Values(terms.ReadyIndex(S101)!, feature, "colour"));

        using var tab = new ReferenceViewModel(nav, f.Service, cache, post: a => Dispatcher.UIThread.Post(a));
        using var host = ViewHost.Show(new ReferenceView { DataContext = tab }, 360, 1400);
        await tab.Loading;
        Dispatcher.UIThread.RunJobs();
        var entry = Assert.IsType<AttributeEntryViewModel>(tab.Entry);
        await entry.GlyphsDrawn;
        Dispatcher.UIThread.RunJobs();
        host.Settle();

        Assert.True(entry.HasValueSymbols);
        Assert.False(entry.HasValues);
        Assert.Equal("Drawn for Lateral Beacon", entry.ValueSymbolsHeading);
        // A row per listed value, then the lists and no value the rule tells apart.
        Assert.Equal(entry.Values.Select(v => v.Title), entry.ValueSymbols.Take(entry.Values.Count).Select(v => v.Title));
        Assert.Contains(entry.ValueSymbols, v => v.Title == "Red, Green, Red");
        Assert.Contains(entry.ValueSymbols, v => v.Title == "No value");

        // Red is the beacon's own and the only one highlighted: a red stake is
        // BCNLAT21 simplified and BCNSTK02 on a paper chart.
        var red = Assert.Single(entry.ValueSymbols, v => v.IsFeatureValue);
        Assert.Equal("3 · Red", red.Title);
        Assert.Equal("BCNLAT21", red.Simplified.Label);
        Assert.Equal("BCNSTK02", red.PaperChart.Label);
        Assert.Equal(Key(ReferenceKind.Symbol, "BCNLAT21"), red.Simplified.Key);
        Assert.NotNull(red.Simplified.Glyph);
        Assert.NotNull(red.PaperChart.Glyph);
        Assert.EndsWith("this feature's value", red.AccessibleName, StringComparison.Ordinal);
        var green = entry.ValueSymbols.Single(v => v.Title == "4 · Green");
        Assert.Equal("BCNLAT22", green.Simplified.Label);
        Assert.False(green.IsFeatureValue);

        // Every probed value has a glyph; a value the probe didn't try says so.
        Assert.All(entry.ValueSymbols.Where(v => v.Simplified.Label != "Not probed"), v => Assert.True(v.Simplified.HasLead));
        Assert.Contains(entry.ValueSymbols, v => v.Simplified.Label == "Not probed");

        Assert.True(host.IsShown("Reference.Entry.ValueSymbols"));
        Assert.False(host.IsShown("Reference.Entry.Values"));
        var rows = host.FindAll<Border>("Reference.Entry.ValueSymbol");
        Assert.Equal(entry.ValueSymbols.Count, rows.Count);
        Assert.Single(rows, r => r.Classes.Contains("crOwn"));

        // A glyph is a term: it opens its symbol's entry.
        var glyph = host.FindAll<ReferenceTerm>("Reference.GlyphTerm").First(t => t.Text == "BCNLAT21");
        Assert.True(glyph.IsTerm);
        host.Click(glyph);
        Assert.Equal(Key(ReferenceKind.Symbol, "BCNLAT21"), nav.Current);
        Assert.Null(nav.CurrentFeature);
    }

    [Fact]
    public async Task A_feature_types_entry_opens_its_attributes_with_itself_as_the_feature()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var nav = new ReferenceNavigator();
        using var tab = new ReferenceViewModel(nav, f.Service, cache);
        nav.Open(Key(ReferenceKind.FeatureType, "LateralBeacon"));
        await tab.Loading;

        tab.Entry!.Terms.Open(Key(ReferenceKind.Attribute, "colour"));
        await tab.Loading;

        Assert.Equal(ReferenceFeature.TypeOnly("LateralBeacon"), nav.CurrentFeature);
        var entry = Assert.IsType<AttributeEntryViewModel>(tab.Entry);
        Assert.True(entry.HasValueSymbols);
        // No pick, so no value is the feature's own.
        Assert.DoesNotContain(entry.ValueSymbols, v => v.IsFeatureValue);
        Assert.Equal("BCNLAT21", entry.ValueSymbols.Single(v => v.Title == "3 · Red").Simplified.Label);

        // Back on the feature type, and to a symbol: the symbol has no feature.
        Assert.True(nav.Back());
        await tab.Loading;
        Assert.Null(nav.CurrentFeature);
        tab.Entry!.Terms.Open(Key(ReferenceKind.Symbol, "BCNLAT21"));
        Assert.Null(nav.CurrentFeature);
    }

    [AvaloniaFact]
    public async Task Simplified_symbols_shows_pairs_including_BCNLAT21_against_its_paper_chart_form()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var entry = Assert.IsType<DisplaySettingEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, "SimplifiedSymbols")));
        await entry.GlyphsDrawn;

        Assert.True(entry.HasBeforeAfter);
        Assert.True(entry.IsToggle);
        Assert.Equal("Off, then on", entry.BeforeAfterNote);
        // Grouped by feature type, in name order.
        var names = entry.BeforeAfter.Select(g => g.Feature.Name).ToList();
        Assert.Equal(names.Order(StringComparer.CurrentCulture), names);
        Assert.Contains("Cardinal Buoy", names);

        var beacon = entry.BeforeAfter.Single(g => g.Feature.Code == "LateralBeacon");
        var pair = Assert.Single(beacon.Pairs, p => p.Before.Label == "BCNSTK02" && p.After.Label == "BCNLAT21");
        Assert.Equal("Lateral Beacon: BCNSTK02, then BCNLAT21", pair.AccessibleName);
        Assert.DoesNotContain(beacon.Pairs, p => LeadGlyph.DefaultSymbols.Contains(p.Before.Label) || LeadGlyph.DefaultSymbols.Contains(p.After.Label));
        Assert.Equal(beacon.Pairs.Count, beacon.Pairs.Select(p => (p.Before.Label, p.After.Label)).Distinct().Count());

        // Capped, with Show all.
        Assert.True(beacon.Pairs.Count > ReferencePairGroup.Cap);
        Assert.Equal(ReferencePairGroup.Cap, beacon.Visible.Count);
        Assert.True(beacon.CanShowAll);
        Assert.Equal($"Show all ({beacon.Pairs.Count})", beacon.ShowAllLabel);
        Assert.NotNull(beacon.Visible[0].Before.Glyph);
        beacon.ShowAllCommand.Execute(null);
        Assert.Equal(beacon.Pairs.Count, beacon.Visible.Count);
        Assert.False(beacon.CanShowAll);
        await entry.GlyphsDrawn;
        Assert.All(beacon.Visible, p => Assert.NotNull(p.After.Glyph));

        using var host = ViewHost.Show(new ReferenceEntryView { DataContext = entry }, 360, 4000);
        host.Settle();
        Assert.True(host.IsShown("Reference.Entry.BeforeAfter"));
        Assert.Contains(host.FindAll<StackPanel>("Reference.Entry.Pair"), p => Avalonia.Automation.AutomationProperties.GetName(p) == pair.AccessibleName);
        Assert.NotEmpty(host.FindAll<Button>("Reference.ShowAllPairs"));
        Assert.True(host.IsShown("Reference.Entry.Changes"));
    }

    [Fact]
    public async Task Safety_contour_shows_a_pair_for_a_wreck_either_side_of_its_probed_value_whatever_it_is_set_to()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var settings = new ViewerSettingsService(new ViewerSettings { SettingsFilePath = _settingsPath }) { SafetyContour = 10 };
        var entry = Assert.IsType<DisplaySettingEntryViewModel>(
            Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, "SafetyContour"), settings: settings));

        Assert.True(entry.HasBeforeAfter);
        Assert.False(entry.IsToggle);
        Assert.Equal("Now: 10 m", entry.Current);
        Assert.Equal("Either side of 30 m, the value it was probed at", entry.BeforeAfterNote);
        var wreck = entry.BeforeAfter.Single(g => g.Feature.Code == "Wreck");
        // Shallower than the safety contour, a wreck is an isolated danger.
        var pair = wreck.Pairs.First(p => p.Before.Label == "ISODGR01");
        Assert.NotEqual(pair.Before.Label, pair.After.Label);
        Assert.Equal("Value of Sounding 29.9 m → 30.1 m, with Safety contour 30 m", pair.Caption);

        // The pair isn't moved to the value set now: the other depth settings
        // were probed at their own values, which it may pass (#1788).
        settings.SafetyContour = 20;
        Assert.Equal("Value of Sounding 29.9 m → 30.1 m, with Safety contour 30 m", pair.Caption);
        Assert.Equal("Either side of 30 m, the value it was probed at", entry.BeforeAfterNote);
        entry.Close();
    }

    [Theory]
    [InlineData("SafetyContour")]
    [InlineData("SafetyDepth")]
    [InlineData("DeepContour")]
    [InlineData("ShallowContour")]
    public async Task A_number_settings_pairs_are_captioned_by_the_attribute_that_differs_below_then_above(string code)
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        var probes = Assert.IsType<RuleProbeSet>(index.Probes);
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var entry = Assert.IsType<DisplaySettingEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, code)));
        Assert.True(index.TryGet(Key(ReferenceKind.DisplaySetting, code), out var settingEntry));
        var setting = Assert.IsType<DisplaySettingEntry>(settingEntry);
        var probedAt = Assert.IsType<double>(probes.SettingValue(code));
        // The other numbers were probed elsewhere, so no pair here is theirs (#1788).
        var others = probes.SettingValues.Where(p => p.Key != code).Select(p => p.Value).ToList();
        var caption = new System.Text.RegularExpressions.Regex(
            $@"^(?<attribute>.+) (?<below>[\d.]+) m → (?<above>[\d.]+) m, with {System.Text.RegularExpressions.Regex.Escape(setting.Name)} (?<value>[\d.]+) m$");

        Assert.True(entry.HasBeforeAfter);
        foreach (var group in entry.BeforeAfter)
        {
            var probe = probes.FeatureTypes.Single(p => p.Code == group.Feature.Code);
            // The setting isn't varied: the probe holds it at its probed value.
            Assert.Equal(-1, ProbeParts.InputOf(probe, ProbeInputKind.ContextParameter, code));
            foreach (var pair in group.Pairs)
            {
                var match = caption.Match(pair.Caption ?? string.Empty);
                Assert.True(match.Success, $"{group.Feature.Code}: {pair.Caption}");
                var below = double.Parse(match.Groups["below"].Value, CultureInfo.InvariantCulture);
                var above = double.Parse(match.Groups["above"].Value, CultureInfo.InvariantCulture);
                Assert.Equal(probedAt, double.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture));
                // Below the setting first, then above, and no other setting between.
                Assert.True(below < probedAt && probedAt < above, pair.Caption);
                Assert.DoesNotContain(others, o => below <= o && o <= above);

                // The named attribute is the one input that differs between the two outcomes.
                var attribute = index.Attributes.Single(a => a.Name == match.Groups["attribute"].Value);
                var input = ProbeParts.InputOf(probe, ProbeInputKind.Attribute, attribute.Code);
                Assert.True(input >= 0, $"{group.Feature.Code} doesn't probe {attribute.Code}");
                var low = probe.Inputs[input].Values.ToList().FindIndex(v => ProbeParts.TryNumber(v, out var n) && n == below);
                var high = probe.Inputs[input].Values.ToList().FindIndex(v => ProbeParts.TryNumber(v, out var n) && n == above);
                Assert.Contains(probe.GetVariants(), v =>
                {
                    if (v.Values[input] != low || v.Outcome.IsError || ProbeValues.MainPart(v.Outcome) is not { } before)
                        return false;
                    var other = v.Values.ToArray();
                    other[input] = high;
                    return probe.OutcomeOf(other) is { IsError: false } then
                        && before == pair.Before.Part
                        && ProbeValues.MainPart(then) == pair.After.Part;
                });
            }
        }

        entry.Close();
    }

    [Fact]
    public async Task Safety_contour_pairs_for_rocks_wrecks_and_depth_areas_all_read_with_the_attribute_rising()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var entry = Assert.IsType<DisplaySettingEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, "SafetyContour")));

        // Depth area: shallower than the safety contour, then deeper.
        var area = entry.BeforeAfter.Single(g => g.Feature.Code == "DepthArea");
        Assert.Contains(area.Pairs, p => p.After.Label == "DEPDW" && p.Caption == "Depth Range Minimum Value 29.9 m → 30.1 m, with Safety contour 30 m");

        // A rock is an isolated danger once its surroundings are deeper than
        // the safety contour: the surrounding depth moves, not the setting.
        var rock = entry.BeforeAfter.Single(g => g.Feature.Code == "UnderwaterAwashRock");
        Assert.Contains(rock.Pairs, p => p.After.Label == "ISODGR01" && p.Caption == "Surrounding Depth 29.9 m → 30.1 m, with Safety contour 30 m");

        // A wreck shallower than the safety contour is one, deeper is not.
        var wreck = entry.BeforeAfter.Single(g => g.Feature.Code == "Wreck");
        Assert.Contains(wreck.Pairs, p => p.Before.Label == "ISODGR01" && p.Caption == "Value of Sounding 29.9 m → 30.1 m, with Safety contour 30 m");

        Assert.All(
            ((ReferencePairGroup[])[area, rock, wreck]).SelectMany(g => g.Pairs),
            p => Assert.Matches(@" 29\.9 m → 30\.1 m, with Safety contour 30 m$", p.Caption));

        // Safety depth and deep contour were probed at other values, so no note says they may share a pair.
        Assert.Equal("Either side of 30 m, the value it was probed at", entry.BeforeAfterNote);
        entry.Close();
    }

    [Fact]
    public async Task Safety_depth_shows_only_the_wrecks_danger_pair_either_side_of_its_own_value()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var entry = Assert.IsType<DisplaySettingEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, "SafetyDepth")));

        Assert.Equal("Either side of 40 m, the value it was probed at", entry.BeforeAfterNote);
        // Deeper than the safety contour, a wreck is DANGER01 at or above the
        // safety depth and DANGER02 below it (S-101 WRECKS05).
        var wreck = Assert.Single(entry.BeforeAfter);
        Assert.Equal("Wreck", wreck.Feature.Code);
        Assert.Contains(wreck.Pairs, p => p.Before.Label == "DANGER01" && p.After.Label == "DANGER02"
            && p.Caption == "Value of Sounding 39.9 m → 40.1 m, with Safety depth 40 m");
        Assert.All(wreck.Pairs, p => Assert.Matches(@" 39\.9 m → 40\.1 m, with Safety depth 40 m$", p.Caption));
        // The safety contour's isolated danger isn't Safety depth's.
        Assert.DoesNotContain(wreck.Pairs, p => p.Before.Label == "ISODGR01" || p.After.Label == "ISODGR01");
        entry.Close();
    }

    [Fact]
    public async Task Deep_contour_shows_depth_areas_either_side_of_its_own_value_and_no_rocks_or_wrecks()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var entry = Assert.IsType<DisplaySettingEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, "DeepContour")));

        Assert.Equal("Either side of 50 m, the value it was probed at", entry.BeforeAfterNote);
        var area = entry.BeforeAfter.Single(g => g.Feature.Code == "DepthArea");
        Assert.Contains(area.Pairs, p => p.Before.Label == "DEPMD" && p.After.Label == "DEPDW"
            && p.Caption == "Depth Range Minimum Value 49.9 m → 50.1 m, with Deep contour 50 m");
        Assert.DoesNotContain(entry.BeforeAfter, g => g.Feature.Code is "Wreck" or "UnderwaterAwashRock" or "Obstruction");
        Assert.All(entry.BeforeAfter.SelectMany(g => g.Pairs), p => Assert.Matches(@" 49\.9 m → 50\.1 m, with Deep contour 50 m$", p.Caption));
        entry.Close();
    }

    [AvaloniaFact]
    public async Task With_no_probe_results_the_entries_are_unchanged()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        var index = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!.WithProbes(null);
        Assert.Null(index.Probes);
        using var cache = new ChartReferenceGlyphCache(PaletteType.Day);
        var feature = new ReferenceFeature("LateralBeacon", [new PickAttribute { Code = "colour", RawValue = "3" }], S100GeometryType.Point);

        var colour = Assert.IsType<AttributeEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.Attribute, "colour"), feature));
        Assert.False(colour.HasValueSymbols);
        Assert.True(colour.HasValues);
        Assert.Contains(colour.Values, v => v.Title == "3 · Red");
        Assert.Contains(colour.Changes, l => l.Code == "LateralBeacon");

        var simplified = Assert.IsType<DisplaySettingEntryViewModel>(Entry(index, f, cache, Key(ReferenceKind.DisplaySetting, "SimplifiedSymbols")));
        Assert.False(simplified.HasBeforeAfter);
        Assert.Contains(simplified.Changes, l => l.Code == "LateralBeacon");

        using (var host = ViewHost.Show(new ReferenceEntryView { DataContext = colour }, 360, 2000))
        {
            host.Settle();
            Assert.True(host.IsShown("Reference.Entry.Values"));
            Assert.False(host.IsShown("Reference.Entry.ValueSymbols"));
        }

        using (var host = ViewHost.Show(new ReferenceEntryView { DataContext = simplified }, 360, 2000))
        {
            host.Settle();
            Assert.False(host.IsShown("Reference.Entry.BeforeAfter"));
            Assert.True(host.IsShown("Reference.Entry.Changes"));
        }

        // With probe results but no feature, an attribute lists its values alone too.
        var probed = (await f.Service.GetIndexAsync(S101, TestContext.Current.CancellationToken))!;
        var plain = Assert.IsType<AttributeEntryViewModel>(Entry(probed, f, cache, Key(ReferenceKind.Attribute, "colour")));
        Assert.False(plain.HasValueSymbols);
        Assert.True(plain.HasValues);
    }

    [Fact]
    public void Probe_parts_match_values_exactly_and_name_their_glyphs()
    {
        var input = new ProbeInput(ProbeInputKind.Attribute, "colour", ["3,4,3", "3", "4", null]);
        Assert.Equal(0, ProbeParts.ExactValue(input, "3, 4,3"));
        Assert.Equal(1, ProbeParts.ExactValue(input, "3"));
        Assert.Equal(3, ProbeParts.ExactValue(input, null));
        // An enumeration's code never stands for another: colour 5 isn't the probed 4.
        Assert.Equal(-1, ProbeParts.ExactValue(input, "5"));

        Assert.True(ProbeParts.IsDefault("symbol:QUESMRK1"));
        Assert.False(ProbeParts.IsDefault("symbol:BCNLAT21"));
        Assert.Equal(Key(ReferenceKind.Symbol, "BCNLAT21"), ProbeParts.GlyphOf("symbol:BCNLAT21", S101)!.Key);
        Assert.Equal(LeadGlyphKind.Area, ProbeParts.GlyphOf("colour:DEPVS", S101)!.Kind);
        Assert.Equal("DEPVS", ProbeParts.GlyphOf("colour:DEPVS", S101)!.AreaToken);
        Assert.Null(ProbeParts.GlyphOf("text:1", S101));
    }
}
