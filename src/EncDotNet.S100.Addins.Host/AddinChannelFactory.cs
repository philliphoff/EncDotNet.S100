using System.Net.Sockets;
using Grpc.Net.Client;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Creates <see cref="GrpcChannel"/> instances for local Unix Domain Socket
/// (UDS) add-ins and remote HTTP/2 gRPC endpoints.
/// </summary>
public static class AddinChannelFactory
{
    /// <summary>
    /// Creates a <see cref="GrpcChannel"/> connected to a local Unix Domain
    /// Socket at <paramref name="socketPath"/> (supported on Linux, macOS, and
    /// Windows 10/11).
    /// </summary>
    /// <param name="socketPath">Full path of the Unix Domain Socket file.</param>
    public static GrpcChannel CreateUnixSocketChannel(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var endpoint = new UnixDomainSocketEndPoint(socketPath);
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, cancellationToken) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
            PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan,
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            EnableMultipleHttp2Connections = true,
        };

        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = handler,
            DisposeHttpClient = true,
        });
    }

    /// <summary>Creates a <see cref="GrpcChannel"/> connected to a remote HTTP/2 or HTTPS endpoint.</summary>
    /// <param name="address">Absolute <c>http://</c> or <c>https://</c> endpoint URI.</param>
    public static GrpcChannel CreateRemoteChannel(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!address.IsAbsoluteUri)
        {
            throw new ArgumentException("Remote gRPC add-in address must be an absolute URI.", nameof(address));
        }

        var handler = new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan,
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            EnableMultipleHttp2Connections = true,
        };

        return GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            HttpHandler = handler,
            DisposeHttpClient = true,
        });
    }
}
