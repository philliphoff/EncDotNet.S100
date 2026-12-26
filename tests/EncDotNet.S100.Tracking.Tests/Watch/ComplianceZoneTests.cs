using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Tracking.Tests.Watch;

public sealed class ComplianceZoneTests
{
    private static SurfacePart Square(double south, double west, double north, double east, params IReadOnlyList<GeoPosition>[] holes) =>
        new(
            [
                new GeoPosition(south, west),
                new GeoPosition(north, west),
                new GeoPosition(north, east),
                new GeoPosition(south, east),
                new GeoPosition(south, west),
            ],
            holes);

    [Fact]
    public void Zone_checks_containment_including_holes_and_temporal_validity()
    {
        var hole = new GeoPosition[]
        {
            new(50.2, 0.2), new(50.8, 0.2), new(50.8, 0.8), new(50.2, 0.8), new(50.2, 0.2),
        };
        var zone = new ComplianceZone("z1", ComplianceZoneKind.MarineProtectedArea, [Square(50, 0, 51, 1, hole)])
        {
            SourceProduct = "S-122",
            Name = "Seasonal Sanctuary",
            Restrictions = [1, 3, 27],
            SpeedLimits = [new ComplianceSpeedLimit(Speed.FromKnots(10), "All vessels")],
            FixedDateRanges = [new S100DateRange("2026-01-01", "2026-12-31")],
            PeriodicDateRanges = [new S100DateRange("--11-01", "--02-28")],
        };

        Assert.True(zone.Contains(new GeoPosition(50.1, 0.1)));
        Assert.False(zone.Contains(new GeoPosition(50.5, 0.5))); // inside hole
        Assert.False(zone.Contains(new GeoPosition(52.0, 0.5))); // outside

        Assert.True(zone.IsInForceAt(new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero)));
        Assert.False(zone.IsInForceAt(new DateTimeOffset(2026, 7, 15, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new S100DateRange("2026-01-01", "2026-12-31"), zone.FixedDateRange);

        var rules = zone.InferRules();
        Assert.True(rules.HasFlag(ComplianceRuleKind.RestrictedArea));
        Assert.True(rules.HasFlag(ComplianceRuleKind.AnchoringOrStoppingProhibited));
        Assert.True(rules.HasFlag(ComplianceRuleKind.FishingProhibited));
        Assert.True(rules.HasFlag(ComplianceRuleKind.SpeedLimit));
    }

    [Fact]
    public void TssLane_rules_depend_on_orientation_and_omnidirectional_flag()
    {
        var directional = new ComplianceZone("lane-dir", ComplianceZoneKind.TssLane, [Square(50, 0, 51, 1)])
        {
            Orientation = Angle.FromDegrees(45),
            IsOmnidirectional = false,
        };
        var omnidirectional = new ComplianceZone("lane-omni", ComplianceZoneKind.TssLane, [Square(50, 0, 51, 1)])
        {
            IsOmnidirectional = true,
        };

        Assert.Equal(ComplianceRuleKind.TssWrongWay | ComplianceRuleKind.TssObliqueCrossing, directional.InferRules());
        Assert.Equal(ComplianceRuleKind.None, omnidirectional.InferRules());
    }

    [Fact]
    public void SpeedLimit_rejects_negative_or_non_finite_speed_and_trims_class()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ComplianceSpeedLimit(Speed.FromKnots(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ComplianceSpeedLimit(Speed.FromKnots(double.NaN)));

        var limit = new ComplianceSpeedLimit(Speed.FromKnots(12), "  Tankers  ");
        Assert.Equal(12, limit.MaximumSpeed.TotalKnots, 6);
        Assert.Equal("Tankers", limit.VesselClass);

        var blank = new ComplianceSpeedLimit(Speed.FromKnots(8), "   ");
        Assert.Null(blank.VesselClass);
    }

    [Fact]
    public void Applicability_normalizes_ship_types_and_tracks_unconstrained_state()
    {
        Assert.True(ComplianceApplicability.All.IsUnconstrained);

        var app = new ComplianceApplicability
        {
            MinimumLength = Length.FromMetres(50),
            MinimumDraught = Depth.FromMetres(6),
            MinimumGrossTonnage = 500,
            ShipTypes = [80, 70, 80],
            CargoCategories = [7, 7],
            InBallast = false,
        };

        Assert.False(app.IsUnconstrained);
        Assert.Equal([70, 80], app.ShipTypes);
        Assert.Equal([7], app.CargoCategories);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ComplianceApplicability { ShipTypes = [100] });
    }

    [Fact]
    public void ZoneSet_enforces_unique_ids_and_supports_spatial_and_temporal_queries()
    {
        var z1 = new ComplianceZone("a", ComplianceZoneKind.SeparationZone, [Square(50, 0, 51, 1)]);
        var z2 = new ComplianceZone("b", ComplianceZoneKind.NavigationalWarning, [Square(50, 0, 51, 1)])
        {
            IsClosureWarning = true,
            FixedDateRanges = [new S100DateRange("2026-05-01", "2026-05-10")],
        };

        Assert.Throws<ArgumentException>(() => new ComplianceZoneSet([z1, new ComplianceZone("a", ComplianceZoneKind.SpeedZone, [Square(0, 0, 1, 1)])]));

        var set = new ComplianceZoneSet([z1, z2]);
        Assert.Equal(2, set.Count);
        Assert.Same(z2, set.Find("b"));
        Assert.Null(set.Find("missing"));
        Assert.Equal(2, set.Near(new BoundingBox(50.5, 0.5, 50.6, 0.6)).Count);
        Assert.Empty(set.Near(new BoundingBox(10, 10, 11, 11)));

        var inside = new GeoPosition(50.5, 0.5);
        Assert.Equal(2, set.At(inside).Count);
        Assert.Equal(2, set.At(inside, new DateTimeOffset(2026, 5, 5, 0, 0, 0, TimeSpan.Zero)).Count);
        var onlyStatic = Assert.Single(set.At(inside, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Same(z1, onlyStatic);

        Assert.Equal(ComplianceRuleKind.NavigationalWarning | ComplianceRuleKind.EntryProhibited, z2.InferRules());
    }
}
