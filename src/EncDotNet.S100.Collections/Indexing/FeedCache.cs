using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Collections.Indexing;

/// <summary>
/// A local copy of a downloaded feed document, as returned by
/// <see cref="FeedCache.GetAsync"/>.
/// </summary>
/// <param name="FilePath">The cached document on disk.</param>
/// <param name="Version">
/// An opaque version token: the server's ETag, else its Last-Modified time,
/// else the document's length and hash.
/// </param>
/// <param name="FetchedAt">When the copy was last confirmed current with the server.</param>
/// <param name="StaleReason">
/// When the server could not be reached and an older copy is being served,
/// why; otherwise <see langword="null"/>.
/// </param>
internal sealed record FeedSnapshot(string FilePath, string Version, DateTimeOffset FetchedAt, CodedError? StaleReason);

/// <summary>
/// How the last attempt to reach a feed went, for showing whether a shared
/// feed's server is reachable (UX refinement §2).
/// </summary>
/// <param name="CheckedAt">When the feed was last fetched or revalidated (or tried).</param>
/// <param name="Failure">Why the last attempt failed with its error code, or <see langword="null"/> when it succeeded.</param>
/// <param name="FailingSince">When the current run of failures began, if failing.</param>
/// <param name="CopyFetchedAt">When the cached copy in use was fetched, if a cached copy is being served while failing.</param>
public sealed record FeedHealth(DateTimeOffset CheckedAt, CodedError? Failure, DateTimeOffset? FailingSince, DateTimeOffset? CopyFetchedAt)
{
    /// <summary>What a feed that can't start needs, in its host's words, such as "Key needed"; otherwise <see langword="null"/>.</summary>
    public string? Needs { get; init; }

    /// <summary>True when the last attempt reached the server.</summary>
    public bool IsReachable => Failure is null && Needs is null;
}

/// <summary>A feed couldn't be downloaded. It knows the address, which an <see cref="HttpRequestException"/> doesn't say.</summary>
internal sealed class FeedException : HttpRequestException, ICodedException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="error">Why it failed.</param>
    /// <param name="cause">What the download threw.</param>
    public FeedException(CodedError error, Exception cause)
        : base(error.ToString(), cause, (cause as HttpRequestException)?.StatusCode)
    {
        Error = error;
    }

    /// <summary>Why it failed.</summary>
    public CodedError Error { get; }

    /// <inheritdoc />
    public ErrorCode ErrorCode => Error.Code;

    /// <inheritdoc />
    public IReadOnlyList<object> ErrorValues => Error.Values;

    /// <inheritdoc />
    public string? ErrorDetail => Error.Detail;
}

/// <summary>
/// Downloads feed documents (catalogues) over HTTP into a local cache and
/// revalidates them with conditional requests, so a large catalogue is only
/// transferred when it has changed.
/// </summary>
/// <remarks>
/// <para>
/// Each URL is cached as <c>&lt;hash&gt;.xml</c> plus a <c>&lt;hash&gt;.json</c>
/// record of its ETag, Last-Modified and fetch time. A copy confirmed within
/// <see cref="FeedCacheOptions.RevalidationInterval"/> is used without any
/// request; after that, an <c>If-None-Match</c> / <c>If-Modified-Since</c>
/// request is made and a <c>304 Not Modified</c> keeps the copy.
/// </para>
/// <para>
/// Downloads are written to a <c>.partial</c> file and moved into place only
/// when complete, so an interrupted transfer never replaces a good copy. When
/// the server cannot be reached, an existing copy is served with a
/// <see cref="FeedSnapshot.StaleReason"/>.
/// </para>
/// </remarks>
internal sealed partial class FeedCache
{
    private readonly HttpClient _httpClient;
    private readonly string _directory;
    private readonly FeedCacheOptions _options;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, FeedHealth> _health = new(StringComparer.Ordinal);

    public FeedCache(HttpClient httpClient, string directory, FeedCacheOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _httpClient = httpClient;
        _directory = directory;
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _options = options;
        _time = timeProvider;
    }

    /// <summary>
    /// Returns a current local copy of <paramref name="uri"/>, downloading or
    /// revalidating it as needed.
    /// </summary>
    /// <param name="uri">The document URL.</param>
    /// <param name="forceRevalidate">Revalidate even within the revalidation interval.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="HttpRequestException">The server could not be reached and nothing is cached.</exception>
    public async Task<FeedSnapshot> GetAsync(Uri uri, bool forceRevalidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);

        var key = uri.AbsoluteUri;
        _health.TryGetValue(key, out var previous);
        try
        {
            var snapshot = await GetCoreAsync(uri, forceRevalidate, cancellationToken).ConfigureAwait(false);
            _health[key] = snapshot.StaleReason is { } reason
                ? new FeedHealth(_time.GetUtcNow(), reason, previous?.FailingSince ?? _time.GetUtcNow(), snapshot.FetchedAt)
                : new FeedHealth(snapshot.FetchedAt, null, null, null);
            return snapshot;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var failure = new FeedException(ConnectionErrors.From(ex, uri.AbsoluteUri), ex);
            _health[key] = new FeedHealth(_time.GetUtcNow(), failure.Error, previous?.FailingSince ?? _time.GetUtcNow(), null);
            throw failure;
        }
    }

    /// <summary>How the last attempt to reach <paramref name="uri"/> went, or <see langword="null"/> when none was made.</summary>
    public FeedHealth? HealthOf(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return _health.TryGetValue(uri.AbsoluteUri, out var health) ? health : null;
    }

    private async Task<FeedSnapshot> GetCoreAsync(Uri uri, bool forceRevalidate, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            var key = Key(uri);
            var dataPath = Path.Combine(_directory, key + ".xml");
            var metaPath = Path.Combine(_directory, key + ".json");
            var cached = File.Exists(dataPath) ? ReadMeta(metaPath) : null;
            var now = _time.GetUtcNow();

            if (cached is not null && !forceRevalidate && now - cached.FetchedAt < _options.RevalidationInterval)
                return new FeedSnapshot(dataPath, cached.Version, cached.FetchedAt, null);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (cached?.ETag is { } etag && EntityTagHeaderValue.TryParse(etag, out var parsedTag))
                request.Headers.IfNoneMatch.Add(parsedTag);
            if (cached?.LastModified is { } lastModified)
                request.Headers.IfModifiedSince = lastModified;

            HttpResponseMessage response;
            try
            {
                response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (cached is not null && IsTransient(ex, cancellationToken))
            {
                return new FeedSnapshot(dataPath, cached.Version, cached.FetchedAt, ConnectionErrors.From(ex, uri.AbsoluteUri));
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
                {
                    var confirmed = cached with { FetchedAt = now };
                    WriteMeta(metaPath, confirmed);
                    return new FeedSnapshot(dataPath, confirmed.Version, now, null);
                }

                if (!response.IsSuccessStatusCode)
                {
                    var failure = new HttpRequestException(
                        $"GET {uri} failed: {$"{(int)response.StatusCode} {response.ReasonPhrase}".Trim()}.", null, response.StatusCode);
                    if (cached is not null)
                        return new FeedSnapshot(dataPath, cached.Version, cached.FetchedAt, ConnectionErrors.From(failure, uri.AbsoluteUri));
                    throw failure;
                }

                var partialPath = dataPath + ".partial";
                string hash;
                try
                {
                    await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                    await using (var target = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            sha.AppendData(buffer, 0, read);
                            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        }

                        hash = Convert.ToHexString(sha.GetHashAndReset());
                    }
                }
                catch (Exception ex) when (cached is not null && IsTransient(ex, cancellationToken))
                {
                    TryDelete(partialPath);
                    return new FeedSnapshot(dataPath, cached.Version, cached.FetchedAt, ConnectionErrors.From(ex, uri.AbsoluteUri));
                }
                catch
                {
                    TryDelete(partialPath);
                    throw;
                }

                File.Move(partialPath, dataPath, overwrite: true);

                var meta = new FeedMeta(
                    uri.AbsoluteUri,
                    response.Headers.ETag?.ToString(),
                    response.Content.Headers.LastModified,
                    now,
                    "sha256:" + hash);
                WriteMeta(metaPath, meta);
                return new FeedSnapshot(dataPath, meta.Version, now, null);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsTransient(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or IOException
        || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static string Key(Uri uri) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)))[..16].ToLowerInvariant();

    private static FeedMeta? ReadMeta(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), MetaJsonContext.Default.FeedMeta)
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    private static void WriteMeta(string path, FeedMeta meta)
    {
        var temp = path + ".partial";
        File.WriteAllText(temp, JsonSerializer.Serialize(meta, MetaJsonContext.Default.FeedMeta));
        File.Move(temp, path, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>The cache record kept beside each cached document.</summary>
    private sealed record FeedMeta(
        string Uri,
        string? ETag,
        DateTimeOffset? LastModified,
        DateTimeOffset FetchedAt,
        string ContentHash)
    {
        public string Version =>
            ETag ?? LastModified?.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? ContentHash;
    }

    [System.Text.Json.Serialization.JsonSerializable(typeof(FeedMeta))]
    private sealed partial class MetaJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
}

/// <summary>Options for caching online catalogues.</summary>
public sealed record FeedCacheOptions
{
    /// <summary>The default options.</summary>
    public static FeedCacheOptions Default { get; } = new();

    /// <summary>
    /// How long a cached catalogue is used without asking the server whether
    /// it has changed. NOAA regenerates its ENC catalogue daily. Defaults to
    /// 15 minutes.
    /// </summary>
    public TimeSpan RevalidationInterval { get; init; } = TimeSpan.FromMinutes(15);
}
