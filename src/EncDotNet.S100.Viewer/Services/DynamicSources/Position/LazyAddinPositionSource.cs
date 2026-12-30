using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Position;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources.Position;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position;

/// <summary>
/// Lazy <see cref="IPositionSource"/> wrapper around a local out-of-process
/// <c>position.provider.v1</c> add-in. Acquires an <see cref="IAddinLease"/>
/// from <see cref="AddinHostManager"/> only when subscribed (or during a
/// one-shot query) and releases the lease when disposed, fitting seamlessly
/// with <see cref="PositionStandbyMode.WakeOnFailover"/> and its cooldown.
/// </summary>
internal sealed class LazyAddinPositionSource : IPositionSource
{
    private readonly AddinHostManager _addinManager;
    private readonly string _addinId;
    private readonly Func<AddinManifestFile, IReadOnlyDictionary<string, string>> _resolveConfig;
    private readonly Action<AddinManifest>? _onManifestLearned;
    private readonly ILoggerFactory? _loggerFactory;
    private readonly TimeProvider _timeProvider;
    private readonly PositionSourceMetadata _metadata;
    private volatile GrpcPositionSource? _connected;

    public LazyAddinPositionSource(
        AddinHostManager addinManager,
        string addinId,
        PositionSourceMetadata metadata,
        Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig,
        Action<AddinManifest>? onManifestLearned = null,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(addinManager);
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(resolveConfig);

        _addinManager = addinManager;
        _addinId = addinId;
        _metadata = metadata;
        _resolveConfig = resolveConfig;
        _onManifestLearned = onManifestLearned;
        _loggerFactory = loggerFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public PositionSourceMetadata Metadata => _connected?.Metadata ?? _metadata;

    public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new LazyAddinSubscription(this, request);
    }

    public async Task<PositionFix?> GetCurrentPositionAsync(
        PositionSubscriptionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        await using var lease = await _addinManager
            .AcquireAsync(_addinId, AddinCapabilities.PositionProviderV1, cancellationToken)
            .ConfigureAwait(false);
        _onManifestLearned?.Invoke(lease.RuntimeManifest);
        var config = _resolveConfig(lease.ManifestFile);
        var source = new GrpcPositionSource(lease.Host, config, _loggerFactory, _timeProvider, metadata: Metadata);
        return await source.GetCurrentPositionAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private sealed class LazyAddinSubscription : IPositionSubscription
    {
        private readonly LazyAddinPositionSource _owner;
        private readonly PositionSubscriptionRequest _request;
        private readonly CancellationTokenSource _cts = new();
        private readonly Lock _gate = new();
        private Task? _startTask;
        private bool _disposed;
        private IAddinLease? _lease;
        private IPositionSubscription? _inner;
        private PositionConnectionStatus _status = PositionConnectionStatus.Connecting;

        public LazyAddinSubscription(LazyAddinPositionSource owner, PositionSubscriptionRequest request)
        {
            _owner = owner;
            _request = request;
        }

        public void Start()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _startTask ??= Task.Run(() => StartAsync(_cts.Token));
            }
        }

        public PositionConnectionStatus ConnectionStatus
        {
            get
            {
                lock (_gate)
                {
                    return _inner?.ConnectionStatus ?? _status;
                }
            }
        }

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<PositionFix>? FixReceived;
        public event EventHandler<HeadingReading>? HeadingReceived;

        private async Task StartAsync(CancellationToken ct)
        {
            try
            {
                var lease = await _owner._addinManager
                    .AcquireAsync(_owner._addinId, AddinCapabilities.PositionProviderV1, ct)
                    .ConfigureAwait(false);

                if (ct.IsCancellationRequested)
                {
                    await lease.DisposeAsync().ConfigureAwait(false);
                    return;
                }

                _owner._onManifestLearned?.Invoke(lease.RuntimeManifest);
                var config = _owner._resolveConfig(lease.ManifestFile);
                var grpc = new GrpcPositionSource(
                    lease.Host,
                    config,
                    _owner._loggerFactory,
                    _owner._timeProvider,
                    metadata: _owner.Metadata);
                _owner._connected = grpc;
                var inner = grpc.Subscribe(_request);

                lock (_gate)
                {
                    if (ct.IsCancellationRequested)
                    {
                        _ = inner.DisposeAsync();
                        _ = lease.DisposeAsync();
                        return;
                    }

                    _lease = lease;
                    _inner = inner;
                    inner.FixReceived += OnInnerFix;
                    inner.HeadingReceived += OnInnerHeading;
                    inner.ConnectionStatusChanged += OnInnerStatusChanged;
                    inner.Start();
                }

                ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Disposed before acquire completed.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                lock (_gate)
                {
                    _status = new PositionConnectionStatus
                    {
                        State = PositionConnectionState.Stopped,
                        Error = ex.Message,
                        Failure = PositionConnectionFailures.Classify(ex),
                    };
                }

                ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void OnInnerFix(object? sender, PositionFix fix) => FixReceived?.Invoke(this, fix);
        private void OnInnerHeading(object? sender, HeadingReading heading) => HeadingReceived?.Invoke(this, heading);
        private void OnInnerStatusChanged(object? sender, EventArgs e) => ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);

        public async ValueTask DisposeAsync()
        {
            Task? startTask;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                startTask = _startTask;
            }

            await _cts.CancelAsync().ConfigureAwait(false);
            try
            {
                if (startTask is not null)
                {
                    await startTask.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }

            IPositionSubscription? inner;
            IAddinLease? lease;
            lock (_gate)
            {
                inner = _inner;
                lease = _lease;
                _inner = null;
                _lease = null;
                if (inner is not null)
                {
                    inner.FixReceived -= OnInnerFix;
                    inner.HeadingReceived -= OnInnerHeading;
                    inner.ConnectionStatusChanged -= OnInnerStatusChanged;
                }
            }

            if (inner is not null)
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }

            if (lease is not null)
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }

            _cts.Dispose();
        }
    }
}
