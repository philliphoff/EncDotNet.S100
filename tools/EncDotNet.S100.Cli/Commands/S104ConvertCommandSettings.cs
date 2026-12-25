using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Tides;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// Settings for <c>s100 s104 convert</c>: the NetCDF water level file to
/// read, the S-104 file to write, the vertical datum the heights written are
/// relative to (never guessed) and an optional constant or gridded offset to
/// it, and the times and area to keep.
/// </summary>
internal sealed class S104ConvertCommandSettings : CliSettings
{
    /// <summary>The default <c>waterLevelTrendThreshold</c>, in metres per hour.</summary>
    internal const double DefaultTrendThreshold = S104ConversionOptions.DefaultTrendThreshold;

    [CommandArgument(0, "<input>")]
    [Description("The NetCDF-CF model file (.nc, NetCDF-3 or NetCDF-4) holding water level on a regular latitude/longitude grid, or on a curvilinear grid or mesh to regrid with --cell-size.")]
    public string InputPath { get; init; } = string.Empty;

    [CommandOption("-o|--output <FILE>")]
    [Description("The S-104 HDF5 file to write (data coding format 2, regular grid).")]
    public string OutputPath { get; init; } = string.Empty;

    [CommandOption("--vertical-datum <DATUM>")]
    [Description("Required. The S-100 vertical datum the heights written are relative to: a code (3 = mean sea level, 12 = MLLW, 23 = LAT, ...) or an abbreviation (MSL, MLLW, LAT, ...). Without --datum-offset or --datum-offset-grid it must describe what the heights in the file are measured from (model output is usually mean sea level or a geoid), and the heights are written as the file gives them.")]
    public string? VerticalDatum { get; init; }

    [CommandOption("--datum-offset <METRES>")]
    [Description("A constant offset, in metres, from the file's own datum to --vertical-datum: the height of the file's datum above that datum (negative when it lies below). Every height written is the file's height plus the offset; fill values, trends and uncertainty don't change. For example, model heights above mean sea level where mean sea level lies 1.2 m above LAT: --vertical-datum LAT --datum-offset 1.2. At most 20 m either way. Default: 0, heights written as given. Not with --datum-offset-grid.")]
    public string? DatumOffset { get; init; }

    [CommandOption("--datum-offset-grid <FILE>")]
    [Description("A NetCDF-CF file of offsets that vary over the area, on a regular latitude/longitude grid in length units (m, cm, mm or ft), such as a separation grid of mean sea level above LAT. Same sign convention as --datum-offset: each offset is the height of the file's datum above --vertical-datum, and written height = file height + offset, the offset interpolated bilinearly at each node. Every node written with a height must lie inside the grid and next to offsets that aren't missing, each at most 20 m either way, or nothing is written (exit 2). Not with --datum-offset.")]
    public string? DatumOffsetGrid { get; init; }

    [CommandOption("--datum-offset-variable <NAME>")]
    [Description("With --datum-offset-grid, the offset variable to read. Default: the only variable on the grid with length units.")]
    public string? DatumOffsetVariable { get; init; }

    [CommandOption("--data-dynamicity <CODE>")]
    [Description("The S-104 dataDynamicity: 1 observation, 2 astronomical prediction, 3 analysis or hybrid, 5 hydrodynamic forecast (default). 4 (hindcast) was dropped in S-104 Edition 2.0.0.")]
    [DefaultValue(S104ConversionOptions.DefaultDataDynamicity)]
    public int DataDynamicity { get; init; } = S104ConversionOptions.DefaultDataDynamicity;

    [CommandOption("--variable <NAME>")]
    [Description("The water level variable to read. Default: the variable whose CF standard_name is sea_surface_height_above_geoid, _above_mean_sea_level, _above_geopotential_datum, _above_reference_datum, water_surface_height_above_reference_datum or sea_surface_height.")]
    public string? Variable { get; init; }

    [CommandOption("--bbox <BBOX>")]
    [Description("Keep the grid nodes in a WGS-84 bounding box 'minLon,minLat,maxLon,maxLat' (e.g. --bbox -1.5,50.0,-1.0,50.5); with --cell-size, regrid only this area. Default: the whole grid.")]
    public string? Bbox { get; init; }

    [CommandOption("--from <TIME>")]
    [Description("The first time to keep: ISO 8601 (2026-11-13T12:00Z) or a date. Without an offset it's UTC. Default: the file's first time.")]
    public string? From { get; init; }

    [CommandOption("--to <TIME>")]
    [Description("The last time to keep, like --from. Default: the file's last time.")]
    public string? To { get; init; }

    [CommandOption("--step <STEP>")]
    [Description("Keep a time every STEP from the first: minutes, or with a unit (30m, 1h, 90s). A multiple of the file's step; S-104 needs an even step of at most 65,535 s. Default: every time in the file, which must be evenly spaced.")]
    public string? Step { get; init; }

    [CommandOption("--regrid")]
    [Description("Regrid water level on a curvilinear grid (ROMS) or an unstructured mesh (FVCOM, ADCIRC, UGRID) linearly to a regular grid: bilinear within the model's grid cells, barycentric within its mesh triangles, fill where the model has no value. S-104 Edition 2.0.0 allows only a regular grid, so those files need it. Needs --cell-size; refused for a regular grid.")]
    public bool Regrid { get; init; }

    [CommandOption("--cell-size <DEGREES>")]
    [Description("With --regrid, the size of the regular grid's cells, in degrees (e.g. 0.01). Grid points are whole multiples of the size.")]
    public string? CellSize { get; init; }

    [CommandOption("--trend-threshold <M_PER_HOUR>")]
    [Description("The waterLevelTrendThreshold, in metres per hour: a level changing more slowly than this over 60 minutes is steady. Trends are derived from consecutive heights. Default 0.2.")]
    [DefaultValue(DefaultTrendThreshold)]
    public double TrendThreshold { get; init; } = DefaultTrendThreshold;

    [CommandOption("--issue <TIME>")]
    [Description("The dataset's issue time, like --from. Default: the file's forecast_reference_time, else its date_issued or date_created attribute, else now.")]
    public string? Issue { get; init; }

    public override ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(InputPath))
        {
            return ValidationResult.Error("A NetCDF input file is required.");
        }

        if (!File.Exists(InputPath))
        {
            return ValidationResult.Error($"Input file not found: {InputPath}");
        }

        if (string.IsNullOrWhiteSpace(OutputPath))
        {
            return ValidationResult.Error("An output path is required (-o|--output).");
        }

        if (string.IsNullOrWhiteSpace(VerticalDatum))
        {
            return ValidationResult.Error(
                "--vertical-datum is required: give the S-100 vertical datum the file's heights are relative to (for example 3 or MSL for mean sea level), or the datum to move them to with --datum-offset. It isn't guessed.");
        }

        if (!TryParseVerticalDatum(VerticalDatum, out _))
        {
            return ValidationResult.Error($"--vertical-datum '{VerticalDatum}' isn't an S-100 vertical datum code (1 to 49) or abbreviation (MSL, MLLW, LAT, ...).");
        }

        if (DataDynamicity == 4)
        {
            return ValidationResult.Error("--data-dynamicity 4 (hydrodynamic hindcast) was dropped in S-104 Edition 2.0.0 (Table 12-10); use 3 (analysis or hybrid) or 5 (hydrodynamic forecast).");
        }

        if (DataDynamicity is not (1 or 2 or 3 or 5))
        {
            return ValidationResult.Error("--data-dynamicity must be 1, 2, 3 or 5 (S-104 Edition 2.0.0 Table 12-10).");
        }

        if (Bbox is not null && !TryParseBbox(Bbox, out _))
        {
            return ValidationResult.Error("--bbox must be four numbers minLon,minLat,maxLon,maxLat with minLon < maxLon and minLat < maxLat.");
        }

        if (From is not null && !TideCli.TryParseTime(From, TimeZoneInfo.Utc, out _))
        {
            return ValidationResult.Error($"--from '{From}' isn't an ISO 8601 time or date.");
        }

        if (To is not null && !TideCli.TryParseTime(To, TimeZoneInfo.Utc, out _))
        {
            return ValidationResult.Error($"--to '{To}' isn't an ISO 8601 time or date.");
        }

        if (From is not null && To is not null && FromUtc > ToUtc)
        {
            return ValidationResult.Error("--from is after --to.");
        }

        if (Issue is not null && !TideCli.TryParseTime(Issue, TimeZoneInfo.Utc, out _))
        {
            return ValidationResult.Error($"--issue '{Issue}' isn't an ISO 8601 time or date.");
        }

        if (Step is not null && (!TideCli.TryParseStep(Step, out var step) || step.TotalSeconds > ushort.MaxValue))
        {
            return ValidationResult.Error($"--step '{Step}' isn't a step of at most {ushort.MaxValue} seconds, such as 30, 30m, 1h or 90s.");
        }

        if (CellSize is not null && TryParseCellSize(CellSize) is null)
        {
            return ValidationResult.Error($"--cell-size '{CellSize}' isn't a positive number of degrees, such as 0.01.");
        }

        if (!double.IsFinite(TrendThreshold) || TrendThreshold < 0)
        {
            return ValidationResult.Error("--trend-threshold must be a non-negative number of metres per hour.");
        }

        return ValidationResult.Success();
    }

    /// <summary>The S-100 vertical datum code given.</summary>
    internal int VerticalDatumCode => TryParseVerticalDatum(VerticalDatum, out var code) ? code : 0;

    /// <summary>
    /// Parses <c>--datum-offset</c>: a number of metres in the invariant
    /// culture. Non-finite values parse, and the command refuses them.
    /// </summary>
    internal static bool TryParseDatumOffset(string text, out double offset) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out offset);

    /// <summary>The bounding box given, or <see langword="null"/>.</summary>
    internal BoundingBox? Bounds =>
        Bbox is not null && TryParseBbox(Bbox, out var box) ? box : null;

    /// <summary>The first time given, in UTC, or <see langword="null"/>.</summary>
    internal DateTime? FromUtc => ParseUtc(From);

    /// <summary>The last time given, in UTC, or <see langword="null"/>.</summary>
    internal DateTime? ToUtc => ParseUtc(To);

    /// <summary>The issue time given, in UTC, or <see langword="null"/>.</summary>
    internal DateTime? IssueUtc => ParseUtc(Issue);

    /// <summary>The regrid cell size given, in degrees, or <see langword="null"/>.</summary>
    internal double? CellSizeDegrees => CellSize is null ? null : TryParseCellSize(CellSize);

    /// <summary>The step given, or <see langword="null"/>.</summary>
    internal TimeSpan? StepSpan => Step is not null && TideCli.TryParseStep(Step, out var step) ? step : null;

    /// <summary>
    /// Parses a vertical datum: an S-100 code (S-100 Part 17 vertical datum
    /// register, <see cref="VerticalDatums"/>), an abbreviation such as
    /// <c>MSL</c> or <c>MLLW</c>, or a <see cref="DataModel.VerticalDatum"/> name.
    /// </summary>
    internal static bool TryParseVerticalDatum(string? text, out int code)
    {
        code = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            code = number;
            return VerticalDatums.TryGetLabel(number, out _);
        }

        if (!S104TidePredictions.TryGetVerticalDatum(new TideDatum(value, 0), out var datum))
        {
            return false;
        }

        code = (int)datum;
        return true;
    }

    internal static bool TryParseBbox(string text, out BoundingBox box)
    {
        box = new BoundingBox(0, 0, 0, 0);
        if (!CompositeViewportBuilder.TryParseDoubles(text, 4, out var values))
        {
            return false;
        }

        if (values[0] >= values[2] || values[1] >= values[3])
        {
            return false;
        }

        box = new BoundingBox(values[1], values[0], values[3], values[2]);
        return true;
    }

    internal static double? TryParseCellSize(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double size) && double.IsFinite(size) && size > 0 ? size : null;

    private static DateTime? ParseUtc(string? text) =>
        text is not null && TideCli.TryParseTime(text, TimeZoneInfo.Utc, out var time) ? time.UtcDateTime : null;
}
