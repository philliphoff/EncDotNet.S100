using EncDotNet.S100.Addins.Host.HostServices;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Lifecycle, handshake, isolation, and restart-supervision options for
/// <see cref="OutOfProcAddinHost"/>.
/// </summary>
public sealed record OutOfProcAddinOptions
{
    /// <summary>Default supervision options.</summary>
    public static OutOfProcAddinOptions Default { get; } = new();

    /// <summary>Maximum time to wait for the add-in to print its <c>READY</c> handshake line. Defaults to 15 seconds.</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Maximum time to wait for graceful gRPC <c>Shutdown</c> before force-terminating. Defaults to 3 seconds.</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Maximum consecutive automatic restarts before tripping the circuit breaker. Defaults to 5.</summary>
    public int MaxConsecutiveRestarts { get; init; } = 5;

    /// <summary>Initial backoff delay before restarting a crashed add-in process. Defaults to 500 ms.</summary>
    public TimeSpan InitialRestartBackoff { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Maximum backoff delay between restart attempts. Defaults to 30 seconds.</summary>
    public TimeSpan MaxRestartBackoff { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long an add-in must run before its restarts no longer count towards
    /// <see cref="MaxConsecutiveRestarts"/>. Defaults to 5 minutes.
    /// </summary>
    public TimeSpan StableAfter { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Optional directory where Unix Domain Socket files are created; defaults to <see cref="Path.GetTempPath"/>.</summary>
    public string? SocketDirectory { get; init; }

    /// <summary>
    /// Optional dedicated writable data directory passed to the add-in via
    /// <c>S100_ADDIN_DATA_DIR</c> so runtime state stays outside its hashed
    /// install directory.
    /// </summary>
    public string? DataDirectory { get; init; }

    /// <summary>
    /// Whether the child process inherits the full parent environment.
    /// Defaults to <see langword="false"/> so host secrets (such as API keys
    /// or credentials in environment variables) are not leaked to add-ins;
    /// only OS/runtime essentials plus manifest-declared environment variables
    /// are passed.
    /// </summary>
    public bool InheritEnvironment { get; init; }

    /// <summary>
    /// Additional parent environment variable names explicitly allowed through
    /// when <see cref="InheritEnvironment"/> is <see langword="false"/>.
    /// </summary>
    public IReadOnlyCollection<string> AllowedParentEnvironmentVariables { get; init; } = [];

    /// <summary>
    /// The host-context services this host serves to its add-ins, or
    /// <see langword="null"/> when it serves none. When set, an add-in that
    /// declares a host service in <c>addin.json</c> gets a second socket and a
    /// token for each launch; see <see cref="AddinHostServiceCatalog"/>.
    /// </summary>
    public AddinHostServiceCatalog? HostServices { get; init; }
}
