using System.Resources;
using EncDotNet.S100.Core;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// The error codes of add-ins. <see cref="FromCall"/> chooses the code of a
/// failed gRPC call, whether it went to an add-in or to another computer.
/// </summary>
/// <remarks>The codes are fixed: don't renumber one, or use it for another error.</remarks>
public static class AddinErrors
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Addins.Host.ErrorText", typeof(AddinErrors).Assembly);

    /// <summary><c>SND3101</c>: the user hasn't reviewed an add-in.</summary>
    public static ErrorCode NeedsReview { get; } = new(3101, Text);

    /// <summary><c>SND3102</c>: an add-in's files changed since the user allowed it.</summary>
    public static ErrorCode Changed { get; } = new(3102, Text);

    /// <summary><c>SND3103</c>: the user chose not to run an add-in.</summary>
    public static ErrorCode Blocked { get; } = new(3103, Text);

    /// <summary><c>SND3104</c>: an add-in isn't in the add-ins folder.</summary>
    public static ErrorCode Missing { get; } = new(3104, Text, saysEnough: true);

    /// <summary><c>SND3105</c>: an add-in didn't start, or wasn't ready in time.</summary>
    public static ErrorCode NotStarted { get; } = new(3105, Text);

    /// <summary><c>SND3106</c>: an add-in's process ended by itself.</summary>
    public static ErrorCode Stopped { get; } = new(3106, Text);

    /// <summary><c>SND3107</c>: what an add-in reports isn't what its <c>addin.json</c> declares.</summary>
    public static ErrorCode Mismatch { get; } = new(3107, Text);

    /// <summary>Every code, in order.</summary>
    public static IReadOnlyList<ErrorCode> All { get; } =
        [NeedsReview, Changed, Blocked, Missing, NotStarted, Stopped, Mismatch];

    /// <summary>Why an add-in may not run, or <see langword="null"/> when it's allowed.</summary>
    /// <param name="state">The add-in's trust state.</param>
    public static ErrorCode? Of(AddinTrustState state) => state switch
    {
        AddinTrustState.Allowed => null,
        AddinTrustState.Changed => Changed,
        AddinTrustState.Denied => Blocked,
        AddinTrustState.Invalid => FileErrors.Damaged,
        _ => NeedsReview,
    };

    /// <summary>Gives a failure to start an add-in a code: its own, or <see cref="NotStarted"/>.</summary>
    /// <param name="exception">What the start threw.</param>
    public static CodedError FromStart(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is ICodedException)
                return CodedError.From(exception);
        }
        return new CodedError(NotStarted).WithDetail(exception.Message);
    }

    /// <summary>Gives a failed gRPC call a code, with what gRPC said as the technical reason.</summary>
    /// <param name="exception">What the call threw.</param>
    /// <param name="address">The address that was called, or the add-in's name.</param>
    /// <param name="capability">What was asked for, such as <c>fleet.provider.v1</c>.</param>
    public static CodedError FromCall(Exception exception, string address, string capability)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentException.ThrowIfNullOrEmpty(capability);
        if (exception is not RpcException rpc)
            return ConnectionErrors.From(exception, address);

        var detail = rpc.Status.Detail is { Length: > 0 } text ? text : rpc.Message;
        return rpc.StatusCode switch
        {
            StatusCode.Unimplemented => new CodedError(ConnectionErrors.NotOffered, capability),
            StatusCode.DeadlineExceeded => ConnectionErrors.Of(ConnectionErrors.TimedOut, address, detail),
            StatusCode.Unauthenticated or StatusCode.PermissionDenied => new CodedError(ConnectionErrors.KeyRefused).WithDetail(detail),
            _ when rpc.Status.DebugException is { } cause && ConnectionErrors.From(cause, address) is var error
                && error.Code != ConnectionErrors.Failed => error.WithDetail(cause.GetBaseException().Message),
            _ => new CodedError(ConnectionErrors.Failed).WithDetail(detail),
        };
    }
}
