using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui.Layers;
using Mapsui.Styles;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>The sonar's panel, depth block, depth basis and map drawing (#2139), found by automation id.</summary>
public sealed class SonarViewTests
{
    private static GeoPosition Ahead(double metres) => Wgs84Geodesy.GeodesicDestination(SonarRig.Start, 0, metres);

    private static string? Text(ViewHost host, string id) => host.Find<TextBlock>(id).Text;

    [AvaloniaFact]
    public void Panel_switches_the_sonar_on_and_sets_it_up()
    {
        using var rig = new SonarRig();
        rig.ReportPosition();
        using var list = rig.List();
        using var panel = rig.Panel(list);
        using var host = ViewHost.Show(new SonarPanelView { DataContext = panel }, width: 340, height: 1500);
        Assert.Equal("Off", Text(host, "Sonar.Status"));
        Assert.False(host.IsShown("Sonar.NotLive"));
        Assert.False(host.IsShown("Sonar.Findings"));

        host.Click(host.Find<ToggleSwitch>("Sonar.On"));
        rig.Run(5);
        host.Settle();

        Assert.True(rig.State.Current.IsOn);
        Assert.Equal("Running", Text(host, "Sonar.Status"));
        Assert.True(host.IsShown("Sonar.NotLive"));
        Assert.StartsWith("The sonar has seen ", Text(host, "Sonar.Ahead.Coverage"), StringComparison.Ordinal);
        Assert.Contains("Nothing found in the water the sonar has seen", Text(host, "Sonar.Ahead.Summary"), StringComparison.Ordinal);

        host.Click(host.Find<TabItem>("Sonar.Swath.Difference"));
        Assert.Equal(SonarSwathMode.Difference, rig.State.Current.Swath);
        Assert.True(host.IsShown("Sonar.Swath.Key"));

        host.Find<NumericUpDown>("Sonar.Draught").Value = 6.5m;
        host.Find<NumericUpDown>("Sonar.RequiredUkc").Value = 2m;
        host.Find<Slider>("Sonar.Opacity").Value = 0.5;
        host.Find<ComboBox>("Sonar.Vertical").SelectedIndex = 1;
        Assert.Equal(
            (6.5, 2, 0.5, EncDotNet.S100.DynamicSources.Sonar.SonarVerticalReductionMode.ReduceToChartDatum),
            (rig.State.Current.Draught, rig.State.Current.RequiredUkc, rig.State.Current.Opacity, rig.State.Current.Vertical));

        // An emptied box keeps the last value.
        host.Find<NumericUpDown>("Sonar.Draught").Value = null;
        Assert.Equal(6.5, rig.State.Current.Draught);

        host.Settle();

        // The only input is the simulator; with it off there's nothing to sound.
        var simulator = Assert.Single(host.FindAll<ToggleSwitch>("Sonar.Input.On"));
        Assert.Equal("Receiving pings", Text(host, "Sonar.Input.State"));
        host.Click(simulator);
        rig.Run(1);
        host.Settle();
        Assert.Equal("No sonar input is on", Text(host, "Sonar.Status"));
        Assert.Equal("Off", Text(host, "Sonar.Input.State"));
        Assert.False(host.IsShown("Sonar.AddShoal"));
        Assert.False(host.IsShown("Sonar.NotLive"));

        host.Click(host.Find<Button>("Sonar.SetUpInputs"));
        Assert.Equal(1, rig.ListsShown);
    }

    [AvaloniaFact]
    public void Settings_list_adds_changes_and_removes_a_sonar()
    {
        using var rig = new SonarRig();
        using var list = rig.List();
        using var host = ViewHost.Show(new SonarInputsView { DataContext = list }, width: 560, height: 1200);
        Assert.False(host.IsShown("SonarInputs.Editor"));
        Assert.False(host.IsShown("SonarInputs.Row.Remove"));

        host.Click(host.Find<Button>("SonarInputs.AddNetwork"));
        host.Settle();
        host.Find<TextBox>("SonarInputs.Editor.Address").Text = "boat";
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();
        Assert.StartsWith("Enter udp:PORT", Text(host, "SonarInputs.Editor.Error"), StringComparison.Ordinal);
        Assert.Single(rig.State.Current.Inputs);

        host.Find<TextBox>("SonarInputs.Editor.Address").Text = " tcp://boat:10120 ";
        host.Find<TextBox>("SonarInputs.Editor.Name").Text = "Bow sonar";
        host.Find<NumericUpDown>("SonarInputs.Editor.Aft").Value = 1.5m;
        host.Find<NumericUpDown>("SonarInputs.Editor.Clock").Value = -0.2m;
        host.Settle();
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();

        Assert.False(host.IsShown("SonarInputs.Editor"));
        var added = Assert.Single(rig.State.Current.InputsOn);
        Assert.Equal(("Bow sonar", "tcp://boat:10120", 1.5, -0.2), (added.DisplayName, added.Address, added.TransducerAftOfBow, added.ClockCorrection));
        Assert.Equal([false, true], host.FindAll<ToggleSwitch>("SonarInputs.Row.On").Select(t => t.IsChecked));
        Assert.Equal(["Off", "Ready: starts with the sonar"], host.FindAll<TextBlock>("SonarInputs.Row.State").Select(t => t.Text));

        // The simulator's switch takes the sonar's with it, and back.
        host.Click(host.FindAll<ToggleSwitch>("SonarInputs.Row.On")[0]);
        host.Settle();
        Assert.Equal([true, false], host.FindAll<ToggleSwitch>("SonarInputs.Row.On").Select(t => t.IsChecked));

        host.Click(host.FindAll<Button>("SonarInputs.Row.Edit")[1]);
        host.Settle();
        Assert.Equal("Edit Bow sonar", Text(host, "SonarInputs.Editor.Title"));
        host.Find<TextBox>("SonarInputs.Editor.Name").Text = string.Empty;
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();
        Assert.Equal(("tcp://boat:10120", false), (rig.State.Current.Inputs[1].DisplayName, rig.State.Current.Inputs[1].IsOn));

        var remove = Assert.Single(host.FindAll<Button>("SonarInputs.Row.Remove"), b => b.IsEffectivelyVisible);
        Assert.Equal("Remove tcp://boat:10120", AutomationProperties.GetName(remove));
        host.Click(remove);
        host.Settle();
        Assert.Equal([SonarInput.SimulatorId], rig.State.Current.Inputs.Select(i => i.Id));
    }

    [AvaloniaFact]
    public void Settings_list_picks_a_recording_and_edits_the_simulators_transducer()
    {
        using var rig = new SonarRig();
        using var list = rig.List();
        using var host = ViewHost.Show(new SonarInputsView { DataContext = list }, width: 560, height: 1200);

        host.Click(host.Find<Button>("SonarInputs.Row.Edit"));
        host.Settle();
        Assert.False(host.IsShown("SonarInputs.Editor.Address"));
        Assert.False(host.IsShown("SonarInputs.Editor.Clock"));
        host.Find<NumericUpDown>("SonarInputs.Editor.Depth").Value = 4m;
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        Assert.Equal(4, rig.State.Current.Inputs[0].TransducerDepth);

        var path = Path.GetTempFileName();
        try
        {
            rig.Picks.Enqueue(null);
            rig.Picks.Enqueue(path);
            host.Click(host.Find<Button>("SonarInputs.AddRecording"));
            host.Settle();
            host.Click(host.Find<Button>("SonarInputs.Editor.Browse"));
            host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
            host.Settle();
            Assert.Equal("This file doesn't exist.", Text(host, "SonarInputs.Editor.Error"));

            host.Click(host.Find<Button>("SonarInputs.Editor.Browse"));
            host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
            var recording = Assert.Single(rig.State.Current.InputsOn);
            Assert.Equal((SonarInputKind.Recording, path, Path.GetFileName(path)), (recording.Kind, recording.Address, recording.DisplayName));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void Panel_lists_what_the_sonar_found_and_shows_it_on_the_map()
    {
        using var rig = SonarRig.Running();
        GeoPosition? centred = null;
        using var list = rig.List();
        using var panel = rig.Panel(list, p => centred = p);
        using var host = ViewHost.Show(new SonarPanelView { DataContext = panel }, width: 340, height: 1500);

        host.Click(host.Find<Button>("Sonar.AddShoal"));
        rig.Run(5);
        host.Settle();

        var rows = host.FindAll<Button>("Sonar.Finding");
        Assert.Equal(2, rows.Count);
        Assert.StartsWith("Too little water: ", AutomationProperties.GetName(rows[0]), StringComparison.Ordinal);
        Assert.Contains("shallower than the chart", AutomationProperties.GetName(rows[1]), StringComparison.Ordinal);

        // The whole text is in the panel, on as many lines as it needs.
        var detail = host.FindAll<TextBlock>("Sonar.Finding.Detail")[0];
        Assert.InRange(detail.Bounds.Width, 1, 340);
        Assert.True(detail.TextLayout.TextLines.Count > 1);

        host.Click(rows[0]);
        Assert.NotNull(centred);

        // Rows stay put from look to look, so focus does too.
        rig.Run(2);
        host.Settle();
        Assert.Same(rows[0], host.FindAll<Button>("Sonar.Finding")[0]);

        host.Click(host.Find<Button>("Sonar.ClearShoals"));
        rig.Run(5);
        host.Settle();
        Assert.Empty(host.FindAll<Button>("Sonar.Finding"));
        Assert.False(host.Find<Button>("Sonar.ClearShoals").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void Object_information_shows_the_sonar_beside_the_charted_depth()
    {
        using var rig = SonarRig.Running();
        rig.Service.AddSimulatedShoal();
        rig.Run(5);
        var shoal = Assert.Single(rig.Service.Current.Report?.Findings ?? [], f => f.Kind == LookAheadFindingKind.UkcBreach);
        var report = TestPickReport.Create();
        report.AttachSonar(rig.Service);
        using var host = ViewHost.Show(new PickReportView { DataContext = report }, width: 420, height: 900);
        Pick(report, shoal.Position);
        host.Settle();

        Assert.True(host.IsShown("Pick.Sonar"));
        Assert.True(host.IsShown("Pick.Sonar.NotLive"));
        Assert.Equal("below the waterline", Text(host, "Pick.Sonar.Basis"));
        Assert.Equal("20.0 m on Mean Lower Low Water", Text(host, "Pick.Sonar.Charted"));
        Assert.Equal("22.0 m", Text(host, "Pick.Sonar.Adjusted"));
        Assert.Contains(" ± ", Text(host, "Pick.Sonar.Observed"), StringComparison.Ordinal);
        Assert.EndsWith("shallower than the chart", Text(host, "Pick.Sonar.Difference"), StringComparison.Ordinal);
        Assert.EndsWith(", confirmed", Text(host, "Pick.Sonar.Confidence"), StringComparison.Ordinal);
        Assert.Equal("0 s ago", Text(host, "Pick.Sonar.Age"));
        Assert.Equal("The charted depth is still the official one.", Text(host, "Pick.Sonar.Note"));
        Assert.Equal(
            $"{Math.Abs(shoal.Difference?.TotalMetres ?? 0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} m shallower than the chart",
            Text(host, "Pick.Sonar.Difference"));

        // It ages while the pick stays open, and goes with the sonar.
        rig.IsOwnShipOn = false;
        rig.Run(4);
        host.Settle();
        Assert.Equal("4 s ago", Text(host, "Pick.Sonar.Age"));
        rig.State.Update(c => c with { IsOn = false });
        rig.Run(1);
        host.Settle();
        Assert.False(host.IsShown("Pick.Sonar"));
    }

    [Fact]
    public void Object_information_says_why_there_is_no_comparison()
    {
        using var rig = SonarRig.Running();
        var report = TestPickReport.Create();
        report.AttachSonar(rig.Service);

        rig.Charts = new RouteCheckSources { Depth = rig.Charts.Depth };
        rig.Run(5);
        Pick(report, Ahead(80));
        Assert.Equal("Not compared: no water level brings the chart's datum to the waterline.", report.SonarDepth?.Note);

        rig.Charted = new ChartedDepth(20, ChartedDepthKind.Sounding, VerticalDatum: SonarRig.Mllw);
        rig.Charts = new RouteCheckSources { Depth = rig.Charts.Depth };
        rig.Run(5);
        Assert.StartsWith("The nearest charted depth is a sounding", report.SonarDepth?.Note, StringComparison.Ordinal);

        Pick(report, Ahead(5000));
        Assert.Null(report.SonarDepth);
    }

    [AvaloniaFact]
    public void Depth_basis_always_names_a_sonar_that_is_on()
    {
        using var rig = new SonarRig();
        var vm = DepthBasisIndicatorViewTests.Pill(DepthBasisIndicatorViewTests.Charted);
        using var host = ViewHost.Show(new DepthBasisIndicatorView { DataContext = vm }, width: 600, height: 40);
        vm.SetSonar(rig.Service.Current);
        Assert.Equal("Charted", vm.FullText);
        Assert.False(host.IsShown("Map.DepthBasis"));

        rig.State.Update(c => c with { IsOn = true });
        rig.ReportPosition();
        rig.Run(2);
        vm.SetSonar(rig.Service.Current);
        host.Settle();

        Assert.True(host.IsShown("Map.DepthBasis"));
        var pill = host.Find<Button>("Map.DepthBasis");
        Assert.Equal("Charted · Simulated sonar from waterline", ToolTip.GetTip(pill));
        Assert.Equal("Charted · Sim WL", vm.CompactText);
        Assert.Equal("Depth basis: Charted, live depths: Simulated sonar from waterline", AutomationProperties.GetName(pill));

        // With no chart loaded the pill still says the sonar is on.
        vm.Update(EncDotNet.S100.Viewer.Services.Depth.DepthBasis.Hidden, waterLevelLoaded: false, TimeFormat.Utc);
        host.Settle();
        Assert.True(host.IsShown("Map.DepthBasis"));
        Assert.Equal("Simulated sonar from waterline", vm.FullText);

        vm.SetSonar(SonarSnapshot.Off);
        host.Settle();
        Assert.False(host.IsShown("Map.DepthBasis"));
    }

    [Fact]
    public void Every_map_draws_the_same_swath_under_the_chart_and_the_findings_over_it()
    {
        using var rig = SonarRig.Running();
        var (left, right) = (new Map(), new Map());
        using var first = Controller(rig, left);
        using var second = Controller(rig, right);
        rig.Service.AddSimulatedShoal();
        rig.Run(5);

        foreach (var (map, controller) in new[] { (left, first), (right, second) })
        {
            Assert.Equal(S98DisplayPlane.Bathymetry, Assert.Single(map.Planes).Value);
            Assert.True(controller.SwathLayer?.Enabled);
            Assert.Equal(0.85, controller.SwathLayer?.Opacity ?? 0, 3);
            var labels = controller.Layer.Features.SelectMany(f => f.Styles.OfType<LabelStyle>().Select(l => l.GetLabelText(f))).ToList();
            Assert.Contains(labels, l => l is not null && l.StartsWith("UKC ", StringComparison.Ordinal));
        }

        var withFan = first.Layer.Features.Count();
        rig.State.Update(c => c with { Swath = SonarSwathMode.Off });
        rig.Run(1);
        Assert.False(first.SwathLayer?.Enabled);
        Assert.False(second.SwathLayer?.Enabled);

        // The fan goes with the swath; what was found ahead stays.
        Assert.InRange(first.Layer.Features.Count(), 1, withFan - 1);

        rig.State.Update(c => c with { IsOn = false });
        rig.Run(1);
        Assert.Empty(first.Layer.Features);

        second.Dispose();
        Assert.Empty(right.Planes);
        Assert.Empty(right.Overlays);
    }

    private static SonarOverlayController Controller(SonarRig rig, Map map) => new(
        map, map, rig.Service, new StubMeasureOverlayAppearanceProvider(), rig.MarinerSettings, rig.Time, static a => a(), static () => { });

    private static void Pick(PickReportViewModel report, GeoPosition at) => report.SetPicks(
        [
            new PickHit { FeatureType = "DepthArea", FeatureTypeName = "Depth area", FeatureRef = "1", DatasetFileName = "a.000", ProductSpec = "S-101", Attributes = [] },
        ],
        location: new PickLocation(at.Latitude, at.Longitude));

    private sealed class Map : IMapLayerCollection, IS100DynamicCoveragePlaneHost
    {
        public Dictionary<ILayer, S98DisplayPlane> Planes { get; } = [];

        public List<ILayer> Overlays { get; } = [];

        public void AddDynamicCoverageLayer(ILayer layer, S98DisplayPlane plane, int withinPlanePriority) => Planes.Add(layer, plane);

        public void RemoveDynamicCoverageLayer(ILayer layer) => Planes.Remove(layer);

        public void AddOverlayLayer(ILayer layer) => Overlays.Add(layer);

        public void RemoveOverlayLayer(ILayer layer) => Overlays.Remove(layer);

        public void SetBasemapLayer(ILayer? layer) { }

        public void AddRouteLayer(ILayer layer) { }

        public void RemoveRouteLayer(ILayer layer) { }

        public void AddToolLayer(ILayer layer) { }

        public void RemoveToolLayer(ILayer layer) { }
    }
}
