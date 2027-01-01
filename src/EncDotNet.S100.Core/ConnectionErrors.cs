using System.Net;
using System.Net.Sockets;
using System.Resources;
using System.Security.Authentication;

namespace EncDotNet.S100.Core;

/// <summary>
/// The error codes of connections: live sources, downloads and remote
/// endpoints. <see cref="From"/> chooses the code of a failed connection.
/// </summary>
/// <remarks>The codes are fixed: don't renumber one, or use it for another error.</remarks>
public static class ConnectionErrors
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Core.ErrorText", typeof(ConnectionErrors).Assembly);

    /// <summary><c>SND3001</c>: an address's host name isn't known.</summary>
    public static ErrorCode HostNotFound { get; } = new(3001, Text, saysEnough: true);

    /// <summary><c>SND3002</c>: nothing accepts a connection at an address.</summary>
    public static ErrorCode Unreachable { get; } = new(3002, Text, saysEnough: true);

    /// <summary><c>SND3003</c>: a server didn't answer in time.</summary>
    public static ErrorCode TimedOut { get; } = new(3003, Text, saysEnough: true);

    /// <summary><c>SND3004</c>: this computer doesn't trust a server's certificate.</summary>
    public static ErrorCode CertificateUntrusted { get; } = new(3004, Text, saysEnough: true);

    /// <summary><c>SND3005</c>: a server answered, but not with TLS.</summary>
    public static ErrorCode NotSecure { get; } = new(3005, Text, saysEnough: true);

    /// <summary><c>SND3006</c>: an endpoint answered, but it lacks the service that was asked for.</summary>
    public static ErrorCode NotOffered { get; } = new(3006, Text, saysEnough: true);

    /// <summary><c>SND3007</c>: a service refused the key, token or password.</summary>
    public static ErrorCode KeyRefused { get; } = new(3007, Text, saysEnough: true);

    /// <summary><c>SND3008</c>: a web server refused access (HTTP 401 or 403).</summary>
    public static ErrorCode AccessRefused { get; } = new(3008, Text, saysEnough: true);

    /// <summary><c>SND3009</c>: a web server answered with another HTTP error.</summary>
    public static ErrorCode ServerError { get; } = new(3009, Text, saysEnough: true);

    /// <summary><c>SND3010</c>: a connection failed in a way that has no code of its own.</summary>
    public static ErrorCode Failed { get; } = new(3010, Text);

    /// <summary><c>SND3011</c>: a source says that it has a problem.</summary>
    public static ErrorCode ReportedBySource { get; } = new(3011, Text);

    /// <summary><c>SND3012</c>: the operating system or the source doesn't allow using it.</summary>
    public static ErrorCode NoPermission { get; } = new(3012, Text);

    /// <summary><c>SND3013</c>: a source can't be used on this computer, or isn't connected.</summary>
    public static ErrorCode Unavailable { get; } = new(3013, Text);

    /// <summary><c>SND3014</c>: this computer has no store for keys and passwords.</summary>
    public static ErrorCode NoSecretStore { get; } = new(3014, Text);

    /// <summary><c>SND3015</c>: this computer's store for keys and passwords failed.</summary>
    public static ErrorCode SecretNotSaved { get; } = new(3015, Text);

    /// <summary><c>SND3016</c>: a setting that a source needs has no value.</summary>
    public static ErrorCode SettingMissing { get; } = new(3016, Text);

    /// <summary><c>SND3017</c>: a source's address is missing, or can't be one.</summary>
    public static ErrorCode AddressInvalid { get; } = new(3017, Text);

    /// <summary><c>SND3018</c>: an address of another computer doesn't use https.</summary>
    public static ErrorCode HttpsNeeded { get; } = new(3018, Text);

    /// <summary><c>SND3019</c>: a web server has nothing at an address (HTTP 404 or 410).</summary>
    public static ErrorCode NothingThere { get; } = new(3019, Text, saysEnough: true);

    /// <summary>Every code, in order.</summary>
    public static IReadOnlyList<ErrorCode> All { get; } =
    [
        HostNotFound, Unreachable, TimedOut, CertificateUntrusted, NotSecure, NotOffered, KeyRefused, AccessRefused,
        ServerError, Failed, ReportedBySource, NoPermission, Unavailable, NoSecretStore, SecretNotSaved,
        SettingMissing, AddressInvalid, HttpsNeeded, NothingThere,
    ];

    /// <summary>
    /// Gives a failed connection a code, with the exception's message as the
    /// technical reason. An exception about something else, such as a
    /// recording that isn't there, gets the code that <see cref="CodedError.From"/>
    /// gives it, and an unknown one <see cref="Failed"/>.
    /// </summary>
    /// <param name="exception">What the connection threw.</param>
    /// <param name="address">The address that was tried, or a name for it.</param>
    public static CodedError From(Exception exception, string address)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(address);

        // The innermost cause says most, so a later one replaces an earlier one.
        ErrorCode? code = null;
        HttpStatusCode? status = null;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is ICodedException)
                return CodedError.From(exception);
            if (CodeOf(current) is { } found && (code is null || found != Failed))
                code = found;
            status = (current as HttpRequestException)?.StatusCode ?? status;
        }

        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return Of(AccessRefused, address, exception.Message);
        if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            return Of(NothingThere, address, exception.Message);
        if (status is { } answered)
            return new CodedError(ServerError, HostOf(address), $"{(int)answered} {answered}").WithDetail(exception.Message);
        if (code is not null)
            return Of(code, address, exception.Message);

        // A recording that isn't there is still a file's error. A dropped stream is not.
        var error = CodedError.From(exception);
        return error.Code == FileErrors.ReadWriteFailed || error.Code == FileErrors.Unexpected
            ? new CodedError(Failed).WithDetail(exception.Message)
            : error;
    }

    /// <summary>A failed connection whose code is already known.</summary>
    /// <param name="code">One of <see cref="All"/> whose text has at most the address in it.</param>
    /// <param name="address">The address that was tried, or a name for it.</param>
    /// <param name="detail">The technical reason in English, if there is one.</param>
    public static CodedError Of(ErrorCode code, string address, string? detail = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(address);
        return new CodedError(code, code == Unreachable ? address.TrimEnd('/') : HostOf(address)).WithDetail(detail);
    }

    /// <summary>The code of one exception of a chain, or <see langword="null"/> when it isn't about a connection.</summary>
    internal static ErrorCode? CodeOf(Exception exception) => exception switch
    {
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => HostNotFound,
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => Unreachable,
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => NotSecure,
        HttpRequestException => Failed,
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => HostNotFound,
        SocketException { SocketErrorCode: SocketError.TimedOut } => TimedOut,
        SocketException
        {
            SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostUnreachable
                or SocketError.NetworkUnreachable or SocketError.HostDown
        } => Unreachable,
        SocketException => Failed,
        TimeoutException => TimedOut,
        // HttpClient reports its own timeout as a cancellation.
        TaskCanceledException => TimedOut,
        // SslStream has no other way to tell a certificate it refused from a failed handshake.
        AuthenticationException when exception.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase) => CertificateUntrusted,
        AuthenticationException => NotSecure,
        _ => null,
    };

    private static string HostOf(string address)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            return uri.Host;
        // "host:port" parses as a scheme and a path.
        var colon = address.LastIndexOf(':');
        return colon > 0 && ushort.TryParse(address.AsSpan(colon + 1), out _) ? address[..colon] : address;
    }
}
