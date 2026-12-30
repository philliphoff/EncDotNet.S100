using System.Globalization;
using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Services.Secrets;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// The user's AIS inputs, in order: keeps them in
/// <see cref="AisOverlaySettings.Inputs"/>, connects the ones that are on
/// through <see cref="AisProviderRegistry"/>, and says how each is doing.
/// </summary>
/// <remarks>
/// <para>
/// Local out-of-process add-ins are discovered and supervised by the generic
/// <see cref="AddinHostManager"/>. An add-in must be reviewed and allowed before
/// it can run, and its process is started lazily only while the AIS map layer
/// is loaded and the input is switched on.
/// </para>
/// <para>
/// Secrets go to the secret store and the settings keep references. Local
/// add-ins use their own secret scope (<c>addin.&lt;id&gt;.&lt;option&gt;</c>)
/// and cannot read secrets or arbitrary environment variables belonging to
/// other inputs or the host.
/// </para>
/// <para>Call the methods from one thread. <see cref="Changed"/> is raised on any.</para>
/// </remarks>
internal sealed class AisInputService : IInputSetHost, IAsyncDisposable, IDisposable
{
    /// <summary>The id of the aisstream.io input; there's only one.</summary>
    public const string AisStreamInputId = "aisstream.io";

    /// <summary>The id of the Open Waters input; there's only one.</summary>
    public const string OpenWatersInputId = "openwaters";

    /// <summary>The name of the aisstream.io key in <see cref="AisInputSettings.Options"/>.</summary>
    public const string ApiKeyOption = nameof(AisFeedOptions.ApiKey);

    /// <summary>The name of the Open Waters token in <see cref="AisInputSettings.Options"/>.</summary>
    public const string TokenOption = nameof(OpenWatersFeedOptions.Token);

    /// <summary>The name of an internet feed's endpoint in <see cref="AisInputSettings.Options"/>.</summary>
    public const string EndpointOption = nameof(AisFeedOptions.Endpoint);

    /// <summary>The name of an internet feed's zoom limit in <see cref="AisInputSettings.Options"/>.</summary>
    public const string SpanOption = nameof(AisFeedOptions.ActivationSpanDegrees);

    /// <summary>The options of the aisstream.io input.</summary>
    public static IReadOnlyList<SourceOptionField> AisStreamFields { get; } =
        [.. SourceOptionsForm.Fields(S100Sources.AisStream).Where(f => f.Name is ApiKeyOption or EndpointOption or SpanOption)];

    /// <summary>The options of the Open Waters input.</summary>
    public static IReadOnlyList<SourceOptionField> OpenWatersFields { get; } =
        [.. SourceOptionsForm.Fields(S100Sources.OpenWaters).Where(f => f.Name is TokenOption or EndpointOption or SpanOption)];

    private const string ReceiverIdPrefix = "nmea-ais";
    private const string SecretPrefix = "ais.input.";
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly ViewerDataPaths _paths;
    private readonly ViewerSettings _settings;
    private readonly AisProviderRegistry _registry;
    private readonly AisLayerSession _session;
    private readonly AddinHostManager _addinManager;
    private readonly bool _ownsAddinManager;
    private readonly ISecretStore? _secrets;
    private readonly CollectionLibrary? _library;
    private readonly NmeaLineHub? _nmeaHub;
    private readonly TimeProvider _time;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly Func<string, string?> _environment;
    private readonly Action<Action> _post;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Connection> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DiscoveredAddin> _addins = new(StringComparer.OrdinalIgnoreCase);
    private List<AisInputSettings> _inputs = [];
    private volatile AisInput[] _snapshot = [];
    private volatile AisProviderStatus[] _inUse = [];
    private volatile InputSet? _set;
    private InputSet? _announcedSet;
    private ITimer? _timer;
    private bool _disposed;

    /// <summary>Creates the service; <see cref="Start"/> connects the inputs.</summary>
    /// <param name="paths">Where add-ins are found.</param>
    /// <param name="settings">Where the inputs are saved.</param>
    /// <param name="registry">Where connected inputs are registered.</param>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="secrets">The secret store, or <see langword="null"/> for none.</param>
    /// <param name="library">The Library, whose AIS feed held the options of the first two inputs before they were inputs.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="loggerFactory">The loggers.</param>
    /// <param name="environment">Reads an environment variable; <see langword="null"/> for the process's.</param>
    /// <param name="addinOptions">How add-in processes are started and restarted when <paramref name="addinManager"/> is not supplied.</param>
    /// <param name="post">Runs an action on the thread that changes and saves the settings; <see langword="null"/> to run it at once.</param>
    /// <param name="addinManager">Generic local add-in host manager; when <see langword="null"/>, creates a private one.</param>
    public AisInputService(
        ViewerDataPaths paths,
        ViewerSettings settings,
        AisProviderRegistry registry,
        AisLayerSession session,
        ISecretStore? secrets = null,
        CollectionLibrary? library = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        Func<string, string?>? environment = null,
        OutOfProcAddinOptions? addinOptions = null,
        Action<Action>? post = null,
        AddinHostManager? addinManager = null,
        NmeaLineHub? nmeaHub = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(session);
        _paths = paths;
        _settings = settings;
        _registry = registry;
        _session = session;
        _secrets = secrets;
        _library = library;
        _nmeaHub = nmeaHub;
        _time = timeProvider ?? TimeProvider.System;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<AisInputService>();
        _environment = environment ?? Environment.GetEnvironmentVariable;
        _post = post ?? (static action => action());

        if (addinManager is not null)
        {
            _addinManager = addinManager;
            _ownsAddinManager = false;
        }
        else
        {
            _addinManager = new AddinHostManager(
                () => AddinsServiceCollectionExtensions.CollectSearchDirectories(_paths, _settings),
                new JsonAddinTrustStore(_paths.AddinTrustFilePath, isReadOnly: _settings.IsReadOnly, logger: _loggerFactory.CreateLogger<JsonAddinTrustStore>()),
                UnverifiedAddinVerifier.Instance,
                addinOptions ?? OutOfProcAddinOptions.Default,
                dataRootDirectory: _paths.AddinDataDirectory,
                timeProvider: _time,
                loggerFactory: _loggerFactory);
            _ownsAddinManager = true;
        }
    }

    /// <summary>The inputs, highest first, as of the last change or second.</summary>
    public IReadOnlyList<AisInput> Inputs => _snapshot;

    /// <summary>
    /// What reports or tries to: the user's inputs that are on, unless a set
    /// replaces them, then the sources of <see cref="AppliedSet"/>. Highest first.
    /// </summary>
    public IReadOnlyList<AisProviderStatus> InUse => _inUse;

    /// <summary>The input set used beside or in place of <see cref="Inputs"/>, or <see langword="null"/>.</summary>
    public InputSet? AppliedSet => _set;

    private bool IsHeld => _set is { Replaces: true };

    /// <summary>Whether AIS targets are on the map, so connected inputs and local add-ins are used.</summary>
    public bool IsLayerLoaded => _session.Current is not null;

    /// <summary>The folder where add-ins are found.</summary>
    public string AddinsDirectory => _paths.AddinsDirectory;

    /// <summary>The generic add-in host manager backing local AIS add-ins.</summary>
    public AddinHostManager AddinManager => _addinManager;

    /// <summary>Whether the <c>ENCDOTNET_AIS_NMEA_INPUT</c> variable gives a receiver its address.</summary>
    public bool HasReceiverVariable => IsVariableSet(AisFeedOptions.NmeaInputEnvironmentVariable);

    /// <summary>Whether a key an earlier version saved as plain text is still used, since there's no store to move it to.</summary>
    public bool HasEarlierKey
    {
        get
        {
            lock (_gate)
            {
                return EarlierKeyLocked() is not null;
            }
        }
    }

    /// <summary>
    /// The widest view, in degrees, whose area is sent to the inputs, or
    /// <see langword="null"/> for any: the widest limit of the internet feeds
    /// that are on, which are the only inputs with one.
    /// </summary>
    public double? WidestArea
    {
        get
        {
            lock (_gate)
            {
                if (IsHeld)
                {
                    return null;
                }

                double? widest = null;
                foreach (var input in _inputs.Where(i => i.IsOn && IsInternetFeed(i.Kind)))
                {
                    if (SpanOf(input) is not (> 0 and var span))
                    {
                        return null;
                    }

                    widest = Math.Max(widest ?? 0, span);
                }

                return widest;
            }
        }
    }

    /// <summary>Whether inputs of <paramref name="kind"/> are internet feeds, asked only for the area in view.</summary>
    /// <param name="kind">The kind.</param>
    public static bool IsInternetFeed(AisInputKind kind) => kind is AisInputKind.AisStream or AisInputKind.OpenWaters;

    /// <summary>
    /// The credit the inputs that are on ask to be shown with their targets,
    /// such as Open Waters' attribution; <see langword="null"/> when none does.
    /// </summary>
    public string? Credit => IsHeld ? null : CreditOf(_snapshot.Select(i => i.Settings));

    /// <summary>The credit <paramref name="inputs"/> ask for, when they're on.</summary>
    /// <param name="inputs">The inputs' settings.</param>
    /// <returns>Open Waters' attribution when an Open Waters input is on; otherwise <see langword="null"/>.</returns>
    public static string? CreditOf(IEnumerable<AisInputSettings> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return inputs.Any(i => i.IsOn && i.Kind == AisInputKind.OpenWaters) ? OpenWatersMessageSource.Attribution : null;
    }

    /// <summary>Raised after <see cref="Inputs"/> or <see cref="IsLayerLoaded"/> changes, on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Moves what earlier versions saved into the list, discovers add-ins (without launching them), and connects ready inputs.</summary>
    public void Start()
    {
        RefreshAddinCatalog();
        lock (_gate)
        {
            if (_timer is not null || _disposed)
            {
                return;
            }

            _timer = _time.CreateTimer(_ => Refresh(), null, RefreshInterval, RefreshInterval);
            SyncDiscoveredAddinsLocked();
            _inputs = [.. (_settings.AisOverlay?.Inputs ?? []).Where(i => !string.IsNullOrWhiteSpace(i.Id)).DistinctBy(i => i.Id)];
            var saved = _inputs.ToArray();
            if (_settings.AisOverlay?.Inputs is null)
            {
                _inputs = InputsFromEarlierSettingsLocked();
            }
            else
            {
                AddMissingLocked();
            }

            MoveEarlierKeyLocked();
            if (!saved.SequenceEqual(_inputs) && SaveLocked())
            {
                ClearEarlierLocked(keepKey: true);
            }

            ReconnectAllLocked();
        }

        _session.CurrentChanged += OnLayerChanged;
        _addinManager.Changed += OnAddinManagerChanged;
        Refresh();
    }

    /// <summary>Puts an input at <paramref name="index"/> in the list. Nothing is reconnected.</summary>
    /// <param name="id">The input.</param>
    /// <param name="index">Its new place, from 0 for the highest.</param>
    public void Move(string id, int index)
    {
        lock (_gate)
        {
            var from = IndexOfLocked(id);
            index = Math.Clamp(index, 0, _inputs.Count - 1);
            if (from < 0 || from == index)
            {
                return;
            }

            var input = _inputs[from];
            _inputs.RemoveAt(from);
            _inputs.Insert(index, input);
            SaveLocked();
        }

        ApplyOrder();
        Refresh();
    }

    /// <summary>Switches an input on or off. An unapproved local add-in cannot be switched on until reviewed and allowed.</summary>
    /// <param name="id">The input.</param>
    /// <param name="on">Whether it's used.</param>
    public void SetOn(string id, bool on)
    {
        lock (_gate)
        {
            var index = IndexOfLocked(id);
            if (index < 0 || _inputs[index].IsOn == on)
            {
                return;
            }

            if (on
                && _inputs[index].Kind == AisInputKind.Addin
                && _addins.TryGetValue(id, out var addin)
                && !addin.IsAllowed)
            {
                return;
            }

            _inputs[index] = _inputs[index] with { IsOn = on };
            SaveLocked();
            ReconnectLocked(id);
        }

        Refresh();
    }

    /// <summary>An unused id for a new input.</summary>
    /// <param name="kind">Where its messages come from; not <see cref="AisInputKind.Addin"/>, whose id is its manifest's.</param>
    public string NewId(AisInputKind kind)
    {
        lock (_gate)
        {
            switch (kind)
            {
                case AisInputKind.AisStream:
                    return AisStreamInputId;
                case AisInputKind.OpenWaters:
                    return OpenWatersInputId;
                case AisInputKind.Receiver:
                    var id = ReceiverIdPrefix;
                    for (var n = 2; IndexOfLocked(id) >= 0; n++)
                    {
                        id = string.Create(CultureInfo.InvariantCulture, $"{ReceiverIdPrefix}-{n}");
                    }

                    return id;
                default:
                    return "remote." + Guid.NewGuid().ToString("N")[..12];
            }
        }
    }

    /// <summary>
    /// Saves an input, at the end of the list when its id is new, and connects
    /// it again. A secret typed in <see cref="AisInputSettings.Options"/> goes
    /// to the secret store; one that's no longer used is deleted from it.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="fields">Its options, which say what's a secret.</param>
    /// <exception cref="SecretStoreException">A secret can't be saved; nothing has changed.</exception>
    public void Save(AisInputSettings input, IReadOnlyList<SourceOptionField> fields)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(fields);
        input = StoreSecrets(input, fields);
        lock (_gate)
        {
            if (input.Kind == AisInputKind.Addin
                && input.IsOn
                && _addins.TryGetValue(input.Id, out var addin)
                && !addin.IsAllowed)
            {
                input = input with { IsOn = false };
            }

            var index = IndexOfLocked(input.Id);
            if (index < 0)
            {
                _inputs.Add(input);
            }
            else
            {
                var old = _inputs[index];
                _inputs[index] = input;
                DeleteSecrets(old, keep: input);
                if (old.Address != input.Address && _connections.TryGetValue(input.Id, out var connection))
                {
                    connection.Manifest = null;
                }
            }

            if (SaveLocked() && input.Kind == AisInputKind.AisStream)
            {
                ClearEarlierLocked(keepKey: true);
            }

            ReconnectLocked(input.Id);
        }

        ApplyOrder();
        Refresh();
    }

    /// <summary>Removes an input and its secrets. An add-in that's still in its folder stays.</summary>
    /// <param name="id">The input.</param>
    public void Remove(string id)
    {
        lock (_gate)
        {
            var index = IndexOfLocked(id);
            if (index < 0 || !CanRemoveLocked(_inputs[index]))
            {
                return;
            }

            var input = _inputs[index];
            _inputs.RemoveAt(index);
            DeleteSecrets(input, keep: null);
            if (SaveLocked() && input.Kind == AisInputKind.AisStream)
            {
                ClearEarlierLocked(keepKey: false);
            }

            ReconnectLocked(id);
        }

        ApplyOrder();
        Refresh();
    }

    /// <summary>Connects an input again at once: Try now, or Start again for an add-in that gave up.</summary>
    /// <param name="id">The input.</param>
    public void Retry(string id)
    {
        RefreshAddinCatalog();
        lock (_gate)
        {
            if (IndexOfLocked(id) < 0)
            {
                return;
            }

            SyncDiscoveredAddinsLocked();
            ReconnectLocked(id);
        }

        Refresh();
    }

    /// <summary>
    /// Scans for new AIS add-ins and adds them to the list without starting
    /// unapproved processes. Already-allowed add-ins are switched on and start
    /// when the AIS layer is loaded.
    /// </summary>
    /// <returns>The ids of the newly discovered AIS add-ins.</returns>
    public IReadOnlyList<string> FindAddins()
    {
        HashSet<string> existingIds;
        lock (_gate)
        {
            existingIds = [.. _inputs.Select(i => i.Id)];
        }

        RefreshAddinCatalog();

        string[] added;
        lock (_gate)
        {
            SyncDiscoveredAddinsLocked();
            AddMissingAddinsLocked();
            added = [.. _inputs.Where(i => !existingIds.Contains(i.Id)).Select(i => i.Id)];
            if (added.Length > 0)
            {
                SaveLocked();
            }

            foreach (var id in added)
            {
                ReconnectLocked(id);
            }
        }

        ApplyOrder();
        Refresh();
        return added;
    }

    /// <summary>Asks a running add-in whether it accepts options.</summary>
    /// <param name="id">The add-in's input.</param>
    /// <param name="options">Its options; a typed secret, or a reference to a saved one.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns>What's wrong with them in the add-in's words; empty when it accepts them, isn't running or doesn't say.</returns>
    public async Task<IReadOnlyList<string>> ValidateAddinOptionsAsync(
        string id, IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken = default)
    {
        IAddinLease? lease;
        lock (_gate)
        {
            lease = _connections.GetValueOrDefault(id)?.Lease;
        }

        if (lease is null || !lease.Host.IsRunning)
        {
            return [];
        }

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var response = await lease.Host.ValidateConfigAsync(
                ResolveAddinConfig(lease.ManifestFile, options),
                deadline.Token).ConfigureAwait(false);
            return response.IsValid ? [] : [.. response.Errors];
        }
        catch (Exception ex) when (ex is Grpc.Core.RpcException or OperationCanceledException or InvalidOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.LogDebug(ex, "Add-in {Id} didn't check its options.", id);
            return [];
        }
    }

    /// <summary>Whether an environment variable has a value.</summary>
    /// <param name="name">The variable.</param>
    public bool IsVariableSet(string name) => EnvironmentValue(name) is not null;

    /// <summary>Completes when no input is being connected or disconnected.</summary>
    internal async Task WhenIdleAsync()
    {
        Task[] work;
        lock (_gate)
        {
            work = [.. _connections.Values.Select(c => c.Work)];
        }

        await Task.WhenAll(work).ConfigureAwait(false);
        Refresh();
    }

    /// <summary>Reads how the inputs are doing, and raises <see cref="Changed"/> when that's different.</summary>
    internal void Refresh()
    {
        var statuses = LayerStatuses();
        AisInput[] next;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            next = new AisInput[_inputs.Count];
            for (var i = 0; i < next.Length; i++)
            {
                next[i] = ReadLocked(_inputs[i], _inputs.Count - i, statuses);
            }

            AisProviderStatus[] inUse =
            [
                .. next.Where(i => i.IsOn && !IsHeld).Select(i => i.Status),
                .. (_set?.Ais ?? []).Select(s => statuses.GetValueOrDefault(InputSet.ProviderId(s.Id))).OfType<AisProviderStatus>(),
            ];
            var set = _set;
            if (next.SequenceEqual(_snapshot) && inUse.SequenceEqual(_inUse) && ReferenceEquals(set, _announcedSet))
            {
                return;
            }

            _announcedSet = set;
            _snapshot = next;
            _inUse = inUse;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    async Task IInputSetHost.HoldAsync(InputSet set)
    {
        lock (_gate)
        {
            _set = set;
            if (set.Replaces)
            {
                ReconnectAllLocked();
            }
        }

        if (set.Replaces)
        {
            await WhenIdleAsync().ConfigureAwait(false);
            _registry.ForgetVessels();
        }

        Refresh();
    }

    /// <inheritdoc />
    Task IInputSetHost.ConnectAsync(InputSet set)
    {
        for (var i = 0; i < set.Ais.Count; i++)
        {
            var source = set.Ais[i];
            _registry.RegisterProvider(new AisProviderEntry
            {
                ProviderId = InputSet.ProviderId(source.Id),
                MessageSource = source.Source,
                Priority = InputSet.Priority(i),
                AreaUse = source.AreaUse,
            });
        }

        Refresh();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    async Task IInputSetHost.ReleaseAsync(InputSet set)
    {
        foreach (var source in set.Ais)
        {
            await _registry.UnregisterProviderAsync(InputSet.ProviderId(source.Id), forget: true).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    void IInputSetHost.Resume()
    {
        lock (_gate)
        {
            var wasHeld = IsHeld;
            _set = null;
            if (wasHeld)
            {
                ReconnectAllLocked();
            }
        }

        Refresh();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Connection[] connections;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            _inputs = [];
            foreach (var id in _connections.Keys)
            {
                ReconnectLocked(id);
            }

            connections = [.. _connections.Values];
        }

        _session.CurrentChanged -= OnLayerChanged;
        _addinManager.Changed -= OnAddinManagerChanged;
        await Task.WhenAll(connections.Select(c => c.Work)).ConfigureAwait(false);

        if (_ownsAddinManager)
        {
            await _addinManager.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    // On the pool, because it's called on the UI thread at exit.
    public void Dispose() => Task.Run(async () => await DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();

    private void OnLayerChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                // Lazy add-in lifecycle: start allowed on-inputs when the AIS layer
                // enters the map, and release their leases when the layer is removed.
                foreach (var input in _inputs)
                {
                    if (input.Kind == AisInputKind.Addin && (input.IsOn || _connections.GetValueOrDefault(input.Id)?.Lease is not null))
                    {
                        ReconnectLocked(input.Id);
                    }
                }
            }
        }

        Refresh();
        // The layer coming or going changes what IsLayerLoaded says even when no input changed.
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnAddinManagerChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var current = _addinManager.GetByCapability(AddinCapabilities.AisProviderV1);
            var previousStates = _addins.ToDictionary(kv => kv.Key, kv => kv.Value.TrustState, StringComparer.OrdinalIgnoreCase);
            _addins.Clear();
            foreach (var addin in current)
            {
                _addins[addin.Id] = addin;
            }

            var addedAny = false;
            foreach (var addin in current)
            {
                if (IndexOfLocked(addin.Id) < 0)
                {
                    _inputs.Add(new AisInputSettings
                    {
                        Id = addin.Id,
                        Kind = AisInputKind.Addin,
                        IsOn = addin.IsAllowed,
                    });
                    addedAny = true;
                }
            }

            if (addedAny)
            {
                SaveLocked();
            }

            foreach (var input in _inputs)
            {
                if (input.Kind != AisInputKind.Addin)
                {
                    continue;
                }

                var had = previousStates.TryGetValue(input.Id, out var prevState);
                var nowAllowed = _addins.TryGetValue(input.Id, out var now) && now.IsAllowed;
                var hasLease = _connections.GetValueOrDefault(input.Id)?.Lease is not null;

                if (!nowAllowed && hasLease)
                {
                    // Trust revoked, denied, or files changed: tear down immediately.
                    ReconnectLocked(input.Id);
                }
                else if (nowAllowed && input.IsOn && IsLayerLoaded && !hasLease && (!had || prevState != AddinTrustState.Allowed))
                {
                    ReconnectLocked(input.Id);
                }
            }
        }

        ApplyOrder();
        Refresh();
    }

    private Dictionary<string, AisProviderStatus> LayerStatuses() =>
        _session.Current?.ProviderStatuses.ToDictionary(s => s.ProviderId, StringComparer.Ordinal) ?? [];

    private int IndexOfLocked(string id) => _inputs.FindIndex(i => string.Equals(i.Id, id, StringComparison.Ordinal));

    private void ApplyOrder()
    {
        (string Id, int Priority)[] order;
        lock (_gate)
        {
            order = [.. _inputs.Select((input, index) => (input.Id, _inputs.Count - index))];
        }

        foreach (var (id, priority) in order)
        {
            _registry.SetPriority(id, priority);
        }
    }

    private bool SaveLocked()
    {
        _settings.AisOverlay ??= new AisOverlaySettings();
        _settings.AisOverlay.Inputs = [.. _inputs];
        try
        {
            _settings.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The AIS inputs couldn't be saved; they're saved with the next change.");
            return false;
        }
    }

    // ---- Connecting ----

    /// <summary>
    /// Ends the input's connection and makes a new one when it's on. It runs
    /// after whatever the input was doing, which is cancelled.
    /// </summary>
    private void ReconnectLocked(string id)
    {
        if (!_connections.TryGetValue(id, out var connection))
        {
            connection = new Connection();
            _connections[id] = connection;
        }

        _ = connection.Cancellation.CancelAsync();
        connection.Cancellation = new CancellationTokenSource();
        var input = _inputs.FirstOrDefault(i => i.Id == id);
        connection.IsBusy = input is { IsOn: true } && !IsHeld && (input.Kind != AisInputKind.Addin || IsLayerLoaded);
        connection.Problem = null;
        connection.Work = ReconnectAsync(id, connection, connection.Work, connection.Cancellation.Token);
    }

    private void ReconnectAllLocked()
    {
        foreach (var input in _inputs)
        {
            ReconnectLocked(input.Id);
        }
    }

    private async Task ReconnectAsync(string id, Connection connection, Task previous, CancellationToken cancellationToken)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        try
        {
            await DisconnectAsync(id, connection).ConfigureAwait(false);
            AisInputSettings? input;
            int priority;
            lock (_gate)
            {
                var index = IndexOfLocked(id);
                input = index < 0 ? null : _inputs[index];
                priority = _inputs.Count - index;
            }

            if (input is { IsOn: true } && !IsHeld && !cancellationToken.IsCancellationRequested)
            {
                await ConnectAsync(input, priority, connection, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // What replaced this ends whatever it started.
        }
        catch (AddinNotTrustedException ex)
        {
            _logger.LogInformation("Blocked launch of untrusted add-in {Id} ({State}).", id, ex.TrustState);
            var state = MapTrustState(ex.TrustState);
            SetProblem(connection, cancellationToken, new Problem(state, ex.Message));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The AIS input {Id} couldn't be started.", id);
            SetProblem(connection, cancellationToken, new Problem(AisInputState.Stopped, ex.Message));
        }

        lock (_gate)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                connection.IsBusy = false;
            }
        }

        // The order may have changed while it connected.
        ApplyOrder();
        Refresh();
    }

    private void SetProblem(Connection connection, CancellationToken cancellationToken, Problem problem)
    {
        lock (_gate)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                connection.Problem = problem;
            }
        }
    }

    private async Task ConnectAsync(AisInputSettings input, int priority, Connection connection, CancellationToken cancellationToken)
    {
        var metadata = new AisSourceMetadata { DisplayName = NameOf(input, null), Kind = DynamicSourceKind.Live };
        IAisMessageSource source;
        var areaUse = AisAreaUse.Filter;
        switch (input.Kind)
        {
            case AisInputKind.Receiver:
                var receiverAddress = AddressOf(input);
                if ((_nmeaHub?.GetOrCreate(receiverAddress) ?? NmeaInput.Parse(receiverAddress, _time)) is not { } lines)
                {
                    SetProblem(connection, cancellationToken, new Problem(AisInputState.NeedsSettings, Strings.AisInput_AddressMissing));
                    return;
                }

                source = new NmeaAisMessageSource(lines, metadata.DisplayName, _time, _loggerFactory);
                areaUse = AisAreaUse.Ignore;
                break;

            case AisInputKind.AisStream:
                {
                    if (!TryEndpointOf(input, out var endpoint))
                    {
                        SetProblem(connection, cancellationToken, new Problem(AisInputState.NeedsSettings, Strings.AisInput_EndpointInvalid));
                        return;
                    }

                    // aisstream.io needs a key; another service that speaks its protocol may not.
                    var key = ResolveKey(input);
                    if (key is null && endpoint is null)
                    {
                        SetProblem(connection, cancellationToken, new Problem(AisInputState.KeyNeeded, Strings.AisInput_KeyMissing));
                        return;
                    }

                    source = new AisStreamIoMessageSource(
                        new AisStreamIoOptions { ApiKey = key, Endpoint = endpoint ?? AisStreamIoOptions.DefaultEndpoint },
                        () => new ClientWebSocketTextTransport(),
                        _loggerFactory);
                    areaUse = AisAreaUse.Required;
                    break;
                }

            case AisInputKind.OpenWaters:
                {
                    if (!TryEndpointOf(input, out var endpoint))
                    {
                        SetProblem(connection, cancellationToken, new Problem(AisInputState.NeedsSettings, Strings.AisInput_EndpointInvalid));
                        return;
                    }

                    source = new OpenWatersMessageSource(
                        new OpenWatersOptions
                        {
                            Token = ResolveOption(input, TokenOption, OpenWatersFeedOptions.TokenEnvironmentVariable),
                            Endpoint = endpoint ?? OpenWatersOptions.DefaultEndpoint,
                        },
                        () => new ClientWebSocketTextTransport(),
                        _loggerFactory);
                    areaUse = AisAreaUse.Required;
                    break;
                }

            case AisInputKind.Remote:
                if (!Uri.TryCreate(AddressOf(input), UriKind.Absolute, out var address))
                {
                    SetProblem(connection, cancellationToken, new Problem(AisInputState.NeedsSettings, Strings.AisInput_AddressMissing));
                    return;
                }

                if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
                {
                    SetProblem(connection, cancellationToken, new Problem(AisInputState.NeedsHttps, Strings.AisInput_HttpsNeeded));
                    return;
                }

                connection.Channel = AddinChannelFactory.CreateRemoteChannel(address);
                source = new GrpcAisMessageSource(connection.Channel, metadata, ResolveSecrets(input.Options), _loggerFactory);
                break;

            default:
                if (await StartAddinAsync(input, connection, cancellationToken).ConfigureAwait(false) is not { } started)
                {
                    return;
                }

                source = started;
                break;
        }

        var entry = new AisProviderEntry
        {
            ProviderId = input.Id,
            MessageSource = source,
            Priority = priority,
            AreaUse = areaUse,
        };
        cancellationToken.ThrowIfCancellationRequested();
        connection.IsRegistered = true;
        _registry.RegisterProvider(entry);
    }

    private async Task<IAisMessageSource?> StartAddinAsync(AisInputSettings input, Connection connection, CancellationToken cancellationToken)
    {
        // Lazy instantiation: never start a local add-in until AIS targets are on the map.
        if (!IsLayerLoaded)
        {
            return null;
        }

        DiscoveredAddin? discovered;
        lock (_gate)
        {
            discovered = _addins.GetValueOrDefault(input.Id);
        }

        if (discovered is null || discovered.Manifest is null)
        {
            SetProblem(connection, cancellationToken, new Problem(AisInputState.Stopped, Strings.AisInput_AddinMissing));
            return null;
        }

        if (!discovered.IsAllowed)
        {
            var state = MapTrustState(discovered.TrustState);
            SetProblem(connection, cancellationToken, new Problem(state, ProblemTextForTrustState(discovered.TrustState)));
            return null;
        }

        // Validate required static options before launching the child process.
        var staticConfig = ResolveAddinConfig(discovered.Manifest, input.Options);
        if (AddinOptionSchemaMapper.ToSourceOptionFields(discovered.Manifest)
                .FirstOrDefault(f => f.Required && string.IsNullOrWhiteSpace(staticConfig.GetValueOrDefault(f.Name))) is { } missingStatic)
        {
            SetProblem(connection, cancellationToken, new Problem(
                missingStatic.Kind == SourceOptionKind.Secret ? AisInputState.KeyNeeded : AisInputState.NeedsSettings,
                string.Format(CultureInfo.CurrentCulture, Strings.AisInput_OptionMissingFormat, missingStatic.Label)));
            return null;
        }

        var lease = await _addinManager.AcquireAsync(input.Id, AddinCapabilities.AisProviderV1, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            connection.Lease = lease;
        }

        var manifest = lease.RuntimeManifest;
        LearnManifest(input.Id, connection, manifest);

        var config = ResolveAddinConfig(lease.ManifestFile, input.Options);
        var runtimeFields = AddinOptionSchemaMapper.ToSourceOptionFields(manifest, allowManifestEnvironmentVariable: false);
        if (runtimeFields.FirstOrDefault(f => f.Required && string.IsNullOrWhiteSpace(config.GetValueOrDefault(f.Name))) is { } missing)
        {
            SetProblem(connection, cancellationToken, new Problem(
                missing.Kind == SourceOptionKind.Secret ? AisInputState.KeyNeeded : AisInputState.NeedsSettings,
                string.Format(CultureInfo.CurrentCulture, Strings.AisInput_OptionMissingFormat, missing.Label)));
            return null;
        }

        return new GrpcAisMessageSource(
            lease.Host, config, _loggerFactory, metadata: new AisSourceMetadata { DisplayName = NameOf(input, manifest), Kind = DynamicSourceKind.Live });
    }

    private async Task DisconnectAsync(string id, Connection connection)
    {
        if (connection.IsRegistered)
        {
            connection.IsRegistered = false;
            var last = LayerStatuses().GetValueOrDefault(id);
            await _registry.UnregisterProviderAsync(id, forget: false).ConfigureAwait(false);
            lock (_gate)
            {
                connection.EarlierMessages += last?.MessageCount ?? 0;
                connection.EarlierLastReceivedAt = last?.LastReceivedAt ?? connection.EarlierLastReceivedAt;
            }
        }

        IAddinLease? lease;
        lock (_gate)
        {
            connection.ConnectedSince = null;
            lease = connection.Lease;
            connection.Lease = null;
        }

        if (lease is not null)
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }

        connection.Channel?.Dispose();
        connection.Channel = null;
    }

    /// <summary>
    /// Remembers what an add-in or endpoint says about itself. That tells
    /// which options are secrets, so one saved as plain text moves to the store.
    /// </summary>
    private void LearnManifest(string id, Connection connection, AddinManifest manifest)
    {
        lock (_gate)
        {
            connection.Manifest = manifest;
        }

        var fields = AddinOptionSchemaMapper.ToSourceOptionFields(manifest, allowManifestEnvironmentVariable: false);
        if (fields.Any(f => f.Kind == SourceOptionKind.Secret))
        {
            // The settings are saved on the thread that changes them.
            _post(() => MoveSecrets(id, fields));
        }
    }

    private void MoveSecrets(string id, IReadOnlyList<SourceOptionField> fields)
    {
        lock (_gate)
        {
            var index = IndexOfLocked(id);
            if (index < 0)
            {
                return;
            }

            try
            {
                var stored = StoreSecrets(_inputs[index], fields);
                if (!ReferenceEquals(stored, _inputs[index]))
                {
                    _inputs[index] = stored;
                    SaveLocked();
                }
            }
            catch (SecretStoreException ex)
            {
                _logger.LogWarning("The options of the AIS input {Id} hold a secret that can't be moved to the secret store: {Reason}", id, ex.Message);
            }
        }
    }

    /// <summary>Asks a connected endpoint what it is, once per connection.</summary>
    private async Task ReadManifestAsync(string id, Connection connection, GrpcChannel channel, CancellationToken cancellationToken)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(AisEndpointProbe.DefaultTimeout);
            var manifest = await new AddinHost.AddinHostClient(channel)
                .GetManifestAsync(new GetManifestRequest(), cancellationToken: deadline.Token)
                .ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested)
            {
                LearnManifest(id, connection, manifest);
            }
        }
        catch (Exception ex) when (ex is Grpc.Core.RpcException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "The AIS endpoint {Id} doesn't say what it is.", id);
        }
    }

    // ---- State ----

    private AisInput ReadLocked(AisInputSettings input, int priority, Dictionary<string, AisProviderStatus> statuses)
    {
        var connection = _connections.GetValueOrDefault(input.Id);
        var addin = input.Kind == AisInputKind.Addin ? _addins.GetValueOrDefault(input.Id) : null;
        var live = connection is { IsRegistered: true } ? statuses.GetValueOrDefault(input.Id) : null;
        var hostStatus = connection?.Lease?.Host.Status;
        var link = !input.IsOn ? AisConnectionStatus.NotStarted
            : connection?.Problem is { } problem ? problem.ToConnection(hostStatus)
            : live?.Connection ?? HostConnection(hostStatus)
                ?? (connection is { IsBusy: true } ? AisConnectionStatus.Connecting : AisConnectionStatus.NotStarted);
        var state = StateOf(input, addin, connection, live, link);

        if (connection is not null)
        {
            connection.ConnectedSince = link.State == AisConnectionState.Connected ? connection.ConnectedSince ?? _time.GetUtcNow() : null;
            if (link.State == AisConnectionState.Connected
                && connection is { Channel: { } channel, Manifest: null }
                && !ReferenceEquals(connection.AskedChannel, channel))
            {
                connection.AskedChannel = channel;
                _ = ReadManifestAsync(input.Id, connection, channel, connection.Cancellation.Token);
            }
        }

        var name = NameOf(input, connection?.Manifest);
        return new AisInput
        {
            Settings = input,
            Name = name,
            State = state,
            Address = AddressOf(input),
            Manifest = connection?.Manifest,
            Addin = addin,
            ConnectedSince = connection?.ConnectedSince,
            CanRemove = CanRemoveLocked(input),
            Status = new AisProviderStatus
            {
                ProviderId = input.Id,
                DisplayName = name,
                Kind = live?.Kind ?? (input.Kind == AisInputKind.Receiver && NmeaInput.Parse(AddressOf(input), _time) is { IsLive: false }
                    ? DynamicSourceKind.Replayed
                    : DynamicSourceKind.Live),
                Priority = priority,
                IsSubscribed = live?.IsSubscribed == true,
                MessageCount = (connection?.EarlierMessages ?? 0) + (live?.MessageCount ?? 0),
                MessagesInLastMinute = live?.MessagesInLastMinute ?? 0,
                LastReceivedAt = live?.LastReceivedAt ?? connection?.EarlierLastReceivedAt,
                Connection = link,
            },
        };
    }

    private AisInputState StateOf(
        AisInputSettings input,
        DiscoveredAddin? addin,
        Connection? connection,
        AisProviderStatus? live,
        AisConnectionStatus link)
    {
        // Surface unapproved/changed/blocked trust states for local add-ins immediately,
        // even when switched off, so the user sees "New add-in · not run yet" with Review….
        if (input.Kind == AisInputKind.Addin && addin is not null && !addin.IsAllowed)
        {
            return MapTrustState(addin.TrustState);
        }

        if (!input.IsOn)
        {
            return AisInputState.Off;
        }

        if (IsHeld)
        {
            return AisInputState.Held;
        }

        if (connection?.Problem is { } problem)
        {
            return problem.State;
        }

        if (link.IsAuthenticationFailure)
        {
            return AisInputState.KeyNeeded;
        }

        if (input.Kind == AisInputKind.Addin && !IsLayerLoaded)
        {
            return AisInputState.NotOnMap;
        }

        return link.State switch
        {
            AisConnectionState.Connected when live is null => IsLayerLoaded ? AisInputState.Connecting : AisInputState.NotOnMap,
            AisConnectionState.Connected => live.MessagesInLastMinute > 0 ? AisInputState.Receiving : AisInputState.Quiet,
            AisConnectionState.Connecting => link.Error is null ? AisInputState.Connecting : AisInputState.Retrying,
            AisConnectionState.WaitingToRetry => AisInputState.Retrying,
            AisConnectionState.Restarting => AisInputState.Restarting,
            AisConnectionState.Stopped => AisInputState.Stopped,
            _ => !IsLayerLoaded ? AisInputState.NotOnMap
                : IsInternetFeed(input.Kind) ? AisInputState.WaitingForZoom
                : AisInputState.Connecting,
        };
    }

    private static AisInputState MapTrustState(AddinTrustState trustState) => trustState switch
    {
        AddinTrustState.PendingReview => AisInputState.NeedsReview,
        AddinTrustState.Changed => AisInputState.Changed,
        AddinTrustState.Denied => AisInputState.Blocked,
        _ => AisInputState.Stopped,
    };

    private static string ProblemTextForTrustState(AddinTrustState trustState) => trustState switch
    {
        AddinTrustState.PendingReview => Strings.AisInputs_Problem_NeedsReview,
        AddinTrustState.Changed => Strings.AisInputs_Problem_Changed,
        AddinTrustState.Denied => Strings.AisInputs_Problem_Blocked,
        _ => Strings.AisInput_AddinMissing,
    };

    private static AisConnectionStatus? HostConnection(OutOfProcAddinStatus? status) => status?.State switch
    {
        null => null,
        OutOfProcAddinState.Running => AisConnectionStatus.Connected,
        OutOfProcAddinState.Starting => AisConnectionStatus.Connecting,
        OutOfProcAddinState.Restarting => new AisConnectionStatus
        {
            State = AisConnectionState.Restarting,
            RestartAttempt = status.RestartAttempt,
            MaxRestartAttempts = status.MaxRestartAttempts,
            Error = status.Error,
        },
        _ => new AisConnectionStatus
        {
            State = AisConnectionState.Stopped,
            RestartAttempt = status.RestartAttempt,
            MaxRestartAttempts = status.MaxRestartAttempts,
            Error = status.Error,
        },
    };

    private bool CanRemoveLocked(AisInputSettings input) => input.Kind != AisInputKind.Addin || !_addins.ContainsKey(input.Id);

    private string? AddressOf(AisInputSettings input) =>
        !string.IsNullOrWhiteSpace(input.Address) ? input.Address.Trim()
        : input.Kind == AisInputKind.Receiver && EnvironmentValue(AisFeedOptions.NmeaInputEnvironmentVariable) is { } variable ? variable
        : null;

    private string NameOf(AisInputSettings input, AddinManifest? manifest)
    {
        if (!string.IsNullOrWhiteSpace(input.Name))
        {
            return input.Name.Trim();
        }

        switch (input.Kind)
        {
            case AisInputKind.Receiver:
                return Strings.AisInput_ReceiverName;
            case AisInputKind.AisStream:
                // Another service that speaks aisstream.io's protocol goes by its host.
                return TryEndpointOf(input, out var endpoint) && endpoint is not null
                    && !endpoint.Host.Equals(AisStreamIoOptions.DefaultEndpoint.Host, StringComparison.OrdinalIgnoreCase)
                    ? endpoint.Host
                    : Strings.AisInput_AisStreamName;
            case AisInputKind.OpenWaters:
                return Strings.AisInput_OpenWatersName;
            case AisInputKind.Remote:
                return Uri.TryCreate(input.Address, UriKind.Absolute, out var address) ? address.Host : input.Id;
            default:
                if (!string.IsNullOrWhiteSpace(manifest?.DisplayName))
                {
                    return manifest.DisplayName;
                }

                lock (_gate)
                {
                    return _addins.GetValueOrDefault(input.Id)?.DisplayName is { } name && !string.IsNullOrWhiteSpace(name) ? name : input.Id;
                }
        }
    }

    /// <summary>The widest view an internet feed is used in, in degrees; 0 or less for any.</summary>
    internal static double SpanOf(AisInputSettings input) =>
        double.TryParse(input.Options?.GetValueOrDefault(SpanOption), NumberStyles.Float, CultureInfo.InvariantCulture, out var span) && double.IsFinite(span)
            ? span
            : DefaultSpanOf(input.Kind);

    /// <summary>
    /// The widest view an internet feed of <paramref name="kind"/> is used in
    /// unless its settings say otherwise, in degrees.
    /// </summary>
    /// <param name="kind">The kind.</param>
    internal static double DefaultSpanOf(AisInputKind kind) => kind == AisInputKind.OpenWaters
        ? OpenWatersFeedOptions.DefaultActivationSpanDegrees
        : AisFeedOptions.DefaultActivationSpanDegrees;

    /// <summary>
    /// The endpoint an internet feed's settings give: <see langword="true"/>
    /// with <see langword="null"/> when there's none, <see langword="false"/>
    /// when it isn't a <c>ws://</c> or <c>wss://</c> address.
    /// </summary>
    private static bool TryEndpointOf(AisInputSettings input, out Uri? endpoint)
    {
        endpoint = null;
        var text = input.Options?.GetValueOrDefault(EndpointOption);
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!AisFeedOptions.TryParseEndpoint(text, out var uri))
        {
            return false;
        }

        endpoint = uri;
        return true;
    }

    // ---- Options and secrets ----

    private string? EnvironmentValue(string name) =>
        _environment(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private string? ReadSecret(string reference) =>
        SecretReference.NameOf(reference) is { } name && _secrets?.Read(name) is { } secret && !string.IsNullOrWhiteSpace(secret) ? secret : null;

    private string? ResolveKey(AisInputSettings input)
    {
        if (EnvironmentValue(AisFeedOptions.KeyEnvironmentVariable) is { } variable)
        {
            return variable;
        }

        var saved = input.Options?.GetValueOrDefault(ApiKeyOption);
        if (string.IsNullOrWhiteSpace(saved))
        {
            lock (_gate)
            {
                saved = EarlierKeyLocked();
            }
        }

        return string.IsNullOrWhiteSpace(saved) ? null : SecretReference.IsReference(saved) ? ReadSecret(saved) : saved;
    }

    /// <summary>An option's value: the environment variable's, ahead of the saved one, whose reference is resolved.</summary>
    private string? ResolveOption(AisInputSettings input, string option, string environmentVariable)
    {
        if (EnvironmentValue(environmentVariable) is { } variable)
        {
            return variable;
        }

        var saved = input.Options?.GetValueOrDefault(option);
        return string.IsNullOrWhiteSpace(saved) ? null : SecretReference.IsReference(saved) ? ReadSecret(saved) : saved.Trim();
    }

    /// <summary>The options with references replaced by their secrets; one whose secret is gone is left out.</summary>
    private Dictionary<string, string> ResolveSecrets(IReadOnlyDictionary<string, string>? options)
    {
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in options ?? new Dictionary<string, string>())
        {
            if ((SecretReference.IsReference(value) ? ReadSecret(value) : value) is { } text)
            {
                resolved[name] = text;
            }
        }

        return resolved;
    }

    /// <summary>
    /// Resolves configuration for a local add-in with strict per-add-in secret
    /// scoping and host-scoped environment variables only.
    /// </summary>
    private Dictionary<string, string> ResolveAddinConfig(AddinManifestFile manifestFile, IReadOnlyDictionary<string, string>? options)
    {
        var legacyPrefix = $"{SecretPrefix}{manifestFile.Id}.";
        return AddinSecretScope.ResolveConfig(
            manifestFile,
            options,
            readSecret: name => _secrets?.Read(name),
            readEnvironment: EnvironmentValue,
            allowLegacySecretName: name => name.StartsWith(legacyPrefix, StringComparison.Ordinal) && name.Length > legacyPrefix.Length);
    }

    private static string SecretName(AisInputSettings input, string option) => input.Kind switch
    {
        AisInputKind.AisStream when option == ApiKeyOption => ViewerSettingsService.AisApiKeySecretName,
        AisInputKind.Addin => AddinSecretScope.SecretName(input.Id, option),
        _ => $"{SecretPrefix}{input.Id}.{option}",
    };

    /// <summary>Moves secrets in the input's options to the store.</summary>
    /// <returns>The input with references, or the same instance when it holds no plain secret.</returns>
    /// <exception cref="SecretStoreException">There's no store, or it refused one.</exception>
    private AisInputSettings StoreSecrets(AisInputSettings input, IReadOnlyList<SourceOptionField> fields)
    {
        // A session that saves nothing keeps what's typed in memory only.
        if (input.Options is null || _settings.IsReadOnly)
        {
            return input;
        }

        Dictionary<string, string>? options = null;
        foreach (var field in fields.Where(f => f.Kind == SourceOptionKind.Secret))
        {
            if (!input.Options.TryGetValue(field.Name, out var value) || string.IsNullOrWhiteSpace(value) || SecretReference.IsReference(value))
            {
                continue;
            }

            if (_secrets is not { IsAvailable: true } store)
            {
                throw new SecretStoreException(input.Kind switch
                {
                    AisInputKind.AisStream => string.Format(CultureInfo.CurrentCulture, Strings.AisInput_NoSecretStoreFormat, AisFeedOptions.KeyEnvironmentVariable),
                    AisInputKind.OpenWaters => string.Format(CultureInfo.CurrentCulture, Strings.AisInput_NoSecretStoreFormat, OpenWatersFeedOptions.TokenEnvironmentVariable),
                    _ => Strings.AisInput_NoSecretStore,
                });
            }

            var name = SecretName(input, field.Name);
            store.Write(name, value.Trim());
            options ??= new Dictionary<string, string>(input.Options, StringComparer.Ordinal);
            options[field.Name] = SecretReference.For(name);
        }

        return options is null ? input : input with { Options = options };
    }

    /// <summary>Deletes the input's own secrets that <paramref name="keep"/> doesn't refer to.</summary>
    private void DeleteSecrets(AisInputSettings input, AisInputSettings? keep)
    {
        if (_secrets is not { } store || _settings.IsReadOnly || input.Options is null)
        {
            return;
        }

        foreach (var (option, value) in input.Options)
        {
            // A reference typed into settings.json may name a secret something else uses.
            if (SecretReference.NameOf(value) is { } name
                && (name == SecretName(input, option)
                    || (input.Kind == AisInputKind.Addin && name == $"{SecretPrefix}{input.Id}.{option}"))
                && keep?.Options?.ContainsValue(value) != true)
            {
                store.Delete(name);
            }
        }
    }

    // ---- What earlier versions saved ----

    private (LibraryCollection Collection, LiveFeedSource Feed)? EarlierFeedLocked()
    {
        foreach (var collection in _library?.Collections ?? [])
        {
            foreach (var source in collection.Sources)
            {
                if (source.Definition is LiveFeedSource { Options: not null } feed
                    && string.Equals(feed.RegistrationId, AisSource.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return (collection, feed);
                }
            }
        }

        return null;
    }

    /// <summary>The key an earlier version saved with the AIS feed or in the settings.</summary>
    private string? EarlierKeyLocked() =>
        EarlierFeedLocked()?.Feed.Options?.GetValueOrDefault(ApiKeyOption) is { } key && !string.IsNullOrWhiteSpace(key) ? key
        : string.IsNullOrWhiteSpace(_settings.AisOverlay?.ApiKey) ? null
        : _settings.AisOverlay.ApiKey;

    /// <summary>Clears what earlier versions saved, once it's saved as inputs.</summary>
    /// <param name="keepKey">Whether to keep a key that couldn't be moved to the store and is still used from there.</param>
    private void ClearEarlierLocked(bool keepKey)
    {
        if (keepKey
            && EarlierKeyLocked() is not null
            && _inputs.FirstOrDefault(i => i.Kind == AisInputKind.AisStream) is { } input
            && string.IsNullOrWhiteSpace(input.Options?.GetValueOrDefault(ApiKeyOption)))
        {
            return;
        }

        if (EarlierFeedLocked() is { } earlier)
        {
            _library?.UpdateSource(earlier.Collection.Id, earlier.Feed with { Options = null });
        }

        if (_settings.AisOverlay is { ApiKey: not null } overlay)
        {
            overlay.ApiKey = null;
            SaveLocked();
        }
    }

    /// <summary>
    /// Moves the key an earlier version saved to the aisstream.io input. A key
    /// in plain text that can't go to the store stays where it was, and is used from there.
    /// </summary>
    private void MoveEarlierKeyLocked()
    {
        var index = _inputs.FindIndex(i => i.Kind == AisInputKind.AisStream);
        if (index < 0
            || _settings.IsReadOnly
            || !string.IsNullOrWhiteSpace(_inputs[index].Options?.GetValueOrDefault(ApiKeyOption))
            || EarlierKeyLocked() is not { } key)
        {
            return;
        }

        try
        {
            var input = _inputs[index];
            _inputs[index] = StoreSecrets(input with { Options = new(input.Options ?? []) { [ApiKeyOption] = key } }, AisStreamFields);
        }
        catch (SecretStoreException ex)
        {
            _logger.LogWarning("The aisstream.io key can't be moved to the secret store: {Reason}", ex.Message);
        }
    }

    private List<AisInputSettings> InputsFromEarlierSettingsLocked()
    {
        var overlay = _settings.AisOverlay;
        var feed = EarlierFeedLocked()?.Feed.Options;
        var found = new List<(int Priority, AisInputSettings Input)>();

        var receiver = feed?.GetValueOrDefault(nameof(AisFeedOptions.NmeaInput));
        if (!string.IsNullOrWhiteSpace(receiver) || EnvironmentValue(AisFeedOptions.NmeaInputEnvironmentVariable) is not null)
        {
            found.Add((100, new AisInputSettings
            {
                Id = ReceiverIdPrefix,
                Kind = AisInputKind.Receiver,
                Address = string.IsNullOrWhiteSpace(receiver) ? null : receiver.Trim(),
            }));
        }

        if (EarlierKeyLocked() is not null || EnvironmentValue(AisFeedOptions.KeyEnvironmentVariable) is not null)
        {
            var span = feed?.GetValueOrDefault(SpanOption) is { } text && !string.IsNullOrWhiteSpace(text) ? text
                : overlay is null ? null
                : (overlay.ActivationViewportSpanDegrees ?? 0).ToString(CultureInfo.InvariantCulture);
            found.Add((50, new AisInputSettings
            {
                Id = AisStreamInputId,
                Kind = AisInputKind.AisStream,
                Options = span is null ? null : new() { [SpanOption] = span },
            }));
        }

        foreach (var remote in overlay?.RemoteGrpcEndpoints ?? [])
        {
            found.Add((remote.Priority, new AisInputSettings
            {
                Id = string.IsNullOrWhiteSpace(remote.Id) ? "remote." + Guid.NewGuid().ToString("N")[..12] : remote.Id.Trim(),
                Kind = AisInputKind.Remote,
                Name = string.IsNullOrWhiteSpace(remote.DisplayName) ? null : remote.DisplayName.Trim(),
                Address = remote.Endpoint,
                Options = remote.Options is { Count: > 0 } options ? new(options) : null,
            }));
        }

        foreach (var addin in _addins.Values.OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase))
        {
            found.Add((0, new AisInputSettings
            {
                Id = addin.Id,
                Kind = AisInputKind.Addin,
                IsOn = addin.IsAllowed,
            }));
        }

        if (overlay is not null)
        {
            overlay.RemoteGrpcEndpoints = null;
        }

        return [.. found.OrderByDescending(f => f.Priority).Select(f => f.Input).DistinctBy(i => i.Id)];
    }

    /// <summary>Adds an input for an environment variable or an add-in that has none, at the end of the list.</summary>
    private void AddMissingLocked()
    {
        if (EnvironmentValue(AisFeedOptions.NmeaInputEnvironmentVariable) is not null && !_inputs.Any(i => i.Kind == AisInputKind.Receiver))
        {
            _inputs.Add(new AisInputSettings { Id = ReceiverIdPrefix, Kind = AisInputKind.Receiver });
        }

        if (EnvironmentValue(AisFeedOptions.KeyEnvironmentVariable) is not null && !_inputs.Any(i => i.Kind == AisInputKind.AisStream))
        {
            _inputs.Add(new AisInputSettings { Id = AisStreamInputId, Kind = AisInputKind.AisStream });
        }

        AddMissingAddinsLocked();
    }

    private void AddMissingAddinsLocked()
    {
        foreach (var addin in _addins.Values.Where(a => IndexOfLocked(a.Id) < 0).OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase))
        {
            _inputs.Add(new AisInputSettings
            {
                Id = addin.Id,
                Kind = AisInputKind.Addin,
                IsOn = addin.IsAllowed,
            });
        }
    }

    private void RefreshAddinCatalog()
    {
        try
        {
            _addinManager.Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The add-ins folder couldn't be read.");
        }
    }

    private void SyncDiscoveredAddinsLocked()
    {
        _addins.Clear();
        foreach (var addin in _addinManager.GetByCapability(AddinCapabilities.AisProviderV1))
        {
            _addins[addin.Id] = addin;
        }
    }

    /// <summary>Why an input that's on isn't connected, when no connection can say.</summary>
    private sealed record Problem(AisInputState State, string Error)
    {
        public AisConnectionStatus ToConnection(OutOfProcAddinStatus? host) => new()
        {
            State = AisConnectionState.Stopped,
            Error = Error,
            IsAuthenticationFailure = State == AisInputState.KeyNeeded,
            RestartAttempt = host?.RestartAttempt ?? 0,
            MaxRestartAttempts = host?.MaxRestartAttempts ?? 0,
        };
    }

    /// <summary>An input's connection. <see cref="Work"/> runs one change at a time; the rest is read under the lock.</summary>
    private sealed class Connection
    {
        public CancellationTokenSource Cancellation { get; set; } = new();
        public Task Work { get; set; } = Task.CompletedTask;
        public bool IsBusy { get; set; }
        public Problem? Problem { get; set; }
        public bool IsRegistered { get; set; }
        public IAddinLease? Lease { get; set; }
        public GrpcChannel? Channel { get; set; }
        public GrpcChannel? AskedChannel { get; set; }
        public AddinManifest? Manifest { get; set; }
        public DateTimeOffset? ConnectedSince { get; set; }
        public long EarlierMessages { get; set; }
        public DateTimeOffset? EarlierLastReceivedAt { get; set; }
    }
}
