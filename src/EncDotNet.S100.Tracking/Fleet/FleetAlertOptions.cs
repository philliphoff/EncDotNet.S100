using System.Collections.Frozen;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Configuration for <see cref="FleetAlertMonitor"/> controlling which
/// <see cref="FleetAlertKind"/> transitions raise alerts, minimum risk severity,
/// mute defaults, and vessel-silence thresholds.
/// </summary>
public sealed class FleetAlertOptions
{
    private readonly FrozenSet<FleetAlertKind> _enabledKinds = DefaultEnabledKindsSet;
    private readonly FleetAlertSeverity _minimumRiskSeverity = FleetAlertSeverity.Warning;
    private readonly TimeSpan _defaultMuteDuration = TimeSpan.FromHours(1);
    private readonly TimeSpan _silenceThreshold = TimeSpan.Zero;

    private static readonly FrozenSet<FleetAlertKind> DefaultEnabledKindsSet = FrozenSet.ToFrozenSet(
    [
        FleetAlertKind.VoyageDiverted,
        FleetAlertKind.VoyageOffTrack,
        FleetAlertKind.VoyageSignalLost,
        FleetAlertKind.VoyageRiskAdded,
        FleetAlertKind.VoyageRiskWorsened,
        FleetAlertKind.MmsiRebound,
        FleetAlertKind.UkcBreach,
        FleetAlertKind.GroundingAhead,
    ]);

    private static readonly FrozenSet<FleetAlertKind> AllKindsSet = FrozenSet.ToFrozenSet(
        Enum.GetValues<FleetAlertKind>());

    /// <summary>
    /// High-signal alert kinds enabled by default:
    /// <see cref="FleetAlertKind.VoyageDiverted"/>,
    /// <see cref="FleetAlertKind.VoyageOffTrack"/>,
    /// <see cref="FleetAlertKind.VoyageSignalLost"/>,
    /// <see cref="FleetAlertKind.VoyageRiskAdded"/>,
    /// <see cref="FleetAlertKind.VoyageRiskWorsened"/>,
    /// <see cref="FleetAlertKind.MmsiRebound"/>,
    /// <see cref="FleetAlertKind.UkcBreach"/>, and
    /// <see cref="FleetAlertKind.GroundingAhead"/>.
    /// </summary>
    public static IReadOnlySet<FleetAlertKind> DefaultEnabledKinds => DefaultEnabledKindsSet;

    /// <summary>All defined <see cref="FleetAlertKind"/> values.</summary>
    public static IReadOnlySet<FleetAlertKind> AllKinds => AllKindsSet;

    /// <summary>Default monitor options with high-signal alert kinds enabled.</summary>
    public static FleetAlertOptions Default { get; } = new();

    /// <summary>
    /// Alert kinds enabled for evaluation. Defaults to <see cref="DefaultEnabledKinds"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when set to <see langword="null"/>.</exception>
    public IReadOnlySet<FleetAlertKind> EnabledKinds
    {
        get => _enabledKinds;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _enabledKinds = value as FrozenSet<FleetAlertKind> ?? value.ToFrozenSet();
        }
    }

    /// <summary>
    /// Minimum severity required for <see cref="FleetAlertKind.VoyageRiskAdded"/> and
    /// <see cref="FleetAlertKind.VoyageRiskWorsened"/> alerts to fire. Defaults to
    /// <see cref="FleetAlertSeverity.Warning"/> so informational notes stay quiet by default.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to an undefined severity value.</exception>
    public FleetAlertSeverity MinimumRiskSeverity
    {
        get => _minimumRiskSeverity;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"'{value}' is not a valid {nameof(FleetAlertSeverity)}.");
            }

            _minimumRiskSeverity = value;
        }
    }

    /// <summary>
    /// Mute duration applied by <see cref="FleetAlertMonitor.Mute"/> when no explicit
    /// duration is specified. Defaults to 1 hour.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to zero or a negative duration.</exception>
    public TimeSpan DefaultMuteDuration
    {
        get => _defaultMuteDuration;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, nameof(value));
            _defaultMuteDuration = value;
        }
    }

    /// <summary>
    /// Minimum silence duration required before a <see cref="FleetAlertKind.VesselSilent"/>
    /// alert fires after a vessel transitions from live or stale to silent. Defaults to
    /// <see cref="TimeSpan.Zero"/> (fire immediately upon transitioning to silent).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative duration.</exception>
    public TimeSpan SilenceThreshold
    {
        get => _silenceThreshold;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero, nameof(value));
            _silenceThreshold = value;
        }
    }

    /// <summary>Returns whether <paramref name="kind"/> is enabled under these options.</summary>
    /// <param name="kind">The alert kind to check.</param>
    /// <returns><see langword="true"/> when <paramref name="kind"/> is included in <see cref="EnabledKinds"/>.</returns>
    public bool IsEnabled(FleetAlertKind kind) => _enabledKinds.Contains(kind);
}
