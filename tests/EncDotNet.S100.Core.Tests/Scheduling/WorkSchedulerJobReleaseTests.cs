using EncDotNet.S100.Core.Scheduling;

namespace EncDotNet.S100.Core.Tests.Scheduling;

/// <summary>
/// An idle worker of <see cref="WorkScheduler"/> keeps nothing of the last job
/// it ran (issue #1933: <c>s100 tiles serve</c> closed a chart cell, but each
/// idle worker kept its last portrayal job's closure, and the cell, alive).
/// </summary>
public sealed class WorkSchedulerJobReleaseTests
{
    [Fact]
    public async Task An_idle_worker_keeps_nothing_of_the_job_it_ran()
    {
        using var scheduler = new WorkScheduler(
            new WorkSchedulerOptions
            {
                WorkerCount = 1,
                Admission = GcPauseGovernorOptions.ForProcessors(8),
                ThreadName = "S100 test work",
            },
            () => TimeSpan.Zero,
            TimeProvider.System);
        var held = await RunAsync(scheduler);

        // The result is set while the job runs, so the worker may still be
        // finishing it: give it a moment to go idle.
        for (int i = 0; i < 100 && held.IsAlive; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(held.IsAlive);
    }

    // Runs the job and forgets it: once awaited, nothing here holds the task.
    private static async Task<WeakReference> RunAsync(WorkScheduler scheduler)
    {
        var (run, held) = Start(scheduler);
        Assert.Equal(1024, await run);
        return held;
    }

    // Its own method, so nothing of the payload stays on the test's stack.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (Task<int> Run, WeakReference Held) Start(WorkScheduler scheduler)
    {
        var payload = new byte[1024];
        return (scheduler.RunAsync(WorkStage.Raster, _ => payload.Length, TestContext.Current.CancellationToken, WorkPriority.Visible()), new WeakReference(payload));
    }
}
