using System.Collections.Frozen;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Settings of an <see cref="AreaEncounterMonitor"/>: which vessels take part
/// and which pairs are quiet by default.
/// </summary>
public sealed record AreaEncounterOptions
{
    private readonly IReadOnlySet<int> _serviceShipTypes = DefaultServiceShipTypes;

    /// <summary>
    /// The AIS ship types of harbour service craft (ITU-R M.1371-5 Table 53):
    /// 31 and 32 towing, 50 pilot vessel, 52 tug and 53 port tender.
    /// </summary>
    public static IReadOnlySet<int> DefaultServiceShipTypes { get; } =
        FrozenSet.ToFrozenSet([31, 32, 50, 52, 53]);

    // Declared after DefaultServiceShipTypes, which its initializer reads.
    /// <summary>The default settings.</summary>
    public static AreaEncounterOptions Default { get; } = new();

    /// <summary>
    /// Whether stationary vessels (<see cref="WatchVessel.IsStationary"/>)
    /// take part. Off by default, as for own-ship alerts: a vessel at anchor
    /// or moored does not alert unless asked to.
    /// </summary>
    public bool IncludeStationary { get; init; }

    /// <summary>
    /// Whether a pair is quiet when exactly one of the two vessels is a
    /// service craft (<see cref="ServiceShipTypes"/>): a tug and its tow, a
    /// pilot boat alongside. On by default. Two service craft together still
    /// count.
    /// </summary>
    public bool QuietServicePairs { get; init; } = true;

    /// <summary>
    /// The AIS ship types that make a pair quiet under
    /// <see cref="QuietServicePairs"/>. Defaults to
    /// <see cref="DefaultServiceShipTypes"/>.
    /// </summary>
    public IReadOnlySet<int> ServiceShipTypes
    {
        get => _serviceShipTypes;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _serviceShipTypes = value;
        }
    }

    /// <summary>Optional kinematics options for the curved-path (CTRV) closest approach.</summary>
    public TargetTrackerOptions? KinematicsOptions { get; init; }
}
