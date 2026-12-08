namespace EncDotNet.S100.Addins.Host;

/// <summary>What an <see cref="OutOfProcAddinHost"/>'s child process is doing.</summary>
public enum OutOfProcAddinState
{
    /// <summary>Not started, or stopped by the host.</summary>
    Stopped,

    /// <summary>Starting for the first time.</summary>
    Starting,

    /// <summary>Running and connected.</summary>
    Running,

    /// <summary>It exited unexpectedly and is being started again.</summary>
    Restarting,

    /// <summary>It failed to start, or exceeded <see cref="OutOfProcAddinOptions.MaxConsecutiveRestarts"/>. <see cref="OutOfProcAddinHost.StartAsync"/> tries again.</summary>
    Faulted,
}

/// <summary>An <see cref="OutOfProcAddinHost"/>'s child process at one moment.</summary>
public sealed record OutOfProcAddinStatus
{
    /// <summary>What the process is doing.</summary>
    public required OutOfProcAddinState State { get; init; }

    /// <summary>Which restart this is, from 1, in <see cref="OutOfProcAddinState.Restarting"/>.</summary>
    public int RestartAttempt { get; init; }

    /// <summary>How many restarts are tried before it faults, in <see cref="OutOfProcAddinState.Restarting"/>.</summary>
    public int MaxRestartAttempts { get; init; }

    /// <summary>Why it's restarting or faulted.</summary>
    public string? Error { get; init; }
}
