using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Portrayals.Themes;

/// <summary>
/// A non-invasive <see cref="IAssetSource"/> overlay that transforms any S-101
/// Portrayal Catalogue (2.0.0, 2.1.0, or future editions) into an IHO S-4 / INT 1
/// paper-chart portrayal without modifying the underlying upstream catalogue.
/// </summary>
/// <remarks>
/// <para>
/// Designed to accommodate future S-101 Portrayal Catalogue releases automatically:
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///       <c>colorProfile.xml</c> is patched non-destructively across Day, Dusk and
///       Night palettes; any new colour tokens introduced by a future S-101
///       edition are preserved verbatim.
///     </description>
///   </item>
///   <item>
///     <description>
///       Only four edition-stable conditional symbology procedures
///       (<c>SEABED01</c>, <c>DEPARE03</c>, <c>DEPCNT03</c>, <c>UDWHAZ05</c>)
///       are replaced; <c>main.lua</c> (including IHO S-4 B-562 hydrographic
///       italic typography and B-142 magenta regulatory annotations),
///       <c>LightAllAround.lua</c>, <c>QUALIN02.lua</c>,
///       <c>SeparationZoneOrLine.lua</c>,
///       <c>TrafficSeparationSchemeBoundary.lua</c> and <c>BuiltUpArea.lua</c>
///       receive guarded source patches that inherit all upstream improvements
///       and degrade safely if upstream structure changes. Every other feature
///       rule (210+) is inherited verbatim.
///     </description>
///   </item>
///   <item>
///     <description>
///       Light flares map to an INT 1 solid-magenta Bezier teardrop SVG,
///       submarine cable segments (<c>EMCBLSU1</c>) render as smooth magenta
///       sine waves, TSS direction arrows (<c>TSSLPT51</c>) use translucent
///       screened magenta, ECDIS-only cursor-pick indicator flags
///       (<c>INFORM01</c>, <c>CHINFO06</c>–<c>CHINFO11</c>) are suppressed, and
///       inherited SVGs and <c>LineStyles/*.xml</c> pens receive print-weight
///       stroke scaling (plus italic <c>skewX(-16)</c> on <c>SOUNDS*</c>,
///       <c>SOUNDG*</c> and <c>SAFCON*</c> numeral glyphs).
///     </description>
///   </item>
/// </list>
/// <para>
/// Because <see cref="PortrayalCatalogueProvider.ComputeContentHashAsync"/>
/// hashes the bytes read through <see cref="IAssetSource"/>, wrapping a catalogue
/// with this overlay produces a distinct deterministic SHA-256 content hash so
/// portrayal-instruction, pattern-clip and tile caches never collide with ECDIS.
/// </para>
/// </remarks>
public sealed class PaperChartPortrayalOverlay : IAssetSource
{
    private static readonly Assembly ResourceAssembly = typeof(PaperChartPortrayalOverlay).Assembly;
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";

    private const string EmptySvg =
        """<?xml version="1.0" encoding="UTF-8"?><svg xmlns="http://www.w3.org/2000/svg" width="0.1mm" height="0.1mm" viewBox="0 0 0.1 0.1"/>""";

    private static readonly byte[] EmptySvgBytes = Encoding.UTF8.GetBytes(EmptySvg);

    private static readonly FrozenDictionary<string, string> EmbeddedOverrides =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Rules/SEABED01.lua"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Rules.SEABED01.lua",
            ["Rules/DEPARE03.lua"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Rules.DEPARE03.lua",
            ["Rules/DEPCNT03.lua"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Rules.DEPCNT03.lua",
            ["Rules/UDWHAZ05.lua"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Rules.UDWHAZ05.lua",
            ["Symbols/LITDEF11.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.LITDEF11.svg",
            ["Symbols/LIGHTS11.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.LITDEF11.svg",
            ["Symbols/LIGHTS12.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.LITDEF11.svg",
            ["Symbols/LIGHTS13.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.LITDEF11.svg",
            ["Symbols/LIGHTS14.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.LITDEF11.svg",
            ["Symbols/EMCBLSU1.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.EMCBLSU1.svg",
            ["Symbols/TSSLPT51.svg"] = "EncDotNet.S100.Portrayals.Themes.PaperChart.Symbols.TSSLPT51.svg",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // ECDIS-only cursor-pick indicator flags ("click for info") do not appear on
    // traditional paper charts.
    private static readonly FrozenSet<string> SuppressedEcdisSymbols =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Symbols/INFORM01.svg",
            "Symbols/INFARE01.svg",
            "Symbols/INFARE51.svg",
            "Symbols/CHINFO06.svg",
            "Symbols/CHINFO07.svg",
            "Symbols/CHINFO08.svg",
            "Symbols/CHINFO09.svg",
            "Symbols/CHINFO10.svg",
            "Symbols/CHINFO11.svg",
        }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly IAssetSource _upstream;
    private readonly bool _ownsUpstream;

    private PaperChartPortrayalOverlay(IAssetSource upstream, bool ownsUpstream)
    {
        _upstream = upstream;
        _ownsUpstream = ownsUpstream;
    }

    /// <summary>
    /// Wraps <paramref name="upstream"/> (an S-101 Portrayal Catalogue asset
    /// source of any edition) with the IHO S-4 / INT 1 paper-chart overlay.
    /// </summary>
    /// <param name="upstream">The upstream S-101 portrayal catalogue source.</param>
    /// <param name="ownsUpstream">
    /// Whether disposing this overlay also disposes <paramref name="upstream"/>.
    /// Defaults to <see langword="true"/>.
    /// </param>
    /// <returns>An <see cref="IAssetSource"/> serving the paper-chart portrayal.</returns>
    public static PaperChartPortrayalOverlay Create(IAssetSource upstream, bool ownsUpstream = true)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        return new PaperChartPortrayalOverlay(upstream, ownsUpstream);
    }

    /// <inheritdoc />
    public async Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        var asset = await ReadAllBytesAsync(relativePath, cancellationToken).ConfigureAwait(false);
        return asset.AsStream();
    }

    /// <inheritdoc />
    public async Task<AssetBytes> ReadAllBytesAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        var normalized = NormalizePath(relativePath);

        // 1. Suppress ECDIS-only cursor-pick indicator flags.
        if (SuppressedEcdisSymbols.Contains(normalized))
            return new AssetBytes(EmptySvgBytes, relativePath);

        // 2. Serve embedded INT 1 rule/symbol overrides.
        if (EmbeddedOverrides.TryGetValue(normalized, out var resourceName))
            return new AssetBytes(ReadEmbeddedResource(resourceName), relativePath);

        // 3. Read upstream asset and apply non-destructive theme transforms where applicable.
        var upstreamBytes = await _upstream.ReadAllBytesAsync(relativePath, cancellationToken).ConfigureAwait(false);

        if (IsColorProfile(normalized))
        {
            var patched = PaperChartColorProfilePatcher.Patch(upstreamBytes.AsString());
            return new AssetBytes(patched, relativePath);
        }

        if (normalized.Equals("Rules/main.lua", StringComparison.OrdinalIgnoreCase))
        {
            var patched = PatchMainLua(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(patched), relativePath);
        }

        if (normalized.Equals("Rules/LightAllAround.lua", StringComparison.OrdinalIgnoreCase))
        {
            var patched = PatchLightAllAroundLua(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(patched), relativePath);
        }

        if (normalized.Equals("Rules/QUALIN02.lua", StringComparison.OrdinalIgnoreCase))
        {
            var patched = PatchQualin02Lua(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(patched), relativePath);
        }

        if (normalized.Equals("Rules/SeparationZoneOrLine.lua", StringComparison.OrdinalIgnoreCase))
        {
            var patched = PatchSeparationZoneOrLineLua(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(patched), relativePath);
        }

        if (normalized.Equals("Rules/TrafficSeparationSchemeBoundary.lua", StringComparison.OrdinalIgnoreCase))
        {
            var patched = PatchTrafficSeparationSchemeBoundaryLua(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(patched), relativePath);
        }

        if (normalized.Equals("Rules/BuiltUpArea.lua", StringComparison.OrdinalIgnoreCase))
        {
            var patched = PatchBuiltUpAreaLua(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(patched), relativePath);
        }

        if (IsInheritedLineStyle(normalized))
        {
            var transformed = TransformInheritedLineStyle(upstreamBytes.AsString());
            return new AssetBytes(Encoding.UTF8.GetBytes(transformed), relativePath);
        }

        if (IsInheritedSvg(normalized))
        {
            var fileName = Path.GetFileName(normalized);
            bool isHydrographicNumeral =
                fileName.StartsWith("SOUNDS", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("SOUNDG", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("SAFCON", StringComparison.OrdinalIgnoreCase);

            var transformed = TransformInheritedSvg(upstreamBytes.AsString(), italicize: isHydrographicNumeral);
            return new AssetBytes(Encoding.UTF8.GetBytes(transformed), relativePath);
        }

        return upstreamBytes;
    }

    /// <inheritdoc />
    public string? FindPathIgnoringCase(string relativePath) =>
        _upstream.FindPathIgnoringCase(relativePath);

    /// <inheritdoc />
    public bool IsDecrypted(string relativePath) =>
        _upstream.IsDecrypted(relativePath);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsUpstream)
            _upstream.Dispose();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() =>
        _ownsUpstream ? _upstream.DisposeAsync() : ValueTask.CompletedTask;

    private static string NormalizePath(string relativePath) =>
        relativePath.Replace('\\', '/').TrimStart('/');

    private static bool IsColorProfile(string normalizedPath) =>
        normalizedPath.StartsWith("ColorProfiles/", StringComparison.OrdinalIgnoreCase)
        && normalizedPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);

    private static bool IsInheritedLineStyle(string normalizedPath) =>
        normalizedPath.StartsWith("LineStyles/", StringComparison.OrdinalIgnoreCase)
        && normalizedPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);

    private static bool IsInheritedSvg(string normalizedPath) =>
        normalizedPath.StartsWith("Symbols/", StringComparison.OrdinalIgnoreCase)
        && normalizedPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    private static byte[] ReadEmbeddedResource(string resourceName)
    {
        using var stream = ResourceAssembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded paper-chart resource '{resourceName}'.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Ensures Paper Chart mode always draws traditional INT 1 buoy/beacon
    /// silhouettes and symbolised area boundaries even when the caller's
    /// <see cref="EncDotNet.S100.Pipelines.MarinerSettings"/> leave
    /// <c>PlainBoundaries</c> or <c>SimplifiedSymbols</c> enabled for ECDIS,
    /// and applies IHO S-4 B-562 hydrographic italic typography (plus S-4 B-142
    /// magenta ink for cautionary/regulatory/routing labels) while keeping land
    /// and fixed-structure names upright. Guarded so a future S-101 catalogue
    /// that renames parameters or hooks never fails.
    /// </summary>
    internal static string PatchMainLua(string source)
    {
        const string contextAnchor = "local contextParameters = portrayalContext.ContextParameters";
        const string contextInjection =
            contextAnchor + "\n" +
            "\tif contextParameters._underlyingTable then\n" +
            "\t\tif contextParameters._underlyingTable.SimplifiedSymbols ~= nil then\n" +
            "\t\t\tcontextParameters._underlyingTable.SimplifiedSymbols = false\n" +
            "\t\tend\n" +
            "\t\tif contextParameters._underlyingTable.PlainBoundaries ~= nil then\n" +
            "\t\t\tcontextParameters._underlyingTable.PlainBoundaries = false\n" +
            "\t\tend\n" +
            "\tend\n" +
            "\tlocal _pcItalicFeatures = {\n" +
            "\t\tSeaAreaNamedWaterArea = true, SeabedArea = true, DepthArea = true, DepthContour = true,\n" +
            "\t\tDredgedArea = true, SweptArea = true, UnsurveyedArea = true, Sandwave = true,\n" +
            "\t\tWeedKelp = true, Spring = true, WaterTurbulence = true,\n" +
            "\t\tTidalStreamPanelData = true, TidalStreamFloodEbb = true, CurrentNonGravitational = true,\n" +
            "\t\tCanal = true, River = true, Lake = true, DockArea = true, HarbourAreaAdministrative = true,\n" +
            "\t\tFairway = true, FairwaySystem = true, DeepWaterRoute = true,\n" +
            "\t\tDeepWaterRouteCenterline = true, DeepWaterRoutePart = true,\n" +
            "\t\tRecommendedTrack = true, RecommendedRouteCenterline = true, RecommendedTrafficLanePart = true,\n" +
            "\t\tTwoWayRoutePart = true, TrafficSeparationScheme = true, TrafficSeparationSchemeLanePart = true,\n" +
            "\t\tTrafficSeparationSchemeCrossing = true, TrafficSeparationSchemeRoundabout = true,\n" +
            "\t\tInshoreTrafficZone = true, PrecautionaryArea = true, CautionArea = true,\n" +
            "\t\tFerryRoute = true, SeaplaneLandingArea = true, NavigationLine = true,\n" +
            "\t\tArchipelagicSeaLane = true, ArchipelagicSeaLaneArea = true,\n" +
            "\t\tAnchorageArea = true, AnchorBerth = true,\n" +
            "\t\tRestrictedAreaNavigational = true, RestrictedAreaRegulatory = true,\n" +
            "\t\tMilitaryPracticeArea = true, CargoTranshipmentArea = true, MarineFarmCulture = true,\n" +
            "\t\tSpoilGround = true, DumpingGround = true,\n" +
            "\t\tSubmarinePipelineArea = true, SubmarineTransitLane = true,\n" +
            "\t\tCableArea = true, CableSubmarine = true, PipelineSubmarineOnLand = true,\n" +
            "\t\tPilotBoardingPlace = true, VesselTrafficServiceArea = true, RadioCallingInPoint = true,\n" +
            "\t\tProductionStorageArea = true, OffshoreProductionArea = true,\n" +
            "\t\tMooringWarpingFacility = true, Berth = true,\n" +
            "\t\tLightAllAround = true, LightSectored = true, LightDirectional = true,\n" +
            "\t\tLightFloat = true, LightVessel = true,\n" +
            "\t\tBuoyLateral = true, BuoyCardinal = true, BuoyIsolatedDanger = true,\n" +
            "\t\tBuoySafeWater = true, BuoySpecialPurposeGeneral = true,\n" +
            "\t\tBuoyEmergencyWreckMarking = true, BuoyInstallation = true,\n" +
            "\t\tWreck = true, Obstruction = true, UnderwaterAwashRock = true, FoulGround = true,\n" +
            "\t}\n" +
            "\tlocal _pcMagentaTextFeatures = {\n" +
            "\t\tAnchorageArea = true, AnchorBerth = true, CautionArea = true, PrecautionaryArea = true,\n" +
            "\t\tRestrictedAreaNavigational = true, RestrictedAreaRegulatory = true,\n" +
            "\t\tMilitaryPracticeArea = true, TrafficSeparationScheme = true,\n" +
            "\t\tTrafficSeparationSchemeLanePart = true, TrafficSeparationSchemeCrossing = true,\n" +
            "\t\tTrafficSeparationSchemeRoundabout = true, InshoreTrafficZone = true,\n" +
            "\t\tDeepWaterRoute = true, DeepWaterRouteCenterline = true, DeepWaterRoutePart = true,\n" +
            "\t\tTwoWayRoutePart = true, RecommendedTrack = true, RecommendedRouteCenterline = true,\n" +
            "\t\tRecommendedTrafficLanePart = true, PilotBoardingPlace = true,\n" +
            "\t\tVesselTrafficServiceArea = true, RadioCallingInPoint = true,\n" +
            "\t\tCableArea = true, CableSubmarine = true, PipelineSubmarineOnLand = true,\n" +
            "\t\tSubmarinePipelineArea = true, SubmarineTransitLane = true,\n" +
            "\t\tMarineFarmCulture = true, SpoilGround = true, DumpingGround = true,\n" +
            "\t\tFerryRoute = true, SeaplaneLandingArea = true, CargoTranshipmentArea = true,\n" +
            "\t\tProductionStorageArea = true, OffshoreProductionArea = true,\n" +
            "\t}";

        string patched = source;
        int contextIdx = patched.IndexOf(contextAnchor, StringComparison.Ordinal);
        if (contextIdx >= 0)
        {
            patched = string.Concat(patched.AsSpan(0, contextIdx), contextInjection, patched.AsSpan(contextIdx + contextAnchor.Length));
        }

        const string featurePortrayalAnchor = "local featurePortrayal = featurePortrayalItem:NewFeaturePortrayal()";
        const string featurePortrayalInjection =
            featurePortrayalAnchor + "\n" +
            "\t\tif _pcItalicFeatures[feature.Code] and featurePortrayal.AddTextInstruction then\n" +
            "\t\t\tlocal _pcOrigAddText = featurePortrayal.AddTextInstruction\n" +
            "\t\t\tlocal _pcIsMagenta = _pcMagentaTextFeatures[feature.Code]\n" +
            "\t\t\tfeaturePortrayal.AddTextInstruction = function(self, ...)\n" +
            "\t\t\t\tif _pcIsMagenta then\n" +
            "\t\t\t\t\tself:AddInstructions('FontSlant:Italics;FontColor:CHMGD')\n" +
            "\t\t\t\telse\n" +
            "\t\t\t\t\tself:AddInstructions('FontSlant:Italics')\n" +
            "\t\t\t\tend\n" +
            "\t\t\t\treturn _pcOrigAddText(self, ...)\n" +
            "\t\t\tend\n" +
            "\t\tend";

        int fpIdx = patched.IndexOf(featurePortrayalAnchor, StringComparison.Ordinal);
        if (fpIdx >= 0)
        {
            patched = string.Concat(patched.AsSpan(0, fpIdx), featurePortrayalInjection, patched.AsSpan(fpIdx + featurePortrayalAnchor.Length));
        }

        return patched;
    }

    /// <summary>
    /// Suppresses ECDIS's 360-degree major-light ring so major all-around lights
    /// fall through to the standard INT 1 teardrop light flare and description,
    /// while inheriting all upstream changes to <c>LightAllAround.lua</c>.
    /// </summary>
    internal static string PatchLightAllAroundLua(string source) =>
        source.Replace("elseif majorLight then", "elseif false and majorLight then", StringComparison.Ordinal);

    /// <summary>
    /// Refines shoreline stroke weights in <c>QUALIN02.lua</c> to crisp print
    /// weight and suppresses ECDIS's thick magenta radar-conspicuous coastline
    /// highlight, while preserving all upstream spatial-quality logic.
    /// </summary>
    internal static string PatchQualin02Lua(string source) =>
        source
            .Replace("SimpleLineStyle('solid',0.96,'CHMGF')", "SimpleLineStyle('solid',0.22,'CSTLN')", StringComparison.Ordinal)
            .Replace("SimpleLineStyle('solid',0.32,'CSTLN')", "SimpleLineStyle('solid',0.22,'CSTLN')", StringComparison.Ordinal);

    /// <summary>
    /// Renders TSS separation zones and lines in translucent screened INT 1
    /// magenta (IHO S-4 B-435 / INT 1 M12–M13) while inheriting all upstream
    /// alert and viewing-group logic.
    /// </summary>
    internal static string PatchSeparationZoneOrLineLua(string source) =>
        source
            .Replace("ColorFill:TRFCF,0.75", "ColorFill:TRFCD,0.68", StringComparison.Ordinal)
            .Replace("SimpleLineStyle('solid',1.92,'TRFCF')", "SimpleLineStyle('solid',1.20,'TRFCD')", StringComparison.Ordinal);

    /// <summary>
    /// Refines TSS outer boundary dashes to print-weight dashed magenta
    /// (INT 1 M15) while inheriting all upstream logic.
    /// </summary>
    internal static string PatchTrafficSeparationSchemeBoundaryLua(string source) =>
        source.Replace("SimpleLineStyle('dash',1.28,'TRFCD')", "SimpleLineStyle('dash',0.64,'TRFCD')", StringComparison.Ordinal);

    /// <summary>
    /// Refines built-up area borders to crisp INT 1 print weight (INT 1 D1)
    /// while inheriting all upstream urban-area and in-the-water logic.
    /// </summary>
    internal static string PatchBuiltUpAreaLua(string source) =>
        source.Replace("SimpleLineStyle('solid',0.32,'LANDF')", "SimpleLineStyle('solid',0.18,'LANDF')", StringComparison.Ordinal);

    /// <summary>
    /// Scales pen widths inside inherited S-100 <c>LineStyles/*.xml</c> assets
    /// to print-weight linework (matching <see cref="TransformInheritedSvg"/>),
    /// automatically refining maritime limits, anchorages, cables and pipelines
    /// across any S-101 catalogue edition.
    /// </summary>
    internal static string TransformInheritedLineStyle(string xmlText)
    {
        var doc = XDocument.Parse(xmlText);
        var root = doc.Root;
        if (root is null)
            return xmlText;

        bool changed = false;
        foreach (var pen in root.Descendants().Where(e => e.Name.LocalName.Equals("pen", StringComparison.OrdinalIgnoreCase)))
        {
            var widthAttr = pen.Attribute("width");
            if (widthAttr is not null && double.TryParse(widthAttr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            {
                widthAttr.Value = Math.Max(0.16, val * 0.72).ToString("0.###", CultureInfo.InvariantCulture);
                changed = true;
            }
        }

        return changed ? doc.ToString(SaveOptions.DisableFormatting) : xmlText;
    }

    internal static string TransformInheritedSvg(string svgText, bool italicize)
    {
        var doc = XDocument.Parse(svgText);
        var root = doc.Root;
        if (root is null)
            return svgText;

        double strokeFactor = italicize ? 0.82 : 0.72;
        foreach (var el in root.Descendants())
        {
            var sw = el.Attribute("stroke-width");
            if (sw is not null && double.TryParse(sw.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            {
                sw.Value = Math.Max(0.14, val * strokeFactor).ToString("0.###", CultureInfo.InvariantCulture);
            }
        }

        if (italicize)
        {
            var drawable = root.Elements()
                .Where(e =>
                    e.Name.LocalName is not ("title" or "desc" or "metadata" or "defs")
                    && !(e.Attribute("class")?.Value.Contains("layout", StringComparison.OrdinalIgnoreCase) ?? false))
                .ToList();

            if (drawable.Count > 0)
            {
                var group = new XElement(SvgNs + "g", new XAttribute("transform", "skewX(-16)"));
                foreach (var el in drawable)
                {
                    el.Remove();
                    group.Add(el);
                }

                root.Add(group);
            }
        }

        return doc.ToString(SaveOptions.DisableFormatting);
    }
}
