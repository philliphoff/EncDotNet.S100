using System.Globalization;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Sources;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>What the user is told about AIS inputs.</summary>
public sealed class AisInputTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    internal static AisInput Input(
        AisInputState state,
        AisInputKind kind = AisInputKind.Remote,
        AisConnectionStatus? link = null,
        int rate = 0,
        TimeSpan? lastMessageAgo = null,
        string name = "Boat Pi") => new()
        {
            Settings = new AisInputSettings { Id = name, Kind = kind, IsOn = state != AisInputState.Off },
            Name = name,
            State = state,
            Address = kind == AisInputKind.Remote ? "https://boat-pi.local:7443" : null,
            ConnectedSince = Now - TimeSpan.FromSeconds(20),
            Status = new AisProviderStatus
            {
                Kind = DynamicSourceKind.Live,
                ProviderId = name,
                DisplayName = name,
                Priority = 1,
                IsSubscribed = false,
                MessageCount = rate,
                MessagesInLastMinute = rate,
                LastReceivedAt = lastMessageAgo is { } ago ? Now - ago : null,
                Connection = link ?? AisConnectionStatus.Connected,
            },
        };

    private static string Format(string format, params object[] values) => string.Format(CultureInfo.CurrentCulture, format, values);

    [Fact]
    public void States_say_their_rate_age_countdown_and_attempts()
    {
        Assert.Equal(Strings.AisInputs_State_ReceivingRate.Format(1840), AisInputText.State(Input(AisInputState.Receiving, rate: 1840), Now, Now));
        Assert.Equal(Strings.AisInputs_State_ReceivingRate.Format(1), AisInputText.State(Input(AisInputState.Receiving, rate: 1), Now, Now));
        Assert.Equal(
            Format(Strings.AisInputs_State_QuietFormat, SourceStatus.Age(TimeSpan.FromMinutes(6))),
            AisInputText.State(Input(AisInputState.Quiet, lastMessageAgo: TimeSpan.FromMinutes(6)), Now, Now));
        Assert.Equal(
            Format(Strings.AisInputs_State_QuietFormat, Format(Strings.AisInputs_Seconds, 20)),
            AisInputText.State(Input(AisInputState.Quiet), Now, Now));

        var retry = new AisConnectionStatus { State = AisConnectionState.WaitingToRetry, RetryAt = Now + TimeSpan.FromSeconds(11.2), Error = "x" };
        Assert.Equal(
            Format(Strings.AisInputs_State_RetryingFormat, Format(Strings.AisInputs_Seconds, 12)),
            AisInputText.State(Input(AisInputState.Retrying, link: retry), Now, Now));
        Assert.Equal(Strings.AisInputs_State_RetryingNow, AisInputText.State(Input(AisInputState.Retrying, link: retry), Now, Now + TimeSpan.FromSeconds(12)));

        var restarts = new AisConnectionStatus { State = AisConnectionState.Restarting, RestartAttempt = 2, MaxRestartAttempts = 5 };
        Assert.Equal(Format(Strings.AisInputs_State_RestartingFormat, 2, 5), AisInputText.State(Input(AisInputState.Restarting, link: restarts), Now, Now));
        Assert.Equal(
            Strings.AisInputs_State_StoppedAfterRestarts.Format(5),
            AisInputText.State(Input(AisInputState.Stopped, link: restarts with { State = AisConnectionState.Stopped, RestartAttempt = 5 }), Now, Now));
        Assert.Equal(
            Strings.AisInputs_State_Stopped,
            AisInputText.State(Input(AisInputState.Stopped, link: restarts with { State = AisConnectionState.Stopped, RestartAttempt = 0 }), Now, Now));
        Assert.Equal(Format(Strings.AisInputs_State_WaitingForZoomFormat, 50), AisInputText.State(Input(AisInputState.WaitingForZoom, AisInputKind.AisStream), Now, Now));
    }

    [Fact]
    public void Every_state_has_its_own_name_without_numbers()
    {
        var names = Enum.GetValues<AisInputState>().Select(AisInputText.Name).ToArray();
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        Assert.All(names, n => Assert.DoesNotContain(n, char.IsDigit));
    }

    [Fact]
    public void Failures_are_explained_and_unknown_ones_keep_their_own_words()
    {
        var link = new AisConnectionStatus
        {
            State = AisConnectionState.WaitingToRetry,
            Error = "raw words",
            Failure = new CodedError(ConnectionErrors.CertificateUntrusted, "boat-pi.local"),
        };
        Assert.Equal(Strings.AisInputs_Problem_Certificate, AisInputText.Problem(Input(AisInputState.Retrying, link: link)));
        Assert.Equal(ConnectionErrors.CertificateUntrusted, AisInputText.Error(Input(AisInputState.Retrying, link: link))?.Code);
        Assert.Equal(
            "No computer named boat-pi.local was found. Check the address.",
            AisInputText.Problem(Input(AisInputState.Retrying, link: link with { Failure = new CodedError(ConnectionErrors.HostNotFound, "boat-pi.local") })));
        Assert.Contains(
            "raw words",
            AisInputText.Problem(Input(AisInputState.Retrying, link: link with { Failure = new CodedError(ConnectionErrors.Failed).WithDetail("raw words") })),
            StringComparison.Ordinal);
        Assert.Null(AisInputText.Problem(Input(AisInputState.Receiving)));
        Assert.Null(AisInputText.Problem(Input(AisInputState.Off)));
    }

    [Fact]
    public void The_summary_counts_the_inputs_that_are_on()
    {
        Assert.Equal((Strings.AisInputs_Summary_NoneYet, LibraryNodeStatusKind.None), AisInputText.Summary([], null));
        Assert.Equal((Strings.AisInputs_Summary_NoneOn, LibraryNodeStatusKind.None), AisInputText.Summary([Input(AisInputState.Off)], null));
        Assert.Equal(
            (Strings.AisInputs_State_Receiving, LibraryNodeStatusKind.Ok),
            AisInputText.Summary([Input(AisInputState.Receiving), Input(AisInputState.Off)], null));

        AisInput[] mixed = [Input(AisInputState.Receiving), Input(AisInputState.Quiet), Input(AisInputState.Retrying), Input(AisInputState.Off)];
        var receiving = Strings.AisInputs_Summary_Receiving.Format(3, 1);
        Assert.Equal((Strings.AisInputs_Summary_Failing.Format(1, receiving), LibraryNodeStatusKind.Warning), AisInputText.Summary(mixed, null));
        Assert.Equal(SourceStatusKind.Live, AisInputText.RowStatus(mixed, null, []).Kind);
        Assert.Equal(SourceStatusKind.Failed, AisInputText.RowStatus([Input(AisInputState.Stopped)], null, []).Kind);
        Assert.Equal(SourceStatusKind.NeedsSettings, AisInputText.RowStatus([], null, []).Kind);
    }
}
