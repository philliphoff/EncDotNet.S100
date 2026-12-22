using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The shore watch's reports, reporting lines and traffic log (#2047).</summary>
public sealed class WatchReportTests : IAsyncDisposable
{
    private readonly WatchRig _rig = new();
    private readonly ViewerSettings _settings = new() { IsReadOnly = true };

    public ValueTask DisposeAsync() => _rig.DisposeAsync();

    private WatchPanelViewModel Panel(Func<WatchArea, WatchArea>? addChartLines = null) => new(
        _rig.Areas, _rig.Encounters, _rig.Reports, _rig.Anchored,
        new WatchPanelActions { Editor = new WatchAreaEditor(_rig.Areas), AddChartLines = addChartLines ?? (a => a) });

    private void Cross()
    {
        _rig.PutHarbour("west");
        _rig.PutGate();
        _rig.CrossGate();
    }

    [Fact]
    public void A_crossing_is_due_then_overdue_and_counts_only_then()
    {
        Cross();

        var row = Assert.Single(_rig.Reports.Due);
        Assert.Equal("SEA SPRITE", row.Title);
        Assert.StartsWith("RP 1 Gull Point · inbound · ", row.Detail);
        Assert.Equal("VHF 12 · KESTREL VTS", row.Expect);
        Assert.Equal(("Due", "just now"), (row.StateText, row.Time));
        Assert.Equal(0, _rig.Reports.OverdueCount);

        _rig.Run(180);
        Assert.Same(row, Assert.Single(_rig.Reports.Due));
        Assert.Equal(("Overdue", "3 min"), (row.StateText, row.Time));
        Assert.True(row.IsOverdue);
        Assert.Equal(1, _rig.Reporting.Current.OverdueCount);
        Assert.Equal(1, Panel().Reports.Count);
    }

    [Fact]
    public void Answering_moves_the_report_and_is_logged_and_can_be_corrected()
    {
        Cross();
        _rig.Run(180);

        _rig.Reports.ReportedCommand.Execute(_rig.Reports.Due[0]);

        Assert.False(_rig.Reports.HasDue);
        Assert.Equal(0, _rig.Reporting.Current.OverdueCount);
        var answered = Assert.Single(_rig.Reports.Answered);
        Assert.Equal("Reported", answered.StateText);
        Assert.Equal(
            ["SEA SPRITE reported at RP 1 Gull Point", "SEA SPRITE crossed RP 1 Gull Point, inbound"],
            _rig.Reports.Log.Take(2).Select(l => l.Text));

        _rig.Reports.ChangeAnswerCommand.Execute(answered);
        Assert.Equal("Not required", Assert.Single(_rig.Reports.Answered).StateText);
        Assert.Equal("SEA SPRITE at RP 1 Gull Point: not required", _rig.Reports.Log[0].Text);
    }

    [Fact]
    public void Another_operators_report_is_listed_apart_and_never_counts()
    {
        _rig.PutHarbour("east");
        _rig.PutGate();
        _rig.CrossGate();
        _rig.Run(180);

        Assert.False(_rig.Reports.HasDue);
        var row = Assert.Single(_rig.Reports.Others);
        Assert.False(row.CanAnswer || row.IsOverdue);
        Assert.Contains("West", row.Detail);
        Assert.Equal(0, _rig.Reporting.Current.OverdueCount);

        // Taking over the sector makes it the operator's at once.
        _rig.Areas.SetMine(new WatchSectorKey("harbour", "west"), true);
        Assert.True(Assert.Single(_rig.Reports.Due).IsOverdue);
        Assert.Equal(1, _rig.Reporting.Current.OverdueCount);
    }

    [Fact]
    public void Ticking_a_sector_between_two_positions_doesnt_lose_the_crossing()
    {
        _rig.PutHarbour();
        _rig.PutGate();
        var gate = new GeoPosition(47.60, WatchRig.GateLongitude);
        _rig.Fixture.Report(WatchRig.Sprite, RouteTraffic.RouteTrafficFixture.At(gate, 270, 0.1), 90, 12, "SEA SPRITE");
        _rig.Run(30);
        _rig.Areas.SetMine(new WatchSectorKey("harbour", "west"), true);
        _rig.Run(30);
        _rig.Fixture.Report(WatchRig.Sprite, RouteTraffic.RouteTrafficFixture.At(gate, 90, 0.1), 90, 12, "SEA SPRITE");
        _rig.Run(1);

        Assert.Single(_rig.Reports.Due);
    }

    [Fact]
    public void Removing_the_area_takes_its_reports_and_keeps_the_log()
    {
        Cross();
        _rig.Areas.Remove("harbour");

        Assert.False(_rig.Reports.HasDue);
        Assert.True(_rig.Reports.HasLog);
    }

    [Fact]
    public void The_empty_state_says_how_many_lines_are_watched()
    {
        _rig.PutHarbour();
        _rig.CrossGate();
        Assert.Equal("Nothing due", _rig.Reports.EmptyTitle);
        Assert.Equal("Your areas have no reporting lines. Add them in the Areas tab.", _rig.Reports.EmptyBody);

        _rig.PutGate();
        Assert.Equal(
            "1 reporting line in Harbour. A vessel that crosses one appears here until you answer.", _rig.Reports.EmptyBody);
    }

    [Fact]
    public async Task Export_writes_the_whole_log()
    {
        Assert.False(_rig.Reports.ExportCommand.CanExecute(null));
        Cross();
        _rig.ExportFile = Path.GetTempFileName();
        try
        {
            await _rig.Reports.ExportCommand.ExecuteAsync(null);

            Assert.Matches(@"^traffic-log-\d{8}-\d{4}Z\.csv$", _rig.SuggestedExport);
            Assert.Equal(_rig.Reporting.Log.ToCsv(), await File.ReadAllTextAsync(_rig.ExportFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(_rig.ExportFile);
        }
    }

    [Fact]
    public void Lines_are_kept_in_settings_and_restored()
    {
        var state = new WatchAreaState(_settings);
        var line = new ReportingLine(WatchRig.Gate())
        {
            IsFromPoint = true,
            Rule = new ReportingRule(Length.FromMetres(50), [80, 81]),
            Source = new WatchFeatureLink("cell", "rcp1", "RadioCallingInPoint"),
        };
        state.Put(
            new WatchArea("a", "A", FakeWatchReports.Triangle) { ReportingLines = [line] },
            WatchAreaColour.Indigo);

        var restored = Assert.Single(new WatchAreaState(_settings).Current.Entries[0].Area.ReportingLines);

        Assert.Equal((line.Id, line.Name, true, line.Source), (restored.Id, restored.Name, restored.IsFromPoint, restored.Source));
        Assert.Equal(line.Positions, restored.Positions);
        Assert.Equal(line.Directions, restored.Directions);
        Assert.Equal((line.TrafficFlow, line.OverdueAfter, line.CallSign), (restored.TrafficFlow, restored.OverdueAfter, restored.CallSign));
        Assert.Equal(50, restored.Rule.MinimumLength?.TotalMetres);
        Assert.Equal([80, 81], restored.Rule.ShipTypes);
        Assert.Equal(["VHF0012"], restored.CommunicationChannels);
    }

    [Fact]
    public void A_drawn_line_takes_two_points_and_its_ends_can_be_moved()
    {
        _rig.PutHarbour();
        var editor = new WatchAreaEditor(_rig.Areas);

        Assert.True(editor.BeginNewLine("harbour"));
        editor.AddVertex(new GeoPosition(47.56, -122.44));
        Assert.False(editor.CanFinish);
        editor.AddVertex(new GeoPosition(47.60, -122.44));
        Assert.True(editor.Finish());
        var line = Assert.Single(_rig.Areas.Current.Entries[0].Area.ReportingLines);
        Assert.False(line.IsFromPoint);

        Assert.True(editor.BeginEditLine("harbour", line.Id));
        Assert.False(editor.RemoveVertex(0));
        editor.MoveVertex(1, new GeoPosition(47.64, -122.44));
        Assert.True(editor.Finish());
        Assert.Equal(47.64, Assert.Single(_rig.Areas.Current.Entries[0].Area.ReportingLines).Positions[1].Latitude);

        // A charted line is chart data.
        _rig.Areas.PutLine("harbour", new ReportingLine(line) { Source = new WatchFeatureLink("cell", "c", "RadioCallingInPoint") });
        Assert.False(editor.BeginEditLine("harbour", line.Id));
    }

    [Fact]
    public void Reshaping_an_area_keeps_its_lines_and_adds_only_those_newly_reached()
    {
        _rig.PutHarbour();
        _rig.PutGate();
        ReportingLine Charted(string id, double longitude) =>
            new(id, id, [new(47.58, longitude), new(47.62, longitude)]) { Source = new WatchFeatureLink("cell", id, "RadioCallingInPoint") };
        var chart = new[] { Charted("removed", -122.35), Charted("reached", -122.28) };
        var editor = new WatchAreaEditor(_rig.Areas, addChartLines: area => new WatchArea(area)
        {
            ReportingLines = [.. area.ReportingLines, .. chart.Where(c => area.Contains(c.Midpoint) && area.ReportingLines.All(l => l.Id != c.Id))],
        });

        Assert.True(editor.BeginEditArea("harbour"));
        for (var i = 0; i < editor.Vertices.Count; i++)
        {
            if (editor.Vertices[i].Longitude > -122.4)
                editor.MoveVertex(i, new GeoPosition(editor.Vertices[i].Latitude, -122.25));
        }

        Assert.True(editor.Finish());
        Assert.Equal(["gate", "reached"], _rig.Areas.Current.Entries[0].Area.ReportingLines.Select(l => l.Id));
    }

    [Fact]
    public void Unnamed_charted_lines_are_numbered()
    {
        var source = new WatchFeatureLink("cell", "1", "RadioCallingInPoint");
        ReportingLine Unnamed(string id) => new(id, "RadioCallingInPoint", [new(47.56, -122.45), new(47.64, -122.45)]) { Source = source };
        var area = new WatchArea("a", "A", FakeWatchReports.Triangle)
        {
            ReportingLines = [Unnamed("1"), WatchRig.Gate(), Unnamed("2")],
        };

        Assert.Equal(
            ["Calling-in point 1", "RP 1 Gull Point", "Calling-in point 2"],
            ChartWatchFeatures.WithNames(area).ReportingLines.Select(l => l.Name));
    }

    [Fact]
    public void The_map_shows_a_line_grey_then_amber_with_a_count_then_red()
    {
        Cross();
        _rig.CrossGate(99, name: null, latitude: 47.61);

        WatchAreaOverlayScene.SceneLine Line() => Assert.Single(WatchAreaOverlayScene.Build(
            _rig.Areas.Current, null, WatchLineStatus.Of(_rig.Reporting.Current, _rig.Fixture.Clock.GetUtcNow()), [], PaletteType.Day).Areas[0].Lines);
        var due = Line();
        Assert.Equal((WatchAreaColours.Due(PaletteType.Day), 2, null), (due.Colour, due.Status?.Open, due.Status?.OverdueText));
        Assert.Equal([90], due.Arrows);

        _rig.Run(90);
        var overdue = Line();
        Assert.Equal(WatchAreaColours.Overdue(PaletteType.Day), overdue.Colour);
        Assert.Equal("Overdue 3 min", overdue.Status?.OverdueText);

        foreach (var row in _rig.Reports.Due.ToList())
            _rig.Reports.NotRequiredCommand.Execute(row);
        Assert.Equal((WatchAreaColours.Other(PaletteType.Day), null), (Line().Colour, Line().Status));
    }

    [Fact]
    public void A_two_way_line_has_arrows_both_ways_and_a_moved_one_is_only_the_draft()
    {
        _rig.PutHarbour();
        _rig.Areas.PutLine("harbour", new ReportingLine(WatchRig.Gate()) { TrafficFlow = TrafficFlow.TwoWay });
        var editor = new WatchAreaEditor(_rig.Areas);
        WatchAreaOverlayScene Scene() => WatchAreaOverlayScene.Build(
            _rig.Areas.Current, editor, new Dictionary<(string, string), WatchLineStatus>(), [], PaletteType.Day);

        Assert.Equal([90, 270], Scene().Areas[0].Lines[0].Arrows);
        Assert.True(editor.BeginEditLine("harbour", "gate"));
        Assert.Empty(Scene().Areas[0].Lines);
        Assert.True(Scene().Draft?.IsLine);
    }

    [AvaloniaFact]
    public void The_reports_tab_answers_with_one_click()
    {
        Cross();
        var panel = Panel();
        panel.SelectedTab = WatchPanelViewModel.ReportsTab;
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 900);

        Assert.True(host.IsShown("Watch.Reports.Due"));
        Assert.False(host.IsShown("Watch.Reports.Empty"));
        host.Click(host.Find<Button>("Watch.Report.ShowOnChart"));
        Assert.Single(_rig.Centred);
        Assert.Equal(WatchRig.Sprite, _rig.SelectedVessel.Mmsi);

        Assert.Equal("SEA SPRITE reported", Avalonia.Automation.AutomationProperties.GetName(host.Find<Button>("Watch.Report.Reported")));
        host.Click(host.Find<Button>("Watch.Report.Reported"));
        Assert.True(host.IsShown("Watch.Reports.Empty"));
        Assert.Equal("Reported", Assert.Single(_rig.Reports.Answered).StateText);
    }

    [AvaloniaFact]
    public void The_areas_tab_changes_a_lines_rule_and_overdue_time()
    {
        _rig.PutHarbour();
        _rig.PutGate();
        var panel = Panel();
        panel.SelectedTab = WatchPanelViewModel.AreasTab;
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 1200);
        ReportingLine Line() => _rig.Areas.Current.Entries[0].Area.ReportingLines[0];

        Assert.Equal("Drawn on the map · all vessels · overdue after 2 min", host.Find<TextBlock>("Watch.Line.Summary").Text);
        host.Click(host.Find<Avalonia.Controls.Primitives.ToggleButton>("Watch.Line.Edit"));
        host.Click(host.Find<CheckBox>("Watch.Line.ForAll"));
        Assert.Equal(50, Line().Rule.MinimumLength?.TotalMetres);
        host.Find<NumericUpDown>("Watch.Line.OverdueAfter").Value = 10;
        host.Settle();
        Assert.Equal(TimeSpan.FromMinutes(10), Line().OverdueAfter);
        Assert.Equal("Drawn on the map · from 50 m · overdue after 10 min", host.Find<TextBlock>("Watch.Line.Summary").Text);

        host.Click(host.Find<Button>("Watch.Line.Remove"));
        Assert.Empty(_rig.Areas.Current.Entries[0].Area.ReportingLines);
    }

    [Fact]
    public void Ship_type_groups_that_overlap_dont_clear_each_other()
    {
        _rig.PutHarbour();
        _rig.Areas.PutLine("harbour", new ReportingLine(WatchRig.Gate()) { Rule = new ReportingRule(Length.FromMetres(50), []) });
        var line = Panel().Areas[0].Lines[0];
        WatchShipTypeGroup Group(string name) => line.ShipTypeGroups.Single(g => g.Name == name);

        Group("Tankers").IsIncluded = true;
        Group("Dangerous cargo").IsIncluded = true;
        Group("Dangerous cargo").IsIncluded = false;

        Assert.True(Group("Tankers").IsIncluded);
        Assert.Equal(Enumerable.Range(80, 10), _rig.Areas.Current.Entries[0].Area.ReportingLines[0].Rule.ShipTypes);
    }
}
