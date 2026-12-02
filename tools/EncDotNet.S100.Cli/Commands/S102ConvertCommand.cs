using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Bag;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 s102 convert -o &lt;output.h5&gt; &lt;source&gt;</c> — converts gridded
/// bathymetry to an S-102 Edition 3.0.0 dataset (#1846).
/// </summary>
/// <remarks>
/// <para>
/// A thin driver: <see cref="BagReader"/> reads a single-resolution BAG,
/// <see cref="BagSurface.ToS102Dataset"/> maps it (depth is the negated
/// elevation), <see cref="S102GridCrop"/> cuts it to <c>--bbox</c>, and
/// <see cref="S102DatasetWriter"/> encodes it for <see cref="PureHdfWriter"/>.
/// </para>
/// <para>
/// The source format is detected from the file's content, then its
/// extension: an HDF5 file with <c>/BAG_root</c> is a BAG, text whose first
/// key is an ESRI ASCII grid header key is an ESRI ASCII grid, and text whose
/// lines are three or four numbers is XYZ (see <c>S102ConvertCommand.Grids.cs</c>).
/// GeoTIFF is recognised and refused as not supported yet. The horizontal
/// CRS and vertical datum come from the source unless an option gives them,
/// and the command refuses to guess either.
/// </para>
/// </remarks>
internal sealed partial class S102ConvertCommand : Command<S102ConvertCommandSettings>
{
    private static readonly byte[] Hdf5Signature = [0x89, (byte)'H', (byte)'D', (byte)'F', (byte)'\r', (byte)'\n', 0x1a, (byte)'\n'];

    /// <summary>The source formats the command recognises.</summary>
    internal enum SourceFormat
    {
        Unknown,
        Bag,
        S102,
        OtherHdf5,
        EsriAsciiGrid,
        Xyz,
        GeoTiff,
    }

    public override int Execute(CommandContext context, S102ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            var format = DetectFormat(settings.SourcePath);
            switch (format)
            {
                case SourceFormat.Bag:
                    return RefuseGridOptions(settings, "A BAG", positive: true) ?? ConvertBag(settings);
                case SourceFormat.S102:
                    AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {settings.SourcePath} is already an S-102 dataset; there's nothing to convert.");
                    return 2;
                case SourceFormat.OtherHdf5:
                    AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {settings.SourcePath} is an HDF5 file but not a BAG (it has no /BAG_root group). Only BAG input is supported.");
                    return 4;
                case SourceFormat.EsriAsciiGrid:
                    return ConvertEsriAsciiGrid(settings, cancellationToken);
                case SourceFormat.Xyz:
                    return ConvertXyz(settings, cancellationToken);
                case SourceFormat.GeoTiff:
                    AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {Describe(format)} input isn't supported yet; convert a BAG, an ESRI ASCII grid or an XYZ file.");
                    return 4;
                default:
                    AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {settings.SourcePath} isn't a format s102 convert recognises. Give a single-resolution BAG (.bag), an ESRI ASCII grid (.asc) or an XYZ file (.xyz).");
                    return 2;
            }
        }
        catch (S100DatasetNotSupportedException ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {ex.Message}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 4;
        }
        catch (S100DatasetSchemaException ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[yellow]Non-conforming dataset:[/] {ex.Message}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 5;
        }
        catch (ArgumentException ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {ex.Message}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 2;
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {ex.Message}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 1;
        }
    }

    /// <summary>Detects a source's format from its content, then its extension.</summary>
    internal static SourceFormat DetectFormat(string path)
    {
        if (IsHdf5(path))
        {
            using var file = PureHdfFile.Open(path);
            var groups = file.Root.GroupNames;
            return groups.Contains("BAG_root") ? SourceFormat.Bag
                : groups.Contains("BathymetryCoverage") ? SourceFormat.S102
                : SourceFormat.OtherHdf5;
        }

        if (IsTiff(path))
            return SourceFormat.GeoTiff;

        if (SniffText(path) is { } text)
            return text;

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".asc" => SourceFormat.EsriAsciiGrid,
            ".xyz" => SourceFormat.Xyz,
            ".tif" or ".tiff" => SourceFormat.GeoTiff,
            _ => SourceFormat.Unknown,
        };
    }

    private static int ConvertBag(S102ConvertCommandSettings settings)
    {
        BagSurface surface;
        using (var file = PureHdfFile.Open(settings.SourcePath))
        {
            surface = BagReader.Read(file);
        }

        int? crs = settings.HorizontalCrsCode ?? surface.HorizontalCrs;
        if (crs is null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] Couldn't identify the BAG's horizontal CRS as an EPSG code from its metadata ({Describe(surface.HorizontalReferenceSystem)}). Give it with --horizontal-crs <EPSG>, such as --horizontal-crs 32618.");
            return 2;
        }

        int? datum = settings.VerticalDatumCode ?? surface.VerticalDatum;
        if (datum is null)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] The BAG's vertical datum ({Describe(surface.VerticalReferenceSystem)}) doesn't name one S-102 vertical datum. Give it with --vertical-datum <CODE>, such as --vertical-datum 12 (Mean Lower Low Water).");
            return 2;
        }

        if (!S102HorizontalCrs.IsAllowed(crs.Value))
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] {CrsRefusal(crs.Value, settings.HorizontalCrsCode is not null ? "--horizontal-crs gives" : "The BAG's horizontal CRS is")}");
            return 2;
        }

        var (issueDate, issueDateSource) = settings.IssueDateText is { } given ? (given, "--issue-date")
            : surface.Date is { } dated ? (dated, "BAG metadata")
            : (DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture), "today (UTC); the BAG metadata has no date");

        var dataset = surface.ToS102Dataset(new BagConversionOptions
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
        AnsiConsole.MarkupLineInterpolated($"[grey]Source:[/] BAG {surface.Version ?? "(no version)"}, {surface.Rows} rows x {surface.Columns} columns.");
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]Horizontal CRS:[/] EPSG:{crs} ({Source(settings.HorizontalCrsCode, surface.HorizontalCrs, crs.Value)}).");
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]Vertical datum:[/] {datum} {VerticalDatums.GetLabel(datum)} ({Source(settings.VerticalDatumCode, surface.VerticalDatum, datum.Value)}).");
        AnsiConsole.MarkupLineInterpolated($"[grey]Issue date:[/] {issueDate} (from {issueDateSource}).");

        if (surface.HorizontalCrs is { } stated && stated != crs)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[grey]Relabelled:[/] the BAG states EPSG:{stated}{NameSuffix(stated)}; its coordinates are kept and labelled EPSG:{crs}, without a datum shift or reprojection.");
        }

        return 0;
    }

    private static string Source(int? option, int? fromMetadata, int used) => option switch
    {
        null => "from BAG metadata",
        _ when fromMetadata is { } stated && stated != used => $"from the option; the BAG metadata gives {stated}",
        _ => "from the option",
    };

    /// <summary>
    /// Why a horizontal CRS outside S-102 Ed 3.0.0 Table 5-1 can't be
    /// converted, and, for NAD83 or ETRS89, the <c>--horizontal-crs</c> that
    /// relabels the grid on WGS 84. Shared by every source format, so a BAG,
    /// an ESRI ASCII grid and an XYZ file are refused alike.
    /// </summary>
    /// <param name="crs">The EPSG code that isn't allowed.</param>
    /// <param name="origin">
    /// Where the CRS came from, as the start of the sentence: for example
    /// "--horizontal-crs gives" or "The .prj file's horizontal CRS is".
    /// </param>
    internal static string CrsRefusal(int crs, string origin)
    {
        string message =
            $"{origin} EPSG:{crs}{NameSuffix(crs)}, which S-102 Edition 3.0.0 doesn't allow; Table 5-1 lists only " +
            $"{S102HorizontalCrs.AllowedDescription}. s102 convert doesn't reproject.";
        if (S102HorizontalCrs.Wgs84Equivalent(crs) is { } suggestion)
        {
            return message +
                $" To label the grid with the matching WGS 84 CRS, pass --horizontal-crs {suggestion}{NameSuffix(suggestion)}. " +
                "That relabels the coordinates without a datum shift; the two datums differ by about a metre, so decide whether that's acceptable for the data.";
        }

        return message + " Give a Table 5-1 CRS with --horizontal-crs only if the grid's coordinates are already in it.";
    }

    private static string NameSuffix(int epsg) => S102HorizontalCrs.Name(epsg) is { } name ? $" ({name})" : string.Empty;

    private static bool IsHdf5(string path)
    {
        // The superblock is at 0, 512, 1024, 2048, … (HDF5 File Format Specification §II.A).
        using var stream = File.OpenRead(path);
        var buffer = new byte[Hdf5Signature.Length];
        for (long offset = 0; offset + buffer.Length <= stream.Length; offset = offset == 0 ? 512 : offset * 2)
        {
            stream.Position = offset;
            stream.ReadExactly(buffer);
            if (buffer.AsSpan().SequenceEqual(Hdf5Signature))
                return true;
        }

        return false;
    }

    private static string Describe(SourceFormat format) => format switch
    {
        SourceFormat.EsriAsciiGrid => "ESRI ASCII grid",
        SourceFormat.Xyz => "XYZ",
        SourceFormat.GeoTiff => "GeoTIFF",
        _ => format.ToString(),
    };

    private static string Describe(BagReferenceSystem? system)
    {
        if (system is null)
            return "none stated";

        var definition = system.Definition.Length > 120 ? $"{system.Definition[..117]}..." : system.Definition;
        return system.Type is null ? definition : $"{system.Type}: {definition}";
    }
}
