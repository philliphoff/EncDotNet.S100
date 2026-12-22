using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Tracking.Tests.Watch;

public sealed class AreaEncounterMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    // Port: 0.1° × 0.2° at 50° N (about 11 km × 14 km), split into West and East sectors at 0.1° E.
    private static WatchArea Port(WatchLimits? limits = null) =>
        new("port", "Port", WatchAreaTests.Box(50.0, 0.0, 50.1, 0.2))
        {
            Limits = limits ?? WatchLimits.Standard,
            Sectors =
            [
                new WatchSector("w", "West", WatchAreaTests.Box(50.0, 0.0, 50.1, 0.1)),
                new WatchSector("e", "East", WatchAreaTests.Box(50.0, 0.1, 50.1, 0.2)),
            ],
        };

    private static WatchArea Approaches() =>
        new("approaches", "Approaches", WatchAreaTests.Box(49.9, -0.1, 50.2, 0.3)) { Limits = WatchLimits.Standard };

    private static AreaEncounterMonitor Monitor(params WatchArea[] areas) => new(new WatchAreaSet(areas));

    private static WatchVessel Vessel(string id, double lat, double lon, double course, double knots, int? shipType = null, bool stationary = false) =>
        new()
        {
            Participant = new EncounterParticipant
            {
                Id = new TargetId(id),
                Position = new GeoPosition(lat, lon),
                CourseOverGround = Angle.FromDegrees(course),
                Heading = Angle.FromDegrees(course),
                SpeedOverGround = Speed.FromKnots(knots),
            },
            ShipType = shipType,
            IsStationary = stationary,
        };

    // Head-on at 10 kn each along 50.05° N, meeting midway between the two longitudes.
    private static WatchVessel[] HeadOn(double westLon, double eastLon, double lat = 50.05, int? eastShipType = null, int? westShipType = null) =>
    [
        Vessel("b-east", lat, eastLon, 270, 10, eastShipType),
        Vessel("a-west", lat, westLon, 90, 10, westShipType),
    ];

    [Fact]
    public void A_pair_whose_closest_approach_is_inside_is_listed_with_an_order_independent_key()
    {
        var monitor = Monitor(Port());

        var encounter = Assert.Single(monitor.Update(T0, HeadOn(0.07, 0.13)));

        Assert.Equal(new TargetPair(new TargetId("b-east"), new TargetId("a-west")), encounter.Pair);
        Assert.Equal(new TargetId("a-west"), encounter.Pair.First);
        Assert.Equal(encounter.Pair.First, encounter.Assessment.ReferenceId);
        Assert.True(encounter.Assessment.IsDangerous);
        Assert.Equal("port", encounter.Area.Id);
        Assert.Equal(0.10, encounter.ClosestApproachPosition.Longitude, 3);
        Assert.Equal(EncounterAlertState.PendingAlert, encounter.State);
    }

    [Fact]
    public void A_pair_whose_closest_approach_is_outside_is_not_listed_even_if_one_vessel_is_inside()
    {
        var monitor = Monitor(Port());

        // a-west is inside now; they meet at 0.22° E, east of the area.
        Assert.Empty(monitor.Update(T0, HeadOn(0.19, 0.25)));

        // Neither is near the area.
        Assert.Empty(monitor.Update(T0, HeadOn(0.07, 0.13, lat: 50.3)));
    }

    [Fact]
    public void A_pair_outside_now_counts_when_its_closest_approach_is_inside()
    {
        var monitor = Monitor(Port());

        var encounter = Assert.Single(monitor.Update(T0, HeadOn(-0.02, 0.06)));

        Assert.Equal("port", encounter.Area.Id);
        Assert.Equal("w", encounter.Sector?.Id);
    }

    [Fact]
    public void The_pair_is_attributed_to_the_sector_of_its_closest_approach()
    {
        var monitor = Monitor(Port());

        var encounter = Assert.Single(monitor.Update(T0, HeadOn(0.12, 0.18)));

        Assert.Equal("e", encounter.Sector?.Id);
        Assert.Equal(new WatchLocation(encounter.Area, encounter.Sector), encounter.Location);
    }

    [Fact]
    public void Overlapping_areas_list_the_pair_once_with_the_tightest_limits()
    {
        var monitor = Monitor(Approaches(), Port(WatchLimits.Harbour));

        // About 4.6 minutes to meet: inside Harbour's 6 minutes.
        var encounter = Assert.Single(monitor.Update(T0, HeadOn(0.08, 0.12)));
        Assert.Equal("port", encounter.Area.Id);
        Assert.Equal(WatchLimits.Harbour, encounter.Limits);
    }

    [Fact]
    public void Overlapping_areas_assess_by_the_tightest_limits()
    {
        var monitor = Monitor(Approaches(), Port(WatchLimits.Harbour));

        // About 7 minutes to meet: dangerous by Standard, not by Harbour, which wins where they overlap.
        Assert.Empty(monitor.Update(T0, HeadOn(0.07, 0.13)));

        // The same pair in the approaches alone alerts by Standard.
        var encounter = Assert.Single(monitor.Update(T0, HeadOn(0.07, 0.13, lat: 50.15)));
        Assert.Equal("approaches", encounter.Area.Id);
    }

    [Fact]
    public void A_pair_alerts_and_clears_after_the_dwell()
    {
        var monitor = Monitor(Port());
        var meeting = HeadOn(0.07, 0.13);

        Assert.Equal(EncounterAlertState.PendingAlert, Assert.Single(monitor.Update(T0, meeting)).State);
        Assert.Equal(EncounterAlertState.PendingAlert, Assert.Single(monitor.Update(T0.AddSeconds(3), meeting)).State);
        var alerting = Assert.Single(monitor.Update(T0.AddSeconds(5), meeting));
        Assert.Equal(EncounterAlertState.Alerting, alerting.State);
        Assert.Equal(T0.AddSeconds(5), alerting.TriggeredAt);

        // Opening: both turned away from each other.
        WatchVessel[] opening =
        [
            Vessel("a-west", 50.05, 0.07, 270, 10),
            Vessel("b-east", 50.05, 0.13, 90, 10),
        ];
        Assert.Equal(EncounterAlertState.PendingClear, Assert.Single(monitor.Update(T0.AddSeconds(6), opening)).State);
        Assert.Single(monitor.Update(T0.AddSeconds(9), opening));
        Assert.Empty(monitor.Update(T0.AddSeconds(11), opening));
    }

    [Fact]
    public void A_pair_that_is_no_longer_assessed_clears_after_the_dwell()
    {
        var monitor = Monitor(Port());
        var meeting = HeadOn(0.07, 0.13);
        monitor.Update(T0, meeting);
        monitor.Update(T0.AddSeconds(5), meeting);

        WatchVessel[] oneLeft = [meeting[0]];
        Assert.Equal(EncounterAlertState.PendingClear, Assert.Single(monitor.Update(T0.AddSeconds(6), oneLeft)).State);
        Assert.Empty(monitor.Update(T0.AddSeconds(11), oneLeft));
    }

    [Fact]
    public void Stationary_vessels_take_part_only_when_asked()
    {
        WatchVessel[] vessels =
        [
            Vessel("a", 50.05, 0.07, 90, 10),
            Vessel("b", 50.05, 0.10, 0, 0, stationary: true),
        ];

        Assert.Empty(Monitor(Port()).Update(T0, vessels));

        var monitor = new AreaEncounterMonitor(
            new WatchAreaSet([Port()]), new AreaEncounterOptions { IncludeStationary = true });
        Assert.Single(monitor.Update(T0, vessels));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(50)]
    [InlineData(52)]
    [InlineData(53)]
    public void A_service_craft_with_a_vessel_of_another_type_is_quiet(int serviceType)
    {
        var monitor = Monitor(Port());
        var vessels = HeadOn(0.07, 0.13, eastShipType: serviceType, westShipType: 70);

        monitor.Update(T0, vessels);
        var encounter = Assert.Single(monitor.Update(T0.AddSeconds(10), vessels));

        Assert.Equal(AreaEncounterQuiet.ServiceCraft, encounter.Quiet);
        Assert.Equal(EncounterAlertState.Clear, encounter.State);
        Assert.False(encounter.IsAlerting);
    }

    [Fact]
    public void Two_service_craft_and_a_service_craft_with_quiet_pairs_off_alert()
    {
        var tugs = HeadOn(0.07, 0.13, eastShipType: 52, westShipType: 52);
        var both = Monitor(Port());
        both.Update(T0, tugs);
        Assert.True(Assert.Single(both.Update(T0.AddSeconds(5), tugs)).IsAlerting);

        var tow = HeadOn(0.07, 0.13, eastShipType: 52, westShipType: 70);
        var loud = new AreaEncounterMonitor(
            new WatchAreaSet([Port()]), new AreaEncounterOptions { QuietServicePairs = false });
        loud.Update(T0, tow);
        var encounter = Assert.Single(loud.Update(T0.AddSeconds(5), tow));
        Assert.Equal(AreaEncounterQuiet.None, encounter.Quiet);
        Assert.True(encounter.IsAlerting);
    }

    [Fact]
    public void An_ignored_pair_is_quiet_until_its_time_passes()
    {
        var monitor = Monitor(Port());
        var meeting = HeadOn(0.07, 0.13);
        monitor.Update(T0, meeting);
        var pair = Assert.Single(monitor.Update(T0.AddSeconds(5), meeting)).Pair;

        Assert.True(monitor.IgnorePair(pair, T0.AddSeconds(5), TimeSpan.FromMinutes(1)));
        var ignored = Assert.Single(monitor.IgnoredPairs);
        Assert.Equal("port", ignored.AreaId);
        Assert.Equal(T0.AddSeconds(65), ignored.Until);

        var quiet = Assert.Single(monitor.Update(T0.AddSeconds(30), meeting));
        Assert.Equal(AreaEncounterQuiet.Ignored, quiet.Quiet);
        Assert.Equal(EncounterAlertState.Clear, quiet.State);

        var again = Assert.Single(monitor.Update(T0.AddSeconds(65), meeting));
        Assert.Equal(AreaEncounterQuiet.None, again.Quiet);
        Assert.Equal(EncounterAlertState.PendingAlert, again.State);
        Assert.Empty(monitor.IgnoredPairs);
    }

    [Fact]
    public void An_ignored_pair_is_quiet_until_a_vessel_leaves_the_area()
    {
        var monitor = Monitor(Port());
        var meeting = HeadOn(0.07, 0.13);
        var pair = Assert.Single(monitor.Update(T0, meeting)).Pair;
        Assert.True(monitor.IgnorePair(pair, T0));

        Assert.Equal(AreaEncounterQuiet.Ignored, Assert.Single(monitor.Update(T0.AddHours(2), meeting)).Quiet);

        // a-west goes out of the area, then the two meet in it again.
        monitor.Update(T0.AddHours(2).AddSeconds(1), [meeting[0], Vessel("a-west", 50.3, 0.07, 90, 10)]);
        Assert.Empty(monitor.IgnoredPairs);
        Assert.Equal(AreaEncounterQuiet.None, Assert.Single(monitor.Update(T0.AddHours(2).AddSeconds(2), meeting)).Quiet);
    }

    [Fact]
    public void Only_a_listed_pair_can_be_ignored()
    {
        var monitor = Monitor(Port());
        var pair = new TargetPair(new TargetId("a"), new TargetId("b"));

        Assert.False(monitor.IgnorePair(pair, T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.IgnorePair(pair, T0, TimeSpan.Zero));
    }

    [Fact]
    public void Remove_forgets_a_vessel_and_its_ignores()
    {
        var monitor = Monitor(Port());
        var meeting = HeadOn(0.07, 0.13);
        var pair = Assert.Single(monitor.Update(T0, meeting)).Pair;
        monitor.IgnorePair(pair, T0);

        monitor.Remove(new TargetId("a-west"));

        Assert.Empty(monitor.IgnoredPairs);
        Assert.Equal(EncounterAlertState.PendingAlert, Assert.Single(monitor.Update(T0.AddSeconds(1), meeting)).State);
    }

    [Fact]
    public void Without_areas_nothing_is_listed()
    {
        Assert.Empty(new AreaEncounterMonitor(WatchAreaSet.Empty).Update(T0, HeadOn(0.07, 0.13)));
    }

    [Fact]
    public void A_target_pair_is_unordered()
    {
        var a = new TargetId("a");
        var b = new TargetId("b");

        Assert.Equal(new TargetPair(a, b), new TargetPair(b, a));
        Assert.Equal(a, new TargetPair(b, a).First);
        Assert.Equal(b, new TargetPair(b, a).Other(a));
        Assert.Throws<ArgumentException>(() => new TargetPair(a, a));
    }
}
