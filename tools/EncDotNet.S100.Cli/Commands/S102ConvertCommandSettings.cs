using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Pipelines;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// Settings for <c>s100 s102 convert</c>: the gridded bathymetry to read, the
/// S-102 file to write, and what the source may not state (horizontal CRS,
/// vertical datum, issue date, the sign of z and, for scattered soundings,
/// the cell size and statistic to bin them with), the band of a multi-band
/// GeoTIFF and its band of uncertainties, plus an optional box to cut the
/// grid to.
/// </summary>
internal sealed class S102ConvertCommandSettings : CliSettings, IDebugSettings
{
    [CommandArgument(0, "<source>")]
    [Description("Path to the bathymetry to convert: a single-resolution BAG (.bag), a GeoTIFF (.tif), an ESRI ASCII grid (.asc) or an XYZ file of gridded or scattered points (.xyz).")]
    public string SourcePath { get; init; } = string.Empty;

    [CommandOption("-o|--output <output>")]
    [Description("Path of the S-102 Edition 3.0.0 HDF5 file to write (e.g. 102XX00SURVEY.h5).")]
    public string OutputPath { get; init; } = string.Empty;

    [CommandOption("--vertical-datum <CODE>")]
    [Description("The S-100 vertical datum code (1 to 30, or 44) or a name such as MLLW or 'Lowest Astronomical Tide'. Overrides the source's datum; required when the source's datum doesn't name one S-102 datum.")]
    public string? VerticalDatum { get; init; }

    [CommandOption("--horizontal-crs <EPSG>")]
    [Description("The EPSG code of the grid's horizontal CRS (e.g. 32618 or EPSG:32618), one S-102 Edition 3.0.0 allows: 4326, a WGS 84 UTM zone (32601-32660, 32701-32760) or UPS (5041, 5042). Overrides the source's CRS; required when it can't be identified or isn't one of these, such as a NAD83 or ETRS89 UTM zone. It relabels the grid; nothing is reprojected or datum-shifted.")]
    public string? HorizontalCrs { get; init; }

    [CommandOption("--bbox <W,S,E,N>")]
    [Description("Write only the grid cells that overlap this box: west,south,east,north in decimal degrees on the grid's own datum.")]
    public string? Bbox { get; init; }

    [CommandOption("--issue-date <YYYYMMDD>")]
    [Description("The issue date to write. Defaults to the source's metadata date, else today (UTC).")]
    public string? IssueDate { get; init; }

    [CommandOption("--positive <DIRECTION>")]
    [Description("Whether the values in a GeoTIFF, an ESRI ASCII grid or an XYZ file are elevations ('up', negated to depth) or depths ('down'). Required for those formats; a BAG states its sign and refuses the option.")]
    public string? Positive { get; init; }

    [CommandOption("--cell-size <SIZE>")]
    [Description("Bin the points of an XYZ file into square cells this size, in the CRS's units (metres for UTM, degrees for EPSG:4326). Required when the points aren't on a regular grid. Cell centres are whole multiples of the size.")]
    public string? CellSize { get; init; }

    [CommandOption("--statistic <STATISTIC>")]
    [Description("How binning turns the soundings in a cell into its depth: shoalest (the least depth, the default), mean or deepest. Needs --cell-size.")]
    public string? Statistic { get; init; }

    [CommandOption("--band <N>")]
    [Description("The GeoTIFF band to read, numbered from 1 as GDAL numbers them. Required for a GeoTIFF with more than one band; refused for other formats.")]
    public int? Band { get; init; }

    [CommandOption("--uncertainty-band <N>")]
    [Description("The GeoTIFF band of vertical uncertainties, numbered from 1 as GDAL numbers them, written as S-102's uncertainty in metres. It isn't --band; --positive doesn't apply to it, and a negative uncertainty is refused. Refused for other formats.")]
    public int? UncertaintyBand { get; init; }

    [CommandOption("--debug")]
    [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
    public bool Debug { get; init; }

    public override Spectre.Console.ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(SourcePath))
            return Spectre.Console.ValidationResult.Error("A source path is required.");

        if (!File.Exists(SourcePath))
            return Spectre.Console.ValidationResult.Error($"Source file not found: {SourcePath}");

        if (string.IsNullOrWhiteSpace(OutputPath))
            return Spectre.Console.ValidationResult.Error("An output path is required (-o|--output).");

        var dir = Path.GetDirectoryName(Path.GetFullPath(OutputPath));
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            return Spectre.Console.ValidationResult.Error($"Output directory does not exist: {dir}");

        if (VerticalDatum is not null && !S102VerticalDatumNames.TryResolve(VerticalDatum, out _))
            return Spectre.Console.ValidationResult.Error($"Invalid --vertical-datum '{VerticalDatum}'. Give an S-100 vertical datum code S-102 allows (1 to 30, or 44), or an unambiguous name such as MLLW.");

        if (HorizontalCrs is not null && !TryParseEpsg(HorizontalCrs, out _))
            return Spectre.Console.ValidationResult.Error($"Invalid --horizontal-crs '{HorizontalCrs}'. Give an EPSG code such as 32618 or EPSG:32618.");

        if (Bbox is not null && !TryParseBbox(Bbox, out _))
            return Spectre.Console.ValidationResult.Error($"Invalid --bbox '{Bbox}'. Use west,south,east,north in decimal degrees.");

        if (IssueDate is not null && !TryParseDate(IssueDate, out _))
            return Spectre.Console.ValidationResult.Error($"Invalid --issue-date '{IssueDate}'. Use YYYYMMDD.");

        if (Positive is not null && TryParsePositive(Positive) is null)
            return Spectre.Console.ValidationResult.Error($"Invalid --positive '{Positive}'. Use up (z is an elevation) or down (z is a depth).");

        if (CellSize is not null && TryParseCellSize(CellSize) is null)
            return Spectre.Console.ValidationResult.Error($"Invalid --cell-size '{CellSize}'. Give a positive number in the CRS's units, such as 4 (metres) or 0.0001 (degrees).");

        if (Statistic is not null && TryParseStatistic(Statistic) is null)
            return Spectre.Console.ValidationResult.Error($"Invalid --statistic '{Statistic}'. Use shoalest, mean or deepest.");

        if (Band is < 1)
            return Spectre.Console.ValidationResult.Error($"Invalid --band '{Band}'. Bands are numbered from 1, as in GDAL.");

        if (UncertaintyBand is < 1)
            return Spectre.Console.ValidationResult.Error($"Invalid --uncertainty-band '{UncertaintyBand}'. Bands are numbered from 1, as in GDAL.");

        if (Statistic is not null && CellSize is null)
            return Spectre.Console.ValidationResult.Error("--statistic applies only to binning; give --cell-size with it.");

        return Spectre.Console.ValidationResult.Success();
    }

    /// <summary>The <c>--vertical-datum</c> code, or <c>null</c> when not given.</summary>
    internal int? VerticalDatumCode => S102VerticalDatumNames.TryResolve(VerticalDatum, out int code) ? code : null;

    /// <summary>The <c>--horizontal-crs</c> EPSG code, or <c>null</c> when not given.</summary>
    internal int? HorizontalCrsCode => HorizontalCrs is not null && TryParseEpsg(HorizontalCrs, out int code) ? code : null;

    /// <summary>The <c>--bbox</c> box, or <c>null</c> when not given.</summary>
    internal BoundingBox? Bounds => Bbox is not null && TryParseBbox(Bbox, out var bounds) ? bounds : null;

    /// <summary>The <c>--issue-date</c> as <c>yyyyMMdd</c>, or <c>null</c> when not given.</summary>
    internal string? IssueDateText => IssueDate is not null && TryParseDate(IssueDate, out var date)
        ? date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
        : null;

    /// <summary>The <c>--positive</c> direction, or <c>null</c> when not given.</summary>
    internal ZPositive? PositiveDirection => Positive is null ? null : TryParsePositive(Positive);

    /// <summary>The <c>--cell-size</c>, or <c>null</c> when not given.</summary>
    internal double? CellSizeValue => CellSize is null ? null : TryParseCellSize(CellSize);

    /// <summary>The <c>--statistic</c>, shoalest when not given.</summary>
    internal SoundingStatistic StatisticValue => (Statistic is null ? null : TryParseStatistic(Statistic)) ?? SoundingStatistic.Shoalest;

    internal static ZPositive? TryParsePositive(string text) => text.Trim().ToLowerInvariant() switch
    {
        "up" => ZPositive.Up,
        "down" => ZPositive.Down,
        _ => null,
    };

    internal static double? TryParseCellSize(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double size) && double.IsFinite(size) && size > 0 ? size : null;

    internal static SoundingStatistic? TryParseStatistic(string text) => text.Trim().ToLowerInvariant() switch
    {
        "shoalest" => SoundingStatistic.Shoalest,
        "mean" => SoundingStatistic.Mean,
        "deepest" => SoundingStatistic.Deepest,
        _ => null,
    };

    internal static bool TryParseEpsg(string text, out int code)
    {
        var value = text.Trim();
        if (value.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase))
            value = value[5..];
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out code) && code > 0;
    }

    internal static bool TryParseBbox(string text, out BoundingBox bounds)
    {
        bounds = new BoundingBox(0, 0, 0, 0);
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4) return false;
        var values = new double[4];
        for (int i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i])) return false;
        }
        if (values[0] >= values[2] || values[1] >= values[3]) return false;
        if (values[0] < -180 || values[2] > 180 || values[1] < -90 || values[3] > 90) return false;
        bounds = new BoundingBox(values[1], values[0], values[3], values[2]);
        return true;
    }

    private static bool TryParseDate(string text, out DateOnly date)
        => DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
