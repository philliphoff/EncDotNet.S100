using System.Collections.Concurrent;
using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>
/// Reads an open exchange set's files, decrypting its protected datasets in
/// memory (S-100 Edition 5.2.1 Part 15 §15-6). Paths are the stored source's,
/// which may hold the exchange set in a folder such as <c>S100_ROOT</c>.
/// </summary>
/// <remarks>Doesn't own the stored source: disposing it leaves that open.</remarks>
internal sealed class ProtectedAssetSource : IAssetSource
{
    private readonly IAssetSource _stored;
    private readonly string _folder;
    private readonly IAssetSource _exchangeSet;
    private readonly ExchangeCatalogue _catalogue;
    private readonly Action<ProtectedDataProblem, string> _onProblem;
    private volatile Unlocked _current;
    private readonly ConcurrentDictionary<string, ProtectedDataProblem> _problems = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ProtectedDataProblem, bool> _reported = new();

    /// <summary>Creates the source.</summary>
    /// <param name="stored">The files as stored.</param>
    /// <param name="folder">The exchange set's folder in <paramref name="stored"/>, with a trailing <c>/</c>, or empty.</param>
    /// <param name="exchangeSet">The files as stored, rooted at that folder.</param>
    /// <param name="catalogue">The exchange set's catalogue.</param>
    /// <param name="keys">Its keys.</param>
    /// <param name="onProblem">
    /// Told of each kind of problem once, with what to tell the user, on the
    /// thread that read the file.
    /// </param>
    public ProtectedAssetSource(
        IAssetSource stored,
        string folder,
        IAssetSource exchangeSet,
        ExchangeCatalogue catalogue,
        ProtectedDataKeys keys,
        Action<ProtectedDataProblem, string> onProblem)
    {
        _stored = stored;
        _folder = folder;
        _exchangeSet = exchangeSet;
        _catalogue = catalogue;
        _current = Unlock(keys);
        _onProblem = onProblem;
    }

    /// <summary>The datasets that couldn't be read, by path.</summary>
    public IReadOnlyDictionary<string, ProtectedDataProblem> Problems => _problems;

    /// <summary>The keys in use.</summary>
    public ProtectedDataKeys Keys => _current.Keys;

    /// <summary>Raised when a dataset turns out not to be readable, on the thread that read it.</summary>
    public event EventHandler? ProblemFound;

    /// <summary>Uses other keys from now on, and forgets what couldn't be read with the earlier ones.</summary>
    /// <param name="keys">The keys.</param>
    public void Use(ProtectedDataKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _current = Unlock(keys);
        _problems.Clear();
        _reported.Clear();
    }

    /// <summary>Why a dataset stays closed: what reading it gave, else what its permit says.</summary>
    /// <param name="relativePath">Its path in this source.</param>
    public ProtectedDataProblem? ProblemOf(string relativePath)
    {
        if (_problems.TryGetValue(relativePath, out var problem))
            return problem;
        var current = _current;
        return current.PermitProblems.GetOrAdd(relativePath, p => InExchangeSet(p) is { } path ? current.Keys.WhyClosed(path) : null);
    }

    /// <summary>The permit a dataset is opened with, or <see langword="null"/>.</summary>
    /// <param name="relativePath">Its path in this source.</param>
    public StoredPermit? PermitFor(string relativePath) =>
        InExchangeSet(relativePath) is { } path ? Keys.PermitFor(path) : null;

    /// <summary>A dataset's path in the exchange set, as its catalogue has it, or <see langword="null"/> outside it.</summary>
    /// <param name="relativePath">Its path in this source.</param>
    public string? CataloguePathOf(string relativePath) => InExchangeSet(relativePath);

    /// <inheritdoc />
    public async Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        if (InExchangeSet(relativePath) is not { } path)
            return await _stored.OpenAsync(relativePath, cancellationToken).ConfigureAwait(false);

        var current = _current;
        try
        {
            return await current.Files.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (DatasetPermitException ex)
        {
            Report(relativePath, path, current.Keys, current.Keys.WhyClosed(path)
                ?? ProtectedDataProblems.From(ex.Evaluation.Failure ?? ProtectionFailure.PermitMissing));
            throw;
        }
        catch (DatasetDecryptionException ex)
        {
            Report(relativePath, path, current.Keys, ProtectedDataProblems.From(ex.Failure));
            throw;
        }
    }

    /// <inheritdoc />
    public string? FindPathIgnoringCase(string relativePath) => _stored.FindPathIgnoringCase(relativePath);

    /// <inheritdoc />
    public bool IsDecrypted(string relativePath) =>
        InExchangeSet(relativePath) is { } path && _current.Files.IsDecrypted(path);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Unlocked Unlock(ProtectedDataKeys keys) =>
        new(keys, new DecryptingAssetSource(_exchangeSet, keys.Provider, _catalogue, ownsInner: false));

    private void Report(string relativePath, string path, ProtectedDataKeys keys, ProtectedDataProblem problem)
    {
        // A read that began before Use says nothing about the keys in use now.
        if (!ReferenceEquals(keys, Keys))
            return;
        _problems[relativePath] = problem;
        if (_reported.TryAdd(problem, true))
            _onProblem(problem, keys.Describe(problem, path));
        ProblemFound?.Invoke(this, EventArgs.Empty);
    }

    private string? InExchangeSet(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (_folder.Length == 0)
            return relativePath;
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        return normalized.StartsWith(_folder, StringComparison.OrdinalIgnoreCase) && normalized.Length > _folder.Length
            ? normalized[_folder.Length..]
            : null;
    }

    private sealed record Unlocked(ProtectedDataKeys Keys, DecryptingAssetSource Files)
    {
        // What the permits say of each dataset asked about: it doesn't change with the same keys.
        public ConcurrentDictionary<string, ProtectedDataProblem?> PermitProblems { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
