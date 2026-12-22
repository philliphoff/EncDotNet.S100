using System.Net.Sockets;
using System.Security.Authentication;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>Works out an <see cref="AisConnectionFailure"/> from what a transport threw.</summary>
public static class AisConnectionFailures
{
    /// <summary>The failure that <paramref name="exception"/>, or what caused it, describes.</summary>
    /// <param name="exception">What the transport threw.</param>
    public static AisConnectionFailure Classify(Exception? exception)
    {
        var failure = AisConnectionFailure.Unknown;
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            // The innermost cause says most, so a later one replaces an earlier one.
            var found = ex switch
            {
                HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => AisConnectionFailure.HostNotFound,
                HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => AisConnectionFailure.Unreachable,
                HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => AisConnectionFailure.SecureConnection,
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => AisConnectionFailure.HostNotFound,
                SocketException { SocketErrorCode: SocketError.TimedOut } => AisConnectionFailure.TimedOut,
                SocketException
                {
                    SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostUnreachable
                        or SocketError.NetworkUnreachable or SocketError.HostDown
                } => AisConnectionFailure.Unreachable,
                TimeoutException => AisConnectionFailure.TimedOut,
                // SslStream has no other way to tell a certificate it refused from a failed handshake.
                AuthenticationException when ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase)
                    => AisConnectionFailure.UntrustedCertificate,
                AuthenticationException => AisConnectionFailure.SecureConnection,
                _ => AisConnectionFailure.Unknown,
            };
            if (found != AisConnectionFailure.Unknown)
            {
                failure = found;
            }
        }

        return failure;
    }
}
