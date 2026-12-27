using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Controls switching own ship between simulated/AIS-linked modes and live
/// position inputs, exposes live source provenance and staleness, and handles
/// one-shot "My location" queries.
/// </summary>
internal interface IOwnShipSourceController
{
    /// <summary>Whether own ship is currently fed by live position inputs rather than the simulator.</summary>
    bool IsPositionInput { get; }

    /// <summary>Whether live position fixes are currently stale or waiting for a first fix.</summary>
    bool IsLiveFixStale { get; }

    /// <summary>Whether at least one enabled position provider is currently registered.</summary>
    bool HasConfiguredProviders { get; }

    /// <summary>Aggregate connection state of the active or highest-priority live position provider.</summary>
    PositionConnectionState ConnectionState { get; }

    /// <summary>Identifier of the currently active position provider, or <see langword="null"/>.</summary>
    string? ActiveProviderId { get; }

    /// <summary>Display name of the currently active position provider, or <see langword="null"/>.</summary>
    string? ActiveProviderName { get; }

    /// <summary>
    /// Whether the fixes of the active provider, or the last one, are real and
    /// current; <see langword="null"/> before the first fix.
    /// </summary>
    DynamicSourceKind? LiveFixKind { get; }

    /// <summary>Most recent live position fix received, or <see langword="null"/>.</summary>
    PositionFix? LastLiveFix { get; }

    /// <summary>Display name of the provider that supplied <see cref="LastLiveFix"/>, or <see langword="null"/>.</summary>
    string? LastLiveFixProviderName { get; }

    /// <summary>Host-clock UTC instant when <see cref="LastLiveFix"/> was received, or <see langword="null"/>.</summary>
    DateTimeOffset? LastLiveFixReceivedAt { get; }

    /// <summary>Raised when the active source mode, active provider, provider availability, or staleness changes.</summary>
    event EventHandler? SourceChanged;

    /// <summary>
    /// Switches own ship to <see cref="OwnShipPositionSource.Simulated"/>. When
    /// leaving <see cref="OwnShipPositionSource.PositionInput"/>, seeds the
    /// steerable helm at the last live fix so own ship does not teleport.
    /// </summary>
    void UseSimulated();

    /// <summary>
    /// Switches own ship to <see cref="OwnShipPositionSource.PositionInput"/>,
    /// optionally persisting the choice and starting live position aggregation while own ship is on.
    /// </summary>
    /// <param name="persist">
    /// Whether to write <see cref="OwnShipPositionSource.PositionInput"/> to settings.
    /// Pass <see langword="false"/> for ephemeral CLI/environment launches.
    /// </param>
    void UsePositionInput(bool persist = true);

    /// <summary>Restores <see cref="OwnShipPositionSource.PositionInput"/> at startup when persisted.</summary>
    bool RestoreFromSettings();

    /// <summary>Notifies the coordinator that the own-ship overlay toggle changed.</summary>
    void OnOverlayEnabledChanged(bool enabled);

    /// <summary>Performs a one-shot query against the highest-priority capable position input.</summary>
    Task<PositionFix?> GetCurrentPositionAsync(CancellationToken cancellationToken = default);
}
