using EncDotNet.S100.Addins.Sdk.Testing;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>Ending a call whose messages are still being read.</summary>
public sealed class AddinTestStreamTests
{
    [Fact]
    public async Task Disposing_between_two_reads_is_not_an_error()
    {
        var call = new FakeCall();
        var stream = new AddinTestStream<string>(call, call);
        await call.Reading.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();

        Assert.True(call.IsDisposed);
        Assert.Null(stream.Error);
    }

    /// <summary>A call whose read notices only that the call is disposed, as gRPC's does when it starts after the disposal.</summary>
    private sealed class FakeCall : IAsyncStreamReader<string>, IDisposable
    {
        private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsDisposed => _disposed.Task.IsCompleted;

        public string Current => string.Empty;

        public async Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            Reading.TrySetResult();
            await _disposed.Task;
            throw new ObjectDisposedException(nameof(FakeCall));
        }

        public void Dispose() => _disposed.TrySetResult();
    }
}
