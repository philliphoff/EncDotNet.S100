using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Mapsui.UI.Avalonia;

namespace EncDotNet.S100.Viewer.Tests.Headless;

/// <summary>
/// Stops Mapsui render loops from reaching Avalonia's dispatcher once the test
/// that made their controls has ended (#1814).
/// </summary>
/// <remarks>
/// <para>
/// Mapsui 5's <see cref="MapControl"/> starts a render loop on the thread pool
/// when it is created. Each pass waits a few milliseconds and then invalidates
/// the control from a pool task through the static
/// <c>Dispatcher.UIThread</c>, not the control's own dispatcher. That happens
/// about 12 ms after the control is created, after every map refresh, and once
/// more when it is disposed. When the test has already ended, that read can take
/// over the UI dispatcher between headless tests (see
/// <see cref="TestAppBuilder.ClaimUiDispatcherFirst"/>).
/// </para>
/// <para>
/// The loop cannot be awaited or stopped through Mapsui's API: disposing the
/// control runs one more pass. <see cref="Silence"/> clears the loop's
/// invalidate callback instead, so later passes do nothing. Controls are
/// tracked when they are loaded into a window, or explicitly with
/// <see cref="Track{T}"/> for one that is never shown;
/// <see cref="SilenceAllAttribute"/> silences them after every test.
/// </para>
/// </remarks>
internal static class MapsuiRenderLoops
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    // Mapsui 5.2: MapControl._renderController (RenderController) holds the loop,
    // and RenderController._invalidateCanvas is the callback each pass invokes.
    private static readonly FieldInfo RenderControllerField =
        typeof(MapControl).GetField("_renderController", Instance)
        ?? throw new InvalidOperationException("Mapsui's MapControl no longer has _renderController; update MapsuiRenderLoops.");

    private static readonly FieldInfo InvalidateCanvasField =
        RenderControllerField.FieldType.GetField("_invalidateCanvas", Instance)
        ?? throw new InvalidOperationException("Mapsui's RenderController no longer has _invalidateCanvas; update MapsuiRenderLoops.");

    private static readonly Lock Gate = new();
    private static readonly ConditionalWeakTable<MapControl, object?> Live = new();

    static MapsuiRenderLoops()
    {
        Control.LoadedEvent.AddClassHandler<MapControl>((control, _) => Track(control), RoutingStrategies.Direct);
    }

    /// <summary>
    /// Makes sure the class handler that tracks loaded controls is registered.
    /// </summary>
    public static void EnsureTracking() => RuntimeHelpers.RunClassConstructor(typeof(MapsuiRenderLoops).TypeHandle);

    /// <summary>Tracks <paramref name="control"/> so it is silenced after the test.</summary>
    public static T Track<T>(T control)
        where T : MapControl
    {
        ArgumentNullException.ThrowIfNull(control);
        lock (Gate)
            Live.AddOrUpdate(control, null);
        return control;
    }

    /// <summary>Whether <paramref name="control"/>'s render loop still invalidates it.</summary>
    public static bool IsSilenced(MapControl control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return RenderControllerField.GetValue(control) is not { } renderController
            || InvalidateCanvasField.GetValue(renderController) is null;
    }

    /// <summary>Stops <paramref name="control"/>'s render loop from invalidating it.</summary>
    public static void Silence(MapControl control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (RenderControllerField.GetValue(control) is { } renderController)
            InvalidateCanvasField.SetValue(renderController, null);
    }

    /// <summary>Silences every tracked control and stops tracking them.</summary>
    public static void SilenceAll()
    {
        lock (Gate)
        {
            foreach (var (control, _) in Live)
                Silence(control);
            Live.Clear();
        }
    }

    /// <summary>Silences the tracked Mapsui controls after each test in the assembly.</summary>
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class SilenceAllAttribute : Xunit.v3.BeforeAfterTestAttribute
    {
        /// <inheritdoc/>
        public override void Before(MethodInfo methodUnderTest, Xunit.v3.IXunitTest test) => EnsureTracking();

        /// <inheritdoc/>
        public override void After(MethodInfo methodUnderTest, Xunit.v3.IXunitTest test) => SilenceAll();
    }
}
