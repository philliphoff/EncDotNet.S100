using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Mcp.Tools.Sonar;

/// <summary>Reads the live sonar's status (MCP <c>get_sonar_status</c>).</summary>
/// <param name="sonar">The host's live sonar.</param>
public sealed class GetSonarStatusTool(ILiveSonar sonar)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_sonar_status";

    private readonly ILiveSonar _sonar = sonar ?? throw new ArgumentNullException(nameof(sonar));

    /// <summary>Reads it.</summary>
    /// <returns>The status.</returns>
    public ToolResult<GetSonarStatusResult> Invoke()
    {
        var now = _sonar.Read();
        var coverage = now.Status == LiveSonarStatus.Off ? null : now.Coverage;
        return ToolResult<GetSonarStatusResult>.Ok(new GetSonarStatusResult(
            now.Time,
            SonarDtos.Status(now.Status),
            now.Status == LiveSonarStatus.Running,
            SonarDtos.Source(now.SourceKind),
            [.. now.Inputs.Select(SonarDtos.Input)],
            now.LastPing,
            now.Extent,
            coverage?.CellSize,
            coverage is not null && now.Extent is { } extent
                ? SonarDtos.Round(LiveCoverageCells.SizeMeters(coverage, (extent.SouthLatitude + extent.NorthLatitude) / 2))
                : null,
            coverage?.HorizontalCrs,
            coverage is null ? null : SonarDtos.Reference(coverage.VerticalReference),
            SonarDtos.Datum(coverage?.VerticalDatumCode),
            now.WaterLevel is { } level ? SampleTool.ToWaterLevel(level, now.TideCatalogueDate) : null));
    }
}

/// <summary>Reads the observed sonar depth at a place beside the charted one (MCP <c>sample_sonar_depth</c>).</summary>
/// <param name="sonar">The host's live sonar.</param>
public sealed class SampleSonarDepthTool(ILiveSonar sonar)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "sample_sonar_depth";

    private readonly ILiveSonar _sonar = sonar ?? throw new ArgumentNullException(nameof(sonar));

    /// <summary>Reads it.</summary>
    /// <param name="position">The place, or <see langword="null"/> when none was given.</param>
    /// <returns>The reading, <c>sonar_off</c>, or <c>no_sonar_depth</c> where the sonar has seen nothing.</returns>
    public ToolResult<SampleSonarDepthResult> Invoke(GeoPosition? position)
    {
        if (position is not { } at)
            return Err(new InvalidArgument("latitude", "give latitude and longitude"));
        if (!(at.Latitude is >= -90 and <= 90))
            return Err(new InvalidArgument("latitude", "must be from -90 to 90"));
        if (!(at.Longitude is >= -180 and <= 180))
            return Err(new InvalidArgument("longitude", "must be from -180 to 180"));

        var now = _sonar.Read();
        if (now.Status == LiveSonarStatus.Off)
            return Err(new SonarOff());
        if (_sonar.ReadAt(at) is not { } reading)
            return Err(new NoSonarDepth(at.Latitude, at.Longitude));

        var sample = reading.Sample;
        DateTimeOffset? levelTime = reading.WaterLevel is null
            ? null
            : sample.VerticalReference == DynamicCoverageVerticalReferenceKind.VerticalDatum
                ? sample.LastObservedUtc + reading.Age
                : sample.LastObservedUtc;
        levelTime -= now.RecordingTimeOffset;
        return ToolResult<SampleSonarDepthResult>.Ok(new SampleSonarDepthResult(
            at.Latitude,
            at.Longitude,
            SonarDtos.Source(now.SourceKind),
            SonarDtos.Round(reading.TrustedDepth?.TotalMetres ?? sample.Depth),
            SonarDtos.Reference(sample.VerticalReference),
            SonarDtos.Datum(sample.VerticalDatumCode),
            float.IsFinite(sample.Uncertainty) ? SonarDtos.Round(sample.Uncertainty) : null,
            SonarDtos.Round(sample.Confidence),
            reading.TrustedDepth is not null,
            sample.HitCount,
            sample.LastObservedUtc,
            SonarDtos.Round(reading.Age.TotalSeconds),
            SonarDtos.Comparison(reading.Comparison),
            reading.Charted is { } charted ? SampleTool.ToValue(charted) : null,
            SonarDtos.Round(reading.AdjustedChartedDepth?.TotalMetres),
            levelTime,
            reading.WaterLevel is { } level ? SampleTool.ToWaterLevel(level, now.TideCatalogueDate) : null,
            SonarDtos.Round(reading.Difference?.TotalMetres),
            reading.Datum is { } datum ? SampleTool.Snake(datum) : null));
    }

    private static ToolResult<SampleSonarDepthResult> Err(ToolError error) => ToolResult<SampleSonarDepthResult>.Err(error);
}

/// <summary>Lists what the live sonar found in the water ahead (MCP <c>list_sonar_findings</c>).</summary>
/// <param name="sonar">The host's live sonar.</param>
public sealed class ListSonarFindingsTool(ILiveSonar sonar)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_sonar_findings";

    private readonly ILiveSonar _sonar = sonar ?? throw new ArgumentNullException(nameof(sonar));

    /// <summary>Lists them.</summary>
    /// <returns>The findings, and how much of the water ahead was checked.</returns>
    public ToolResult<ListSonarFindingsResult> Invoke()
    {
        var now = _sonar.Read();
        var report = now.Report;
        return ToolResult<ListSonarFindingsResult>.Ok(new ListSonarFindingsResult(
            SonarDtos.Status(now.Status),
            SonarDtos.Source(now.SourceKind),
            report?.HasLiveData ?? false,
            report?.Time,
            now.Draught.TotalMetres,
            now.RequiredUkc.TotalMetres,
            report is null ? null : SonarDtos.Corridor(report),
            SonarDtos.Round(report?.MinimumClearance?.TotalMetres),
            [.. (report?.Findings ?? []).Select(SonarDtos.Finding)]));
    }
}

/// <summary>Translates <c>Navigation</c>'s live depth types to what the tools return.</summary>
internal static class SonarDtos
{
    /// <summary>To the millimetre, as <c>sample</c> rounds.</summary>
    public static double Round(double value) => Math.Round(value, 3);

    /// <inheritdoc cref="Round(double)"/>
    public static double? Round(double? value) => value is { } v ? Round(v) : null;

    public static CheckRouteDatum? Datum(int? code) => code is { } c ? new CheckRouteDatum(c, VerticalDatums.GetLabel(c)) : null;

    public static string Status(LiveSonarStatus status) => status switch
    {
        LiveSonarStatus.Off => "off",
        LiveSonarStatus.NoInput => "no_input",
        LiveSonarStatus.NotPlaced => "not_placed",
        LiveSonarStatus.Finished => "finished",
        LiveSonarStatus.OwnShipOff => "own_ship_off",
        LiveSonarStatus.NoPosition => "no_position",
        LiveSonarStatus.WaitingForPings => "waiting_for_pings",
        LiveSonarStatus.InputFailed => "input_failed",
        LiveSonarStatus.NoCharts => "no_charts",
        LiveSonarStatus.Running => "running",
        _ => "failed",
    };

    public static string Source(LiveSonarSourceKind kind) => kind switch
    {
        LiveSonarSourceKind.Simulated => "simulator",
        LiveSonarSourceKind.Replayed => "recording",
        _ => "live",
    };

    public static SonarInputDto Input(LiveSonarInput input) => new(
        input.Id,
        input.Name,
        Source(input.Kind),
        input.State switch
        {
            LiveSonarInputState.Off => "off",
            LiveSonarInputState.Ready => "ready",
            LiveSonarInputState.Connecting => "connecting",
            LiveSonarInputState.Waiting => "waiting",
            LiveSonarInputState.NotPlaced => "not_placed",
            LiveSonarInputState.Receiving => "receiving",
            LiveSonarInputState.Finished => "finished",
            _ => "failed",
        },
        input.Error,
        input.LastPing);

    public static string Reference(DynamicCoverageVerticalReferenceKind reference) => reference switch
    {
        DynamicCoverageVerticalReferenceKind.VerticalDatum => "vertical_datum",
        DynamicCoverageVerticalReferenceKind.Unreduced => "waterline_unreduced",
        _ => "waterline",
    };

    public static string Comparison(LiveDepthComparison comparison) => comparison switch
    {
        LiveDepthComparison.Compared => "compared",
        LiveDepthComparison.NotConfirmed => "not_confirmed",
        LiveDepthComparison.NoChartedDepth => "no_charted_depth",
        LiveDepthComparison.ChartedSounding => "charted_sounding",
        LiveDepthComparison.DatumMismatch => "datum_mismatch",
        _ => "no_water_level",
    };

    public static SonarCorridorDto Corridor(LookAheadReport report)
    {
        return new SonarCorridorDto(
            Position(report.Corridor.Origin),
            Round(report.Corridor.Direction.TotalDegrees),
            Round(report.Corridor.Length.TotalMetres),
            Round(report.TrustedFraction),
            Share(report.ClearancePoints),
            Share(report.ComparedPoints));

        double Share(int points) => report.SampledPoints == 0 ? 0 : Round(points / (double)report.SampledPoints);
    }

    public static SonarFindingDto Finding(LookAheadFinding f) => new(
        f.Kind == LookAheadFindingKind.UkcBreach ? "ukc_breach" : "chart_discrepancy",
        Position(f.Position),
        Round(f.Bearing.TotalDegrees),
        Round(f.Range.TotalMetres),
        Round(f.DistanceAlong.TotalMetres),
        Round(f.TimeToReach?.TotalSeconds),
        Round(f.ObservedDepth.TotalMetres),
        Reference(f.VerticalReference),
        Datum(f.VerticalDatum),
        Round(f.Uncertainty?.TotalMetres),
        Round(f.Clearance?.TotalMetres),
        f.Charted is { } charted ? SampleTool.ToValue(charted) : null,
        Round(f.AdjustedChartedDepth?.TotalMetres),
        Round(f.Difference?.TotalMetres),
        f.Datum is { } datum ? SampleTool.Snake(datum) : null,
        Round(f.Confidence),
        f.ObservedAt,
        Round(f.Age.TotalSeconds));

    private static SonarPositionDto Position(GeoPosition p) => new(p.Latitude, p.Longitude);
}
