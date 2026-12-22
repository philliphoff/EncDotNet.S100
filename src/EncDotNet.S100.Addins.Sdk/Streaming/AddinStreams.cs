using Grpc.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Sdk.Streaming;

/// <summary>
/// Steps every streaming capability takes: end the call when the add-in stops,
/// insist on a subscribe command first, and read the commands that follow.
/// Capability packages use them.
/// </summary>
public static class AddinStreams
{
    /// <summary>
    /// Creates a token that's cancelled when the call ends or the add-in stops.
    /// </summary>
    /// <param name="context">The call.</param>
    /// <param name="lifetime">The add-in's lifetime.</param>
    /// <returns>The source of the token; dispose of it when the call ends.</returns>
    public static CancellationTokenSource LinkToCall(ServerCallContext context, IHostApplicationLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lifetime);
        return CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, lifetime.ApplicationStopping);
    }

    /// <summary>
    /// Reads the first command, which must be the subscribe command.
    /// </summary>
    /// <typeparam name="TCommand">The capability's command message.</typeparam>
    /// <param name="commands">The host's commands.</param>
    /// <param name="isSubscribe">Whether a command is the subscribe command.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The subscribe command.</returns>
    /// <exception cref="RpcException">
    /// <see cref="StatusCode.InvalidArgument"/>: the stream ended, or its first command isn't a subscribe command.
    /// </exception>
    public static async Task<TCommand> ReadSubscribeAsync<TCommand>(
        IAsyncStreamReader<TCommand> commands,
        Func<TCommand, bool> isSubscribe,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(isSubscribe);
        if (!await commands.MoveNext(cancellationToken).ConfigureAwait(false) || !isSubscribe(commands.Current))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, FirstCommandMessage));
        }

        return commands.Current;
    }

    /// <summary>
    /// Reads the commands after the subscribe command and hands each to
    /// <paramref name="handle"/>, until the host closes its side of the call or
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <typeparam name="TCommand">The capability's command message.</typeparam>
    /// <param name="commands">The host's commands.</param>
    /// <param name="handle">Applies one command.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>A task that completes when reading stops; it doesn't fault when the call ends.</returns>
    public static async Task ReadCommandsAsync<TCommand>(
        IAsyncStreamReader<TCommand> commands,
        Action<TCommand> handle,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(handle);
        try
        {
            while (await commands.MoveNext(cancellationToken).ConfigureAwait(false))
            {
                handle(commands.Current);
            }
        }
        catch (OperationCanceledException)
        {
            // The call ended or the add-in is stopping.
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled)
        {
            // The host went away.
        }
        catch (IOException)
        {
            // The connection dropped.
        }
    }

    /// <summary>
    /// Runs a provider for one call: its code, the writer that empties its
    /// queue, and the reader of the host's later commands, and ends them
    /// together.
    /// </summary>
    /// <typeparam name="TItem">What the provider reports.</typeparam>
    /// <typeparam name="TStatus">The provider's status.</typeparam>
    /// <param name="queue">The provider's queue.</param>
    /// <param name="run">The provider's code.</param>
    /// <param name="write">Writes one batch to the response stream.</param>
    /// <param name="errorStatus">The status to send when the provider's code fails.</param>
    /// <param name="readCommands">Reads the host's later commands; <c>null</c> for a capability without them.</param>
    /// <param name="logger">Where to log a failure.</param>
    /// <param name="cancellationToken">Cancelled when the call ends or the add-in stops.</param>
    /// <returns>A task that completes when the call is done.</returns>
    /// <remarks>
    /// When the provider's code returns, what's queued is written and the call
    /// ends. When it throws, the error status is written after what's queued,
    /// and the call ends with <see cref="StatusCode.Internal"/>; an
    /// <see cref="RpcException"/> ends the call with its own status.
    /// </remarks>
    /// <exception cref="RpcException">The provider's code failed.</exception>
    public static async Task RunProviderAsync<TItem, TStatus>(
        AddinEventQueue<TItem, TStatus> queue,
        Func<CancellationToken, Task> run,
        Func<IReadOnlyList<TItem>, TStatus?, CancellationToken, Task> write,
        Func<Exception, TStatus> errorStatus,
        Func<CancellationToken, Task>? readCommands,
        ILogger logger,
        CancellationToken cancellationToken)
        where TStatus : class
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(errorStatus);
        ArgumentNullException.ThrowIfNull(logger);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reader = readCommands is null ? Task.CompletedTask : Task.Run(() => readCommands(stop.Token), CancellationToken.None);
        var writer = Task.Run(() => queue.RunAsync(write, stop.Token), CancellationToken.None);
        Exception? failure = null;
        try
        {
            await run(stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The call ended or the add-in is stopping.
        }
        catch (Exception ex)
        {
            failure = ex;
            if (ex is not RpcException)
            {
                logger.LogError(ex, "The provider failed.");
                queue.SetStatus(errorStatus(ex));
            }
        }

        queue.Complete();
        try
        {
            await writer.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The call ended before everything was written.
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await reader.ConfigureAwait(false);
        }

        switch (failure)
        {
            case null:
                return;
            case RpcException rpc:
                throw rpc;
            default:
                throw new RpcException(new Status(StatusCode.Internal, failure.Message));
        }
    }

    /// <summary>The message of the <see cref="StatusCode.InvalidArgument"/> error when the first command isn't a subscribe command.</summary>
    public const string FirstCommandMessage = "The first command must be Subscribe.";
}
