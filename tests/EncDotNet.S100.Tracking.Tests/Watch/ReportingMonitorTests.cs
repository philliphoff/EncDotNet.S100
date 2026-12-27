using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;
using static EncDotNet.S100.Tracking.Tests.Watch.ReportingLineTests;

namespace EncDotNet.S100.Tracking.Tests.Watch;

/// <summary>The reporting monitor and traffic log (issue #2046, design note P4 and Q5).</summary>
public sealed class ReportingMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    private static readonly ReportingVessel Tanker = new(TargetId.ForMmsi(235000001))
    {
        Name = "SYNTH TANKER",
        Length = Length.FromMetres(180),
        ShipType = 80,
    };

    private static readonly ReportingVessel Yacht = new(TargetId.ForMmsi(235000002))
    {
        Name = "SYNTH YACHT",
        Length = Length.FromMetres(12),
        ShipType = 37,
    };

    // An approach area 49.9..50.1 N, 0.1 W..0.1 E, with a northbound inbound
    // calling-in line along 50.0 N, for vessels of 50 m or tankers.
    private static WatchAreaSet Approach(TimeSpan? overdueAfter = null)
    {
        var line = new ReportingLine("alpha", "Alpha", [new(50.0, -0.01), new(50.0, 0.01)])
        {
            Directions = [Angle.FromDegrees(0)],
            TrafficFlow = TrafficFlow.Inbound,
            Rule = new ReportingRule(Length.FromMetres(50), [80, 81, 82, 83, 84]),
            OverdueAfter = overdueAfter ?? ReportingLine.DefaultOverdueAfter,
            CommunicationChannels = ["14"],
            CallSign = "SYNTH VTS",
        };
        return new WatchAreaSet(
        [
            new WatchArea("approach", "Approach", Box(49.9, -0.1, 50.1, 0.1))
            {
                ReportingLines = [line],
                Sectors = [new WatchSector("n", "North", Box(49.95, -0.1, 50.1, 0.1))],
            },
        ]);
    }

    [Fact]
    public void A_crossing_in_the_reporting_direction_makes_a_due_item()
    {
        var monitor = new ReportingMonitor(Approach());
        var changes = new List<ReportItemsChangedEventArgs>();
        monitor.ItemsChanged += (_, e) => changes.Add(e);

        Assert.Empty(monitor.Observe(Tanker, new(49.99, 0.0), T0));
        var logged = monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(2));

        var crossing = Assert.Single(logged);
        Assert.Equal(TrafficLogEntryKind.LineCrossed, crossing.Kind);
        Assert.True(crossing.ReportRequired);

        var item = Assert.Single(monitor.Items);
        Assert.Equal(ReportItemState.Due, item.State);
        Assert.True(item.IsOpen);
        Assert.Same(Tanker, item.Vessel);
        Assert.Equal("approach", item.Area.Id);
        Assert.Equal("alpha", item.Line.Id);
        Assert.Equal(["14"], item.Line.CommunicationChannels);
        Assert.Equal("SYNTH VTS", item.Line.CallSign);
        Assert.Equal("North", item.Sector?.Name);
        Assert.Equal(T0.AddMinutes(1), item.CrossedAt);
        Assert.Equal(T0.AddMinutes(6), item.DueBy);
        Assert.Equal(0, item.Course.TotalDegrees, 6);
        Assert.Equal(item.Id, crossing.ReportItemId);

        var change = Assert.Single(changes);
        Assert.Same(item, Assert.Single(change.Added));
    }

    [Fact]
    public void A_crossing_against_the_flow_is_logged_without_an_item()
    {
        var monitor = new ReportingMonitor(Approach());

        monitor.Observe(Tanker, new(50.01, 0.0), T0);
        var crossing = Assert.Single(monitor.Observe(Tanker, new(49.99, 0.0), T0.AddMinutes(2)));

        Assert.False(crossing.ReportRequired);
        Assert.Null(crossing.ReportItemId);
        Assert.Empty(monitor.Items);
    }

    [Fact]
    public void A_vessel_the_rule_doesnt_cover_is_logged_without_an_item()
    {
        var monitor = new ReportingMonitor(Approach());

        monitor.Observe(Yacht, new(49.99, 0.0), T0);
        var crossing = Assert.Single(monitor.Observe(Yacht, new(50.01, 0.0), T0.AddMinutes(2)));

        Assert.False(crossing.ReportRequired);
        Assert.Empty(monitor.Items);
        Assert.Single(monitor.Log.Entries);
    }

    [Fact]
    public void A_due_item_is_overdue_after_the_lines_time()
    {
        var monitor = new ReportingMonitor(Approach(TimeSpan.FromMinutes(3)));
        monitor.Observe(Tanker, new(49.99, 0.0), T0);
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(2));   // crossed at T0 + 1 min
        var changes = new List<ReportItemsChangedEventArgs>();
        monitor.ItemsChanged += (_, e) => changes.Add(e);

        Assert.Empty(monitor.Update(T0.AddMinutes(3.99)));
        Assert.Equal(ReportItemState.Due, Assert.Single(monitor.Items).State);

        var overdue = Assert.Single(monitor.Update(T0.AddMinutes(4)));
        Assert.Equal(ReportItemState.Overdue, overdue.State);
        Assert.True(overdue.IsOpen);
        Assert.Equal(ReportItemState.Overdue, Assert.Single(monitor.Items).State);
        Assert.Same(overdue, Assert.Single(Assert.Single(changes).Changed));

        Assert.Empty(monitor.Update(T0.AddMinutes(10)));
    }

    [Fact]
    public void The_operators_answer_closes_the_item_and_is_logged()
    {
        var monitor = new ReportingMonitor(Approach());
        monitor.Observe(Tanker, new(49.99, 0.0), T0);
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(2));
        var id = Assert.Single(monitor.Items).Id;

        var reported = monitor.Answer(id, ReportAnswer.Reported, T0.AddMinutes(3));

        Assert.NotNull(reported);
        Assert.Equal(ReportItemState.Reported, reported.State);
        Assert.Equal(T0.AddMinutes(3), reported.AnsweredAt);
        Assert.False(reported.IsOpen);
        Assert.Empty(monitor.Update(T0.AddHours(1)));

        var answer = monitor.Log.Entries[^1];
        Assert.Equal(TrafficLogEntryKind.ReportAnswered, answer.Kind);
        Assert.Equal(ReportAnswer.Reported, answer.Answer);
        Assert.Equal(id, answer.ReportItemId);
        Assert.Equal(T0.AddMinutes(3), answer.Time);

        Assert.Equal(ReportItemState.NotRequired, monitor.Answer(id, ReportAnswer.NotRequired, T0.AddMinutes(4))?.State);
        Assert.Null(monitor.Answer("missing", ReportAnswer.Reported, T0));

        Assert.Equal(1, monitor.RemoveAnswered());
        Assert.Empty(monitor.Items);
        Assert.Null(monitor.Find(id));
        Assert.Equal(3, monitor.Log.Count);
    }

    [Fact]
    public void An_open_item_isnt_repeated_when_the_vessel_crosses_again()
    {
        var monitor = new ReportingMonitor(Approach());

        monitor.Observe(Tanker, new(49.99, 0.0), T0);
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(1));
        monitor.Observe(Tanker, new(49.99, 0.0), T0.AddMinutes(2));
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(3));

        var item = Assert.Single(monitor.Items);
        Assert.Equal(3, monitor.Log.Count);
        Assert.Equal(item.Id, monitor.Log.Entries[^1].ReportItemId);

        monitor.Answer(item.Id, ReportAnswer.Reported, T0.AddMinutes(4));
        monitor.Observe(Tanker, new(49.99, 0.0), T0.AddMinutes(5));
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(6));
        Assert.Equal(2, monitor.Items.Count);
    }

    [Fact]
    public void A_long_gap_an_old_position_or_a_forgotten_vessel_finds_no_crossing()
    {
        var monitor = new ReportingMonitor(Approach());

        monitor.Observe(Tanker, new(49.99, 0.0), T0);
        Assert.Empty(monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(11)));

        Assert.Empty(monitor.Observe(Tanker, new(49.99, 0.0), T0.AddMinutes(10)));

        monitor.Forget(Tanker.Id);
        monitor.Observe(Tanker, new(49.99, 0.0), T0.AddMinutes(12));
        monitor.MaximumGap = TimeSpan.FromMinutes(30);
        Assert.Single(monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(30)));
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.MaximumGap = TimeSpan.Zero);
    }

    [Fact]
    public void Area_entries_and_exits_are_logged()
    {
        var monitor = new ReportingMonitor(Approach());

        Assert.Empty(monitor.Observe(Yacht, new(49.85, 0.0), T0));
        var entered = Assert.Single(monitor.Observe(Yacht, new(49.96, 0.0), T0.AddMinutes(5)));
        Assert.Empty(monitor.Observe(Yacht, new(49.97, 0.0), T0.AddMinutes(6)));
        var exited = Assert.Single(monitor.Observe(Yacht, new(49.97, 0.2), T0.AddMinutes(10)));

        Assert.Equal(TrafficLogEntryKind.AreaEntered, entered.Kind);
        Assert.Equal("approach", entered.AreaId);
        Assert.Equal("Approach", entered.AreaName);
        Assert.Equal("North", entered.SectorName);
        Assert.Equal(new GeoPosition(49.96, 0.0), entered.Position);
        Assert.Equal(T0.AddMinutes(5), entered.Time);
        Assert.Null(entered.LineId);

        Assert.Equal(TrafficLogEntryKind.AreaExited, exited.Kind);
        Assert.Equal(T0.AddMinutes(10), exited.Time);
        Assert.Equal(2, monitor.Log.Count);
    }

    [Fact]
    public void A_vessel_first_heard_inside_or_after_the_areas_change_isnt_entered()
    {
        var monitor = new ReportingMonitor(Approach());

        Assert.Empty(monitor.Observe(Yacht, new(49.96, 0.0), T0));

        monitor.Areas = WatchAreaSet.Empty;
        Assert.Empty(monitor.Observe(Yacht, new(49.85, 0.0), T0.AddMinutes(1)));
        monitor.Areas = Approach();
        Assert.Empty(monitor.Observe(Yacht, new(49.96, 0.0), T0.AddMinutes(2)));
        Assert.Single(monitor.Observe(Yacht, new(49.85, 0.0), T0.AddMinutes(3)));
    }

    [Fact]
    public void The_traffic_log_writes_csv()
    {
        var monitor = new ReportingMonitor(Approach());
        monitor.Observe(Tanker, new(49.85, 0.0), T0);
        monitor.Observe(Tanker, new(49.99, 0.0), T0.AddMinutes(4));
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(6));
        monitor.Answer("report-1", ReportAnswer.Reported, T0.AddMinutes(7));
        monitor.Log.Add(new TrafficLogEntry
        {
            Time = T0.AddMinutes(8),
            Kind = TrafficLogEntryKind.AreaExited,
            VesselId = new TargetId("ais:9"),
            VesselName = "=HYPERLINK(\"x\"), \"Q\"",
            AreaId = "approach",
            AreaName = "Approach",
        });

        Assert.Equal(
            "time,event,vessel_id,vessel_name,area_id,area,sector,line_id,line,latitude,longitude,course,report_required,answer,report_item_id,zone_id,zone,compliance_rule,compliance_severity,summary\r\n"
            + "2026-12-14T10:04:00.000Z,entry,ais:235000001,SYNTH TANKER,approach,Approach,North,,,49.99,0,,,,,,,,,\r\n"
            + "2026-12-14T10:05:00.000Z,crossing,ais:235000001,SYNTH TANKER,approach,Approach,North,alpha,Alpha,50,0,0,true,,report-1,,,,,\r\n"
            + "2026-12-14T10:07:00.000Z,answer,ais:235000001,SYNTH TANKER,approach,Approach,North,alpha,Alpha,,,,,reported,report-1,,,,,\r\n"
            + "2026-12-14T10:08:00.000Z,exit,ais:9,\"'=HYPERLINK(\"\"x\"\"), \"\"Q\"\"\",approach,Approach,,,,,,,,,,,,,,\r\n",
            monitor.Log.ToCsv());

        monitor.Log.Clear();
        Assert.Equal(0, monitor.Log.Count);
    }

    [Fact]
    public void The_traffic_log_raises_an_event_per_entry()
    {
        var log = new TrafficLog();
        var monitor = new ReportingMonitor(Approach(), log);
        var seen = new List<TrafficLogEntry>();
        log.EntryAdded += (_, e) => seen.Add(e);

        monitor.Observe(Tanker, new(49.99, 0.0), T0);
        monitor.Observe(Tanker, new(50.01, 0.0), T0.AddMinutes(1));

        Assert.Same(log, monitor.Log);
        Assert.Equal(log.Entries, seen);
    }
}
