using System.Collections.Concurrent;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using EncDotNet.S100.Scripting;
using SkiaSharp;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure.Tiles;

/// <summary>The EPSG:3857 area to tile; <c>MaxX</c> may lie past +180° for data crossing the antimeridian.</summary>
internal readonly record struct TileArea(double MinX, double MinY, double MaxX, double MaxY);

/// <summary>
/// Where and how a tile set is rendered: the area, the zoom range, and the
/// latitude each zoom level's scale is measured at.
/// </summary>
internal sealed record TileLayout(TileArea Area, double ReferenceLatitude, int MinZoom, int MaxZoom, ChartTileOptions TileOptions)
{
    /// <summary>
    /// This layout with tiles drawn at <paramref name="pixelRatio"/> image
    /// pixels per tile pixel (2 for 512-pixel "@2x" tiles of the same grid);
    /// this layout itself when it already draws at that ratio.
    /// </summary>
    public TileLayout AtPixelRatio(int pixelRatio) =>
        pixelRatio == TileOptions.PixelRatio
            ? this
            : this with
            {
                TileOptions = new ChartTileOptions
                {
                    PixelRatio = pixelRatio,
                    ReferenceLatitude = TileOptions.ReferenceLatitude,
                    Background = TileOptions.Background,
                },
            };

    /// <summary>The WGS-84 bounds of the area, the full longitude range when it wraps the antimeridian.</summary>
    public (double West, double South, double East, double North) Bounds
    {
        get
        {
            var (west, south) = WebMercator.ToLonLat(Area.MinX, Area.MinY);
            var (east, north) = WebMercator.ToLonLat(Area.MaxX, Area.MaxY);
            if (Area.MaxX - Area.MinX >= WebMercator.Circumference || Area.MinX < -XyzTileGrid.Extent || Area.MaxX > XyzTileGrid.Extent)
                return (-180, south, 180, north);
            return (west, south, east, north);
        }
    }
}

/// <summary>
/// Datasets opened for tiling (issues #847, #865): the processors
/// <c>tiles export</c> and <c>tiles serve</c> portray, and the
/// <see cref="TileScene"/> each palette is rendered from.
/// </summary>
internal sealed class TileRenderSession : IDisposable
{
    /// <summary>The deepest zoom a default (derived) zoom range reaches.</summary>
    private const int DefaultZoomCeiling = 18;

    private readonly TilesRenderSettings _settings;
    private readonly DatasetChanges? _changes;
    private readonly IDisposable _catalogueManager;
    private readonly IDisposable? _resolution;
    private readonly List<IDatasetProcessor> _processors;

    // Portrayal is serialised: the processors are shared by every palette's
    // scene and every zoom level's coverage portrayal.
    private readonly Lock _portrayGate = new();

    // The portrayal of each dataset that doesn't vary with time, per palette:
    // reused by every time step's scene.
    // Keyed by the mariner settings too (MarinerStyle.Key), as they change the portrayal.
    private readonly Dictionary<(PaletteType Palette, string Mariner, int Index), VectorPortrayalResult> _timelessPortrayals = [];

    // Each dataset's steps and time semantics, by input index; null for one
    // that doesn't vary with time.
    private readonly DatasetTiming?[] _timings;

    // The S-124 warnings, read on the first time asked for (issue #1499),
    // and the parts left out at the last instant asked for: a client asks
    // for many tiles at one time.
    private readonly Lazy<SessionWarnings?> _warnings;
    private volatile WarningsAtInstant? _lastWarnings;

    private TileRenderSession(
        TilesRenderSettings settings,
        IDisposable catalogueManager,
        IDisposable? resolution,
        List<IDatasetProcessor> processors,
        IReadOnlyList<string> specs,
        IReadOnlyList<string>? names = null,
        IReadOnlyList<string>? paths = null,
        DatasetChanges? changes = null,
        IReadOnlyList<SkippedDataset>? skipped = null)
    {
        _settings = settings;
        Skipped = skipped ?? [];
        _changes = changes;
        _catalogueManager = catalogueManager;
        _resolution = resolution;
        _processors = processors;
        Specs = specs;
        Names = names ?? specs;
        Paths = paths ?? Names;
        TryParseImage(settings, out var format);
        Format = format;
        Times = processors
            .OfType<ITimeAwareDatasetProcessor>()
            .SelectMany(p => p.AvailableTimes)
            .Select(AsUtc)
            .Distinct()
            .Order()
            .ToArray();
        _timings = [.. processors.Select(DatasetTiming.Of)];
        _warnings = new Lazy<SessionWarnings?>(ReadWarnings);
        DatasetFingerprints = [.. Paths.Select(DatasetFingerprint)];
    }

    /// <summary>
    /// Each dataset's <see cref="DatasetFingerprint"/> as it was opened, in
    /// input order: a reload compares them to tell which datasets changed (issue #1583).
    /// </summary>
    public IReadOnlyList<string> DatasetFingerprints { get; }

    /// <summary>The product specification of each dataset, in input order.</summary>
    public IReadOnlyList<string> Specs { get; }

    /// <summary>
    /// The datasets found but not opened (issue #1583): unreadable,
    /// protected, unsupported or missing, with why. Only a folder or an
    /// exchange set skips a dataset; a dataset named on its own that can't be
    /// opened fails the session instead.
    /// </summary>
    public IReadOnlyList<SkippedDataset> Skipped { get; }

    /// <summary>The changes to the start-up datasets opened (issue #1494); <see langword="null"/> for none.</summary>
    public DatasetChanges? Changes => _changes;

    /// <summary>The file name of each dataset, in input order.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The full path of each dataset, in input order.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>The tile encoding.</summary>
    public TileImageFormat Format { get; }

    /// <summary>The opened datasets, in input order, as <see cref="Names"/> and <see cref="Specs"/> list them.</summary>
    public IReadOnlyList<IDatasetProcessor> Processors => _processors;

    /// <summary>
    /// Opens and checks the datasets <paramref name="settings"/> names. On
    /// failure, prints why and returns a non-zero exit code with
    /// <paramref name="session"/> <see langword="null"/>.
    /// </summary>
    /// <param name="settings">The command's settings.</param>
    /// <param name="session">The opened datasets, or <see langword="null"/> on failure.</param>
    /// <param name="changes">Datasets added to and removed from those <paramref name="settings"/> names while serving (issue #1494); <see langword="null"/> for none.</param>
    public static int TryOpen(TilesRenderSettings settings, out TileRenderSession? session, DatasetChanges? changes = null)
    {
        session = null;
        var (factory, catalogueManager) = ProcessorFactoryBuilder.Build(
            LuaEngineOption.Resolve(settings.LuaEngine), CatalogueVersionOption.Resolve(settings.CatalogueVersion));
        IDisposable? resolution = null;
        var processors = new List<IDatasetProcessor>();
        var specsOpened = new List<string>();
        var namesOpened = new List<string>();
        var pathsOpened = new List<string>();
        var skipped = new List<SkippedDataset>();
        bool opened = false;
        try
        {
            IReadOnlyList<(string Path, string Spec, bool ApplyUpdates)> inputs;
            bool applyUpdates = !settings.NoUpdates;
            string? folder = settings.FolderSource;
            if (folder is not null)
            {
                // A folder of datasets, as s100 mcp serve reads one: loose cells keep
                // their sibling S-101 updates; cells in an S-100 exchange set don't.
                var resolved = DatasetInputResolver.Resolve(folder, [], null, settings.Only, skipped, out resolution);
                foreach (var skip in skipped)
                    Console.Error.WriteLine(skip.Warning);
                inputs = resolved
                    .Select(i => (i.Path, i.Spec, applyUpdates && !IsInsideExchangeSet(i.Path, folder)))
                    .ToList();
            }
            else if (settings.IsExchangeSet)
            {
                IReadOnlySet<string>? only = null;
                if (settings.Only is not null && RenderCommand.TryParseOnlySpecs(settings.Only, out var specs))
                    only = specs;

                var exchangeSet = ExchangeSetLayerResolution.Resolve(settings.ExchangeSetSource!, only);
                resolution = exchangeSet;
                foreach (var warning in exchangeSet.Warnings)
                    Console.Error.WriteLine(warning);
                skipped.AddRange(exchangeSet.Skipped);
                inputs = exchangeSet.Layers.Select(l => (l.Path, l.Spec, false)).ToList();
            }
            else
            {
                var paths = settings.IsComposite ? settings.Layers : [settings.Input!];
                var resolved = new List<(string, string, bool)>();
                foreach (var path in paths)
                {
                    var spec = DatasetPipelineFactory.DetectProductSpec(path);
                    if (spec is null)
                    {
                        UnrecognizedDatasetMessage.Write(path);
                        return 2;
                    }

                    resolved.Add((path, spec, applyUpdates));
                }

                inputs = resolved;
            }

            if (changes is { IsEmpty: false } && !changes.TryApply(ref inputs, applyUpdates))
                return 2;

            if (inputs.Count == 0 && changes is { IsEmpty: false })
            {
                // Every dataset was removed while serving (issue #1601).
                AnsiConsole.MarkupLine("[grey]Every dataset has been removed; there is nothing to open.[/]");
                return 2;
            }

            if (inputs.Count == 0)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]No renderable datasets were found in:[/] {folder ?? settings.ExchangeSetSource}");
                return 2;
            }

            if (!string.IsNullOrWhiteSpace(settings.DisplayMode)
                && !inputs.Any(i => i.Spec.Equals("S-411", StringComparison.OrdinalIgnoreCase)))
            {
                AnsiConsole.MarkupLine("[red]--display-mode is only supported for S-411 sea-ice datasets; none of the inputs is S-411.[/]");
                return 2;
            }

            // With --bbox, a dataset wholly outside the area its tiles cover is
            // closed before it is portrayed: in a large folder most datasets are,
            // and their portrayals would hold most of the memory (#1464).
            double[]? box = settings.BoundingBox is not null
                && CompositeViewportBuilder.TryParseDoubles(settings.BoundingBox, 4, out var parsedBox)
                    ? parsedBox
                    : null;

            foreach (var (path, spec, applyInputUpdates) in inputs)
            {
                IDatasetProcessor processor;
                try
                {
                    processor = DatasetProcessorLoader.Create(factory, spec, path, noUpdates: !applyInputUpdates);
                }
                catch (Exception e) when (folder is not null && e is not OperationCanceledException)
                {
                    // In a folder, one unreadable dataset doesn't stop the rest.
                    var failed = SkippedDataset.FailedToOpen(Path.GetFullPath(path), spec, e.Message);
                    Console.Error.WriteLine(failed.Warning);
                    skipped.Add(failed);
                    continue;
                }

                if (processor.VersionAssessment?.IsWarning == true)
                    Console.Error.WriteLine(processor.VersionAssessment.BuildMessage());
                if (processor is not (IVectorPortrayalSource or ICoveragePortrayalSource))
                {
                    (processor as IDisposable)?.Dispose();
                    if (folder is not null)
                    {
                        var untiled = SkippedDataset.NotTileable(Path.GetFullPath(path), spec);
                        Console.Error.WriteLine(untiled.Warning);
                        skipped.Add(untiled);
                        continue;
                    }

                    AnsiConsole.MarkupLineInterpolated($"[red]Tiling is not supported for {spec}:[/] {path}");
                    return 3;
                }

                processors.Add(processor);
                specsOpened.Add(spec);
                namesOpened.Add(Path.GetFileName(path));
                pathsOpened.Add(Path.GetFullPath(path));
            }

            int outside = 0;
            if (box is not null)
            {
                var filter = FilterBox(box, settings.MinZoom ?? LowestDefaultZoom(processors, box));
                var crs = new EncDotNet.S100.Crs.ProjNet.ProjNetCrsTransformFactory();
                for (int i = processors.Count - 1; i >= 0; i--)
                {
                    if (!IsOutside(processors[i], filter, crs))
                        continue;

                    (processors[i] as IDisposable)?.Dispose();
                    processors.RemoveAt(i);
                    specsOpened.RemoveAt(i);
                    namesOpened.RemoveAt(i);
                    pathsOpened.RemoveAt(i);
                    outside++;
                }
            }

            if (outside > 0)
                Console.Error.WriteLine($"Left out {outside} dataset(s) outside --bbox.");

            if (processors.Count == 0 && outside > 0)
            {
                AnsiConsole.MarkupLine("[red]No dataset covers --bbox.[/]");
                return 2;
            }

            if (processors.Count == 0)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]No datasets that can be tiled were found in:[/] {folder ?? settings.ExchangeSetSource}");
                return 2;
            }

            session = new TileRenderSession(settings, catalogueManager, resolution, processors, specsOpened, namesOpened, pathsOpened, changes, skipped);
            opened = true;
            return 0;
        }
        finally
        {
            if (!opened)
            {
                foreach (var processor in processors)
                    (processor as IDisposable)?.Dispose();
                resolution?.Dispose();
                catalogueManager.Dispose();
            }
        }
    }

    /// <summary>
    /// The WGS-84 box a dataset must reach to draw in a tile that covers
    /// <paramref name="box"/>: the box grown to whole tiles, and one more ring
    /// of tiles for symbols and text drawn past a dataset's extent, at the
    /// lowest zoom written. Without <c>--min-zoom</c> that zoom isn't known
    /// until the datasets are portrayed, so two levels below the zoom at which
    /// the box fits in one tile stands in for it.
    /// </summary>
    internal static double[] FilterBox(double[] box, int? minZoom)
    {
        if (box[0] > box[2] || box[0] < -180 || box[2] > 180)
            return box;

        double west = box[0], south = box[1], east = box[2], north = box[3];
        if (west > east || west < -180 || east > 180)
            return box;

        var (minX, minY) = WebMercator.FromLonLat(west, Math.Max(south, -WebMercator.MaxLatitude));
        var (maxX, maxY) = WebMercator.FromLonLat(east, Math.Min(north, WebMercator.MaxLatitude));
        double span = Math.Max(maxX - minX, maxY - minY);
        int extentZoom = span > 0
            ? Math.Clamp((int)Math.Floor(Math.Log2(2.0 * XyzTileGrid.Extent / span)), 0, XyzTileGrid.MaxZoom)
            : DefaultZoomCeiling;
        int zoom = Math.Clamp(minZoom ?? extentZoom - 2, 0, XyzTileGrid.MaxZoom);

        double tile = 2.0 * XyzTileGrid.Extent / (1 << zoom);
        double Down(double v) => (Math.Floor((v + XyzTileGrid.Extent) / tile) - 1) * tile - XyzTileGrid.Extent;
        double Up(double v) => (Math.Ceiling((v + XyzTileGrid.Extent) / tile) + 1) * tile - XyzTileGrid.Extent;
        double Clamp(double v) => Math.Clamp(v, -XyzTileGrid.Extent, XyzTileGrid.Extent);

        var (grownWest, grownSouth) = WebMercator.ToLonLat(Clamp(Down(minX)), Clamp(Down(minY)));
        var (grownEast, grownNorth) = WebMercator.ToLonLat(Clamp(Up(maxX)), Clamp(Up(maxY)));
        return
        [
            grownWest,
            grownSouth <= -WebMercator.MaxLatitude + 1e-9 ? -90 : grownSouth,
            grownEast,
            grownNorth >= WebMercator.MaxLatitude - 1e-9 ? 90 : grownNorth,
        ];
    }

    /// <summary>
    /// The lowest zoom the default zoom range can start at for
    /// <paramref name="processors"/> and <paramref name="box"/>: the zoom of
    /// the coarsest cell minimum display scale any of them declares, as
    /// <see cref="ResolveZoomRange"/> derives it once they're portrayed. Over
    /// every dataset, so it's no higher than the range of those left after
    /// filtering. <see langword="null"/>, for the stand-in zoom, when a
    /// dataset declares no scale (coverages, GML products), since its
    /// portrayal may still set one.
    /// </summary>
    internal static int? LowestDefaultZoom(IReadOnlyList<IDatasetProcessor> processors, double[] box)
    {
        int coarsest = 0;
        foreach (var processor in processors)
        {
            if (processor.Metadata.DisplayScale?.Minimum is not int scale || scale <= 0)
                return null;
            coarsest = Math.Max(coarsest, scale);
        }

        if (coarsest == 0)
            return null;

        var (_, minY) = WebMercator.FromLonLat(0, Math.Clamp(box[1], -WebMercator.MaxLatitude, WebMercator.MaxLatitude));
        var (_, maxY) = WebMercator.FromLonLat(0, Math.Clamp(box[3], -WebMercator.MaxLatitude, WebMercator.MaxLatitude));
        // The latitude ResolveLayout measures scales at: the box's middle in Web Mercator.
        double referenceLatitude = WebMercator.ToLonLat(0, (minY + maxY) / 2.0).Latitude;
        return XyzTileGrid.ZoomForScaleDenominator(coarsest, referenceLatitude);
    }

    /// <summary>
    /// True when <paramref name="processor"/>'s extent is known and lies wholly
    /// outside the WGS-84 box <c>west, south, east, north</c>. A box or an
    /// extent that crosses the antimeridian, or reaches past ±180°, is never
    /// outside, so nothing that might show is left out.
    /// </summary>
    internal static bool IsOutside(IDatasetProcessor processor, double[] box, ICrsTransformFactory crs)
    {
        BoundingBox? extent;
        try
        {
            extent = processor.Metadata.GetGeographicExtent(crs);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false;
        }

        if (extent is null)
            return false;

        double west = box[0], south = box[1], east = box[2], north = box[3];
        if (west > east || west < -180 || east > 180
            || extent.WestLongitude > extent.EastLongitude
            || extent.WestLongitude < -180 || extent.EastLongitude > 180)
        {
            return false;
        }

        return extent.EastLongitude < west || extent.WestLongitude > east
            || extent.NorthLatitude < south || extent.SouthLatitude > north;
    }

    /// <summary>
    /// Portrays the datasets in <paramref name="palette"/> (or the
    /// <c>--palette</c> option) and prepares the composite each zoom level is
    /// rendered from.
    /// </summary>
    /// <param name="palette">The palette; <see langword="null"/> for <c>--palette</c>.</param>
    /// <param name="time">
    /// The time drawn (<see cref="TimeChoice.Time"/>), each time-varying
    /// dataset being portrayed at its own step nearest it unless
    /// <paramref name="steps"/> says otherwise; <see langword="null"/> for <c>--time-step</c>.
    /// </param>
    /// <param name="steps">
    /// The step each dataset draws, by input index (<see cref="TimeChoice.Steps"/>):
    /// a time-varying dataset without one is left out. <see langword="null"/>
    /// for each dataset's step nearest <paramref name="time"/>.
    /// </param>
    /// <param name="mariner">
    /// Mariner settings over the start-up ones (issue #1493); <see langword="null"/>
    /// for the start-up ones alone.
    /// </param>
    /// <param name="hiddenWarnings">
    /// The S-124 warning parts left out, by input index
    /// (<see cref="TimeChoice.HiddenWarnings"/>); <see langword="null"/> to draw every warning.
    /// </param>
    /// <param name="datasets">
    /// The datasets drawn, by input index: those of one WMTS layer (issue #1495);
    /// <see langword="null"/> for all of them.
    /// </param>
    public TileScene Prepare(string? palette = null, DateTime? time = null, IReadOnlyList<DateTime?>? steps = null, MarinerStyle? mariner = null, IReadOnlyList<IReadOnlySet<string>?>? hiddenWarnings = null, IReadOnlySet<int>? datasets = null)
    {
        lock (_portrayGate)
            return PrepareLocked(palette, time, steps, mariner, hiddenWarnings, datasets);
    }

    /// <summary>
    /// What draws at <paramref name="instant"/>: each time-varying dataset
    /// picks its own step by its <see cref="ITimeAwareDatasetProcessor.TimeSemantics"/>,
    /// as the viewer's map does (issue #1676, <see cref="SelectStep"/>). S-124
    /// warnings draw only when in force at the instant (issue #1499), as the
    /// viewer's map draws them at its view time (<see cref="NavigationalWarningSet.IsDrawnAt"/>).
    /// </summary>
    /// <param name="instant">The time asked for.</param>
    /// <param name="strict">Whether <c>--strict-time</c> applies.</param>
    /// <param name="datasets">
    /// The datasets of one WMTS layer (issue #1495), by input index, whose
    /// own time steps the instant snaps to and whose alone are judged;
    /// <see langword="null"/> for all of them.
    /// </param>
    public TimeChoice ChooseTime(DateTime instant, bool strict, IReadOnlySet<int>? datasets = null)
    {
        var choice = ChooseStep(instant, strict, datasets);
        return WarningsAt(AsUtc(instant)) is { } warnings
            && (datasets is null || datasets.Any(i => warnings.Hidden![i] is not null))
            ? choice with
            {
                HiddenWarnings = warnings.Hidden,
                Variant = Hash((choice.Variant ?? "-") + "|" + warnings.Signature),
            }
            : choice;
    }

    /// <summary>The steps drawn at <paramref name="instant"/>, before warnings are judged (<see cref="ChooseTime"/>).</summary>
    private TimeChoice ChooseStep(DateTime instant, bool strict, IReadOnlySet<int>? datasets)
    {
        instant = AsUtc(instant);
        var steps = new DateTime?[_processors.Count];
        bool timed = false, continuous = false, drawsSomething = false;
        DateTime? latest = null;
        for (int i = 0; i < _processors.Count; i++)
        {
            if (datasets is not null && !datasets.Contains(i))
                continue;

            if (_timings[i] is not { } timing)
            {
                drawsSomething = true;
                continue;
            }

            timed = true;
            continuous |= timing.Semantics.Selection == TimeStepSelection.Continuous;
            steps[i] = SelectStep(i, instant, strict);
            if (steps[i] is { } step)
            {
                drawsSomething = true;
                if (latest is not { } later || step > later)
                    latest = step;
            }
        }

        if (!timed)
            return new TimeChoice(null);

        // The time the scene is kept under: the time itself, to the minute,
        // when a dataset draws continuously; otherwise the latest step drawn,
        // so times that draw the same steps share a scene and its tiles.
        var times = datasets is null ? Times : TimesOf(datasets);
        var at = continuous
            ? TimeStepSelector.ToMinute(instant)
            : latest ?? RenderContextBuilder.Nearest(times, instant);

        // When every dataset draws its step nearest that time, the scene and
        // tiles are those of that time alone, as before issue #1676.
        bool differs = false;
        for (int i = 0; i < _processors.Count; i++)
        {
            if (_timings[i] is { } timing && (datasets is null || datasets.Contains(i)))
                differs |= steps[i] != RenderContextBuilder.Nearest(timing.Steps, at);
        }

        if (!differs)
            return new TimeChoice(at, steps);

        // A short, stable name for the steps, for cache keys and file names.
        var signature = string.Join('.', steps.Select(s => s is { } t ? t.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-"));
        return new TimeChoice(at, steps, Hash(signature), !drawsSomething);
    }

    /// <summary>
    /// The step the dataset at <paramref name="index"/> draws at
    /// <paramref name="instant"/>, by its <see cref="ITimeAwareDatasetProcessor.TimeSemantics"/>
    /// (<see cref="TimeStepSelector"/>), or <see langword="null"/> when it
    /// draws nothing then or doesn't vary with time:
    /// <list type="bullet">
    /// <item><see cref="TimeStepSelection.Continuous"/>: the instant itself, to
    /// the minute. Outside its range the dataset draws only what doesn't move
    /// with time (a storm's cone and track).</item>
    /// <item><see cref="TimeStepSelection.AtOrBefore"/>: the latest step at or
    /// before the instant, never a later one; nothing before the first step.</item>
    /// <item><see cref="TimeStepSelection.Nearest"/>: the nearest step.</item>
    /// </list>
    /// Without <paramref name="strict"/> a step is held however far away; with
    /// it (<c>--strict-time</c>), only within the dataset's validity
    /// (<see cref="TimeStepSelector.ToleranceOf"/>), as in the viewer.
    /// </summary>
    /// <param name="index">The dataset's input index.</param>
    /// <param name="instant">The time asked for.</param>
    /// <param name="strict">Whether <c>--strict-time</c> applies.</param>
    internal DateTime? SelectStep(int index, DateTime instant, bool strict)
    {
        if (_timings[index] is not { } timing)
            return null;

        var tolerance = strict ? timing.Tolerance : TimeSpan.MaxValue;
        return TimeStepSelector.Select(timing.Steps, timing.Semantics.Selection, tolerance, AsUtc(instant));
    }

    /// <summary>
    /// The time semantics of the dataset at <paramref name="index"/> and the
    /// span it draws something tied to a time in with <c>--strict-time</c>
    /// (<see cref="TimeStepSelector.RangeOf"/>), or <see langword="null"/>
    /// when it doesn't vary with time.
    /// </summary>
    /// <param name="index">The dataset's input index.</param>
    internal (TimeSemantics Semantics, DateTime Start, DateTime End)? TimingOf(int index) =>
        _timings[index] is { } timing && TimeStepSelector.RangeOf(timing.Semantics, timing.Steps) is { } range
            ? (timing.Semantics, range.Start, range.End)
            : null;

    /// <summary>The name a selection is given in JSON: <c>nearest</c>, <c>atOrBefore</c> or <c>continuous</c>.</summary>
    /// <param name="selection">The selection.</param>
    internal static string SelectionName(TimeStepSelection selection) => selection switch
    {
        TimeStepSelection.AtOrBefore => "atOrBefore",
        TimeStepSelection.Continuous => "continuous",
        _ => "nearest",
    };

    /// <summary>A short, stable name for <paramref name="signature"/>: 16 lowercase hexadecimal characters.</summary>
    private static string Hash(string signature) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(signature)), 0, 8);

    /// <summary>
    /// The S-124 warning parts not drawn at <paramref name="instant"/>, by
    /// input index, or <see langword="null"/> when every part is drawn (or
    /// there are none). A part is drawn when
    /// <see cref="NavigationalWarningSet.IsDrawnAt"/> says so for the set of
    /// every S-124 dataset served, so cancellations and in-force bulletins
    /// count, as in the viewer; warnings not yet in force aren't drawn.
    /// </summary>
    internal WarningsAtInstant? WarningsAt(DateTime instant)
    {
        if (_warnings.Value is not { } warnings)
            return null;
        if (_lastWarnings is { } last && last.Instant == instant)
            return last.Hidden is null ? null : last;

        var at = new DateTimeOffset(AsUtc(instant));
        var hidden = new IReadOnlySet<string>?[_processors.Count];
        var signature = new System.Text.StringBuilder();
        for (int i = 0; i < hidden.Length; i++)
        {
            if (warnings.Parts[i] is not { Count: > 0 } parts)
                continue;

            var left = parts
                .Where(p => !warnings.Set.IsDrawnAt(p.Warning, at, showNotYetInForce: false))
                .Select(p => p.FeatureRef)
                .ToHashSet(StringComparer.Ordinal);
            if (left.Count == 0)
                continue;

            hidden[i] = left;
            signature.Append(i).Append(':').AppendJoin(',', left.Order(StringComparer.Ordinal)).Append(';');
        }

        var result = new WarningsAtInstant(instant, signature.Length == 0 ? null : hidden, signature.ToString());
        _lastWarnings = result;
        return result.Hidden is null ? null : result;
    }

    /// <summary>
    /// Reads the parts and messages of every S-124 dataset, as the viewer's
    /// Navigational warnings panel does; <see langword="null"/> when there are none.
    /// </summary>
    private SessionWarnings? ReadWarnings()
    {
        lock (_portrayGate)
        {
            var parts = new IReadOnlyList<NavigationalWarningFeature>?[_processors.Count];
            var messages = new List<NavigationalWarningInfo>();
            for (int i = 0; i < _processors.Count; i++)
            {
                if (!string.Equals(Specs[i], "S-124", StringComparison.OrdinalIgnoreCase))
                    continue;

                NavigationalWarningInfo? message;
                try
                {
                    parts[i] = _processors[i].GetNavigationalWarnings();
                    message = _processors[i].GetNavigationalWarningMessage();
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // A malformed dataset is drawn as it is, every warning.
                    parts[i] = null;
                    continue;
                }

                // A cancellation or bulletin may have no parts, yet ends others.
                if (message is not null)
                    messages.Add(message);
                else
                    messages.AddRange(parts[i]!.Select(p => p.Warning));
            }

            return parts.Any(p => p is { Count: > 0 }) ? new SessionWarnings(new NavigationalWarningSet(messages), parts) : null;
        }
    }

    /// <summary>The S-124 warnings served: their set and each dataset's parts, by input index.</summary>
    private sealed record SessionWarnings(NavigationalWarningSet Set, IReadOnlyList<NavigationalWarningFeature>?[] Parts);

    /// <summary>
    /// Each time-varying dataset and the step it draws in <paramref name="choice"/>,
    /// <see langword="null"/> when it has no data then.
    /// </summary>
    /// <param name="choice">What draws.</param>
    /// <param name="datasets">The datasets of one WMTS layer, by input index; <see langword="null"/> for all.</param>
    public IEnumerable<(string Name, string Spec, DateTime? Step, TimeStepSelection Selection)> DescribeTime(TimeChoice choice, IReadOnlySet<int>? datasets = null)
    {
        for (int i = 0; i < _processors.Count; i++)
        {
            if (_timings[i] is not { } timing || (datasets is not null && !datasets.Contains(i)))
                continue;

            var step = choice.Steps is { } steps
                ? steps[i]
                : choice.Time is { } at ? RenderContextBuilder.Nearest(timing.Steps, at) : null;
            yield return (Names[i], Specs[i], step, timing.Semantics.Selection);
        }
    }

    /// <summary>
    /// Every time step of the time-varying datasets (S-104, S-111, …), in UTC,
    /// ascending and without duplicates; empty when none of them varies.
    /// </summary>
    public IReadOnlyList<DateTime> Times { get; }

    /// <summary>
    /// The time steps of the time-varying datasets among <paramref name="datasets"/>
    /// (by input index), in UTC, ascending and without duplicates.
    /// </summary>
    public IReadOnlyList<DateTime> TimesOf(IReadOnlySet<int> datasets) =>
        [.. datasets.Where(i => i >= 0 && i < _processors.Count)
            .Select(i => _processors[i])
            .OfType<ITimeAwareDatasetProcessor>()
            .SelectMany(p => p.AvailableTimes)
            .Select(AsUtc)
            .Distinct()
            .Order()];

    /// <summary>
    /// <paramref name="time"/> as UTC. Dataset time steps are UTC; one read
    /// without a kind is taken as UTC, not converted from local time.
    /// </summary>
    internal static DateTime AsUtc(DateTime time) => time.Kind switch
    {
        DateTimeKind.Unspecified => DateTime.SpecifyKind(time, DateTimeKind.Utc),
        DateTimeKind.Local => time.ToUniversalTime(),
        _ => time,
    };

    private static bool VariesWithTime(IDatasetProcessor processor) =>
        processor is ITimeAwareDatasetProcessor timeAware && timeAware.AvailableTimes.Count > 0;

    private TileScene PrepareLocked(string? palette, DateTime? time, IReadOnlyList<DateTime?>? steps, MarinerStyle? marinerStyle, IReadOnlyList<IReadOnlySet<string>?>? hiddenWarnings, IReadOnlySet<int>? datasets)
    {
        RenderCommand.TryParsePalette(palette ?? _settings.Palette, out var parsedPalette);
        RenderCommand.TryParseBasemap(_settings.Basemap, out var basemap);
        RenderCommand.TryParseDisplayMode(_settings.DisplayMode, out var displayModeId);
        var hidden = HiddenCategories(_settings);
        var nationalLanguage = RenderCommand.ResolveNationalLanguage(_settings.NationalLanguage);
        var effectiveMariner = marinerStyle is null ? _settings.MarinerStyle : marinerStyle.Over(_settings.MarinerStyle);
        string marinerKey = effectiveMariner.Key;
        var mariner = effectiveMariner.ToMarinerSettings(nationalLanguage);
        // Only when chosen, so the processors keep their own defaults otherwise.
        var contextMariner = effectiveMariner.IsEmpty ? null : mariner;
        var ecdisDisplay = effectiveMariner.ToEcdisDisplay();

        RenderContext ContextFor(IDatasetProcessor processor, Viewport? viewport)
        {
            var context = RenderContextBuilder.Build(
                processor, parsedPalette, _settings.SymbolScale, _settings.TextScale, _settings.TimeStep, hidden,
                displayModeId: displayModeId, viewport: viewport, instant: time,
                nationalLanguage: nationalLanguage, mariner: contextMariner, ecdisDisplay: ecdisDisplay);
            if (hiddenWarnings?[_processors.IndexOf(processor)] is { } hiddenParts)
                context = context with { HiddenFeatures = hiddenParts };
            return steps is not null && VariesWithTime(processor)
                ? context with { TimeStep = steps[_processors.IndexOf(processor)] }
                : context;
        }

        // Warnings left out at a time are portrayed for it, not cached.
        bool Timeless(int index) => !VariesWithTime(_processors[index]) && hiddenWarnings?[index] is null;

        // With --strict-time, a time-varying dataset without a step at the
        // time asked for is left out; so is one outside the layer drawn.
        bool Drawn(int index) =>
            (datasets is null || datasets.Contains(index))
            && (steps is null || !VariesWithTime(_processors[index]) || steps[index] is not null);

        // Vector products portray once, independent of the viewport; coverage
        // products portray here without a viewport (the full grid) to find the
        // extent, and again for each zoom level (TileScene.RendererFor). The
        // datasets still to portray run in parallel on the work scheduler.
        var inputs = new ChartCompositeInput[_processors.Count];
        var pending = new List<(int Index, ChartPortrayalRequest Request)>();
        bool hasCoverage = false;
        for (int i = 0; i < _processors.Count; i++)
        {
            if (!Drawn(i))
                continue;

            var processor = _processors[i];
            if (processor is IVectorPortrayalSource
                && Timeless(i)
                && _timelessPortrayals.TryGetValue((parsedPalette, marinerKey, i), out var cached))
            {
                inputs[i] = ChartCompositeInput.ForVector(cached);
                continue;
            }

            hasCoverage |= processor is not IVectorPortrayalSource;
            pending.Add((i, new ChartPortrayalRequest(processor, ContextFor(processor, null))));
        }

        var portrayed = ChartRenderer.PortrayAsync([.. pending.Select(p => p.Request)]).GetAwaiter().GetResult();
        for (int p = 0; p < pending.Count; p++)
        {
            int i = pending[p].Index;
            inputs[i] = portrayed[p];
            if (portrayed[p].Vector is { } vector && Timeless(i))
                _timelessPortrayals[(parsedPalette, marinerKey, i)] = vector;
        }

        // Datasets left out by --strict-time or the layer are left out of the scene too.
        var drawn = Enumerable.Range(0, _processors.Count).Where(Drawn).ToArray();
        IReadOnlyList<IDatasetProcessor> sceneProcessors = drawn.Length == _processors.Count ? _processors : [.. drawn.Select(i => _processors[i])];
        if (drawn.Length != _processors.Count)
            inputs = [.. drawn.Select(i => inputs[i])];

        var vectorResults = inputs.Select(input => input.Vector).OfType<VectorPortrayalResult>().ToList();
        var options = new ChartCompositeOptions
        {
            Background = Background(_settings),
            Mariner = mariner,
            HiddenCategories = hidden,
            Basemap = basemap,
            HonorScaleVisibility = true,
            EnableSeamWrap = false,
            KeepAreaSymbolsInView = false,
        };

        return new TileScene(sceneProcessors, inputs, vectorResults, hasCoverage, ChartCompositorFactory.Create(), options, ContextFor, _portrayGate);
    }

    /// <summary>
    /// Resolves the area to tile and its zoom range from a prepared scene, or
    /// <see langword="null"/> when the datasets have no geometry and no
    /// <c>--bbox</c> is given.
    /// </summary>
    /// <param name="scene">The prepared datasets.</param>
    /// <param name="referenceLatitude">
    /// The latitude zoom levels' scales are measured at; <see langword="null"/>
    /// for the middle of the area. <c>tiles serve --manage-datasets</c> keeps
    /// the first one, so adding a dataset doesn't change the others' tiles.
    /// </param>
    public TileLayout? ResolveLayout(TileScene scene, double? referenceLatitude = null)
    {
        if (!TryResolveArea(_settings, scene.Scene, out var area))
            return null;

        referenceLatitude ??= WebMercator.ToLonLat(0, (area.MinY + area.MaxY) / 2.0).Latitude;
        var (minZoom, maxZoom) = ResolveZoomRange(_settings, scene.VectorResults, area, referenceLatitude.Value);
        var tileOptions = new ChartTileOptions
        {
            PixelRatio = _settings.TileSize / XyzTileGrid.TileSize,
            ReferenceLatitude = referenceLatitude.Value,
            Background = Background(_settings),
        };
        return new TileLayout(area, referenceLatitude.Value, minZoom, maxZoom, tileOptions);
    }

    /// <summary>Encodes a rendered tile in the session's format and quality.</summary>
    public byte[] Encode(ChartTile tile)
    {
        var encodeFormat = Format switch
        {
            TileImageFormat.Jpeg => SKEncodedImageFormat.Jpeg,
            TileImageFormat.Webp => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Png,
        };
        using var data = tile.Bitmap.Encode(encodeFormat, _settings.Quality)
            ?? throw new NotSupportedException($"SkiaSharp could not encode a tile as {encodeFormat} on this platform.");
        return data.ToArray();
    }

    /// <summary>The display settings baked into the tiles, as tile-set metadata records them.</summary>
    /// <param name="referenceLatitude">The latitude the zoom levels' scales are given at.</param>
    /// <param name="palette">The palette; <see langword="null"/> for <c>--palette</c>.</param>
    /// <param name="time">The time step; <see langword="null"/> for <c>--time-step</c>.</param>
    /// <param name="mariner">Mariner settings over the start-up ones; <see langword="null"/> for those alone.</param>
    public Dictionary<string, string> DescribeSettings(double referenceLatitude, string? palette = null, DateTime? time = null, MarinerStyle? mariner = null)
    {
        var description = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["generator"] = "s100 " + CliVersionInfo.FromAssembly(typeof(TileRenderSession).Assembly).InformationalVersion,
            ["palette"] = (palette ?? _settings.Palette).Trim().ToLowerInvariant(),
            ["symbolScale"] = _settings.SymbolScale.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["textScale"] = _settings.TextScale.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["timeStep"] = _settings.TimeStep.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["basemap"] = _settings.Basemap.Trim().ToLowerInvariant(),
            ["scaleLatitude"] = referenceLatitude.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
        };
        var hidden = HiddenCategories(_settings);
        if (hidden != DrawingInstructionCategory.None)
            description["hidden"] = hidden.ToString();
        if (RenderCommand.ResolveNationalLanguage(_settings.NationalLanguage) is { } nationalLanguage)
            description["nationalLanguage"] = nationalLanguage;
        if (!string.IsNullOrWhiteSpace(_settings.DisplayMode))
            description["displayMode"] = _settings.DisplayMode.Trim().ToLowerInvariant();
        var effectiveMariner = mariner is null ? _settings.MarinerStyle : mariner.Over(_settings.MarinerStyle);
        foreach (var (name, value) in effectiveMariner.Describe())
            description[name] = value;
        if (time is { } at)
            description["time"] = FormatTime(at);
        return description;
    }

    /// <summary>A time step as ISO 8601 UTC, e.g. <c>2026-10-10T06:00:00Z</c>.</summary>
    public static string FormatTime(DateTime time) =>
        AsUtc(time).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// A fingerprint of everything that decides what the tiles look like: the
    /// <c>s100</c> version, every input file's path, size and write time
    /// (including sibling update files, and the whole of an exchange set or
    /// folder, so adding or removing a file changes it), and
    /// the options that change pixels. A persisted tile cache is kept per
    /// fingerprint, so tiles are only reused for the same data and settings.
    /// The palette is not included; it is part of each tile's key.
    /// </summary>
    /// <returns>32 lowercase hexadecimal characters.</returns>
    public string Fingerprint() => Fingerprint(_settings, _changes);

    /// <summary>
    /// The <see cref="Fingerprint()"/> of the datasets <paramref name="settings"/>
    /// name, without opening them: only their files' paths, sizes and write
    /// times are read.
    /// </summary>
    /// <param name="settings">The command's settings.</param>
    /// <param name="changes">Datasets added and removed while serving (issue #1494); <see langword="null"/> for none.</param>
    public static string Fingerprint(TilesRenderSettings settings, DatasetChanges? changes = null)
    {
        var text = SettingsText(settings);
        void Line(string name, object? value) =>
            text.Append(name).Append('=').Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)).Append('\n');

        foreach (var file in InputFiles(settings))
            FileLine(text, file);

        // Only when there are any, so fingerprints without them still match.
        if (changes is { IsEmpty: false })
        {
            foreach (var added in changes.Added)
            {
                foreach (var file in DatasetFiles(added))
                    FileLine(text, file);
            }

            foreach (var removed in changes.Removed)
                Line("removed", removed);

            // The layers clients put datasets in (issue #1495) change those layers' tiles.
            foreach (var (path, layer) in changes.Layers)
                Line("layer", path + "=" + layer);
        }

        return Hash(text);
    }

    /// <summary>
    /// A fingerprint of the options that change pixels and the <c>s100</c>
    /// version, without any input file: what every dataset's tiles share
    /// (<see cref="DatasetTileKeys"/>).
    /// </summary>
    internal string SettingsFingerprint() => Hash(SettingsText(_settings));

    /// <summary>A fingerprint of one dataset's files: its own and its sibling files' paths, sizes and write times.</summary>
    internal static string DatasetFingerprint(string path)
    {
        var text = new System.Text.StringBuilder();
        foreach (var file in DatasetFiles(path))
            FileLine(text, file);
        return Hash(text);
    }

    private static string Hash(System.Text.StringBuilder text)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexStringLower(hash, 0, 16);
    }

    private static void FileLine(System.Text.StringBuilder text, string file)
    {
        var info = new FileInfo(file);
        text.Append("file=").Append($"{info.FullName}|{(info.Exists ? info.Length : -1)}|{(info.Exists ? info.LastWriteTimeUtc.Ticks : 0)}").Append('\n');
    }

    private static System.Text.StringBuilder SettingsText(TilesRenderSettings settings)
    {
        TryParseImage(settings, out var format);
        var text = new System.Text.StringBuilder();
        void Line(string name, object? value) =>
            text.Append(name).Append('=').Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)).Append('\n');

        Line("generator", CliVersionInfo.FromAssembly(typeof(TileRenderSession).Assembly).InformationalVersion);
        Line("format", format);
        Line("quality", settings.Quality);
        Line("tileSize", settings.TileSize);
        Line("symbolScale", settings.SymbolScale);
        Line("textScale", settings.TextScale);
        Line("timeStep", settings.TimeStep);
        Line("background", settings.Background?.Trim().ToLowerInvariant());
        Line("hidden", HiddenCategories(settings));
        Line("basemap", settings.Basemap.Trim().ToLowerInvariant());
        Line("displayMode", settings.DisplayMode?.Trim().ToLowerInvariant());
        Line("bbox", settings.BoundingBox);
        Line("only", settings.Only);
        Line("noUpdates", settings.NoUpdates);
        Line("metatile", settings.Metatile);
        Line("luaEngine", LuaEngineKinds.GetName(LuaEngineOption.Resolve(settings.LuaEngine)));
        // Only when set, so fingerprints from before the options existed still match.
        if (CatalogueVersionOption.Resolve(settings.CatalogueVersion) is { Kind: not CatalogueEditionPolicyKind.Latest } catalogueEdition)
            Line("catalogueVersion", catalogueEdition);
        if (RenderCommand.ResolveNationalLanguage(settings.NationalLanguage) is { } nationalLanguage)
            Line("nationalLanguage", nationalLanguage);
        if (!settings.MarinerStyle.IsEmpty)
            Line("mariner", settings.MarinerStyle.Key);
        return text;
    }

    /// <summary>
    /// The files the tiles are made from, in input order: each dataset with
    /// its sibling files (S-101 and S-57 update files share its name), or every
    /// file of an exchange set.
    /// </summary>
    private static IEnumerable<string> InputFiles(TilesRenderSettings settings)
    {
        if (settings.FolderSource is { } folder)
            return FolderFiles(Path.GetFullPath(folder), settings.FingerprintExcludedFolder);

        if (settings.IsExchangeSet)
        {
            var source = Path.GetFullPath(settings.ExchangeSetSource!);
            var root = Directory.Exists(source) ? source
                : source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? null
                : Path.GetDirectoryName(source);
            return root is null
                ? [source]
                : Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        }

        var files = new List<string>();
        foreach (var path in settings.IsComposite ? settings.Layers : [settings.Input!])
            files.AddRange(DatasetFiles(path));

        return files;
    }

    /// <summary>A dataset file and its sibling files (S-101 and S-57 update files share its name).</summary>
    private static List<string> DatasetFiles(string path)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        var stem = Path.GetFileNameWithoutExtension(full);
        List<string> files = [full];
        files.AddRange(Directory.EnumerateFiles(directory, stem + ".*")
            .Where(f => !string.Equals(f, full, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal));
        return files;
    }

    /// <summary>
    /// Every file in a folder of datasets, recursively and in a stable order,
    /// so a file added to it or removed from it changes the fingerprint.
    /// Hidden files and folders are skipped, as the folder's datasets are found,
    /// and so is <paramref name="excluded"/> (a tile cache kept inside it).
    /// </summary>
    private static List<string> FolderFiles(string root, string? excluded)
    {
        var excludedFull = excluded is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(excluded));
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            if (excludedFull is not null && string.Equals(directory, excludedFull, StringComparison.Ordinal))
                continue;
            try
            {
                files.AddRange(Directory.EnumerateFiles(directory, "*", options));
                foreach (var child in Directory.EnumerateDirectories(directory, "*", options))
                    pending.Push(child);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A folder removed while it was read: the next check sees the change.
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    /// <summary>
    /// Whether <paramref name="path"/> lies in an S-100 exchange set nested in
    /// <paramref name="root"/> (a folder between them holding a <c>CATALOG.XML</c>).
    /// </summary>
    private static bool IsInsideExchangeSet(string path, string root)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        for (var directory = Path.GetDirectoryName(Path.GetFullPath(path));
             directory is not null && directory.Length > rootFull.Length;
             directory = Path.GetDirectoryName(directory))
        {
            if (ExchangeSetInput.LooksLikeExchangeSet(directory))
                return true;
        }

        return false;
    }

    public void Dispose()
    {
        foreach (var processor in _processors)
            (processor as IDisposable)?.Dispose();
        _resolution?.Dispose();
        _catalogueManager.Dispose();
    }

    /// <summary>
    /// Resolves the zoom range: explicit options win; otherwise the coarsest
    /// cell minimum display scale sets the lowest zoom and one level past the
    /// finest compilation scale sets the highest, falling back to the extent
    /// (fit in about one tile, then six levels deeper) for data without them.
    /// </summary>
    internal static (int Min, int Max) ResolveZoomRange(
        TilesRenderSettings settings, IReadOnlyList<VectorPortrayalResult> vectorResults, TileArea area, double referenceLatitude)
    {
        double span = Math.Max(area.MaxX - area.MinX, area.MaxY - area.MinY);
        int extentZoom = span > 0
            ? Math.Clamp((int)Math.Floor(Math.Log2(2.0 * XyzTileGrid.Extent / span)), 0, XyzTileGrid.MaxZoom)
            : DefaultZoomCeiling;

        var minimumScales = vectorResults
            .Select(r => r.CellMinimumDisplayScale)
            .OfType<int>()
            .Where(s => s > 0)
            .ToList();
        var compilationScales = vectorResults
            .Select(r => r.CellCompilationScale ?? r.CellMinimumDisplayScale)
            .OfType<int>()
            .Where(s => s > 0)
            .ToList();

        int defaultMin = minimumScales.Count > 0
            ? XyzTileGrid.ZoomForScaleDenominator(minimumScales.Max(), referenceLatitude)
            : extentZoom;
        int defaultMax = compilationScales.Count > 0
            ? XyzTileGrid.ZoomForScaleDenominator(compilationScales.Min(), referenceLatitude) + 1
            : Math.Min(defaultMin + 6, DefaultZoomCeiling);

        int min = settings.MinZoom ?? Math.Min(defaultMin, settings.MaxZoom ?? defaultMin);
        int max = settings.MaxZoom ?? Math.Max(Math.Min(defaultMax, XyzTileGrid.MaxZoom), min);
        return (min, Math.Max(min, max));
    }

    private static bool TryResolveArea(TilesRenderSettings settings, ChartComposition scene, out TileArea area)
    {
        if (settings.BoundingBox is not null
            && CompositeViewportBuilder.TryParseDoubles(settings.BoundingBox, 4, out var bb))
        {
            var (minX, minY) = WebMercator.FromLonLat(bb[0], Math.Max(bb[1], -WebMercator.MaxLatitude));
            var (maxX, maxY) = WebMercator.FromLonLat(bb[2], Math.Min(bb[3], WebMercator.MaxLatitude));
            area = new TileArea(minX, minY, maxX, maxY);
            return true;
        }

        if (scene.TryGetWorldBounds(out double sMinX, out double sMinY, out double sMaxX, out double sMaxY))
        {
            area = new TileArea(
                sMinX,
                Math.Max(sMinY, -XyzTileGrid.Extent),
                sMaxX,
                Math.Min(sMaxY, XyzTileGrid.Extent));
            return true;
        }

        area = default;
        return false;
    }

    private static DrawingInstructionCategory HiddenCategories(TilesRenderSettings settings)
    {
        var hidden = DrawingInstructionCategory.None;
        if (settings.Hide is not null && RenderCommand.TryParseHideCategories(settings.Hide, out var parsed, out _))
            hidden |= parsed;
        if (settings.NoText)
            hidden |= DrawingInstructionCategory.Text;
        return hidden;
    }

    private static RgbaColor Background(TilesRenderSettings settings) =>
        settings.Background is not null && RenderCommand.TryParseHexColor(settings.Background, out var color)
            ? color
            : RgbaColor.Transparent;

    private static void TryParseImage(TilesRenderSettings settings, out TileImageFormat format) =>
        TilesExportCommand.TryParseImageFormat(settings.Format, out format);
}

/// <summary>
/// The datasets portrayed in one palette, prepared as a composite. Hands out a
/// <see cref="ChartTileRenderer"/> per zoom level, portraying coverage
/// products again for each so grid sampling and arrow density suit it.
/// <see cref="RendererFor"/> may be called concurrently.
/// </summary>
internal sealed class TileScene
{
    /// <summary>The widest coverage portrayal viewport per axis, in pixels.</summary>
    private const int MaxCoverageViewportPixels = 1 << 20;

    private readonly IReadOnlyList<IDatasetProcessor> _processors;
    private readonly ChartCompositeInput[] _inputs;
    private readonly bool _hasCoverage;
    private readonly ChartCompositor _compositor;
    private readonly ChartCompositeOptions _options;
    private readonly Func<IDatasetProcessor, Viewport?, RenderContext> _contextFor;
    private readonly Lock _portrayGate;
    private readonly ConcurrentDictionary<int, Lazy<ChartComposition>> _zoomScenes = new();
    private readonly ConcurrentDictionary<(int Zoom, int PixelRatio), Lazy<ChartTileRenderer>> _renderers = new();

    internal TileScene(
        IReadOnlyList<IDatasetProcessor> processors,
        ChartCompositeInput[] inputs,
        IReadOnlyList<VectorPortrayalResult> vectorResults,
        bool hasCoverage,
        ChartCompositor compositor,
        ChartCompositeOptions options,
        Func<IDatasetProcessor, Viewport?, RenderContext> contextFor,
        Lock portrayGate)
    {
        _processors = processors;
        _inputs = inputs;
        VectorResults = vectorResults;
        _hasCoverage = hasCoverage;
        _compositor = compositor;
        _options = options;
        _contextFor = contextFor;
        _portrayGate = portrayGate;
        Scene = compositor.PrepareAsync(inputs, options).GetAwaiter().GetResult();
    }

    /// <summary>The composite of the datasets' full-extent portrayal.</summary>
    public ChartComposition Scene { get; }

    /// <summary>The vector datasets' portrayal results (for their display scales).</summary>
    public IReadOnlyList<VectorPortrayalResult> VectorResults { get; }

    /// <summary>Each dataset's full-extent portrayal, by input index; read for its legend rows (<see cref="TileLegend"/>).</summary>
    public IReadOnlyList<ChartCompositeInput?> Inputs => _inputs;

    /// <summary>
    /// The declared data coverage (<c>DataCoverage</c>, or S-57 <c>M_COVR</c>)
    /// of <paramref name="processor"/>'s portrayal in this scene; empty when it
    /// declares none, isn't a vector dataset or isn't in the scene.
    /// </summary>
    public IReadOnlyList<EncDotNet.S100.DataModel.CoverageArea> CoverageOf(IDatasetProcessor processor)
    {
        for (int i = 0; i < _processors.Count; i++)
        {
            if (ReferenceEquals(_processors[i], processor))
                return _inputs[i]?.Vector?.CoverageAreas ?? [];
        }

        return [];
    }

    /// <summary>
    /// The renderer for <paramref name="zoom"/> at the pixel ratio of
    /// <paramref name="layout"/>'s tile options, created once per zoom level
    /// and pixel ratio. Coverage portrayal for the level runs on the work
    /// scheduler, so call this from outside a scheduler job; it is shared by
    /// the pixel ratios, as it depends on the zoom level alone.
    /// </summary>
    public ChartTileRenderer RendererFor(int zoom, TileLayout layout) =>
        _renderers.GetOrAdd((zoom, layout.TileOptions.PixelRatio), _ => new Lazy<ChartTileRenderer>(() => new ChartTileRenderer(
            SceneFor(zoom, layout),
            layout.TileOptions))).Value;

    /// <summary>The composite drawn at <paramref name="zoom"/>: coverage portrayed again for the level, or the full-extent scene.</summary>
    private ChartComposition SceneFor(int zoom, TileLayout layout) =>
        !_hasCoverage
            ? Scene
            : _zoomScenes.GetOrAdd(zoom, z => new Lazy<ChartComposition>(() =>
                _compositor.PrepareAsync(PortrayCoverageForZoom(layout, z), _options).GetAwaiter().GetResult())).Value;

    /// <summary>
    /// Re-portrays each coverage input for one zoom level, against a viewport
    /// covering the whole tiled area at that zoom's resolution, so grid sampling
    /// and arrow density match the tiles. Vector inputs are reused.
    /// </summary>
    private ChartCompositeInput[] PortrayCoverageForZoom(TileLayout layout, int zoom)
    {
        var area = layout.Area;
        double resolution = XyzTileGrid.Resolution(zoom);
        var (minLon, minLat) = WebMercator.ToLonLat(area.MinX, area.MinY, clampLatitude: false);
        var (maxLon, maxLat) = WebMercator.ToLonLat(area.MaxX, area.MaxY, clampLatitude: false);
        var viewport = new Viewport
        {
            MinLongitude = minLon,
            MaxLongitude = maxLon,
            MinLatitude = minLat,
            MaxLatitude = maxLat,
            WidthPixels = (int)Math.Clamp(Math.Ceiling((area.MaxX - area.MinX) / resolution), 1, MaxCoverageViewportPixels),
            HeightPixels = (int)Math.Clamp(Math.Ceiling((area.MaxY - area.MinY) / resolution), 1, MaxCoverageViewportPixels),
            ScaleDenominator = XyzTileGrid.ScaleDenominator(zoom, layout.ReferenceLatitude),
        };

        var zoomInputs = _inputs.ToArray();
        lock (_portrayGate)
        {
            var coverage = Enumerable.Range(0, _processors.Count)
                .Where(i => _processors[i] is ICoveragePortrayalSource)
                .ToArray();
            var portrayed = ChartRenderer.PortrayAsync(
                    [.. coverage.Select(i => new ChartPortrayalRequest(_processors[i], _contextFor(_processors[i], viewport)))])
                .GetAwaiter().GetResult();
            for (int c = 0; c < coverage.Length; c++)
                zoomInputs[coverage[c]] = portrayed[c];
        }

        return zoomInputs;
    }
}

/// <summary>
/// What draws at a time asked for (<see cref="TileRenderSession.ChooseTime"/>).
/// </summary>
/// <param name="Time">
/// The time the scene is kept under: the time asked for, to the minute, when a
/// dataset draws continuously, otherwise the latest step drawn (or the entry of
/// <see cref="TileRenderSession.Times"/> nearest the time asked for when none
/// draws); <see langword="null"/> for <c>--time-step</c>.
/// </param>
/// <param name="Steps">
/// With <c>--strict-time</c>, when some dataset draws other than at its step
/// nearest <paramref name="Time"/>: the step each dataset draws, by input
/// index, <see langword="null"/> for one that draws nothing (or doesn't vary
/// with time). Otherwise <see langword="null"/>.
/// </param>
/// <param name="Variant">Tells apart choices with the same <paramref name="Time"/> and different <paramref name="Steps"/>; <see langword="null"/> without them.</param>
/// <param name="Empty">Whether nothing draws at all.</param>
/// <param name="HiddenWarnings">
/// The S-124 warning parts not in force at the time asked for, by input
/// index (issue #1499), <see langword="null"/> for a dataset that draws all
/// of its own; <see langword="null"/> when every warning draws.
/// <paramref name="Variant"/> then tells the warnings drawn apart too.
/// </param>
internal sealed record TimeChoice(DateTime? Time, IReadOnlyList<DateTime?>? Steps = null, string? Variant = null, bool Empty = false, IReadOnlyList<IReadOnlySet<string>?>? HiddenWarnings = null);

/// <summary>The S-124 warning parts left out at <paramref name="Instant"/> (<see cref="TileRenderSession.WarningsAt"/>).</summary>
/// <param name="Instant">The time asked for, in UTC.</param>
/// <param name="Hidden">The parts left out, by input index; <see langword="null"/> when every part draws.</param>
/// <param name="Signature">A stable text of <paramref name="Hidden"/>, for cache keys.</param>
internal sealed record WarningsAtInstant(DateTime Instant, IReadOnlyList<IReadOnlySet<string>?>? Hidden, string Signature);

/// <summary>
/// How a time-varying dataset of a <see cref="TileRenderSession"/> picks its
/// step (issue #1676): its steps in UTC, its time semantics and their tolerance.
/// </summary>
/// <param name="Steps">The steps, in UTC, ascending and distinct.</param>
/// <param name="Semantics">The dataset's <see cref="ITimeAwareDatasetProcessor.TimeSemantics"/>.</param>
/// <param name="Tolerance">How far from the time asked for a step may be with <c>--strict-time</c> (<see cref="TimeStepSelector.ToleranceOf"/>).</param>
internal sealed record DatasetTiming(IReadOnlyList<DateTime> Steps, TimeSemantics Semantics, TimeSpan Tolerance)
{
    /// <summary>The timing of <paramref name="processor"/>, or <see langword="null"/> when it doesn't vary with time.</summary>
    /// <param name="processor">The dataset.</param>
    public static DatasetTiming? Of(IDatasetProcessor processor)
    {
        if (processor is not ITimeAwareDatasetProcessor { AvailableTimes.Count: > 0 } timeAware)
            return null;

        DateTime[] steps = [.. timeAware.AvailableTimes.Select(TileRenderSession.AsUtc).Distinct().Order()];
        var semantics = timeAware.TimeSemantics;
        return new DatasetTiming(steps, semantics, TimeStepSelector.ToleranceOf(semantics, steps));
    }
}
