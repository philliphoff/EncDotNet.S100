using Avalonia;
using Avalonia.Threading;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="TestAppBuilder.ClaimUiDispatcherFirst"/> (#1814): each headless
/// test's setup makes the session thread the UI thread before anything else, and
/// fails with a message naming the cause when a stray thread took it first.
/// </summary>
public sealed class HeadlessDispatcherClaimTests
{
    [AvaloniaFact]
    public void The_session_thread_owns_the_UI_dispatcher()
    {
        Assert.True(Dispatcher.UIThread.CheckAccess());
    }

    [AvaloniaFact]
    public void The_claim_runs_the_original_runtime_platform_initializer_under_its_name()
    {
        var ran = 0;
        var builder = TestAppBuilder.ClaimUiDispatcherFirst(
            AppBuilder.Configure<HeadlessViewerApp>().UseRuntimePlatformSubsystem(() => ran++, "Recording"));

        Assert.Equal("Recording", builder.RuntimePlatformServicesName);
        var initializer = builder.RuntimePlatformServicesInitializer;
        Assert.NotNull(initializer);
        initializer();

        Assert.Equal(1, ran);
    }

    [Fact]
    public void A_UI_dispatcher_owned_by_another_thread_fails_the_claim_and_says_why()
    {
        // Outside a headless test the UI dispatcher is unassigned or belongs to
        // whichever thread read it first; reading it here makes sure it is
        // assigned. A new thread can then never own it, as a stray thread would
        // own it in a test's setup.
        _ = Dispatcher.UIThread;
        var ran = false;
        var builder = TestAppBuilder.ClaimUiDispatcherFirst(
            AppBuilder.Configure<HeadlessViewerApp>().UseRuntimePlatformSubsystem(() => ran = true, "Recording"));
        var initializer = builder.RuntimePlatformServicesInitializer;
        Assert.NotNull(initializer);

        Exception? caught = null;
        var setup = new Thread(() => caught = Record.Exception(initializer));
        setup.Start();
        setup.Join();

        var error = Assert.IsType<InvalidOperationException>(caught);
        Assert.Contains("took Avalonia's UI dispatcher between headless tests", error.Message);
        Assert.False(ran);
    }

    [Fact]
    public void The_claim_names_a_thread_that_has_already_ended()
    {
        // The stray owner has usually finished by the time the claim fails, and
        // reading IsThreadPoolThread on it threw ThreadStateException instead.
        var ended = new Thread(() => { }) { Name = "stray" };
        ended.Start();
        ended.Join();

        Assert.Equal($"{ended.ManagedThreadId} ('stray', ended)", TestAppBuilder.Describe(ended));
        Assert.Contains(
            $"pool: {Thread.CurrentThread.IsThreadPoolThread}",
            TestAppBuilder.Describe(Thread.CurrentThread));
    }
}
