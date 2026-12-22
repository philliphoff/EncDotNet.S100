using System.Net.Sockets;
using System.Security.Authentication;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Classifies a transport exception into a <see cref="PositionConnectionFailure"/>.</summary>
public static class PositionConnectionFailures
{
    /// <summary>Returns the most specific <see cref="PositionConnectionFailure"/> described by <paramref name="exception"/>.</summary>
    /// <param name="exception">The exception thrown by a transport or driver.</param>
    public static PositionConnectionFailure Classify(Exception? exception)
    {
        var failure = PositionConnectionFailure.Unknown;
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            var found = ex switch
            {
                HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => PositionConnectionFailure.HostNotFound,
                HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => PositionConnectionFailure.Unreachable,
                HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => PositionConnectionFailure.SecureConnection,
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => PositionConnectionFailure.HostNotFound,
                SocketException { SocketErrorCode: SocketError.TimedOut } => PositionConnectionFailure.TimedOut,
                SocketException
                {
                    SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostUnreachable
                        or SocketError.NetworkUnreachable or SocketError.HostDown
                } => PositionConnectionFailure.Unreachable,
                TimeoutException => PositionConnectionFailure.TimedOut,
                UnauthorizedAccessException => PositionConnectionFailure.PermissionDenied,
                AuthenticationException when ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase)
                    => PositionConnectionFailure.UntrustedCertificate,
                AuthenticationException => PositionConnectionFailure.SecureConnection,
                _ => PositionConnectionFailure.Unknown,
            };

            if (found != PositionConnectionFailure.Unknown)
            {
                failure = found;
            }
        }

        return failure;
    }
}
