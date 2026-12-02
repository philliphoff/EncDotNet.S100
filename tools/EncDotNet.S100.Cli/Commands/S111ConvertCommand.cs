using System.Globalization;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 s111 convert &lt;file.nc&gt; -o &lt;out.h5&gt;</c>: converts
/// surface currents on a regular latitude/longitude grid in a NetCDF-CF
/// model file to an S-111 Edition 2.0.0 regular-grid dataset (data coding
/// format 2).
/// </summary>
/// <remarks>
/// <para>
/// A thin driver: <see cref="NetCdfCurrentGrid"/> reads the grid and the
/// level, <see cref="NetCdfCurrentConverter"/> picks the times and nodes, the
/// issue time and the metadata, and <see cref="S111GriddedWriter"/> encodes
/// the result. The command names its own options in the converter's errors.
/// </para>
/// <para>
/// Exit codes: 0 written; 2 bad input (not NetCDF, no current variables,
/// unknown depth, uneven times, nothing selected); 4 a grid or level this
/// reader doesn't support (curvilinear, unstructured, terrain-following
/// levels); 1 any other error.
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
            var encoded = S111GriddedWriter.Encode(result.Dataset);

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
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Wrote {path}: {result.Times.Count} time step(s) of '{variables}' on a {result.Grid.NumRows} × {result.Grid.NumColumns} grid, {first:yyyy-MM-dd'T'HH:mm'Z'} to {last:yyyy-MM-dd'T'HH:mm'Z'}{every}"));
            Console.Error.WriteLine(
                $"Speeds in knots ({Describe(grid)}); directions in degrees true, toward which the current flows.");
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Level {result.Depth:0.###} m below the sea surface ({DescribeLevel(grid, settings.Depth)}), written as surfaceCurrentDepth {result.Dataset.SurfaceCurrentDepth:0.###} relative to the sea surface."));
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
        _ => S104ConvertCommand.Describe(error),
    };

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
