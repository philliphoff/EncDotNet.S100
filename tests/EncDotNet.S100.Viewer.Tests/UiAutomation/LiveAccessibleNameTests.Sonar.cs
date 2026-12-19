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
        using var list = rig.List();
        using var panel = rig.Panel(list);
        using var host = ViewHost.Show(new SonarPanelView { DataContext = panel }, width: 340, height: 1500);

        // The findings are buttons, not list rows.
        await AssertRealNamesAsync(host, minimumRows: 0);
    }

    [AvaloniaFact]
    public async Task Sonar_inputs_have_real_names()
    {
        using var rig = new SonarRig(c => c.WithInput(SonarRig.Sonar("10120")));
        using var list = rig.List();
        list.AddNetworkCommand.Execute(null);
        using var host = ViewHost.Show(new SonarInputsView { DataContext = list }, width: 560, height: 1000);

        await AssertRealNamesAsync(host, minimumRows: 0);
    }
}
