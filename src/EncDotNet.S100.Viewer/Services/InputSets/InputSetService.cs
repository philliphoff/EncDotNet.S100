using EncDotNet.S100.DynamicSources;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.InputSets;

/// <summary>
/// One kind of the user's inputs, whose place an <see cref="InputSet"/> can
/// take. <see cref="InputSetService"/> calls each step on every kind before
/// the next step, so that real and made-up sources are never connected at once
/// when a set replaces the user's inputs. The user can change the inputs all
/// the while; what they change is saved as always.
/// </summary>
internal interface IInputSetHost
{
    /// <summary>
    /// Keeps the user's inputs disconnected when the set replaces them, and
    /// drops what they reported. Completes when they're disconnected.
    /// </summary>
    /// <param name="set">The set that comes.</param>
    Task HoldAsync(InputSet set);

    /// <summary>Connects the set's sources.</summary>
    /// <param name="set">The set given to <see cref="HoldAsync"/>.</param>
    Task ConnectAsync(InputSet set);

    /// <summary>Disconnects those of the set's sources that were connected, and drops what they reported.</summary>
    /// <param name="set">The set given to <see cref="HoldAsync"/>.</param>
    Task ReleaseAsync(InputSet set);

    /// <summary>Connects the user's inputs that are on now.</summary>
    void Resume();
}

/// <summary>
/// Applies an <see cref="InputSet"/> in place of, or beside, the user's AIS,
/// position and sonar inputs, one at a time.
/// </summary>
/// <remarks>
/// It changes which sources are used and nothing else: not the settings, nor
/// whether AIS targets, own ship and the sonar are on, nor what own ship
/// follows, nor the clock. Whoever applies a set sees to those.
/// </remarks>
internal sealed class InputSetService : IAsyncDisposable, IDisposable
{
    private readonly IReadOnlyList<IInputSetHost> _hosts;
    private readonly ILogger<InputSetService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Applied? _applied;
    private bool _disposed;

    /// <summary>Creates the service.</summary>
    /// <param name="hosts">The kinds of inputs.</param>
    /// <param name="logger">Receives what fails while a set ends.</param>
    public InputSetService(IReadOnlyList<IInputSetHost> hosts, ILogger<InputSetService> logger)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(logger);
        _hosts = hosts;
        _logger = logger;
    }

    /// <summary>The set in use, or <see langword="null"/>. Safe to read from any thread.</summary>
    public InputSet? Current => _applied?.Set;

    /// <summary>Raised after <see cref="Current"/> changes, on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Applies a set as a whole. When it can't, the user's inputs are as they
    /// were and the failure is thrown.
    /// </summary>
    /// <param name="set">The set.</param>
    /// <param name="cancellationToken">Gives up, as a failure does.</param>
    /// <returns>
    /// Ends the set when it's disposed: its sources are disconnected, and the
    /// user's inputs that are on by then are connected again.
    /// </returns>
    /// <exception cref="ArgumentException">Two sources of a kind have one id, or the sonars can't be used together.</exception>
    /// <exception cref="InvalidOperationException">Another set is applied.</exception>
    /// <exception cref="ObjectDisposedException">SoundCharts is closing.</exception>
    public async Task<IAsyncDisposable> ApplyAsync(InputSet set, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(set);
        Check(set);
        Applied applied;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_applied is { } other)
                throw new InvalidOperationException($"The input set '{other.Set.Name}' is applied.");
            try
            {
                await Task.WhenAll(_hosts.Select(h => h.HoldAsync(set))).ConfigureAwait(false);
                foreach (var host in _hosts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await host.ConnectAsync(set).ConfigureAwait(false);
                }
            }
            catch
            {
                await EndAsync(set, resume: true).ConfigureAwait(false);
                throw;
            }

            _applied = applied = new Applied(this, set);
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return applied;
    }

    /// <summary>Ends the set for good, as SoundCharts closes: the user's inputs aren't connected again.</summary>
    /// <returns>A task that completes when the set's sources are disconnected.</returns>
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_applied is { } applied)
            {
                _applied = null;
                await EndAsync(applied.Set, resume: false).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    // On the pool, because it's called on the UI thread at exit.
    public void Dispose() => Task.Run(async () => await DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();

    private static void Check(InputSet set)
    {
        CheckIds(set.Ais.Select(static s => s.Id));
        CheckIds(set.Positions.Select(static s => s.Id));
        CheckIds(set.Sonars.Select(static s => s.Source.Metadata.Id));

        // Made-up and recorded depths must never be taken for live ones.
        if (set.Sonars.Count > 1 && set.Sonars.Any(static s => s.Source.Metadata.Kind != DynamicSourceKind.Live))
            throw new ArgumentException("A simulated or recorded sonar must be the only one in the set.", nameof(set));

        void CheckIds(IEnumerable<string> ids)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in ids)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(id, nameof(set));
                if (!seen.Add(id))
                    throw new ArgumentException($"Two sources of the set have the id '{id}'.", nameof(set));
            }
        }
    }

    private async Task EndAsync(Applied applied)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(_applied, applied))
                return;
            await EndAsync(applied.Set, resume: true).ConfigureAwait(false);
            _applied = null;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // One source that fails to close mustn't keep the user's inputs off.
    private async Task EndAsync(InputSet set, bool resume)
    {
        foreach (var host in _hosts)
        {
            try
            {
                await host.ReleaseAsync(set).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogWarning(ex, "A source of the input set {Name} didn't close.", set.Name);
            }
        }

        if (!resume)
            return;
        foreach (var host in _hosts)
        {
            try
            {
                host.Resume();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogWarning(ex, "Not all inputs were connected again after the input set {Name}.", set.Name);
            }
        }
    }

    private sealed class Applied(InputSetService service, InputSet set) : IAsyncDisposable
    {
        public InputSet Set { get; } = set;

        public async ValueTask DisposeAsync() => await service.EndAsync(this).ConfigureAwait(false);
    }
}
