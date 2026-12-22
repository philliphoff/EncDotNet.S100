using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AddinEventQueueTests
{
    private sealed record Status(string Text);

    private sealed class Recorder
    {
        public List<(IReadOnlyList<int> Items, Status? Status)> Writes { get; } = [];

        public Task WriteAsync(IReadOnlyList<int> items, Status? status, CancellationToken cancellationToken)
        {
            lock (Writes)
            {
                Writes.Add((items, status));
            }

            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_full_batch_goes_out_at_once_and_the_rest_waits_for_the_interval()
    {
        var queue = new AddinEventQueue<int, Status>(new AddinStreamOptions { BatchInterval = TimeSpan.FromSeconds(30), MaxBatchSize = 3 });
        var recorder = new Recorder();
        using var stop = new CancellationTokenSource();
        var writer = queue.RunAsync(recorder.WriteAsync, stop.Token);

        for (var i = 0; i < 7; i++)
        {
            Assert.True(queue.Report(i));
        }

        queue.Complete();
        await writer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // The first write goes at once; later ones fill to the maximum without waiting the 30 s interval.
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], recorder.Writes.SelectMany(w => w.Items));
        Assert.All(recorder.Writes, w => Assert.InRange(w.Items.Count, 1, 3));
    }

    [Fact]
    public async Task Reports_within_the_interval_go_out_together()
    {
        var queue = new AddinEventQueue<int, Status>(new AddinStreamOptions { BatchInterval = TimeSpan.FromMilliseconds(300), MaxBatchSize = 100 });
        var recorder = new Recorder();
        using var stop = new CancellationTokenSource();
        var writer = queue.RunAsync(recorder.WriteAsync, stop.Token);

        queue.Report(1);
        await WaitForAsync(() => recorder.Writes.Count == 1);
        for (var i = 2; i <= 5; i++)
        {
            queue.Report(i);
        }

        await WaitForAsync(() => recorder.Writes.Count == 2);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer);

        Assert.Equal([1], recorder.Writes[0].Items);
        Assert.Equal([2, 3, 4, 5], recorder.Writes[1].Items);
    }

    [Fact]
    public async Task A_status_goes_out_alone_and_only_the_latest_is_kept()
    {
        var queue = new AddinEventQueue<int, Status>(new AddinStreamOptions());
        queue.SetStatus(new Status("connecting"));
        queue.SetStatus(new Status("streaming"));
        var recorder = new Recorder();
        using var stop = new CancellationTokenSource();
        var writer = queue.RunAsync(recorder.WriteAsync, stop.Token);

        await WaitForAsync(() => recorder.Writes.Count == 1);
        queue.Complete();
        await writer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var write = Assert.Single(recorder.Writes);
        Assert.Empty(write.Items);
        Assert.Equal("streaming", write.Status?.Text);
    }

    [Fact]
    public async Task A_full_queue_makes_ReportAsync_wait_for_room()
    {
        var queue = new AddinEventQueue<int, Status>(new AddinStreamOptions { Capacity = 2, BatchInterval = TimeSpan.Zero });
        await queue.ReportAsync(1, TestContext.Current.CancellationToken);
        await queue.ReportAsync(2, TestContext.Current.CancellationToken);

        var third = queue.ReportAsync(3, TestContext.Current.CancellationToken).AsTask();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(third.IsCompleted);

        var recorder = new Recorder();
        using var stop = new CancellationTokenSource();
        var writer = queue.RunAsync(recorder.WriteAsync, stop.Token);
        Assert.True(await third.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        queue.Complete();
        await writer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal([1, 2, 3], recorder.Writes.SelectMany(w => w.Items));
    }

    [Fact]
    public void A_report_after_Complete_is_dropped()
    {
        var queue = new AddinEventQueue<int, Status>(new AddinStreamOptions());
        queue.Complete();

        Assert.False(queue.Report(1));
    }

    [Fact]
    public void Options_out_of_range_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AddinEventQueue<int, Status>(new AddinStreamOptions { MaxBatchSize = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AddinEventQueue<int, Status>(new AddinStreamOptions { Capacity = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AddinEventQueue<int, Status>(new AddinStreamOptions { BatchInterval = TimeSpan.FromSeconds(-1) }));
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Timed out.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
