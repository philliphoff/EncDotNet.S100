using System.ComponentModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Mcp.Tools.Sonar;

// The live sonar tools (#2140): the host seam and the JSON the tools return.
// The comparisons are LookAheadEvaluator's; the tools only translate them.

/// <summary>Whether a host's live sonar is working, and if not, why.</summary>
public enum LiveSonarStatus
{
    /// <summary>Switched off.</summary>
    Off,

    /// <summary>Own ship is off, so there's no position to sound from.</summary>
    OwnShipOff,

    /// <summary>No input is switched on.</summary>
    NoInput,

    /// <summary>There's no current position and heading.</summary>
    NoPosition,

    /// <summary>No input has had a usable ping lately.</summary>
    WaitingForPings,

    /// <summary>Pings arrive, but own ship's position and heading at their times aren't known.</summary>
    NotPlaced,

    /// <summary>The recording has been played to its end.</summary>
    Finished,

    /// <summary>No input that's on can be opened.</summary>
    InputFailed,

    /// <summary>The simulator has no charted depth to sound here.</summary>
    NoCharts,

    /// <summary>The last look at the sonar went wrong; the next one tries again.</summary>
    Failed,

    /// <summary>Pings are arriving and the water ahead is checked.</summary>
    Running,
}

/// <summary>Whether a host's sonar depths are measured now.</summary>
public enum LiveSonarSourceKind
{
    /// <summary>Measured now by a sonar.</summary>
    Live,

    /// <summary>Made up, by SoundCharts from the loaded charts or by an add-in.</summary>
    Simulated,

    /// <summary>Measured earlier, and played back.</summary>
    Replayed,
}

/// <summary>What one of a host's sonar inputs is doing.</summary>
public enum LiveSonarInputState
{
    /// <summary>Switched off.</summary>
    Off,

    /// <summary>Switched on, while the sonar itself is off.</summary>
    Ready,

    /// <summary>Opening.</summary>
    Connecting,

    /// <summary>Open, with no usable ping lately.</summary>
    Waiting,

    /// <summary>Pings arrive, but own ship's position and heading at their times aren't known.</summary>
    NotPlaced,

    /// <summary>Pings are arriving.</summary>
    Receiving,

    /// <summary>It can't be opened or read.</summary>
    Failed,

    /// <summary>The recording has been played to its end.</summary>
    Finished,
}

/// <summary>One of a host's sonar inputs.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">Whether its depths are measured now, made up by a simulator or played back.</param>
/// <param name="State">What it's doing.</param>
/// <param name="Error">Why it failed, or <see langword="null"/>.</param>
/// <param name="LastPing">When its last usable ping was taken, or <see langword="null"/> for none.</param>
public sealed record LiveSonarInput(
    string Id, string Name, LiveSonarSourceKind Kind, LiveSonarInputState State, string? Error = null, DateTimeOffset? LastPing = null);

/// <summary>A host's live sonar at one moment.</summary>
public sealed class LiveSonarSnapshot
{
    /// <summary>When the snapshot was taken, UTC.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>Whether the sonar is working.</summary>
    public required LiveSonarStatus Status { get; init; }

    /// <summary>Whether depths are measured now, made up by a simulator or played back.</summary>
    public required LiveSonarSourceKind SourceKind { get; init; }

    /// <summary>Every input, switched on or not.</summary>
    public IReadOnlyList<LiveSonarInput> Inputs { get; init; } = [];

    /// <summary>What was added to a recording's times to play it now; zero when it's not a recording.</summary>
    public TimeSpan RecordingTimeOffset { get; init; }

    /// <summary>The swath's grid and vertical reference, or <see langword="null"/> when the sonar is off.</summary>
    public DynamicCoverageMetadata? Coverage { get; init; }

    /// <summary>The box round the swath, or <see langword="null"/> when nothing has been observed.</summary>
    public BoundingBox? Extent { get; init; }

    /// <summary>When the last ping in the swath was taken, or <see langword="null"/> for none.</summary>
    public DateTimeOffset? LastPing { get; init; }

    /// <summary>
    /// The water level that reduces depths to a datum, and why if it doesn't
    /// apply; <see langword="null"/> when depths are left below the waterline.
    /// </summary>
    public WaterLevelAtPoint? WaterLevel { get; init; }

    /// <summary>The vessel's draught the water ahead is judged by.</summary>
    public Depth Draught { get; init; }

    /// <summary>The under-keel clearance the water ahead is judged by.</summary>
    public Depth RequiredUkc { get; init; }

    /// <summary>The last look at the water ahead, or <see langword="null"/> while the sonar isn't working.</summary>
    public LookAheadReport? Report { get; init; }

    /// <summary>The date of the tide station data that water levels are predicted from, or <see langword="null"/>.</summary>
    public DateTimeOffset? TideCatalogueDate { get; init; }
}

/// <summary>
/// The live sonar a host offers the sonar tools. Every member is safe to call
/// from any thread.
/// </summary>
public interface ILiveSonar
{
    /// <summary>Reads the sonar now.</summary>
    /// <returns>What it holds.</returns>
    LiveSonarSnapshot Read();

    /// <summary>Reads the live depth at a place beside the chart's (<see cref="LookAheadEvaluator.ReadAt"/>).</summary>
    /// <param name="position">The place, in WGS-84.</param>
    /// <returns>The reading, or <see langword="null"/> where the sonar has seen nothing.</returns>
    LiveDepthReading? ReadAt(GeoPosition position);
}

/// <summary>A position.</summary>
[Description("A position, WGS-84 decimal degrees.")]
public sealed record SonarPositionDto(
    [property: Description("Latitude, decimal degrees.")] double Latitude,
    [property: Description("Longitude, decimal degrees.")] double Longitude);

/// <summary>One sonar input.</summary>
[Description("One of the sonar's inputs.")]
public sealed record SonarInputDto(
    [property: Description("The input's id.")] string Id,
    [property: Description("Its name in the Sonar panel.")] string Name,
    [property: Description("'live', 'simulator' or 'recording', as source.")] string Kind,
    [property: Description("'receiving', or why not: 'off', 'ready' (on, but the sonar is off), 'connecting', 'waiting' (no pings), 'not_placed' (pings arrive, but own ship's position and heading at their times aren't known), 'failed' or 'finished' (a recording has ended).")] string State,
    [property: Description("Why it failed, or null.")] string? Error,
    [property: Description("When its last usable ping was taken, UTC; null for none.")] DateTimeOffset? LastPingAt);

/// <summary>What get_sonar_status returns.</summary>
[Description("The live forward-looking sonar.")]
public sealed record GetSonarStatusResult(
    [property: Description("When this was read, UTC.")] DateTimeOffset Time,
    [property: Description("'running', or why it isn't: 'off', 'no_input' (none is switched on), 'own_ship_off', 'no_position', 'waiting_for_pings', 'not_placed' (pings arrive, but own ship's position and heading at their times aren't known), 'input_failed' (see inputs), 'finished' (a recording has ended), 'no_charts' (the simulator has no charted depth here) or 'failed' (the last look went wrong; the next one tries again).")] string Status,
    [property: Description("True while pings arrive and the water ahead is checked (status 'running').")] bool Active,
    [property: Description("'live' (measured now by the inputs that are on), 'simulator' (pings made up, by SoundCharts from the loaded charts or by an add-in: not observations) or 'recording' (measured earlier and played back as if now: the water ahead isn't checked). What's set, also while the sonar is off.")] string Source,
    [property: Description("Every input, switched on or not. All the live ones that are on add to one swath.")] IReadOnlyList<SonarInputDto> Inputs,
    [property: Description("When the last ping in the swath was taken, UTC; null for none.")] DateTimeOffset? LastPingAt,
    [property: Description("The box round the swath, which reaches past the soundings; null when nothing has been observed.")] BoundingBox? Bounds,
    [property: Description("The side of a grid cell in horizontalCrs units; null when the sonar is off.")] double? CellSize,
    [property: Description("The side of a cell on the ground in the middle of bounds, metres; null without bounds.")] double? CellSizeOnGroundMeters,
    [property: Description("The grid's CRS, such as 'EPSG:3857'; null when the sonar is off.")] string? HorizontalCrs,
    [property: Description("What observed depths are measured from: 'waterline' (the present water surface), 'vertical_datum' (reduced to verticalDatum) or 'waterline_unreduced' (asked to reduce, but no water level applies, so still below the surface). Null when the sonar is off.")] string? VerticalReference,
    [property: Description("The datum depths are reduced to, when verticalReference is 'vertical_datum'; null otherwise or when not declared.")] CheckRouteDatum? VerticalDatum,
    [property: Description("The water level that reduced the last ping, and why if it doesn't apply; null when depths are left below the waterline.")] SampleWaterLevel? WaterLevel);

/// <summary>What sample_sonar_depth returns.</summary>
[Description("The observed sonar depth at a place, beside the charted depth. The charted depth stays the official one.")]
public sealed record SampleSonarDepthResult(
    [property: Description("The place's latitude, decimal degrees.")] double Latitude,
    [property: Description("The place's longitude, decimal degrees.")] double Longitude,
    [property: Description("'live', 'simulator' (made up: not an observation) or 'recording' (measured earlier), as get_sonar_status gives it.")] string Source,
    [property: Description("The observed depth in metres, positive down, measured from verticalReference: the confirmed depth, or the last one seen while confirmed is false.")] double ObservedDepthMeters,
    [property: Description("'waterline', 'vertical_datum' or 'waterline_unreduced', as get_sonar_status gives it.")] string VerticalReference,
    [property: Description("The datum the observed depth is reduced to, or null.")] CheckRouteDatum? VerticalDatum,
    [property: Description("The observed depth's vertical uncertainty in metres, or null when not known.")] double? UncertaintyMeters,
    [property: Description("The observation's confidence, 0 to 1.")] double Confidence,
    [property: Description("True when enough recent pings agree on the depth. Only a confirmed depth is compared or raises a finding.")] bool Confirmed,
    [property: Description("How many soundings the cell has had.")] int Soundings,
    [property: Description("When the place was last observed, UTC.")] DateTimeOffset ObservedAt,
    [property: Description("How old the observation is, seconds.")] double AgeSeconds,
    [property: Description("'compared', or why differenceMeters is null: 'not_confirmed', 'no_charted_depth', 'charted_sounding' (the only charted depth is a nearby sounding, not the depth here), 'datum_mismatch' or 'no_water_level'.")] string Comparison,
    [property: Description("The charted depth on its own datum, as sample returns it; null where there's none.")] ChartedDepthValue? Charted,
    [property: Description("The charted depth plus the water level, metres below the surface: what sample returns as availableDepthMeters at waterLevelTime. Null when no water level applies.")] double? AdjustedChartedDepthMeters,
    [property: Description("The time the water level is for, UTC: observedAt for a depth below the waterline, else now; for a recording, when it was recorded. Null without a water level.")] DateTimeOffset? WaterLevelTime,
    [property: Description("The water level read for the comparison, as sample returns it; null when there's no charted depth to compare with.")] SampleWaterLevel? WaterLevel,
    [property: Description("The observed depth less the charted one on the same reference, metres: negative where the sonar reads shallower. Null unless comparison is 'compared'.")] double? DifferenceMeters,
    [property: Description("Whether the datums compared are the 'same' or 'unknown' (one isn't declared, so the difference is uncertain) or 'different'; null when nothing was compared.")] string? Datum);

/// <summary>The water ahead that the findings are for.</summary>
[Description("The water ahead of the vessel that was checked, along its expected path.")]
public sealed record SonarCorridorDto(
    [property: Description("The bow, where it starts.")] SonarPositionDto Origin,
    [property: Description("The direction of travel at the bow, degrees true.")] double DirectionDegrees,
    [property: Description("How far ahead it reaches along the path, metres.")] double LengthMeters,
    [property: Description("The share of it with a confirmed depth, 0 to 1. The rest was not checked.")] double ConfirmedFraction,
    [property: Description("The share of it where the clearance was worked out, 0 to 1.")] double ClearanceFraction,
    [property: Description("The share of it compared with the chart, 0 to 1.")] double ComparedFraction);

/// <summary>A place ahead that needs attention.</summary>
[Description("A place ahead with too little water, or shallower than the chart.")]
public sealed record SonarFindingDto(
    [property: Description("'ukc_breach' (less than the required under-keel clearance) or 'chart_discrepancy' (shallower than the chart by more than 1 m: perhaps an uncharted shoal).")] string Kind,
    [property: Description("The worst point.")] SonarPositionDto Position,
    [property: Description("Its bearing from the bow, degrees true.")] double BearingDegrees,
    [property: Description("Its distance from the bow, metres.")] double RangeMeters,
    [property: Description("Its distance along the expected path, metres.")] double DistanceAlongMeters,
    [property: Description("The time to reach it at the present speed, seconds; null when stopped.")] double? TimeToReachSeconds,
    [property: Description("The observed depth in metres, positive down, measured from verticalReference.")] double ObservedDepthMeters,
    [property: Description("'waterline', 'vertical_datum' or 'waterline_unreduced'.")] string VerticalReference,
    [property: Description("The datum the observed depth is reduced to, or null.")] CheckRouteDatum? VerticalDatum,
    [property: Description("The observed depth's vertical uncertainty in metres, or null when not known.")] double? UncertaintyMeters,
    [property: Description("The under-keel clearance there, metres; negative when the keel would touch. Null when the depth of water isn't known.")] double? ClearanceMeters,
    [property: Description("The charted depth on its own datum, as sample returns it; null where there's none.")] ChartedDepthValue? Charted,
    [property: Description("The charted depth plus the water level, metres; null when no water level applies.")] double? AdjustedChartedDepthMeters,
    [property: Description("The observed depth less the charted one on the same reference, metres: negative where the sonar reads shallower. Null when they can't be compared.")] double? DifferenceMeters,
    [property: Description("Whether the datums compared are the 'same' or 'unknown' (one isn't declared, so the difference is uncertain) or 'different'; null when nothing was compared.")] string? Datum,
    [property: Description("The observation's confidence, 0 to 1.")] double Confidence,
    [property: Description("When it was last observed, UTC.")] DateTimeOffset ObservedAt,
    [property: Description("How old the observation was when checked, seconds.")] double AgeSeconds);

/// <summary>What list_sonar_findings returns.</summary>
[Description("What the live sonar found in the water ahead. No findings isn't an all-clear: see checked and corridor.")]
public sealed record ListSonarFindingsResult(
    [property: Description("The sonar's status, as get_sonar_status gives it.")] string Status,
    [property: Description("'live', 'simulator' (depths made up: not observations) or 'recording' (nothing is checked), as get_sonar_status gives it.")] string Source,
    [property: Description("False when nothing ahead has a confirmed depth, or the sonar isn't running: the water ahead was not checked.")] bool Checked,
    [property: Description("When the water ahead was last checked, UTC; null when the sonar isn't running.")] DateTimeOffset? CheckedAt,
    [property: Description("The draught used, metres.")] double DraughtMeters,
    [property: Description("The required under-keel clearance used, metres.")] double RequiredUkcMeters,
    [property: Description("The water checked and how much of it the sonar has confirmed; null when the sonar isn't running.")] SonarCorridorDto? Corridor,
    [property: Description("The least under-keel clearance ahead, metres; null when none was worked out.")] double? MinimumClearanceMeters,
    [property: Description("Too little water first, then shallower than the chart, each worst first, at most 10 of each.")] IReadOnlyList<SonarFindingDto> Findings);

/// <summary>The live sonar is off.</summary>
[Description("Raised when the live sonar is off, so there's no swath to sample.")]
public sealed record SonarOff() : ToolError(
    "sonar_off",
    "The live sonar is off. Turn on Forward-looking sonar in the Sonar panel.");

/// <summary>The sonar has no depth at a place.</summary>
[Description("Raised when the live sonar has seen nothing at the place.")]
public sealed record NoSonarDepth(
    [property: Description("The latitude asked for.")] double Latitude,
    [property: Description("The longitude asked for.")] double Longitude) : ToolError(
    "no_sonar_depth",
    FormattableString.Invariant($"The live sonar has seen nothing at {Latitude}, {Longitude}. get_sonar_status gives the swath's bounds; sample gives the charted depth."));
