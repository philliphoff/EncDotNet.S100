using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Host;

/// <summary>Thrown when a caller attempts to start an add-in whose current files are not trusted.</summary>
public sealed class AddinNotTrustedException : InvalidOperationException, ICodedException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="addinId">The add-in identifier.</param>
    /// <param name="trustState">The evaluated trust state that blocked launch.</param>
    public AddinNotTrustedException(string addinId, AddinTrustState trustState)
        : base($"{AddinErrors.Of(trustState) ?? AddinErrors.NeedsReview}: {FormatMessage(addinId, trustState)}")
    {
        AddinId = addinId;
        TrustState = trustState;
    }

    /// <summary>The add-in identifier.</summary>
    public string AddinId { get; }

    /// <summary>The trust state that prevented the add-in from running.</summary>
    public AddinTrustState TrustState { get; }

    /// <inheritdoc />
    public ErrorCode ErrorCode => AddinErrors.Of(TrustState) ?? AddinErrors.NeedsReview;

    private static string FormatMessage(string addinId, AddinTrustState state) => state switch
    {
        AddinTrustState.PendingReview => $"Add-in '{addinId}' has not been reviewed and allowed by the user.",
        AddinTrustState.Changed => $"Add-in '{addinId}' has changed on disk since it was allowed and must be reviewed again.",
        AddinTrustState.Denied => $"Add-in '{addinId}' is blocked by the user.",
        AddinTrustState.Invalid => $"Add-in '{addinId}' has an invalid manifest.",
        _ => $"Add-in '{addinId}' is not trusted to run.",
    };
}

/// <summary>
/// Snapshot of a local add-in discovered on disk, combining its static
/// manifest, integrity fingerprint, trust decision, verification status, and
/// live process status.
/// </summary>
public sealed record DiscoveredAddin
{
    /// <summary>The manifest id when valid, or the containing directory name / path for invalid manifests.</summary>
    public required string Id { get; init; }

    /// <summary>Human-readable display name (falls back to <see cref="Id"/>).</summary>
    public required string DisplayName { get; init; }

    /// <summary>Canonical full path to <c>addin.json</c>.</summary>
    public required string ManifestPath { get; init; }

    /// <summary>Parsed static manifest, or <see langword="null"/> when <see cref="TrustState"/> is <see cref="AddinTrustState.Invalid"/>.</summary>
    public AddinManifestFile? Manifest { get; init; }

    /// <summary>Lowercase hex SHA-256 content fingerprint, or <see langword="null"/> when invalid.</summary>
    public string? ContentHash { get; init; }

    /// <summary>Evaluated trust state against the host trust store.</summary>
    public required AddinTrustState TrustState { get; init; }

    /// <summary>Persisted trust record, if any.</summary>
    public AddinTrustRecord? TrustRecord { get; init; }

    /// <summary>Whether trust was granted for this session only (for example via <c>--allow-addin</c>).</summary>
    public bool IsSessionAllowed { get; init; }

    /// <summary>Cryptographic publisher verification result, or <see langword="null"/> when invalid.</summary>
    public AddinVerificationResult? Verification { get; init; }

    /// <summary>Live status of the supervised child process.</summary>
    public OutOfProcAddinStatus HostStatus { get; init; } = new() { State = OutOfProcAddinState.Stopped };

    /// <summary>Number of active capability leases currently holding the process open.</summary>
    public int ActiveLeases { get; init; }

    /// <summary>Validation error when <see cref="TrustState"/> is <see cref="AddinTrustState.Invalid"/>.</summary>
    public CodedError? Error { get; init; }

    /// <summary>Whether the add-in is valid and currently allowed to run.</summary>
    public bool IsAllowed => Manifest is not null && TrustState == AddinTrustState.Allowed;

    /// <summary>Whether the add-in currently has a running supervised process.</summary>
    public bool IsRunning => HostStatus.State == OutOfProcAddinState.Running;

    /// <summary>Whether the add-in declares <paramref name="capability"/> in its static manifest.</summary>
    /// <param name="capability">Capability identifier to check.</param>
    public bool SupportsCapability(string capability) =>
        Manifest is not null && Manifest.SupportsCapability(capability);
}

/// <summary>
/// A reference-counted lease on a running out-of-process add-in acquired for a
/// specific capability. Disposing the last active lease shuts down the child
/// process cleanly.
/// </summary>
public interface IAddinLease : IAsyncDisposable
{
    /// <summary>The add-in identifier.</summary>
    string AddinId { get; }

    /// <summary>The capability this lease was acquired for.</summary>
    string Capability { get; }

    /// <summary>The underlying supervised process host.</summary>
    OutOfProcAddinHost Host { get; }

    /// <summary>Active gRPC channel to the add-in process.</summary>
    GrpcChannel Channel { get; }

    /// <summary>Static drop-in manifest verified before launch.</summary>
    AddinManifestFile ManifestFile { get; }

    /// <summary>Runtime manifest returned by <c>AddinHost.GetManifest</c>.</summary>
    AddinManifest RuntimeManifest { get; }
}

/// <summary>
/// Capability-agnostic catalog, trust gate, and lazy lease-based process
/// manager for local out-of-process gRPC add-ins.
/// </summary>
/// <remarks>
/// <para>
/// Discovery (<see cref="Refresh"/>) reads <c>addin.json</c> files and computes
/// content fingerprints without ever launching a process. Processes are started
/// lazily on <see cref="AcquireAsync"/> only after verifying both trust and
/// static capability declaration, shared across capabilities via reference-counted
/// leases, and stopped automatically when the last lease is released or when
/// trust is revoked.
/// </para>
/// </remarks>
public sealed class AddinHostManager : IAsyncDisposable
{
    private readonly Func<IReadOnlyList<string>> _searchDirectoriesProvider;
    private readonly IAddinTrustStore _trustStore;
    private readonly IAddinVerifier _verifier;
    private readonly OutOfProcAddinOptions _hostOptions;
    private readonly string? _dataRootDirectory;
    private readonly TimeProvider _time;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<AddinHostManager> _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ManagedSlot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, DiscoveredEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private List<DiscoveredAddin> _invalidEntries = [];
    private volatile DiscoveredAddin[] _snapshot = [];
    private bool _hasRefreshed;
    private bool _disposed;

    /// <summary>Creates a generic add-in host manager.</summary>
    /// <param name="searchDirectoriesProvider">Returns the directories scanned for <c>addin.json</c> manifests.</param>
    /// <param name="trustStore">Persisted and session trust store.</param>
    /// <param name="verifier">Optional signature/publisher verifier; defaults to <see cref="UnverifiedAddinVerifier"/>.</param>
    /// <param name="hostOptions">Optional child-process supervision and isolation options.</param>
    /// <param name="dataRootDirectory">Optional root directory under which each add-in receives its own <c>S100_ADDIN_DATA_DIR</c>.</param>
    /// <param name="timeProvider">Optional clock.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public AddinHostManager(
        Func<IReadOnlyList<string>> searchDirectoriesProvider,
        IAddinTrustStore trustStore,
        IAddinVerifier? verifier = null,
        OutOfProcAddinOptions? hostOptions = null,
        string? dataRootDirectory = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(searchDirectoriesProvider);
        ArgumentNullException.ThrowIfNull(trustStore);
        _searchDirectoriesProvider = searchDirectoriesProvider;
        _trustStore = trustStore;
        _verifier = verifier ?? UnverifiedAddinVerifier.Instance;
        _hostOptions = hostOptions ?? OutOfProcAddinOptions.Default;
        _dataRootDirectory = string.IsNullOrWhiteSpace(dataRootDirectory) ? null : Path.GetFullPath(dataRootDirectory);
        _time = timeProvider ?? TimeProvider.System;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<AddinHostManager>();
    }

    /// <summary>Creates a generic add-in host manager over a fixed list of search directories.</summary>
    /// <param name="searchDirectories">Directories to scan for <c>addin.json</c> manifests.</param>
    /// <param name="trustStore">Persisted and session trust store.</param>
    /// <param name="verifier">Optional signature/publisher verifier.</param>
    /// <param name="hostOptions">Optional child-process supervision and isolation options.</param>
    /// <param name="dataRootDirectory">Optional root directory for per-add-in data directories.</param>
    /// <param name="timeProvider">Optional clock.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public AddinHostManager(
        IEnumerable<string> searchDirectories,
        IAddinTrustStore trustStore,
        IAddinVerifier? verifier = null,
        OutOfProcAddinOptions? hostOptions = null,
        string? dataRootDirectory = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null)
        : this(
            () => [.. searchDirectories],
            trustStore,
            verifier,
            hostOptions,
            dataRootDirectory,
            timeProvider,
            loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(searchDirectories);
    }

    /// <summary>Raised whenever discovered add-ins, trust decisions, or live host states change (on any thread).</summary>
    public event EventHandler? Changed;

    /// <summary>The directories currently configured for discovery.</summary>
    public IReadOnlyList<string> SearchDirectories => _searchDirectoriesProvider();

    /// <summary>
    /// Re-scans search directories, recomputes content fingerprints, and updates
    /// trust states without launching any add-in processes.
    /// </summary>
    public IReadOnlyList<DiscoveredAddin> Refresh()
    {
        var dirs = _searchDirectoriesProvider();
        var discovered = AddinDiscovery.DiscoverAll(dirs, _logger);

        var nextValid = new Dictionary<string, DiscoveredEntry>(StringComparer.OrdinalIgnoreCase);
        var nextInvalid = new List<DiscoveredAddin>();

        foreach (var item in discovered)
        {
            if (item.Manifest is null)
            {
                nextInvalid.Add(BuildInvalidSnapshot(item.ManifestPath, item.Error ?? "Invalid manifest."));
                continue;
            }

            try
            {
                var hash = AddinFingerprint.Compute(item.Manifest);
                var trust = AddinTrustEvaluator.Evaluate(_trustStore, item.Manifest, hash);
                var verification = _verifier.Verify(item.Manifest, hash);
                nextValid[item.Manifest.Id] = new DiscoveredEntry(item.Manifest, hash, trust, verification);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not fingerprint add-in '{Id}' at {Path}.", item.Manifest.Id, item.ManifestPath);
                nextInvalid.Add(BuildInvalidSnapshot(item.ManifestPath, ex.Message));
            }
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return _snapshot;
            }

            _entries = nextValid;
            _invalidEntries = nextInvalid;
            _hasRefreshed = true;
            RebuildSnapshotLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return _snapshot;
    }

    /// <summary>Returns all discovered add-ins (including invalid manifests), refreshing once if needed.</summary>
    public IReadOnlyList<DiscoveredAddin> GetAll()
    {
        if (!_hasRefreshed)
        {
            return Refresh();
        }

        return _snapshot;
    }

    /// <summary>Returns valid discovered add-ins that statically declare <paramref name="capability"/>.</summary>
    /// <param name="capability">The required capability identifier (for example <c>"ais.provider.v1"</c>).</param>
    public IReadOnlyList<DiscoveredAddin> GetByCapability(string capability)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        var all = GetAll();
        return [.. all.Where(a => a.SupportsCapability(capability))];
    }

    /// <summary>Returns the current snapshot for <paramref name="addinId"/>, or <see langword="null"/> if not discovered.</summary>
    /// <param name="addinId">The add-in identifier.</param>
    public DiscoveredAddin? Get(string addinId)
    {
        if (string.IsNullOrWhiteSpace(addinId))
        {
            return null;
        }

        return GetAll().FirstOrDefault(a => string.Equals(a.Id, addinId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Records explicit user approval for <paramref name="addinId"/> bound to its
    /// current manifest path, executable, and SHA-256 content fingerprint.
    /// Does not launch the add-in until a capability consumer acquires a lease.
    /// </summary>
    /// <param name="addinId">The add-in identifier.</param>
    public DiscoveredAddin Allow(string addinId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        Refresh();

        DiscoveredEntry? entry;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _entries.TryGetValue(addinId, out entry);
        }

        if (entry is null)
        {
            throw new InvalidOperationException($"Add-in '{addinId}' was not found or has an invalid manifest.");
        }

        var manifest = entry.Manifest;
        var freshHash = AddinFingerprint.Compute(manifest);
        var record = new AddinTrustRecord
        {
            Id = manifest.Id,
            ManifestPath = manifest.ManifestPath is not null ? Path.GetFullPath(manifest.ManifestPath) : string.Empty,
            Executable = manifest.ResolveExecutablePath(),
            ContentHash = freshHash,
            Version = manifest.Version,
            Capabilities = [.. manifest.Capabilities],
            HostServices = [.. manifest.HostServices],
            Decision = AddinTrustDecision.Allowed,
            DecidedAt = _time.GetUtcNow(),
        };

        _trustStore.Save(record);
        _logger.LogInformation("User allowed add-in {Id} v{Version} (hash {Hash}).", manifest.Id, manifest.Version, freshHash[..12]);
        Refresh();
        return Get(manifest.Id) ?? throw new InvalidOperationException($"Add-in '{manifest.Id}' disappeared after approval.");
    }

    /// <summary>
    /// Records explicit user denial ("Don't run") for <paramref name="addinId"/>
    /// and immediately stops any running process for it.
    /// </summary>
    /// <param name="addinId">The add-in identifier.</param>
    /// <param name="cancellationToken">Cancels waiting for process shutdown.</param>
    public async Task<DiscoveredAddin?> DenyAsync(string addinId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        Refresh();

        DiscoveredEntry? entry;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _entries.TryGetValue(addinId, out entry);
        }

        if (entry is not null)
        {
            var manifest = entry.Manifest;
            var freshHash = AddinFingerprint.Compute(manifest);
            _trustStore.Save(new AddinTrustRecord
            {
                Id = manifest.Id,
                ManifestPath = manifest.ManifestPath is not null ? Path.GetFullPath(manifest.ManifestPath) : string.Empty,
                Executable = manifest.ResolveExecutablePath(),
                ContentHash = freshHash,
                Version = manifest.Version,
                Capabilities = [.. manifest.Capabilities],
                HostServices = [.. manifest.HostServices],
                Decision = AddinTrustDecision.Denied,
                DecidedAt = _time.GetUtcNow(),
            });
            _logger.LogInformation("User blocked add-in {Id} v{Version}.", manifest.Id, manifest.Version);
        }

        await StopSlotAsync(addinId, cancellationToken).ConfigureAwait(false);
        Refresh();
        return Get(addinId);
    }

    /// <summary>
    /// Removes the persisted trust decision for <paramref name="addinId"/> (returning
    /// it to <see cref="AddinTrustState.PendingReview"/>) and immediately stops any
    /// running process for it.
    /// </summary>
    /// <param name="addinId">The add-in identifier.</param>
    /// <param name="cancellationToken">Cancels waiting for process shutdown.</param>
    public async Task<DiscoveredAddin?> RevokeAsync(string addinId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        _trustStore.Remove(addinId);
        _logger.LogInformation("Revoked trust for add-in {Id}.", addinId);
        await StopSlotAsync(addinId, cancellationToken).ConfigureAwait(false);
        Refresh();
        return Get(addinId);
    }

    /// <summary>
    /// Acquires a lease on <paramref name="addinId"/> for <paramref name="capability"/>,
    /// starting the child process lazily if it is not already running.
    /// Re-verifies the manifest and SHA-256 fingerprint against the trust store
    /// immediately before spawning.
    /// </summary>
    /// <param name="addinId">The add-in identifier.</param>
    /// <param name="capability">The capability being requested (must be declared in <c>addin.json</c>).</param>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <exception cref="AddinNotTrustedException">The add-in is unapproved, denied, or its files changed since approval.</exception>
    public async Task<IAddinLease> AcquireAsync(
        string addinId,
        string capability,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);

        if (!_hasRefreshed)
        {
            Refresh();
        }

        ManagedSlot slot;
        DiscoveredEntry? discovered;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _entries.TryGetValue(addinId, out discovered);
            if (!_slots.TryGetValue(addinId, out slot!))
            {
                slot = new ManagedSlot(addinId);
                _slots[addinId] = slot;
            }
        }

        if (discovered is null || string.IsNullOrWhiteSpace(discovered.Manifest.ManifestPath))
        {
            throw new CodedException(new CodedError(AddinErrors.Missing).WithDetail($"Add-in '{addinId}' was not found on disk."));
        }

        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Re-read and re-hash right before spawn to prevent TOCTOU tampering.
            AddinManifestFile freshManifest;
            string freshHash;
            try
            {
                freshManifest = AddinManifestFile.Load(discovered.Manifest.ManifestPath);
                freshHash = AddinFingerprint.Compute(freshManifest);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Refresh();
                throw new CodedException(
                    new CodedError(AddinErrors.NotStarted).WithDetail($"Add-in '{addinId}' could not be loaded before launch: {ex.Message}"), ex);
            }

            var trust = AddinTrustEvaluator.Evaluate(_trustStore, freshManifest, freshHash);
            if (trust != AddinTrustState.Allowed)
            {
                Refresh();
                throw new AddinNotTrustedException(freshManifest.Id, trust);
            }

            if (!freshManifest.SupportsCapability(capability))
            {
                throw new CodedException(new CodedError(ConnectionErrors.NotOffered, capability).WithDetail(
                    $"Add-in '{freshManifest.Id}' does not declare capability '{capability}' in addin.json."));
            }

            if (slot.Host is { IsRunning: true, Channel: { } existingChannel, RuntimeManifest: { } existingManifest } existingHost
                && string.Equals(slot.RunningHash, freshHash, StringComparison.OrdinalIgnoreCase))
            {
                slot.LeaseCount++;
                PublishSnapshot();
                return new AddinLease(this, slot, freshManifest.Id, capability, existingHost, existingChannel, freshManifest, existingManifest);
            }

            // If an earlier host existed (faulted or hash changed), tear it down cleanly first.
            if (slot.Host is not null)
            {
                await DisposeSlotHostLockedAsync(slot).ConfigureAwait(false);
            }

            var perAddinOptions = _dataRootDirectory is null
                ? _hostOptions
                : _hostOptions with { DataDirectory = Path.Combine(_dataRootDirectory, freshManifest.Id) };

            var host = new OutOfProcAddinHost(freshManifest, perAddinOptions, _loggerFactory);
            EventHandler statusHandler = (_, _) => PublishSnapshot();
            host.StatusChanged += statusHandler;
            slot.Host = host;
            slot.StatusHandler = statusHandler;
            slot.RunningHash = freshHash;
            PublishSnapshot();

            AddinManifest runtimeManifest;
            try
            {
                runtimeManifest = await host.StartAsync(cancellationToken).ConfigureAwait(false);
                if (!runtimeManifest.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase))
                {
                    throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                        $"Add-in '{freshManifest.Id}' declared '{capability}' in addin.json, but did not report it in GetManifest."));
                }
            }
            catch
            {
                await DisposeSlotHostLockedAsync(slot).ConfigureAwait(false);
                PublishSnapshot();
                throw;
            }

            var channel = host.Channel
                ?? throw new InvalidOperationException($"Add-in '{freshManifest.Id}' started without an active gRPC channel.");
            slot.LeaseCount++;
            PublishSnapshot();
            return new AddinLease(this, slot, freshManifest.Id, capability, host, channel, freshManifest, runtimeManifest);
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ManagedSlot[] slots;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            slots = [.. _slots.Values];
        }

        foreach (var slot in slots)
        {
            await slot.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await DisposeSlotHostLockedAsync(slot).ConfigureAwait(false);
                slot.LeaseCount = 0;
            }
            finally
            {
                slot.Gate.Release();
            }
        }
    }

    private async Task ReleaseLeaseAsync(ManagedSlot slot, OutOfProcAddinHost leasedHost)
    {
        await slot.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(slot.Host, leasedHost))
            {
                return;
            }

            slot.LeaseCount = Math.Max(0, slot.LeaseCount - 1);
            if (slot.LeaseCount == 0)
            {
                await DisposeSlotHostLockedAsync(slot).ConfigureAwait(false);
            }
        }
        finally
        {
            slot.Gate.Release();
        }

        PublishSnapshot();
    }

    private async Task StopSlotAsync(string addinId, CancellationToken cancellationToken)
    {
        ManagedSlot? slot;
        lock (_gate)
        {
            _slots.TryGetValue(addinId, out slot);
        }

        if (slot is null)
        {
            return;
        }

        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            slot.LeaseCount = 0;
            await DisposeSlotHostLockedAsync(slot).ConfigureAwait(false);
        }
        finally
        {
            slot.Gate.Release();
        }

        PublishSnapshot();
    }

    private static async Task DisposeSlotHostLockedAsync(ManagedSlot slot)
    {
        var host = slot.Host;
        var handler = slot.StatusHandler;
        slot.Host = null;
        slot.StatusHandler = null;
        slot.RunningHash = null;

        if (host is not null)
        {
            if (handler is not null)
            {
                host.StatusChanged -= handler;
            }

            await host.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void PublishSnapshot()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            RebuildSnapshotLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildSnapshotLocked()
    {
        var list = new List<DiscoveredAddin>(_entries.Count + _invalidEntries.Count);
        foreach (var entry in _entries.Values)
        {
            var slot = _slots.GetValueOrDefault(entry.Manifest.Id);
            var hostStatus = slot?.Host?.Status ?? new OutOfProcAddinStatus { State = OutOfProcAddinState.Stopped };
            var leases = slot?.LeaseCount ?? 0;

            list.Add(new DiscoveredAddin
            {
                Id = entry.Manifest.Id,
                DisplayName = entry.Manifest.DisplayName ?? entry.Manifest.Id,
                ManifestPath = entry.Manifest.ManifestPath ?? string.Empty,
                Manifest = entry.Manifest,
                ContentHash = entry.ContentHash,
                TrustState = entry.TrustState,
                TrustRecord = _trustStore.Get(entry.Manifest.Id),
                IsSessionAllowed = _trustStore.IsSessionAllowed(entry.Manifest.Id),
                Verification = entry.Verification,
                HostStatus = hostStatus,
                ActiveLeases = leases,
            });
        }

        list.AddRange(_invalidEntries);
        _snapshot = [.. list.OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase)];
    }

    private static DiscoveredAddin BuildInvalidSnapshot(string manifestPath, string error)
    {
        var dirName = Path.GetFileName(Path.GetDirectoryName(manifestPath));
        var fallbackId = string.IsNullOrWhiteSpace(dirName) ? manifestPath : dirName;
        return new DiscoveredAddin
        {
            Id = fallbackId,
            DisplayName = fallbackId,
            ManifestPath = manifestPath,
            TrustState = AddinTrustState.Invalid,
            Error = new CodedError(FileErrors.Damaged).WithDetail(error),
        };
    }

    private sealed record DiscoveredEntry(
        AddinManifestFile Manifest,
        string ContentHash,
        AddinTrustState TrustState,
        AddinVerificationResult Verification);

    private sealed class ManagedSlot(string addinId)
    {
        public string AddinId { get; } = addinId;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public OutOfProcAddinHost? Host { get; set; }
        public EventHandler? StatusHandler { get; set; }
        public string? RunningHash { get; set; }
        public int LeaseCount { get; set; }
    }

    private sealed class AddinLease(
        AddinHostManager manager,
        ManagedSlot slot,
        string addinId,
        string capability,
        OutOfProcAddinHost host,
        GrpcChannel channel,
        AddinManifestFile manifestFile,
        AddinManifest runtimeManifest) : IAddinLease
    {
        private int _disposed;

        public string AddinId { get; } = addinId;
        public string Capability { get; } = capability;
        public OutOfProcAddinHost Host { get; } = host;
        public GrpcChannel Channel { get; } = channel;
        public AddinManifestFile ManifestFile { get; } = manifestFile;
        public AddinManifest RuntimeManifest { get; } = runtimeManifest;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await manager.ReleaseLeaseAsync(slot, Host).ConfigureAwait(false);
        }
    }
}
