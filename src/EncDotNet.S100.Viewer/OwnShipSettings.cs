using System.Text.Json.Serialization;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// User-configured own-ship vessel dimensions. Persisted as part of
/// <see cref="ViewerSettings"/> and consumed by the own-ship dynamic
/// source so the renderer can draw a true-scale hull outline at
/// close zoom.
/// </summary>
/// <remarks>
/// <para>
/// All measurements are in metres. The four offsets describe the
/// position of the GPS / reference point relative to the hull
/// rectangle, matching the IEC 62388 CCRP convention:
/// </para>
/// <list type="bullet">
///   <item><description><see cref="LengthMetres"/> — overall bow-to-stern length.</description></item>
///   <item><description><see cref="BeamMetres"/> — overall port-to-starboard beam.</description></item>
///   <item><description><see cref="BowOffsetMetres"/> — distance aft of bow to the GPS antenna.</description></item>
///   <item><description><see cref="PortOffsetMetres"/> — distance starboard of port side to the antenna.</description></item>
/// </list>
/// <para>
/// Defaults model a small ~50 m vessel with an amidships,
/// centreline antenna — visible at moderate zoom levels for a
/// default-config user.
/// </para>
/// </remarks>
public sealed class OwnShipSettings
{
    /// <summary>Bow-to-stern length in metres. Default 50.</summary>
    public double LengthMetres { get; set; } = 50.0;

    /// <summary>Port-to-starboard beam in metres. Default 10.</summary>
    public double BeamMetres { get; set; } = 10.0;

    /// <summary>GPS antenna distance aft of bow in metres. Default 25 (amidships).</summary>
    public double BowOffsetMetres { get; set; } = 25.0;

    /// <summary>GPS antenna distance starboard of port side in metres. Default 5 (centreline).</summary>
    public double PortOffsetMetres { get; set; } = 5.0;

    /// <summary>The speed of the DEAD SLOW engine order, in knots. Default 3 (own-ship UX design Q7).</summary>
    public double DeadSlowKnots { get; set; } = 3.0;

    /// <summary>The speed of the SLOW engine order, in knots. Default 6.</summary>
    public double SlowKnots { get; set; } = 6.0;

    /// <summary>The speed of the HALF engine order, in knots. Default 9.</summary>
    public double HalfKnots { get; set; } = 9.0;

    /// <summary>The speed of the FULL engine order, in knots. Default 12.</summary>
    public double FullKnots { get; set; } = 12.0;

    /// <summary>The Gentle rate of turn, in degrees per minute. Default 60 (1°/s).</summary>
    public double GentleTurnDegreesPerMinute { get; set; } = 60.0;

    /// <summary>The Standard rate of turn, in degrees per minute. Default 180 (3°/s).</summary>
    public double StandardTurnDegreesPerMinute { get; set; } = 180.0;

    /// <summary>The Hard rate of turn, in degrees per minute. Default 600 (10°/s).</summary>
    public double HardTurnDegreesPerMinute { get; set; } = 600.0;

    /// <summary>
    /// Whether continuous chart-based under-keel clearance and forward
    /// look-ahead grounding monitoring is enabled for own ship (#2317).
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool LookAheadEnabled { get; set; } = true;

    /// <summary>
    /// Optional own-ship draught override in metres. When <see langword="null"/>,
    /// own-ship look-ahead reads the shared draught from <c>SonarState</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DraftMetres { get; set; }

    /// <summary>
    /// Optional fixed squat allowance in metres for own-ship live UKC.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SquatMetres { get; set; }

    /// <summary>
    /// Optional required under-keel clearance override in metres. When
    /// <see langword="null"/>, own-ship look-ahead reads the shared value from
    /// <c>SonarState</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RequiredUkcMetres { get; set; }
}
