using System.Globalization;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Services.Sources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>The words for what the AIS inputs are doing.</summary>
internal static class AisInputText
{
    /// <summary>An input's state with its rate, age or countdown, such as "Receiving · 312 messages/min".</summary>
    /// <param name="input">The input.</param>
    /// <param name="now">The operational time.</param>
    /// <param name="realNow">The real time, which reconnecting follows.</param>
    public static string State(AisInput input, DateTimeOffset now, DateTimeOffset realNow)
    {
        ArgumentNullException.ThrowIfNull(input);
        var link = input.Status.Connection;
        switch (input.State)
        {
            case AisInputState.WaitingForZoom when AisInputService.SpanOf(input.Settings) is > 0 and var span:
                return Format(Strings.AisInputs_State_WaitingForZoomFormat, span);
            case AisInputState.Receiving:
                return Strings.AisInputs_State_ReceivingRate.Format(input.Status.MessagesInLastMinute);
            case AisInputState.Quiet when (input.Status.LastReceivedAt ?? input.ConnectedSince) is { } since:
                return Format(Strings.AisInputs_State_QuietFormat, Duration(now - since));
            case AisInputState.Retrying:
                return link.RetryAt is { } retryAt && retryAt > realNow
                    ? Format(Strings.AisInputs_State_RetryingFormat, Duration(retryAt - realNow))
                    : Strings.AisInputs_State_RetryingNow;
            case AisInputState.Restarting when link.MaxRestartAttempts > 0:
                return Format(Strings.AisInputs_State_RestartingFormat, link.RestartAttempt, link.MaxRestartAttempts);
            case AisInputState.Stopped when link.RestartAttempt > 1:
                return Strings.AisInputs_State_StoppedAfterRestarts.Format(link.RestartAttempt);
            default:
                return Name(input.State);
        }
    }

    /// <summary>A state without numbers, so a screen reader isn't told of every second.</summary>
    /// <param name="state">The state.</param>
    public static string Name(AisInputState state) => state switch
    {
        AisInputState.Held => Strings.InputSet_State_Held,
        AisInputState.NotOnMap => Strings.AisInputs_State_NotOnMap,
        AisInputState.Connecting => Strings.AisInputs_State_Connecting,
        AisInputState.WaitingForZoom => Strings.AisInputs_State_WaitingForZoom,
        AisInputState.Receiving => Strings.AisInputs_State_Receiving,
        AisInputState.Quiet => Strings.AisInputs_State_Quiet,
        AisInputState.Retrying => Strings.AisInputs_State_Retrying,
        AisInputState.Restarting => Strings.AisInputs_State_Restarting,
        AisInputState.Stopped => Strings.AisInputs_State_Stopped,
        AisInputState.KeyNeeded => Strings.AisInputs_State_KeyNeeded,
        AisInputState.NeedsSettings => Strings.AisInputs_State_NeedsSettings,
        AisInputState.NeedsHttps => Strings.AisInputs_State_NeedsHttps,
        AisInputState.NeedsReview => Strings.AisInputs_State_NeedsReview,
        AisInputState.Changed => Strings.AisInputs_State_Changed,
        AisInputState.Blocked => Strings.AisInputs_State_Blocked,
        _ => Strings.AisInputs_State_Off,
    };

    /// <summary>What's wrong with an input and what to do about it, or <see langword="null"/> when nothing is.</summary>
    /// <param name="input">The input.</param>
    public static string? Problem(AisInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var link = input.Status.Connection;
        switch (input.State)
        {
            // Subscribed, so it had a key and the service refused it.
            case AisInputState.KeyNeeded when input.Status.IsSubscribed:
                return Strings.AisInput_KeyRefused;
            case AisInputState.KeyNeeded or AisInputState.NeedsSettings or AisInputState.NeedsHttps:
                return link.Error;
            case AisInputState.NeedsReview:
                return Strings.AisInputs_Problem_NeedsReview;
            case AisInputState.Changed:
                return Strings.AisInputs_Problem_Changed;
            case AisInputState.Blocked:
                return Strings.AisInputs_Problem_Blocked;
            case AisInputState.Retrying or AisInputState.Restarting or AisInputState.Stopped:
                return link.Failure == AisConnectionFailure.UntrustedCertificate
                    ? Strings.AisInputs_Problem_Certificate
                    : Failure(link.Failure, link.Error, input.Address ?? input.Name);
            default:
                return null;
        }
    }

    /// <summary>Why a connection failed, in a sentence.</summary>
    /// <param name="failure">The kind of failure.</param>
    /// <param name="error">The failure in the transport's words, used when the kind isn't known.</param>
    /// <param name="address">The address, or a name for what was tried.</param>
    public static string Failure(AisConnectionFailure failure, string? error, string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var host = Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : address;
        return failure switch
        {
            AisConnectionFailure.HostNotFound => Format(Strings.AisInputs_Problem_HostNotFoundFormat, host),
            AisConnectionFailure.Unreachable => Format(Strings.AisInputs_Problem_UnreachableFormat, address.TrimEnd('/')),
            AisConnectionFailure.TimedOut => Format(Strings.AisInputs_Problem_TimedOutFormat, host),
            AisConnectionFailure.UntrustedCertificate => Format(Strings.AisInputs_Problem_CertificateFormat, host),
            AisConnectionFailure.SecureConnection => Format(Strings.AisInputs_Problem_SecureFormat, host),
            AisConnectionFailure.NotOffered => Format(Strings.AisInputs_Problem_NotOfferedFormat, host),
            _ => string.IsNullOrWhiteSpace(error) ? Strings.AisInputs_Problem_Unknown : error,
        };
    }

    /// <summary>One line for all inputs, such as "2 of 5 inputs receiving · 1 not connecting".</summary>
    /// <param name="inputs">The inputs.</param>
    /// <param name="set">The applied input set, or <see langword="null"/>.</param>
    public static (string Text, LibraryNodeStatusKind Kind) Summary(IReadOnlyList<AisInput> inputs, InputSet? set)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (set is { Replaces: true })
        {
            return (Format(Strings.InputSet_SummaryFormat, set.Name), LibraryNodeStatusKind.None);
        }

        if (inputs.Count == 0)
        {
            return (Strings.AisInputs_Summary_NoneYet, LibraryNodeStatusKind.None);
        }

        var on = inputs.Where(i => i.IsOn).ToArray();
        if (on.Length == 0)
        {
            return (Strings.AisInputs_Summary_NoneOn, LibraryNodeStatusKind.None);
        }

        var receiving = on.Count(i => i.State == AisInputState.Receiving);
        var restarting = on.Count(i => i.State == AisInputState.Restarting);
        var failing = on.Count(i => IsFailing(i.State)) - restarting;
        var waiting = on.Count(i => NeedsAttention(i.State));
        var kind = failing == on.Length ? LibraryNodeStatusKind.Error
            : failing + restarting + waiting > 0 ? LibraryNodeStatusKind.Warning
            : receiving > 0 ? LibraryNodeStatusKind.Ok
            : LibraryNodeStatusKind.None;
        if (on is [var only])
        {
            return (Name(only.State), kind);
        }

        var text = Strings.AisInputs_Summary_Receiving.Format(on.Length, receiving);
        if (failing > 0)
        {
            text = Format(Strings.AisInputs_Summary_FailingFormat, text, failing);
        }

        if (waiting > 0)
        {
            text = Format(Strings.AisInputs_Summary_AttentionFormat, text, waiting);
        }

        return (text, kind);
    }

    /// <summary>What the AIS targets row in the Datasets panel says.</summary>
    /// <param name="inputs">The inputs.</param>
    /// <param name="set">The applied input set, or <see langword="null"/>.</param>
    /// <param name="inUse">What reports or tries to.</param>
    public static SourceStatus RowStatus(IReadOnlyList<AisInput> inputs, InputSet? set, IReadOnlyList<AisProviderStatus> inUse)
    {
        ArgumentNullException.ThrowIfNull(inUse);
        var (text, _) = Summary(inputs, set);
        if (set is { Replaces: true })
        {
            return new SourceStatus(inUse.Any(i => i.MessagesInLastMinute > 0) ? SourceStatusKind.Live : set.Ais.Count > 0 ? SourceStatusKind.Starting : SourceStatusKind.Paused, text, null);
        }

        var failing = inputs.FirstOrDefault(i => IsFailing(i.State));
        var kind = inputs.Any(i => i.State == AisInputState.Receiving) ? SourceStatusKind.Live
            : failing is not null ? SourceStatusKind.Failed
            : !inputs.Any(i => i.IsOn) || inputs.Any(i => NeedsAttention(i.State)) ? SourceStatusKind.NeedsSettings
            : inputs.Any(i => i.State == AisInputState.Quiet) ? SourceStatusKind.Stale
            : inputs.Any(i => i.State == AisInputState.WaitingForZoom) ? SourceStatusKind.WaitingForZoom
            : SourceStatusKind.Starting;
        return new SourceStatus(kind, text, failing is null ? null : $"{failing.Name}: {Problem(failing)}");
    }

    /// <summary>Whether it tried to connect or run, and doesn't.</summary>
    /// <param name="state">The state.</param>
    public static bool IsFailing(AisInputState state) =>
        state is AisInputState.Retrying or AisInputState.Restarting or AisInputState.Stopped or AisInputState.NeedsHttps;

    /// <summary>Whether it waits for the user to set something or review a local add-in.</summary>
    /// <param name="state">The state.</param>
    public static bool NeedsAttention(AisInputState state) =>
        state is AisInputState.KeyNeeded or AisInputState.NeedsSettings or AisInputState.NeedsReview or AisInputState.Changed;

    /// <summary>A time span in its largest unit, down to seconds: "12 s", "6 min", "2 h".</summary>
    private static string Duration(TimeSpan span) => span < TimeSpan.FromMinutes(1)
        ? Format(Strings.AisInputs_Seconds, Math.Max(1, (int)Math.Ceiling(span.TotalSeconds)))
        : SourceStatus.Age(span);

    private static string Format(string format, params object?[] values) => string.Format(CultureInfo.CurrentCulture, format, values);
}
