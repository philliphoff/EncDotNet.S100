using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;
using static EncDotNet.S100.Tracking.Tests.Watch.ReportingLineTests;

namespace EncDotNet.S100.Tracking.Tests.Watch;

/// <summary>The anchor watch (issue #2048, design note P5).</summary>
public sealed class AnchorWatchTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Spot = new(50.02, 0.02);
    private static readonly ReportingVessel Bank = new(TargetId.ForMmsi(235000001))
    {
        Name = "HOLLIN BANK",
        Length = Length.FromMetres(152),
    };

    private readonly AnchorWatch _watch = new(new WatchAreaSet(
    [
        new WatchArea("harbour", "Harbour", Box(50.0, 0.0, 50.1, 0.1))
        {
            Sectors = [new WatchSector("south", "South", Box(50.0, 0.0, 50.05, 0.1))],
        },
    ]));

    private DateTimeOffset _now = T0;

    private static GeoPosition Off(double metres, double bearing = 90) => Wgs84Geodesy.GeodesicDestination(Spot, bearing, metres);

    private static AnchorGround Ground(string? name, GeoPosition[] ring) => new(name, [new SurfacePart(ring, [])]);

    /// <summary>The vessel reports, and a second passes.</summary>
    private AnchoredVessel? Report(GeoPosition at, double? knots = 0.1, bool atAnchor = true, bool fast = false, double minutesLater = 1, ReportingVessel? vessel = null)
    {
        _now += TimeSpan.FromMinutes(minutesLater);
        return Look(new AnchorWatchVessel(vessel ?? Bank, at, _now)
        {
            SpeedOverGround = knots is { } k ? Speed.FromKnots(k) : null,
            ReportsAtAnchor = atAnchor,
            ReportsFast = fast,
        });
    }

    private AnchoredVessel? Look(params AnchorWatchVessel[] vessels) => _watch.Update(_now, vessels).SingleOrDefault();

    [Fact]
    public void A_vessel_that_reports_At_anchor_is_anchored_where_it_first_did()
    {
        var first = Report(Spot);
        var later = Report(Off(50));

        Assert.NotNull(first);
        Assert.Equal(Spot, first.AnchorPosition);
        Assert.Equal(T0.AddMinutes(1), first.AnchoredAt);
        Assert.Equal(152 + 185.2, first.SwingRadius.TotalMetres, 3);
        Assert.Equal("South", Assert.Single(first.Locations).Sector?.Name);
        Assert.NotNull(later);
        Assert.Equal(Spot, later.AnchorPosition);
        Assert.Equal(50, later.DistanceFromAnchor.TotalMetres, 1);
        Assert.Null(later.OutsideBy);
        Assert.False(later.IsDragging);
    }

    [Fact]
    public void A_vessel_that_stays_slow_for_5_minutes_is_anchored_from_when_it_slowed()
    {
        Assert.Null(Report(Off(-400), knots: 3, atAnchor: false));
        Assert.Null(Report(Spot, knots: 0.4, atAnchor: false));
        Assert.Null(Report(Off(10), knots: 0.4, atAnchor: false, minutesLater: 4));
        var anchored = Report(Off(20), knots: 0.4, atAnchor: false);

        Assert.NotNull(anchored);
        Assert.Equal(Spot, anchored.AnchorPosition);
        Assert.Equal(T0.AddMinutes(2), anchored.AnchoredAt);
    }

    [Fact]
    public void Being_faster_for_a_moment_starts_the_slow_time_again_but_doesnt_weigh_anchor()
    {
        Report(Spot, knots: 0.2, atAnchor: false);
        Report(Spot, knots: 0.8, atAnchor: false, minutesLater: 4);
        Assert.Null(Report(Spot, knots: 0.2, atAnchor: false));
        Assert.NotNull(Report(Spot, knots: 0.2, atAnchor: false, minutesLater: 5));

        Assert.NotNull(Report(Spot, knots: 0.8, atAnchor: false));
        Assert.NotNull(Report(Spot, knots: 0.2, atAnchor: false, minutesLater: 0.5));
        Assert.NotNull(Report(Off(30), knots: 2, atAnchor: false));
        Assert.Null(Report(Off(90), knots: 2, atAnchor: false));
    }

    [Fact]
    public void Silence_doesnt_count_as_slow()
    {
        Report(Spot, atAnchor: false);

        Assert.Null(Report(Spot, atAnchor: false, minutesLater: 11));
        Assert.NotNull(Report(Spot, atAnchor: false, minutesLater: 5));
    }

    [Fact]
    public void A_vessel_made_fast_is_never_anchored()
    {
        Assert.NotNull(Report(Spot));
        Assert.Null(Report(Spot, atAnchor: false, fast: true));
        Assert.Null(Report(Spot, atAnchor: false, fast: true, minutesLater: 9));
    }

    [Fact]
    public void A_vessel_stopped_at_a_berth_is_listed_only_when_it_reports_At_anchor()
    {
        _watch.Grounds = new AnchorGrounds
        {
            Berths = [new AnchorBerth([], [[Off(80, 0), Off(400, 45)]])],
        };
        Report(Spot, atAnchor: false);
        Assert.Null(Report(Spot, atAnchor: false, minutesLater: 6));
        Assert.NotNull(Report(Spot, atAnchor: true));

        // The chart that has the berth is closed.
        _watch.Grounds = AnchorGrounds.Empty;
        Assert.NotNull(Report(Spot, atAnchor: false));
    }

    [Fact]
    public void A_vessel_under_way_that_still_reports_At_anchor_isnt()
    {
        Assert.Null(Report(Spot, knots: 9));
        Assert.NotNull(Report(Spot));
        Assert.NotNull(Report(Off(100), knots: 4.5, minutesLater: 0.5));
        Assert.Null(Report(Off(400), knots: 9));
    }

    [Fact]
    public void A_vessel_outside_its_circle_for_a_minute_drags_until_it_is_back_for_a_minute()
    {
        Report(Spot);
        var left = Report(Off(400));
        Assert.NotNull(left);
        Assert.False(left.IsDragging);
        Assert.Equal(400 - 337.2, left.OutsideBy?.TotalMetres ?? 0, 1);

        // Time alone doesn't make it drag: it may have been one wrong position.
        var leftAt = _now;
        _now += TimeSpan.FromMinutes(2);
        Assert.False(Look(left.Report)?.IsDragging);

        var dragging = Report(Off(450));
        Assert.Equal(leftAt, dragging?.DraggingSince);

        Assert.True(Report(Off(100))?.IsDragging);
        Assert.False(Report(Off(100))?.IsDragging);
    }

    [Fact]
    public void One_wrong_position_isnt_dragging()
    {
        Report(Spot);
        Report(Off(2000));

        Assert.False(Report(Off(10))?.IsDragging);
        Assert.False(Report(Off(2000))?.IsDragging);
    }

    [Fact]
    public void An_anchorage_inside_a_fairway_allows_anchoring()
    {
        _watch.Grounds = new AnchorGrounds
        {
            Anchorages = [Ground("Anchorage A", Box(50.055, 0.0, 50.065, 0.1))],
            Fairways = [Ground("North channel", Box(50.0, 0.0, 50.1, 0.1))],
        };

        var vessel = Report(new GeoPosition(50.061, 0.02));
        Assert.Equal("Anchorage A", vessel?.Anchorage?.Name);
        Assert.Null(vessel?.Fairway);
    }

    [Fact]
    public void A_dragging_vessel_is_where_it_is_now_and_stays_in_its_area_outside_every_area()
    {
        _watch.Grounds = new AnchorGrounds { Fairways = [Ground("North channel", Box(50.05, 0.0, 50.07, 0.1))] };
        Assert.Null(Report(Spot)?.Fairway);
        Report(new GeoPosition(50.06, 0.02), knots: 2);
        var inFairway = Report(new GeoPosition(50.061, 0.02), knots: 2);

        Assert.Equal("North channel", inFairway?.Fairway?.Name);
        Assert.Null(Assert.Single(inFairway?.Locations ?? []).Sector);

        var gone = Report(new GeoPosition(50.2, 0.02), knots: 2);
        Assert.Equal("South", Assert.Single(gone?.Locations ?? []).Sector?.Name);
    }

    [Fact]
    public void A_vessel_is_outside_an_anchorage_only_where_the_charts_have_one()
    {
        Assert.False(Report(Spot)?.IsOutsideAnchorage);

        _watch.Grounds = new AnchorGrounds { Anchorages = [Ground("Elsewhere", Box(51, 0, 51.1, 0.1))] };
        Assert.False(Report(Spot)?.IsOutsideAnchorage);

        _watch.Grounds = new AnchorGrounds { Anchorages = [Ground("Anchorage B", Box(50.06, 0.05, 50.08, 0.08))] };
        var outside = Report(Spot);
        Assert.True(outside?.IsOutsideAnchorage);
        Assert.Null(outside?.Anchorage);

        _watch.Grounds = new AnchorGrounds
        {
            Anchorages = [Ground(null, Box(50.0, 0.0, 50.04, 0.04)), Ground("Anchorage A", Box(50.01, 0.01, 50.03, 0.03))],
        };
        var inside = Report(Spot);
        Assert.False(inside?.IsOutsideAnchorage);
        Assert.Equal("Anchorage A", inside?.Anchorage?.Name);
    }

    [Fact]
    public void The_operator_can_set_the_swing_circle_until_the_vessel_weighs_anchor()
    {
        Assert.False(_watch.SetSwingRadius(Bank.Id, Length.FromMetres(500)));
        Report(Spot);
        Report(Off(400));
        Assert.True(Report(Off(400))?.IsDragging);

        Assert.True(_watch.SetSwingRadius(Bank.Id, Length.FromMetres(500)));
        var set = Report(Off(400));
        Assert.True(set?.IsSwingRadiusSet);
        Assert.False(set?.IsDragging);
        Assert.Throws<ArgumentOutOfRangeException>(() => _watch.SetSwingRadius(Bank.Id, Length.Zero));

        Assert.True(_watch.SetSwingRadius(Bank.Id, null));
        Assert.Equal(337.2, Report(Off(400))?.SwingRadius.TotalMetres ?? 0, 3);

        Report(Off(900), knots: 8);
        Report(Off(1800), knots: 8);
        Assert.False(Report(Off(1800))?.IsSwingRadiusSet);
    }

    [Fact]
    public void Moving_the_anchor_to_the_vessel_ends_the_drag()
    {
        Report(Spot);
        Report(Off(400));
        Assert.True(Report(Off(420))?.IsDragging);

        Assert.True(_watch.MoveAnchorToVessel(Bank.Id));
        var moved = Report(Off(430));

        Assert.False(moved?.IsDragging);
        Assert.Equal(10, moved?.DistanceFromAnchor.TotalMetres ?? 0, 1);
        Assert.Equal(T0.AddMinutes(1), moved?.AnchoredAt);
    }

    [Fact]
    public void A_vessel_heard_again_within_the_hour_keeps_its_anchor()
    {
        Report(Spot);
        _now += TimeSpan.FromMinutes(40);
        Assert.Null(Look());
        Assert.Equal(Spot, Report(Off(100))?.AnchorPosition);

        _now += TimeSpan.FromMinutes(61);
        Assert.Null(Look());
        Assert.Equal(Off(100), Report(Off(100))?.AnchorPosition);
    }

    [Fact]
    public void An_area_drawn_later_lists_those_already_anchored_in_it()
    {
        var areas = _watch.Areas;
        _watch.Areas = WatchAreaSet.Empty;
        Assert.Null(Report(Spot));

        _watch.Areas = areas;
        Assert.Equal(T0.AddMinutes(1), Report(Spot)?.AnchoredAt);
    }

    [Fact]
    public void A_length_that_comes_after_the_position_widens_the_circle()
    {
        var unknown = new ReportingVessel(Bank.Id);
        Assert.Equal(185.2, Report(Spot, vessel: unknown)?.SwingRadius.TotalMetres ?? 0, 3);

        Assert.Equal(337.2, Look(new AnchorWatchVessel(Bank, Spot, _now) { ReportsAtAnchor = true })?.SwingRadius.TotalMetres ?? 0, 3);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(99, true)]
    [InlineData(101, false)]
    public void A_berth_reaches_its_margin(double metres, bool near)
    {
        var margin = Length.FromMetres(100);
        var point = new AnchorBerth([], [[Spot]]);
        var area = new AnchorBerth([new SurfacePart(Box(50.02, 0.02, 50.03, 0.03), [])], []);

        Assert.Equal(near, point.IsNear(Off(metres, 180), margin));
        Assert.Equal(near, area.IsNear(Off(metres, 180), margin));
        Assert.True(area.IsNear(new GeoPosition(50.025, 0.025), margin));
    }
}
