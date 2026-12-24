using System.Threading.Channels;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// The add-in's side of a streaming call, read in the background so a test
/// can wait for the next message with a timeout without ending the call.
/// </summary>
/// <typeparam name="TEvent">The capability's response message.</typeparam>
public class AddinTestStream<TEvent> : IAsyncDisposable
    where TEvent : class
{
    private readonly Channel<TEvent> _events = Channel.CreateUnbounded<TEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly IDisposable _call;
    private readonly Task _pump;
    private RpcException? _error;

    internal AddinTestStream(IAsyncStreamReader<TEvent> responses, IDisposable call)
    {
        _call = call;
        _pump = PumpAsync(responses);
    }

    /// <summary>
    /// How the call ended: <c>null</c> while it runs or when it ended well,
    /// otherwise the error the add-in ended it with.
    /// </summary>
    public RpcException? Error => Volatile.Read(ref _error);

    /// <summary>Whether the call has ended and every message has been read.</summary>
    public bool IsCompleted => _events.Reader.Completion.IsCompleted;

    /// <summary>
    /// Waits for the next message.
    /// </summary>
    /// <param name="timeout">How long to wait.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The message, or <c>null</c> when none arrived in time or the call ended well.</returns>
    /// <exception cref="RpcException">The add-in ended the call with an error.</exception>
    public async Task<TEvent?> NextAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        try
        {
            if (await _events.Reader.WaitToReadAsync(timer.Token).ConfigureAwait(false) && _events.Reader.TryRead(out var next))
            {
                return next;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        return Error is { } error ? throw error : null;
    }

    /// <summary>Reads every message that arrives within a time.</summary>
    /// <param name="duration">How long to read.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The messages, in order.</returns>
    /// <exception cref="RpcException">The add-in ended the call with an error.</exception>
    public async Task<IReadOnlyList<TEvent>> ReadForAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        var events = new List<TEvent>();
        var until = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < until)
        {
            var next = await NextAsync(until - DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            if (next is null)
            {
                if (IsCompleted)
                {
                    break;
                }

                continue;
            }

            events.Add(next);
        }

        return events;
    }

    /// <summary>Discards the messages that have arrived and not been read.</summary>
    public void Discard()
    {
        while (_events.Reader.TryRead(out _))
        {
        }
    }

    /// <summary>Ends the call.</summary>
    /// <returns>A task that completes when the call has ended.</returns>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _call.Dispose();
        await _pump.ConfigureAwait(false);
        _stop.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task PumpAsync(IAsyncStreamReader<TEvent> responses)
    {
        await Task.Yield();
        try
        {
            while (await responses.MoveNext(_stop.Token).ConfigureAwait(false))
            {
                await _events.Writer.WriteAsync(responses.Current, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (RpcException ex) when (!_stop.IsCancellationRequested)
        {
            Volatile.Write(ref _error, ex);
        }
        catch (OperationCanceledException)
        {
            // The test ended the call.
        }
        catch (RpcException)
        {
            // The test ended the call.
        }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested)
        {
            // The test ended the call while this was between two reads, so the next read found it disposed.
        }
        finally
        {
            _events.Writer.TryComplete();
        }
    }
}

/// <summary>A bidirectional streaming call: the test also sends commands.</summary>
/// <typeparam name="TCommand">The capability's command message.</typeparam>
/// <typeparam name="TEvent">The capability's response message.</typeparam>
public sealed class AddinTestDuplexStream<TCommand, TEvent> : AddinTestStream<TEvent>
    where TCommand : class
    where TEvent : class
{
    private readonly IClientStreamWriter<TCommand> _commands;
    private readonly SemaphoreSlim _sending = new(1, 1);

    internal AddinTestDuplexStream(AsyncDuplexStreamingCall<TCommand, TEvent> call)
        : base(call.ResponseStream, call)
    {
        _commands = call.RequestStream;
    }

    /// <summary>Sends a command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Stops sending.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public async Task SendAsync(TCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await _sending.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _commands.WriteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>Closes the test's side of the call, as a host does when it has no more commands.</summary>
    /// <returns>A task that completes when it's closed.</returns>
    public Task CompleteAsync() => _commands.CompleteAsync();
}
