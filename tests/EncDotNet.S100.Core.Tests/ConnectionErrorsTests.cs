using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using EncDotNet.S100.Tests.Shared;

namespace EncDotNet.S100.Core.Tests;

/// <summary>The codes of <see cref="ConnectionErrors"/>, which are fixed, their help entries, and which one a failure gets.</summary>
public class ConnectionErrorsTests
{
    [Fact]
    public void The_codes_keep_their_numbers()
    {
        // People search for these, so a change here breaks their notes and links.
        Assert.Equal(Enumerable.Range(3001, 19).Select(n => $"SND{n}"), ConnectionErrors.All.Select(c => c.Id));
        Assert.Equal(
            ConnectionErrors.All,
            [
                ConnectionErrors.HostNotFound, ConnectionErrors.Unreachable, ConnectionErrors.TimedOut, ConnectionErrors.CertificateUntrusted,
                ConnectionErrors.NotSecure, ConnectionErrors.NotOffered, ConnectionErrors.KeyRefused, ConnectionErrors.AccessRefused,
                ConnectionErrors.ServerError, ConnectionErrors.Failed, ConnectionErrors.ReportedBySource, ConnectionErrors.NoPermission,
                ConnectionErrors.Unavailable, ConnectionErrors.NoSecretStore, ConnectionErrors.SecretNotSaved, ConnectionErrors.SettingMissing,
                ConnectionErrors.AddressInvalid, ConnectionErrors.HttpsNeeded, ConnectionErrors.NothingThere,
            ]);
    }

    [Fact]
    public void The_help_page_explains_every_code_with_its_text() => HelpPage.AssertExplains("SND30", ConnectionErrors.All);

    public static TheoryData<Exception, string> Failures => new()
    {
        { new HttpRequestException(HttpRequestError.NameResolutionError), "SND3001" },
        { new SocketException((int)SocketError.HostNotFound), "SND3001" },
        { new HttpRequestException(HttpRequestError.ConnectionError), "SND3002" },
        { new HttpRequestException("failed", new SocketException((int)SocketError.ConnectionRefused)), "SND3002" },
        { new TaskCanceledException("timed out"), "SND3003" },
        { new HttpRequestException(HttpRequestError.SecureConnectionError, "tls", new AuthenticationException("The remote certificate is invalid.")), "SND3004" },
        { new HttpRequestException(HttpRequestError.SecureConnectionError, "tls", new AuthenticationException("bad frame")), "SND3005" },
        { new HttpRequestException("no", null, HttpStatusCode.Unauthorized), "SND3008" },
        { new HttpRequestException("no", null, HttpStatusCode.Forbidden), "SND3008" },
        { new HttpRequestException("no", null, HttpStatusCode.ServiceUnavailable), "SND3009" },
        { new HttpRequestException("no", null, HttpStatusCode.NotFound), "SND3019" },
        { new HttpRequestException("no"), "SND3010" },
        { new IOException("dropped"), "SND3010" },
        { new InvalidOperationException("odd"), "SND3010" },
        { new InvalidDataException("not JSON"), "SND1004" },
        { new FileNotFoundException("no recording"), "SND1001" },
        { new CodedException(new CodedError(ConnectionErrors.KeyRefused)), "SND3007" },
    };

    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public void The_failure_gives_the_code(Exception exception, string code) =>
        Assert.Equal(code, ConnectionErrors.From(exception, "https://charts.example.com:8443/feed.json").Code.Id);

    [Fact]
    public void The_text_names_the_host_and_keeps_the_technical_reason()
    {
        var error = ConnectionErrors.From(new HttpRequestException("GET failed", null, HttpStatusCode.ServiceUnavailable), "https://charts.example.com/feed.json");

        Assert.Equal("charts.example.com answered with an error: 503 ServiceUnavailable.", error.Message);
        Assert.Equal("GET failed", error.Detail);
        Assert.Equal("SND3009: charts.example.com answered with an error: 503 ServiceUnavailable. (GET failed)", error.ToString());
        Assert.Equal(
            "Nothing answers at 192.0.2.7:10110. Check that it's running and the address is right.",
            ConnectionErrors.Of(ConnectionErrors.Unreachable, "192.0.2.7:10110").Message);
        Assert.Equal("192.0.2.7 didn't answer in time.", ConnectionErrors.Of(ConnectionErrors.TimedOut, "192.0.2.7:10110").Message);
    }

    [Fact]
    public void Two_errors_with_the_same_code_values_and_reason_are_equal()
    {
        static CodedError Error(string detail) => new CodedError(ConnectionErrors.HostNotFound, "boat-pi.local").WithDetail(detail);

        Assert.Equal(Error("a"), Error("a"));
        Assert.Equal(Error("a").GetHashCode(), Error("a").GetHashCode());
        Assert.NotEqual(Error("a"), Error("b"));
        Assert.NotEqual(Error("a"), new CodedError(ConnectionErrors.HostNotFound, "other").WithDetail("a"));
    }

    [Fact]
    public void A_coded_exception_keeps_its_error()
    {
        var error = new CodedError(ConnectionErrors.ReportedBySource).WithDetail("No fix");
        var exception = new CodedException(error);

        Assert.Equal("SND3011: The source reported a problem. (No fix)", exception.Message);
        Assert.Equal(error, CodedError.From(new InvalidOperationException("outer", exception)));
    }
}
