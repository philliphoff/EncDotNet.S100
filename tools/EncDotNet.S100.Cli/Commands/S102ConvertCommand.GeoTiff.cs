using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// GeoTIFF input to <c>s100 s102 convert</c> (#1846).
/// <see cref="GeoTiffReader"/> reads the grid; this part checks the options
/// and writes the result.
/// </summary>
/// <remarks>
/// A GeoTIFF doesn't reliably state its sign, so <c>--positive</c> is
/// required. The horizontal CRS comes from the GeoKeys unless
/// <c>--horizontal-crs</c> gives it, and is checked against S-102 Ed 3.0.0
/// Table 5-1 before anything is written. The vertical datum comes from
/// <c>VerticalCSTypeGeoKey</c> only when that names one S-102 datum, else
/// <c>--vertical-datum</c> is required. A file with more than one band needs
/// <c>--band</c> (exit 4 without it); a band the file doesn't have exits 2.
/// <c>--uncertainty-band</c> names a second band whose values become S-102's
/// <c>uncertainty</c> (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3: metres, lower
/// bound 0): out of range or the same as <c>--band</c> exits 2, and so does a
/// negative uncertainty in a cell that is written, as
/// <see cref="S102DatasetWriter"/> would refuse it.
/// </remarks>
internal sealed partial class S102ConvertCommand
{
    private const string GeoTiffName = "GeoTIFF";

    private static int ConvertGeoTiff(S102ConvertCommandSettings settings, CancellationToken cancellationToken)
    {
        if (RefuseGridOptions(settings, $"a {GeoTiffName}", positive: false) is { } refused)
            return refused;

        if (settings.PositiveDirection is not { } positive)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] A {GeoTiffName} doesn't reliably say whether its values are elevations or depths. Give --positive up (elevation, negated to depth) or --positive down (depth).");
            return 2;
        }

        GeoTiffGrid tiff;
        try
        {
            int bands = GeoTiffReader.CountBands(settings.SourcePath);
            if (settings.Band is { } chosen && chosen > bands)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[red]Error:[/] --band {chosen} is out of range: the {GeoTiffName} has {bands} band{(bands == 1 ? "" : "s")}, numbered from 1 as GDAL numbers them.");
                return 2;
            }

            if (settings.UncertaintyBand is { } other && other > bands)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[red]Error:[/] --uncertainty-band {other} is out of range: the {GeoTiffName} has {bands} band{(bands == 1 ? "" : "s")}, numbered from 1 as GDAL numbers them.");
                return 2;
            }

            if (settings.Band is null && bands > 1)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[red]Not supported:[/] The {GeoTiffName} has {bands} bands (samples per pixel), and s102 convert reads one band of depths or elevations. Choose it with --band <N>, numbered from 1 to {bands} as GDAL numbers them, such as --band 1.");
                return 4;
            }

            int band = settings.Band ?? 1;
            if (settings.UncertaintyBand == band)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[red]Error:[/] --uncertainty-band {band} is the band of depths or elevations{(settings.Band is null ? " (band 1, the only one without --band)" : " (--band)")}. Name the band that holds the uncertainties.");
                return 2;
            }

            tiff = settings.UncertaintyBand is { } uncertaintyBand
                ? GeoTiffReader.Read(settings.SourcePath, positive, band, uncertaintyBand, cancellationToken)
                : GeoTiffReader.Read(settings.SourcePath, positive, band, cancellationToken);
        }
        catch (GridFileFormatException ex)
        {
            return Malformed(settings, ex);
        }
        catch (NotSupportedException ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Not supported:[/] {ex.Message}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 4;
        }

        if (tiff.VerticalAxis is { } axis && axis != positive)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] --positive {(positive == ZPositive.Up ? "up" : "down")} contradicts the file's vertical CRS ({tiff.VerticalReferenceSystem}), whose axis points {(axis == ZPositive.Up ? "up" : "down")}. Check which the values are, and give --positive {(axis == ZPositive.Up ? "up" : "down")} if the file is right.");
            return 2;
        }

        int? datum = settings.VerticalDatumCode ?? tiff.VerticalDatum;
        if (datum is null)
        {
            string stated = tiff.VerticalReferenceSystem is { } vertical
                ? $"its vertical GeoKeys ({vertical}) don't name one S-102 vertical datum"
                : "it has no vertical GeoKeys";
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] The {GeoTiffName}'s vertical datum isn't known: {stated}. Give it with --vertical-datum <CODE>, such as --vertical-datum 12 (Mean Lower Low Water).");
            return 2;
        }

        var grid = tiff.Grid;
        int? crs = settings.HorizontalCrsCode ?? grid.HorizontalCrs;
        if (crs is null)
        {
            string stated = grid.HorizontalReferenceSystem is { } keys
                ? $"Couldn't identify the {GeoTiffName}'s horizontal CRS as an EPSG code from its GeoKeys ({keys})"
                : $"The {GeoTiffName} has no GeoKeys stating its horizontal CRS";
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {stated}. Give it with --horizontal-crs <EPSG>, such as --horizontal-crs 32618.");
            return 2;
        }

        if (!S102HorizontalCrs.IsAllowed(crs.Value))
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[red]Error:[/] {CrsRefusal(crs.Value, settings.HorizontalCrsCode is not null ? "--horizontal-crs gives" : $"The {GeoTiffName}'s horizontal CRS is")}");
            return 2;
        }

        var (issueDate, issueDateSource) = settings.IssueDateText is { } given
            ? (given, "--issue-date")
            : (DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture), $"today (UTC); s102 convert doesn't read a date from a {GeoTiffName}");

        var dataset = tiff.ToS102Dataset(new SurveyGridConversionOptions
        {
            HorizontalCrs = crs,
            VerticalDatum = datum,
            IssueDate = issueDate,
        });

        if (settings.Bounds is { } bounds)
            dataset = S102GridCrop.Crop(dataset, bounds);

        if (RefuseNegativeUncertainty(dataset, tiff) is { } negative)
            return negative;

        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), settings.OutputPath);

        var coverage = dataset.Coverages[0];
        int withDepth = coverage.Values.Count(v => v.Depth != S102DatasetWriter.FillValue);
        AnsiConsole.MarkupLineInterpolated(
            $"[green]Converted[/] {settings.SourcePath} [green]→[/] {settings.OutputPath} as S-102 3.0.0 ({coverage.NumPointsLatitudinal} rows x {coverage.NumPointsLongitudinal} columns, {withDepth} cells with a depth).");
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]Source:[/] {(tiff.IsBigTiff ? "BigTIFF" : GeoTiffName)}, {grid.Rows} rows x {grid.Columns} columns, {BandText(tiff)}{tiff.SampleType}, compression {tiff.Compression}, {(tiff.IsTiled ? "tiled" : "strips")}.");
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]Raster type:[/] {(tiff.RasterType == GeoTiffRasterType.PixelIsArea ? "PixelIsArea; the origin is half a pixel in from the tie point's corner" : "PixelIsPoint; the tie point is a pixel centre")}, so the south-west cell centre is ({Format(grid.OriginX)}, {Format(grid.OriginY)}).");
        AnsiConsole.MarkupLineInterpolated(
            $"[grey]Sign:[/] {(positive == ZPositive.Up ? "values are elevations, positive up; depth is -z" : "values are depths, positive down")} (from --positive).");
        if (tiff.MetresPerUnit != 1)
            AnsiConsole.MarkupLineInterpolated($"[grey]Units:[/] values converted to metres (x {Format(tiff.MetresPerUnit)}).");

        string crsSource = settings.HorizontalCrsCode is null ? "from the GeoKeys"
            : grid.HorizontalCrs is { } fromKeys && fromKeys != crs ? $"from the option; the GeoKeys give {fromKeys}"
            : "from the option";
        AnsiConsole.MarkupLineInterpolated($"[grey]Horizontal CRS:[/] EPSG:{crs} ({crsSource}).");
        if (grid.HorizontalCrs is { } statedCrs && statedCrs != crs)
        {
            AnsiConsole.MarkupLineInterpolated(
                $"[grey]Relabelled:[/] the {GeoTiffName} states EPSG:{statedCrs}{NameSuffix(statedCrs)}; its coordinates are kept and labelled EPSG:{crs}, without a datum shift or reprojection.");
        }

        string datumSource = settings.VerticalDatumCode is null ? $"from VerticalCSTypeGeoKey {tiff.VerticalCrs}"
            : tiff.VerticalDatum is { } fromFile && fromFile != datum ? $"from --vertical-datum; VerticalCSTypeGeoKey {tiff.VerticalCrs} gives {fromFile}"
            : "from --vertical-datum";
        AnsiConsole.MarkupLineInterpolated($"[grey]Vertical datum:[/] {datum} {VerticalDatums.GetLabel(datum)} ({datumSource}).");
        AnsiConsole.MarkupLineInterpolated($"[grey]Issue date:[/] {issueDate} (from {issueDateSource}).");
        if (tiff.UncertaintyBand is { } readBand)
        {
            int withUncertainty = coverage.Values.Count(v => v.Depth != S102DatasetWriter.FillValue && v.Uncertainty != S102DatasetWriter.FillValue);
            string description = tiff.UncertaintyBandDescription is { } text ? $" ({text})" : string.Empty;
            string units = tiff.UncertaintyMetresPerUnit != 1 ? $", converted to metres (x {Format(tiff.UncertaintyMetresPerUnit)})" : ", in metres";
            AnsiConsole.MarkupLineInterpolated(
                $"[grey]Uncertainty:[/] band {readBand} of {tiff.BandCount}{description}, {tiff.UncertaintySampleType}{units}, not negated by --positive; {withUncertainty} cells with an uncertainty, the rest written as the fill value.");
        }
        else
        {
            AnsiConsole.MarkupLineInterpolated($"[grey]Uncertainty:[/] none in the source; written as the fill value.");
        }

        return 0;
    }

    /// <summary>
    /// Refuses a negative or infinite uncertainty in a cell with a depth:
    /// S-102 uncertainties are positive (S-102 Ed 3.0.0 §4.4.2.1; Table 10-3
    /// gives a lower bound of 0), and <see cref="S102DatasetWriter"/> would
    /// refuse the dataset. Checked before writing, to name the band.
    /// </summary>
    /// <param name="dataset">The dataset about to be written.</param>
    /// <param name="tiff">The GeoTIFF it came from.</param>
    /// <returns>Exit code 2 when a cell's uncertainty is refused, else <c>null</c>.</returns>
    private static int? RefuseNegativeUncertainty(S102Dataset dataset, GeoTiffGrid tiff)
    {
        if (tiff.UncertaintyBand is not { } band)
            return null;

        var coverage = dataset.Coverages[0];
        long refused = 0;
        long first = -1;
        for (long index = 0; index < coverage.Values.LongLength; index++)
        {
            var value = coverage.Values[index];
            if (value.Depth != S102DatasetWriter.FillValue && (value.Uncertainty < 0 || !float.IsFinite(value.Uncertainty)))
            {
                refused++;
                if (first < 0)
                    first = index;
            }
        }

        if (refused == 0)
            return null;

        long row = first / coverage.NumPointsLongitudinal;
        long column = first % coverage.NumPointsLongitudinal;
        string description = tiff.UncertaintyBandDescription is { } text ? $" ({text})" : string.Empty;
        AnsiConsole.MarkupLineInterpolated(
            $"[red]Error:[/] Band {band}{description}, the --uncertainty-band, has {refused} cell{(refused == 1 ? "" : "s")} with a depth and a negative or infinite uncertainty, the first {Format(coverage.Values[first].Uncertainty)} m at S-102 row {row}, column {column} (row 0 is the southern row). S-102 uncertainties are positive (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3). Check that --uncertainty-band names the band of uncertainties, and its GDAL scale and offset.");
        return 2;
    }

    // "band 2 of 3 (uncertainty), " for a multi-band file, else nothing.
    private static string BandText(GeoTiffGrid tiff)
    {
        if (tiff.BandCount == 1)
            return string.Empty;

        string description = tiff.BandDescription is { } text ? $" ({text})" : string.Empty;
        return $"band {tiff.Band} of {tiff.BandCount}{description}, ";
    }
}
