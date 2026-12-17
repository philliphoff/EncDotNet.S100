using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Tracking.Tests.Watch;

/// <summary>Reporting lines (issue #2046, design note P4 and Q4).</summary>
public sealed class ReportingLineTests
{
    private static readonly GeoPosition Point = new(50.0, 0.0);
    private static readonly GeoPosition South = new(49.99, 0.0);
    private static readonly GeoPosition North = new(50.01, 0.0);

    [Fact]
    public void The_midpoint_is_half_way_along_the_line()
    {
        var fromPoint = ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(30)).Midpoint;
        Assert.Equal(Point.Latitude, fromPoint.Latitude, 4);
        Assert.Equal(Point.Longitude, fromPoint.Longitude, 4);

        // The second leg is three times the first: half way is a third of the way along it.
        var bent = new ReportingLine("b", "Bent", [new(50, 0), new(50.01, 0), new(50.04, 0)]).Midpoint;
        Assert.Equal(50.02, bent.Latitude, 4);

        var antimeridian = new ReportingLine("c", "Across", [new(0, 179.9), new(0, -179.8)]).Midpoint;
        Assert.Equal(-179.95, antimeridian.Longitude, 4);
    }

    [Fact]
    public void A_line_from_a_point_reaches_half_a_mile_each_side_across_the_orientation()
    {
        var line = ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(0));

        Assert.True(line.IsFromPoint);
        Assert.Equal(2, line.Positions.Count);
        Assert.Equal([0.0], line.Directions.Select(d => d.TotalDegrees));
        Assert.Equal(926, Wgs84Geodesy.GeodesicDistanceMetres(Point, line.Positions[0]), 0);
        Assert.Equal(926, Wgs84Geodesy.GeodesicDistanceMetres(Point, line.Positions[1]), 0);

        // Across north: from the west end to the east end.
        Assert.Equal(270, Wgs84Geodesy.GeodesicInitialBearingDegrees(Point, line.Positions[0]), 3);
        Assert.Equal(90, Wgs84Geodesy.GeodesicInitialBearingDegrees(Point, line.Positions[1]), 3);
    }

    [Fact]
    public void The_half_length_is_editable_and_dragged_ends_keep_the_dashed_flag()
    {
        var line = ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(90), Length.FromNauticalMiles(1));
        Assert.Equal(1852, Wgs84Geodesy.GeodesicDistanceMetres(Point, line.Positions[0]), 0);

        var dragged = new ReportingLine(line) { Positions = [new(49.9, 0.0), new(50.1, 0.0)] };

        Assert.True(dragged.IsFromPoint);
        Assert.Equal(50.1, dragged.Bounds.NorthLatitude, 6);
        Assert.Throws<ArgumentException>(() => new ReportingLine(line) { Positions = [Point] });
        Assert.Throws<ArgumentOutOfRangeException>(() => ReportingLine.FromPoint("l", "Alpha", Point, null, Length.Zero));
    }

    [Fact]
    public void A_drawn_line_is_solid_with_the_default_rule_and_overdue_time()
    {
        var line = new ReportingLine("l", "Gate", [new(50.0, -0.1), new(50.0, 0.1)]);

        Assert.False(line.IsFromPoint);
        Assert.Same(ReportingRule.All, line.Rule);
        Assert.Equal(TimeSpan.FromMinutes(5), line.OverdueAfter);
        Assert.False(line.IsDirectional);
        Assert.Null(line.Source);
    }

    [Theory]
    [InlineData(TrafficFlow.Inbound, true, false)]
    [InlineData(TrafficFlow.Outbound, true, false)]
    [InlineData(TrafficFlow.OneWay, true, false)]
    [InlineData(TrafficFlow.TwoWay, true, true)]
    public void A_crossing_reports_when_its_direction_is_one_the_flow_allows(TrafficFlow flow, bool northbound, bool southbound)
    {
        // The charted arrow points north.
        var line = new ReportingLine(ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(0))) { TrafficFlow = flow };

        var up = line.Cross(South, North);
        var down = line.Cross(North, South);

        Assert.NotNull(up);
        Assert.NotNull(down);
        Assert.Equal(northbound, up.Value.Reports);
        Assert.Equal(southbound, down.Value.Reports);
        Assert.Equal(0, up.Value.Course.TotalDegrees, 6);
        Assert.Equal(180, down.Value.Course.TotalDegrees, 6);
        Assert.Equal(0.5, up.Value.Fraction, 3);
        Assert.Equal(50.0, up.Value.Position.Latitude, 5);
        Assert.Equal(LineSide.Right, up.Value.From);
        Assert.Equal(LineSide.Left, down.Value.From);
    }

    [Fact]
    public void Without_a_flow_or_a_direction_every_crossing_reports()
    {
        var noFlow = ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(0));
        var noDirection = new ReportingLine(ReportingLine.FromPoint("l", "Alpha", Point, null)) { TrafficFlow = TrafficFlow.Inbound };

        Assert.True(noFlow.Cross(North, South)?.Reports);
        Assert.False(noDirection.IsDirectional);
        Assert.True(noDirection.Cross(North, South)?.Reports);
    }

    [Fact]
    public void A_curve_reports_against_the_charted_direction_whichever_way_it_was_drawn()
    {
        // The same east–west gate drawn both ways, inbound heading south-east.
        GeoPosition[] eastward = [new(50.0, -0.1), new(50.0, 0.1)];
        foreach (var positions in new[] { eastward, eastward.Reverse().ToArray() })
        {
            var line = new ReportingLine("g", "Gate", positions)
            {
                Directions = [Angle.FromDegrees(135)],
                TrafficFlow = TrafficFlow.Inbound,
            };

            Assert.True(line.Cross(new(50.01, -0.01), new(49.99, 0.01))?.Reports);
            Assert.False(line.Cross(new(49.99, 0.01), new(50.01, -0.01))?.Reports);
        }
    }

    [Fact]
    public void Two_directions_report_both_ways()
    {
        var line = new ReportingLine(ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(45)))
        {
            Directions = [Angle.FromDegrees(45), Angle.FromDegrees(225)],
            TrafficFlow = TrafficFlow.Inbound,
        };

        Assert.True(line.Cross(new(49.99, -0.01), new(50.01, 0.01))?.Reports);
        Assert.True(line.Cross(new(50.01, 0.01), new(49.99, -0.01))?.Reports);
    }

    [Fact]
    public void A_step_that_misses_the_line_or_runs_along_it_doesnt_cross()
    {
        var line = ReportingLine.FromPoint("l", "Alpha", Point, Angle.FromDegrees(0));

        Assert.Null(line.Cross(new(50.01, 0.0), new(50.02, 0.0)));
        Assert.Null(line.Cross(new(49.99, 0.5), new(50.01, 0.5)));
    }

    [Fact]
    public void The_first_crossing_of_a_curve_is_found()
    {
        // A zig-zag the step crosses twice.
        var line = new ReportingLine("z", "Zig", [new(50.0, -0.1), new(50.02, 0.0), new(50.0, 0.1)]);

        var crossing = line.Cross(new(50.01, -0.1), new(50.01, 0.1));

        Assert.NotNull(crossing);
        Assert.Equal(0.25, crossing.Value.Fraction, 6);
        Assert.Equal(-0.05, crossing.Value.Position.Longitude, 6);
    }

    [Fact]
    public void A_watch_area_keeps_its_reporting_lines_with_unique_ids()
    {
        var line = ReportingLine.FromPoint("l", "Alpha", Point, null);
        var area = new WatchArea("a", "Approach", Box(49.9, -0.1, 50.1, 0.1)) { ReportingLines = [line] };

        Assert.Same(line, Assert.Single(new WatchArea(area) { Name = "Renamed" }.ReportingLines));
        Assert.Empty(new WatchArea("b", "Other", Box(49.9, -0.1, 50.1, 0.1)).ReportingLines);
        Assert.Throws<ArgumentException>(() => new WatchArea(area) { ReportingLines = [line, line] });
    }

    internal static GeoPosition[] Box(double s, double w, double n, double e) =>
        [new(s, w), new(n, w), new(n, e), new(s, e), new(s, w)];
}
