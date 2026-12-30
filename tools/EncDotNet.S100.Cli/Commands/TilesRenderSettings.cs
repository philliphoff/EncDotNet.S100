using System.ComponentModel;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Cli.Infrastructure.Tiles;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Rendering.Scene;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// The inputs and display options shared by the commands that render tiles
/// from datasets: <c>tiles export</c> and <c>tiles serve</c>. The input grammar
/// matches <c>s100 render</c> — one dataset, several <c>--layer</c> datasets, or
/// an exchange set — plus, as <c>s100 mcp serve</c> takes it, a plain folder of
/// datasets (searched recursively) or an S-57 exchange set (<c>CATALOG.031</c>).
/// </summary>
internal abstract class TilesRenderSettings : ProtectedDataSettings, IDebugSettings
{
    [CommandArgument(0, "[input]")]
    [Description("The dataset to tile, an exchange set (a directory containing a CATALOG.XML, a CATALOG.XML, or an exchange-set .zip), or a folder of datasets, searched recursively (an S-57 ENC_ROOT with a CATALOG.031 is read this way). tiles serve also takes a built tile set: a {z}/{x}/{y} directory, a .pmtiles archive, a .mbtiles database or a .gpkg GeoPackage. Omit when using --layer or --exchange-set.")]
    public string? Input { get => _input; init => _input = value; }

    private string? _input;

    [CommandOption("--layer <PATH>")]
    [Description("Add a dataset as a composite layer (repeatable). The S-98 authority orders layers by display plane, so --layer order is only a within-plane tiebreak.")]
    public string[] Layers { get => _layers; init => _layers = value; }

    private string[] _layers = [];
    private bool _layerListsRead;

    [CommandOption(LayerListFile.Template)]
    [Description(LayerListFile.Description)]
    public string[] LayersFrom { get; init; } = [];

    [CommandOption("--exchange-set|--from <PATH>")]
    [Description("Tile every discoverable dataset in an exchange set: a directory containing a CATALOG.XML, a CATALOG.XML file, or a .zip archive whose root holds one; an S-57 exchange set (a directory containing a CATALOG.031, or the CATALOG.031) is read as a folder of datasets. Applies no S-101 updates from an S-100 exchange set; unsupported datasets, and data-protected ones no permit opens (--hardware-id-file), are skipped with a warning. Mutually exclusive with --layer.")]
    public string? ExchangeSet { get; init; }

    [CommandOption("--only <SPECS>")]
    [Description("Exchange-set and folder forms only: restrict tiling to a comma-separated list of product specifications (e.g. --only S101,S102).")]
    public string? Only { get; init; }

    [CommandOption("--min-zoom <ZOOM>")]
    [Description("Lowest zoom level (0-24). Default: derived from the datasets' minimum display scale, or from their extent.")]
    public int? MinZoom { get; init; }

    [CommandOption("--max-zoom <ZOOM>")]
    [Description("Highest zoom level (0-24). Default: one level past the datasets' finest compilation scale, or six levels past the minimum zoom, capped at 18.")]
    public int? MaxZoom { get; init; }

    [CommandOption("--bbox <BBOX>")]
    [Description("Limit the tiles to a WGS-84 bounding box 'minLon,minLat,maxLon,maxLat' (e.g. --bbox -1.5,50.0,-1.0,50.5). Default: the union extent of the datasets.")]
    public string? BoundingBox { get; init; }

    [CommandOption("--tile-size <PIXELS>")]
    [Description("Tile image size: 256 (default) or 512. 512 renders the same 256-pixel grid at twice the pixel density (\"@2x\" tiles for high-DPI screens); use tileSize 256 for the source in the web map.")]
    [DefaultValue(256)]
    public int TileSize { get; init; } = 256;

    [CommandOption("--format <FORMAT>")]
    [Description("Tile encoding: png (default), jpeg (jpg), or webp. jpeg has no transparency, so set --background.")]
    [DefaultValue("png")]
    public string Format { get; init; } = "png";

    [CommandOption("--quality <QUALITY>")]
    [Description("Encoder quality (1-100) for jpeg and webp. Ignored for png. Default 90.")]
    [DefaultValue(90)]
    public int Quality { get; init; } = 90;

    [CommandOption("--palette <PALETTE>")]
    [Description("Colour palette: day, dusk, or night (default day).")]
    [DefaultValue("day")]
    public string Palette { get; init; } = "day";

    [CommandOption("--national-language <CODE>")]
    [Description("The ISO 639-2 language (e.g. fra) to prefer for chart text such as feature names, where the product's portrayal supports it (S-101, S-131). Features without a name in that language use their default name. Default: the catalogue's default (eng).")]
    public string? NationalLanguage { get; init; }

    [CommandOption("--symbol-scale <FACTOR>")]
    [Description("Multiplies the size of point symbols, soundings included (default 1.0).")]
    [DefaultValue(1.0)]
    public double SymbolScale { get; init; } = 1.0;

    [CommandOption("--text-scale <FACTOR>")]
    [Description("Multiplies the size of text labels (default 1.0).")]
    [DefaultValue(1.0)]
    public double TextScale { get; init; } = 1.0;

    [CommandOption("--time-step <INDEX>")]
    [Description("Zero-based time-step index for time-series datasets (S-104/S-111). Default 0. One tile set holds one time step.")]
    [DefaultValue(0)]
    public int TimeStep { get; init; }

    [CommandOption("--background <COLOR>")]
    [Description("Tile background as a hex string (e.g. #FFFFFF or #80FFFFFF). Default transparent, so the tiles overlay a basemap.")]
    public string? Background { get; init; }

    [CommandOption("--no-text")]
    [Description("Suppress text/label drawing instructions. Equivalent to --hide text.")]
    [DefaultValue(false)]
    public bool NoText { get; init; }

    [CommandOption("--hide <CATEGORIES>")]
    [Description("Comma-separated list of drawing-instruction categories to suppress: text, points, lines, areas. Combines additively with --no-text.")]
    public string? Hide { get; init; }

    [CommandOption("--basemap <MODE>")]
    [Description("Draw a basemap beneath the chart data: none (default) or offline (the bundled Natural Earth 1:10m land layer, public domain).")]
    [DefaultValue("none")]
    public string Basemap { get; init; } = "none";

    [CommandOption(LuaEngineOption.Template)]
    [Description(LuaEngineOption.Description)]
    [DefaultValue(LuaEngineOption.Default)]
    public string LuaEngine { get; init; } = LuaEngineOption.Default;

    [CommandOption(CatalogueVersionOption.Template)]
    [Description(CatalogueVersionOption.Description)]
    [DefaultValue(CatalogueVersionOption.Default)]
    public string CatalogueVersion { get; init; } = CatalogueVersionOption.Default;

    [CommandOption(ChartThemeOption.Template)]
    [Description(ChartThemeOption.Description)]
    [DefaultValue(ChartThemeOption.Default)]
    public string ChartTheme { get; init; } = ChartThemeOption.Default;

    [CommandOption("--display-mode <MODE>")]
    [Description("Select the S-411 sea-ice portrayal display mode (S-411 only): ice-concentration (default), ice-sod or ice-navigational (PROVISIONAL preview, not a POLARIS/RIO computation).")]
    public string? DisplayMode { get; init; }

    [CommandOption("--display-category <CATEGORY>")]
    [Description("Mariner setting: the ECDIS display category, display-base, standard, other-information or all. Default: every viewing group (all) but those --hide-viewing-groups hides.")]
    public string? DisplayCategory { get; init; }

    [CommandOption("--hide-viewing-groups <GROUPS>")]
    [Description("Mariner setting: the viewing groups to hide, as SPEC:ID,ID,… (e.g. S-101:90010; repeatable for other products), or none to show every viewing group. Default: the groups SoundCharts hides, S-101:90000,90010,90011 (the shallow-water pattern, the data-quality (CATZOC) patterns and the low-accuracy marker).")]
    public string[] HideViewingGroups { get; init; } = [];

    [CommandOption("--safety-contour <METRES>")]
    [Description("Mariner setting: the safety contour in metres (S-101 SafetyContour). Default 30.")]
    public double? SafetyContour { get; init; }

    [CommandOption("--safety-depth <METRES>")]
    [Description("Mariner setting: the safety depth in metres; shallower soundings are emphasised (S-101 SafetyDepth). Default 30.")]
    public double? SafetyDepth { get; init; }

    [CommandOption("--shallow-contour <METRES>")]
    [Description("Mariner setting: the shallow contour in metres, used with --four-shades (S-101 ShallowContour). Default 2.")]
    public double? ShallowContour { get; init; }

    [CommandOption("--deep-contour <METRES>")]
    [Description("Mariner setting: the deep contour in metres, used with --four-shades (S-101 DeepContour). Default 30.")]
    public double? DeepContour { get; init; }

    [CommandOption("--four-shades")]
    [Description("Mariner setting: shade depth areas in four shades rather than two (S-101 FourShades).")]
    public bool FourShades { get; init; }

    [CommandOption("--no-soundings")]
    [Description("Mariner setting: don't draw soundings (S-101 viewing group 33010).")]
    public bool NoSoundings { get; init; }

    [CommandOption("--no-shallow-water-dangers")]
    [Description("Mariner setting: don't emphasise isolated dangers in shallow water (S-101 ShallowWaterDangers).")]
    public bool NoShallowWaterDangers { get; init; }

    [CommandOption("--symbolized-boundaries")]
    [Description("Mariner setting: draw symbolized area boundaries rather than plain ones (S-101 PlainBoundaries off).")]
    public bool SymbolizedBoundaries { get; init; }

    [CommandOption("--simplified-symbols")]
    [Description("Mariner setting: draw simplified point symbols rather than paper-chart ones (S-101 SimplifiedSymbols).")]
    public bool SimplifiedSymbols { get; init; }

    [CommandOption("--full-light-lines")]
    [Description("Mariner setting: draw light sector legs to their full nominal range (S-101 FullLightLines).")]
    public bool FullLightLines { get; init; }

    [CommandOption("--ignore-scamin")]
    [Description("Mariner setting: draw features at every scale, ignoring their scale minimum (S-101 IgnoreScaleMinimum).")]
    public bool IgnoreScaleMinimum { get; init; }

    [CommandOption("--depth-unit <UNIT>")]
    [Description("Mariner setting: the unit depths are shown in: metres (default), feet, fathoms-feet or fathoms.")]
    public string? DepthUnit { get; init; }

    [CommandOption("--metatile <TILES>")]
    [Description("Render blocks of N x N tiles at once and cut them apart (1-16, default 4). Larger blocks are faster for dense data and use more memory.")]
    [DefaultValue(4)]
    public int Metatile { get; init; } = 4;

    [CommandOption("--parallel <WORKERS>")]
    [Description("Number of blocks rendered at once. Default: the processor count.")]
    public int? Parallel { get; init; }

    [CommandOption("--no-updates")]
    [Description("Do not apply sibling S-101 sequential updates (.001, .002, …) found alongside an .000 base cell given positionally, with --layer, or loose in a folder. Cells inside an S-100 exchange set never have updates applied.")]
    [DefaultValue(false)]
    public bool NoUpdates { get; init; }

    [CommandOption("--debug")]
    [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
    public bool Debug { get; init; }

    public bool IsComposite => Layers.Length > 0;

    /// <summary>
    /// The mariner settings chosen with the options above (issue #1493), only
    /// those given set, so tiles rendered without any look as they always have.
    /// </summary>
    public MarinerStyle MarinerStyle => new()
    {
        DisplayCategory = TryParseDisplayCategory(DisplayCategory, out var category) ? category : null,
        SafetyContour = SafetyContour,
        SafetyDepth = SafetyDepth,
        ShallowContour = ShallowContour,
        DeepContour = DeepContour,
        FourShades = FourShades ? true : null,
        Soundings = NoSoundings ? false : null,
        ShallowWaterDangers = NoShallowWaterDangers ? false : null,
        PlainBoundaries = SymbolizedBoundaries ? false : null,
        SimplifiedSymbols = SimplifiedSymbols ? true : null,
        FullLightLines = FullLightLines ? true : null,
        IgnoreScaleMinimum = IgnoreScaleMinimum ? true : null,
        DepthUnit = TryParseDepthUnit(DepthUnit, out var unit) ? unit : null,
        HiddenViewingGroups = HideViewingGroups.Length > 0
            && MarinerStyle.TryParseViewingGroupsOption(HideViewingGroups, out var groups, out _) ? groups : null,
    };

    /// <summary>Parses <c>--display-category</c>: a category name, with or without hyphens, in any case.</summary>
    internal static bool TryParseDisplayCategory(string? text, out EcdisDisplayCategory category) =>
        MarinerStyle.TryParseName(text?.Replace("-", string.Empty, StringComparison.Ordinal), out category);

    /// <summary>Parses <c>--depth-unit</c>: a unit name, with or without hyphens, in any case.</summary>
    internal static bool TryParseDepthUnit(string? text, out DepthUnit unit) =>
        MarinerStyle.TryParseName(text?.Replace("-", string.Empty, StringComparison.Ordinal), out unit);

    public bool IsExplicitExchangeSet => !string.IsNullOrWhiteSpace(ExchangeSet);

    /// <summary>
    /// The folder of datasets to tile, searched recursively as
    /// <see cref="DatasetInputResolver"/> does: a positional directory that
    /// isn't an S-100 exchange set, or an S-57 exchange set (its
    /// <c>CATALOG.031</c> folder) given positionally or with <c>--from</c>;
    /// <see langword="null"/> for the other forms.
    /// </summary>
    public string? FolderSource
    {
        get
        {
            if (IsComposite)
                return null;
            var candidate = IsExplicitExchangeSet ? ExchangeSet : Input;
            if (string.IsNullOrWhiteSpace(candidate) || ExchangeSetInput.LooksLikeExchangeSet(candidate))
                return null;
            if (ExchangeSetInput.LooksLikeS57ExchangeSet(candidate))
                return ExchangeSetInput.ResolveS57Root(candidate);
            return !IsExplicitExchangeSet && Directory.Exists(candidate) ? candidate : null;
        }
    }

    /// <summary>Whether the input is a folder of datasets (<see cref="FolderSource"/>).</summary>
    public bool IsFolder => FolderSource is not null;

    public bool IsExchangeSet =>
        !IsFolder
        && (IsExplicitExchangeSet
            || (!IsComposite && !string.IsNullOrWhiteSpace(Input) && ExchangeSetInput.LooksLikeExchangeSet(Input)));

    /// <summary>
    /// A folder the input fingerprint ignores, such as a tile cache kept inside
    /// the data folder; <see langword="null"/> for none.
    /// </summary>
    public virtual string? FingerprintExcludedFolder => null;

    public string? ExchangeSetSource => IsExplicitExchangeSet ? ExchangeSet : Input;

    /// <summary>
    /// Adds the datasets in the <c>--layers-from</c> lists to
    /// <see cref="Layers"/>, once. Call it first in <c>Validate</c>, since
    /// the other checks read <see cref="Layers"/>.
    /// </summary>
    protected ValidationResult ReadLayerLists()
    {
        if (_layerListsRead)
            return ValidationResult.Success();
        var result = LayerListFile.Expand(ref _layers, LayersFrom);
        _layerListsRead = result.Successful;

        // A cell of an NIS file geodatabase (<path>.gdb/<DSNM>) is tiled as its translated S-57 cell (#1777).
        _layers = Infrastructure.NisCells.ResolveArguments(_layers);
        _input = Infrastructure.NisCells.ResolveArgument(_input);
        return result;
    }

    /// <summary>Validates the inputs and the rendering options.</summary>
    protected ValidationResult ValidateRender()
    {
        if (ProtectedDataOptions.Validate(this) is { Successful: false } protectedDataError)
            return protectedDataError;

        if (IsComposite && IsExplicitExchangeSet)
            return ValidationResult.Error("--layer/--layers-from and --exchange-set/--from cannot be combined. Use one or the other.");

        if ((IsComposite || IsExplicitExchangeSet) && !string.IsNullOrWhiteSpace(Input))
            return ValidationResult.Error("With --layer, --layers-from or --exchange-set, do not also pass a positional dataset.");

        if (IsFolder)
        {
            // A folder of datasets; the datasets in it are checked when opened.
        }
        else if (IsExchangeSet)
        {
            if (!ExchangeSetInput.LooksLikeExchangeSet(ExchangeSetSource!))
                return ValidationResult.Error(
                    $"Not an exchange set (expected a directory with CATALOG.XML or CATALOG.031, a CATALOG.XML or CATALOG.031, or an exchange-set .zip): {ExchangeSetSource}");
        }
        else if (IsComposite)
        {
            foreach (var layer in Layers)
            {
                if (string.IsNullOrWhiteSpace(layer))
                    return ValidationResult.Error("A --layer value cannot be empty.");
                if (!File.Exists(layer))
                    return ValidationResult.Error(Infrastructure.NisCells.ErrorFor(layer) ?? $"Layer file not found: {layer}");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Input))
                return ValidationResult.Error("A dataset, folder or exchange-set path is required (or use --layer / --exchange-set).");
            if (!File.Exists(Input))
                return ValidationResult.Error(Infrastructure.NisCells.ErrorFor(Input) ?? $"Dataset file not found: {Input}");
        }

        if (Only is not null && !IsExchangeSet && !IsFolder)
            return ValidationResult.Error("--only applies only to the exchange-set and folder forms.");
        if (Only is not null && !RenderCommand.TryParseOnlySpecs(Only, out _))
            return ValidationResult.Error("--only must be a comma-separated list of product specifications (e.g. S101,S102).");

        if (MinZoom is < 0 or > XyzTileGrid.MaxZoom || MaxZoom is < 0 or > XyzTileGrid.MaxZoom)
            return ValidationResult.Error($"--min-zoom and --max-zoom must be between 0 and {XyzTileGrid.MaxZoom}.");
        if (MinZoom is { } min && MaxZoom is { } max && min > max)
            return ValidationResult.Error("--min-zoom must not exceed --max-zoom.");

        if (BoundingBox is not null)
        {
            if (!CompositeViewportBuilder.TryParseDoubles(BoundingBox, 4, out var bb))
                return ValidationResult.Error("--bbox must be four numbers: minLon,minLat,maxLon,maxLat.");
            if (bb[0] >= bb[2] || bb[1] >= bb[3])
                return ValidationResult.Error("--bbox requires minLon < maxLon and minLat < maxLat.");
        }

        if (TileSize is not (256 or 512))
            return ValidationResult.Error("--tile-size must be 256 or 512.");
        if (!TilesExportCommand.TryParseImageFormat(Format, out _))
            return ValidationResult.Error($"Unknown --format '{Format}'. Use png, jpeg, or webp.");
        if (Quality is < 1 or > 100)
            return ValidationResult.Error("--quality must be between 1 and 100.");
        if (ScaleFactorOptions.Validate(SymbolScale, TextScale) is { Successful: false } scaleError)
            return scaleError;
        if (!RenderCommand.TryParsePalette(Palette, out _))
            return ValidationResult.Error($"Unknown palette '{Palette}'. Use day, dusk, or night.");
        if (!RenderCommand.TryParseNationalLanguage(NationalLanguage, out _))
            return ValidationResult.Error(RenderCommand.NationalLanguageError(NationalLanguage));
        if (TimeStep < 0)
            return ValidationResult.Error("--time-step must be zero or greater.");
        if (Background is not null && !RenderCommand.TryParseHexColor(Background, out _))
            return ValidationResult.Error($"Invalid --background colour '{Background}'.");
        if (Hide is not null && !RenderCommand.TryParseHideCategories(Hide, out _, out var badToken))
            return ValidationResult.Error(
                $"Invalid --hide value '{badToken}'. Use a comma-separated list of: text, points, lines, areas.");
        if (!RenderCommand.TryParseBasemap(Basemap, out _))
            return ValidationResult.Error($"Invalid --basemap value '{Basemap}'. Use none or offline.");

        if (LuaEngineOption.Validate(LuaEngine) is { Successful: false } luaEngineError)
            return luaEngineError;
        if (CatalogueVersionOption.Validate(CatalogueVersion) is { Successful: false } catalogueVersionError)
            return catalogueVersionError;
        if (ChartThemeOption.Validate(ChartTheme) is { Successful: false } chartThemeError)
            return chartThemeError;
        if (DisplayMode is not null && !RenderCommand.TryParseDisplayMode(DisplayMode, out _))
            return ValidationResult.Error(
                $"Invalid --display-mode value '{DisplayMode}'. Use ice-concentration, ice-sod or ice-navigational.");
        if (DisplayCategory is not null && !TryParseDisplayCategory(DisplayCategory, out _))
            return ValidationResult.Error(
                $"Invalid --display-category value '{DisplayCategory}'. Use display-base, standard, other-information or all.");
        if (HideViewingGroups.Length > 0
            && !MarinerStyle.TryParseViewingGroupsOption(HideViewingGroups, out _, out var viewingGroupsError))
            return ValidationResult.Error(viewingGroupsError);
        if (DepthUnit is not null && !TryParseDepthUnit(DepthUnit, out _))
            return ValidationResult.Error($"Invalid --depth-unit value '{DepthUnit}'. Use metres, feet, fathoms-feet or fathoms.");
        foreach (var (option, depth) in new[]
                 {
                     ("--safety-contour", SafetyContour), ("--safety-depth", SafetyDepth),
                     ("--shallow-contour", ShallowContour), ("--deep-contour", DeepContour),
                 })
        {
            if (depth is { } metres && !MarinerStyle.IsValidDepth(metres))
                return ValidationResult.Error($"{option} must be a depth in metres from 0 to {MarinerStyle.MaxDepthMetres:0}.");
        }

        if (Metatile is < 1 or > 16)
            return ValidationResult.Error("--metatile must be between 1 and 16.");
        if (Parallel is < 1)
            return ValidationResult.Error("--parallel must be at least 1.");

        return ValidationResult.Success();
    }
}
