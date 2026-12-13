using System.Globalization;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 s111 convert &lt;file.nc&gt; -o &lt;out.h5&gt;</c>: converts
/// surface currents in a NetCDF-CF model file to an S-111 Edition 2.0.0
/// dataset: data coding format 2 from a regular latitude/longitude grid, or
/// data coding format 3 (ungeorectified grid) at the model's own points from
/// a curvilinear grid or an unstructured mesh.
/// </summary>
/// <remarks>
/// <para>
/// A thin driver: <see cref="NetCdfCurrentGrid"/> reads the grid and the
/// level, <see cref="NetCdfCurrentConverter"/> picks the times and nodes, the
/// issue time and the metadata, and <see cref="S111ConversionResult.Encode"/>
/// encodes the result with the writer for its coding format. The command
/// names its own options in the converter's errors.
/// </para>
/// <para>
/// Exit codes: 0 written; 2 bad input (not NetCDF, no current variables,
/// unknown depth, uneven times, nothing selected); 4 a grid or level this
/// reader doesn't support (projected grids, staggered points it can't
/// average, terrain-following levels); 1 any other error.
/// </para>
/// </remarks>
internal sealed class S111ConvertCommand : Command<S111ConvertCommandSettings>
{
    /// <summary>How the command names itself in <c>methodCurrentsProduct</c>.</summary>
    internal const string ConvertedBy = "EncDotNet.S100 s100 s111 convert";

    public override int Execute(CommandContext context, S111ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            using var grid = NetCdfCurrentGrid.Open(settings.InputPath, new NetCdfCurrentGridOptions
            {
                EastwardVariable = settings.UVariable,
                NorthwardVariable = settings.VVariable,
                SpeedVariable = settings.SpeedVariable,
                DirectionVariable = settings.DirectionVariable,
                Depth = settings.Depth,
            });
            var options = new S111ConversionOptions
            {
                DataDynamicity = settings.DataDynamicity,
                From = settings.FromUtc,
                To = settings.ToUtc,
                Step = settings.StepSpan,
                Bounds = settings.Bounds,
                IssueTime = settings.IssueUtc,
                SourceName = Path.GetFileName(settings.InputPath),
                ConvertedBy = ConvertedBy,
            };
            var result = NetCdfCurrentConverter.Convert(grid, options, cancellationToken);
            var encoded = result.Encode();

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
            var variables = string.Join("' and '", grid.VariableNames);
            var where = result.Grid is { } kept
                ? string.Create(CultureInfo.InvariantCulture, $"on a {kept.NumRows} × {kept.NumColumns} grid")
                : string.Create(CultureInfo.InvariantCulture, $"at {result.NodeCount} points");
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Wrote {path}: {result.Times.Count} time step(s) of '{variables}' {where}, {first:yyyy-MM-dd'T'HH:mm'Z'} to {last:yyyy-MM-dd'T'HH:mm'Z'}{every}"));
            Console.Error.WriteLine(DescribeFormat(grid, result));
            Console.Error.WriteLine(
                $"Speeds in knots ({Describe(grid)}); directions in degrees true, toward which the current flows.");
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Level {result.Depth:0.###} m below the sea surface ({DescribeLevel(grid, settings.Depth)}), written as surfaceCurrentDepth {result.SurfaceCurrentDepth:0.###} relative to the sea surface."));
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Issue time {result.IssueTime:yyyy-MM-dd'T'HH:mm:ss'Z'} ({Describe(result.IssueTimeSource)}); dataDynamicity {settings.DataDynamicity}."));
            Console.Error.WriteLine("Model output, not an official product. Not for navigation.");
            return 0;
        }
        catch (GridConversionException ex)
        {
            return Fail("Error", Describe(ex), 2);
        }
        catch (Exception ex) when (ex is CfConventionsException or NetCdfFormatException or ArgumentException)
        {
            return Fail("Error", ex.Message, 2);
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
        GridConversionError.UnknownDepth => $"{error.Detail.TrimEnd('.')} with --depth.",
        GridConversionError.NoNodeInBounds when error.Bounds is { } box && error.Detail.Contains(" points span ", StringComparison.Ordinal) =>
            string.Create(CultureInfo.InvariantCulture, $"--bbox {box.WestLongitude},{box.SouthLatitude},{box.EastLongitude},{box.NorthLatitude} holds no point; {error.Detail}"),
        _ => S104ConvertCommand.Describe(error),
    };

    /// <summary>The coding format written and why, for the summary.</summary>
    internal static string DescribeFormat(NetCdfCurrentGrid grid, S111ConversionResult result)
    {
        var coordinates = string.Join(", ", grid.CoordinateNames);
        if (result.DataCodingFormat == 2)
        {
            return $"Data coding format 2 (regular grid): the file's grid is a regular latitude/longitude grid ({coordinates}).";
        }

        var kind = grid.Geometry == NetCdfGridGeometry.Curvilinear
            ? $"a curvilinear grid (2-D {coordinates})"
            : $"an unstructured mesh ({coordinates} along one dimension)";
        var treatment = new List<string>();
        if (grid.AveragedFromStaggeredPoints)
        {
            treatment.Add("u and v averaged from their staggered points to the rho points");
        }

        if (grid.RotatedToEastAndNorth)
        {
            treatment.Add("turned from the grid's axes to east and north by the grid angle");
        }

        var extra = treatment.Count > 0 ? $"; {string.Join(", ", treatment)}" : string.Empty;
        return $"Data coding format 3 (ungeorectified grid): the file's currents are on {kind}, written at the model's own points without interpolation{extra}.";
    }

    private static string Describe(IssueTimeSource source) => source switch
    {
        IssueTimeSource.Options => "--issue",
        IssueTimeSource.ForecastReferenceTime => "the file's forecast_reference_time",
        IssueTimeSource.DateIssued => "the file's date_issued",
        IssueTimeSource.DateCreated => "the file's date_created",
        _ => "now: the file has no forecast_reference_time, date_issued or date_created",
    };

    private static string Describe(NetCdfCurrentGrid grid)
    {
        var parts = new List<string>();
        for (int i = 0; i < grid.VariableNames.Count; i++)
        {
            var units = grid.Units[i].Length > 0 ? grid.Units[i] : "no units";
            parts.Add(grid.StandardNames[i] is { } standardName
                ? $"{grid.VariableNames[i]} in {units}, {standardName}"
                : $"{grid.VariableNames[i]} in {units}");
        }

        return string.Join("; ", parts);
    }

    private static string DescribeLevel(NetCdfCurrentGrid grid, double? requested) =>
        grid.LevelCount > 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(requested is null ? "the shallowest" : "--depth")} of {grid.LevelCount} levels")
            : requested is null ? "the file's only level" : "--depth";

    private static int Fail(string label, string message, int exitCode)
    {
        Console.Error.WriteLine($"{label}: {message}");
        return exitCode;
    }
}
