using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using EncDotNet.S100.Viewer.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
// Avalonia headless uses a process-global session that is not parallel-safe; serializing
// the assembly avoids dispatcher/thread-pool contention that destabilizes timing-sensitive CI tests.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
// Mapsui render loops must not reach the dispatcher after their test (#1814).
[assembly: EncDotNet.S100.Viewer.Tests.Headless.MapsuiRenderLoops.SilenceAll]

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Headless Avalonia application for <c>[AvaloniaFact]</c> tests. Avalonia 12's
/// dispatcher rework means <see cref="Avalonia.Threading.Dispatcher.UIThread"/>
/// is only marshaled (and pumped) on a real dispatcher thread, so view-model
/// tests that exercise the <c>Dispatcher.UIThread</c> path, and view tests,
/// run under the headless platform.
/// </summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
        => ClaimUiDispatcherFirst(AppBuilder.Configure<HeadlessViewerApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            // As the app does (Program.BuildAvaloniaApp): the embedded Inter as the
            // default font on every OS, so text lays out and renders alike in CI
            // and locally.
            .WithInterFont()
            .With(ViewerCommand.CreateFontOptions()));

    /// <summary>
    /// Makes the session thread the UI thread as the first step of each test's
    /// setup, before the platform subsystems initialize (#1814).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Per-test isolation resets Avalonia's dispatcher state
    /// (<c>Dispatcher.ResetBeforeUnitTests</c>), then sets the application up.
    /// Until something on the session thread reads
    /// <see cref="Dispatcher.UIThread"/>, the UI dispatcher is unassigned, and
    /// whichever thread reads it first becomes the UI thread. Left alone, the
    /// first read is the headless platform's <c>new Compositor</c>, after the
    /// runtime, text shaping and Skia subsystems have initialized: a window of
    /// milliseconds, longer on a loaded runner. Work an earlier test left on the
    /// thread pool that reads <see cref="Dispatcher.UIThread"/> in that window
    /// (Mapsui's <c>MapControl</c> render loop does, about 12 ms after the control
    /// is created) took the UI dispatcher, and the setup then failed with "a
    /// different thread owns it" in a test that had nothing to do with it.
    /// </para>
    /// <para>
    /// The runtime platform subsystem is the first initializer setup runs, so
    /// reading <see cref="Dispatcher.UIThread"/> there narrows the window to a
    /// few statements. If a stray thread got there first anyway, setup fails here
    /// and says so. <see cref="Headless.MapsuiRenderLoops"/> removes the known
    /// source of such strays.
    /// </para>
    /// </remarks>
    internal static AppBuilder ClaimUiDispatcherFirst(AppBuilder builder)
    {
        var runtimePlatform = builder.RuntimePlatformServicesInitializer;
        return builder.UseRuntimePlatformSubsystem(
            () =>
            {
                var ui = Dispatcher.UIThread;
                if (!ui.CheckAccess())
                {
                    throw new InvalidOperationException(
                        $"Thread {Describe(ui.Thread)} "
                        + "took Avalonia's UI dispatcher between headless tests. Work left over from an earlier "
                        + "test read Dispatcher.UIThread after that test ended; see TestAppBuilder.ClaimUiDispatcherFirst.");
                }

                runtimePlatform?.Invoke();
            },
            builder.RuntimePlatformServicesName ?? "");
    }

    // The thread that owns the UI dispatcher has often ended by now, and
    // IsThreadPoolThread throws ThreadStateException on an ended thread, which
    // hid the message above.
    internal static string Describe(Thread thread)
    {
        var id = thread.ManagedThreadId;
        if (!thread.IsAlive)
            return $"{id} ('{thread.Name}', ended)";
        try
        {
            return $"{id} ('{thread.Name}', pool: {thread.IsThreadPoolThread})";
        }
        catch (ThreadStateException)
        {
            return $"{id} ('{thread.Name}', ended)";
        }
    }
}

/// <summary>
/// The viewer's real <see cref="App"/> with only its XAML loaded: every style,
/// theme (ShadUI plus the S-100 Day/Dusk/Night chrome variants) and resource in
/// <c>App.axaml</c>, so a view under test looks up the same templates and brushes
/// as in the app.
/// </summary>
/// <remarks>
/// <see cref="App.OnFrameworkInitializationCompleted"/> is skipped on purpose: it
/// builds the full service container, starts the MCP host and reads and writes
/// crash markers in the user's data directory. Tests compose the view models
/// they need themselves. Developer tools are not attached either: the session
/// builds an app per test, and a second attach throws, which stops the
/// session's dispatch loop and hangs every later test in Debug builds.
/// </remarks>
public sealed class HeadlessViewerApp : App
{
    protected override bool AttachesDeveloperTools => false;

    public override void OnFrameworkInitializationCompleted()
    {
    }
}
