using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>Checks shared by the suites.</summary>
internal static class ConformanceChecks
{
    public static async Task<string?> ExpectInvalidArgumentAsync<TEvent>(AddinTestStream<TEvent> stream, TimeSpan timeout, CancellationToken cancellationToken)
        where TEvent : class
    {
        try
        {
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                if (await stream.NextAsync(until - DateTime.UtcNow, cancellationToken).ConfigureAwait(false) is null)
                {
                    return stream.IsCompleted ? "The call ended without an error." : $"The call was still open after {timeout}.";
                }
            }

            return $"The call was still open after {timeout}.";
        }
        catch (RpcException ex)
        {
            return ex.StatusCode == StatusCode.InvalidArgument ? null : $"The call ended with {ex.StatusCode}.";
        }
    }

    /// <summary>
    /// Watches a stream for <see cref="AddinConformanceOptions.ObserveFor"/>, and on
    /// until a message the check needs has arrived, for at most
    /// <see cref="AddinConformanceOptions.ResponseTimeout"/> more. A busy computer can
    /// hold an add-in up for longer than the time a check watches for.
    /// </summary>
    public static async Task<IReadOnlyList<TEvent>> ObserveAsync<TEvent>(
        AddinTestStream<TEvent> stream,
        AddinConformanceOptions options,
        Func<TEvent, bool> isNeeded,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        List<TEvent> events = [.. await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false)];
        var arrived = events.Any(isNeeded);
        var until = DateTime.UtcNow + options.ResponseTimeout;
        while (!arrived && DateTime.UtcNow < until)
        {
            if (await stream.NextAsync(until - DateTime.UtcNow, cancellationToken).ConfigureAwait(false) is not { } next)
            {
                break;
            }

            events.Add(next);
            arrived = isNeeded(next);
        }

        return events;
    }

    /// <summary>
    /// Checks what arrives once a command has taken effect. Messages the add-in wrote
    /// before it read the command can arrive late, so a problem counts only when it's
    /// still there after <see cref="AddinConformanceOptions.ResponseTimeout"/>.
    /// </summary>
    /// <returns>The problem, or <c>null</c> when the messages of one <see cref="AddinConformanceOptions.ObserveFor"/> had none.</returns>
    public static async Task<string?> CheckOnceSettledAsync<TEvent>(
        AddinTestStream<TEvent> stream,
        AddinConformanceOptions options,
        Func<IReadOnlyList<TEvent>, string?> check,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        var until = DateTime.UtcNow + options.ResponseTimeout;
        await stream.ReadForAsync(options.SettleTime, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var problem = check(await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false));
            if (problem is null || DateTime.UtcNow >= until)
            {
                return problem;
            }
        }
    }

    public static bool IsValidPosition(double latitude, double longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
}
