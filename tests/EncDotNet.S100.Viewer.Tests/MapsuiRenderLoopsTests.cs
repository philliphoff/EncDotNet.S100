using Avalonia.Controls;
using EncDotNet.S100.Viewer.Tests.Headless;
using Mapsui.UI.Avalonia;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="MapsuiRenderLoops"/> (#1814): Mapsui controls made by a test stop
/// reaching Avalonia's dispatcher once the test ends.
/// </summary>
public sealed class MapsuiRenderLoopsTests
{
    [AvaloniaFact]
    public void Silencing_a_control_clears_its_render_loops_invalidate_callback()
    {
        using var control = new MapControl();
        Assert.False(MapsuiRenderLoops.IsSilenced(control));

        MapsuiRenderLoops.Silence(control);

        Assert.True(MapsuiRenderLoops.IsSilenced(control));
    }

    [AvaloniaFact]
    public void A_tracked_control_is_silenced_with_the_rest()
    {
        using var control = MapsuiRenderLoops.Track(new MapControl());

        MapsuiRenderLoops.SilenceAll();

        Assert.True(MapsuiRenderLoops.IsSilenced(control));
    }

    [AvaloniaFact]
    public void A_control_loaded_into_a_window_is_tracked()
    {
        MapsuiRenderLoops.EnsureTracking();
        using var control = new MapControl();
        var window = new Window { Content = control, Width = 200, Height = 100 };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        MapsuiRenderLoops.SilenceAll();

        Assert.True(MapsuiRenderLoops.IsSilenced(control));
        window.Close();
    }
}
