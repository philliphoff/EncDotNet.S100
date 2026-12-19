using System.Net.WebSockets;
using System.Text;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// The <see cref="IWebSocketTextTransport"/> of a real connection: a thin
/// wrapper around <see cref="ClientWebSocket"/> that reassembles fragmented
/// text frames before yielding them.
/// </summary>
public sealed class ClientWebSocketTextTransport : IWebSocketTextTransport
{
    private readonly Func<ClientWebSocket> _factory;
    private ClientWebSocket? _socket;

    /// <summary>
    /// How long the default socket waits for the peer to answer a keep-alive
    /// ping before it fails the connection: 30 s.
    /// </summary>
    public static TimeSpan DefaultKeepAliveTimeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Creates a transport that produces a new socket from
    /// <see cref="CreateDefaultSocket"/> on each <see cref="ConnectAsync"/>.
    /// </summary>
    public ClientWebSocketTextTransport()
        : this(CreateDefaultSocket)
    {
    }

    /// <summary>
    /// Creates a transport with a caller-supplied factory, such as
    /// one that sets a proxy.
    /// </summary>
    /// <param name="factory">Creates the socket for each connect.</param>
    public ClientWebSocketTextTransport(Func<ClientWebSocket> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <summary>
    /// Creates the socket a transport uses by default: a
    /// <see cref="ClientWebSocket"/> that pings the peer every 30 s and
    /// fails the connection if a ping goes unanswered for
    /// <see cref="DefaultKeepAliveTimeout"/>, so a half-open connection
    /// ends a pending receive instead of leaving it waiting forever. A custom
    /// factory can start from this socket.
    /// </summary>
    public static ClientWebSocket CreateDefaultSocket()
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        socket.Options.KeepAliveTimeout = DefaultKeepAliveTimeout;
        return socket;
    }

    /// <inheritdoc />
    public async Task ConnectAsync(Uri endpoint, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(headers);
        if (_socket is { State: WebSocketState.Open or WebSocketState.Connecting })
        {
            throw new InvalidOperationException("Transport is already connected.");
        }
        var socket = _factory();
        try
        {
            foreach (var (name, value) in headers)
            {
                socket.Options.SetRequestHeader(name, value);
            }

            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        _socket = socket;
    }

    /// <inheritdoc />
    public async Task SendTextAsync(string payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var socket = _socket ?? throw new InvalidOperationException("Not connected.");
        var bytes = Encoding.UTF8.GetBytes(payload);
        await socket.SendAsync(
            new ArraySegment<byte>(bytes),
            WebSocketMessageType.Text,
            endOfMessage: true,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string?> ReceiveTextAsync(CancellationToken cancellationToken)
    {
        var socket = _socket ?? throw new InvalidOperationException("Not connected.");
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (WebSocketException)
            {
                return null;
            }

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_socket is null) return;
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                // Bound the close handshake — if the peer is wedged
                // we don't want Dispose to hang the host process.
                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseAsync(
                    WebSocketCloseStatus.NormalClosure,
                    statusDescription: null,
                    closeCts.Token).ConfigureAwait(false);
            }
        }
        catch (WebSocketException)
        {
            // Already-broken sockets — drop quietly on dispose.
        }
        catch (OperationCanceledException)
        {
            // Close-handshake timed out — drop into Dispose() below
            // which will Abort the underlying socket.
        }
        _socket.Dispose();
        _socket = null;
    }
}
