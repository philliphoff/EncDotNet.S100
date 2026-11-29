// DIAGNOSTIC ONLY (#1684) — not for merge.
using System.Runtime.CompilerServices;
using EncDotNet.S100.Core.Scheduling;

namespace EncDotNet.S100.Pipelines.Tests;

internal static class ZzSchedulerProbe
{
    internal static string? Path => Environment.GetEnvironmentVariable("S100_PROBE");

    internal static void Mark(string text)
    {
        if (Path is { Length: > 0 } p)
        {
            lock (typeof(ZzSchedulerProbe))
                File.AppendAllText(p + ".marks", $"{DateTime.UtcNow:HH:mm:ss.fff} {text}{Environment.NewLine}");
        }
    }

    [ModuleInitializer]
    internal static void Start()
    {
        var path = Path;
        if (string.IsNullOrEmpty(path))
            return;
        var t = new Thread(() =>
        {
            using var w = new StreamWriter(path) { AutoFlush = true };
            while (true)
            {
                var queued = System.Diagnostics.Stopwatch.GetTimestamp();
                var done = new ManualResetEventSlim();
                double tpLat = -1;
                ThreadPool.QueueUserWorkItem(_ => { tpLat = System.Diagnostics.Stopwatch.GetElapsedTime(queued).TotalMilliseconds; done.Set(); });
                done.Wait(120000);
                var wq = System.Diagnostics.Stopwatch.GetTimestamp();
                var wdone = new ManualResetEventSlim();
                double wLat = -1;
                _ = WorkScheduler.Shared.Schedule(new WorkKey(new object()), WorkStage.Stack, WorkPriority.Visible(), _ => { wLat = System.Diagnostics.Stopwatch.GetElapsedTime(wq).TotalMilliseconds; wdone.Set(); return ValueTask.FromResult(0); });
                wdone.Wait(120000);
                var s = WorkScheduler.Shared.GetStats();
                w.WriteLine($"{DateTime.UtcNow:HH:mm:ss.fff} tpLat={tpLat:F0} wLat={wLat:F0} tp={ThreadPool.ThreadCount} tpPending={ThreadPool.PendingWorkItemCount} busy={s.BusyWorkers}/{s.Workers} q=[{string.Join(',', s.QueuedByClass)}]");
                Thread.Sleep(100);
            }
        }) { IsBackground = true, Name = "probe" };
        t.Start();
    }
}

public sealed class ZzOldBarrierTests
{
    // The pre-fix shape of GetProvider_Concurrent_FirstMisses_CollapseToSingleOpen:
    // 16 pool threads parked on a barrier. Runs only with S100_DIAG_OLD_BARRIER=1.
    [Fact]
    public async Task OldPoolBarrier()
    {
        if (Environment.GetEnvironmentVariable("S100_DIAG_OLD_BARRIER") != "1")
            return;
        ZzSchedulerProbe.Mark("old-barrier start");
        const int threads = 16;
        using var ready = new Barrier(threads);
        var tasks = new Task[threads];
        for (int i = 0; i < threads; i++)
            tasks[i] = Task.Run(() => ready.SignalAndWait(), TestContext.Current.CancellationToken);
        await Task.WhenAll(tasks);
        ZzSchedulerProbe.Mark("old-barrier end");
    }
}
