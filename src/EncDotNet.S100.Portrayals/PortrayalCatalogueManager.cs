using System.Collections.Concurrent;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// Manages portrayal catalogue locations per product specification reference.
/// Caches open <see cref="PortrayalCatalogueProvider"/> instances so that
/// multiple datasets of the same spec share one catalogue.
/// </summary>
/// <remarks>
/// Each cache slot is keyed by <see cref="SpecRef"/>, so distinct editions of
/// the same product (e.g. <c>S-101/1.2.0</c> versus <c>S-101/2.0.0</c>) are
/// registered independently. The string-based overloads remain for back-compat:
/// they delegate via <see cref="SpecName.TryNormalize(string, out string)"/>
/// and a default <see cref="SpecVersion"/>, so all string callers share a
/// single slot per product name.
/// </remarks>
public sealed class PortrayalCatalogueManager : IDisposable, ICatalogueProvider<PortrayalCatalogueProvider>
{
    private readonly ConcurrentDictionary<SpecRef, string> _paths = new();
    private readonly ConcurrentDictionary<SpecRef, Lazy<PortrayalCatalogueProvider>> _providers = new();

    // PR-3 (asset-caching audit §6): one decoded-asset cache per
    // SpecRef, shared by every PortrayalCatalogueProvider — and
    // therefore every catalogue wrapper — that this manager hands
    // out for the spec. Two open datasets of the same product stop
    // paying duplicate XSLT compile + SVG read + line style /
    // area fill / palette / Lua source decode cost.
    private readonly ConcurrentDictionary<SpecRef, IPortrayalAssetCache> _assetCaches = new();

    // Memoized per-spec content hash (PC XML + every referenced asset),
    // mirroring FeatureCatalogueManager's FC hash. Shared by every consumer
    // that keys a cache on portrayal content; invalidated on SetPath/SetSource.
    private readonly ConcurrentDictionary<SpecRef, Lazy<Task<string?>>> _catalogueHashes = new();

    // The effective catalogue per spec (upstream + applied catalogue overlays),
    // built once by _resolveEffective and evicted with the provider.
    private readonly ConcurrentDictionary<SpecRef, Lazy<Task<EffectivePortrayalCatalogue>>> _effective = new();
    private readonly EffectivePortrayalCatalogueResolver? _resolveEffective;

    /// <summary>
    /// Creates a manager with no catalogues registered.
    /// </summary>
    /// <param name="resolveEffectiveCatalogue">
    /// Builds a spec's <see cref="EffectivePortrayalCatalogue"/> (its portrayal
    /// workarounds matched and their catalogue overlay applied) for
    /// <see cref="GetEffectiveCatalogueAsync"/>; hosts pass
    /// <c>ProductRegistry.ResolveEffectiveCatalogueAsync</c> from
    /// <c>EncDotNet.S100.Datasets.Pipelines</c>. <see langword="null"/>
    /// (the default) applies no workarounds: the effective catalogue is the upstream one.
    /// </param>
    public PortrayalCatalogueManager(EffectivePortrayalCatalogueResolver? resolveEffectiveCatalogue = null)
    {
        _resolveEffective = resolveEffectiveCatalogue;
    }

    private static SpecRef ToSpec(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        var name = SpecName.Normalize(productSpec);
        return new SpecRef(name, default);
    }

    /// <summary>
    /// Registers (or updates) the file-system path for a product spec's portrayal catalogue.
    /// Evicts any previously cached provider for that spec.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101", "S-102").</param>
    /// <param name="cataloguePath">Absolute path to the catalogue folder on disk.</param>
    public void SetPath(string productSpec, string cataloguePath) =>
        SetPath(ToSpec(productSpec), cataloguePath);

    /// <summary>
    /// Registers (or updates) the file-system path for the given spec reference's
    /// portrayal catalogue. Evicts any previously cached provider for that spec.
    /// </summary>
    public void SetPath(SpecRef spec, string cataloguePath)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));
        ArgumentException.ThrowIfNullOrEmpty(cataloguePath);

        _paths[spec] = cataloguePath;

        // Evict stale cached provider + its asset cache (the assets on
        // disk may have changed; we cannot keep serving decoded copies
        // of the previous edition).
        if (_providers.TryRemove(spec, out var old) && old.IsValueCreated)
        {
            old.Value.Dispose();
        }
        _assetCaches.TryRemove(spec, out _);
        _catalogueHashes.TryRemove(spec, out _);
        _effective.TryRemove(spec, out _);

        CataloguesChanged?.Invoke(this, new CataloguesChangedEventArgs(spec));
    }

    /// <summary>
    /// Forgets the portrayal catalogue for <paramref name="spec"/>: removes
    /// its path or source, disposes its provider and evicts its asset cache
    /// and content hash. Afterwards <see cref="HasCatalogue(SpecRef)"/> is
    /// <see langword="false"/> until a path or source is set again.
    /// </summary>
    /// <returns><see langword="true"/> when a catalogue was registered.</returns>
    public bool Remove(SpecRef spec)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));

        var hadPath = _paths.TryRemove(spec, out _);
        var hadProvider = _providers.TryRemove(spec, out var old);
        if (hadProvider && old!.IsValueCreated)
        {
            old.Value.Dispose();
        }
        _assetCaches.TryRemove(spec, out _);
        _catalogueHashes.TryRemove(spec, out _);
        _effective.TryRemove(spec, out _);
        if (!hadPath && !hadProvider)
            return false;

        CataloguesChanged?.Invoke(this, new CataloguesChangedEventArgs(spec));
        return true;
    }

    /// <summary>
    /// Raised by <see cref="SetPath(SpecRef, string)"/>,
    /// <see cref="SetSource(SpecRef, IAssetSource)"/> and
    /// <see cref="Remove(SpecRef)"/> after the spec's cached provider, asset
    /// cache and content hash have been evicted (and, for <c>SetSource</c>,
    /// the new provider registered), on the thread that called them.
    /// </summary>
    public event EventHandler<CataloguesChangedEventArgs>? CataloguesChanged;

    /// <summary>
    /// Gets the configured catalogue path for a product spec, or null if none is set.
    /// </summary>
    public string? GetPath(string productSpec) => GetPath(ToSpec(productSpec));

    /// <summary>
    /// Gets the configured catalogue path for the given spec reference, or null if none is set.
    /// </summary>
    public string? GetPath(SpecRef spec)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));
        return _paths.TryGetValue(spec, out var path) ? path : null;
    }

    /// <summary>
    /// Returns all registered product specs and their paths, keyed by spec name.
    /// When multiple editions of the same spec are registered, the entry returned
    /// is unspecified; use <see cref="RegisteredCataloguesByRef"/> for a deterministic
    /// view.
    /// </summary>
    public IReadOnlyDictionary<string, string> RegisteredCatalogues
    {
        get
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _paths)
            {
                result[kv.Key.Name] = kv.Value;
            }
            return result;
        }
    }

    /// <summary>
    /// Returns all registered spec references and their paths.
    /// </summary>
    public IReadOnlyDictionary<SpecRef, string> RegisteredCataloguesByRef =>
        new Dictionary<SpecRef, string>(_paths);

    /// <summary>
    /// Registers an <see cref="IAssetSource"/> directly for a product spec's portrayal catalogue.
    /// The source is opened immediately and the resulting provider is cached.
    /// Evicts any previously cached provider or path for that spec.
    /// </summary>
    public void SetSource(string productSpec, IAssetSource source) =>
        SetSource(ToSpec(productSpec), source);

    /// <summary>
    /// Registers an <see cref="IAssetSource"/> directly for the given spec reference's
    /// portrayal catalogue. The source is opened immediately and the resulting
    /// provider is cached. Evicts any previously cached provider or path.
    /// </summary>
    public void SetSource(SpecRef spec, IAssetSource source)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));
        ArgumentNullException.ThrowIfNull(source);

        // Evict stale cached provider + asset cache
        if (_providers.TryRemove(spec, out var old) && old.IsValueCreated)
        {
            old.Value.Dispose();
        }
        _assetCaches.TryRemove(spec, out _);
        _catalogueHashes.TryRemove(spec, out _);
        _effective.TryRemove(spec, out _);

        _paths.TryRemove(spec, out _);

        var provider = PortrayalCatalogueProvider.OpenAsync(source).GetAwaiter().GetResult();
        provider.AttachAssetCache(GetOrCreateAssetCache(spec));
        // Pre-materialised lazy: callers see the provider immediately, and
        // the slot participates in the same Lazy-based eviction/Dispose
        // semantics as lazily-built providers.
        _providers[spec] = new Lazy<PortrayalCatalogueProvider>(provider);

        CataloguesChanged?.Invoke(this, new CataloguesChangedEventArgs(spec));
    }

    /// <summary>
    /// Registers a portrayal catalogue for <paramref name="spec"/> that is
    /// opened from <paramref name="sourceFactory"/> on first use, not now.
    /// Evicts any previously cached provider or path for that spec. Use it to
    /// make catalogues available that may never be needed, such as older
    /// bundled editions.
    /// </summary>
    /// <param name="spec">The spec reference.</param>
    /// <param name="sourceFactory">Creates the catalogue's source when the provider is first requested.</param>
    public void SetSource(SpecRef spec, Func<IAssetSource> sourceFactory)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));
        ArgumentNullException.ThrowIfNull(sourceFactory);

        if (_providers.TryRemove(spec, out var old) && old.IsValueCreated)
        {
            old.Value.Dispose();
        }
        _assetCaches.TryRemove(spec, out _);
        _catalogueHashes.TryRemove(spec, out _);
        _effective.TryRemove(spec, out _);
        _paths.TryRemove(spec, out _);

        _providers[spec] = new Lazy<PortrayalCatalogueProvider>(
            () =>
            {
                // SYNC BRIDGE: as GetProvider's cache-miss path.
                var provider = PortrayalCatalogueProvider.OpenAsync(sourceFactory()).GetAwaiter().GetResult();
                provider.AttachAssetCache(GetOrCreateAssetCache(spec));
                return provider;
            },
            LazyThreadSafetyMode.ExecutionAndPublication);

        CataloguesChanged?.Invoke(this, new CataloguesChangedEventArgs(spec));
    }

    /// <summary>
    /// Gets (or lazily opens) the <see cref="PortrayalCatalogueProvider"/> for the given product spec.
    /// </summary>
    public PortrayalCatalogueProvider GetProvider(string productSpec) =>
        GetProvider(ToSpec(productSpec));

    /// <summary>
    /// Gets (or lazily opens) the <see cref="PortrayalCatalogueProvider"/> for the given spec reference.
    /// </summary>
    /// <remarks>
    /// Concurrent first-misses for the same spec collapse to a single
    /// underlying open via <see cref="Lazy{T}"/> with
    /// <see cref="LazyThreadSafetyMode.ExecutionAndPublication"/>, so the
    /// <see cref="IAssetSource"/> behind the provider is constructed at
    /// most once per spec slot. Path/source presence is validated *before*
    /// the lazy is added to the cache; if a registered path is missing on
    /// disk, the slot is never created, leaving callers free to fix the
    /// configuration and try again without poisoning the slot with a
    /// faulted Lazy.
    /// </remarks>
    /// <exception cref="InvalidOperationException">No catalogue path registered for the spec.</exception>
    /// <exception cref="DirectoryNotFoundException">The registered path does not exist.</exception>
    public PortrayalCatalogueProvider GetProvider(SpecRef spec)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));

        if (_providers.TryGetValue(spec, out var cached))
        {
            return cached.Value;
        }

        if (!_paths.TryGetValue(spec, out var path))
        {
            throw new InvalidOperationException(
                $"No portrayal catalogue path registered for '{spec}'. " +
                $"Use SetPath() to configure it.");
        }

        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException(
                $"Portrayal catalogue directory not found: {path}");
        }

        var lazy = _providers.GetOrAdd(spec, _ => new Lazy<PortrayalCatalogueProvider>(
            () =>
            {
                var source = FileSystemAssetSource.Create(path);
                // SYNC BRIDGE: GetProvider is the sync cache-miss path
                // invoked from many sync init / detection sites. The
                // underlying provider open is one-shot per spec slot.
                var provider = PortrayalCatalogueProvider.OpenAsync(source).GetAwaiter().GetResult();
                provider.AttachAssetCache(GetOrCreateAssetCache(spec));
                return provider;
            },
            LazyThreadSafetyMode.ExecutionAndPublication));

        return lazy.Value;
    }

    /// <summary>
    /// Gets the effective catalogue of a product spec; see
    /// <see cref="GetEffectiveCatalogueAsync"/>. Blocks until it is built.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-123").</param>
    /// <returns>The effective catalogue.</returns>
    /// <exception cref="InvalidOperationException">No catalogue path registered for the spec.</exception>
    /// <exception cref="DirectoryNotFoundException">The registered path does not exist.</exception>
    public EffectivePortrayalCatalogue GetEffectiveCatalogue(string productSpec) =>
        GetEffectiveCatalogue(ToSpec(productSpec));

    /// <summary>
    /// Gets the effective catalogue of the given spec reference; see
    /// <see cref="GetEffectiveCatalogueAsync"/>. Blocks until it is built.
    /// </summary>
    /// <param name="spec">The spec reference.</param>
    /// <returns>The effective catalogue.</returns>
    /// <exception cref="InvalidOperationException">No catalogue path registered for the spec.</exception>
    /// <exception cref="DirectoryNotFoundException">The registered path does not exist.</exception>
    public EffectivePortrayalCatalogue GetEffectiveCatalogue(SpecRef spec) =>
        // SYNC BRIDGE: like GetProvider, for sync UI callers. The resolver runs
        // on the thread pool (GetEffectiveCatalogueAsync), so blocking can't deadlock.
        GetEffectiveCatalogueAsync(spec).GetAwaiter().GetResult();

    /// <summary>
    /// Gets the catalogue <paramref name="spec"/>'s datasets are drawn with:
    /// the upstream catalogue (<see cref="GetProvider(SpecRef)"/>) with the
    /// catalogue overlay of the portrayal workarounds that apply to it, built
    /// by the resolver given to the constructor. Read viewing groups,
    /// viewing-group layers and display modes (S-100 Part 9 §9-13.3.12 to
    /// §9-13.3.18) from its <see cref="EffectivePortrayalCatalogue.Document"/>,
    /// not from <see cref="PortrayalCatalogueProvider.Catalogue"/>, so they
    /// match what the renderer resolves.
    /// </summary>
    /// <param name="spec">The spec reference.</param>
    /// <param name="cancellationToken">Stops waiting; a build already started still finishes for the next caller.</param>
    /// <returns>The effective catalogue.</returns>
    /// <remarks>
    /// Built at most once per spec and kept until <see cref="SetPath(SpecRef, string)"/>,
    /// <see cref="SetSource(SpecRef, IAssetSource)"/> or <see cref="Remove(SpecRef)"/>
    /// replaces the catalogue. A build that fails isn't kept, so a later call retries.
    /// </remarks>
    /// <exception cref="InvalidOperationException">No catalogue path registered for the spec.</exception>
    /// <exception cref="DirectoryNotFoundException">The registered path does not exist.</exception>
    public async Task<EffectivePortrayalCatalogue> GetEffectiveCatalogueAsync(
        SpecRef spec, CancellationToken cancellationToken = default)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));
        cancellationToken.ThrowIfCancellationRequested();

        var provider = GetProvider(spec);
        if (_resolveEffective is not { } resolve)
            return EffectivePortrayalCatalogue.FromUpstream(provider.Catalogue);

        // CancellationToken.None: the build is shared by every caller.
        var lazy = _effective.GetOrAdd(
            spec,
            key => new Lazy<Task<EffectivePortrayalCatalogue>>(
                () => Task.Run(() => resolve(key, GetProvider(key), CancellationToken.None)),
                LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            _effective.TryRemove(KeyValuePair.Create(spec, lazy));
            throw;
        }
    }

    // PR-3: ensure every provider for a given SpecRef hands its
    // catalogue wrapper the same IPortrayalAssetCache instance.
    private IPortrayalAssetCache GetOrCreateAssetCache(SpecRef spec) =>
        _assetCaches.GetOrAdd(spec, static _ => new PortrayalAssetCache());

    /// <summary>
    /// Returns true if a catalogue is available for the given product spec
    /// (either via a registered path or a directly registered source).
    /// </summary>
    public bool HasCatalogue(string productSpec) => HasCatalogue(ToSpec(productSpec));

    /// <summary>
    /// Returns true if a catalogue is available for the given spec reference.
    /// </summary>
    public bool HasCatalogue(SpecRef spec)
    {
        if (spec.Name is null) return false;
        return _paths.ContainsKey(spec) || _providers.ContainsKey(spec);
    }

    /// <summary>
    /// Disposes every <see cref="PortrayalCatalogueProvider"/> this manager has
    /// created and clears the provider and asset caches. Registered paths are
    /// kept.
    /// </summary>
    public void Dispose()
    {
        foreach (var lazy in _providers.Values)
        {
            if (lazy.IsValueCreated)
            {
                lazy.Value.Dispose();
            }
        }

        _providers.Clear();
        _assetCaches.Clear();
        _effective.Clear();
    }

    /// <summary>
    /// Returns a stable lowercase hex SHA-256 content hash of the portrayal
    /// catalogue for <paramref name="spec"/> — the PC XML plus every file it
    /// references — or <c>null</c> when no catalogue is available. Implements
    /// <see cref="ICatalogueProvider{TCatalogue}.GetCatalogueHashAsync"/>.
    /// </summary>
    /// <remarks>
    /// Computed at most once per spec and memoized; the memoized computation is
    /// decoupled from <paramref name="cancellationToken"/> so one caller's
    /// cancellation cannot poison the shared result. A transient failure
    /// (returning <c>null</c>) is not memoized, so a later call retries. The
    /// memo is invalidated by <see cref="SetPath(SpecRef, string)"/> and
    /// <see cref="SetSource(SpecRef, IAssetSource)"/>; an in-place edit to the
    /// catalogue files under a still-registered path is not observed until one
    /// of those is called again.
    /// </remarks>
    public async ValueTask<string?> GetCatalogueHashAsync(
        SpecRef spec, CancellationToken cancellationToken = default)
    {
        if (spec.Name is null) throw new ArgumentException("SpecRef must have a name.", nameof(spec));

        cancellationToken.ThrowIfCancellationRequested();
        var lazy = _catalogueHashes.GetOrAdd(
            spec, key => new Lazy<Task<string?>>(() => ComputeCatalogueHashAsync(key)));
        var result = await lazy.Value.ConfigureAwait(false);

        if (result is null)
            _catalogueHashes.TryRemove(spec, out _);

        return result;
    }

    private async Task<string?> ComputeCatalogueHashAsync(SpecRef spec)
    {
        PortrayalCatalogueProvider provider;
        try
        {
            if (!HasCatalogue(spec)) return null;
            provider = GetProvider(spec);
        }
        catch (InvalidOperationException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        try
        {
            // CancellationToken.None: the memoized hash is shared across renders,
            // so it must not be bound to any one render's cancellation token.
            return await provider.ComputeContentHashAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    /// <inheritdoc />
    ValueTask<PortrayalCatalogueProvider?> ICatalogueProvider<PortrayalCatalogueProvider>.GetCatalogueAsync(
        SpecRef spec, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (spec.Name is null || !HasCatalogue(spec))
        {
            return new ValueTask<PortrayalCatalogueProvider?>((PortrayalCatalogueProvider?)null);
        }

        try
        {
            return new ValueTask<PortrayalCatalogueProvider?>(GetProvider(spec));
        }
        catch (InvalidOperationException)
        {
            return new ValueTask<PortrayalCatalogueProvider?>((PortrayalCatalogueProvider?)null);
        }
        catch (DirectoryNotFoundException)
        {
            return new ValueTask<PortrayalCatalogueProvider?>((PortrayalCatalogueProvider?)null);
        }
    }

    /// <inheritdoc />
    IReadOnlyCollection<CatalogueRef> ICatalogueProvider<PortrayalCatalogueProvider>.AvailableCatalogues
    {
        get
        {
            var refs = new List<CatalogueRef>();
            foreach (var lazy in _providers.Values)
            {
                // Avoid forcing lazy initialization for unloaded entries —
                // available means "currently loaded and self-describing".
                if (!lazy.IsValueCreated) continue;
                if (lazy.Value.Catalogue.CatalogueRef is { } cref)
                {
                    refs.Add(cref);
                }
            }
            return refs;
        }
    }
}
