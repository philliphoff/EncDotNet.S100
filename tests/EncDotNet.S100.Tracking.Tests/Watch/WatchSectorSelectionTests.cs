using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;
using static EncDotNet.S100.Tracking.Tests.Watch.WatchAreaTests;

namespace EncDotNet.S100.Tracking.Tests.Watch;

public sealed class WatchSectorSelectionTests
{
    private static readonly GeoPosition InWest = new(50.05, 0.05);
    private static readonly GeoPosition InEast = new(50.05, 0.15);
    private static readonly GeoPosition InGap = new(50.05, 0.25);

    // West and East sectors, and an unsectored strip to the east of them.
    private static readonly WatchArea Port = new("port", "Port", Box(50.0, 0.0, 50.1, 0.3))
    {
        Sectors =
        [
            new WatchSector("w", "West", Box(50.0, 0.0, 50.1, 0.1)),
            new WatchSector("e", "East", Box(50.0, 0.1, 50.1, 0.2)),
        ],
    };

    private static readonly WatchArea Anchorage = new("anch", "Anchorage", Box(51.0, 0.0, 51.1, 0.1));

    [Fact]
    public void With_no_sector_ticked_the_whole_area_is_the_operators()
    {
        var none = WatchSectorSelection.None;

        Assert.False(none.HasTicksIn(Port));
        Assert.True(none.IsOperators(Port, InWest));
        Assert.True(none.IsOperators(Port, InEast));
        Assert.True(none.IsOperators(Port, InGap));
        Assert.False(none.IsOperators(Port, new GeoPosition(49, 0)));
    }

    [Fact]
    public void With_a_sector_ticked_only_that_sector_is_the_operators()
    {
        var mine = WatchSectorSelection.None.With(new WatchSectorKey("port", "w"), ticked: true);

        Assert.True(mine.HasTicksIn(Port));
        Assert.True(mine.IsOperators(Port, InWest));
        Assert.False(mine.IsOperators(Port, InEast));
        Assert.False(mine.IsOperators(Port, InGap));
    }

    [Fact]
    public void The_rule_holds_per_area()
    {
        var set = new WatchAreaSet([Port, Anchorage]);
        var mine = new WatchSectorSelection([new WatchSectorKey("port", "e")]);

        Assert.True(set.IsOperators(InEast, mine));
        Assert.False(set.IsOperators(InWest, mine));
        // The anchorage has no ticks (and no sectors), so it is wholly the operator's.
        Assert.True(set.IsOperators(new GeoPosition(51.05, 0.05), mine));
    }

    [Fact]
    public void A_tick_on_a_sector_the_area_no_longer_has_is_ignored()
    {
        var stale = new WatchSectorSelection([new WatchSectorKey("port", "gone")]);

        Assert.False(stale.HasTicksIn(Port));
        Assert.True(stale.IsOperators(Port, InEast));
    }

    [Fact]
    public void Unticking_restores_the_whole_area()
    {
        var key = new WatchSectorKey("port", "w");
        var mine = WatchSectorSelection.None.With(key, ticked: true).With(key, ticked: false);

        Assert.Empty(mine.Ticked);
        Assert.True(mine.IsOperators(Port, InEast));
    }

    [Fact]
    public void A_set_locates_a_position_in_every_overlapping_area()
    {
        var overlap = new WatchArea("outer", "Outer", Box(49.9, -0.1, 50.2, 0.4));
        var set = new WatchAreaSet([Port, overlap, Anchorage]);

        var places = set.Locate(InEast);

        Assert.Equal(["port", "outer"], places.Select(p => p.Area.Id));
        Assert.Equal("e", places[0].Sector?.Id);
        Assert.Null(places[1].Sector);
        Assert.Empty(set.Locate(new GeoPosition(0, 0)));
        Assert.True(set.Contains(InGap));
        Assert.Same(Anchorage, set.Find("anch"));
        Assert.Null(set.Find("nope"));
    }

    [Fact]
    public void A_set_refuses_two_areas_with_one_id()
    {
        Assert.Throws<ArgumentException>(() => new WatchAreaSet([Port, new WatchArea("port", "Again", Box(0, 0, 1, 1))]));
    }
}
