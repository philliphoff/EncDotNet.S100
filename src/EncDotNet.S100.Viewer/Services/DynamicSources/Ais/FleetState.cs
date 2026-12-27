using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Sync ownership and freshness metadata for a provider-owned read-only fleet (#2226).</summary>
/// <param name="ProviderId">Stable identifier of the owning fleet provider source.</param>
/// <param name="ProviderName">Human-readable name of the owning fleet provider, when known.</param>
/// <param name="LastSyncedAt">UTC timestamp when the fleet was last synced, when known.</param>
/// <param name="IsStale">Whether the fleet is currently displaying cached offline data.</param>
internal sealed record FleetSyncMetadata(
    string ProviderId,
    string? ProviderName,
    DateTimeOffset? LastSyncedAt,
    bool IsStale);

/// <summary>
/// Singleton state for managed vessel fleets (#2149): owns <see cref="FleetMonitor"/>,
/// persists fleets and last-known fixes in <see cref="ViewerSettings.Fleets"/>,
/// tracks the active Vessels-panel scope and background-traffic dimming toggle,
/// and builds composite tag + fleet map marks.
/// </summary>
internal sealed class FleetState : IDisposable
{
    /// <summary>Scope identifier selecting all managed fleets combined.</summary>
    public const string AllFleetsScopeId = "*";

    /// <summary>Default debounce window before persisting updated last-known fixes to disk.</summary>
    public const int DefaultLastKnownSaveDelayMs = 5_000;

    private static readonly VesselMarkColour[] FleetColourCycle =
    [
        VesselMarkColour.Blue,
        VesselMarkColour.Teal,
        VesselMarkColour.Violet,
        VesselMarkColour.Olive,
        VesselMarkColour.Sky,
        VesselMarkColour.Slate,
    ];

    private readonly Action<FleetSettings> _persist;
    private readonly PersistedLastKnownStore _lastKnownStore;
    private readonly DebouncedSettingsSaver _lastKnownSaver;
    private readonly TargetTracker _emptyTracker;
    private readonly Lock _gate = new();
    private readonly Dictionary<VesselKey, uint> _boundMmsiByKey = [];
    private readonly Dictionary<uint, StaticSignature> _staticSignatures = [];
    private readonly Dictionary<string, FleetSyncMetadata> _providerMetadata = new(StringComparer.Ordinal);
    private List<SavedFleetSource> _savedSources = [];
    private string? _activeScopeFleetId;
    private bool _dimOtherTraffic;
    private bool _disposed;

    /// <summary>Creates the fleet state backed by <see cref="ViewerSettingsService"/>.</summary>
    /// <param name="settings">The viewer settings service.</param>
    /// <param name="time">The clock; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="dispatch">Optional UI dispatcher for debounced disk writes.</param>
    /// <param name="lastKnownSaveDelayMs">Debounce delay in milliseconds for last-known fix persistence.</param>
    public FleetState(
        ViewerSettingsService settings,
        TimeProvider? time = null,
        Action<Action>? dispatch = null,
        int lastKnownSaveDelayMs = DefaultLastKnownSaveDelayMs)
        : this(
            (settings ?? throw new ArgumentNullException(nameof(settings))).Fleets,
            settings.SaveFleets,
            time,
            dispatch,
            lastKnownSaveDelayMs)
    {
    }

    /// <summary>Creates the fleet state backed directly by <see cref="ViewerSettings"/>.</summary>
    /// <param name="settings">The viewer settings container.</param>
    /// <param name="time">The clock; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="dispatch">Optional UI dispatcher for debounced disk writes.</param>
    /// <param name="lastKnownSaveDelayMs">Debounce delay in milliseconds for last-known fix persistence.</param>
    public FleetState(
        ViewerSettings settings,
        TimeProvider? time = null,
        Action<Action>? dispatch = null,
        int lastKnownSaveDelayMs = DefaultLastKnownSaveDelayMs)
        : this(
            (settings ?? throw new ArgumentNullException(nameof(settings))).Fleets,
            fleets =>
            {
                settings.Fleets = fleets;
                try
                {
                    settings.Save();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Keep the change in memory for this session.
                }
            },
            time,
            dispatch,
            lastKnownSaveDelayMs)
    {
    }

    private FleetState(
        FleetSettings? saved,
        Action<FleetSettings> persist,
        TimeProvider? time,
        Action<Action>? dispatch,
        int lastKnownSaveDelayMs)
    {
        _persist = persist;
        Time = time ?? TimeProvider.System;
        _emptyTracker = new TargetTracker(TargetTrackerOptions.Default, Time);
        _lastKnownSaver = new DebouncedSettingsSaver(SaveSettingsNow, dispatch, lastKnownSaveDelayMs);
        _lastKnownStore = new PersistedLastKnownStore(() => _lastKnownSaver.RequestSave());
        Monitor = new FleetMonitor(_lastKnownStore);
        Monitor.VesselBindingChanged += OnMonitorVesselBindingChanged;

        if (saved is not null)
        {
            LoadFromSettings(saved);
        }
    }

    /// <summary>The underlying fleet monitor.</summary>
    public FleetMonitor Monitor { get; }

    /// <summary>The clock read for static ingestion and snapshot evaluation.</summary>
    public TimeProvider Time { get; }

    /// <summary>All registered managed fleets in display order.</summary>
    public IReadOnlyList<FleetDefinition> Fleets => Monitor.GetFleets();

    /// <summary>Whether at least one managed fleet is defined.</summary>
    public bool HasFleets => Monitor.GetFleets().Count > 0;

    /// <summary>
    /// Active Vessels-panel scope: <see langword="null"/> for all traffic,
    /// <see cref="AllFleetsScopeId"/> for all fleets combined, or a specific
    /// fleet's <see cref="FleetDefinition.Id"/>.
    /// </summary>
    public string? ActiveScopeFleetId
    {
        get
        {
            lock (_gate)
                return _activeScopeFleetId;
        }
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? null : value;
            if (normalized is not null
                && !string.Equals(normalized, AllFleetsScopeId, StringComparison.Ordinal)
                && Monitor.GetFleet(normalized) is null)
            {
                normalized = null;
            }

            if (string.Equals(normalized, AllFleetsScopeId, StringComparison.Ordinal) && !HasFleets)
            {
                normalized = null;
            }

            lock (_gate)
            {
                if (string.Equals(_activeScopeFleetId, normalized, StringComparison.Ordinal))
                    return;
                _activeScopeFleetId = normalized;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether a fleet scope (specific fleet or all fleets) is currently selected.</summary>
    public bool IsFleetScopeActive => ActiveScopeFleetId is not null;

    /// <summary>
    /// Whether non-fleet background traffic is dimmed on the map while a fleet
    /// scope is active.
    /// </summary>
    public bool DimOtherTraffic
    {
        get
        {
            lock (_gate)
                return _dimOtherTraffic;
        }
        set
        {
            lock (_gate)
            {
                if (_dimOtherTraffic == value)
                    return;
                _dimOtherTraffic = value;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised after fleets, memberships, bindings, scope, or dimming changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when an IMO-matched AIS static report binds or re-binds a fleet vessel's MMSI.</summary>
    public event EventHandler<VesselBindingChangedEventArgs>? VesselBindingChanged;

    /// <summary>Resolves the <see cref="VesselMarkColour"/> configured for <paramref name="fleet"/>.</summary>
    /// <param name="fleet">The fleet definition.</param>
    public static VesselMarkColour ColourOf(FleetDefinition fleet)
    {
        ArgumentNullException.ThrowIfNull(fleet);
        var key = fleet.ColourKey?.Trim();
        if (string.IsNullOrEmpty(key))
            return VesselMarkColour.Blue;
        if (key.StartsWith("fleet-", StringComparison.OrdinalIgnoreCase))
            key = key["fleet-".Length..];
        return Enum.TryParse<VesselMarkColour>(key, ignoreCase: true, out var colour)
            ? colour
            : VesselMarkColour.Blue;
    }

    /// <summary>Scopes a provider-supplied fleet identifier so it can never collide with user fleets or another provider's fleets.</summary>
    /// <param name="providerId">Stable identifier of the owning fleet provider source.</param>
    /// <param name="rawFleetId">The fleet id reported by the provider.</param>
    public static string ScopeProviderFleetId(string providerId, string rawFleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawFleetId);
        var prefix = $"provider:{providerId.Trim()}:";
        var trimmed = rawFleetId.Trim();
        return trimmed.StartsWith(prefix, StringComparison.Ordinal) ? trimmed : prefix + trimmed;
    }

    /// <summary>Returns the compact badge/map label for <paramref name="fleet"/>.</summary>
    /// <param name="fleet">The fleet definition.</param>
    public static string ShortLabelOf(FleetDefinition fleet)
    {
        ArgumentNullException.ThrowIfNull(fleet);
        if (!string.IsNullOrWhiteSpace(fleet.ShortLabel))
            return fleet.ShortLabel.Trim();

        var words = fleet.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 2)
        {
            var initials = string.Concat(words.Take(3).Select(w => char.ToUpperInvariant(w[0])));
            if (initials.Length >= 2)
                return initials;
        }

        var trimmed = fleet.Name.Trim();
        return trimmed.Length <= 4 ? trimmed.ToUpperInvariant() : trimmed[..4].ToUpperInvariant();
    }

    /// <summary>
    /// Builds a composite <see cref="VesselMarkProvider"/> combining operational
    /// tags and managed fleet memberships. Operational tags win the ring colour;
    /// fleet short labels append after tag labels, or provide the ring colour and
    /// label when the vessel has no operational tags.
    /// </summary>
    /// <param name="tags">Optional operational tag snapshot.</param>
    /// <param name="fleets">Optional fleet state.</param>
    /// <param name="time">The clock used for tag expiry checks.</param>
    public static VesselMarkProvider CreateCompositeMarkProvider(
        VesselTagSnapshot? tags,
        FleetState? fleets,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return feature =>
        {
            var mmsi = feature.Attributes.TryGetValue(AisTargetAttributes.Mmsi, out var value) && value is uint m
                ? m
                : (uint?)null;
            var vesselTags = tags is not null
                ? tags.TagsOf(mmsi, VesselTagFacts.From(feature), time.GetUtcNow())
                : [];
            var memberships = mmsi is { } bound && fleets is not null
                ? fleets.GetFleetMemberships(bound)
                : [];

            if (vesselTags.Count == 0 && memberships.Count == 0)
                return null;

            var colour = vesselTags.Count > 0
                ? vesselTags[0].Definition.Colour
                : ColourOf(memberships[0]);

            var parts = new List<string>(vesselTags.Count + memberships.Count);
            foreach (var tag in vesselTags)
            {
                if (!string.IsNullOrWhiteSpace(tag.Definition.MapText))
                    parts.Add(tag.Definition.MapText);
            }

            foreach (var fleet in memberships)
            {
                var label = ShortLabelOf(fleet);
                if (!string.IsNullOrWhiteSpace(label))
                    parts.Add(label);
            }

            return new VesselMark(colour, string.Join(" · ", parts));
        };
    }

    /// <summary>Creates and persists a new empty fleet.</summary>
    /// <param name="name">Display name of the fleet.</param>
    /// <param name="shortLabel">Optional short label for badges and map marks.</param>
    /// <param name="colour">Optional mark colour; defaults to the next colour in rotation.</param>
    public FleetDefinition CreateFleet(string name, string? shortLabel = null, VesselMarkColour? colour = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var existingCount = Monitor.GetFleets().Count;
        var chosenColour = colour ?? FleetColourCycle[existingCount % FleetColourCycle.Length];
        var fleet = new FleetDefinition
        {
            Id = "fleet:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8],
            Name = name.Trim(),
            ShortLabel = string.IsNullOrWhiteSpace(shortLabel) ? null : shortLabel.Trim(),
            ColourKey = chosenColour.ToString(),
        };

        Monitor.AddOrUpdateFleet(fleet);
        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return fleet;
    }

    /// <summary>Renames or updates the badge label and colour of an existing fleet.</summary>
    /// <param name="fleetId">The fleet identifier.</param>
    /// <param name="name">The updated display name.</param>
    /// <param name="shortLabel">The updated short label, or <see langword="null"/> for automatic.</param>
    /// <param name="colour">The updated mark colour.</param>
    public FleetDefinition UpdateFleet(string fleetId, string name, string? shortLabel, VesselMarkColour colour)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var existing = Monitor.GetFleet(fleetId)
            ?? throw new KeyNotFoundException($"Fleet '{fleetId}' does not exist.");
        EnsureEditable(existing);

        var updated = new FleetDefinition
        {
            Id = existing.Id,
            Name = name.Trim(),
            ShortLabel = string.IsNullOrWhiteSpace(shortLabel) ? null : shortLabel.Trim(),
            ColourKey = colour.ToString(),
            IsReadOnly = existing.IsReadOnly,
            Vessels = existing.Vessels,
        };

        Monitor.AddOrUpdateFleet(updated);
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    /// <summary>Deletes a managed fleet and resets scope if it was selected.</summary>
    /// <param name="fleetId">The fleet identifier.</param>
    public bool DeleteFleet(string fleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        if (Monitor.GetFleet(fleetId) is { IsReadOnly: true } readOnly)
            EnsureEditable(readOnly);
        if (!Monitor.RemoveFleet(fleetId))
            return false;

        lock (_gate)
        {
            if (string.Equals(_activeScopeFleetId, fleetId, StringComparison.Ordinal)
                || (string.Equals(_activeScopeFleetId, AllFleetsScopeId, StringComparison.Ordinal) && !HasFleets))
            {
                _activeScopeFleetId = null;
            }
        }

        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Replaces all the vessels of a fleet.</summary>
    /// <param name="fleetId">The fleet.</param>
    /// <param name="vessels">Its vessels from now on.</param>
    public FleetDefinition SetVessels(string fleetId, IReadOnlyList<VesselProfile> vessels)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        ArgumentNullException.ThrowIfNull(vessels);
        var existing = Monitor.GetFleet(fleetId)
            ?? throw new KeyNotFoundException($"Fleet '{fleetId}' does not exist.");
        EnsureEditable(existing);
        var updated = new FleetDefinition
        {
            Id = existing.Id,
            Name = existing.Name,
            ShortLabel = existing.ShortLabel,
            ColourKey = existing.ColourKey,
            IsReadOnly = existing.IsReadOnly,
            Vessels = vessels,
        };

        Monitor.AddOrUpdateFleet(updated);
        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    /// <summary>Adds a new vessel profile to <paramref name="fleetId"/> or replaces an existing matching vessel.</summary>
    /// <param name="fleetId">The target fleet identifier.</param>
    /// <param name="vessel">The vessel profile to save.</param>
    public FleetDefinition AddOrUpdateVessel(string fleetId, VesselProfile vessel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        ArgumentNullException.ThrowIfNull(vessel);
        var existing = Monitor.GetFleet(fleetId)
            ?? throw new KeyNotFoundException($"Fleet '{fleetId}' does not exist.");
        EnsureEditable(existing);

        var vessels = new List<VesselProfile>(existing.Vessels.Count + 1);
        var replaced = false;
        foreach (var current in existing.Vessels)
        {
            if (IsSameVessel(current, vessel))
            {
                if (!replaced)
                {
                    vessels.Add(vessel);
                    replaced = true;
                }
            }
            else
            {
                vessels.Add(current);
            }
        }

        if (!replaced)
            vessels.Add(vessel);

        var updated = new FleetDefinition
        {
            Id = existing.Id,
            Name = existing.Name,
            ShortLabel = existing.ShortLabel,
            ColourKey = existing.ColourKey,
            IsReadOnly = existing.IsReadOnly,
            Vessels = vessels,
        };

        Monitor.AddOrUpdateFleet(updated);
        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    /// <summary>Removes the vessel with <paramref name="key"/> from <paramref name="fleetId"/>.</summary>
    /// <param name="fleetId">The fleet identifier.</param>
    /// <param name="key">The durable vessel key to remove.</param>
    public bool RemoveVessel(string fleetId, VesselKey key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        var existing = Monitor.GetFleet(fleetId);
        if (existing is null)
            return false;
        EnsureEditable(existing);

        var remaining = existing.Vessels.Where(v => v.Key != key).ToList();
        if (remaining.Count == existing.Vessels.Count)
            return false;

        var updated = new FleetDefinition
        {
            Id = existing.Id,
            Name = existing.Name,
            ShortLabel = existing.ShortLabel,
            ColourKey = existing.ColourKey,
            IsReadOnly = existing.IsReadOnly,
            Vessels = remaining,
        };

        Monitor.AddOrUpdateFleet(updated);
        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Imports fleets from a JSON fleet manifest string, merging by fleet id.</summary>
    /// <param name="json">The JSON manifest content.</param>
    public IReadOnlyList<FleetDefinition> ImportJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var parsed = FleetManifestJson.Deserialize(json);
        var imported = new List<FleetDefinition>(parsed.Count);
        var existingCount = Monitor.GetFleets().Count;

        foreach (var fleet in parsed)
        {
            var id = fleet.Id;
            if (Monitor.GetFleet(id) is { IsReadOnly: true })
                id = "fleet:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8];

            var colourKey = string.IsNullOrWhiteSpace(fleet.ColourKey)
                ? FleetColourCycle[(existingCount + imported.Count) % FleetColourCycle.Length].ToString()
                : fleet.ColourKey;

            var normalized = new FleetDefinition
            {
                Id = id,
                Name = fleet.Name,
                ShortLabel = fleet.ShortLabel,
                ColourKey = colourKey,
                IsReadOnly = false,
                Vessels = fleet.Vessels,
            };
            Monitor.AddOrUpdateFleet(normalized);
            imported.Add(normalized);
        }

        if (imported.Count > 0)
        {
            SyncBindingsFromFleets();
            SaveSettingsNow();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return imported;
    }

    /// <summary>Exports one fleet or all fleets to a JSON manifest string.</summary>
    /// <param name="fleetId">Specific fleet id to export, or <see langword="null"/> for all fleets.</param>
    public string ExportJson(string? fleetId = null)
    {
        IReadOnlyList<FleetDefinition> fleets = fleetId is not null
            ? [Monitor.GetFleet(fleetId) ?? throw new KeyNotFoundException($"Fleet '{fleetId}' does not exist.")]
            : Monitor.GetFleets();
        return FleetManifestJson.Serialize(fleets);
    }

    /// <summary>Imports a fleet vessel table from RFC-4180 CSV text.</summary>
    /// <param name="csv">The CSV text.</param>
    /// <param name="fleetName">Display name for the imported fleet.</param>
    /// <param name="fleetId">Optional fleet id; generates a new id when omitted.</param>
    /// <param name="colour">Optional colour; defaults to the next colour in rotation.</param>
    public FleetDefinition ImportCsv(string csv, string fleetName, string? fleetId = null, VesselMarkColour? colour = null)
    {
        ArgumentNullException.ThrowIfNull(csv);
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetName);

        var id = string.IsNullOrWhiteSpace(fleetId)
            ? "fleet:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8]
            : fleetId.Trim();
        var existing = Monitor.GetFleet(id);
        if (existing is { IsReadOnly: true })
            EnsureEditable(existing);
        var parsed = FleetCsv.Deserialize(csv, id, fleetName.Trim());
        var chosenColour = colour
            ?? (existing is not null ? ColourOf(existing) : FleetColourCycle[Monitor.GetFleets().Count % FleetColourCycle.Length]);

        var normalized = new FleetDefinition
        {
            Id = parsed.Id,
            Name = parsed.Name,
            ShortLabel = existing?.ShortLabel,
            ColourKey = chosenColour.ToString(),
            IsReadOnly = existing?.IsReadOnly ?? false,
            Vessels = parsed.Vessels,
        };

        Monitor.AddOrUpdateFleet(normalized);
        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return normalized;
    }

    /// <summary>Exports a single fleet to RFC-4180 CSV text.</summary>
    /// <param name="fleetId">The fleet identifier.</param>
    public string ExportCsv(string fleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        var fleet = Monitor.GetFleet(fleetId)
            ?? throw new KeyNotFoundException($"Fleet '{fleetId}' does not exist.");
        return FleetCsv.Serialize(fleet);
    }

    /// <summary>Returns sync ownership and staleness metadata for <paramref name="fleetId"/>, or <see langword="null"/> for user-created fleets.</summary>
    /// <param name="fleetId">The fleet identifier.</param>
    public FleetSyncMetadata? GetProviderInfo(string fleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        lock (_gate)
            return _providerMetadata.GetValueOrDefault(fleetId);
    }

    /// <summary>Returns all fleets currently owned by <paramref name="providerId"/>.</summary>
    /// <param name="providerId">The fleet provider source identifier.</param>
    public IReadOnlyList<FleetDefinition> GetProviderFleets(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        HashSet<string> ownedIds;
        lock (_gate)
        {
            ownedIds = _providerMetadata
                .Where(p => string.Equals(p.Value.ProviderId, providerId, StringComparison.Ordinal))
                .Select(p => p.Key)
                .ToHashSet(StringComparer.Ordinal);
        }

        if (ownedIds.Count == 0)
            return [];

        return [.. Monitor.GetFleets().Where(f => ownedIds.Contains(f.Id))];
    }

    /// <summary>Returns a defensive copy of the persisted fleet provider source configurations.</summary>
    public IReadOnlyList<SavedFleetSource> GetSavedSources()
    {
        lock (_gate)
            return [.. _savedSources.Select(CloneSource)];
    }

    /// <summary>Persists the configured fleet provider sources alongside fleets and last-known fixes.</summary>
    /// <param name="sources">The fleet provider sources to save.</param>
    public void SaveSources(IReadOnlyList<SavedFleetSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        lock (_gate)
            _savedSources = [.. sources.Select(CloneSource)];

        SaveSettingsNow();
    }

    /// <summary>
    /// Atomically adds, updates, and removes read-only fleets belonging exclusively to
    /// <paramref name="providerId"/>. User-created fleets and fleets owned by other
    /// providers are never modified.
    /// </summary>
    /// <param name="providerId">Stable identifier of the owning fleet provider source.</param>
    /// <param name="providerName">Human-readable name of the provider, if known.</param>
    /// <param name="fleets">The authoritative list of fleets currently published by the provider.</param>
    /// <param name="syncedAt">UTC timestamp when this snapshot was synced.</param>
    /// <returns>The normalized read-only fleets stored for this provider.</returns>
    public IReadOnlyList<FleetDefinition> SyncProviderFleets(
        string providerId,
        string? providerName,
        IReadOnlyList<FleetDefinition> fleets,
        DateTimeOffset syncedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentNullException.ThrowIfNull(fleets);

        var normalizedProviderId = providerId.Trim();
        var normalizedProviderName = string.IsNullOrWhiteSpace(providerName) ? null : providerName.Trim();
        var incomingIds = new HashSet<string>(StringComparer.Ordinal);
        var synced = new List<FleetDefinition>(fleets.Count);

        lock (_gate)
        {
            var previousOwned = _providerMetadata
                .Where(p => string.Equals(p.Value.ProviderId, normalizedProviderId, StringComparison.Ordinal))
                .Select(p => p.Key)
                .ToList();

            var colourBase = Monitor.GetFleets().Count;
            foreach (var rawFleet in fleets)
            {
                if (rawFleet is null || string.IsNullOrWhiteSpace(rawFleet.Id) || string.IsNullOrWhiteSpace(rawFleet.Name))
                    continue;

                var scopedId = ScopeProviderFleetId(normalizedProviderId, rawFleet.Id);
                if (!incomingIds.Add(scopedId))
                    continue;

                var existing = Monitor.GetFleet(scopedId);
                var colourKey = !string.IsNullOrWhiteSpace(rawFleet.ColourKey)
                    ? rawFleet.ColourKey
                    : existing is not null
                        ? existing.ColourKey
                        : FleetColourCycle[(colourBase + synced.Count) % FleetColourCycle.Length].ToString();

                var normalized = new FleetDefinition
                {
                    Id = scopedId,
                    Name = rawFleet.Name.Trim(),
                    ShortLabel = string.IsNullOrWhiteSpace(rawFleet.ShortLabel) ? null : rawFleet.ShortLabel.Trim(),
                    ColourKey = colourKey,
                    IsReadOnly = true,
                    Vessels = rawFleet.Vessels,
                };

                Monitor.AddOrUpdateFleet(normalized);
                _providerMetadata[scopedId] = new FleetSyncMetadata(
                    normalizedProviderId,
                    normalizedProviderName,
                    syncedAt,
                    IsStale: false);
                synced.Add(normalized);
            }

            foreach (var oldId in previousOwned)
            {
                if (incomingIds.Contains(oldId))
                    continue;

                Monitor.RemoveFleet(oldId);
                _providerMetadata.Remove(oldId);

                if (string.Equals(_activeScopeFleetId, oldId, StringComparison.Ordinal))
                    _activeScopeFleetId = null;
            }

            if (string.Equals(_activeScopeFleetId, AllFleetsScopeId, StringComparison.Ordinal) && !HasFleets)
                _activeScopeFleetId = null;
        }

        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return synced;
    }

    /// <summary>
    /// Marks all cached fleets owned by <paramref name="providerId"/> as stale while keeping
    /// them (and their last-known positions and voyages) intact for offline continuity.
    /// </summary>
    /// <param name="providerId">The fleet provider source identifier.</param>
    /// <returns><see langword="true"/> if at least one fleet transitioned from fresh to stale.</returns>
    public bool MarkProviderStale(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        var normalizedProviderId = providerId.Trim();
        var changed = false;

        lock (_gate)
        {
            foreach (var (fleetId, meta) in _providerMetadata.ToArray())
            {
                if (string.Equals(meta.ProviderId, normalizedProviderId, StringComparison.Ordinal) && !meta.IsStale)
                {
                    _providerMetadata[fleetId] = meta with { IsStale = true };
                    changed = true;
                }
            }
        }

        if (!changed)
            return false;

        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Permanently removes all fleets owned by <paramref name="providerId"/>. Called only when
    /// the user explicitly deletes a configured fleet source.
    /// </summary>
    /// <param name="providerId">The fleet provider source identifier.</param>
    /// <returns>The number of fleets removed.</returns>
    public int RemoveProviderFleets(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        var normalizedProviderId = providerId.Trim();
        var removed = 0;

        lock (_gate)
        {
            var ownedIds = _providerMetadata
                .Where(p => string.Equals(p.Value.ProviderId, normalizedProviderId, StringComparison.Ordinal))
                .Select(p => p.Key)
                .ToArray();

            foreach (var fleetId in ownedIds)
            {
                if (Monitor.RemoveFleet(fleetId))
                    removed++;
                _providerMetadata.Remove(fleetId);

                if (string.Equals(_activeScopeFleetId, fleetId, StringComparison.Ordinal))
                    _activeScopeFleetId = null;
            }

            if (string.Equals(_activeScopeFleetId, AllFleetsScopeId, StringComparison.Ordinal) && !HasFleets)
                _activeScopeFleetId = null;
        }

        if (removed == 0)
            return 0;

        SyncBindingsFromFleets();
        SaveSettingsNow();
        Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    /// <summary>Returns every fleet containing the vessel currently bound to <paramref name="mmsi"/>.</summary>
    /// <param name="mmsi">The AIS MMSI.</param>
    public IReadOnlyList<FleetDefinition> GetFleetMemberships(uint mmsi)
    {
        var fleets = Monitor.GetFleets();
        if (fleets.Count == 0)
            return [];

        List<FleetDefinition>? matches = null;
        lock (_gate)
        {
            foreach (var fleet in fleets)
            {
                foreach (var vessel in fleet.Vessels)
                {
                    if (EffectiveMmsiLocked(vessel) == mmsi)
                    {
                        (matches ??= []).Add(fleet);
                        break;
                    }
                }
            }
        }

        return matches ?? (IReadOnlyList<FleetDefinition>)[];
    }

    /// <summary>Returns every fleet containing <paramref name="key"/>.</summary>
    /// <param name="key">The durable vessel key.</param>
    public IReadOnlyList<FleetDefinition> GetFleetMemberships(VesselKey key)
    {
        var fleets = Monitor.GetFleets();
        if (fleets.Count == 0)
            return [];

        List<FleetDefinition>? matches = null;
        foreach (var fleet in fleets)
        {
            if (fleet.Vessels.Any(v => v.Key == key))
                (matches ??= []).Add(fleet);
        }

        return matches ?? (IReadOnlyList<FleetDefinition>)[];
    }

    /// <summary>Finds the first saved <see cref="VesselProfile"/> matching <paramref name="mmsi"/>.</summary>
    /// <param name="mmsi">The AIS MMSI.</param>
    public VesselProfile? FindProfile(uint mmsi)
    {
        lock (_gate)
        {
            foreach (var fleet in Monitor.GetFleets())
            {
                foreach (var vessel in fleet.Vessels)
                {
                    if (EffectiveMmsiLocked(vessel) == mmsi)
                        return vessel;
                }
            }
        }

        return null;
    }

    /// <summary>Finds the first saved <see cref="VesselProfile"/> matching <paramref name="key"/>.</summary>
    /// <param name="key">The durable vessel key.</param>
    public VesselProfile? FindProfile(VesselKey key)
    {
        foreach (var fleet in Monitor.GetFleets())
        {
            foreach (var vessel in fleet.Vessels)
            {
                if (vessel.Key == key)
                    return vessel;
            }
        }

        return null;
    }

    /// <summary>Returns all currently bound MMSIs across all managed fleets.</summary>
    public IReadOnlySet<uint> GetAllBoundMmsis()
    {
        var result = new HashSet<uint>();
        lock (_gate)
        {
            foreach (var fleet in Monitor.GetFleets())
            {
                foreach (var vessel in fleet.Vessels)
                {
                    if (EffectiveMmsiLocked(vessel) is { } mmsi)
                        result.Add(mmsi);
                }
            }
        }

        return result;
    }

    /// <summary>Returns bound MMSIs for the active fleet scope, or empty when in All traffic mode.</summary>
    public IReadOnlySet<uint> GetActiveScopeBoundMmsis()
    {
        var scope = ActiveScopeFleetId;
        if (scope is null)
            return new HashSet<uint>();
        if (string.Equals(scope, AllFleetsScopeId, StringComparison.Ordinal))
            return GetAllBoundMmsis();

        var fleet = Monitor.GetFleet(scope);
        if (fleet is null)
            return new HashSet<uint>();

        var result = new HashSet<uint>();
        lock (_gate)
        {
            foreach (var vessel in fleet.Vessels)
            {
                if (EffectiveMmsiLocked(vessel) is { } mmsi)
                    result.Add(mmsi);
            }
        }

        return result;
    }

    /// <summary>Returns the <c>ais:&lt;mmsi&gt;</c> feature ids for the active fleet scope.</summary>
    public IReadOnlySet<string> GetActiveTrackFeatureIds()
    {
        var mmsis = GetActiveScopeBoundMmsis();
        if (mmsis.Count == 0)
            return new HashSet<string>(StringComparer.Ordinal);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mmsi in mmsis)
            ids.Add(TargetId.ForMmsi(mmsi).Value);
        return ids;
    }

    /// <summary>
    /// Extracts AIS Type 5 / Type 24 static metadata from live dynamic features
    /// and feeds changed records into <see cref="Monitor"/> for IMO auto-binding,
    /// reflag detection, and draught discrepancy checks.
    /// </summary>
    /// <param name="features">The current AIS dynamic features.</param>
    public void IngestStaticFromFeatures(IReadOnlyList<DynamicFeature> features)
    {
        ArgumentNullException.ThrowIfNull(features);
        var now = Time.GetUtcNow();

        foreach (var feature in features)
        {
            if (!feature.Attributes.TryGetValue(AisTargetAttributes.Mmsi, out var mmsiObj)
                || mmsiObj is not uint mmsi
                || mmsi == 0)
            {
                continue;
            }

            var imo = ParseImo(feature.Attributes);
            var name = ReadText(feature.Attributes, "vesselName");
            var callSign = ReadText(feature.Attributes, "callSign");
            var destination = ReadText(feature.Attributes, "destination");
            var draught = feature.Attributes.TryGetValue(AisTargetAttributes.DraughtMetres, out var draughtObj)
                && draughtObj is double d
                && double.IsFinite(d)
                && d > 0.0
                    ? d
                    : (double?)null;
            var shipType = feature.Attributes.TryGetValue(AisTargetAttributes.ShipType, out var typeObj)
                && typeObj is int st
                    ? st
                    : (int?)null;

            if (imo is null && name is null && callSign is null && destination is null && draught is null && shipType is null)
                continue;

            var signature = new StaticSignature(imo, name, callSign, draught, destination, shipType);
            lock (_gate)
            {
                if (_staticSignatures.TryGetValue(mmsi, out var previous) && previous == signature)
                    continue;
                _staticSignatures[mmsi] = signature;
            }

            var observedAt = feature.LastUpdated > DateTimeOffset.MinValue ? feature.LastUpdated : now;
            Monitor.IngestStaticMetadata(new VesselStaticMetadata
            {
                Mmsi = mmsi,
                Imo = imo,
                Name = name,
                CallSign = callSign,
                Draught = draught is { } metres ? Quantities.Depth.FromMetres(metres) : null,
                Destination = destination,
                ShipType = shipType,
                ObservedAt = observedAt,
            });
        }
    }

    /// <summary>Updates persisted last-known fixes for all tracked fleet vessels.</summary>
    /// <param name="tracker">The live target tracker.</param>
    /// <param name="now">The current UTC time.</param>
    public void SyncLastKnown(TargetTracker tracker, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        if (!HasFleets)
            return;
        _ = Monitor.Evaluate(tracker, now);
    }

    /// <summary>Records a last-known kinematic fix directly in the persisted store.</summary>
    /// <param name="state">The last-known state to record.</param>
    public void RecordLastKnown(VesselLastKnownState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _lastKnownStore.Set(state);
    }

    /// <summary>Evaluates every registered fleet against <paramref name="tracker"/> (or stored last-known fixes when <see langword="null"/>).</summary>
    /// <param name="tracker">The live target tracker, or <see langword="null"/> when unavailable.</param>
    /// <param name="now">The evaluation timestamp.</param>
    public IReadOnlyList<FleetSnapshot> GetSnapshots(TargetTracker? tracker, DateTimeOffset now) =>
        Monitor.Evaluate(tracker ?? _emptyTracker, now);

    /// <summary>Evaluates only the fleet(s) in <see cref="ActiveScopeFleetId"/>.</summary>
    /// <param name="tracker">The live target tracker, or <see langword="null"/> when unavailable.</param>
    /// <param name="now">The evaluation timestamp.</param>
    public IReadOnlyList<FleetSnapshot> GetActiveSnapshots(TargetTracker? tracker, DateTimeOffset now)
    {
        var scope = ActiveScopeFleetId;
        if (scope is null)
            return [];
        var effectiveTracker = tracker ?? _emptyTracker;
        if (string.Equals(scope, AllFleetsScopeId, StringComparison.Ordinal))
            return Monitor.Evaluate(effectiveTracker, now);
        return Monitor.EvaluateFleet(scope, effectiveTracker, now) is { } snap ? [snap] : [];
    }

    /// <summary>
    /// The MMSI a fleet vessel is heard on: the one AIS last bound it to, else
    /// its configured one, or <see langword="null"/> when it isn't a fleet
    /// vessel or has none yet.
    /// </summary>
    /// <param name="key">The vessel.</param>
    public uint? BoundMmsiOf(VesselKey key)
    {
        lock (_gate)
        {
            if (_boundMmsiByKey.TryGetValue(key, out var bound))
                return bound;
        }

        return FindProfile(key) is { } profile ? profile.BoundMmsi ?? profile.Key.Mmsi : null;
    }

    /// <summary>Immediately writes any pending debounced last-known fixes to settings.</summary>
    public void Flush() => _lastKnownSaver.Flush();

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        Monitor.VesselBindingChanged -= OnMonitorVesselBindingChanged;
        _lastKnownSaver.Dispose();
    }

    private void OnMonitorVesselBindingChanged(object? sender, VesselBindingChangedEventArgs e)
    {
        lock (_gate)
            _boundMmsiByKey[e.VesselKey] = e.NewMmsi;

        _lastKnownSaver.RequestSave();
        VesselBindingChanged?.Invoke(this, e);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void LoadFromSettings(FleetSettings saved)
    {
        foreach (var lk in saved.LastKnown)
        {
            if (!VesselKey.TryParse(lk.Key, out var key))
                continue;
            if (!double.IsFinite(lk.Latitude) || lk.Latitude is < -90 or > 90
                || !double.IsFinite(lk.Longitude) || lk.Longitude is < -180 or > 180)
            {
                continue;
            }

            _lastKnownStore.Seed(new VesselLastKnownState
            {
                Key = key,
                BoundMmsi = lk.BoundMmsi is > 0 ? lk.BoundMmsi : null,
                Position = new GeoPosition(lk.Latitude, lk.Longitude),
                ObservedAt = lk.ObservedAt,
                CourseOverGround = lk.CogDegrees is { } cog && double.IsFinite(cog) ? Angle.FromDegrees(cog) : null,
                Heading = lk.HeadingDegrees is { } hdg && double.IsFinite(hdg) ? Angle.FromDegrees(hdg) : null,
                SpeedOverGround = lk.SogKnots is { } sog && double.IsFinite(sog) && sog >= 0 ? Speed.FromKnots(sog) : null,
                SourceId = lk.SourceId,
            });
        }

        lock (_gate)
            _savedSources = [.. (saved.Sources ?? []).Select(CloneSource)];

        foreach (var dto in saved.Fleets)
        {
            if (string.IsNullOrWhiteSpace(dto.Id) || string.IsNullOrWhiteSpace(dto.Name))
                continue;

            var vessels = new List<VesselProfile>(dto.Vessels.Count);
            foreach (var v in dto.Vessels)
            {
                if (FromSavedVessel(v) is { } profile)
                    vessels.Add(profile);
            }

            var isProviderOwned = !string.IsNullOrWhiteSpace(dto.ProviderId);
            Monitor.AddOrUpdateFleet(new FleetDefinition
            {
                Id = dto.Id,
                Name = dto.Name,
                ShortLabel = dto.ShortLabel,
                ColourKey = dto.Colour.ToString(),
                IsReadOnly = isProviderOwned || dto.IsReadOnly,
                Vessels = vessels,
            });

            if (isProviderOwned)
            {
                // Restored provider-owned fleets begin stale until their provider reconnects and syncs.
                lock (_gate)
                {
                    _providerMetadata[dto.Id] = new FleetSyncMetadata(
                        dto.ProviderId!.Trim(),
                        string.IsNullOrWhiteSpace(dto.ProviderName) ? null : dto.ProviderName.Trim(),
                        dto.LastSyncedAt,
                        IsStale: true);
                }
            }
        }

        SyncBindingsFromFleets();
    }

    private void SyncBindingsFromFleets()
    {
        lock (_gate)
        {
            var activeKeys = new HashSet<VesselKey>();
            foreach (var fleet in Monitor.GetFleets())
            {
                foreach (var vessel in fleet.Vessels)
                {
                    activeKeys.Add(vessel.Key);
                    var configured = vessel.BoundMmsi ?? vessel.Key.Mmsi;
                    if (configured is { } mmsi && !_boundMmsiByKey.ContainsKey(vessel.Key))
                    {
                        _boundMmsiByKey[vessel.Key] = mmsi;
                    }
                    else if (configured is { } explicitMmsi
                        && _boundMmsiByKey.TryGetValue(vessel.Key, out var existing)
                        && existing != explicitMmsi)
                    {
                        _boundMmsiByKey[vessel.Key] = explicitMmsi;
                    }
                }
            }

            foreach (var stale in _boundMmsiByKey.Keys.Where(k => !activeKeys.Contains(k)).ToArray())
                _boundMmsiByKey.Remove(stale);
        }
    }

    private uint? EffectiveMmsiLocked(VesselProfile vessel) =>
        _boundMmsiByKey.TryGetValue(vessel.Key, out var bound)
            ? bound
            : vessel.BoundMmsi ?? vessel.Key.Mmsi;

    private void SaveSettingsNow()
    {
        var fleets = Monitor.GetFleets();
        var savedFleets = new List<SavedFleet>(fleets.Count);
        List<SavedFleetSource> savedSources;
        lock (_gate)
        {
            savedSources = [.. _savedSources.Select(CloneSource)];
            foreach (var fleet in fleets)
            {
                var vessels = new List<SavedFleetVessel>(fleet.Vessels.Count);
                foreach (var vessel in fleet.Vessels)
                {
                    vessels.Add(new SavedFleetVessel
                    {
                        Key = vessel.Key.Value,
                        Imo = vessel.Imo?.Value,
                        BoundMmsi = EffectiveMmsiLocked(vessel),
                        Name = vessel.Name,
                        CallSign = vessel.CallSign,
                        LengthMetres = vessel.Length?.TotalMetres,
                        BeamMetres = vessel.Beam?.TotalMetres,
                        DraftMetres = vessel.Draft?.TotalMetres,
                        SquatMetres = vessel.Squat?.TotalMetres,
                        RequiredUkcMetres = vessel.RequiredUkc?.TotalMetres,
                        AirDraftMetres = vessel.AirDraft?.TotalMetres,
                        RequiredAirGapMetres = vessel.RequiredAirGap?.TotalMetres,
                        MaxWindKnots = vessel.MaxWindSpeed?.TotalKnots,
                        MaxWaveMetres = vessel.MaxWaveHeight?.TotalMetres,
                        Notes = vessel.Notes,
                        Metadata = vessel.Metadata.Count > 0
                            ? new Dictionary<string, string>(vessel.Metadata, StringComparer.Ordinal)
                            : null,
                    });
                }

                _providerMetadata.TryGetValue(fleet.Id, out var meta);
                savedFleets.Add(new SavedFleet
                {
                    Id = fleet.Id,
                    Name = fleet.Name,
                    ShortLabel = fleet.ShortLabel,
                    Colour = ColourOf(fleet),
                    IsReadOnly = fleet.IsReadOnly,
                    ProviderId = meta?.ProviderId,
                    ProviderName = meta?.ProviderName,
                    LastSyncedAt = meta?.LastSyncedAt,
                    IsStale = meta?.IsStale ?? false,
                    Vessels = vessels,
                });
            }
        }

        var savedLastKnown = _lastKnownStore.GetAll()
            .Select(lk => new SavedVesselLastKnown
            {
                Key = lk.Key.Value,
                BoundMmsi = lk.BoundMmsi,
                Latitude = lk.Position.Latitude,
                Longitude = lk.Position.Longitude,
                ObservedAt = lk.ObservedAt,
                CogDegrees = lk.CourseOverGround?.TotalDegrees,
                HeadingDegrees = lk.Heading?.TotalDegrees,
                SogKnots = lk.SpeedOverGround?.TotalKnots,
                SourceId = lk.SourceId,
            })
            .ToList();

        _persist(new FleetSettings
        {
            Fleets = savedFleets,
            LastKnown = savedLastKnown,
            Sources = savedSources,
        });
    }

    private static VesselProfile? FromSavedVessel(SavedFleetVessel dto)
    {
        ImoNumber? imo = null;
        if (dto.Imo is { } rawImo && ImoNumber.TryCreate(rawImo, out var parsedImo))
            imo = parsedImo;

        var mmsi = dto.BoundMmsi is > 0 ? dto.BoundMmsi : null;

        VesselKey key;
        if (VesselKey.TryParse(dto.Key, out var parsedKey))
        {
            key = parsedKey;
            imo ??= parsedKey.Imo;
        }
        else if (imo is not null || mmsi is not null)
        {
            key = VesselKey.FromIdentity(imo, mmsi);
        }
        else
        {
            return null;
        }

        return new VesselProfile
        {
            Key = key,
            Imo = imo,
            BoundMmsi = mmsi,
            Name = dto.Name,
            CallSign = dto.CallSign,
            Length = SafeLength(dto.LengthMetres),
            Beam = SafeLength(dto.BeamMetres),
            Draft = SafeDepth(dto.DraftMetres),
            Squat = SafeDepth(dto.SquatMetres),
            RequiredUkc = SafeDepth(dto.RequiredUkcMetres),
            AirDraft = SafeLength(dto.AirDraftMetres),
            RequiredAirGap = SafeLength(dto.RequiredAirGapMetres),
            MaxWindSpeed = dto.MaxWindKnots is { } kn && double.IsFinite(kn) && kn >= 0 ? Speed.FromKnots(kn) : null,
            MaxWaveHeight = SafeLength(dto.MaxWaveMetres),
            Notes = dto.Notes,
            Metadata = dto.Metadata is not null
                ? dto.Metadata
                : new Dictionary<string, string>(StringComparer.Ordinal),
        };
    }

    private static void EnsureEditable(FleetDefinition fleet)
    {
        if (fleet.IsReadOnly)
            throw new InvalidOperationException($"Fleet '{fleet.Id}' is read-only and managed by an external provider.");
    }

    private static SavedFleetSource CloneSource(SavedFleetSource source) => new()
    {
        Id = source.Id,
        DisplayName = source.DisplayName,
        Enabled = source.Enabled,
        Kind = source.Kind,
        AddinId = source.AddinId,
        EndpointUrl = source.EndpointUrl,
        Options = source.Options is not null ? new Dictionary<string, string>(source.Options, StringComparer.Ordinal) : null,
        SecretOptionKeys = source.SecretOptionKeys is not null ? [.. source.SecretOptionKeys] : null,
    };

    private static bool IsSameVessel(VesselProfile a, VesselProfile b) =>
        a.Key == b.Key
        || (a.Imo is { } imoA && b.Imo is { } imoB && imoA == imoB)
        || (a.BoundMmsi is { } mmsiA && b.BoundMmsi is { } mmsiB && mmsiA == mmsiB && (a.Imo is null || b.Imo is null));

    private static Length? SafeLength(double? metres) =>
        metres is { } m && double.IsFinite(m) && m >= 0 ? Length.FromMetres(m) : null;

    private static Quantities.Depth? SafeDepth(double? metres) =>
        metres is { } m && double.IsFinite(m) && m >= 0 ? Quantities.Depth.FromMetres(m) : null;

    private static ImoNumber? ParseImo(IReadOnlyDictionary<string, object?> attributes)
    {
        if (!attributes.TryGetValue("imoNumber", out var raw) || raw is null)
            return null;

        return raw switch
        {
            ImoNumber imo => imo,
            int i when ImoNumber.TryCreate(i, out var parsed) => parsed,
            uint u when u <= int.MaxValue && ImoNumber.TryCreate((int)u, out var parsed) => parsed,
            long l when l is >= int.MinValue and <= int.MaxValue && ImoNumber.TryCreate((int)l, out var parsed) => parsed,
            string s when ImoNumber.TryParse(s, out var parsed) => parsed,
            _ => null,
        };
    }

    private static string? ReadText(IReadOnlyDictionary<string, object?> attributes, string key) =>
        attributes.TryGetValue(key, out var raw) && raw is string s && !string.IsNullOrWhiteSpace(s)
            ? s.Trim()
            : null;

    private readonly record struct StaticSignature(
        ImoNumber? Imo,
        string? Name,
        string? CallSign,
        double? Draught,
        string? Destination,
        int? ShipType);

    private sealed class PersistedLastKnownStore(Action onDirty) : IVesselLastKnownStore
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<VesselKey, VesselLastKnownState> _entries = [];

        public void Seed(VesselLastKnownState state)
        {
            lock (_lock)
                _entries[state.Key] = state;
        }

        public bool TryGet(VesselKey key, out VesselLastKnownState? state)
        {
            lock (_lock)
                return _entries.TryGetValue(key, out state);
        }

        public void Set(VesselLastKnownState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            var changed = false;
            lock (_lock)
            {
                if (!_entries.TryGetValue(state.Key, out var existing) || IsMeaningfulChange(existing, state))
                {
                    _entries[state.Key] = state;
                    changed = true;
                }
            }

            if (changed)
                onDirty();
        }

        public bool Remove(VesselKey key)
        {
            bool removed;
            lock (_lock)
                removed = _entries.Remove(key);
            if (removed)
                onDirty();
            return removed;
        }

        public IReadOnlyList<VesselLastKnownState> GetAll()
        {
            lock (_lock)
                return [.. _entries.Values];
        }

        private static bool IsMeaningfulChange(VesselLastKnownState previous, VesselLastKnownState next) =>
            previous.BoundMmsi != next.BoundMmsi
            || Math.Abs(previous.Position.Latitude - next.Position.Latitude) >= 1e-4
            || Math.Abs(previous.Position.Longitude - next.Position.Longitude) >= 1e-4
            || (next.ObservedAt - previous.ObservedAt) >= TimeSpan.FromSeconds(30);
    }
}
