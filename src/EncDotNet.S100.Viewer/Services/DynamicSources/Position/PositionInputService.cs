using System.Globalization;
using System.Net;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Position;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Services.Secrets;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position;

/// <summary>
/// Manages the user's ordered own-ship position inputs
/// (<see cref="ViewerSettings.PositionInputs"/>), wires enabled inputs into
/// <see cref="PositionProviderRegistry"/> / <see cref="AggregatedPositionProvider"/>,
/// shares NMEA 0183 streams through <see cref="NmeaLineHub"/>, and integrates
/// local <c>position.provider.v1</c> add-ins via <see cref="AddinHostManager"/>.
/// </summary>
internal sealed class PositionInputService : IInputSetHost, IAsyncDisposable, IDisposable
{
    public const string DeviceLocationId = "device-location";
    public const string RuntimeInputId = "runtime-position-input";
    public const string InputEnvironmentVariable = "SOUNDCHARTS_POSITION_INPUT";
    private const string NmeaIdPrefix = "nmea-pos";
    private const string GpsdIdPrefix = "gpsd";
    private const string SecretPrefix = "position.input.";
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly ViewerSettings _settings;
    private readonly PositionProviderRegistry _registry;
    private readonly AggregatedPositionProvider _aggregate;
    private readonly NmeaLineHub _nmeaHub;
    private readonly AddinHostManager _addinManager;
    private readonly ISecretStore? _secrets;
    private readonly Func<IPositionSource?>? _deviceLocationFactory;
    private readonly TimeProvider _time;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly Func<string, string?> _environment;
    private readonly Action<Action> _post;
    private readonly string _addinsDirectory;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Connection> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DiscoveredAddin> _addins = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ephemeralIds = new(StringComparer.Ordinal);
    private List<PositionInputSettings> _inputs = [];
    private volatile PositionInput[] _snapshot = [];
    private volatile InputSet? _set;
    private ITimer? _timer;
    private bool _disposed;

    public PositionInputService(
        ViewerSettings settings,
        PositionProviderRegistry registry,
        AggregatedPositionProvider aggregate,
        NmeaLineHub nmeaHub,
        AddinHostManager addinManager,
        ISecretStore? secrets = null,
        Func<IPositionSource?>? deviceLocationFactory = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        Func<string, string?>? environment = null,
        Action<Action>? post = null,
        string? addinsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(aggregate);
        ArgumentNullException.ThrowIfNull(nmeaHub);
        ArgumentNullException.ThrowIfNull(addinManager);

        _settings = settings;
        _registry = registry;
        _aggregate = aggregate;
        _nmeaHub = nmeaHub;
        _addinManager = addinManager;
        _secrets = secrets;
        _deviceLocationFactory = deviceLocationFactory;
        _time = timeProvider ?? TimeProvider.System;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<PositionInputService>();
        _environment = environment ?? Environment.GetEnvironmentVariable;
        _post = post ?? (static action => action());
        _addinsDirectory = addinsDirectory ?? string.Empty;
    }

    /// <summary>Directory scanned for local add-in manifests.</summary>
    public string AddinsDirectory => _addinsDirectory;

    /// <summary>Ordered snapshot of all configured position inputs (highest priority first).</summary>
    public IReadOnlyList<PositionInput> Inputs => _snapshot;

    /// <summary>Whether there's an input for own ship to follow: one of the user's that's on, unless a set replaces them, or one of an applied set.</summary>
    public bool HasEnabledInputs => _set is { Positions.Count: > 0 } || (!IsHeld && _snapshot.Any(i => i.IsOn));

    /// <summary>The input set used beside or in place of <see cref="Inputs"/>, or <see langword="null"/>.</summary>
    public InputSet? AppliedSet => _set;

    private bool IsHeld => _set is { Replaces: true };

    /// <summary>Whether live position aggregation is currently active.</summary>
    public bool IsLiveActive => _aggregate.IsStarted;

    /// <summary>Shared generic add-in manager backing local position add-ins.</summary>
    public AddinHostManager AddinManager => _addinManager;

    /// <summary>Raised when <see cref="Inputs"/> or live status changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Loads saved inputs, discovers local <c>position.provider.v1</c> add-ins, and registers enabled providers.</summary>
    public void Start()
    {
        _registry.AttachAggregate(_aggregate);
        RefreshAddinCatalog();

        lock (_gate)
        {
            if (_timer is not null || _disposed)
            {
                return;
            }

            _timer = _time.CreateTimer(_ => Refresh(), null, RefreshInterval, RefreshInterval);
            SyncDiscoveredAddinsLocked();
            _inputs = [.. (_settings.PositionInputs ?? []).Where(i => !string.IsNullOrWhiteSpace(i.Id)).DistinctBy(i => i.Id)];
            AddMissingAddinsLocked();

            ReconnectAllLocked();
        }

        _aggregate.StatusChanged += OnAggregateStatusChanged;
        _addinManager.Changed += OnAddinManagerChanged;
        Refresh();
    }

    /// <summary>Moves an input to <paramref name="index"/> (0 = highest priority).</summary>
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

    /// <summary>Switches an input on or off. Unapproved local add-ins cannot be switched on until reviewed and allowed.</summary>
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
                && _inputs[index].Kind == PositionInputKind.Addin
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

    /// <summary>Generates a unique id for a new input of <paramref name="kind"/>.</summary>
    public string NewId(PositionInputKind kind)
    {
        lock (_gate)
        {
            switch (kind)
            {
                case PositionInputKind.DeviceLocation:
                    return DeviceLocationId;

                case PositionInputKind.NmeaReceiver:
                    return NextPrefixedIdLocked(NmeaIdPrefix);

                case PositionInputKind.Gpsd:
                    return NextPrefixedIdLocked(GpsdIdPrefix);

                default:
                    return "pos-remote." + Guid.NewGuid().ToString("N")[..12];
            }
        }
    }

    /// <summary>Saves or updates an input, storing secrets in <see cref="ISecretStore"/>, and reconnects it.</summary>
    public void Save(PositionInputSettings input, IReadOnlyList<SourceOptionField>? fields = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (fields is { Count: > 0 })
        {
            input = StoreSecrets(input, fields);
        }

        lock (_gate)
        {
            if (input.Kind == PositionInputKind.Addin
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
                if (old.Address != input.Address && _connections.TryGetValue(input.Id, out var conn))
                {
                    conn.Manifest = null;
                }
            }

            SaveLocked();
            ReconnectLocked(input.Id);
        }

        ApplyOrder();
        Refresh();
    }

    /// <summary>Removes an input and any stored secrets. Local add-ins still on disk stay in the list.</summary>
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
            _ephemeralIds.Remove(id);
            DeleteSecrets(input, keep: null);
            SaveLocked();
            ReconnectLocked(id);
        }

        ApplyOrder();
        Refresh();
    }

    /// <summary>Reconnects an input immediately.</summary>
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

    /// <summary>Scans for local <c>position.provider.v1</c> add-ins and appends newly discovered ones to the list.</summary>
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

    /// <summary>
    /// Adds or replaces an ephemeral runtime position input (for CLI <c>--own-ship-input</c>
    /// or <see cref="InputEnvironmentVariable"/>) at highest priority without persisting it
    /// to <see cref="ViewerSettings.PositionInputs"/>.
    /// </summary>
    /// <param name="input">The runtime input settings to register for this session.</param>
    public void AddEphemeralInput(PositionInputSettings input)
    {
        ArgumentNullException.ThrowIfNull(input);
        lock (_gate)
        {
            _ephemeralIds.Add(input.Id);
            var existing = IndexOfLocked(input.Id);
            if (existing >= 0)
            {
                _inputs.RemoveAt(existing);
            }

            _inputs.Insert(0, input with { IsOn = true });
            ReconnectLocked(input.Id);
        }

        ApplyOrder();
        Refresh();
    }

    /// <summary>
    /// Parses a CLI (<c>--own-ship-input</c>) or <see cref="InputEnvironmentVariable"/>
    /// position input specification into an ephemeral <see cref="PositionInputSettings"/>.
    /// </summary>
    /// <remarks>
    /// Accepted formats:
    /// <list type="bullet">
    /// <item><description><c>nmea:&lt;spec&gt;</c> or direct NMEA specs (<c>udp</c>, <c>udp:10110</c>, <c>udp://0.0.0.0:10110</c>, <c>tcp://host:10110</c>, <c>file://path</c>, or a <c>.nmea</c>/<c>.log</c> path).</description></item>
    /// <item><description><c>gpsd</c>, <c>gpsd:host[:port]</c>, or <c>gpsd://host[:port]</c>.</description></item>
    /// <item><description><c>grpc:&lt;url&gt;</c>, <c>https://host[:port]</c>, or loopback <c>http://localhost[:port]</c>.</description></item>
    /// <item><description><c>device</c> or <c>device-location</c>.</description></item>
    /// </list>
    /// </remarks>
    public static bool TryParseStartupSpec(string? raw, out PositionInputSettings? settings, out string? error)
    {
        settings = null;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Position input spec cannot be empty.";
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Equals("device", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("device-location", StringComparison.OrdinalIgnoreCase))
        {
            settings = new PositionInputSettings
            {
                Id = RuntimeInputId,
                Kind = PositionInputKind.DeviceLocation,
                Name = Strings.PositionInput_DefaultDeviceLocationName,
                IsOn = true,
            };
            return true;
        }

        if (trimmed.Equals("gpsd", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("gpsd:", StringComparison.OrdinalIgnoreCase))
        {
            var inner = trimmed.Equals("gpsd", StringComparison.OrdinalIgnoreCase)
                ? $"localhost:{GpsdPositionSource.DefaultPort}"
                : trimmed.StartsWith("gpsd://", StringComparison.OrdinalIgnoreCase)
                    ? trimmed["gpsd://".Length..]
                    : trimmed["gpsd:".Length..];
            if (!TryParseGpsdAddress(inner, out var host, out var port))
            {
                error = $"Invalid gpsd position input '{raw}'. Expected gpsd:HOST[:PORT] (e.g. gpsd:localhost:2947).";
                return false;
            }

            var normalized = string.Create(CultureInfo.InvariantCulture, $"{host}:{port}");
            settings = new PositionInputSettings
            {
                Id = RuntimeInputId,
                Kind = PositionInputKind.Gpsd,
                Address = normalized,
                IsOn = true,
            };
            return true;
        }

        if (trimmed.StartsWith("nmea:", StringComparison.OrdinalIgnoreCase))
        {
            var inner = trimmed["nmea:".Length..].Trim();
            if (string.IsNullOrEmpty(inner) || NmeaInput.Parse(inner) is null)
            {
                error = $"Invalid NMEA position input '{raw}'. Expected e.g. nmea:udp://0.0.0.0:10110, nmea:tcp://host:10110, or a file path.";
                return false;
            }

            settings = new PositionInputSettings
            {
                Id = RuntimeInputId,
                Kind = PositionInputKind.NmeaReceiver,
                Address = inner,
                IsOn = true,
            };
            return true;
        }

        if (trimmed.StartsWith("grpc:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            var inner = trimmed.StartsWith("grpc:", StringComparison.OrdinalIgnoreCase)
                ? trimmed["grpc:".Length..].Trim()
                : trimmed;
            if (!Uri.TryCreate(inner, UriKind.Absolute, out var uri))
            {
                error = $"Invalid remote gRPC position input '{raw}'. Expected https://HOST[:PORT] or loopback http://localhost:PORT.";
                return false;
            }

            if (!AddinChannelFactory.IsAllowedRemoteAddress(uri))
            {
                error = $"Remote position input '{raw}' must use HTTPS (or loopback HTTP).";
                return false;
            }

            settings = new PositionInputSettings
            {
                Id = RuntimeInputId,
                Kind = PositionInputKind.Remote,
                Address = uri.AbsoluteUri,
                IsOn = true,
            };
            return true;
        }

        // Direct NMEA specs without the nmea: prefix (udp, udp:PORT, udp://..., tcp://..., file://..., or file path).
        var looksLikeDirectNmea = trimmed.Equals("udp", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("udp:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || trimmed.IndexOfAny(['/', '\\']) >= 0
            || trimmed.EndsWith(".nmea", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
            || File.Exists(trimmed);

        if (looksLikeDirectNmea && NmeaInput.Parse(trimmed) is not null)
        {
            settings = new PositionInputSettings
            {
                Id = RuntimeInputId,
                Kind = PositionInputKind.NmeaReceiver,
                Address = trimmed,
                IsOn = true,
            };
            return true;
        }

        error = $"Unrecognized position input '{raw}'. Use nmea:udp://0.0.0.0:10110, udp:10110, tcp://host:10110, gpsd:localhost:2947, https://host:port, or a .nmea file path.";
        return false;
    }

    /// <summary>Parses a <c>gpsd</c> endpoint spec such as <c>localhost</c>, <c>localhost:2947</c>, or <c>tcp://openplotter.local:2947</c>.</summary>
    public static bool TryParseGpsdAddress(string? address, out string host, out int port)
    {
        host = string.Empty;
        port = GpsdPositionSource.DefaultPort;
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        var withScheme = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "tcp://" + trimmed;
        if (!Uri.TryCreate(withScheme, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, "tcp", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        host = uri.Host;
        port = uri.IsDefaultPort || uri.Port <= 0 ? GpsdPositionSource.DefaultPort : uri.Port;
        return port is > 0 and <= IPEndPoint.MaxPort;
    }

    /// <summary>Completes when all pending connect/disconnect operations have settled.</summary>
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

    internal void Refresh()
    {
        var statuses = _aggregate.ProviderStatuses.ToDictionary(s => s.ProviderId, StringComparer.Ordinal);
        PositionInput[] next;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            next = new PositionInput[_inputs.Count];
            for (var i = 0; i < next.Length; i++)
            {
                next[i] = BuildSnapshotLocked(_inputs[i], _inputs.Count - i, statuses);
            }

            if (next.SequenceEqual(_snapshot))
            {
                return;
            }

            _snapshot = next;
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
        }

        RefreshForSet();
    }

    /// <inheritdoc />
    Task IInputSetHost.ConnectAsync(InputSet set)
    {
        for (var i = 0; i < set.Positions.Count; i++)
        {
            var source = set.Positions[i];
            _registry.RegisterProvider(new PositionProviderEntry
            {
                ProviderId = InputSet.ProviderId(source.Id),
                Source = source.Source,
                Priority = InputSet.Priority(i),
                StandbyMode = source.StandbyMode,
            });
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    async Task IInputSetHost.ReleaseAsync(InputSet set)
    {
        foreach (var source in set.Positions)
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

        RefreshForSet();
    }

    // HasEnabledInputs changes with the set, even when no input's state does.
    private void RefreshForSet()
    {
        Refresh();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnAggregateStatusChanged(object? sender, EventArgs e) => Refresh();

    private void OnAddinManagerChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var prevStates = _addins.ToDictionary(kv => kv.Key, kv => kv.Value.TrustState, StringComparer.OrdinalIgnoreCase);
            SyncDiscoveredAddinsLocked();
            var countBefore = _inputs.Count;
            AddMissingAddinsLocked();
            if (_inputs.Count != countBefore)
            {
                SaveLocked();
            }

            foreach (var input in _inputs)
            {
                if (input.Kind != PositionInputKind.Addin)
                {
                    continue;
                }

                var had = prevStates.TryGetValue(input.Id, out var prevState);
                var nowAllowed = _addins.TryGetValue(input.Id, out var now) && now.IsAllowed;
                var wasRegistered = _connections.GetValueOrDefault(input.Id)?.IsRegistered == true;

                if (!nowAllowed && wasRegistered)
                {
                    ReconnectLocked(input.Id);
                }
                else if (nowAllowed && input.IsOn && !wasRegistered && (!had || prevState != AddinTrustState.Allowed))
                {
                    ReconnectLocked(input.Id);
                }
            }
        }

        ApplyOrder();
        Refresh();
    }

    private void ReconnectLocked(string id)
    {
        if (!_connections.TryGetValue(id, out var connection))
        {
            connection = new Connection();
            _connections[id] = connection;
        }

        _ = connection.Cancellation.CancelAsync();
        connection.Cancellation = new CancellationTokenSource();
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

    private async Task ReconnectAsync(string id, Connection connection, Task previous, CancellationToken ct)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        try
        {
            await DisconnectAsync(id, connection).ConfigureAwait(false);
            PositionInputSettings? input;
            int priority;
            lock (_gate)
            {
                var index = IndexOfLocked(id);
                input = index < 0 ? null : _inputs[index];
                priority = _inputs.Count - index;
            }

            if (input is { IsOn: true } && !IsHeld && !ct.IsCancellationRequested)
            {
                Connect(input, priority, connection, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Replaced by newer reconnect.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Position input '{Id}' could not be configured.", id);
            SetProblem(connection, ct, new Problem(PositionInputState.Stopped, CodedError.From(ex)));
        }

        ApplyOrder();
        Refresh();
    }

    private void Connect(PositionInputSettings input, int priority, Connection connection, CancellationToken ct)
    {
        var displayName = NameOfLocked(input, null);
        IPositionSource source;
        var standbyMode = PositionStandbyMode.HotStandby;

        switch (input.Kind)
        {
            case PositionInputKind.NmeaReceiver:
                if (_nmeaHub.GetOrCreate(input.Address) is not { } lineSource)
                {
                    SetProblem(connection, ct, new Problem(PositionInputState.NeedsSettings, new CodedError(ConnectionErrors.AddressInvalid), Strings.PositionInput_AddressMissing));
                    return;
                }

                source = new NmeaPositionSource(lineSource, displayName, _time, _loggerFactory);
                standbyMode = PositionStandbyMode.HotStandby;
                break;

            case PositionInputKind.Gpsd:
                if (!TryParseGpsdAddress(input.Address, out var host, out var port))
                {
                    SetProblem(connection, ct, new Problem(PositionInputState.NeedsSettings, new CodedError(ConnectionErrors.AddressInvalid), Strings.PositionInput_GpsdAddressInvalid));
                    return;
                }

                source = new GpsdPositionSource(host, port, displayName, _time, _loggerFactory);
                standbyMode = PositionStandbyMode.HotStandby;
                break;

            case PositionInputKind.Remote:
                if (!Uri.TryCreate(input.Address?.Trim(), UriKind.Absolute, out var address))
                {
                    SetProblem(connection, ct, new Problem(PositionInputState.NeedsSettings, new CodedError(ConnectionErrors.AddressInvalid), Strings.PositionInput_AddressMissing));
                    return;
                }

                if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
                {
                    SetProblem(connection, ct, new Problem(PositionInputState.NeedsHttps, new CodedError(ConnectionErrors.HttpsNeeded)));
                    return;
                }

                connection.Channel = AddinChannelFactory.CreateRemoteChannel(address);
                source = new GrpcPositionSource(
                    connection.Channel,
                    new PositionSourceMetadata { DisplayName = displayName, Kind = DynamicSourceKind.Live, ProvidesPosition = true, ProvidesHeading = true, SupportsOneShotQuery = true },
                    ResolveSecrets(input.Options),
                    _loggerFactory,
                    _time);
                standbyMode = PositionStandbyMode.HotStandby;
                break;

            case PositionInputKind.Addin:
                if (CreateAddinSource(input, connection, ct) is not { } addinSource)
                {
                    return;
                }

                source = addinSource;
                standbyMode = PositionStandbyMode.WakeOnFailover;
                break;

            case PositionInputKind.DeviceLocation:
                if (_deviceLocationFactory?.Invoke() is not { } deviceSource)
                {
                    SetProblem(connection, ct, new Problem(PositionInputState.Unavailable, new CodedError(ConnectionErrors.Unavailable), Strings.PositionInput_DeviceLocationUnavailable));
                    return;
                }

                source = deviceSource;
                standbyMode = PositionStandbyMode.WakeOnFailover;
                break;

            default:
                return;
        }

        ct.ThrowIfCancellationRequested();
        connection.IsRegistered = true;
        _registry.RegisterProvider(new PositionProviderEntry
        {
            ProviderId = input.Id,
            Source = source,
            Priority = priority,
            StandbyMode = standbyMode,
        });
    }

    private IPositionSource? CreateAddinSource(PositionInputSettings input, Connection connection, CancellationToken ct)
    {
        DiscoveredAddin? discovered;
        lock (_gate)
        {
            discovered = _addins.GetValueOrDefault(input.Id);
        }

        if (discovered is null || discovered.Manifest is null)
        {
            SetProblem(connection, ct, new Problem(PositionInputState.Stopped, new CodedError(AddinErrors.Missing)));
            return null;
        }

        if (!discovered.IsAllowed)
        {
            SetProblem(connection, ct, new Problem(MapTrustState(discovered.TrustState), new CodedError(AddinErrors.Of(discovered.TrustState) ?? AddinErrors.NeedsReview)));
            return null;
        }

        var staticConfig = ResolveAddinConfig(discovered.Manifest, input.Options);
        if (AddinOptionSchemaMapper.ToSourceOptionFields(discovered.Manifest)
                .FirstOrDefault(f => f.Required && string.IsNullOrWhiteSpace(staticConfig.GetValueOrDefault(f.Name))) is { } missing)
        {
            SetProblem(connection, ct, new Problem(
                missing.Kind == SourceOptionKind.Secret ? PositionInputState.KeyNeeded : PositionInputState.NeedsSettings,
                new CodedError(ConnectionErrors.SettingMissing, missing.Label)));
            return null;
        }

        var metadata = new PositionSourceMetadata
        {
            DisplayName = NameOfLocked(input, connection.Manifest),
            Kind = DynamicSourceKind.Live,
            Description = discovered.Manifest.Description,
            ProvidesPosition = true,
            ProvidesHeading = true,
            SupportsOneShotQuery = true,
        };

        return new LazyAddinPositionSource(
            _addinManager,
            input.Id,
            metadata,
            manifestFile => ResolveAddinConfig(manifestFile, input.Options),
            manifest => LearnManifest(input.Id, connection, manifest),
            _loggerFactory,
            _time);
    }

    private async Task DisconnectAsync(string id, Connection connection)
    {
        if (connection.IsRegistered)
        {
            connection.IsRegistered = false;
            await _registry.UnregisterProviderAsync(id, forget: false).ConfigureAwait(false);
        }

        connection.Channel?.Dispose();
        connection.Channel = null;
    }

    private PositionInput BuildSnapshotLocked(
        PositionInputSettings input,
        int priority,
        Dictionary<string, PositionProviderStatus> liveStatuses)
    {
        var connection = _connections.GetValueOrDefault(input.Id);
        var addin = input.Kind == PositionInputKind.Addin ? _addins.GetValueOrDefault(input.Id) : null;
        var name = NameOfLocked(input, connection?.Manifest);

        var status = liveStatuses.GetValueOrDefault(input.Id) ?? new PositionProviderStatus
        {
            ProviderId = input.Id,
            DisplayName = name,
            Kind = input.Kind == PositionInputKind.NmeaReceiver && NmeaInput.Parse(input.Address, _time) is { IsLive: false }
                ? DynamicSourceKind.Replayed
                : DynamicSourceKind.Live,
            Priority = priority,
            StandbyMode = input.Kind is PositionInputKind.Addin or PositionInputKind.DeviceLocation
                ? PositionStandbyMode.WakeOnFailover
                : PositionStandbyMode.HotStandby,
            ConnectionStatus = PositionConnectionStatus.NotStarted,
        };

        PositionInputState state;
        if (!input.IsOn)
        {
            state = input.Kind == PositionInputKind.Addin && addin is { IsAllowed: false }
                ? MapTrustState(addin.TrustState)
                : PositionInputState.Off;
        }
        else if (IsHeld)
        {
            state = PositionInputState.Held;
        }
        else if (connection?.Problem is { } problem)
        {
            state = problem.State;
            status = status with
            {
                ConnectionStatus = status.ConnectionStatus with
                {
                    Error = problem.Error.Detail ?? problem.Error.Message,
                    Failure = problem.Error,
                },
            };
        }
        else if (!_aggregate.IsStarted)
        {
            state = PositionInputState.Inactive;
        }
        else if (!status.IsSubscribed && status.StandbyMode == PositionStandbyMode.WakeOnFailover)
        {
            state = PositionInputState.Standby;
        }
        else
        {
            state = status.ConnectionStatus.State switch
            {
                PositionConnectionState.Connecting => PositionInputState.Connecting,
                PositionConnectionState.AcquiringFix => PositionInputState.AcquiringFix,
                PositionConnectionState.Connected => PositionInputState.Receiving,
                PositionConnectionState.NoFix => PositionInputState.NoFix,
                PositionConnectionState.PermissionDenied => PositionInputState.PermissionDenied,
                PositionConnectionState.Unavailable => PositionInputState.Unavailable,
                PositionConnectionState.WaitingToRetry => status.ConnectionStatus.IsAuthenticationFailure
                    ? PositionInputState.KeyNeeded
                    : PositionInputState.Retrying,
                PositionConnectionState.Restarting => PositionInputState.Restarting,
                PositionConnectionState.Stopped => PositionInputState.Stopped,
                _ => PositionInputState.Inactive,
            };
        }

        return new PositionInput
        {
            Settings = input,
            Name = name,
            State = state,
            Status = status,
            Advice = input.IsOn && !IsHeld ? connection?.Problem?.Advice : null,
            Manifest = connection?.Manifest,
            Addin = addin,
            Address = input.Address,
            CanRemove = CanRemoveLocked(input),
        };
    }

    private void RefreshAddinCatalog()
    {
        try
        {
            _addinManager.Refresh();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Couldn't refresh local add-ins for position inputs.");
        }
    }

    private void SyncDiscoveredAddinsLocked()
    {
        _addins.Clear();
        foreach (var addin in _addinManager.GetByCapability(AddinCapabilities.PositionProviderV1))
        {
            _addins[addin.Id] = addin;
        }
    }

    private void AddMissingAddinsLocked()
    {
        foreach (var addin in _addins.Values)
        {
            if (IndexOfLocked(addin.Id) < 0)
            {
                _inputs.Add(new PositionInputSettings
                {
                    Id = addin.Id,
                    Kind = PositionInputKind.Addin,
                    IsOn = addin.IsAllowed,
                });
            }
        }
    }

    private bool CanRemoveLocked(PositionInputSettings input) =>
        input.Kind != PositionInputKind.Addin || !_addins.ContainsKey(input.Id);

    private string NameOfLocked(PositionInputSettings input, AddinManifest? runtimeManifest)
    {
        if (!string.IsNullOrWhiteSpace(input.Name))
        {
            return input.Name.Trim();
        }

        return input.Kind switch
        {
            PositionInputKind.NmeaReceiver => string.IsNullOrWhiteSpace(input.Address)
                ? Strings.PositionInput_DefaultNmeaName
                : $"NMEA 0183 ({input.Address})",
            PositionInputKind.Gpsd => string.IsNullOrWhiteSpace(input.Address)
                ? "gpsd"
                : $"gpsd ({input.Address})",
            PositionInputKind.DeviceLocation => Strings.PositionInput_DefaultDeviceLocationName,
            PositionInputKind.Addin => runtimeManifest?.DisplayName
                ?? _addins.GetValueOrDefault(input.Id)?.DisplayName
                ?? input.Id,
            PositionInputKind.Remote => runtimeManifest?.DisplayName
                ?? (Uri.TryCreate(input.Address, UriKind.Absolute, out var uri) ? uri.Host : input.Id),
            _ => input.Id,
        };
    }

    private string NextPrefixedIdLocked(string prefix)
    {
        var id = prefix;
        for (var n = 2; IndexOfLocked(id) >= 0; n++)
        {
            id = string.Create(CultureInfo.InvariantCulture, $"{prefix}-{n}");
        }

        return id;
    }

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
        _settings.PositionInputs = [.. _inputs.Where(i => !_ephemeralIds.Contains(i.Id))];
        try
        {
            _settings.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Position inputs couldn't be saved.");
            return false;
        }
    }

    private void LearnManifest(string id, Connection connection, AddinManifest manifest)
    {
        lock (_gate)
        {
            connection.Manifest = manifest;
        }

        var fields = AddinOptionSchemaMapper.ToSourceOptionFields(manifest, allowManifestEnvironmentVariable: false);
        if (fields.Any(f => f.Kind == SourceOptionKind.Secret))
        {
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

            var updated = StoreSecrets(_inputs[index], fields);
            if (updated != _inputs[index])
            {
                _inputs[index] = updated;
                SaveLocked();
            }
        }
    }

    private PositionInputSettings StoreSecrets(PositionInputSettings input, IReadOnlyList<SourceOptionField> fields)
    {
        if (input.Options is not { Count: > 0 } || _secrets is null)
        {
            return input;
        }

        var secretNames = fields.Where(f => f.Kind == SourceOptionKind.Secret).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        if (secretNames.Count == 0)
        {
            return input;
        }

        Dictionary<string, string>? copy = null;
        foreach (var (key, value) in input.Options)
        {
            if (!secretNames.Contains(key) || string.IsNullOrEmpty(value) || SecretReference.IsReference(value))
            {
                continue;
            }

            var secretKey = input.Kind == PositionInputKind.Addin
                ? AddinSecretScope.SecretName(input.Id, key)
                : $"{SecretPrefix}{input.Id}.{key}";
            _secrets.Write(secretKey, value);
            copy ??= new Dictionary<string, string>(input.Options, StringComparer.Ordinal);
            copy[key] = SecretReference.For(secretKey);
        }

        return copy is null ? input : input with { Options = copy };
    }

    private void DeleteSecrets(PositionInputSettings old, PositionInputSettings? keep)
    {
        if (old.Options is not { Count: > 0 } || _secrets is null)
        {
            return;
        }

        var kept = keep?.Options?.Values.ToHashSet(StringComparer.Ordinal) ?? [];
        foreach (var value in old.Options.Values)
        {
            if (SecretReference.NameOf(value) is { } name && !kept.Contains(value))
            {
                try
                {
                    _secrets.Delete(name);
                }
                catch (SecretStoreException)
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    private Dictionary<string, string> ResolveSecrets(IReadOnlyDictionary<string, string>? options)
    {
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        if (options is null)
        {
            return resolved;
        }

        foreach (var (key, value) in options)
        {
            if (SecretReference.NameOf(value) is { } secretName)
            {
                if (_secrets?.Read(secretName) is { } secretValue)
                {
                    resolved[key] = secretValue;
                }
            }
            else
            {
                resolved[key] = value;
            }
        }

        return resolved;
    }

    private Dictionary<string, string> ResolveAddinConfig(AddinManifestFile manifest, IReadOnlyDictionary<string, string>? savedOptions) =>
        AddinSecretScope.ResolveConfig(
            manifest,
            savedOptions,
            secretName => _secrets?.Read(secretName),
            _environment);

    private static void SetProblem(Connection connection, CancellationToken ct, Problem problem)
    {
        if (!ct.IsCancellationRequested)
        {
            connection.Problem = problem;
        }
    }

    private static PositionInputState MapTrustState(AddinTrustState state) => state switch
    {
        AddinTrustState.Changed => PositionInputState.Changed,
        AddinTrustState.Denied => PositionInputState.Blocked,
        _ => PositionInputState.NeedsReview,
    };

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

        _aggregate.StatusChanged -= OnAggregateStatusChanged;
        _addinManager.Changed -= OnAddinManagerChanged;
        await Task.WhenAll(connections.Select(c => c.Work)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => Task.Run(async () => await DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();

    private sealed record Problem(PositionInputState State, CodedError Error, string? Advice = null);

    private sealed class Connection
    {
        public Task Work { get; set; } = Task.CompletedTask;
        public CancellationTokenSource Cancellation { get; set; } = new();
        public bool IsRegistered { get; set; }
        public GrpcChannel? Channel { get; set; }
        public AddinManifest? Manifest { get; set; }
        public Problem? Problem { get; set; }
    }
}
