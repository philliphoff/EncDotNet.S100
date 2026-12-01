using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 s104 convert &lt;file.nc&gt; -o &lt;out.h5&gt; --vertical-datum &lt;code&gt;</c>:
/// converts water level on a regular latitude/longitude grid in a NetCDF-CF
/// model file to an S-104 Edition 2.0.0 regular-grid dataset (data coding
/// format 2).
/// </summary>
/// <remarks>
/// <para>
/// A thin driver: <see cref="NetCdfWaterLevelGrid"/> reads the grid,
/// <see cref="NetCdfWaterLevelConversion"/> picks the times and nodes and
/// derives the trends, and <see cref="S104GriddedWriter"/> encodes the
/// result. The heights are written as the file gives them, in metres; the
/// vertical datum is the user's statement of what they're relative to.
/// </para>
/// <para>
/// Exit codes: 0 written; 2 bad input (not NetCDF, no water level variable,
/// uneven times, nothing selected); 4 a grid or variable this reader doesn't
/// support (curvilinear, unstructured, several levels); 1 any other error.
/// </para>
/// </remarks>
internal sealed class S104ConvertCommand : Command<S104ConvertCommandSettings>
{
    public override int Execute(CommandContext context, S104ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            using var grid = NetCdfWaterLevelGrid.Open(settings.InputPath, settings.Variable);
            var (issued, issueSource) = IssueTime(settings, grid);
            var options = new NetCdfWaterLevelConversion.Options(
                settings.VerticalDatumCode,
                settings.DataDynamicity,
                issued,
                settings.TrendThreshold,
                settings.FromUtc,
                settings.ToUtc,
                settings.StepSpan,
                settings.Bounds,
                Path.GetFileName(settings.InputPath));
            var dataset = NetCdfWaterLevelConversion.Convert(grid, options, cancellationToken);
            var encoded = S104GriddedWriter.Encode(dataset);

            var path = Path.GetFullPath(settings.OutputPath);
            if (Path.GetDirectoryName(path) is { } directory)
            {
                Directory.CreateDirectory(directory);
            }

            PureHdfWriter.Write(encoded, path);

            var first = dataset.Coverages[0];
            var last = dataset.Coverages[^1];
            var step = dataset.Coverages.Count > 1 ? last.TimePoint - dataset.Coverages[^2].TimePoint : TimeSpan.Zero;
            var every = step > TimeSpan.Zero
                ? string.Create(CultureInfo.InvariantCulture, $" every {step.TotalMinutes:0.##} min.")
                : ".";
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Wrote {path}: {dataset.Coverages.Count} time step(s) of '{grid.VariableName}' on a {first.NumPointsLatitudinal} × {first.NumPointsLongitudinal} grid, {first.TimePoint:yyyy-MM-dd'T'HH:mm'Z'} to {last.TimePoint:yyyy-MM-dd'T'HH:mm'Z'}{every}"));
            Console.Error.WriteLine(
                $"Heights in metres ({Describe(grid)}), written as relative to vertical datum {settings.VerticalDatumCode} ({VerticalDatums.GetLabel(settings.VerticalDatumCode)}) as given; not shifted.");
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Issue time {issued:yyyy-MM-dd'T'HH:mm:ss'Z'} ({issueSource}); dataDynamicity {settings.DataDynamicity}; trends from consecutive heights, threshold {settings.TrendThreshold:0.###} m/h."));
            Console.Error.WriteLine("Model output, not an official product. Not for navigation.");
            return 0;
        }
        catch (NetCdfWaterLevelConversion.ConversionException ex)
        {
            return Fail("Error", ex.Message, 2);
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

    private static (DateTime Time, string Source) IssueTime(S104ConvertCommandSettings settings, NetCdfWaterLevelGrid grid)
    {
        if (settings.IssueUtc is { } given)
        {
            return (given, "--issue");
        }

        if (grid.ReferenceTime is { } reference)
        {
            return (reference, "the file's forecast_reference_time");
        }

        if (grid.DateIssued is { } issued)
        {
            return (issued, "the file's date_issued");
        }

        if (grid.DateCreated is { } created)
        {
            return (created, "the file's date_created");
        }

        var now = DateTime.UtcNow;
        return (new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc), "now: the file has no forecast_reference_time, date_issued or date_created");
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
