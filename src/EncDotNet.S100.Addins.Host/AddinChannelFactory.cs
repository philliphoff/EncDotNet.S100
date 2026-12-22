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

    /// <summary>How long a connection to a remote endpoint may take before it fails.</summary>
    public static readonly TimeSpan RemoteConnectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Whether <see cref="CreateRemoteChannel"/> accepts an address:
    /// <c>https://</c> anywhere, or <c>http://</c> on this computer only
    /// (<c>localhost</c>, <c>127.0.0.0/8</c> or <c>[::1]</c>), because what an
    /// endpoint is sent includes its keys.
    /// </summary>
    /// <param name="address">The endpoint address.</param>
    public static bool IsAllowedRemoteAddress(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.IsAbsoluteUri
            && (address.Scheme == Uri.UriSchemeHttps
                || (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback));
    }

    /// <summary>Creates a <see cref="GrpcChannel"/> connected to a remote endpoint.</summary>
    /// <param name="address">An absolute address that <see cref="IsAllowedRemoteAddress"/> accepts.</param>
    /// <exception cref="ArgumentException">The address is relative, or unencrypted and not on this computer.</exception>
    public static GrpcChannel CreateRemoteChannel(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!address.IsAbsoluteUri)
        {
            throw new ArgumentException("Remote gRPC add-in address must be an absolute URI.", nameof(address));
        }

        if (!IsAllowedRemoteAddress(address))
        {
            throw new ArgumentException("A remote gRPC add-in address must use https, unless it is on localhost.", nameof(address));
        }

        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = RemoteConnectTimeout,
            // A redirect could lead from https back to an unencrypted address.
            AllowAutoRedirect = false,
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
