using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>The Helm panel as drawn: speed in knots, and a visible held state (own-ship UX design P5).</summary>
public sealed class HelmViewTests
{
    [AvaloniaFact]
    public void Hold_ShowsTheHeldLine_AndResume()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            50.8, -1.3, Angle.FromDegrees(90.0), Speed.FromKnots(6.5), DateTimeOffset.UnixEpoch));
        using var vm = new HelmViewModel(provider, provider, provider);
        using var host = ViewHost.Show(new HelmView { DataContext = vm }, width: 320, height: 600);

        Assert.Equal(6.5m, host.Find<NumericUpDown>("Helm.Speed").Value);
        Assert.False(host.IsShown("Helm.Held"));

        host.Click(host.Find<ToggleButton>("Helm.HoldResume"));
        vm.Refresh(); // the panel's 250 ms refresh timer, without waiting for it
        host.Settle();

        Assert.True(provider.IsHeld);
        Assert.Equal(0m, host.Find<NumericUpDown>("Helm.Speed").Value);
        Assert.True(host.IsShown("Helm.Held"));
        Assert.Contains("6.5", host.Find<TextBlock>("Helm.Held").Text);
    }
}
