using System.Globalization;
using System.Text;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// The text formats of <c>s100 s102 convert</c>: ESRI ASCII grids and XYZ,
/// gridded or binned (#1846). <see cref="EsriAsciiGridReader"/>,
/// <see cref="XyzReader"/> and <see cref="SoundingBinner"/> do the work;
/// this part checks the options these formats need and writes the result.
/// </summary>
/// <remarks>
/// Neither format states a sign, a vertical datum or a date, so
/// <c>--positive</c> and <c>--vertical-datum</c> are required and the issue
/// date defaults to today. The horizontal CRS comes from a sidecar
/// <c>.prj</c> file when one identifies it, else <c>--horizontal-crs</c>.
/// </remarks>
internal sealed partial class S102ConvertCommand
{
    private const string EsriAsciiGridName = "ESRI ASCII grid";
    private const string XyzName = "XYZ file";

    private static readonly string[] EsriAsciiGridKeys =
        ["ncols", "nrows", "xllcorner", "xllcenter", "yllcorner", "yllcenter", "cellsize", "dx", "dy", "nodata_value"];

    private static int ConvertEsriAsciiGrid(S102ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        if ((RefuseGridOptions(settings, $"An {EsriAsciiGridName}", positive: false) ?? RefuseBand(settings, $"an {EsriAsciiGridName}")) is { } refused)
            return refused;
        if (RequireTextOptions(settings, $"An {EsriAsciiGridName}") is not { } positive)
            return 2;

        SurveyGrid grid;
        try
        {
            grid = EsriAsciiGridReader.Read(settings.SourcePath, positive, cancellationToken);
        }
        catch (GridFileFormatException ex)
        {
            return Malformed(settings, ex);
        }

        return WriteGrid(settings, grid, EsriAsciiGridName, $"{EsriAsciiGridName}, {grid.Rows} rows x {grid.Columns} columns");
    }

    private static int ConvertXyz(S102ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        if (RefuseBand(settings, $"an {XyzName}") is { } refused)
            return refused;
        if (RequireTextOptions(settings, $"An {XyzName}") is not { } positive)
            return 2;

        XyzScan scan;
        try
        {
            scan = XyzReader.Scan(settings.SourcePath, cancellationToken);
        }
        catch (GridFileFormatException ex)
        {
            return Malformed(settings, ex);
        }

        double? cellSize = settings.CellSizeValue;
        if (cellSize is null && scan.Lattice is null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] The {scan.PointCount} points in {settings.SourcePath} don't lie on a regular grid. Give --cell-size <SIZE> to bin them into square cells, in the CRS's units (such as --cell-size 4 for 4 m UTM cells), and optionally --statistic shoalest|mean|deepest.");
            return 2;
        }

        if (RequireCrs(settings, scan.HorizontalCrs, scan.HorizontalReferenceSystem, XyzName) is null)
            return 2;

        SurveyGrid grid;
        try
        {
            grid = scan.ToSurveyGrid(positive, cellSize, settings.StatisticValue, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {ex.Message} Give --cell-size <SIZE>.");
            return 2;
        }
        catch (ArgumentOutOfRangeException ex) when (ex.ParamName == "cellSize")
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] --cell-size {Format(cellSize ?? 0)} gives more than {SurveyGrid.MaxCells} cells over the points' extent ({Format(scan.MinX)}, {Format(scan.MinY)}) to ({Format(scan.MaxX)}, {Format(scan.MaxY)}); use a larger cell size.");
            return 2;
        }
        catch (GridFileFormatException ex)
        {
            return Malformed(settings, ex);
        }

        var layout = grid.Statistic is { } statistic
            ? $"{grid.PointCount} points binned into {Format(grid.SpacingX)} x {Format(grid.SpacingY)} cells ({statistic.ToString().ToLowerInvariant()}), {grid.Rows} rows x {grid.Columns} columns"
            : $"{grid.PointCount} points on a regular grid {Format(grid.SpacingX)} x {Format(grid.SpacingY)} apart, {grid.Rows} rows x {grid.Columns} columns";
        return WriteGrid(settings, grid, XyzName, $"XYZ, {layout}");
    }

    private static int WriteGrid(S102ConvertCommandSettings settings, SurveyGrid grid, string formatName, string sourceSummary)
    {
        if (RequireCrs(settings, grid.HorizontalCrs, grid.HorizontalReferenceSystem, formatName) is not { } crs)
            return 2;

        // RequireTextOptions has checked these.
        int datum = settings.VerticalDatumCode ?? throw new InvalidOperationException("--vertical-datum is required.");
        var positive = settings.PositiveDirection ?? throw new InvalidOperationException("--positive is required.");

        var (issueDate, issueDateSource) = settings.IssueDateText is { } given
            ? (given, "--issue-date")
            : (DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture), $"today (UTC); an {formatName} has no date");

        var dataset = grid.ToS102Dataset(new SurveyGridConversionOptions
        {
            HorizontalCrs = crs,
            VerticalDatum = datum,
            IssueDate = issueDate,
        });

        if (settings.Bounds is { } bounds)
            dataset = S102GridCrop.Crop(dataset, bounds);

        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), settings.OutputPath);

        var coverage = dataset.Coverages[0];
        int withDepth = coverage.Values.Count(v => v.Depth != S102DatasetWriter.FillValue);
        AnsiConsole.MarkupLineInterpolated(
            $"[green]Converted[/] {settings.SourcePath} [green]→[/] {settings.OutputPath} as S-102 3.0.0 ({coverage.NumPointsLatitudinal} rows x {coverage.NumPointsLongitudinal} columns, {withDepth} cells with a depth).");
        AnsiConsole.MarkupLineInterpolated($"[grey]Source:[/] {sourceSummary}.");
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]Sign:[/] {(positive == ZPositive.Up ? "z is an elevation, positive up; depth is -z" : "z is a depth, positive down")} (from --positive).");
        string crsSource = settings.HorizontalCrsCode is null ? "from the .prj file"
            : grid.HorizontalCrs is { } fromPrj && fromPrj != crs ? $"from the option; the .prj file gives {fromPrj}"
            : "from the option";
        AnsiConsole.MarkupLineInterpolated($"[grey]Horizontal CRS:[/] EPSG:{crs} ({crsSource}).");
        AnsiConsole.MarkupLineInterpolated($"[grey]Vertical datum:[/] {datum} {VerticalDatums.GetLabel(datum)} (from --vertical-datum).");
        AnsiConsole.MarkupLineInterpolated($"[grey]Issue date:[/] {issueDate} (from {issueDateSource}).");
        if (grid.Uncertainty is null)
            AnsiConsole.MarkupLineInterpolated($"[grey]Uncertainty:[/] none in the source; written as the fill value.");
        return 0;
    }

    /// <summary>
    /// Refuses the options that don't apply to a gridded source: the binning
    /// options always, and <c>--positive</c> when the source states its sign.
    /// Returns the exit code, or <c>null</c> when nothing is refused.
    /// </summary>
    private static int? RefuseGridOptions(S102ConvertCommandSettings settings, string source, bool positive)
    {
        if (positive && settings.Positive is not null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] --positive doesn't apply: {source} states its sign (elevation, positive up), and its depths are the elevations negated.");
            return 2;
        }

        if (settings.CellSize is not null || settings.Statistic is not null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] --cell-size and --statistic apply only to XYZ points; {source} is already a grid.");
            return 2;
        }

        return null;
    }

    /// <summary>
    /// Checks the options a text source needs because it can't state them:
    /// <c>--positive</c> and <c>--vertical-datum</c>. Returns the sign, or
    /// <c>null</c> after reporting what's missing.
    /// </summary>
    private static ZPositive? RequireTextOptions(S102ConvertCommandSettings settings, string source)
    {
        if (settings.PositiveDirection is not { } positive)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] {source} doesn't say whether z is an elevation or a depth. Give --positive up (elevation, negated to depth) or --positive down (depth).");
            return null;
        }

        if (settings.VerticalDatumCode is null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] {source} doesn't state a vertical datum. Give it with --vertical-datum <CODE>, such as --vertical-datum 12 (Mean Lower Low Water).");
            return null;
        }

        return positive;
    }

    /// <summary>
    /// The CRS from the option or the <c>.prj</c> file, or <c>null</c> after
    /// reporting that neither gives one, or that it isn't one S-102 Ed 3.0.0
    /// Table 5-1 allows. The Table 5-1 check is the BAG path's, with its
    /// <c>--horizontal-crs</c> hint (<see cref="CrsRefusal"/>), made before
    /// any binning and before anything is written.
    /// </summary>
    private static int? RequireCrs(S102ConvertCommandSettings settings, int? fromPrj, string? prjText, string formatName)
    {
        if ((settings.HorizontalCrsCode ?? fromPrj) is { } crs)
        {
            if (S102HorizontalCrs.IsAllowed(crs))
                return crs;

            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] {CrsRefusal(crs, settings.HorizontalCrsCode is not null ? "--horizontal-crs gives" : "The .prj file's horizontal CRS is")}");
            return null;
        }

        if (prjText is null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] An {formatName} doesn't state its horizontal CRS, and there's no .prj file next to {settings.SourcePath}. Give it with --horizontal-crs <EPSG>, such as --horizontal-crs 32618.");
        }
        else
        {
            var definition = prjText.Length > 120 ? $"{prjText[..117]}..." : prjText;
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] Couldn't identify the CRS in the .prj file ({definition}) as an EPSG code. Give it with --horizontal-crs <EPSG>, such as --horizontal-crs 32618.");
        }

        return null;
    }

    /// <summary>Refuses <c>--band</c> and <c>--uncertainty-band</c> for a source that isn't a GeoTIFF.</summary>
    /// <param name="settings">The command's settings.</param>
    /// <param name="source">The source, as "a BAG" or "an XYZ file".</param>
    /// <returns>Exit code 2 when either option is given, else <c>null</c>.</returns>
    private static int? RefuseBand(S102ConvertCommandSettings settings, string source)
    {
        string? option = settings.Band is not null ? "--band"
            : settings.UncertaintyBand is not null ? "--uncertainty-band"
            : null;
        if (option is null)
            return null;

        AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {option} applies only to a GeoTIFF; the source is {source}.");
        return 2;
    }

    private static int Malformed(S102ConvertCommandSettings settings, GridFileFormatException ex)
    {
        AnsiConsole.MarkupLineInterpolated($"[yellow]Malformed source:[/] {ex.Message}");
        if (settings.Debug)
            AnsiConsole.WriteException(ex);
        return 5;
    }

    private static bool IsTiff(string path)
    {
        // "II*\0" (little-endian), "MM\0*" (big-endian), or BigTIFF's "II+\0" and "MM\0+".
        Span<byte> magic = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        if (stream.ReadAtLeast(magic, 4, throwOnEndOfStream: false) < 4)
            return false;
        return magic.SequenceEqual("II*\0"u8) || magic.SequenceEqual("MM\0*"u8) ||
            magic.SequenceEqual("II+\0"u8) || magic.SequenceEqual("MM\0+"u8);
    }

    /// <summary>
    /// Recognises an ESRI ASCII grid (the first line starts with a header
    /// key) or XYZ (the first line, after an optional header and comments, is
    /// three or four numbers) from the first 64 KB; <c>null</c> otherwise.
    /// </summary>
    internal static SourceFormat? SniffText(string path)
    {
        var buffer = new byte[65_536];
        int length;
        using (var stream = File.OpenRead(path))
        {
            length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }

        if (buffer.AsSpan(0, length).Contains((byte)0))
            return null;

        var lines = Encoding.UTF8.GetString(buffer, 0, length).Split('\n');
        int complete = length == buffer.Length ? lines.Length - 1 : lines.Length;
        bool headerSeen = false;
        foreach (var line in lines.Take(complete))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
                continue;

            var tokens = trimmed.Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
            if (!headerSeen && EsriAsciiGridKeys.Contains(tokens[0].ToLowerInvariant()))
                return SourceFormat.EsriAsciiGrid;

            if (tokens.Length is 3 or 4 && tokens.All(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                return SourceFormat.Xyz;

            if (headerSeen)
                return null;
            headerSeen = true;
        }

        return null;
    }

    private static string Format(double value) => value.ToString("G10", CultureInfo.InvariantCulture);
}
