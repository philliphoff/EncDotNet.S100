using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Core;
using EncDotNet.S100.Tests.Shared;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>The codes of <see cref="AddinErrors"/>, which are fixed, their help entries, and which one a failure gets.</summary>
public class AddinErrorsTests
{
    [Fact]
    public void The_codes_keep_their_numbers()
    {
        // People search for these, so a change here breaks their notes and links.
        Assert.Equal(Enumerable.Range(3101, 7).Select(n => $"SND{n}"), AddinErrors.All.Select(c => c.Id));
        Assert.Equal(
            AddinErrors.All,
            [
                AddinErrors.NeedsReview, AddinErrors.Changed, AddinErrors.Blocked, AddinErrors.Missing,
                AddinErrors.NotStarted, AddinErrors.Stopped, AddinErrors.Mismatch,
            ]);
    }

    [Fact]
    public void The_help_page_explains_every_code_with_its_text() => HelpPage.AssertExplains("SND31", AddinErrors.All);

    [Theory]
    [InlineData(StatusCode.Unimplemented, "SND3006")]
    [InlineData(StatusCode.DeadlineExceeded, "SND3003")]
    [InlineData(StatusCode.Unauthenticated, "SND3007")]
    [InlineData(StatusCode.PermissionDenied, "SND3007")]
    [InlineData(StatusCode.Internal, "SND3010")]
    public void The_call_s_status_gives_the_code(StatusCode status, string code) =>
        Assert.Equal(
            code,
            AddinErrors.FromCall(new RpcException(new Status(status, "why")), "https://boat-pi.local:7443", "fleet.provider.v1").Code.Id);

    [Fact]
    public void The_cause_of_a_failed_call_says_more_than_its_status()
    {
        var refused = new HttpRequestException("failed", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
        var error = AddinErrors.FromCall(
            new RpcException(new Status(StatusCode.Unavailable, "Error connecting", refused)), "https://boat-pi.local:7443", "fleet.provider.v1");

        Assert.Equal(ConnectionErrors.Unreachable, error.Code);
        Assert.Contains("boat-pi.local:7443", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AddinTrustState.Allowed, null)]
    [InlineData(AddinTrustState.Changed, "SND3102")]
    [InlineData(AddinTrustState.Denied, "SND3103")]
    [InlineData(AddinTrustState.Invalid, "SND1004")]
    public void An_add_in_s_trust_gives_the_code(AddinTrustState state, string? code) =>
        Assert.Equal(code, AddinErrors.Of(state)?.Id);
}
