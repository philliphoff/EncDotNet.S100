using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Tracking.Tests.Watch;

public sealed class WatchAreaTests
{
    // A 0.2° × 0.1° area split down the middle into West and East sectors.
    private static readonly GeoPosition[] Port = Box(50.0, 0.0, 50.1, 0.2);

    private static WatchArea Split() => new("port", "Port", Port)
    {
        Sectors =
        [
            new WatchSector("w", "West", Box(50.0, 0.0, 50.1, 0.1)),
            new WatchSector("e", "East", Box(50.0, 0.1, 50.1, 0.2)),
        ],
    };

    [Fact]
    public void A_new_area_is_standard_drawn_and_unsplit()
    {
        var area = new WatchArea("a", "Approach", Port);

        Assert.Equal(WatchLimits.Standard, area.Limits);
        Assert.Null(area.Source);
        Assert.Empty(area.Sectors);
        Assert.Equal(50.0, area.Bounds.SouthLatitude);
        Assert.Equal(0.2, area.Bounds.EastLongitude);
    }

    [Fact]
    public void Contains_respects_holes()
    {
        var area = new WatchArea("a", "Approach", Port, [Box(50.04, 0.08, 50.06, 0.12)]);

        Assert.True(area.Contains(new GeoPosition(50.02, 0.02)));
        Assert.False(area.Contains(new GeoPosition(50.05, 0.10)));
        Assert.False(area.Contains(new GeoPosition(50.2, 0.1)));
    }

    [Fact]
    public void An_area_of_several_surfaces_contains_each()
    {
        var area = new WatchArea("a", "Two basins",
        [
            new SurfacePart(Box(50.0, 0.0, 50.1, 0.1), []),
            new SurfacePart(Box(51.0, 1.0, 51.1, 1.1), []),
        ]);

        Assert.True(area.Contains(new GeoPosition(50.05, 0.05)));
        Assert.True(area.Contains(new GeoPosition(51.05, 1.05)));
        Assert.False(area.Contains(new GeoPosition(50.5, 0.5)));
        Assert.Equal(51.1, area.Bounds.NorthLatitude);
    }

    [Fact]
    public void An_area_across_the_antimeridian_contains_both_sides()
    {
        var area = new WatchArea("a", "Date line", Box(-17.0, 179.9, -16.9, -179.9));

        Assert.True(area.Contains(new GeoPosition(-16.95, 179.95)));
        Assert.True(area.Contains(new GeoPosition(-16.95, -179.95)));
        Assert.False(area.Contains(new GeoPosition(-16.95, 0)));
    }

    [Fact]
    public void SectorAt_finds_the_sector_and_a_shared_edge_belongs_to_one()
    {
        var area = Split();

        Assert.Equal("w", area.SectorAt(new GeoPosition(50.05, 0.05))?.Id);
        Assert.Equal("e", area.SectorAt(new GeoPosition(50.05, 0.15))?.Id);
        Assert.Null(area.SectorAt(new GeoPosition(50.5, 0.15)));

        // On the edge the two sectors share: exactly one claims it.
        var edge = new GeoPosition(50.05, 0.1);
        Assert.NotNull(area.SectorAt(edge));
        Assert.Single(area.Sectors, s => s.Contains(edge));
    }

    [Fact]
    public void A_sector_only_counts_inside_its_area()
    {
        var area = new WatchArea("a", "A", Port)
        {
            Sectors = [new WatchSector("big", "Too big", Box(49.0, -1.0, 51.0, 1.0))],
        };

        Assert.Equal("big", area.SectorAt(new GeoPosition(50.05, 0.05))?.Id);
        Assert.Null(area.SectorAt(new GeoPosition(49.5, 0.05)));
        Assert.Null(area.Locate(new GeoPosition(49.5, 0.05)));
    }

    [Fact]
    public void Locate_gives_the_area_with_no_sector_in_a_gap()
    {
        var area = new WatchArea("a", "A", Port)
        {
            Sectors = [new WatchSector("w", "West", Box(50.0, 0.0, 50.1, 0.1))],
        };

        var location = area.Locate(new GeoPosition(50.05, 0.15));

        Assert.NotNull(location);
        Assert.Same(area, location.Value.Area);
        Assert.Null(location.Value.Sector);
    }

    [Fact]
    public void Sector_ids_are_unique_within_an_area()
    {
        Assert.Throws<ArgumentException>(() => new WatchArea("a", "A", Port)
        {
            Sectors = [new WatchSector("s", "One", Port), new WatchSector("s", "Two", Port)],
        });
    }

    [Fact]
    public void Invalid_shapes_and_ids_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new WatchArea("", "A", Port));
        Assert.Throws<ArgumentException>(() => new WatchArea("a", "A", [new GeoPosition(0, 0), new GeoPosition(1, 1)]));
        Assert.Throws<ArgumentException>(() => new WatchArea("a", "A", (IReadOnlyList<SurfacePart>)[]));
        Assert.Throws<ArgumentException>(() => new WatchSector(" ", "S", Port));
    }

    [Fact]
    public void A_copy_keeps_everything_but_what_it_changes()
    {
        var link = new WatchFeatureLink("cell", "42", "VesselTrafficServiceArea");
        var original = new WatchArea(Split()) { Source = link, Limits = WatchLimits.Harbour };

        var renamed = new WatchArea(original) { Name = "Inner port" };

        Assert.Equal("port", renamed.Id);
        Assert.Equal("Inner port", renamed.Name);
        Assert.Same(original.Surfaces, renamed.Surfaces);
        Assert.Equal(["w", "e"], renamed.Sectors.Select(s => s.Id));
        Assert.Equal(WatchLimits.Harbour, renamed.Limits);
        Assert.Equal(link, renamed.Source);
        Assert.Equal("Port", original.Name);
    }

    [Fact]
    public void FindSector_looks_up_by_id()
    {
        var area = Split();

        Assert.Equal("East", area.FindSector("e")?.Name);
        Assert.Null(area.FindSector("x"));
    }

    [Fact]
    public void Limits_presets_are_the_encounter_threshold_sets()
    {
        Assert.Same(EncounterThresholds.Harbour, WatchLimits.Harbour.Thresholds);
        Assert.Same(EncounterThresholds.Default, WatchLimits.Standard.Thresholds);
        Assert.Same(EncounterThresholds.Coastal, WatchLimits.Coastal.Thresholds);
        Assert.Same(WatchLimits.Coastal, WatchLimits.FromPreset(WatchLimitsPreset.Coastal));
        Assert.Throws<ArgumentOutOfRangeException>(() => WatchLimits.FromPreset(WatchLimitsPreset.Custom));

        var custom = WatchLimits.Custom(EncounterThresholds.ForLimits(Length.FromNauticalMiles(0.3), TimeSpan.FromMinutes(8)));
        Assert.Equal(WatchLimitsPreset.Custom, custom.Preset);
        Assert.Equal(0.3, custom.Thresholds.MaxCpa.TotalNauticalMiles, 9);
    }

    internal static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];
}
