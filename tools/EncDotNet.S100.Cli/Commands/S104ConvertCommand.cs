using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 s104 convert &lt;file.nc&gt; -o &lt;out.h5&gt; --vertical-datum &lt;code&gt; [--datum-offset &lt;metres&gt; | --datum-offset-grid &lt;file.nc&gt;]</c>:
/// converts water level on a regular latitude/longitude grid in a NetCDF-CF
/// model file to an S-104 Edition 2.0.0 regular-grid dataset (data coding
/// format 2). With <c>--regrid --cell-size</c>, water level on a curvilinear
/// grid or an unstructured mesh is regridded linearly to a regular grid first.
/// </summary>
/// <remarks>
/// <para>
/// A thin driver: <see cref="NetCdfWaterLevelGrid"/> reads the grid,
/// <see cref="NetCdfWaterLevelConverter"/> picks the times and nodes, the
/// issue time and the metadata and derives the trends, and
/// <see cref="S104GriddedWriter"/> encodes the result. The command names its
/// own options in the converter's errors. The heights are written in metres as
/// the file gives them, plus <c>--datum-offset</c> or the offset interpolated
/// bilinearly from <c>--datum-offset-grid</c> at each node when given (the
/// height of the file's datum above <c>--vertical-datum</c>); the vertical
/// datum is the user's statement of what the written heights are relative to.
/// </para>
/// <para>
/// Exit codes: 0 written; 2 bad input (not NetCDF, no water level variable,
/// uneven times, nothing selected, a <c>--datum-offset</c> that isn't a finite
/// number of metres or is over
/// <see cref="S104ConversionOptions.MaxDatumOffset"/> either way, both
/// <c>--datum-offset</c> and <c>--datum-offset-grid</c>,
/// <c>--datum-offset-variable</c> without <c>--datum-offset-grid</c>, an offset
/// grid that can't be read, doesn't cover every node written with a height or
/// gives an offset over the bound, <c>--regrid</c> without <c>--cell-size</c>,
/// <c>--cell-size</c> without <c>--regrid</c>, <c>--regrid</c> on a regular
/// grid or a cell size too small for the area); 4 a grid or variable this
/// reader doesn't support (curvilinear or unstructured without
/// <c>--regrid</c>, an offset grid that isn't a regular grid, a mesh without
/// connectivity, several levels); 1 any other error.
/// </para>
/// </remarks>
internal sealed class S104ConvertCommand : Command<S104ConvertCommandSettings>
{
    /// <summary>How the command names itself in <c>methodWaterLevelProduct</c>.</summary>
    internal const string ConvertedBy = "EncDotNet.S100 s100 s104 convert";

    public override int Execute(CommandContext context, S104ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        if (settings.Regrid && settings.CellSizeDegrees is null)
        {
            return Fail("Error", "--regrid needs --cell-size <DEGREES>, the size of the regular grid's cells in degrees (for example --regrid --cell-size 0.01).", 2);
        }

        if (settings.DatumOffset is not null && settings.DatumOffsetGrid is not null)
        {
            return Fail("Error", "Give --datum-offset or --datum-offset-grid, not both: the grid gives the whole offset at each node.", 2);
        }

        if (settings.DatumOffsetVariable is not null && settings.DatumOffsetGrid is null)
        {
            return Fail("Error", "--datum-offset-variable names the variable of --datum-offset-grid, which wasn't given.", 2);
        }

        double datumOffset = 0;
        if (settings.DatumOffset is { } offsetText)
        {
            if (!S104ConvertCommandSettings.TryParseDatumOffset(offsetText, out datumOffset) || !double.IsFinite(datumOffset))
            {
                return Fail("Error", $"--datum-offset '{offsetText}' isn't a finite number of metres, such as 1.2 or -0.35.", 2);
            }

            if (Math.Abs(datumOffset) > S104ConversionOptions.MaxDatumOffset)
            {
                return Fail("Error", string.Create(
                    CultureInfo.InvariantCulture,
                    $"--datum-offset {offsetText} is over {S104ConversionOptions.MaxDatumOffset:0} m either way. It's in metres: the height of the file's datum above --vertical-datum, a few metres at most at sea. Check the units (not centimetres or feet) and the sign."), 2);
            }
        }

        try
        {
            using var grid = NetCdfWaterLevelGrid.Open(settings.InputPath, new NetCdfWaterLevelGridOptions
            {
                VariableName = settings.Variable,
                RegridCellSize = settings.Regrid ? settings.CellSizeDegrees : null,
                RegridBounds = settings.Bounds,
            });
            if (settings.CellSizeDegrees is not null && !settings.Regrid)
            {
                return Fail("Error", $"--cell-size applies only with --regrid, and '{grid.VariableName}' is already on a regular latitude/longitude grid, which is converted as it is.", 2);
            }

            DatumOffsetGrid? offsetGrid = null;
            if (settings.DatumOffsetGrid is { } offsetPath)
            {
                var (loaded, exit) = OpenOffsetGrid(offsetPath, settings.DatumOffsetVariable);
                if (loaded is null)
                {
                    return exit;
                }

                offsetGrid = loaded;
            }

            var options = new S104ConversionOptions
            {
                VerticalDatum = settings.VerticalDatumCode,
                DatumOffset = datumOffset,
                DatumOffsetGrid = offsetGrid,
                DataDynamicity = settings.DataDynamicity,
                TrendThreshold = settings.TrendThreshold,
                From = settings.FromUtc,
                To = settings.ToUtc,
                Step = settings.StepSpan,
                Bounds = settings.Bounds,
                IssueTime = settings.IssueUtc,
                SourceName = Path.GetFileName(settings.InputPath),
                ConvertedBy = ConvertedBy,
            };
            var result = NetCdfWaterLevelConverter.Convert(grid, options, cancellationToken);
            var dataset = result.Dataset;
            var encoded = S104GriddedWriter.Encode(dataset);

            var path = Path.GetFullPath(settings.OutputPath);
            if (Path.GetDirectoryName(path) is { } directory)
            {
                Directory.CreateDirectory(directory);
            }

            PureHdfWriter.Write(encoded, path);

            var first = result.Times[0];
            var last = result.Times[^1];
            var every = result.Times.Count > 1
                ? string.Create(CultureInfo.InvariantCulture, $" every {(last - result.Times[^2]).TotalMinutes:0.##} min.")
                : ".";
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Wrote {path}: {result.Times.Count} time step(s) of '{grid.VariableName}' on a {result.Grid.NumRows} × {result.Grid.NumColumns} grid, {first:yyyy-MM-dd'T'HH:mm'Z'} to {last:yyyy-MM-dd'T'HH:mm'Z'}{every}"));
            if (grid.Regridder is { } regridder)
            {
                Console.Error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Regridded linearly from the model's {(grid.Geometry == NetCdfGridGeometry.Curvilinear ? "curvilinear grid (bilinear within its cells)" : "mesh (barycentric within its triangles)")} to {settings.CellSizeDegrees:0.#########}° cells; {regridder.CoveredNodeCount} of {result.Grid.NumRows * result.Grid.NumColumns} nodes lie inside the model, the rest are fill values."));
            }

            Console.Error.WriteLine(offsetGrid is null
                ? DescribeDatum(grid, settings.VerticalDatumCode, datumOffset)
                : DescribeDatum(grid, settings.VerticalDatumCode, offsetGrid, result.DatumOffsets));
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Issue time {result.IssueTime:yyyy-MM-dd'T'HH:mm:ss'Z'} ({Describe(result.IssueTimeSource)}); dataDynamicity {settings.DataDynamicity}; trends from consecutive heights, threshold {settings.TrendThreshold:0.###} m/h."));
            Console.Error.WriteLine("Model output, not an official product. Not for navigation.");
            return 0;
        }
        catch (GridConversionException ex)
        {
            return Fail("Error", Describe(ex), 2);
        }
        catch (ArgumentException ex)
        {
            // The library's message without .NET's "(Parameter 'name')".
            var message = ex.ParamName is { } name ? ex.Message.Replace($" (Parameter '{name}')", string.Empty, StringComparison.Ordinal) : ex.Message;
            return Fail("Error", message, 2);
        }
        catch (Exception ex) when (ex is CfConventionsException or NetCdfFormatException)
        {
            return Fail("Error", ex.Message, 2);
        }
        catch (RegridRequiredException ex) when (settings.CellSizeDegrees is not null)
        {
            // --cell-size alone doesn't opt in: regridding interpolates the model's heights.
            return Fail("Error", $"{ex.Reason} Add --regrid to interpolate them linearly to a regular grid with the --cell-size given.", 2);
        }
        catch (RegridRequiredException ex)
        {
            return Fail("Not supported", $"{ex.Reason} Give --regrid --cell-size <DEGREES> (for example --regrid --cell-size 0.01) to interpolate them linearly to a regular grid.", 4);
        }
        catch (NotSupportedException ex)
        {
            return Fail("Not supported", ex.Message, 4);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail("Error", ex.Message, 1);
        }
    }

    /// <summary>The converter's error, naming this command's options.</summary>
    internal static string Describe(GridConversionException error) => error.Error switch
    {
        GridConversionError.StepNotInFile =>
            $"{error.Detail}; --step must be a multiple of the file's time step, and the file can't skip a step it picks.",
        GridConversionError.UnevenSteps when error.SuggestedStep is { } step =>
            $"{error.Detail}; pick an even subset with --step (for example --step {step.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture)}m) or a shorter --from/--to range.",
        GridConversionError.StepNotEncodable =>
            $"{error.Detail} Pick a subset with --step.",
        GridConversionError.DatumOffsetUnavailable =>
            $"{error.Detail} Give a --datum-offset-grid that covers every node written, or a smaller --bbox.",
        GridConversionError.NoNodeInBounds when error.Bounds is { } box =>
            string.Create(CultureInfo.InvariantCulture, $"--bbox {box.WestLongitude},{box.SouthLatitude},{box.EastLongitude},{box.NorthLatitude} holds no grid node; {error.Detail}"),
        _ => error.Message,
    };

    private static string Describe(IssueTimeSource source) => source switch
    {
        IssueTimeSource.Options => "--issue",
        IssueTimeSource.ForecastReferenceTime => "the file's forecast_reference_time",
        IssueTimeSource.DateIssued => "the file's date_issued",
        IssueTimeSource.DateCreated => "the file's date_created",
        _ => "now: the file has no forecast_reference_time, date_issued or date_created",
    };

    /// <summary>
    /// The summary line on the heights' datum: as given, or moved by the
    /// datum offset, with the sign convention spelled out.
    /// </summary>
    private static string DescribeDatum(NetCdfWaterLevelGrid grid, int verticalDatum, double datumOffset)
    {
        var datum = $"vertical datum {verticalDatum} ({VerticalDatums.GetLabel(verticalDatum)})";
        if (datumOffset == 0)
        {
            return $"Heights in metres ({Describe(grid)}), written as relative to {datum} as given; not shifted.";
        }

        var magnitude = Math.Abs(datumOffset);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Heights in metres ({Describe(grid)}), moved to {datum} by --datum-offset {datumOffset:+0.###;-0.###} m: written height = file height {(datumOffset > 0 ? '+' : '-')} {magnitude:0.###} m (the file's datum lies {magnitude:0.###} m {(datumOffset > 0 ? "above" : "below")} it).");
    }

    /// <summary>
    /// The summary line on the heights' datum when a datum offset grid moved
    /// them: the grid, the interpolation, the range applied and the sign
    /// convention.
    /// </summary>
    private static string DescribeDatum(NetCdfWaterLevelGrid grid, int verticalDatum, DatumOffsetGrid offsetGrid, DatumOffsetRange? applied)
    {
        var datum = $"vertical datum {verticalDatum} ({VerticalDatums.GetLabel(verticalDatum)})";
        var range = applied is { } r
            ? string.Create(CultureInfo.InvariantCulture, $"; offsets applied {r.Minimum:+0.###;-0.###;0} m to {r.Maximum:+0.###;-0.###;0} m")
            : string.Empty;
        return $"Heights in metres ({Describe(grid)}), moved to {datum} by --datum-offset-grid {offsetGrid.SourceName} " +
            $"(variable {offsetGrid.VariableName}, interpolated bilinearly at each node{range}): written height = file height + offset " +
            "(each offset is the height of the file's datum above it).";
    }

    /// <summary>
    /// Reads <c>--datum-offset-grid</c>, or reports why it can't be read with
    /// the exit code: 2 for a file or variable it can't use, 4 for a grid it
    /// doesn't support.
    /// </summary>
    private static (DatumOffsetGrid? Grid, int Exit) OpenOffsetGrid(string path, string? variable)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            return (null, Fail("Error", $"--datum-offset-grid file not found: {path}", 2));
        }

        try
        {
            return (DatumOffsetGrid.Open(path, variable), 0);
        }
        catch (Exception ex) when (ex is CfConventionsException or NetCdfFormatException)
        {
            var hint = variable is null && ex.Message.Contains("name the offset variable", StringComparison.Ordinal)
                ? " Name it with --datum-offset-variable."
                : string.Empty;
            return (null, Fail("Error", $"--datum-offset-grid {name}: {ex.Message}{hint}", 2));
        }
        catch (NotSupportedException ex)
        {
            return (null, Fail("Not supported", $"--datum-offset-grid {name}: {ex.Message}", 4));
        }
    }

    private static string Describe(NetCdfWaterLevelGrid grid)
    {
        var units = grid.Units.Length > 0 ? $"from {grid.Units}" : "no units";
        return grid.StandardName is { } standardName
            ? $"{units}; standard_name {standardName}"
            : units;
    }

    private static int Fail(string label, string message, int exitCode)
    {
        Console.Error.WriteLine($"{label}: {message}");
        return exitCode;
    }
}
