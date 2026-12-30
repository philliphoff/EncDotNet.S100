using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using EncDotNet.S100.Timing;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>Messages from UDP datagrams, one message to a datagram.</summary>
public sealed class UdpSonarTransport : ISonarPingTransport
{
    private readonly IPEndPoint _endPoint;
    private readonly TimeProvider _time;

    /// <summary>Creates a transport listening on a port.</summary>
    /// <param name="port">The UDP port; 0 picks a free one (see <see cref="BoundPort"/>).</param>
    /// <param name="timeProvider">The clock arrivals are timed on.</param>
    /// <param name="address">The local address to listen on; <see langword="null"/> for every interface.</param>
    public UdpSonarTransport(int port, TimeProvider timeProvider, IPAddress? address = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _endPoint = new IPEndPoint(address ?? IPAddress.Any, port);
        _time = timeProvider;
    }

    /// <inheritdoc />
    public string Description => $"udp://{_endPoint}";

    /// <inheritdoc />
    public bool IsLive => true;

    /// <summary>The port being listened on while reading; useful with port 0.</summary>
    public int? BoundPort { get; private set; }

    /// <inheritdoc />
    public async IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var client = new UdpClient(_endPoint);
        BoundPort = (client.Client.LocalEndPoint as IPEndPoint)?.Port;
        try
        {
            opened?.Invoke();
            while (true)
            {
                var result = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                yield return new SonarPacket(result.Buffer, _time.GetUtcNow());
            }
        }
        finally
        {
            BoundPort = null;
        }
    }
}

/// <summary>
/// Messages cut from a byte stream the caller opens: a TCP connection
/// (<see cref="ForTcp"/>), a serial port's <c>BaseStream</c>, a pipe.
/// </summary>
/// <remarks>
/// The stream ending, and nothing arriving for the idle timeout, both count as
/// a dropped connection: a network sonar that loses power leaves a TCP
/// connection that never reports an error.
/// </remarks>
public sealed class StreamSonarTransport : ISonarPingTransport
{
    // Larger than any message: the biggest SonarPingFrame is 1.6 MB.
    private const int MaxBufferLength = 4 * 1024 * 1024;

    private readonly Func<CancellationToken, ValueTask<Stream>> _open;
    private readonly ISonarStreamFramer _framer;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeProvider _time;

    /// <summary>Creates a transport that opens a stream for each enumeration and disposes it after.</summary>
    /// <param name="open">Opens the stream.</param>
    /// <param name="framer">Cuts the stream into messages.</param>
    /// <param name="description">The description, e.g. <c>COM3</c>.</param>
    /// <param name="timeProvider">The clock arrivals and the idle timeout are timed on.</param>
    /// <param name="idleTimeout">How long to wait for bytes before giving the connection up; <see langword="null"/> for 30 seconds.</param>
    public StreamSonarTransport(
        Func<CancellationToken, ValueTask<Stream>> open,
        ISonarStreamFramer framer,
        string description,
        TimeProvider timeProvider,
        TimeSpan? idleTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(framer);
        ArgumentException.ThrowIfNullOrEmpty(description);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _open = open;
        _framer = framer;
        _time = timeProvider;
        _idleTimeout = idleTimeout ?? TimeSpan.FromSeconds(30);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_idleTimeout, TimeSpan.Zero, nameof(idleTimeout));
        Description = description;
    }

    /// <inheritdoc />
    public string Description { get; }

    /// <inheritdoc />
    public bool IsLive => true;

    /// <summary>Messages from a TCP server.</summary>
    /// <param name="host">The server's name or address.</param>
    /// <param name="port">The server's port.</param>
    /// <param name="framer">Cuts the stream into messages.</param>
    /// <param name="timeProvider">The clock arrivals and the idle timeout are timed on.</param>
    /// <param name="idleTimeout">How long to wait for bytes before giving the connection up; <see langword="null"/> for 30 seconds.</param>
    /// <returns>The transport.</returns>
    public static StreamSonarTransport ForTcp(string host, int port, ISonarStreamFramer framer, TimeProvider timeProvider, TimeSpan? idleTimeout = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        return new StreamSonarTransport(Connect, framer, $"tcp://{host}:{port}", timeProvider, idleTimeout);

        async ValueTask<Stream> Connect(CancellationToken cancellationToken)
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var stream = await _open(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            opened?.Invoke();
            var buffer = new byte[64 * 1024];
            var filled = 0;
            while (true)
            {
                var read = await ReadAsync(stream, buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    yield break;
                }

                filled += read;
                var received = _time.GetUtcNow();
                var start = 0;
                while (start < filled)
                {
                    var scan = _framer.Scan(buffer.AsSpan(start, filled - start));
                    if (scan.FrameLength > 0)
                    {
                        yield return new SonarPacket(buffer.AsSpan(start + scan.FrameStart, scan.FrameLength).ToArray(), received);
                    }

                    start += scan.Consumed;
                    if (scan.FrameLength == 0)
                    {
                        break;
                    }
                }

                filled -= start;
                buffer.AsSpan(start, filled).CopyTo(buffer);
                if (filled == buffer.Length)
                {
                    if (buffer.Length >= MaxBufferLength)
                    {
                        throw new IOException($"{Description} sent {MaxBufferLength} bytes without a whole message.");
                    }

                    Array.Resize(ref buffer, buffer.Length * 2);
                }
            }
        }
    }

    private async ValueTask<int> ReadAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        using var idle = new CancellationTokenSource(_idleTimeout, _time.GetRealTime());
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, idle.Token);
        try
        {
            return await stream.ReadAsync(buffer, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException($"{Description} sent nothing for {_idleTimeout.TotalSeconds:0} s.");
        }
    }
}
