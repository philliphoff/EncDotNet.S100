using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Views;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Viewer.Tests.Liveness;

/// <summary>"Not happening now" follows the clock and the kinds of the sources in use (#2236).</summary>
public sealed class NotLiveIndicatorTests
{
    private readonly TestLiveStatus _test = new();

    private string Summary => _test.ViewModel.IsVisible ? _test.ViewModel.Summary : string.Empty;

    [Fact]
    public void Live_sources_and_the_real_time_show_nothing()
    {
        _test.Ais.Set(("Receiver", DynamicSourceKind.Live));
        _test.ShowOwnShip(DynamicSourceKind.Live);
        _test.Real.Advance(TimeSpan.FromHours(3));

        Assert.False(_test.ViewModel.IsVisible);
        Assert.True(_test.Service.Current.IsLive);
        Assert.Equal(2, _test.Service.Current.Sources.Count);
    }

    [Fact]
    public void It_comes_and_goes_with_each_way_the_clock_can_differ()
    {
        _test.Clock.SetNow(TestLiveStatus.Start.AddHours(-2));
        Assert.Equal(Strings.NotLive_ClockMoved, Summary);
        _test.Clock.SetRate(4);
        Assert.Equal("Clock at 4×", Summary);
        _test.Clock.Pause();
        Assert.Equal(Strings.NotLive_ClockStopped, Summary);

        _test.Clock.Reset();
        Assert.Equal(string.Empty, Summary);
    }

    [Fact]
    public void It_comes_and_goes_with_an_ais_input_and_names_a_shared_reason_once()
    {
        _test.Ais.Set(("Receiver", DynamicSourceKind.Live), ("A", DynamicSourceKind.Simulated), ("B", DynamicSourceKind.Simulated), ("C", DynamicSourceKind.Replayed));

        Assert.Equal("AIS simulated · AIS recorded", Summary);
        Assert.Equal(["AIS: A", "AIS: B", "AIS: C"], _test.ViewModel.Reasons.Select(r => r.Title));
        Assert.Equal(Strings.AisInputs_ReplayedText, _test.ViewModel.Reasons[2].Text);

        _test.Ais.Set(("Receiver", DynamicSourceKind.Live));
        Assert.Equal(string.Empty, Summary);
    }

    [Fact]
    public void It_comes_and_goes_with_own_ship()
    {
        _test.ShowOwnShip(DynamicSourceKind.Simulated);
        Assert.Equal(Strings.NotLive_OwnShipSimulated, Summary);
        Assert.Equal(Strings.NotLive_OwnShipTitle, Assert.Single(_test.ViewModel.Reasons).Title);

        // A recording takes over, then a receiver.
        _test.OwnShipSource.IsPositionInput = true;
        _test.OwnShipSource.ActiveProviderName = "Track";
        _test.ShowOwnShip(DynamicSourceKind.Replayed);
        Assert.Equal(Strings.NotLive_OwnShipReplayed, Summary);
        Assert.Equal("Own ship: Track", Assert.Single(_test.ViewModel.Reasons).Title);
        _test.ShowOwnShip(DynamicSourceKind.Live);
        Assert.Equal(string.Empty, Summary);

        _test.ShowOwnShip(DynamicSourceKind.Simulated);
        _test.Settings.OwnShipOverlayEnabled = false;
        Assert.Equal(string.Empty, Summary);
    }

    [Fact]
    public void Own_ship_that_shadows_a_vessel_is_as_live_as_the_ais_it_comes_from()
    {
        _test.Ais.Set(("Receiver", DynamicSourceKind.Live));
        _test.ShowOwnShip(DynamicSourceKind.Simulated);

        // Before the vessel reports, own ship is still where the helm left it.
        _test.VesselLink.Status = new HelmVesselStatus(235000001, null, HelmVesselMode.Shadow, null, null);
        Assert.Equal(Strings.NotLive_OwnShipSimulated, Summary);

        _test.VesselLink.Status = new HelmVesselStatus(235000001, null, HelmVesselMode.Shadow, TestLiveStatus.Start, null);
        Assert.Equal(string.Empty, Summary);

        _test.VesselLink.Status = new HelmVesselStatus(235000001, null, HelmVesselMode.StartFrom, TestLiveStatus.Start, null);
        Assert.Equal(Strings.NotLive_OwnShipSimulated, Summary);
    }

    [Fact]
    public void It_comes_and_goes_with_the_sonar_which_needs_own_ship()
    {
        _test.Sonar.Update(c => c with { IsOn = true });
        Assert.Equal(string.Empty, Summary);

        _test.ShowOwnShip(DynamicSourceKind.Live);
        Assert.Equal(Strings.NotLive_SonarSimulated, Summary);

        _test.Sonar.Update(c => c.WithInputOn(SonarInput.SimulatorId, false));
        Assert.Equal(string.Empty, Summary);
    }

    [Fact]
    public void Statistics_and_fixes_that_change_nothing_raise_nothing()
    {
        _test.Ais.Set(("A", DynamicSourceKind.Simulated));
        _test.ShowOwnShip(DynamicSourceKind.Simulated);
        var raised = 0;
        _test.Service.Changed += (_, _) => raised++;

        _test.Ais.Tick();
        _test.ShowOwnShip(DynamicSourceKind.Simulated);

        Assert.Equal(0, raised);
    }

    [Fact]
    public void The_reasons_say_how_the_clock_differs()
    {
        _test.Clock.SetNow(TestLiveStatus.Start.AddHours(-2));
        Assert.Equal("Moved from the real time by −2 h", Assert.Single(_test.ViewModel.Reasons).Text);

        _test.Clock.SetNow(TestLiveStatus.Start.AddSeconds(5));
        Assert.Equal(Strings.NotLive_ClockMovedSlightly, Assert.Single(_test.ViewModel.Reasons).Text);

        _test.Clock.SetNow(TestLiveStatus.Start.AddHours(-2));
        _test.Clock.Pause();
        Assert.Contains("06:00", Assert.Single(_test.ViewModel.Reasons).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Get_live_status_returns_the_same_state()
    {
        _test.Ais.Set(("Receiver", DynamicSourceKind.Live), ("Demo", DynamicSourceKind.Replayed));
        _test.ShowOwnShip(DynamicSourceKind.Simulated);
        _test.Clock.SetNow(TestLiveStatus.Start.AddHours(1));

        var wire = McpAdapterShared.Translate(new GetLiveStatusTool(_test.Service).Invoke());

        var json = JsonNode.Parse(Assert.IsType<TextContentBlock>(wire.Content[0]).Text)!;
        Assert.False((bool?)json["live"]);
        Assert.Equal(["Clock moved", "AIS recorded", "Own ship simulated"], json["reasons"]!.AsArray().Select(r => (string?)r));
        Assert.Equal(3600, (double?)json["clock"]!["offsetSeconds"]);
        Assert.Equal(
            [("ais", "Receiver", "live"), ("ais", "Demo", "replayed"), ("own_ship", null, "simulated")],
            json["sources"]!.AsArray().Select(s => ((string?)s!["role"], (string?)s["name"], (string?)s["kind"])));
    }

    [AvaloniaFact]
    public void The_label_shows_on_the_map_and_its_flyout_gives_the_reasons()
    {
        using var host = ViewHost.Show(new NotLiveIndicatorView { DataContext = _test.ViewModel }, width: 700, height: 300);
        Assert.False(host.IsShown("Map.NotLive"));

        _test.Ais.Set(("Demo", DynamicSourceKind.Simulated));
        host.Settle();

        var button = host.Find<Button>("Map.NotLive");
        Assert.Equal("Not happening now: AIS simulated", AutomationProperties.GetName(button));
        button.Flyout!.ShowAt(button);
        host.Settle();
        Assert.Equal(1, host.Find<ItemsControl>("Map.NotLive.Reasons").ItemCount);

        _test.Ais.Set();
        host.Settle();
        Assert.False(host.IsShown("Map.NotLive"));
    }
}
