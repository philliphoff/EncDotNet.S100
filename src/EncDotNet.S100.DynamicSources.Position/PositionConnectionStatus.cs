using EncDotNet.S100.Core;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Snapshot of an <see cref="IPositionSubscription"/>'s connection and fix acquisition state.</summary>
public sealed record PositionConnectionStatus
{
    /// <summary>Not started yet.</summary>
    public static PositionConnectionStatus NotStarted { get; } = new() { State = PositionConnectionState.NotStarted };

    /// <summary>Connecting, with no error so far.</summary>
    public static PositionConnectionStatus Connecting { get; } = new() { State = PositionConnectionState.Connecting };

    /// <summary>Connected to the receiver or OS service, waiting for a valid fix.</summary>
    public static PositionConnectionStatus AcquiringFix { get; } = new() { State = PositionConnectionState.AcquiringFix };

    /// <summary>Connected and receiving valid fixes.</summary>
    public static PositionConnectionStatus Connected { get; } = new() { State = PositionConnectionState.Connected };

    /// <summary>Connected, but the receiver reports no valid fix.</summary>
    public static PositionConnectionStatus NoFix { get; } = new() { State = PositionConnectionState.NoFix };

    /// <summary>Stopped cleanly.</summary>
    public static PositionConnectionStatus Stopped { get; } = new() { State = PositionConnectionState.Stopped };

    /// <summary>Current connection or acquisition state.</summary>
    public required PositionConnectionState State { get; init; }

    /// <summary>Human-readable error or diagnostic message, or <see langword="null"/>.</summary>
    public string? Error { get; init; }

    /// <summary>The failure with its error code, for an app to show, or <see langword="null"/>.</summary>
    public CodedError? Failure { get; init; }

    /// <summary>Whether the provider refused credentials so retrying will not succeed until configuration changes.</summary>
    public bool IsAuthenticationFailure { get; init; }

    /// <summary>When the next retry will be attempted, in real time, in <see cref="PositionConnectionState.WaitingToRetry"/>.</summary>
    public DateTimeOffset? RetryAt { get; init; }

    /// <summary>Current restart attempt in <see cref="PositionConnectionState.Restarting"/> or final count in <see cref="PositionConnectionState.Stopped"/>.</summary>
    public int RestartAttempt { get; init; }

    /// <summary>Maximum consecutive restarts before giving up.</summary>
    public int MaxRestartAttempts { get; init; }
}
