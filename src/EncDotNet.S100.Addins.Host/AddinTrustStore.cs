using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Host;

/// <summary>The user's explicit trust decision for a local add-in.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AddinTrustDecision>))]
public enum AddinTrustDecision
{
    /// <summary>The user reviewed and allowed this exact add-in fingerprint to run.</summary>
    Allowed,

    /// <summary>The user explicitly chose not to run this add-in.</summary>
    Denied,
}

/// <summary>Evaluated trust state of a discovered local add-in on disk.</summary>
public enum AddinTrustState
{
    /// <summary>Discovered on disk and never reviewed yet; cannot run.</summary>
    PendingReview,

    /// <summary>Explicitly allowed for the current path and content fingerprint (or allowed for this run via CLI).</summary>
    Allowed,

    /// <summary>
    /// Previously allowed, but its manifest path or files have changed, or it
    /// declares a host service that wasn't granted; must be reviewed again before running.
    /// </summary>
    Changed,

    /// <summary>Explicitly denied ("Don't run") for the current path and content fingerprint.</summary>
    Denied,

    /// <summary>Manifest could not be parsed or failed validation; cannot run.</summary>
    Invalid,
}

/// <summary>Persisted approval or denial record bound to an add-in's identity, path, and SHA-256 fingerprint.</summary>
public sealed record AddinTrustRecord
{
    /// <summary>The add-in's manifest identifier.</summary>
    public required string Id { get; init; }

    /// <summary>Canonical full path of the <c>addin.json</c> file that was reviewed.</summary>
    public required string ManifestPath { get; init; }

    /// <summary>Resolved executable path or command that was reviewed.</summary>
    public required string Executable { get; init; }

    /// <summary>Lowercase hex SHA-256 fingerprint of the add-in's files at review time.</summary>
    public required string ContentHash { get; init; }

    /// <summary>Manifest version at review time.</summary>
    public string? Version { get; init; }

    /// <summary>Capabilities declared at review time.</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>
    /// Host-context services granted with the decision: those declared at review
    /// time. An allowed add-in that declares a service not in this list must be
    /// reviewed again.
    /// </summary>
    public IReadOnlyList<string> HostServices { get; init; } = [];

    /// <summary>Whether the user allowed or denied this add-in.</summary>
    public required AddinTrustDecision Decision { get; init; }

    /// <summary>UTC timestamp when the decision was recorded.</summary>
    public required DateTimeOffset DecidedAt { get; init; }
}

/// <summary>
/// Persists and queries user trust decisions for local out-of-process add-ins,
/// plus optional non-persisted session allowances for headless/automated runs.
/// </summary>
public interface IAddinTrustStore
{
    /// <summary>Returns the persisted trust record for <paramref name="addinId"/>, or <see langword="null"/>.</summary>
    /// <param name="addinId">The add-in identifier.</param>
    AddinTrustRecord? Get(string addinId);

    /// <summary>Returns all persisted trust records.</summary>
    IReadOnlyList<AddinTrustRecord> GetAll();

    /// <summary>
    /// Whether <paramref name="addinId"/> was explicitly allowed for this run only
    /// (for example via <c>--allow-addin</c>) without persisting to disk.
    /// </summary>
    /// <param name="addinId">The add-in identifier.</param>
    bool IsSessionAllowed(string addinId);

    /// <summary>Saves or replaces the persisted trust record for <see cref="AddinTrustRecord.Id"/>.</summary>
    /// <param name="record">The trust decision to record.</param>
    void Save(AddinTrustRecord record);

    /// <summary>Removes any persisted trust record for <paramref name="addinId"/>.</summary>
    /// <param name="addinId">The add-in identifier.</param>
    void Remove(string addinId);
}

/// <summary>Evaluates an add-in's current <see cref="AddinTrustState"/> against an <see cref="IAddinTrustStore"/>.</summary>
public static class AddinTrustEvaluator
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    /// <summary>
    /// Evaluates whether <paramref name="manifest"/> with <paramref name="contentHash"/>
    /// is allowed, changed, denied, or pending review.
    /// </summary>
    /// <param name="trustStore">The trust store to check.</param>
    /// <param name="manifest">The loaded static manifest.</param>
    /// <param name="contentHash">The current SHA-256 fingerprint of the add-in on disk.</param>
    public static AddinTrustState Evaluate(IAddinTrustStore trustStore, AddinManifestFile manifest, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(trustStore);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);

        if (trustStore.IsSessionAllowed(manifest.Id))
        {
            return AddinTrustState.Allowed;
        }

        var record = trustStore.Get(manifest.Id);
        if (record is null)
        {
            return AddinTrustState.PendingReview;
        }

        var manifestPath = manifest.ManifestPath is not null ? Path.GetFullPath(manifest.ManifestPath) : string.Empty;
        var resolvedExe = manifest.ResolveExecutablePath();
        var matches = PathComparer.Equals(record.ManifestPath, manifestPath)
            && PathComparer.Equals(record.Executable, resolvedExe)
            && string.Equals(record.ContentHash, contentHash, StringComparison.OrdinalIgnoreCase);

        // A record from before the add-in's host services were granted can't
        // grant them, even when its files haven't changed.
        if (matches && record.Decision == AddinTrustDecision.Allowed
            && manifest.HostServices.Any(s => !record.HostServices.Contains(s, StringComparer.Ordinal)))
        {
            return AddinTrustState.Changed;
        }

        if (matches)
        {
            return record.Decision == AddinTrustDecision.Allowed
                ? AddinTrustState.Allowed
                : AddinTrustState.Denied;
        }

        return record.Decision == AddinTrustDecision.Allowed
            ? AddinTrustState.Changed
            : AddinTrustState.PendingReview;
    }
}

/// <summary>In-memory <see cref="IAddinTrustStore"/> suitable for tests and ephemeral hosts.</summary>
public sealed class InMemoryAddinTrustStore : IAddinTrustStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, AddinTrustRecord> _records = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _sessionAllowed;

    /// <summary>Creates an in-memory trust store.</summary>
    /// <param name="sessionAllowedIds">Optional add-in IDs allowed for this session only.</param>
    public InMemoryAddinTrustStore(IEnumerable<string>? sessionAllowedIds = null)
    {
        _sessionAllowed = new HashSet<string>(
            (sessionAllowedIds ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public AddinTrustRecord? Get(string addinId)
    {
        lock (_gate)
        {
            return _records.GetValueOrDefault(addinId);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<AddinTrustRecord> GetAll()
    {
        lock (_gate)
        {
            return [.. _records.Values.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <inheritdoc />
    public bool IsSessionAllowed(string addinId) =>
        !string.IsNullOrWhiteSpace(addinId) && _sessionAllowed.Contains(addinId.Trim());

    /// <inheritdoc />
    public void Save(AddinTrustRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            _records[record.Id] = record;
        }
    }

    /// <inheritdoc />
    public void Remove(string addinId)
    {
        lock (_gate)
        {
            _records.Remove(addinId);
        }
    }
}

/// <summary>
/// File-backed <see cref="IAddinTrustStore"/> that persists trust records to a
/// JSON file (for example <c>addins-trust.json</c>) using atomic writes and
/// fails closed if the file is missing or unreadable.
/// </summary>
public sealed class JsonAddinTrustStore : IAddinTrustStore
{
    private readonly string _filePath;
    private readonly bool _isReadOnly;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, AddinTrustRecord> _records = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _sessionAllowed;

    /// <summary>Opens or initializes a JSON trust store at <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Path of the JSON trust store file.</param>
    /// <param name="isReadOnly">When <see langword="true"/>, decisions stay in memory and are not written to disk.</param>
    /// <param name="sessionAllowedIds">Optional add-in IDs allowed for this session only (never persisted).</param>
    /// <param name="logger">Optional logger for read/write diagnostics.</param>
    public JsonAddinTrustStore(
        string filePath,
        bool isReadOnly = false,
        IEnumerable<string>? sessionAllowedIds = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
        _isReadOnly = isReadOnly;
        _logger = logger ?? NullLogger.Instance;
        _sessionAllowed = new HashSet<string>(
            (sessionAllowedIds ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        LoadLocked();
    }

    /// <summary>Full path to the backing JSON file.</summary>
    public string FilePath => _filePath;

    /// <inheritdoc />
    public AddinTrustRecord? Get(string addinId)
    {
        lock (_gate)
        {
            return _records.GetValueOrDefault(addinId);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<AddinTrustRecord> GetAll()
    {
        lock (_gate)
        {
            return [.. _records.Values.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <inheritdoc />
    public bool IsSessionAllowed(string addinId) =>
        !string.IsNullOrWhiteSpace(addinId) && _sessionAllowed.Contains(addinId.Trim());

    /// <inheritdoc />
    public void Save(AddinTrustRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            _records[record.Id] = record;
            PersistLocked();
        }
    }

    /// <inheritdoc />
    public void Remove(string addinId)
    {
        lock (_gate)
        {
            if (_records.Remove(addinId))
            {
                PersistLocked();
            }
        }
    }

    private void LoadLocked()
    {
        if (!File.Exists(_filePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var doc = JsonSerializer.Deserialize(json, AddinTrustJsonContext.Default.AddinTrustStoreDocument);
            if (doc?.Records is null)
            {
                return;
            }

            foreach (var record in doc.Records)
            {
                if (!string.IsNullOrWhiteSpace(record.Id)
                    && !string.IsNullOrWhiteSpace(record.ManifestPath)
                    && !string.IsNullOrWhiteSpace(record.ContentHash))
                {
                    _records[record.Id] = record;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fail closed: corrupt or unreadable trust store grants no trust.
            _logger.LogWarning(ex, "Could not load add-in trust store at {Path}; treating all add-ins as unapproved.", _filePath);
            _records.Clear();
        }
    }

    private void PersistLocked()
    {
        if (_isReadOnly)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var doc = new AddinTrustStoreDocument
            {
                SchemaVersion = 1,
                Records = [.. _records.Values.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)],
            };
            var json = JsonSerializer.Serialize(doc, AddinTrustJsonContext.Default.AddinTrustStoreDocument);
            var tempPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save add-in trust store to {Path}.", _filePath);
        }
    }
}

internal sealed class AddinTrustStoreDocument
{
    public int SchemaVersion { get; set; } = 1;
    public List<AddinTrustRecord> Records { get; set; } = [];
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AddinTrustStoreDocument))]
[JsonSerializable(typeof(AddinTrustRecord))]
internal sealed partial class AddinTrustJsonContext : JsonSerializerContext;
