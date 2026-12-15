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

    /// <summary>Identifier of the currently active position provider, or <see langword="null"/>.</summary>
    string? ActiveProviderId { get; }

    /// <summary>Display name of the currently active position provider, or <see langword="null"/>.</summary>
    string? ActiveProviderName { get; }

    /// <summary>Most recent live position fix received, or <see langword="null"/>.</summary>
    PositionFix? LastLiveFix { get; }

    /// <summary>Raised when the active source mode, active provider, or staleness changes.</summary>
    event EventHandler? SourceChanged;

    /// <summary>
    /// Switches own ship to <see cref="OwnShipPositionSource.Simulated"/>. When
    /// leaving <see cref="OwnShipPositionSource.PositionInput"/>, seeds the
    /// steerable helm at the last live fix so own ship does not teleport.
    /// </summary>
    void UseSimulated();

    /// <summary>
    /// Switches own ship to <see cref="OwnShipPositionSource.PositionInput"/>,
    /// persisting the choice and starting live position aggregation while own ship is on.
    /// </summary>
    void UsePositionInput();

    /// <summary>Restores <see cref="OwnShipPositionSource.PositionInput"/> at startup when persisted.</summary>
    bool RestoreFromSettings();

    /// <summary>Notifies the coordinator that the own-ship overlay toggle changed.</summary>
    void OnOverlayEnabledChanged(bool enabled);

    /// <summary>Performs a one-shot query against the highest-priority capable position input.</summary>
    Task<PositionFix?> GetCurrentPositionAsync(CancellationToken cancellationToken = default);
}
