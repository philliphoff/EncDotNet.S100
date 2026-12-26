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
    private readonly DecryptingAssetSource _decrypting;
    private readonly ProtectedDataKeys _keys;
    private readonly Action<ProtectedDataProblem> _onProblem;
    private readonly ConcurrentDictionary<string, ProtectedDataProblem> _problems = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ProtectedDataProblem, bool> _reported = new();

    /// <summary>Creates the source.</summary>
    /// <param name="stored">The files as stored.</param>
    /// <param name="folder">The exchange set's folder in <paramref name="stored"/>, with a trailing <c>/</c>, or empty.</param>
    /// <param name="exchangeSet">The files as stored, rooted at that folder.</param>
    /// <param name="catalogue">The exchange set's catalogue.</param>
    /// <param name="keys">Its keys.</param>
    /// <param name="onProblem">Told of each kind of problem once, on the thread that read the file.</param>
    public ProtectedAssetSource(
        IAssetSource stored,
        string folder,
        IAssetSource exchangeSet,
        ExchangeCatalogue catalogue,
        ProtectedDataKeys keys,
        Action<ProtectedDataProblem> onProblem)
    {
        _stored = stored;
        _folder = folder;
        _decrypting = new DecryptingAssetSource(exchangeSet, keys.Provider, catalogue, ownsInner: false);
        _keys = keys;
        _onProblem = onProblem;
    }

    /// <summary>The datasets that couldn't be read, by path.</summary>
    public IReadOnlyDictionary<string, ProtectedDataProblem> Problems => _problems;

    /// <inheritdoc />
    public async Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        if (InExchangeSet(relativePath) is not { } path)
            return await _stored.OpenAsync(relativePath, cancellationToken).ConfigureAwait(false);

        try
        {
            return await _decrypting.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (DatasetPermitException ex)
        {
            Report(relativePath, _keys.WhyClosed(path)
                ?? ProtectedDataProblems.From(ex.Evaluation.Failure ?? ProtectionFailure.PermitMissing));
            throw;
        }
        catch (DatasetDecryptionException ex)
        {
            Report(relativePath, ProtectedDataProblems.From(ex.Failure));
            throw;
        }
    }

    /// <inheritdoc />
    public string? FindPathIgnoringCase(string relativePath) => _stored.FindPathIgnoringCase(relativePath);

    /// <inheritdoc />
    public bool IsDecrypted(string relativePath) =>
        InExchangeSet(relativePath) is { } path && _decrypting.IsDecrypted(path);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Report(string relativePath, ProtectedDataProblem problem)
    {
        _problems[relativePath] = problem;
        if (_reported.TryAdd(problem, true))
            _onProblem(problem);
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
}
