using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

public sealed partial class LiveAccessibleNameTests
{
    [AvaloniaFact]
    public async Task Route_traffic_rows_have_real_names()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.ReportLaterCrossing();
        f.Next();
        var panel = TestRoutesPanel.Create(f.Routes, traffic: f.ViewModel());
        using var host = ViewHost.Show(new RoutesView { DataContext = panel }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }
}
