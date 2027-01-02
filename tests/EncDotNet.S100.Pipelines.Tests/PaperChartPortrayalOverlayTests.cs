using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Portrayals.Themes;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Verifies <see cref="PaperChartPortrayalOverlay"/> and <see cref="ChartThemeOverlay"/>
/// across every bundled S-101 Portrayal Catalogue edition (2.0.0 and 2.1.0), plus
/// forward-compatibility with synthetic future S-101 additions.
/// </summary>
public sealed class PaperChartPortrayalOverlayTests
{
    [Theory]
    [InlineData("ecdis", ChartTheme.Ecdis)]
    [InlineData("ECDIS", ChartTheme.Ecdis)]
    [InlineData("paper", ChartTheme.PaperChart)]
    [InlineData("paper-chart", ChartTheme.PaperChart)]
    [InlineData("PaperChart", ChartTheme.PaperChart)]
    public void TryParse_AcceptsKnownTokens(string input, ChartTheme expected)
    {
        Assert.True(ChartThemeOverlay.TryParse(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    public void TryParse_RejectsInvalidTokens(string? input)
    {
        Assert.False(ChartThemeOverlay.TryParse(input, out _));
    }

    [Theory]
    [InlineData("S-101", true)]
    [InlineData("S101", true)]
    [InlineData("s-101", true)]
    [InlineData("S-102", false)]
    [InlineData("S-411", false)]
    public void SupportsTheme_IdentifiesS101(string spec, bool expected)
    {
        Assert.Equal(expected, ChartThemeOverlay.SupportsTheme(spec));
    }

    [Fact]
    public async Task Overlay_LoadsCleanlyOverEveryBundledS101Edition_WithDistinctContentHash()
    {
        var ct = TestContext.Current.CancellationToken;
        var versions = Specification.GetCatalogueVersions("S-101");
        Assert.NotEmpty(versions);
        Assert.Contains(versions, v => v.ToString() == "2.0.0");
        Assert.Contains(versions, v => v.ToString() == "2.1.0");

        foreach (var version in versions)
        {
            using var upstreamManager = new PortrayalCatalogueManager();
            upstreamManager.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101", version));

            using var overlayManager = new PortrayalCatalogueManager();
            overlayManager.SetSource("S-101", PaperChartPortrayalOverlay.Create(
                Specification.CreatePortrayalCatalogueSource("S-101", version)));

            var specRef = new SpecRef("S-101", default);
            var upstreamHash = await upstreamManager.GetCatalogueHashAsync(specRef, ct);
            var overlayHash = await overlayManager.GetCatalogueHashAsync(specRef, ct);

            Assert.NotNull(upstreamHash);
            Assert.NotNull(overlayHash);
            Assert.NotEqual(upstreamHash, overlayHash);

            using var overlay = PaperChartPortrayalOverlay.Create(
                Specification.CreatePortrayalCatalogueSource("S-101", version));
            var catalogue = new VectorPortrayalCatalogue(overlayManager.GetProvider("S-101"), "S-101");

            // Day, Dusk and Night palettes must all resolve and stay distinct.
            await catalogue.SwitchPaletteAsync(PaletteType.Day, ct);
            var dayWater = catalogue.ActivePalette.Resolve("DEPDW");
            var dayLand = catalogue.ActivePalette.Resolve("LANDA");
            Assert.Equal("#FFFFFF", dayWater);
            Assert.Equal("#F2E8C0", dayLand);

            await catalogue.SwitchPaletteAsync(PaletteType.Dusk, ct);
            var duskWater = catalogue.ActivePalette.Resolve("DEPDW");
            Assert.NotEqual(dayWater, duskWater);

            await catalogue.SwitchPaletteAsync(PaletteType.Night, ct);
            var nightWater = catalogue.ActivePalette.Resolve("DEPDW");
            Assert.NotEqual(dayWater, nightWater);
            Assert.NotEqual(duskWater, nightWater);

            // Surgical Lua patches must apply cleanly on every bundled edition.
            var mainLua = (await overlay.ReadAllBytesAsync("Rules/main.lua", ct)).AsString();
            Assert.Contains("SimplifiedSymbols = false", mainLua, StringComparison.Ordinal);
            Assert.Contains("PlainBoundaries = false", mainLua, StringComparison.Ordinal);
            Assert.Contains("_pcItalicFeatures", mainLua, StringComparison.Ordinal);
            Assert.Contains("FontSlant:Italics", mainLua, StringComparison.Ordinal);

            var lightLua = (await overlay.ReadAllBytesAsync("Rules/LightAllAround.lua", ct)).AsString();
            Assert.Contains("elseif false and majorLight then", lightLua, StringComparison.Ordinal);

            var lightSectoredLua = (await overlay.ReadAllBytesAsync("Rules/LightSectored.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('dash',0.18,'CHBLK')", lightSectoredLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('dash',0.32,'CHBLK')", lightSectoredLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('solid',1.28,'CHBLK')", lightSectoredLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('solid',1.28,'OUTLW')", lightSectoredLua, StringComparison.Ordinal);
            Assert.Contains("SimpleLineStyle('solid',0.48,sectorColourToken)", lightSectoredLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('solid',0.64,sectorColourToken)", lightSectoredLua, StringComparison.Ordinal);

            var qualinLua = (await overlay.ReadAllBytesAsync("Rules/QUALIN02.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('solid',0.22,'CSTLN')", qualinLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('solid',0.96,'CHMGF')", qualinLua, StringComparison.Ordinal);

            var slconsLua = (await overlay.ReadAllBytesAsync("Rules/SLCONS04.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('solid',0.56,'CSTLN')", slconsLua, StringComparison.Ordinal);
            Assert.Contains("SimpleLineStyle('solid',0.32,'CSTLN')", slconsLua, StringComparison.Ordinal);
            Assert.Contains("SimpleLineStyle('dash',0.26,'CSTLN')", slconsLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('solid',1.28,'CSTLN')", slconsLua, StringComparison.Ordinal);

            var sepZoneLua = (await overlay.ReadAllBytesAsync("Rules/SeparationZoneOrLine.lua", ct)).AsString();
            Assert.Contains("ColorFill:TRFCD,0.68", sepZoneLua, StringComparison.Ordinal);
            Assert.Contains("SimpleLineStyle('solid',1.20,'TRFCD')", sepZoneLua, StringComparison.Ordinal);

            var tssBoundaryLua = (await overlay.ReadAllBytesAsync("Rules/TrafficSeparationSchemeBoundary.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('dash',0.64,'TRFCD')", tssBoundaryLua, StringComparison.Ordinal);

            var builtUpLua = (await overlay.ReadAllBytesAsync("Rules/BuiltUpArea.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('solid',0.18,'LANDF')", builtUpLua, StringComparison.Ordinal);

            var anchorageLua = (await overlay.ReadAllBytesAsync("Rules/AnchorageArea.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('dash',0.32,'CHMGD')", anchorageLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('dash',0.64,'CHMGF')", anchorageLua, StringComparison.Ordinal);

            var cautionLua = (await overlay.ReadAllBytesAsync("Rules/CautionArea.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('dash',0.32,'TRFCD')", cautionLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('dash',0.64,'TRFCD')", cautionLua, StringComparison.Ordinal);

            var resareLua = (await overlay.ReadAllBytesAsync("Rules/RESARE04.lua", ct)).AsString();
            Assert.Contains("SimpleLineStyle('dash',0.32,'CHMGD')", resareLua, StringComparison.Ordinal);
            Assert.DoesNotContain("SimpleLineStyle('dash',0.64,'CHMGD')", resareLua, StringComparison.Ordinal);

            // INT 1 wavy cable, beaded submarine pipelines, translucent TSS arrow SVGs,
            // fractional sounding subscripts and LineStyle / AreaFill transforms.
            var cableSvg = (await overlay.ReadAllBytesAsync("Symbols/EMCBLSU1.svg", ct)).AsString();
            Assert.Contains(" C ", cableSvg, StringComparison.Ordinal);

            var oilPipeStyle = (await overlay.ReadAllBytesAsync("LineStyles/PIPSOL05.xml", ct)).AsString();
            Assert.Contains("<intervalLength>6.8</intervalLength>", oilPipeStyle, StringComparison.Ordinal);
            Assert.Contains("width=\"0.22\"", oilPipeStyle, StringComparison.Ordinal);
            Assert.Contains("<position>5.2</position>", oilPipeStyle, StringComparison.Ordinal);

            var waterPipeStyle = (await overlay.ReadAllBytesAsync("LineStyles/PIPSOL06.xml", ct)).AsString();
            Assert.Contains("<intervalLength>6.8</intervalLength>", waterPipeStyle, StringComparison.Ordinal);
            Assert.Contains("width=\"0.22\"", waterPipeStyle, StringComparison.Ordinal);

            var oilPipeDotSvg = (await overlay.ReadAllBytesAsync("Symbols/EMPIPSL1.svg", ct)).AsString();
            Assert.Contains("class=\"fCHMGD\"", oilPipeDotSvg, StringComparison.Ordinal);

            var waterPipeDotSvg = (await overlay.ReadAllBytesAsync("Symbols/EMPIPSL2.svg", ct)).AsString();
            Assert.Contains("class=\"fCHGRD\"", waterPipeDotSvg, StringComparison.Ordinal);

            var pipeAreaSvg = (await overlay.ReadAllBytesAsync("Symbols/EMPIPAR1.svg", ct)).AsString();
            Assert.Contains("class=\"fCHMGD\"", pipeAreaSvg, StringComparison.Ordinal);

            var tssArrowSvg = (await overlay.ReadAllBytesAsync("Symbols/TSSLPT51.svg", ct)).AsString();
            Assert.Contains("fill-opacity=\"0.35\"", tssArrowSvg, StringComparison.Ordinal);

            var resareLineStyle = (await overlay.ReadAllBytesAsync("LineStyles/RESARE51.xml", ct)).AsString();
            Assert.DoesNotContain("width=\"0.64\"", resareLineStyle, StringComparison.Ordinal);
            Assert.Contains("width=\"0.461\"", resareLineStyle, StringComparison.Ordinal);

            // Symbol-only AreaFill passes through with valid tiling metadata intact.
            var drgareFill = (await overlay.ReadAllBytesAsync("AreaFills/DRGARE01.xml", ct)).AsString();
            Assert.Contains("DRGARE01P", drgareFill, StringComparison.Ordinal);

            // Whole-metre soundings italicize; fractional tenths also scale as INT 1 subscripts;
            // circular low-accuracy sounding rings stay round (no skewX).
            var wholeSoundingSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDS05.svg", ct)).AsString();
            Assert.Contains("skewX(-16)", wholeSoundingSvg, StringComparison.Ordinal);
            Assert.DoesNotContain("scale(0.74)", wholeSoundingSvg, StringComparison.Ordinal);

            var fracSoundingSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDS55.svg", ct)).AsString();
            Assert.Contains("translate(0.12,0.22) skewX(-16) scale(0.74)", fracSoundingSvg, StringComparison.Ordinal);

            var deepFracSoundingSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDG55.svg", ct)).AsString();
            Assert.Contains("translate(0.12,0.22) skewX(-16) scale(0.74)", deepFracSoundingSvg, StringComparison.Ordinal);

            var lowAccRingSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDSC2.svg", ct)).AsString();
            Assert.DoesNotContain("skewX", lowAccRingSvg, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Overlay_PreservesUnknownFutureColorTokens_AndTransformsSvgs()
    {
        const string syntheticColorProfile = """
            <?xml version="1.0" encoding="UTF-8"?>
            <cp:colorProfile xmlns:cp="http://www.iho.int/S100ColorProfile/5.1">
              <palette name="Day">
                <item token="DEPDW"><srgb><red>201</red><green>237</green><blue>255</blue></srgb></item>
                <item token="FUTURE99"><srgb><red>12</red><green>34</green><blue>56</blue></srgb></item>
              </palette>
            </cp:colorProfile>
            """;

        const string syntheticSoundingSvg = """
            <?xml version="1.0" encoding="UTF-8"?>
            <svg xmlns="http://www.w3.org/2000/svg" width="2mm" height="3mm" viewBox="0 0 2 3">
              <path d="M 0,0 L 1,1" class="sl f0 sSNDG2" stroke-width="0.32" />
            </svg>
            """;

        const string syntheticBuoySvg = """
            <?xml version="1.0" encoding="UTF-8"?>
            <svg xmlns="http://www.w3.org/2000/svg" width="4mm" height="4mm" viewBox="0 0 4 4">
              <path d="M 0,0 L 2,2" class="sl f0 sCHBLK" stroke-width="0.64" />
            </svg>
            """;

        const string syntheticLineStyle = """
            <?xml version="1.0" encoding="utf-8"?>
            <ls:lineStyle xmlns:ls="http://www.iho.int/S100LineStyle/5.2">
              <intervalLength>10</intervalLength>
              <pen width="0.64"><color>CHMGD</color></pen>
            </ls:lineStyle>
            """;

        const string syntheticHatchAreaFill = """
            <?xml version="1.0" encoding="utf-8"?>
            <af:hatchFill xmlns:af="http://www.iho.int/S100AreaFill/5.2">
              <hatch>
                <lineStyle>
                  <pen width="0.64"><color>CHGRD</color></pen>
                </lineStyle>
              </hatch>
            </af:hatchFill>
            """;

        const string syntheticFractionalSoundingSvg = """
            <?xml version="1.0" encoding="UTF-8"?>
            <svg xmlns="http://www.w3.org/2000/svg" width="2.07mm" height="2.82mm" viewBox="-0.16 -0.16 2.07 2.82">
              <path d="M 1.75,0 L 0.5,0 L 0.5,2.5" class="sl f0 sSNDG2" stroke-width="0.32" />
            </svg>
            """;

        const string syntheticSoundingRingSvg = """
            <?xml version="1.0" encoding="UTF-8"?>
            <svg xmlns="http://www.w3.org/2000/svg" width="8.86mm" height="8.86mm" viewBox="-4.43 -4.43 8.86 8.86">
              <circle class="f0 sSNDG1" stroke-width="0.32" cx="0" cy="0" r="4.27"/>
            </svg>
            """;

        using var upstream = new DictionaryAssetSource(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ColorProfiles/colorProfile.xml"] = syntheticColorProfile,
            ["Symbols/SOUNDS01.svg"] = syntheticSoundingSvg,
            ["Symbols/SOUNDS55.svg"] = syntheticFractionalSoundingSvg,
            ["Symbols/SOUNDSC2.svg"] = syntheticSoundingRingSvg,
            ["Symbols/NEWBUOY99.svg"] = syntheticBuoySvg,
            ["Symbols/INFORM01.svg"] = syntheticBuoySvg,
            ["Symbols/LIGHTS11.svg"] = syntheticBuoySvg,
            ["LineStyles/FUTURE99.xml"] = syntheticLineStyle,
            ["AreaFills/FUTURE_HATCH.xml"] = syntheticHatchAreaFill,
            ["Rules/LightSectored.lua"] = "-- future edition without legacy SimpleLineStyle anchors\nfunction LightSectored() return 27070 end",
            ["Rules/FutureFeature.lua"] = "function FutureFeature() return 1 end",
        });

        var ct = TestContext.Current.CancellationToken;
        using var overlay = PaperChartPortrayalOverlay.Create(upstream);

        // Color profile patches known tokens while preserving unknown future tokens verbatim.
        await using (var cpStream = await overlay.OpenAsync("ColorProfiles/colorProfile.xml", ct))
        {
            var palette = ColorProfileReader.Read(cpStream, "Day");
            Assert.Equal("#FFFFFF", palette.Resolve("DEPDW"));
            Assert.Equal("#0C2238", palette.Resolve("FUTURE99"));
        }

        // Soundings get italic skew + refined stroke width; fractional tenths also scale as subscripts;
        // circular low-accuracy rings stay round.
        var soundingSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDS01.svg", ct)).AsString();
        Assert.Contains("skewX(-16)", soundingSvg, StringComparison.Ordinal);
        Assert.DoesNotContain("scale(0.74)", soundingSvg, StringComparison.Ordinal);
        Assert.DoesNotContain("stroke-width=\"0.32\"", soundingSvg, StringComparison.Ordinal);

        var fracSoundingSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDS55.svg", ct)).AsString();
        Assert.Contains("translate(0.12,0.22) skewX(-16) scale(0.74)", fracSoundingSvg, StringComparison.Ordinal);
        Assert.Contains("stroke-width=\"0.275\"", fracSoundingSvg, StringComparison.Ordinal);

        var ringSvg = (await overlay.ReadAllBytesAsync("Symbols/SOUNDSC2.svg", ct)).AsString();
        Assert.DoesNotContain("skewX", ringSvg, StringComparison.Ordinal);
        Assert.Contains("stroke-width=\"0.23\"", ringSvg, StringComparison.Ordinal);

        // Unknown future SVGs are inherited with print-weight strokes and no italic skew.
        var buoySvg = (await overlay.ReadAllBytesAsync("Symbols/NEWBUOY99.svg", ct)).AsString();
        Assert.DoesNotContain("skewX", buoySvg, StringComparison.Ordinal);
        Assert.DoesNotContain("stroke-width=\"0.64\"", buoySvg, StringComparison.Ordinal);

        // ECDIS pick-report icon is suppressed.
        var informSvg = (await overlay.ReadAllBytesAsync("Symbols/INFORM01.svg", ct)).AsString();
        Assert.DoesNotContain("<path", informSvg, StringComparison.Ordinal);

        // Light flare maps to INT 1 solid-magenta teardrop.
        var flareSvg = (await overlay.ReadAllBytesAsync("Symbols/LIGHTS11.svg", ct)).AsString();
        Assert.Contains("fCHMGD", flareSvg, StringComparison.Ordinal);

        // Unknown future line styles and pen-based area fills receive print-weight pen scaling.
        var futureLineStyle = (await overlay.ReadAllBytesAsync("LineStyles/FUTURE99.xml", ct)).AsString();
        Assert.Contains("width=\"0.461\"", futureLineStyle, StringComparison.Ordinal);

        var futureAreaFill = (await overlay.ReadAllBytesAsync("AreaFills/FUTURE_HATCH.xml", ct)).AsString();
        Assert.Contains("width=\"0.461\"", futureAreaFill, StringComparison.Ordinal);

        // Guarded Lua patch degrades safely when upstream structure changes.
        var futureLightSectored = (await overlay.ReadAllBytesAsync("Rules/LightSectored.lua", ct)).AsString();
        Assert.Equal("-- future edition without legacy SimpleLineStyle anchors\nfunction LightSectored() return 27070 end", futureLightSectored);

        // Unknown future feature rules pass through untouched.
        var futureRule = (await overlay.ReadAllBytesAsync("Rules/FutureFeature.lua", ct)).AsString();
        Assert.Equal("function FutureFeature() return 1 end", futureRule);
    }

    [Fact]
    public async Task PaperChart_Portrayal_AppliesHydrographicItalics_MagentaRegulatoryLabels_AndContourKnockouts()
    {
        var ct = TestContext.Current.CancellationToken;
        var fixture = FindDataset("S57", "US5MA1BO", "US5MA1BO.000");
        Assert.SkipUnless(fixture is not null, "S-57 fixture US5MA1BO.000 not present.");

        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        using var portrayals = new PortrayalCatalogueManager();
        foreach (var spec in Specification.AvailableSpecs)
        {
            if (Specification.HasPortrayalCatalogue(spec))
            {
                var source = Specification.CreatePortrayalCatalogueSource(spec);
                if (ChartThemeOverlay.SupportsTheme(spec))
                    source = ChartThemeOverlay.Apply(source, ChartTheme.PaperChart);
                portrayals.SetSource(spec, source);
            }
        }

        var factory = new DatasetPipelineFactory(
            portrayals,
            TestLuaEngine.Create(),
            new ProjNetCrsTransformFactory(),
            features,
            new DisplayPlaneAuthorityProvider());

        var processor = factory.CreateProcessor(fixture);
        VectorPortrayalResult portrayed;
        try
        {
            var vector = Assert.IsAssignableFrom<IVectorPortrayalSource>(processor);
            portrayed = await vector.BuildVectorPortrayalAsync(new RenderContext { Palette = PaletteType.Day }, ct);
        }
        finally
        {
            (processor as IDisposable)?.Dispose();
        }

        var texts = portrayed.SubLayers.SelectMany(l => l.Instructions).OfType<TextInstruction>().ToList();

        // IHO S-4 B-562: water area & seabed labels are italic in dark ink.
        var waterName = texts.FirstOrDefault(t => t.Text.Contains("North Atlantic Ocean", StringComparison.Ordinal));
        Assert.NotNull(waterName);
        Assert.Equal(TextFontSlant.Italics, waterName.FontSlant);
        Assert.Equal("CHBLK", waterName.FontColor);

        var seabedLabel = texts.FirstOrDefault(t => t.Text == "S");
        Assert.NotNull(seabedLabel);
        Assert.Equal(TextFontSlant.Italics, seabedLabel.FontSlant);

        // IHO S-4 B-142 + B-562: anchorage/regulatory labels (vg 26220) are italic in magenta ink.
        var anchorageLabel = texts.FirstOrDefault(t =>
            t.Text.Contains("Anchorage", StringComparison.Ordinal)
            && t.AdditionalViewingGroups.Contains(26220));
        Assert.NotNull(anchorageLabel);
        Assert.Equal(TextFontSlant.Italics, anchorageLabel.FontSlant);
        Assert.Equal("CHMGD", anchorageLabel.FontColor);

        // IHO S-4 B-562: land names stay upright in dark ink.
        var landName = texts.FirstOrDefault(t => t.Text.Contains("Tuckernuck Island", StringComparison.Ordinal));
        Assert.NotNull(landName);
        Assert.Equal(TextFontSlant.Upright, landName.FontSlant);
        Assert.Equal("CHBLK", landName.FontColor);

        // #2309: merged depth contour labels set KnockoutLine so the contour breaks cleanly behind digits.
        Assert.Contains(texts, t => t.KnockoutLine && t.FontColor == "DEPCN");
    }

    [Fact]
    public async Task PaperChart_Portrayal_AppliesInt1LightSectorArcAndLegWeights()
    {
        var ct = TestContext.Current.CancellationToken;
        var fixture = FindDataset("S101", "S-101", "DATASET_FILES", "101AA00DS0019.000");
        Assert.SkipUnless(fixture is not null, "S-101 fixture 101AA00DS0019.000 not present.");

        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        using var portrayals = new PortrayalCatalogueManager();
        foreach (var spec in Specification.AvailableSpecs)
        {
            if (Specification.HasPortrayalCatalogue(spec))
            {
                var source = Specification.CreatePortrayalCatalogueSource(spec);
                if (ChartThemeOverlay.SupportsTheme(spec))
                    source = ChartThemeOverlay.Apply(source, ChartTheme.PaperChart);
                portrayals.SetSource(spec, source);
            }
        }

        var factory = new DatasetPipelineFactory(
            portrayals,
            TestLuaEngine.Create(),
            new ProjNetCrsTransformFactory(),
            features,
            new DisplayPlaneAuthorityProvider());

        var processor = factory.CreateProcessor(fixture);
        VectorPortrayalResult portrayed;
        try
        {
            var vector = Assert.IsAssignableFrom<IVectorPortrayalSource>(processor);
            portrayed = await vector.BuildVectorPortrayalAsync(new RenderContext { Palette = PaletteType.Day }, ct);
        }
        finally
        {
            (processor as IDisposable)?.Dispose();
        }

        var sectorLines = portrayed.SubLayers
            .SelectMany(l => l.Instructions)
            .OfType<LineInstruction>()
            .Where(l => l.ViewingGroup == 27070)
            .ToList();

        Assert.NotEmpty(sectorLines);
        Assert.Contains(sectorLines, l => l.LineColor == "CHBLK" && Math.Abs(l.LineWidth - 0.18) < 0.001);
        Assert.Contains(sectorLines, l => l.LineColor == "CHBLK" && Math.Abs(l.LineWidth - 0.72) < 0.001);
        Assert.Contains(sectorLines, l => l.LineColor is "LITRD" or "LITGN" or "LITYW" && Math.Abs(l.LineWidth - 0.48) < 0.001);
        Assert.DoesNotContain(sectorLines, l => Math.Abs(l.LineWidth - 1.28) < 0.001);
    }

    private static string? FindDataset(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, "tests", "datasets", .. relativeSegments]);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }

    [Fact]
    public async Task CatalogueEditions_SetTheme_UpdatesOlderBundledS101Slots()
    {
        var ct = TestContext.Current.CancellationToken;
        var versions = Specification.GetCatalogueVersions("S-101");
        Assert.SkipUnless(versions.Count > 1, "Requires at least two bundled S-101 editions.");

        var olderVersion = versions[0];
        var olderSlot = new SpecRef("S-101", olderVersion);

        using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        using var portrayals = new PortrayalCatalogueManager();
        var editions = new CatalogueEditions(features, portrayals);

        var ecdisHash = await portrayals.GetCatalogueHashAsync(olderSlot, ct);
        editions.SetTheme(ChartTheme.PaperChart);
        var paperHash = await portrayals.GetCatalogueHashAsync(olderSlot, ct);

        Assert.NotNull(ecdisHash);
        Assert.NotNull(paperHash);
        Assert.NotEqual(ecdisHash, paperHash);

        editions.SetTheme(ChartTheme.Ecdis);
        var restoredHash = await portrayals.GetCatalogueHashAsync(olderSlot, ct);
        Assert.Equal(ecdisHash, restoredHash);
    }

    private sealed class DictionaryAssetSource(IReadOnlyDictionary<string, string> files) : IAssetSource
    {
        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
        {
            if (!files.TryGetValue(relativePath, out var content))
                throw new FileNotFoundException(relativePath);
            return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(content)));
        }

        public void Dispose()
        {
        }
    }
}
