using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The Watch panel (#2043), driven through its automation ids.</summary>
public sealed class WatchPanelViewTests : IAsyncDisposable
{
    private readonly WatchRig _rig = new();

    public ValueTask DisposeAsync() => _rig.DisposeAsync();

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];

    private (WatchAreaState State, WatchAreaEditor Editor, WatchPanelViewModel Panel, Func<int> Picks) Create()
    {
        var state = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        var editor = new WatchAreaEditor(state);
        var picks = 0;
        var panel = new WatchPanelViewModel(state, _rig.Encounters, _rig.Reports, _rig.Anchored, new WatchPanelActions { Editor = editor, PickOnChart = () => picks++ });
        return (state, editor, panel, () => picks);
    }

    [AvaloniaFact]
    public void Nothing_watched_offers_new_area_and_pick_on_the_chart()
    {
        var (_, editor, panel, picks) = Create();
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel });

        Assert.True(host.IsShown("Watch.Empty"));
        Assert.False(host.IsShown("Watch.Areas"));

        host.Click(host.Find<Button>("Watch.Empty.PickOnChart"));
        Assert.Equal(1, picks());

        host.Click(host.Find<Button>("Watch.Empty.NewArea"));
        Assert.Equal(WatchDrawMode.NewArea, editor.Mode);
    }

    [AvaloniaFact]
    public void An_area_shows_its_sectors_limits_and_tabs()
    {
        var (state, _, panel, _) = Create();
        state.Put(
            new WatchArea("area-1", "Kestrel inner", Box(50.0, 0.0, 50.2, 0.3))
            {
                Sectors = [new WatchSector("sector-1", "West", Box(50.0, 0.0, 50.2, 0.15))],
            },
            WatchAreaColour.Indigo);
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel });

        Assert.False(host.IsShown("Watch.Empty"));
        Assert.True(host.IsShown("Watch.Areas"));
        Assert.Equal("Kestrel inner", host.Find<TextBlock>("Watch.Area.Name").Text);

        host.Click(host.Find<CheckBox>("Watch.Sector.Mine"));
        Assert.True(state.Current.MySectors.IsTicked(state.Current.Entries[0].Area, state.Current.Entries[0].Area.Sectors[0]));

        host.Click(host.Find<TabItem>("Watch.Tab.Encounters"));
        Assert.Equal(WatchPanelViewModel.EncountersTab, panel.SelectedTab);
        Assert.True(host.IsShown("Watch.Encounters.Empty"));

        host.Click(host.Find<TabItem>("Watch.Tab.Areas"));
        host.Click(host.Find<Button>("Watch.Area.Remove"));
        Assert.True(state.Current.IsEmpty);
        Assert.True(host.IsShown("Watch.Empty"));
    }
}
