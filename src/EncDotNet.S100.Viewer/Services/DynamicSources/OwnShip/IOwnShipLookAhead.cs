using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Immutable snapshot of own ship's live under-keel clearance and chart
/// look-ahead evaluation (#2317).
/// </summary>
internal sealed record OwnShipLookAheadSnapshot
{
    /// <summary>An empty snapshot for when own ship or look-ahead is off.</summary>
    public static OwnShipLookAheadSnapshot Empty { get; } = new();

    /// <summary>Whether own-ship chart look-ahead monitoring is enabled.</summary>
    public bool IsEnabled { get; init; }

    /// <summary>Whether own ship itself is enabled and shown.</summary>
    public bool IsOwnShipOn { get; init; }

    /// <summary>
    /// Latest live under-hull and corridor UKC assessment, or
    /// <see langword="null"/> when disabled, own ship is off, no fresh fix is
    /// available, or no positive draught is configured.
    /// </summary>
    public LiveUkcAssessment? Assessment { get; init; }

    /// <summary>Currently active debounced alerts ordered worst first.</summary>
    public IReadOnlyList<LiveUkcAlert> ActiveAlerts { get; init; } = [];

    /// <summary>
    /// Whether own ship's current position is live, simulated, or replayed, or
    /// <see langword="null"/> when own ship is off.
    /// </summary>
    public DynamicSourceKind? SourceKind { get; init; }
}

/// <summary>
/// Continuously evaluates own ship's instantaneous under-hull UKC and forward
/// chart look-ahead corridor against loaded S-102/S-101 depths, water levels,
/// and S-101 chart hazards (#2317).
/// </summary>
internal interface IOwnShipLookAhead
{
    /// <summary>Latest evaluation snapshot. Safe to read from any thread.</summary>
    OwnShipLookAheadSnapshot Current { get; }

    /// <summary>Whether own-ship chart look-ahead monitoring is enabled.</summary>
    bool IsEnabled { get; set; }

    /// <summary>Raised on the UI thread whenever <see cref="Current"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Runs an immediate evaluation synchronously (intended for tests and configuration changes).</summary>
    void EvaluateNow();

    /// <summary>Marks an active debounced alert as acknowledged.</summary>
    /// <param name="key">Deterministic key of the alert to acknowledge.</param>
    /// <returns><see langword="true"/> if an active unacknowledged alert was acknowledged; otherwise <see langword="false"/>.</returns>
    bool Acknowledge(LiveUkcAlertKey key);
}
