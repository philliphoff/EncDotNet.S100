using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Pipelines;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// Settings for <c>s100 s111 convert</c>: the NetCDF current file to read,
/// the S-111 file to write, the variables and level to read, and the times
/// and area to keep.
/// </summary>
internal sealed class S111ConvertCommandSettings : CliSettings
{
    [CommandArgument(0, "<input>")]
    [Description("The NetCDF-CF model file (.nc, NetCDF-3 or NetCDF-4) holding surface currents on a regular latitude/longitude grid, a curvilinear grid (ROMS) or an unstructured mesh (FVCOM, UGRID).")]
    public string InputPath { get; init; } = string.Empty;

    [CommandOption("-o|--output <FILE>")]
    [Description("The S-111 HDF5 file to write: data coding format 2 from a regular grid, or 3 (ungeorectified grid, the model's own points) from a curvilinear grid or a mesh.")]
    public string OutputPath { get; init; } = string.Empty;

    [CommandOption("--data-dynamicity <CODE>")]
    [Description("The S-111 dataDynamicity: 1 observation, 2 astronomical prediction, 3 analysis or hybrid, 4 hydrodynamic hindcast, 5 hydrodynamic forecast (default), 6 to 10 differences (S-111 Edition 2.0.0 Table 12-10).")]
    [DefaultValue(S111ConversionOptions.DefaultDataDynamicity)]
    public int DataDynamicity { get; init; } = S111ConversionOptions.DefaultDataDynamicity;

    [CommandOption("--u-variable <NAME>")]
    [Description("The eastward velocity variable, with --v-variable; on a curvilinear grid it may be the grid's x component (ROMS u), turned to east with the grid angle. Default: the variables whose CF standard_name is eastward_/northward_sea_water_velocity (or their surface_ forms), else sea_water_x/y_velocity, else sea_water_speed with sea_water_velocity_to_direction.")]
    public string? UVariable { get; init; }

    [CommandOption("--v-variable <NAME>")]
    [Description("The northward velocity variable, with --u-variable; on a curvilinear grid it may be the grid's y component (ROMS v).")]
    public string? VVariable { get; init; }

    [CommandOption("--speed-variable <NAME>")]
    [Description("The current speed variable, with --direction-variable, in place of --u-variable and --v-variable.")]
    public string? SpeedVariable { get; init; }

    [CommandOption("--direction-variable <NAME>")]
    [Description("The current direction variable, with --speed-variable. Its CF standard_name must say whether it points toward (sea_water_velocity_to_direction) or from (sea_water_velocity_from_direction) where the current goes.")]
    public string? DirectionVariable { get; init; }

    [CommandOption("--depth <METRES>")]
    [Description("The depth of the level to read, in metres below the sea surface. With several z-levels it picks one (default: the shallowest); with one level it must match the file's, or states the depth when the file gives none.")]
    public double? Depth { get; init; }

    [CommandOption("--bbox <BBOX>")]
    [Description("Keep the grid nodes, or the points of a curvilinear grid or mesh, in a WGS-84 bounding box 'minLon,minLat,maxLon,maxLat' (e.g. --bbox -1.5,50.0,-1.0,50.5). Default: the whole grid.")]
    public string? Bbox { get; init; }

    [CommandOption("--from <TIME>")]
    [Description("The first time to keep: ISO 8601 (2026-11-13T12:00Z) or a date. Without an offset it's UTC. Default: the file's first time.")]
    public string? From { get; init; }

    [CommandOption("--to <TIME>")]
    [Description("The last time to keep, like --from. Default: the file's last time.")]
    public string? To { get; init; }

    [CommandOption("--step <STEP>")]
    [Description("Keep a time every STEP from the first: minutes, or with a unit (30m, 1h, 90s). A multiple of the file's step; S-111 needs an even step of at most 65,535 s. Default: every time in the file, which must be evenly spaced.")]
    public string? Step { get; init; }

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

        if (DataDynamicity is < 1 or > 10)
        {
            return ValidationResult.Error("--data-dynamicity must be 1 to 10 (S-111 Edition 2.0.0 Table 12-10).");
        }

        bool velocity = UVariable is not null || VVariable is not null;
        bool speed = SpeedVariable is not null || DirectionVariable is not null;
        if (velocity && speed)
        {
            return ValidationResult.Error("Give either --u-variable and --v-variable or --speed-variable and --direction-variable, not both.");
        }

        if (velocity && (string.IsNullOrWhiteSpace(UVariable) || string.IsNullOrWhiteSpace(VVariable)))
        {
            return ValidationResult.Error("--u-variable and --v-variable go together.");
        }

        if (speed && (string.IsNullOrWhiteSpace(SpeedVariable) || string.IsNullOrWhiteSpace(DirectionVariable)))
        {
            return ValidationResult.Error("--speed-variable and --direction-variable go together.");
        }

        if (Depth is { } depth && !double.IsFinite(depth))
        {
            return ValidationResult.Error("--depth must be a number of metres below the sea surface.");
        }

        if (Bbox is not null && !S104ConvertCommandSettings.TryParseBbox(Bbox, out _))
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
            return ValidationResult.Error(string.Create(CultureInfo.InvariantCulture, $"--step '{Step}' isn't a step of at most {ushort.MaxValue} seconds, such as 30, 30m, 1h or 90s."));
        }

        return ValidationResult.Success();
    }

    /// <summary>The bounding box given, or <see langword="null"/>.</summary>
    internal BoundingBox? Bounds =>
        Bbox is not null && S104ConvertCommandSettings.TryParseBbox(Bbox, out var box) ? box : null;

    /// <summary>The first time given, in UTC, or <see langword="null"/>.</summary>
    internal DateTime? FromUtc => ParseUtc(From);

    /// <summary>The last time given, in UTC, or <see langword="null"/>.</summary>
    internal DateTime? ToUtc => ParseUtc(To);

    /// <summary>The issue time given, in UTC, or <see langword="null"/>.</summary>
    internal DateTime? IssueUtc => ParseUtc(Issue);

    /// <summary>The step given, or <see langword="null"/>.</summary>
    internal TimeSpan? StepSpan => Step is not null && TideCli.TryParseStep(Step, out var step) ? step : null;

    private static DateTime? ParseUtc(string? text) =>
        text is not null && TideCli.TryParseTime(text, TimeZoneInfo.Utc, out var time) ? time.UtcDateTime : null;
}
