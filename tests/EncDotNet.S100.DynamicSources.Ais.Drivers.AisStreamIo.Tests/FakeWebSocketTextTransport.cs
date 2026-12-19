using System.Threading.Channels;

namespace EncDotNet.S100.DynamicSources.Ais.Testing;

/// <summary>
/// In-process <see cref="IWebSocketTextTransport"/> for tests. Records
/// every outgoing JSON frame and yields scripted inbound frames in
/// order. Closes (yields <see langword="null"/>) when the script
/// runs out and <see cref="ScriptClose"/> has been called.
/// </summary>
/// <remarks>
/// The subscription's receive loop calls into the transport on a
/// thread-pool thread while the test reads it from another, so all
/// recorded state is guarded and tests wait on signals rather than
/// polling unsynchronized collections.
/// </remarks>
internal sealed class FakeWebSocketTextTransport : IWebSocketTextTransport
{
    /// <summary>
    /// Upper bound on any single wait. Only reached when the
    /// awaited event never happens, so it is generous enough to ride
    /// out a heavily loaded CI runner.
    /// </summary>
    public static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private readonly Channel<string?> _inbound = Channel.CreateUnbounded<string?>();
    private readonly object _gate = new();
    private readonly List<string> _outbound = new();
    private readonly List<(int Count, TaskCompletionSource Signal)> _outboundWaiters = new();
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _connectStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(int Count, TaskCompletionSource Signal)> _receiveWaiters = new();
    private readonly bool _hangConnect;
    private int _receiveCalls;

    /// <summary>Creates a transport whose connect succeeds at once.</summary>
    public FakeWebSocketTextTransport()
        : this(hangConnect: false)
    {
    }

    /// <summary>Creates a transport.</summary>
    /// <param name="hangConnect">
    /// Whether <see cref="ConnectAsync"/> never completes, even when
    /// cancelled, like a peer that never answers the handshake.
    /// </param>
    public FakeWebSocketTextTransport(bool hangConnect)
    {
        _hangConnect = hangConnect;
    }

    /// <summary>Snapshot of the frames sent so far.</summary>
    public IReadOnlyList<string> OutboundFrames
    {
        get { lock (_gate) return _outbound.ToArray(); }
    }

    public bool Disposed => _disposed.Task.IsCompleted;

    /// <summary>The endpoint of the last connect, if any.</summary>
    public Uri? Endpoint { get; private set; }

    /// <summary>The headers of the last connect, if any.</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; private set; }

    public Task ConnectAsync(Uri endpoint, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        Endpoint = endpoint;
        Headers = headers;
        _connectStarted.TrySetResult();
        return _hangConnect ? new TaskCompletionSource().Task : Task.CompletedTask;
    }

    public Task SendTextAsync(string payload, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _outbound.Add(payload);
            for (var i = _outboundWaiters.Count - 1; i >= 0; i--)
            {
                if (_outbound.Count >= _outboundWaiters[i].Count)
                {
                    _outboundWaiters[i].Signal.TrySetResult();
                    _outboundWaiters.RemoveAt(i);
                }
            }
        }
        return Task.CompletedTask;
    }

    public async Task<string?> ReceiveTextAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _receiveCalls++;
            for (var i = _receiveWaiters.Count - 1; i >= 0; i--)
            {
                if (_receiveCalls >= _receiveWaiters[i].Count)
                {
                    _receiveWaiters[i].Signal.TrySetResult();
                    _receiveWaiters.RemoveAt(i);
                }
            }
        }

        try
        {
            return await _inbound.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    public void EnqueueInbound(string frame) => _inbound.Writer.TryWrite(frame);

    public void ScriptClose() => _inbound.Writer.TryComplete();

    /// <summary>
    /// Completes once at least <paramref name="count"/> frames have
    /// been sent, and returns a snapshot of them.
    /// </summary>
    public async Task<IReadOnlyList<string>> WaitForOutboundFramesAsync(int count)
    {
        Task wait;
        lock (_gate)
        {
            if (_outbound.Count >= count) return _outbound.ToArray();
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _outboundWaiters.Add((count, signal));
            wait = signal.Task;
        }
        await wait.WaitAsync(WaitTimeout).ConfigureAwait(false);
        return OutboundFrames;
    }

    /// <summary>Completes once <see cref="ConnectAsync"/> has been called.</summary>
    public Task WaitForConnectStartedAsync() => _connectStarted.Task.WaitAsync(WaitTimeout);

    /// <summary>
    /// Completes once <see cref="ReceiveTextAsync"/> has been called at least
    /// <paramref name="count"/> times, so the caller is waiting for a frame.
    /// </summary>
    public Task WaitForReceiveCallsAsync(int count)
    {
        lock (_gate)
        {
            if (_receiveCalls >= count) return Task.CompletedTask;
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _receiveWaiters.Add((count, signal));
            return signal.Task.WaitAsync(WaitTimeout);
        }
    }

    /// <summary>Completes once the transport has been disposed.</summary>
    public Task WaitForDisposedAsync() => _disposed.Task.WaitAsync(WaitTimeout);

    public ValueTask DisposeAsync()
    {
        _inbound.Writer.TryComplete();
        _disposed.TrySetResult();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Transport factory handed to a WebSocket AIS driver.
/// Hands each created transport to the test through a channel, so the
/// test never reads a collection the receive loop is writing to.
/// </summary>
internal sealed class FakeWebSocketTextTransportFactory
{
    private readonly Channel<FakeWebSocketTextTransport> _created = Channel.CreateUnbounded<FakeWebSocketTextTransport>();
    private readonly object _gate = new();
    private int _hangingConnects;

    /// <summary>
    /// How many of the next transports hang on connect
    /// (<see cref="FakeWebSocketTextTransport(bool)"/>); set before the source connects.
    /// </summary>
    public int HangingConnects
    {
        get { lock (_gate) return _hangingConnects; }
        set { lock (_gate) _hangingConnects = value; }
    }

    public IWebSocketTextTransport Create()
    {
        bool hang;
        lock (_gate)
        {
            hang = _hangingConnects > 0;
            if (hang) _hangingConnects--;
        }

        var transport = new FakeWebSocketTextTransport(hang);
        _created.Writer.TryWrite(transport);
        return transport;
    }

    /// <summary>Takes the next transport the source has created, if there is one, without waiting.</summary>
    public bool TryNext(out FakeWebSocketTextTransport? transport) => _created.Reader.TryRead(out transport);

    /// <summary>Returns the next transport the source creates, in creation order.</summary>
    public async Task<FakeWebSocketTextTransport> NextAsync() =>
        await _created.Reader.ReadAsync().AsTask().WaitAsync(FakeWebSocketTextTransport.WaitTimeout).ConfigureAwait(false);
}
