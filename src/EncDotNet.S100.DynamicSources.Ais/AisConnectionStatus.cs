using EncDotNet.S100.Core;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>What an <see cref="IAisSubscription"/>'s connection is doing.</summary>
public enum AisConnectionState
{
    /// <summary>Not subscribed yet.</summary>
    NotStarted,

    /// <summary>
    /// Connecting for the first time, or again after a wait, when
    /// <see cref="AisConnectionStatus.Error"/> still says why the last try failed.
    /// </summary>
    Connecting,

    /// <summary>Connected. Messages may or may not be arriving.</summary>
    Connected,

    /// <summary>The connection failed or dropped; it's tried again at <see cref="AisConnectionStatus.RetryAt"/>.</summary>
    WaitingToRetry,

    /// <summary>The add-in process behind the provider exited and is being started again.</summary>
    Restarting,

    /// <summary>Ended or given up: nothing more happens until the provider is added again.</summary>
    Stopped,
}

/// <summary>The connection of an <see cref="IAisSubscription"/> at one moment.</summary>
public sealed record AisConnectionStatus
{
    /// <summary>Not subscribed yet.</summary>
    public static AisConnectionStatus NotStarted { get; } = new() { State = AisConnectionState.NotStarted };

    /// <summary>Connecting, with no failure so far.</summary>
    public static AisConnectionStatus Connecting { get; } = new() { State = AisConnectionState.Connecting };

    /// <summary>Connected.</summary>
    public static AisConnectionStatus Connected { get; } = new() { State = AisConnectionState.Connected };

    /// <summary>What the connection is doing.</summary>
    public required AisConnectionState State { get; init; }

    /// <summary>The last failure, in the transport's words; <see langword="null"/> while connected.</summary>
    public string? Error { get; init; }

    /// <summary>The last failure with its error code, for an app to show; <see langword="null"/> while connected, or when nothing says why.</summary>
    public CodedError? Failure { get; init; }

    /// <summary>Whether the provider refused the credentials, so retrying won't help until they change.</summary>
    public bool IsAuthenticationFailure { get; init; }

    /// <summary>When the connection is tried again, in real time, in <see cref="AisConnectionState.WaitingToRetry"/>.</summary>
    public DateTimeOffset? RetryAt { get; init; }

    /// <summary>
    /// Which restart this is, from 1, in <see cref="AisConnectionState.Restarting"/>,
    /// or how many were tried before <see cref="AisConnectionState.Stopped"/>.
    /// </summary>
    public int RestartAttempt { get; init; }

    /// <summary>How many restarts are tried before the provider stops, in <see cref="AisConnectionState.Restarting"/>.</summary>
    public int MaxRestartAttempts { get; init; }
}
