using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Sonar;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

public sealed partial class LiveAccessibleNameTests
{
    [AvaloniaFact]
    public async Task Sonar_panel_has_real_names()
    {
        using var rig = SonarRig.Running();
        rig.Service.AddSimulatedShoal();
        rig.Run(5);
        using var panel = rig.Panel();
        using var host = ViewHost.Show(new SonarPanelView { DataContext = panel }, width: 340, height: 1500);

        // The findings are buttons, not list rows.
        await AssertRealNamesAsync(host, minimumRows: 0);
    }
}
