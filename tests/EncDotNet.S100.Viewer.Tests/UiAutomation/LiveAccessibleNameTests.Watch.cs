using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

public sealed partial class LiveAccessibleNameTests
{
    [AvaloniaFact]
    public async Task Watch_area_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        GeoPosition[] Box(double s, double w, double n, double e) => [new(s, w), new(n, w), new(n, e), new(s, e), new(s, w)];
        var state = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        state.Put(
            new WatchArea("area-1", "Kestrel inner", Box(50.0, 0.0, 50.2, 0.3))
            {
                Sectors = [new WatchSector("sector-1", "West", Box(50.0, 0.0, 50.2, 0.15))],
                Limits = WatchAreaSettingsMapping.Limits(WatchLimitsPreset.Custom, 0.3, 8),
            },
            WatchAreaColour.Indigo);
        var panel = new WatchPanelViewModel(state, rig.Encounters, new WatchPanelActions { Editor = new WatchAreaEditor(state) });
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 900);

        // The tabs are the panel's items; the areas are cards, not list rows.
        await AssertRealNamesAsync(host, minimumRows: 0);
    }

    [AvaloniaFact]
    public async Task Watch_encounter_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        rig.PutHarbour("west");
        rig.ReportCrossing();
        rig.Run(8);
        rig.Selection.Select(WatchRig.Pair);
        using var host = ViewHost.Show(new WatchEncountersView { DataContext = rig.Encounters }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }
}
