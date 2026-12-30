using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace EncDotNet.S100.Nmea;

/// <summary>
/// Reference-counted fan-out hub for NMEA 0183 line sources. Multiple consumers
/// (for example AIS, own-ship position, and NMEA weather) that point at the
/// same normalized input specification share one underlying
/// <see cref="INmeaLineSource"/> connection, which opens when the first
/// consumer starts reading and closes when the last consumer stops.
/// </summary>
/// <remarks>
/// <para>
/// Sharing a single upstream reader avoids redundant TCP sockets and prevents
/// exclusive-access collisions on serial ports (<c>serial://</c>) when a single
/// marine instrument bus carries <c>!AIVDM</c>, <c>$GPRMC</c>/<c>$GPGGA</c>,
/// and <c>$WIMWV</c> together.
/// </para>
/// <para>
/// Each active consumer receives its own bounded channel with
/// <see cref="BoundedChannelFullMode.DropOldest"/> so a slow consumer never
/// blocks other subscribers on the same bus.
/// </para>
/// </remarks>
public sealed class NmeaLineHub : IAsyncDisposable, IDisposable
{
    /// <summary>Default per-subscriber line buffer capacity.</summary>
    public const int DefaultSubscriberCapacity = 512;

    private readonly TimeProvider _timeProvider;
    private readonly Func<string, TimeProvider, INmeaLineSource?>? _customSourceFactory;
    private readonly int _subscriberCapacity;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SharedBus> _buses = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    /// <summary>Creates a shared NMEA 0183 line hub.</summary>
    /// <param name="timeProvider">Clock passed to parsed line sources; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="customSourceFactory">
    /// Optional resolver invoked before <see cref="NmeaInput.Parse"/> so hosts can
    /// register additional schemes (such as <c>serial://</c>) or test doubles.
    /// </param>
    /// <param name="subscriberCapacity">Per-subscriber bounded channel capacity.</param>
    public NmeaLineHub(
        TimeProvider? timeProvider = null,
        Func<string, TimeProvider, INmeaLineSource?>? customSourceFactory = null,
        int subscriberCapacity = DefaultSubscriberCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(subscriberCapacity);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _customSourceFactory = customSourceFactory;
        _subscriberCapacity = subscriberCapacity;
    }

    /// <summary>Number of currently active shared bus connections.</summary>
    public int ActiveBusCount
    {
        get
        {
            lock (_gate)
            {
                return _buses.Count;
            }
        }
    }

    /// <summary>
    /// Normalizes an NMEA input specification so equivalent spellings
    /// (for example <c>udp</c>, <c>udp:10110</c>, and <c>udp://0.0.0.0:10110</c>,
    /// or <c>tcp://host</c> and <c>tcp://HOST:10110</c>) resolve to the same hub key.
    /// </summary>
    /// <param name="spec">Raw input specification.</param>
    /// <returns>The canonical key, or <see langword="null"/> if <paramref name="spec"/> is empty.</returns>
    public static string? NormalizeSpec(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return null;
        }

        var trimmed = spec.Trim();
        if (trimmed.Equals("udp", StringComparison.OrdinalIgnoreCase))
        {
            return string.Create(CultureInfo.InvariantCulture, $"udp://{IPAddress.Any}:{NmeaUdpLineSource.DefaultPort}");
        }

        if (trimmed.StartsWith("udp:", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("udp://", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(trimmed.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int udpPort)
            && udpPort is > 0 and <= IPEndPoint.MaxPort)
        {
            return string.Create(CultureInfo.InvariantCulture, $"udp://{IPAddress.Any}:{udpPort}");
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            switch (uri.Scheme.ToLowerInvariant())
            {
                case "udp":
                    var udpIp = IPAddress.TryParse(uri.Host, out var parsedIp) ? parsedIp : IPAddress.Any;
                    var effectiveUdpPort = uri.IsDefaultPort || uri.Port <= 0 ? NmeaUdpLineSource.DefaultPort : uri.Port;
                    return string.Create(CultureInfo.InvariantCulture, $"udp://{udpIp}:{effectiveUdpPort}");

                case "tcp":
                    if (string.IsNullOrEmpty(uri.Host))
                    {
                        return null;
                    }

                    var effectiveTcpPort = uri.IsDefaultPort || uri.Port <= 0 ? NmeaUdpLineSource.DefaultPort : uri.Port;
                    return string.Create(CultureInfo.InvariantCulture, $"tcp://{uri.Host.ToLowerInvariant()}:{effectiveTcpPort}");

                case "file":
                    return "file://" + Path.GetFullPath(uri.LocalPath);

                case "serial":
                    return uri.AbsoluteUri;

                default:
                    if (uri.Scheme.Length > 1)
                    {
                        return trimmed;
                    }

                    break;
            }
        }

        return "file://" + Path.GetFullPath(trimmed);
    }

    /// <summary>
    /// Returns a shared <see cref="INmeaConnectionSource"/> for <paramref name="spec"/>,
    /// validating that it resolves via the custom factory or <see cref="NmeaInput.Parse"/>.
    /// </summary>
    /// <param name="spec">An NMEA input specification (e.g. <c>tcp://host:10110</c>, <c>udp:10110</c>, <c>serial://...</c>, or file path).</param>
    /// <returns>The shared source handle, or <see langword="null"/> when <paramref name="spec"/> is empty or invalid.</returns>
    public INmeaConnectionSource? GetOrCreate(string? spec)
    {
        var key = NormalizeSpec(spec);
        if (key is null)
        {
            return null;
        }

        var trimmed = spec!.Trim();
        var probe = _customSourceFactory?.Invoke(trimmed, _timeProvider)
            ?? NmeaInput.Parse(trimmed, _timeProvider);
        if (probe is null)
        {
            return null;
        }

        return new SharedSourceHandle(
            this,
            key,
            probe.Description,
            probe.IsLive,
            () => _customSourceFactory?.Invoke(trimmed, _timeProvider)
                ?? NmeaInput.Parse(trimmed, _timeProvider)
                ?? probe);
    }

    /// <summary>
    /// Returns a shared <see cref="INmeaConnectionSource"/> keyed by <paramref name="key"/>,
    /// invoking <paramref name="factory"/> when a bus needs to be opened.
    /// </summary>
    /// <param name="key">Stable bus key (case-insensitive).</param>
    /// <param name="factory">Creates the underlying line source.</param>
    /// <param name="isLive">Whether the source's lines are sent as they're read; see <see cref="INmeaLineSource.IsLive"/>.</param>
    /// <param name="description">Optional display description; defaults to <paramref name="key"/>.</param>
    public INmeaConnectionSource GetOrCreate(string key, Func<INmeaLineSource> factory, bool isLive, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        return new SharedSourceHandle(this, key, string.IsNullOrWhiteSpace(description) ? key : description, isLive, factory);
    }

    private SharedBus RentBus(string key, Func<INmeaLineSource> factory)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_buses.TryGetValue(key, out var existing) && !existing.IsDisposed)
            {
                return existing;
            }

            var underlying = factory()
                ?? throw new InvalidOperationException($"Line source factory for key '{key}' returned null.");
            var bus = new SharedBus(this, key, underlying, _subscriberCapacity);
            _buses[key] = bus;
            return bus;
        }
    }

    private void RemoveIfIdle(string key, SharedBus bus)
    {
        lock (_gate)
        {
            if (_buses.TryGetValue(key, out var current) && ReferenceEquals(current, bus) && bus.IsIdle)
            {
                _buses.Remove(key);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        SharedBus[] buses;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            buses = [.. _buses.Values];
            _buses.Clear();
        }

        foreach (var bus in buses)
        {
            await bus.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private sealed class SharedSourceHandle(
        NmeaLineHub hub,
        string key,
        string description,
        bool isLive,
        Func<INmeaLineSource> factory) : INmeaConnectionSource
    {
        public string Description => description;

        public bool IsLive => isLive;

        public IAsyncEnumerable<string> ReadLinesAsync(CancellationToken cancellationToken = default) =>
            hub.RentBus(key, factory).ReadLinesAsync(null, cancellationToken);

        public IAsyncEnumerable<string> ReadLinesAsync(
            Action<NmeaConnectionChange> connectionChanged,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(connectionChanged);
            return hub.RentBus(key, factory).ReadLinesAsync(connectionChanged, cancellationToken);
        }
    }

    private sealed class SharedBus : IAsyncDisposable
    {
        private readonly NmeaLineHub _hub;
        private readonly string _key;
        private readonly INmeaLineSource _underlying;
        private readonly int _capacity;
        private readonly Lock _gate = new();
        private readonly List<Subscriber> _subscribers = [];
        private CancellationTokenSource? _pumpCts;
        private Task? _pumpTask;
        private NmeaConnectionChange? _lastConnectionChange;
        private bool _disposed;

        public SharedBus(NmeaLineHub hub, string key, INmeaLineSource underlying, int capacity)
        {
            _hub = hub;
            _key = key;
            _underlying = underlying;
            _capacity = capacity;
        }

        public bool IsDisposed
        {
            get
            {
                lock (_gate)
                {
                    return _disposed;
                }
            }
        }

        public bool IsIdle
        {
            get
            {
                lock (_gate)
                {
                    return _subscribers.Count == 0 && _pumpTask is null;
                }
            }
        }

        public async IAsyncEnumerable<string> ReadLinesAsync(
            Action<NmeaConnectionChange>? connectionChanged,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var subscriber = new Subscriber(_capacity, connectionChanged);
            NmeaConnectionChange? initialChange;

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _subscribers.Add(subscriber);
                initialChange = _lastConnectionChange;
                if (_pumpTask is null)
                {
                    var cts = new CancellationTokenSource();
                    _pumpCts = cts;
                    _pumpTask = Task.Run(() => RunPumpAsync(cts));
                }
            }

            if (initialChange is not null)
            {
                connectionChanged?.Invoke(initialChange);
            }

            try
            {
                await foreach (var line in subscriber.Channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return line;
                }
            }
            finally
            {
                CancellationTokenSource? ctsToCancel = null;
                Task? taskToAwait = null;

                lock (_gate)
                {
                    _subscribers.Remove(subscriber);
                    if (_subscribers.Count == 0 && _pumpCts is not null)
                    {
                        ctsToCancel = _pumpCts;
                        taskToAwait = _pumpTask;
                        _pumpCts = null;
                        _pumpTask = null;
                        _lastConnectionChange = null;
                    }
                }

                if (ctsToCancel is not null)
                {
                    await ctsToCancel.CancelAsync().ConfigureAwait(false);
                    if (taskToAwait is not null)
                    {
                        try
                        {
                            await taskToAwait.ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            // Normal pump shutdown.
                        }
                        catch (Exception)
                        {
                            // Failure already propagated to subscribers.
                        }
                    }

                    ctsToCancel.Dispose();
                    _hub.RemoveIfIdle(_key, this);
                }
            }
        }

        private async Task RunPumpAsync(CancellationTokenSource cts)
        {
            var ct = cts.Token;
            Exception? terminalError = null;
            try
            {
                var lines = _underlying is INmeaConnectionSource connSource
                    ? connSource.ReadLinesAsync(OnConnectionChanged, ct)
                    : _underlying.ReadLinesAsync(ct);

                await foreach (var line in lines.ConfigureAwait(false))
                {
                    Subscriber[] snapshot;
                    lock (_gate)
                    {
                        snapshot = [.. _subscribers];
                    }

                    foreach (var sub in snapshot)
                    {
                        sub.Channel.Writer.TryWrite(line);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Clean cancellation when last subscriber leaves or hub disposes.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                terminalError = ex;
            }
            finally
            {
                Subscriber[] snapshot;
                lock (_gate)
                {
                    snapshot = [.. _subscribers];
                    if (ReferenceEquals(_pumpCts, cts))
                    {
                        _pumpCts = null;
                        _pumpTask = null;
                        _lastConnectionChange = null;
                    }
                }

                foreach (var sub in snapshot)
                {
                    sub.Channel.Writer.TryComplete(terminalError);
                }
            }
        }

        private void OnConnectionChanged(NmeaConnectionChange change)
        {
            Subscriber[] snapshot;
            lock (_gate)
            {
                _lastConnectionChange = change;
                snapshot = [.. _subscribers];
            }

            foreach (var sub in snapshot)
            {
                sub.ConnectionChanged?.Invoke(change);
            }
        }

        public async ValueTask DisposeAsync()
        {
            CancellationTokenSource? cts;
            Task? task;
            Subscriber[] snapshot;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                cts = _pumpCts;
                task = _pumpTask;
                _pumpCts = null;
                _pumpTask = null;
                snapshot = [.. _subscribers];
                _subscribers.Clear();
            }

            if (cts is not null)
            {
                await cts.CancelAsync().ConfigureAwait(false);
                if (task is not null)
                {
                    try
                    {
                        await task.ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Shutting down.
                    }
                }

                cts.Dispose();
            }

            foreach (var sub in snapshot)
            {
                sub.Channel.Writer.TryComplete();
            }
        }

        private sealed class Subscriber(int capacity, Action<NmeaConnectionChange>? connectionChanged)
        {
            public Channel<string> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<string>(
                new BoundedChannelOptions(capacity)
                {
                    FullMode = BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                    SingleWriter = false,
                });

            public Action<NmeaConnectionChange>? ConnectionChanged { get; } = connectionChanged;
        }
    }
}
