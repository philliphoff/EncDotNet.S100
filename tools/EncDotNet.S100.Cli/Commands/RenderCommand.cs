using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Skia.ChartSheet;
using EncDotNet.S100.Rendering.Engine;
using SkiaSharp;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 render</c> renders one or more S-100 datasets to an image. Three
/// grammars are supported:
/// <list type="bullet">
///   <item><description>
///     <c>render &lt;dataset&gt; &lt;output&gt;</c> — the single-dataset form:
///     detects the dataset's product specification and rasterises it through the
///     Mapsui-free Skia headless renderer.
///   </description></item>
///   <item><description>
///     <c>render --layer A --layer B … &lt;output&gt;</c> — the composite form:
///     stacks several products into one image via the renderer-neutral S-98
///     interoperability engine (<see cref="IS100CompositeRenderer{TResult}"/>).
///   </description></item>
///   <item><description>
///     <c>render &lt;exchange-set&gt; &lt;output&gt;</c> (or
///     <c>--exchange-set &lt;path&gt;</c>) — the exchange-set form: discovers
///     every renderable dataset in a directory / <c>CATALOG.XML</c> /
///     exchange-set <c>.zip</c> and composites them through the same engine.
///   </description></item>
/// </list>
/// </summary>
/// <remarks>
/// Two behaviours differ between the single form and the two composite forms and
/// are surfaced in <c>--help</c>: (1) the composite forms do <b>not</b> apply
/// S-101 sequential/sibling updates (the single-dataset form still does); and
/// (2) the S-98 authority orders layers by display plane, so <c>--layer</c>
/// order is only a within-plane tiebreak — hand-ordering layers generally has no
/// effect. In the exchange-set form, datasets whose product specification is
/// unsupported, whose file is missing, or that declare data protection
/// (encryption) are skipped with a warning on stderr rather than failing the set.
/// </remarks>
internal sealed class RenderCommand : Command<RenderCommand.Settings>
{
    /// <summary>Maximum supported output dimension (per axis), to guard against OOM.</summary>
    private const int MaxDimension = 16384;

    internal sealed class Settings : ProtectedDataSettings, IDebugSettings
    {
        [CommandArgument(0, "[input]")]
        [Description("Single-dataset form: the dataset to render. Composite form (with --layer and no -o): the output image path.")]
        public string? Input { get => _input; init => _input = value; }

        private string? _input;

        [CommandArgument(1, "[output]")]
        [Description("Single-dataset form: the output image path. The format is inferred from the file extension unless --format is given.")]
        public string? OutputArgument { get; init; }

        [CommandOption("--layer <PATH>")]
        [Description("Add a dataset as a composite layer (repeatable). When any --layer is given, several products are composited into one image. Note: the S-98 authority orders layers by display plane, so --layer order is only a within-plane tiebreak.")]
        public string[] Layers { get => _layers; init => _layers = value; }

        private string[] _layers = [];
        private bool _layerListsRead;

        [CommandOption(LayerListFile.Template)]
        [Description(LayerListFile.Description)]
        public string[] LayersFrom { get; init; } = [];

        [CommandOption("--exchange-set|--from <PATH>")]
        [Description("Composite every discoverable dataset in an exchange set: a directory containing a CATALOG.XML, a CATALOG.XML file, or a .zip archive whose root holds one. A directory/CATALOG.XML/.zip passed positionally is also auto-detected. Mutually exclusive with --layer. The composite applies no S-101 updates; unsupported datasets, and data-protected ones no permit opens (--hardware-id-file), are skipped with a warning.")]
        public string? ExchangeSet { get; init; }

        [CommandOption("--only <SPECS>")]
        [Description("Exchange-set form only: restrict compositing to a comma-separated list of product specifications (e.g. --only S101,S128; hyphenation and case are ignored). Datasets of other specs discovered in the set are omitted.")]
        public string? Only { get; init; }

        [CommandOption("--source <SOURCE>")]
        [Description("Composite form only: also draw a live data source above the datasets (repeatable): an id from 's100 sources', optionally with options as id:name=value,name=value. Needs --bbox or --center/--scale, the area it's started for; it's given --source-timeout for its first data and left out with a warning if it has none. Keys come from environment variables, never this option.")]
        public string[] Sources { get; init; } = [];

        [CommandOption("--source-timeout <SECONDS>")]
        [Description("How long to wait for a --source's first data. Default 30.")]
        [DefaultValue(30.0)]
        public double SourceTimeoutSeconds { get; init; } = 30.0;

        [CommandOption("-o|--output <PATH>")]
        [Description("Output image path. Required (or given positionally) for the composite form; optional alternative to the positional <output> for the single-dataset form.")]
        public string? OutputOption { get; init; }

        [CommandOption("--bbox <BBOX>")]
        [Description("Explicit viewport as a WGS-84 bounding box 'minLon,minLat,maxLon,maxLat' (e.g. --bbox -1.5,50.0,-1.0,50.5). Mutually exclusive with --center/--scale. When omitted, the single-dataset form auto-fits the dataset extent and the composite form auto-fits the union of all layers. For a single vector dataset this also enables S-100 Part 9 scale-visibility culling. Coverage products (S-102/S-104/S-111) sample and render only the intersecting grid region. Rejected with --format json (a display list has no viewport).")]
        public string? BoundingBox { get; init; }

        [CommandOption("--center <CENTER>")]
        [Description("Explicit viewport centre 'lon,lat' (e.g. --center -1.25,50.25). Must be used with --scale. Coverage products sample and render only the intersecting grid region. Rejected with --format json (a display list has no viewport).")]
        public string? Center { get; init; }

        [CommandOption("--scale <DENOMINATOR>")]
        [Description("Explicit viewport scale denominator (e.g. --scale 50000 for 1:50000). Must be used with --center. Coverage products sample and render only the intersecting grid region. Rejected with --format json (a display list has no viewport).")]
        public double? Scale { get; init; }

        [CommandOption("--format")]
        [Description("Output format: png, jpeg (jpg), webp, pdf, or json. pdf writes a single-page PDF (vector with --sheet). json emits the S-100 Part 9 display list (single-dataset form only) instead of an image. Default: inferred from the output file extension, falling back to png.")]
        public string? Format { get; init; }

        [CommandOption("--quality")]
        [Description("Encoder quality (1-100) for lossy formats such as jpeg and webp. Ignored for png. Default 90.")]
        [DefaultValue(90)]
        public int Quality { get; init; }

        [CommandOption("-w|--width")]
        [Description("Output image width in pixels (default 1024).")]
        [DefaultValue(1024)]
        public int Width { get; init; }

        [CommandOption("-h|--height")]
        [Description("Output image height in pixels (default 768).")]
        [DefaultValue(768)]
        public int Height { get; init; }

        [CommandOption("--palette")]
        [Description("Colour palette: day, dusk, or night (default day).")]
        [DefaultValue("day")]
        public string Palette { get; init; } = "day";

        [CommandOption("--national-language <CODE>")]
        [Description("The ISO 639-2 language (e.g. fra) to prefer for chart text such as feature names, where the product's portrayal supports it (S-101, S-131). Features without a name in that language use their default name. Default: the catalogue's default (eng).")]
        public string? NationalLanguage { get; init; }

        [CommandOption("--symbol-scale")]
        [Description("Multiplies the size of point symbols, soundings included (default 1.0).")]
        [DefaultValue(1.0)]
        public double SymbolScale { get; init; } = 1.0;

        [CommandOption("--text-scale")]
        [Description("Multiplies the size of text labels (default 1.0).")]
        [DefaultValue(1.0)]
        public double TextScale { get; init; } = 1.0;

        [CommandOption("--time-step")]
        [Description("Zero-based time-step index for time-series datasets (S-104/S-111). Default 0.")]
        [DefaultValue(0)]
        public int TimeStep { get; init; }

        [CommandOption("--background")]
        [Description("Background colour as a hex string (e.g. #FFFFFF or #80FFFFFF). Default opaque white.")]
        public string? Background { get; init; }

        [CommandOption("--no-text")]
        [Description("Suppress text/label drawing instructions. Equivalent to --hide text. In the composite form the suppression is global (applies to every layer).")]
        [DefaultValue(false)]
        public bool NoText { get; init; }

        [CommandOption("--hide")]
        [Description("Comma-separated list of drawing-instruction categories to suppress: text, points, lines, areas (e.g. --hide text,points). Combines additively with --no-text. In the composite form the suppression is global (applies to every layer).")]
        public string? Hide { get; init; }

        [CommandOption("--show-layer <KEYS>")]
        [Description("Single-dataset form only: comma-separated sub-layer keys to draw even when they're off by default, as the viewer's Display controls switches do, e.g. --show-layer weather.precipitation,weather.cape,weather.cloud. 's100 info' lists a dataset's layer keys.")]
        public string? ShowLayer { get; init; }

        [CommandOption("--debug")]
        [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
        public bool Debug { get; init; }

        [CommandOption("--no-updates")]
        [Description("Single-dataset form only: do not apply sibling S-101 sequential updates (.001, .002, …) found alongside an .000 base cell. By default they are applied best-effort. The composite form never applies updates.")]
        [DefaultValue(false)]
        public bool NoUpdates { get; init; }

        [CommandOption("--basemap <MODE>")]
        [Description("Draw a basemap beneath the chart data: none (default) or offline. 'offline' composites the bundled Natural Earth 1:10m land layer (public domain) under all chart layers, registered with the chart's own viewport. Online tile basemaps are not supported in the headless renderer. Applies to both the single-dataset and --layer composite forms.")]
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
        [Description("Select the S-411 sea-ice portrayal display mode (S-411 only): ice-concentration (default), ice-sod (stage of development) or ice-navigational (PROVISIONAL preview derived from total concentration — NOT a POLARIS/RIO navigational-risk computation). A single dataset carries the full WMO egg code, so the same data can be shown in any mode. Supplying this option for any other product specification is a validation error.")]
        public string? DisplayMode { get; init; }

        [CommandOption("--sheet")]
        [Description("Render a traditional nautical paper-chart surround: graduated lat/lon neatline border, compass rose, scale bar, and title block.")]
        [DefaultValue(false)]
        public bool Sheet { get; init; }

        [CommandOption("--title <TEXT>")]
        [Description("Chart title printed in the --sheet title block. Defaults to the dataset title or filename.")]
        public string? Title { get; init; }

        [CommandOption("--magnetic-variation <DEGREES>")]
        [Description("Magnetic variation in degrees (east positive, west negative) for the --sheet compass rose. Defaults to the dataset's MagneticVariation feature when present.")]
        public double? MagneticVariation { get; init; }

        [CommandOption("--dpi <DPI>")]
        [Description("Target print resolution in dots per inch for --sheet scale calculation and PDF page sizing (default 150).")]
        [DefaultValue(150f)]
        public float Dpi { get; init; } = 150f;

        [CommandOption("--no-compass-rose")]
        [Description("Omit the compass rose from a --sheet render.")]
        [DefaultValue(false)]
        public bool NoCompassRose { get; init; }

        [CommandOption("--no-scale-bar")]
        [Description("Omit the linear scale bar from a --sheet render.")]
        [DefaultValue(false)]
        public bool NoScaleBar { get; init; }

        [CommandOption("--no-title-block")]
        [Description("Omit the title and metadata block from a --sheet render.")]
        [DefaultValue(false)]
        public bool NoTitleBlock { get; init; }

        /// <summary>Whether this invocation composites explicit <c>--layer</c> datasets.</summary>
        public bool IsComposite => Layers.Length > 0;

        /// <summary>Whether an exchange set was named explicitly via <c>--exchange-set</c>/<c>--from</c>.</summary>
        public bool IsExplicitExchangeSet => !string.IsNullOrWhiteSpace(ExchangeSet);

        /// <summary>
        /// Whether the positional <see cref="Input"/> is (auto-detected as) an
        /// exchange set — a directory / <c>CATALOG.XML</c> / exchange-set
        /// <c>.zip</c> — rather than a single dataset. Suppressed when
        /// <c>--layer</c> or <c>--exchange-set</c> is in play.
        /// </summary>
        public bool IsPositionalExchangeSet =>
            !IsComposite
            && !IsExplicitExchangeSet
            && !string.IsNullOrWhiteSpace(Input)
            && ExchangeSetInput.LooksLikeExchangeSet(Input);

        /// <summary>Whether this invocation composites an exchange set / directory.</summary>
        public bool IsExchangeSetComposite => IsExplicitExchangeSet || IsPositionalExchangeSet;

        /// <summary>The exchange-set source path for the exchange-set form.</summary>
        public string? ExchangeSetSource => IsExplicitExchangeSet ? ExchangeSet : Input;

        /// <summary>
        /// Resolves the output path for the current grammar, or <c>null</c> when
        /// none is determinable. Mirrors the resolution enforced by
        /// <see cref="Validate"/>.
        /// </summary>
        public string? ResolveOutputPath()
        {
            if (OutputOption is not null)
                return OutputOption;
            if (IsComposite || IsExplicitExchangeSet)
                return string.IsNullOrWhiteSpace(OutputArgument) ? Input : null;
            if (IsPositionalExchangeSet)
                return OutputArgument;
            return OutputArgument;
        }

        public override ValidationResult Validate()
        {
            if (!_layerListsRead)
            {
                var lists = LayerListFile.Expand(ref _layers, LayersFrom);
                if (!lists.Successful)
                    return lists;
                _layerListsRead = true;

                // A cell of an NIS file geodatabase (<path>.gdb/<DSNM>) renders as its translated S-57 cell (#1777).
                _layers = Infrastructure.NisCells.ResolveArguments(_layers);
                _input = Infrastructure.NisCells.ResolveArgument(_input);
            }

            if (ProtectedDataOptions.Validate(this) is { Successful: false } protectedDataError)
                return protectedDataError;

            if (Quality is < 1 or > 100)
                return ValidationResult.Error("--quality must be between 1 and 100.");

            if (Width <= 0 || Height <= 0)
                return ValidationResult.Error("--width and --height must be positive.");

            if (Width > MaxDimension || Height > MaxDimension)
                return ValidationResult.Error($"--width and --height must not exceed {MaxDimension}.");

            if (ScaleFactorOptions.Validate(SymbolScale, TextScale) is { Successful: false } scaleError)
                return scaleError;

            if (!TryParsePalette(Palette, out _))
                return ValidationResult.Error($"Unknown palette '{Palette}'. Use day, dusk, or night.");

            if (!TryParseNationalLanguage(NationalLanguage, out _))
                return ValidationResult.Error(NationalLanguageError(NationalLanguage));

            if (TimeStep < 0)
                return ValidationResult.Error("--time-step must be zero or greater.");

            if (Background is not null && !TryParseHexColor(Background, out _))
                return ValidationResult.Error($"Invalid --background colour '{Background}'.");

            if (Hide is not null && !TryParseHideCategories(Hide, out _, out var badToken))
                return ValidationResult.Error(
                    $"Invalid --hide value '{badToken}'. Use a comma-separated list of: text, points, lines, areas.");

            if (!TryParseBasemap(Basemap, out _))
                return ValidationResult.Error(
                    $"Invalid --basemap value '{Basemap}'. Use none or offline.");

            if (LuaEngineOption.Validate(LuaEngine) is { Successful: false } luaEngineError)
                return luaEngineError;

            if (CatalogueVersionOption.Validate(CatalogueVersion) is { Successful: false } catalogueVersionError)
                return catalogueVersionError;

            if (ChartThemeOption.Validate(ChartTheme) is { Successful: false } chartThemeError)
                return chartThemeError;

            if (DisplayMode is not null && !TryParseDisplayMode(DisplayMode, out _))
                return ValidationResult.Error(
                    $"Invalid --display-mode value '{DisplayMode}'. Use ice-concentration, ice-sod or ice-navigational.");

            if (!float.IsFinite(Dpi) || Dpi <= 0f || Dpi > 2400f)
                return ValidationResult.Error("--dpi must be a positive number (up to 2400).");

            if (MagneticVariation is { } magVar && (!double.IsFinite(magVar) || magVar < -180.0 || magVar > 180.0))
                return ValidationResult.Error("--magnetic-variation must be between -180 and 180 degrees.");

            if (IsComposite && IsExplicitExchangeSet)
                return ValidationResult.Error(
                    "--layer and --exchange-set/--from cannot be combined. Use one or the other.");

            if (ShowLayer is not null && (IsComposite || IsExchangeSetComposite))
                return ValidationResult.Error("--show-layer applies only to the single-dataset form.");

            if (ShowLayer is not null && ParseLayerKeys(ShowLayer).Length == 0)
                return ValidationResult.Error("--show-layer must be a comma-separated list of sub-layer keys (e.g. weather.precipitation).");

            if (Only is not null && !IsExchangeSetComposite)
                return ValidationResult.Error(
                    "--only applies only to the exchange-set form (use --exchange-set/--from or a positional exchange set).");

            if (Only is not null && !TryParseOnlySpecs(Only, out _))
                return ValidationResult.Error(
                    "--only must be a comma-separated list of product specifications (e.g. S101,S128).");

            string? output;
            if (IsExchangeSetComposite)
            {
                var source = ExchangeSetSource;
                if (string.IsNullOrWhiteSpace(source))
                    return ValidationResult.Error("An exchange-set path is required.");
                if (!ExchangeSetInput.LooksLikeExchangeSet(source))
                    return ValidationResult.Error(
                        $"Not an S-100 exchange set (expected a directory with CATALOG.XML, a CATALOG.XML, or an exchange-set .zip): {source}");

                if (IsExplicitExchangeSet)
                {
                    if (OutputOption is not null)
                    {
                        if (!string.IsNullOrWhiteSpace(Input) || !string.IsNullOrWhiteSpace(OutputArgument))
                            return ValidationResult.Error(
                                "With --exchange-set and --output, do not also pass a positional argument.");
                        output = OutputOption;
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(OutputArgument))
                            return ValidationResult.Error(
                                "With --exchange-set, pass a single output path (or use -o|--output); two positional arguments were given.");
                        output = Input;
                    }
                }
                else
                {
                    // Positional exchange set: <exchange-set> is Input, output is arg1 or -o.
                    output = OutputOption ?? OutputArgument;
                }

                if (string.IsNullOrWhiteSpace(output))
                    return ValidationResult.Error(
                        "An output path is required (positional <output> or -o|--output).");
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

                if (OutputOption is not null)
                {
                    if (!string.IsNullOrWhiteSpace(Input) || !string.IsNullOrWhiteSpace(OutputArgument))
                        return ValidationResult.Error(
                            "With --layer and --output, do not also pass a positional argument.");
                    output = OutputOption;
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(OutputArgument))
                        return ValidationResult.Error(
                            "With --layer, pass a single output path (or use -o|--output); two positional arguments were given.");
                    output = Input;
                }

                if (string.IsNullOrWhiteSpace(output))
                    return ValidationResult.Error(
                        "An output path is required (positional <output> or -o|--output).");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(Input))
                    return ValidationResult.Error("A dataset path is required (or use --layer to composite).");
                if (!File.Exists(Input))
                    return ValidationResult.Error(Infrastructure.NisCells.ErrorFor(Input) ?? $"Dataset file not found: {Input}");

                output = OutputOption ?? OutputArgument;
                if (string.IsNullOrWhiteSpace(output))
                    return ValidationResult.Error("An output path is required.");
            }

            if (!TryResolveOutput(Format, output, out var outputKind, out _, out var formatError))
                return ValidationResult.Error(formatError);

            if (outputKind == RenderOutputKind.DisplayList && (IsComposite || IsExchangeSetComposite))
                return ValidationResult.Error(
                    "Display-list (json) output is currently supported only for the single-dataset form.");

            if (Sheet && outputKind == RenderOutputKind.DisplayList)
                return ValidationResult.Error(
                    "--sheet cannot be combined with --format json (a display list is not an image or PDF).");

            var viewportResult = ValidateViewport(outputKind);
            if (!viewportResult.Successful)
                return viewportResult;

            if (Sources.Length > 0)
            {
                if (!IsComposite && !IsExchangeSetComposite)
                    return ValidationResult.Error("--source works with the composite forms (--layer or an exchange set).");
                if (string.IsNullOrWhiteSpace(BoundingBox) && string.IsNullOrWhiteSpace(Center))
                    return ValidationResult.Error("--source needs --bbox or --center/--scale: the area it's started for.");
            }
            if (!double.IsFinite(SourceTimeoutSeconds) || SourceTimeoutSeconds < 0)
                return ValidationResult.Error("--source-timeout must be a number of seconds, 0 or more.");

            var dir = Path.GetDirectoryName(Path.GetFullPath(output));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                return ValidationResult.Error($"Output directory does not exist: {dir}");

            return ValidationResult.Success();
        }

        private ValidationResult ValidateViewport(RenderOutputKind outputKind)
        {
            bool hasBbox = !string.IsNullOrWhiteSpace(BoundingBox);
            bool hasCenter = !string.IsNullOrWhiteSpace(Center);
            bool hasScale = Scale is not null;

            if ((hasBbox || hasCenter || hasScale) && outputKind == RenderOutputKind.DisplayList)
                return ValidationResult.Error(
                    "--bbox, --center, and --scale do not apply to --format json (a display list has no viewport).");

            if (hasBbox && (hasCenter || hasScale))
                return ValidationResult.Error("--bbox cannot be combined with --center/--scale.");

            if (hasCenter != hasScale)
                return ValidationResult.Error("--center and --scale must be used together.");

            if (hasBbox)
            {
                if (!CompositeViewportBuilder.TryParseDoubles(BoundingBox!, 4, out var bb))
                    return ValidationResult.Error(
                        "--bbox must be four numbers: minLon,minLat,maxLon,maxLat.");
                if (bb[0] >= bb[2] || bb[1] >= bb[3])
                    return ValidationResult.Error(
                        "--bbox requires minLon < maxLon and minLat < maxLat.");
            }

            if (hasCenter && !CompositeViewportBuilder.TryParseDoubles(Center!, 2, out _))
                return ValidationResult.Error("--center must be two numbers: lon,lat.");

            if (hasScale && Scale <= 0)
                return ValidationResult.Error("--scale must be a positive denominator.");

            return ValidationResult.Success();
        }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.IsExchangeSetComposite)
            return ExecuteExchangeSetComposite(settings);
        return settings.IsComposite
            ? ExecuteComposite(settings)
            : ExecuteSingle(settings);
    }

    private static int ExecuteSingle(Settings settings)
    {
        var datasetPath = settings.Input!;
        var outputPath = settings.ResolveOutputPath()!;
        var (factory, catalogueManager) = ProcessorFactoryBuilder.Build(
            LuaEngineOption.Resolve(settings.LuaEngine),
            CatalogueVersionOption.Resolve(settings.CatalogueVersion),
            ChartThemeOption.Resolve(settings.ChartTheme));
        try
        {
            var spec = DatasetPipelineFactory.DetectProductSpec(datasetPath);
            if (spec is null)
            {
                UnrecognizedDatasetMessage.Write(datasetPath);
                return 2;
            }

            var processor = DatasetProcessorLoader.Create(factory, spec, datasetPath, settings.NoUpdates);
            // Processors that read lazily (NetCDF, S-111 dcf2) keep their file
            // open until disposed.
            using var processorLifetime = processor as IDisposable;

            // Non-blocking: warn (on stderr) when the dataset's declared
            // edition diverges from what this build implements. Rendering still
            // proceeds (issue #248).
            if (processor.VersionAssessment?.IsWarning == true)
            {
                CliLog.Warn(LogCategories.Datasets, processor.VersionAssessment.BuildMessage());
            }

            // Say which bundled edition drew the chart when --catalogue-version chose one.
            var catalogueEdition = CatalogueVersionOption.Resolve(settings.CatalogueVersion);
            if (catalogueEdition != CatalogueEditionPolicy.Latest
                && processor is ICatalogueEditionProcessor editioned
                && CatalogueVersionOption.Describe(processor.Spec.Name, editioned.CatalogueEdition, catalogueEdition) is { } drawnWith)
            {
                AnsiConsole.MarkupLineInterpolated($"[grey]Drawn with {drawnWith}.[/]");
            }

            TryParsePalette(settings.Palette, out var palette);
            RgbaColor? background = ResolveBackground(settings);
            var hidden = ResolveHiddenCategories(settings);

            if (!TryResolveDisplayModeId(settings, processor.Spec.Name, out var displayModeId, out var displayModeError))
            {
                AnsiConsole.MarkupLineInterpolated($"[red]{displayModeError}[/]");
                return 2;
            }

            TryResolveOutput(settings.Format, outputPath, out var outputKind, out var imageFormat, out _);

            if (outputKind == RenderOutputKind.DisplayList)
            {
                Viewport? jsonViewport = ResolveViewport(settings);
                var jsonContext = BuildSingleRenderContext(processor, settings, palette, hidden, displayModeId, jsonViewport);
                if (processor is not IVectorPortrayalSource vectorSource)
                {
                    AnsiConsole.MarkupLineInterpolated(
                        $"[red]Display-list (json) output is not supported for {spec} (only vector products emit a Part 9 display list).[/]");
                    return 3;
                }

                var portrayal = vectorSource.BuildVectorPortrayalAsync(jsonContext)
                    .GetAwaiter().GetResult();
                var json = DisplayListJsonWriter.Serialize(
                    portrayal, Path.GetFileName(datasetPath), settings.Palette.Trim().ToLowerInvariant(), hidden);
                File.WriteAllText(outputPath, json);

                int instructionCount = portrayal.SubLayers.Sum(l => l.Instructions.Count);
                AnsiConsole.MarkupLineInterpolated(
                    $"[green]Wrote[/] {outputPath} ([grey]{spec}, display-list, {instructionCount} instruction(s), schema v{DisplayListJsonWriter.SchemaVersion}[/])");
                return 0;
            }

            if (settings.Sheet)
            {
                if (processor is not (IVectorPortrayalSource or ICoveragePortrayalSource))
                {
                    AnsiConsole.MarkupLineInterpolated(
                        $"[red]Headless sheet rendering is not supported for {spec}.[/]");
                    return 3;
                }

                var sheetOptions = ChartSheetMetadataExtractor.Build(
                    [processor],
                    datasetPath,
                    spec,
                    palette,
                    settings.Title,
                    settings.MagneticVariation,
                    settings.Dpi,
                    !settings.NoCompassRose,
                    !settings.NoScaleBar,
                    !settings.NoTitleBlock);

                var innerRect = ChartSheetLayout.ComputeInnerMapRect(settings.Width, settings.Height, sheetOptions);
                Viewport? innerViewport = ResolveViewport(settings, innerRect.Width, innerRect.Height);
                var sheetContext = BuildSingleRenderContext(processor, settings, palette, hidden, displayModeId, innerViewport);

                RenderSheetFromRequests(
                    [new ChartPortrayalRequest(processor, sheetContext)],
                    settings,
                    sheetOptions,
                    innerRect,
                    innerViewport,
                    background ?? DefaultSheetBackground(palette),
                    outputPath,
                    outputKind,
                    imageFormat);

                string formatDesc = outputKind == RenderOutputKind.Pdf ? "PDF" : imageFormat.ToString();
                AnsiConsole.MarkupLineInterpolated(
                    $"[green]Wrote[/] {outputPath} ([grey]{spec}, sheet, {formatDesc}, {settings.Width}x{settings.Height}[/])");
                return 0;
            }

            if (processor is not IHeadlessImageRenderer headless)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[red]Headless image rendering is not supported for {spec}.[/]");
                return 3;
            }

            Viewport? viewport = ResolveViewport(settings);
            var renderContext = BuildSingleRenderContext(processor, settings, palette, hidden, displayModeId, viewport);

            using var bitmap = RenderSingleImage(
                processor,
                headless,
                settings.Width,
                settings.Height,
                renderContext,
                viewport,
                background);

            if (outputKind == RenderOutputKind.Pdf)
            {
                WriteStandalonePdf(bitmap, outputPath, settings.Dpi, Path.GetFileNameWithoutExtension(datasetPath));
                AnsiConsole.MarkupLineInterpolated(
                    $"[green]Wrote[/] {outputPath} ([grey]{spec}, PDF, {bitmap.Width}x{bitmap.Height}[/])");
                return 0;
            }

            WriteImage(bitmap, outputPath, imageFormat, settings.Quality);

            AnsiConsole.MarkupLineInterpolated(
                $"[green]Wrote[/] {outputPath} ([grey]{spec}, {imageFormat}, {bitmap.Width}x{bitmap.Height}[/])");
            return 0;
        }
        catch (Exception ex)
        {
            return HandleException(ex, settings.Debug);
        }
        finally
        {
            catalogueManager.Dispose();
        }
    }

    private static SKBitmap RenderSingleImage(
        IDatasetProcessor processor,
        IHeadlessImageRenderer headless,
        int width,
        int height,
        RenderContext renderContext,
        Viewport? viewport,
        RgbaColor? background)
    {
        if (viewport is not null && processor is ICoveragePortrayalSource coverageSource)
        {
            var portrayal = coverageSource.BuildCoveragePortrayalAsync(renderContext)
                .GetAwaiter().GetResult();

            bool hasRenderableCoverage = portrayal.SubLayers.Any(
                subLayer => subLayer is GridCoverageSubLayer or ArrowCoverageSubLayer or GlyphCoverageSubLayer);
            if (hasRenderableCoverage)
            {
                return ChartCompositorFactory.Create().Render(
                    [ChartCompositeInput.ForCoverage(portrayal)],
                    new ChartCompositeOptions
                    {
                        Width = width,
                        Height = height,
                        Background = background ?? new RgbaColor(255, 255, 255, 255),
                        Viewport = viewport,
                        Mariner = renderContext.Mariner,
                        HiddenCategories = renderContext.HiddenInstructionCategories,
                        Basemap = renderContext.Basemap,
                    });
            }
        }

        return headless
            .RenderHeadlessAsync(width, height, renderContext, background)
            .GetAwaiter().GetResult();
    }

    private static int ExecuteComposite(Settings settings)
    {
        var outputPath = settings.ResolveOutputPath()!;

        var resolved = new List<CompositeLayerSource>(settings.Layers.Length);
        foreach (var layerPath in settings.Layers)
        {
            var spec = DatasetPipelineFactory.DetectProductSpec(layerPath) ?? "unknown";
            var capturedPath = layerPath;
            resolved.Add(new CompositeLayerSource(
                () => S100Dataset.Open(capturedPath),
                factory => factory.CreateProcessor(capturedPath),
                spec));
        }

        return RenderComposite(resolved, settings, outputPath, "composite");
    }

    private static int ExecuteExchangeSetComposite(Settings settings)
    {
        var source = settings.ExchangeSetSource!;
        var outputPath = settings.ResolveOutputPath()!;

        IReadOnlySet<string>? only = null;
        if (settings.Only is not null && TryParseOnlySpecs(settings.Only, out var onlySpecs))
            only = onlySpecs;

        try
        {
            using var keys = ProtectedDataKeys.Load(settings);
            using var resolution = ExchangeSetLayerResolution.Resolve(source, only, keys);

            // Surface discovery-time skips (unsupported spec, missing file,
            // orphan update, data protection) on stderr so they are visible
            // without polluting the success line on stdout.
            CliLog.Warn(LogCategories.Datasets, resolution.Warnings);

            if (resolution.Layers.Count == 0)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[red]No renderable datasets were discovered in exchange set:[/] {source}");
                return 2;
            }

            var resolved = resolution.Layers
                .Select(l => new CompositeLayerSource(
                    () => S100Dataset.OpenAsync(l.File.Source, l.File.RelativePath).GetAwaiter().GetResult(),
                    factory => factory.CreateProcessor(l.File.Source, l.File.RelativePath),
                    l.Spec))
                .ToList();

            return RenderComposite(resolved, settings, outputPath, "exchange-set composite");
        }
        catch (Exception ex)
        {
            return HandleException(ex, settings.Debug);
        }
    }

    private sealed record CompositeLayerSource(
        Func<S100Dataset> OpenDataset,
        Func<DatasetPipelineFactory, IDatasetProcessor> CreateProcessor,
        string Spec);

    /// <summary>
    /// Opens each resolved dataset as a composite layer and renders them through
    /// the renderer-neutral S-98 interoperability engine, writing the encoded
    /// image to <paramref name="outputPath"/>. Shared by the <c>--layer</c> and
    /// exchange-set forms.
    /// </summary>
    private static int RenderComposite(
        IReadOnlyList<CompositeLayerSource> resolved,
        Settings settings,
        string outputPath,
        string label)
    {
        var datasets = new List<S100Dataset>(resolved.Count);
        try
        {
            TryParsePalette(settings.Palette, out var palette);
            TryResolveOutput(settings.Format, outputPath, out var outputKind, out var format, out _);

            if (settings.Sheet)
            {
                var (factory, catalogueManager) = ProcessorFactoryBuilder.Build(
                    LuaEngineOption.Resolve(settings.LuaEngine),
                    CatalogueVersionOption.Resolve(settings.CatalogueVersion),
                    ChartThemeOption.Resolve(settings.ChartTheme));
                var createdProcessors = new List<IDatasetProcessor>(resolved.Count);
                var sheetSpecNames = new List<string>(resolved.Count);
                try
                {
                    foreach (var entry in resolved)
                    {
                        try
                        {
                            createdProcessors.Add(entry.CreateProcessor(factory));
                            sheetSpecNames.Add(entry.Spec);
                        }
                        catch (DatasetDecryptionException ex)
                        {
                            CliLog.Warn(LogCategories.Datasets, SkippedDataset.Protected(ex.DatasetPath, ex.DatasetPath, ex.Message).Warning);
                        }
                    }

                    if (createdProcessors.Count == 0)
                    {
                        AnsiConsole.MarkupLine("[red]None of the datasets could be opened.[/]");
                        return 2;
                    }

                    if (!string.IsNullOrWhiteSpace(settings.DisplayMode) &&
                        !sheetSpecNames.Any(s => s.Equals("S-411", StringComparison.OrdinalIgnoreCase)))
                    {
                        AnsiConsole.MarkupLine(
                            "[red]--display-mode is only supported for S-411 sea-ice datasets; none of the composited layers is S-411.[/]");
                        return 2;
                    }
                    TryParseDisplayMode(settings.DisplayMode, out var sheetDisplayModeId);

                    var sheetOptions = ChartSheetMetadataExtractor.Build(
                        createdProcessors,
                        primaryPath: null,
                        specSummary: string.Join(", ", sheetSpecNames),
                        palette: palette,
                        titleOverride: settings.Title,
                        magneticVariationOverride: settings.MagneticVariation,
                        dpi: settings.Dpi,
                        showCompassRose: !settings.NoCompassRose,
                        showScaleBar: !settings.NoScaleBar,
                        showTitleBlock: !settings.NoTitleBlock);

                    var innerRect = ChartSheetLayout.ComputeInnerMapRect(settings.Width, settings.Height, sheetOptions);
                    Viewport? innerViewport = ResolveViewport(settings, innerRect.Width, innerRect.Height);

                    using var sheetSources = StartSources(settings, innerViewport, out var sheetSourceError);
                    if (sheetSourceError is not null)
                    {
                        AnsiConsole.MarkupLineInterpolated($"[red]{sheetSourceError}[/]");
                        return 2;
                    }
                    var sheetOverlays = sheetSources?.Processors ?? [];
                    foreach (var overlay in sheetOverlays)
                        sheetSpecNames.Add(overlay.Spec.Name);

                    var allProcessors = new List<IDatasetProcessor>(createdProcessors.Count + sheetOverlays.Count);
                    allProcessors.AddRange(createdProcessors);
                    allProcessors.AddRange(sheetOverlays);

                    var hidden = ResolveHiddenCategories(settings);
                    var requests = new List<ChartPortrayalRequest>(allProcessors.Count);
                    foreach (var processor in allProcessors)
                    {
                        var ctx = RenderContextBuilder.Build(
                            processor,
                            palette,
                            settings.SymbolScale,
                            settings.TextScale,
                            settings.TimeStep,
                            hidden,
                            ResolveBasemap(settings),
                            sheetDisplayModeId,
                            innerViewport,
                            nationalLanguage: ResolveNationalLanguage(settings.NationalLanguage));
                        requests.Add(new ChartPortrayalRequest(processor, ctx));
                    }

                    RenderSheetFromRequests(
                        requests,
                        settings,
                        sheetOptions,
                        innerRect,
                        innerViewport,
                        ResolveBackground(settings) ?? DefaultSheetBackground(palette),
                        outputPath,
                        outputKind,
                        format);

                    string sheetFormatDesc = outputKind == RenderOutputKind.Pdf ? "PDF" : format.ToString();
                    AnsiConsole.MarkupLineInterpolated(
                        $"[green]Wrote[/] {outputPath} ([grey]{label} of {allProcessors.Count} layer(s): {string.Join(", ", sheetSpecNames)}; sheet, {sheetFormatDesc}, {settings.Width}x{settings.Height}[/])");
                    return 0;
                }
                finally
                {
                    foreach (var processor in createdProcessors)
                        (processor as IDisposable)?.Dispose();
                    catalogueManager.Dispose();
                }
            }

            var specNames = new List<string>(resolved.Count);
            var layers = new List<S100Layer>(resolved.Count);
            foreach (var entry in resolved)
            {
                S100Dataset dataset;
                try
                {
                    dataset = entry.OpenDataset();
                }
                catch (DatasetDecryptionException ex)
                {
                    // A wrong hardware ID shows only now; the other datasets still render.
                    CliLog.Warn(LogCategories.Datasets, SkippedDataset.Protected(ex.DatasetPath, ex.DatasetPath, ex.Message).Warning);
                    continue;
                }

                datasets.Add(dataset);
                layers.Add(new S100Layer { Dataset = dataset });
                specNames.Add(entry.Spec);
            }

            if (datasets.Count == 0)
            {
                AnsiConsole.MarkupLine("[red]None of the datasets could be opened.[/]");
                return 2;
            }

            if (!string.IsNullOrWhiteSpace(settings.DisplayMode) &&
                !specNames.Any(s => s.Equals("S-411", StringComparison.OrdinalIgnoreCase)))
            {
                AnsiConsole.MarkupLine(
                    "[red]--display-mode is only supported for S-411 sea-ice datasets; none of the composited layers is S-411.[/]");
                return 2;
            }
            TryParseDisplayMode(settings.DisplayMode, out var displayModeId);

            var options = new S100CompositeOptions
            {
                Width = settings.Width,
                Height = settings.Height,
                Palette = palette,
                ChartTheme = ChartThemeOption.Resolve(settings.ChartTheme),
                SymbolScale = settings.SymbolScale,
                TextScale = settings.TextScale,
                TimeStep = settings.TimeStep,
                Background = ResolveBackground(settings),
                HiddenCategories = ResolveHiddenCategories(settings),
                Viewport = ResolveViewport(settings),
                Basemap = ResolveBasemap(settings),
                DisplayModeId = displayModeId,
                Mariner = ResolveNationalLanguage(settings.NationalLanguage) is { } nationalLanguage
                    ? MarinerSettings.Default with { PreferredLanguages = PreferredLanguages.Of(nationalLanguage) }
                    : null,
            };

            // Data source design note D9: live sources, started for the
            // viewport and drawn above the datasets if they've data in time.
            using var sources = StartSources(settings, options.Viewport, out var sourceError);
            if (sourceError is not null)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]{sourceError}[/]");
                return 2;
            }
            var overlays = sources?.Processors ?? [];
            foreach (var processor in overlays)
                specNames.Add(processor.Spec.Name);

            using var renderer = new PngS100DatasetRenderer(
                LuaEngineOption.Resolve(settings.LuaEngine), CatalogueVersionOption.Resolve(settings.CatalogueVersion));
            byte[] png = renderer.RenderAsync(layers, overlays, options).GetAwaiter().GetResult();

            using var bitmap = SKBitmap.Decode(png)
                ?? throw new NotSupportedException("The composite renderer produced an image that could not be decoded.");

            if (outputKind == RenderOutputKind.Pdf)
            {
                WriteStandalonePdf(bitmap, outputPath, settings.Dpi, label);
                AnsiConsole.MarkupLineInterpolated(
                    $"[green]Wrote[/] {outputPath} ([grey]{label} of {layers.Count + overlays.Count} layer(s): {string.Join(", ", specNames)}; PDF, {bitmap.Width}x{bitmap.Height}[/])");
                return 0;
            }

            WriteImage(bitmap, outputPath, format, settings.Quality);

            AnsiConsole.MarkupLineInterpolated(
                $"[green]Wrote[/] {outputPath} ([grey]{label} of {layers.Count + overlays.Count} layer(s): {string.Join(", ", specNames)}; {format}, {bitmap.Width}x{bitmap.Height}[/])");
            return 0;
        }
        catch (Exception ex)
        {
            return HandleException(ex, settings.Debug);
        }
        finally
        {
            foreach (var dataset in datasets)
                dataset.Dispose();
        }
    }

    private static OneShotSources? StartSources(Settings settings, Viewport? viewport, out string? error)
    {
        error = null;
        if (settings.Sources.Length == 0 || viewport is null)
            return null;
        var area = new GeographicBounds(viewport.MinLongitude, viewport.MinLatitude, viewport.MaxLongitude, viewport.MaxLatitude);
        var (sources, problem) = OneShotSources.StartAsync(
                settings.Sources, SourceRegistry.CreateDefault(), area, TimeSpan.FromSeconds(settings.SourceTimeoutSeconds))
            .GetAwaiter().GetResult();
        if (problem is not null)
        {
            error = problem;
            return null;
        }
        CliLog.Warn(LogCategories.Sources, sources!.Warnings);
        return sources;
    }

    // The sub-layer keys of --show-layer, trimmed, without empty entries.
    internal static string[] ParseLayerKeys(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static RgbaColor? ResolveBackground(Settings settings)
    {
        if (settings.Background is not null && TryParseHexColor(settings.Background, out var bg))
            return bg;
        return null;
    }

    private static DrawingInstructionCategory ResolveHiddenCategories(Settings settings)
    {
        var hidden = DrawingInstructionCategory.None;
        if (settings.Hide is not null
            && TryParseHideCategories(settings.Hide, out var parsedHide, out _))
            hidden |= parsedHide;
        if (settings.NoText)
            hidden |= DrawingInstructionCategory.Text;
        return hidden;
    }

    private static BasemapKind ResolveBasemap(Settings settings)
        => TryParseBasemap(settings.Basemap, out var basemap) ? basemap : BasemapKind.None;

    private static Viewport? ResolveViewport(Settings settings) =>
        ResolveViewport(settings, settings.Width, settings.Height);

    private static Viewport? ResolveViewport(Settings settings, int width, int height)
    {
        if (!string.IsNullOrWhiteSpace(settings.BoundingBox)
            && CompositeViewportBuilder.TryParseDoubles(settings.BoundingBox, 4, out var bb))
        {
            return CompositeViewportBuilder.FromBoundingBox(
                bb[0], bb[1], bb[2], bb[3], width, height);
        }

        if (!string.IsNullOrWhiteSpace(settings.Center) && settings.Scale is { } scale
            && CompositeViewportBuilder.TryParseDoubles(settings.Center, 2, out var c))
        {
            return CompositeViewportBuilder.FromCenterScale(
                c[0], c[1], scale, width, height);
        }

        return null;
    }

    private static RenderContext BuildSingleRenderContext(
        IDatasetProcessor processor,
        Settings settings,
        PaletteType palette,
        DrawingInstructionCategory hidden,
        string? displayModeId,
        Viewport? viewport)
    {
        var renderContext = RenderContextBuilder.Build(
            processor, palette, settings.SymbolScale, settings.TextScale, settings.TimeStep, hidden,
            ResolveBasemap(settings), displayModeId, viewport,
            nationalLanguage: ResolveNationalLanguage(settings.NationalLanguage));
        if (settings.ShowLayer is { } shown)
        {
            renderContext = renderContext with
            {
                EcdisDisplay = (renderContext.EcdisDisplay ?? new EcdisDisplaySettings()) with
                {
                    LayerVisibility = ParseLayerKeys(shown).ToDictionary(key => key, _ => true, StringComparer.Ordinal),
                },
            };
        }

        return renderContext;
    }

    private static RgbaColor DefaultSheetBackground(PaletteType palette) => palette switch
    {
        PaletteType.Dusk => new RgbaColor(0x1E, 0x24, 0x2C, 255),
        PaletteType.Night => new RgbaColor(0x0C, 0x0F, 0x14, 255),
        _ => new RgbaColor(0xFA, 0xF8, 0xF2, 255),
    };

    private static void RenderSheetFromRequests(
        IReadOnlyList<ChartPortrayalRequest> requests,
        Settings settings,
        ChartSheetOptions sheetOptions,
        SKRectI innerRect,
        Viewport? explicitInnerViewport,
        RgbaColor background,
        string outputPath,
        RenderOutputKind outputKind,
        SKEncodedImageFormat imageFormat)
    {
        var compositor = ChartCompositorFactory.Create();
        var compositeOptions = new ChartCompositeOptions
        {
            Width = innerRect.Width,
            Height = innerRect.Height,
            Background = background,
            Viewport = explicitInnerViewport,
            Mariner = requests[0].Context.Mariner,
            HiddenCategories = ResolveHiddenCategories(settings),
            Basemap = ResolveBasemap(settings),
            HonorScaleVisibility = explicitInnerViewport is not null,
        };

        var inputs = ChartRenderer.PortrayAsync(requests).GetAwaiter().GetResult();
        var composition = compositor.PrepareAsync(inputs, compositeOptions).GetAwaiter().GetResult();
        var innerViewport = explicitInnerViewport ?? composition.FitViewport(innerRect.Width, innerRect.Height);
        var layout = ChartSheetLayout.Compute(settings.Width, settings.Height, innerViewport, sheetOptions);

        void DrawMap(SKCanvas canvas, SKRectI rect)
        {
            var bgColor = new SKColor(background.R, background.G, background.B, background.A);
            using (var bg = new SKPaint { Color = bgColor, Style = SKPaintStyle.Fill })
            {
                canvas.DrawRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), bg);
            }

            canvas.Save();
            canvas.Translate(rect.Left, rect.Top);
            composition.Draw(canvas, innerViewport, []);
            canvas.Restore();
        }

        if (outputKind == RenderOutputKind.Pdf)
        {
            using var stream = File.Create(outputPath);
            ChartSheetRenderer.RenderToPdf(stream, layout, sheetOptions, DrawMap);
            return;
        }

        using var sheetBitmap = ChartSheetRenderer.RenderToBitmap(layout, sheetOptions, DrawMap);
        WriteImage(sheetBitmap, outputPath, imageFormat, settings.Quality);
    }

    private static void WriteStandalonePdf(SKBitmap bitmap, string outputPath, float dpi, string title)
    {
        float scale = 72f / dpi;
        float pageWidthPt = bitmap.Width * scale;
        float pageHeightPt = bitmap.Height * scale;

        var metadata = new SKDocumentPdfMetadata
        {
            Title = title,
            Creator = "EncDotNet.S100",
            RasterDpi = dpi,
        };

        using var stream = File.Create(outputPath);
        using var document = SKDocument.CreatePdf(stream, metadata)
            ?? throw new NotSupportedException("SkiaSharp could not create a PDF document on this platform.");
        using var canvas = document.BeginPage(pageWidthPt, pageHeightPt);
        canvas.Scale(scale, scale);
        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, 0, 0);
        document.EndPage();
        document.Close();
    }

    internal static int HandleException(Exception ex, bool debug)
    {
        switch (ex)
        {
            case NotSupportedException:
                AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {CodedError.From(ex)}");
                if (debug) AnsiConsole.WriteException(ex);
                return 4;

            // Distinct from NotSupportedException: readers raise this for
            // recognised-but-not-yet-implemented product features. It does not
            // derive from NotSupportedException, so it
            // needs its own case to avoid the generic exit-1 path. See issue #253.
            case S100DatasetNotSupportedException:
                AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {CodedError.From(ex)}");
                if (debug) AnsiConsole.WriteException(ex);
                return 4;

            case S100DatasetSchemaException:
                AnsiConsole.MarkupLineInterpolated($"[yellow]Non-conforming dataset:[/] {CodedError.From(ex)}");
                if (debug) AnsiConsole.WriteException(ex);
                return 5;

            default:
                AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {CodedError.From(ex)}");
                if (debug) AnsiConsole.WriteException(ex);
                return 1;
        }
    }

    private static void WriteImage(SKBitmap bitmap, string outputPath, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new NotSupportedException(
                $"SkiaSharp could not encode the image as {format} on this platform.");
        using var stream = File.Create(outputPath);
        data.SaveTo(stream);
    }

    /// <summary>
    /// The kind of artifact <c>render</c> produces: a rasterised image, a
    /// single-page PDF document, or the S-100 Part 9 display list as JSON.
    /// </summary>
    internal enum RenderOutputKind
    {
        /// <summary>A rasterised image (png / jpeg / webp).</summary>
        Image,

        /// <summary>A single-page PDF document (<c>--format pdf</c> or <c>.pdf</c>).</summary>
        Pdf,

        /// <summary>The Part 9 display list serialized as JSON (<c>--format json</c>).</summary>
        DisplayList,
    }

    /// <summary>
    /// Resolves both the output <see cref="RenderOutputKind"/> and, for the image
    /// kind, the concrete <see cref="SKEncodedImageFormat"/> from an explicit
    /// <paramref name="format"/> option (when supplied) or the extension of
    /// <paramref name="outputPath"/>. The <c>json</c> token selects
    /// <see cref="RenderOutputKind.DisplayList"/>, <c>pdf</c> selects
    /// <see cref="RenderOutputKind.Pdf"/>, and image formats resolve through
    /// <see cref="TryResolveFormat"/>. Returns <see langword="false"/> with a
    /// populated <paramref name="error"/> when an explicit format conflicts with
    /// a recognised output extension or is unrecognised.
    /// </summary>
    internal static bool TryResolveOutput(
        string? format, string outputPath,
        out RenderOutputKind kind, out SKEncodedImageFormat imageFormat, out string error)
    {
        kind = RenderOutputKind.Image;
        imageFormat = SKEncodedImageFormat.Png;
        error = string.Empty;

        var ext = Path.GetExtension(outputPath).TrimStart('.');
        bool extIsImage = TryParseFormatToken(ext, out _);
        bool extIsPdf = IsPdfToken(ext);
        bool extIsJson = IsDisplayListToken(ext);

        if (!string.IsNullOrWhiteSpace(format))
        {
            if (IsDisplayListToken(format))
            {
                if (extIsImage || extIsPdf)
                {
                    error =
                        $"--format json conflicts with the output extension " +
                        $"'{Path.GetExtension(outputPath)}'. Use a non-image output " +
                        "extension (e.g. .json) to write a display list, or drop " +
                        "--format to render to the current extension.";
                    return false;
                }

                kind = RenderOutputKind.DisplayList;
                return true;
            }

            if (IsPdfToken(format))
            {
                if (extIsImage || extIsJson)
                {
                    error =
                        $"--format pdf conflicts with the output extension " +
                        $"'{Path.GetExtension(outputPath)}'. Use a .pdf extension " +
                        "or omit --format.";
                    return false;
                }

                kind = RenderOutputKind.Pdf;
                return true;
            }

            if (extIsPdf || extIsJson)
            {
                error =
                    $"--format {format} conflicts with the output extension " +
                    $"'{Path.GetExtension(outputPath)}'. Use a matching extension or omit --format.";
                return false;
            }

            return TryResolveFormat(format, outputPath, out imageFormat, out error);
        }

        if (extIsJson)
        {
            kind = RenderOutputKind.DisplayList;
            return true;
        }

        if (extIsPdf)
        {
            kind = RenderOutputKind.Pdf;
            return true;
        }

        return TryResolveFormat(format, outputPath, out imageFormat, out error);
    }

    private static bool IsDisplayListToken(string value) =>
        value.Trim().ToLowerInvariant() is "json";

    private static bool IsPdfToken(string value) =>
        value.Trim().ToLowerInvariant() is "pdf";

    /// <summary>
    /// Resolves the desired <see cref="SKEncodedImageFormat"/> from an explicit
    /// <paramref name="format"/> option when supplied, otherwise infers it from
    /// the extension of <paramref name="outputPath"/>, falling back to PNG when
    /// the extension is absent or unrecognised and no explicit format is given.
    /// Returns <see langword="false"/> with a populated <paramref name="error"/>
    /// when an explicit format is unrecognised or an explicit format conflicts
    /// with a recognised, differing output extension.
    /// </summary>
    internal static bool TryResolveFormat(
        string? format, string outputPath, out SKEncodedImageFormat resolved, out string error)
    {
        resolved = SKEncodedImageFormat.Png;
        error = string.Empty;

        var extKnown = TryParseFormatToken(
            Path.GetExtension(outputPath).TrimStart('.'), out var extFormat);

        if (!string.IsNullOrWhiteSpace(format))
        {
            if (!TryParseFormatToken(format, out resolved))
            {
                error = $"Unknown --format '{format}'. Use png, jpeg, webp, pdf, or json.";
                return false;
            }

            if (extKnown && extFormat != resolved)
            {
                error =
                    $"--format {resolved} conflicts with the output extension " +
                    $"'{Path.GetExtension(outputPath)}' ({extFormat}). " +
                    "Use a matching extension or omit --format.";
                return false;
            }

            return true;
        }

        if (extKnown)
            resolved = extFormat;

        return true;
    }

    private static bool TryParseFormatToken(string value, out SKEncodedImageFormat format)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "png": format = SKEncodedImageFormat.Png; return true;
            case "jpg":
            case "jpeg": format = SKEncodedImageFormat.Jpeg; return true;
            case "webp": format = SKEncodedImageFormat.Webp; return true;
            default: format = SKEncodedImageFormat.Png; return false;
        }
    }

    /// <summary>
    /// Parses a <c>--national-language</c> value: blank means "not set"
    /// (<see langword="null"/>); otherwise a three-letter ISO 639-2 code,
    /// returned in lower case as the portrayal catalogues compare it, with a
    /// bibliographic code mapped to its terminology code (<c>fre</c> →
    /// <c>fra</c>, S-100 Edition 5.2.1 uses ISO 639-2/T).
    /// </summary>
    internal static bool TryParseNationalLanguage(string? value, out string? language)
    {
        language = null;
        if (string.IsNullOrWhiteSpace(value))
            return true;

        if (!LanguageCodes.TryNormalize(value, out var code))
            return false;

        language = code;
        return true;
    }

    internal static string NationalLanguageError(string? value) =>
        $"Invalid --national-language '{value}'. Use a three-letter ISO 639-2 code, e.g. eng, fra or deu.";

    /// <summary>The validated <c>--national-language</c>, or <see langword="null"/> when not set.</summary>
    internal static string? ResolveNationalLanguage(string? value)
    {
        TryParseNationalLanguage(value, out var language);
        return language;
    }

    internal static bool TryParsePalette(string value, out PaletteType palette)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "day": palette = PaletteType.Day; return true;
            case "dusk": palette = PaletteType.Dusk; return true;
            case "night": palette = PaletteType.Night; return true;
            default: palette = PaletteType.Day; return false;
        }
    }

    internal static bool TryParseHexColor(string value, out RgbaColor color)
    {
        color = default;
        var hex = value.Trim().TrimStart('#');

        if (hex.Length is not (6 or 8))
            return false;

        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed))
            return false;

        byte r, g, b, a;
        if (hex.Length == 6)
        {
            r = (byte)((packed >> 16) & 0xFF);
            g = (byte)((packed >> 8) & 0xFF);
            b = (byte)(packed & 0xFF);
            a = 255;
        }
        else
        {
            a = (byte)((packed >> 24) & 0xFF);
            r = (byte)((packed >> 16) & 0xFF);
            g = (byte)((packed >> 8) & 0xFF);
            b = (byte)(packed & 0xFF);
        }

        color = new RgbaColor(r, g, b, a);
        return true;
    }

    /// <summary>
    /// Parses a comma-separated list of drawing-instruction category tokens
    /// (e.g. <c>"text,points"</c>) into a <see cref="DrawingInstructionCategory"/>
    /// flags value. Tokens are case-insensitive and accept both singular and
    /// plural forms (e.g. <c>text</c>, <c>label</c>, <c>labels</c>; <c>point</c>
    /// or <c>points</c>; etc.). Returns <see langword="false"/> on the first
    /// unrecognised token; the offending token is returned via
    /// <paramref name="badToken"/>.
    /// </summary>
    internal static bool TryParseHideCategories(
        string value, out DrawingInstructionCategory categories, out string badToken)
    {
        categories = DrawingInstructionCategory.None;
        badToken = string.Empty;

        foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "text":
                case "texts":
                case "label":
                case "labels":
                    categories |= DrawingInstructionCategory.Text;
                    break;
                case "point":
                case "points":
                case "symbol":
                case "symbols":
                    categories |= DrawingInstructionCategory.Points;
                    break;
                case "line":
                case "lines":
                    categories |= DrawingInstructionCategory.Lines;
                    break;
                case "area":
                case "areas":
                case "fill":
                case "fills":
                    categories |= DrawingInstructionCategory.Areas;
                    break;
                default:
                    badToken = raw;
                    categories = DrawingInstructionCategory.None;
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Parses the <c>--display-mode</c> token (case-insensitive) into the
    /// spec-native S-411 display-mode id declared in the portrayal catalogue.
    /// Accepts <c>ice-concentration</c>, <c>ice-sod</c> and
    /// <c>ice-navigational</c> (plus the bare <c>concentration</c>/<c>sod</c>/
    /// <c>navigational</c> aliases). A <c>null</c>/empty value maps to
    /// <see langword="null"/> (each catalogue's default mode). Note:
    /// <c>ice-navigational</c> is a provisional concentration-derived preview,
    /// not a POLARIS/RIO navigational-risk computation.
    /// </summary>
    internal static bool TryParseDisplayMode(string? value, out string? displayModeId)
        => S411DisplayModes.TryParseToken(value, out displayModeId);

    /// <summary>
    /// Parses the <c>--display-mode</c> option for a single dataset. Enforces
    /// that the option is only meaningful for S-411 (issue #416): supplying it
    /// for any other product is a user error. Returns <see langword="false"/>
    /// with <paramref name="error"/> set on rejection.
    /// </summary>
    private static bool TryResolveDisplayModeId(
        Settings settings, string specName, out string? displayModeId, out string? error)
    {
        displayModeId = null;
        error = null;
        if (string.IsNullOrWhiteSpace(settings.DisplayMode))
            return true;

        if (!specName.Equals("S-411", StringComparison.OrdinalIgnoreCase))
        {
            error = $"--display-mode is only supported for S-411 sea-ice datasets, not {specName}.";
            return false;
        }

        TryParseDisplayMode(settings.DisplayMode, out displayModeId);
        return true;
    }

    /// <summary>
    /// Parses the <c>--basemap</c> token (case-insensitive) into a
    /// <see cref="BasemapKind"/>. Accepts <c>none</c> and <c>offline</c>; a
    /// <c>null</c>/empty value maps to <see cref="BasemapKind.None"/>.
    /// </summary>
    internal static bool TryParseBasemap(string? value, out BasemapKind basemap)
    {
        basemap = BasemapKind.None;
        if (string.IsNullOrWhiteSpace(value))
            return true;

        switch (value.Trim().ToLowerInvariant())
        {
            case "none":
            case "off":
                basemap = BasemapKind.None;
                return true;
            case "offline":
            case "land":
                basemap = BasemapKind.Offline;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Parses the <c>--only</c> value into a set of normalized product
    /// specification tokens (hyphenation and case removed, e.g. <c>S-101</c> and
    /// <c>s101</c> both normalize to <c>S101</c>). Returns <see langword="false"/>
    /// when the value contains no non-empty tokens.
    /// </summary>
    internal static bool TryParseOnlySpecs(string value, out IReadOnlySet<string> specs)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(ExchangeSetLayerResolution.NormalizeSpec(raw));

        specs = set;
        return set.Count > 0;
    }
}
