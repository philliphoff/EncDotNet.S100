using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// PR-M3: covers the debounced settings-saver primitive used to coalesce
/// rapid splitter drags into a single disk write.
/// </summary>
public sealed class DebouncedSettingsSaverTests
{
    /// <summary>A debounce window that never elapses during a test.</summary>
    private const int NeverElapses = 600_000;

    [Fact]
    public void RequestSave_FiresAfterDelay()
    {
        var saves = 0;
        using var fired = new ManualResetEventSlim();
        using var saver = new DebouncedSettingsSaver(
            () => { Interlocked.Increment(ref saves); fired.Set(); },
            delayMilliseconds: 50,
            dispatch: null);

        saver.RequestSave();

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken), "Saver did not fire within 5 s");
        Assert.Equal(1, saves);
    }

    [Fact]
    public void RequestSave_MultipleCallsCoalesceIntoOneFire()
    {
        var saves = 0;
        using var fired = new ManualResetEventSlim();
        // A wide window so a rapid synchronous burst of requests cannot
        // realistically straddle it, even under heavy CI scheduler load.
        const int delayMilliseconds = 1000;
        using var saver = new DebouncedSettingsSaver(
            () => { Interlocked.Increment(ref saves); fired.Set(); },
            delayMilliseconds: delayMilliseconds,
            dispatch: null);

        // Issue the requests as a rapid synchronous burst (no sleeps): each
        // RequestSave restarts the single debounce timer, so only the final
        // one survives and fires exactly once. The previous version spaced
        // the calls with Thread.Sleep(10); under CI starvation a sleep could
        // exceed the 100 ms window, letting the timer fire mid-burst and then
        // re-arm — producing a second save (flaky, issue #215).
        for (int i = 0; i < 10; i++)
        {
            saver.RequestSave();
        }

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken), "Saver did not fire within 5 s");
        // Give any (incorrectly) scheduled extra fire a chance to land before
        // asserting coalescence. A spurious second timer would fire at roughly
        // the same instant as the first, so a short margin is sufficient.
        Thread.Sleep(300);

        Assert.Equal(1, saves);
    }

    [Fact]
    public void Flush_WritesImmediatelyAndCancelsPendingTimer()
    {
        var saves = 0;
        using var saver = new DebouncedSettingsSaver(() => Interlocked.Increment(ref saves), delayMilliseconds: 5000, dispatch: null);

        saver.RequestSave();
        saver.Flush();

        Assert.Equal(1, saves);

        Thread.Sleep(50);
        Assert.Equal(1, saves);
    }

    [Fact]
    public void Flush_WithoutPendingSave_IsNoOp()
    {
        var saves = 0;
        using var saver = new DebouncedSettingsSaver(() => Interlocked.Increment(ref saves), delayMilliseconds: 50, dispatch: null);

        saver.Flush();

        Assert.Equal(0, saves);
    }

    [Fact]
    public void Dispose_FlushesPendingSave()
    {
        var saves = 0;
        var saver = new DebouncedSettingsSaver(() => Interlocked.Increment(ref saves), delayMilliseconds: 5000, dispatch: null);

        saver.RequestSave();
        saver.Dispose();

        Assert.Equal(1, saves);
    }

    [Fact]
    public void RunSave_SwallowsExceptions()
    {
        using var saver = new DebouncedSettingsSaver(() => throw new InvalidOperationException("boom"), delayMilliseconds: 5000, dispatch: null);

        saver.RequestSave();
        var ex = Record.Exception(() => saver.Flush());

        Assert.Null(ex);
    }

    [Fact]
    public void Dispose_WaitsForSaveRunningOnTimerThread() =>
        AssertWaitsForRunningSave(saver => saver.Dispose(), requestDuringSave: false, expectedSaves: 1);

    [Fact]
    public void Flush_WaitsForSaveRunningOnTimerThread() =>
        AssertWaitsForRunningSave(saver => saver.Flush(), requestDuringSave: false, expectedSaves: 1);

    [Fact]
    public void Dispose_RequestDuringRunningSave_SavesAgainWithoutOverlap() =>
        AssertWaitsForRunningSave(saver => saver.Dispose(), requestDuringSave: true, expectedSaves: 2);

    [Fact]
    public void Flush_RequestDuringRunningSave_SavesAgainWithoutOverlap() =>
        AssertWaitsForRunningSave(saver => saver.Flush(), requestDuringSave: true, expectedSaves: 2);

    [Fact]
    public void FlushAndDispose_WithPostedSave_DoNotWaitForIt()
    {
        var saves = 0;
        var posted = new Queue<Action>();
        var saver = new DebouncedSettingsSaver(() => saves++, posted.Enqueue, delayMilliseconds: NeverElapses);

        // This thread stands in for the UI thread: a posted save can only run
        // once it is back in its loop, so waiting for one would deadlock.
        saver.RequestSave();
        saver.Flush();
        saver.Dispose();
        Assert.Equal(0, saves);

        while (posted.TryDequeue(out var action))
            action();
        Assert.Equal(1, saves);
    }

    [Fact]
    public void Save_CallingBackIntoSaver_DoesNotNestOrLoseRequest()
    {
        var saves = 0;
        var depth = 0;
        var maxDepth = 0;
        DebouncedSettingsSaver? saver = null;
        saver = new DebouncedSettingsSaver(
            () =>
            {
                maxDepth = Math.Max(maxDepth, ++depth);
                saves++;
                saver?.RequestSave();
                saver?.Flush();
                saver?.Dispose();
                depth--;
            },
            dispatch: null,
            delayMilliseconds: NeverElapses);

        saver.RequestSave();
        saver.Flush();

        Assert.Equal(1, maxDepth);
        // The request made during the first save is written before Flush returns;
        // the one made during the second comes after disposal and is ignored.
        Assert.Equal(2, saves);
    }

    /// <summary>
    /// Blocks a save on the timer thread, calls <paramref name="act"/> on another
    /// thread and checks that it returns only once the save has finished.
    /// </summary>
    private static void AssertWaitsForRunningSave(Action<DebouncedSettingsSaver> act, bool requestDuringSave, int expectedSaves)
    {
        var timeout = TimeSpan.FromSeconds(30);
        var cancellationToken = TestContext.Current.CancellationToken;
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var saves = 0;
        var running = 0;
        var overlapped = false;
        var firstFinished = false;
        var finishedOnReturn = false;

        using var saver = new DebouncedSettingsSaver(
            () =>
            {
                if (Interlocked.Increment(ref running) > 1)
                    Volatile.Write(ref overlapped, true);
                if (Interlocked.Increment(ref saves) == 1)
                {
                    started.Set();
                    release.Wait(timeout);
                    Volatile.Write(ref firstFinished, true);
                }

                Interlocked.Decrement(ref running);
            },
            dispatch: null,
            delayMilliseconds: 0);
        var caller = new Thread(() =>
        {
            act(saver);
            Volatile.Write(ref finishedOnReturn, Volatile.Read(ref firstFinished));
        })
        { IsBackground = true };

        try
        {
            saver.RequestSave();
            Assert.True(started.Wait(timeout, cancellationToken), "The save did not start");
            if (requestDuringSave)
                saver.RequestSave();

            // The caller either blocks on the running save or, if it doesn't wait, ends.
            caller.Start();
            Assert.True(
                SpinWait.SpinUntil(
                    () => (caller.ThreadState & (ThreadState.WaitSleepJoin | ThreadState.Stopped)) != 0,
                    timeout),
                "The caller neither waited nor returned");
        }
        finally
        {
            release.Set();
        }

        Assert.True(caller.Join(timeout), "The caller did not return after the save finished");
        Assert.True(finishedOnReturn, "The caller returned while the save was still running");
        Assert.False(overlapped, "Two saves ran at the same time");
        Assert.Equal(expectedSaves, saves);
    }
}
