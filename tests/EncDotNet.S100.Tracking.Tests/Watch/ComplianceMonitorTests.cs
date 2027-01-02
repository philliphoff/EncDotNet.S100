using System.Diagnostics;
using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Tracking.Tests.Watch;

public sealed class ComplianceMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly ComplianceOptions InstantOptions = ComplianceOptions.Default with
    {
        DwellToRaise = TimeSpan.Zero,
        DwellToClear = TimeSpan.Zero,
    };

    private static SurfacePart Square(double south, double west, double north, double east) =>
        new(
            [
                new GeoPosition(south, west),
                new GeoPosition(north, west),
                new GeoPosition(north, east),
                new GeoPosition(south, east),
                new GeoPosition(south, west),
            ],
            []);

    private static ComplianceVessel Vessel(
        uint mmsi = 235000001,
        string? name = "MV TEST",
        GeoPosition? position = null,
        DateTimeOffset? reportedAt = null,
        double? sogKnots = 10.0,
        double? cogDegrees = 0.0,
        double? headingDegrees = null,
        double? draughtMetres = null,
        double? lengthMetres = null,
        double? grossTonnage = null,
        int? shipType = 70,
        int? navigationStatus = 0,
        bool isAnchored = false,
        bool isStopped = false,
        bool isInBallast = false,
        IReadOnlyList<int>? cargoCategories = null,
        IReadOnlyList<int>? dangerousCargoCategories = null,
        IReadOnlyList<string>? fleetIds = null) =>
        new()
        {
            Id = TargetId.ForMmsi(mmsi),
            Name = name,
            Position = position ?? new GeoPosition(50.05, 0.05),
            ReportedAt = reportedAt ?? T0,
            SpeedOverGround = sogKnots is { } s ? Speed.FromKnots(s) : null,
            CourseOverGround = cogDegrees is { } c ? Angle.FromDegrees(c) : null,
            Heading = headingDegrees is { } h ? Angle.FromDegrees(h) : null,
            Draught = draughtMetres is { } d ? Depth.FromMetres(d) : null,
            Length = lengthMetres is { } l ? Length.FromMetres(l) : null,
            GrossTonnage = grossTonnage,
            ShipType = shipType,
            NavigationStatus = navigationStatus,
            IsAnchored = isAnchored,
            IsStopped = isStopped,
            IsInBallast = isInBallast,
            CargoCategories = cargoCategories ?? [],
            DangerousCargoCategories = dangerousCargoCategories ?? [],
            FleetIds = fleetIds ?? [],
        };

    // ── TSS Lanes & COLREGs Rule 10 ──────────────────────────────────

    [Fact]
    public void TssLane_wrong_way_raises_critical_and_prefers_heading_over_cog()
    {
        var lane = new ComplianceZone("tss-ne", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Name = "Dover NE Lane",
            Orientation = Angle.FromDegrees(45),
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([lane]), options: InstantOptions);

        // Proceeding at 225° (180° off lane orientation) via heading even though COG differs slightly.
        var violations = monitor.Update(T0, [Vessel(headingDegrees: 225, cogDegrees: 210, sogKnots: 12)]);

        var v = Assert.Single(violations);
        Assert.Equal(ComplianceRuleKind.TssWrongWay, v.Rule);
        Assert.Equal(ComplianceSeverity.Critical, v.Severity);
        Assert.Equal(new ComplianceViolationKey(TargetId.ForMmsi(235000001), "tss-ne", ComplianceRuleKind.TssWrongWay), v.ViolationKey);
        Assert.Equal(225, v.ObservedCourse!.Value.TotalDegrees, 6);
        Assert.Equal(45, v.ExpectedOrientation!.Value.TotalDegrees, 6);
        Assert.Equal(180, v.CourseDeviation!.Value.TotalDegrees, 6);

        // Fallback to COG when Heading is absent.
        var fallback = monitor.Update(T0.AddSeconds(5), [Vessel(reportedAt: T0.AddSeconds(5), headingDegrees: null, cogDegrees: 170, sogKnots: 12)]);
        var v2 = Assert.Single(fallback);
        Assert.Equal(ComplianceRuleKind.TssWrongWay, v2.Rule);
        Assert.Equal(170, v2.ObservedCourse!.Value.TotalDegrees, 6);
        Assert.Equal(125, v2.CourseDeviation!.Value.TotalDegrees, 6);
    }

    [Theory]
    [InlineData(0)]   // exact lane direction
    [InlineData(35)]  // shallow join/leave within 40°
    [InlineData(65)]  // lower edge of legal 90° ± 25° crossing
    [InlineData(90)]  // exact perpendicular COLREGs Rule 10(c) crossing
    [InlineData(115)] // upper edge of legal 90° ± 25° crossing
    [InlineData(270)] // exact perpendicular crossing from opposite side
    public void TssLane_legal_following_and_right_angle_crossings_never_fire(double headingDegrees)
    {
        var lane = new ComplianceZone("tss-n", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Orientation = Angle.FromDegrees(0),
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([lane]), options: InstantOptions);

        // Even with a tidal set pushing COG off perpendicular, Rule 10(c) evaluates heading.
        var violations = monitor.Update(T0, [Vessel(headingDegrees: headingDegrees, cogDegrees: 135, sogKnots: 10)]);
        Assert.Empty(violations);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(118)]
    [InlineData(310)] // 50° to port of north
    public void TssLane_oblique_crossing_raises_caution(double headingDegrees)
    {
        var lane = new ComplianceZone("tss-n", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Orientation = Angle.FromDegrees(0),
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([lane]), options: InstantOptions);

        var violations = monitor.Update(T0, [Vessel(headingDegrees: headingDegrees, sogKnots: 10)]);
        var v = Assert.Single(violations);
        Assert.Equal(ComplianceRuleKind.TssObliqueCrossing, v.Rule);
        Assert.Equal(ComplianceSeverity.Caution, v.Severity);
    }

    [Fact]
    public void TssLane_ignores_omnidirectional_lanes_and_slow_drifting_vessels()
    {
        var omni = new ComplianceZone("tss-omni", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            IsOmnidirectional = true,
            Orientation = Angle.FromDegrees(0),
        };
        var noOrient = new ComplianceZone("tss-noorient", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)]);
        var directional = new ComplianceZone("tss-dir", ComplianceZoneKind.TssLane, [Square(50.0, 0.2, 50.1, 0.3)])
        {
            Orientation = Angle.FromDegrees(0),
        };

        var monitor = new ComplianceMonitor(new ComplianceZoneSet([omni, noOrient, directional]), options: InstantOptions);

        Assert.Empty(monitor.Update(T0, [Vessel(position: new GeoPosition(50.05, 0.05), headingDegrees: 180, sogKnots: 12)]));
        // Below 1.5 kn minimum speed in directional lane.
        Assert.Empty(monitor.Update(T0.AddSeconds(5), [Vessel(position: new GeoPosition(50.05, 0.25), reportedAt: T0.AddSeconds(5), headingDegrees: 180, sogKnots: 1.0)]));
    }

    [Theory]
    [InlineData(50)] // Pilot
    [InlineData(51)] // SAR
    [InlineData(52)] // Tug
    [InlineData(53)] // Port tender
    [InlineData(55)] // Law enforcement
    [InlineData(58)] // Medical transport
    public void Service_craft_are_exempt_from_tss_and_separation_zone_unless_disabled(int shipType)
    {
        var lane = new ComplianceZone("tss", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Orientation = Angle.FromDegrees(0),
        };
        var sep = new ComplianceZone("sep", ComplianceZoneKind.SeparationZone, [Square(50.0, 0.0, 50.1, 0.1)]);
        var zones = new ComplianceZoneSet([lane, sep]);

        var exemptMonitor = new ComplianceMonitor(zones, options: InstantOptions);
        Assert.Empty(exemptMonitor.Update(T0, [Vessel(shipType: shipType, headingDegrees: 180, sogKnots: 10)]));

        var strictMonitor = new ComplianceMonitor(zones, options: InstantOptions with { ExemptServiceCraft = false });
        var violations = strictMonitor.Update(T0, [Vessel(shipType: shipType, headingDegrees: 180, sogKnots: 10)]);
        Assert.Equal(2, violations.Count);
        Assert.Contains(violations, v => v.Rule == ComplianceRuleKind.TssWrongWay);
        Assert.Contains(violations, v => v.Rule == ComplianceRuleKind.SeparationZoneIncursion);
    }

    [Theory]
    [InlineData(2, true, true)]  // NUC: exempt in lane and separation zone
    [InlineData(3, true, true)]  // RAM/dredging: exempt in lane and separation zone
    [InlineData(6, true, true)]  // Aground: exempt in lane and separation zone
    [InlineData(7, true, true)]  // Fishing: exempt in lane and separation zone
    [InlineData(8, true, false)] // Sailing: exempt in lane, not exempt from separation zone incursion
    public void Colregs_rule10_navigation_status_exemptions_work_as_specified(
        int navStatus,
        bool exemptInLane,
        bool exemptInSepZone)
    {
        var lane = new ComplianceZone("tss", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Orientation = Angle.FromDegrees(0),
        };
        var sep = new ComplianceZone("sep", ComplianceZoneKind.SeparationZone, [Square(50.0, 0.0, 50.1, 0.1)]);
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([lane, sep]), options: InstantOptions);

        var violations = monitor.Update(T0, [Vessel(navigationStatus: navStatus, headingDegrees: 180, sogKnots: 8)]);

        Assert.Equal(!exemptInLane, violations.Any(v => v.Rule == ComplianceRuleKind.TssWrongWay));
        Assert.Equal(!exemptInSepZone, violations.Any(v => v.Rule == ComplianceRuleKind.SeparationZoneIncursion));

        // Disabling exemptions flags both.
        monitor.Options = InstantOptions with { ExemptColregsRule10Statuses = false };
        var strict = monitor.Update(T0.AddSeconds(5), [Vessel(reportedAt: T0.AddSeconds(5), navigationStatus: navStatus, headingDegrees: 180, sogKnots: 8)]);
        Assert.Equal(2, strict.Count);
    }

    // ── Speed Limits ─────────────────────────────────────────────────

    [Fact]
    public void Speed_limits_honor_margin_vessel_class_and_mpa_default_preset()
    {
        var speedZone = new ComplianceZone("spd", ComplianceZoneKind.SpeedZone, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Name = "Harbour Speed Zone",
            SpeedLimits =
            [
                new ComplianceSpeedLimit(Speed.FromKnots(10), "All vessels"),
                new ComplianceSpeedLimit(Speed.FromKnots(8), "Tankers"),
            ],
        };
        var mpa = new ComplianceZone("mpa", ComplianceZoneKind.MarineProtectedArea, [Square(50.2, 0.0, 50.3, 0.1)])
        {
            Name = "Whale Sanctuary",
            Restrictions = [27],
        };
        var zones = new ComplianceZoneSet([speedZone, mpa]);
        var monitor = new ComplianceMonitor(zones, options: InstantOptions);

        // Cargo vessel at 10.5 kn (10 kn + 0.5 kn margin) is allowed.
        Assert.Empty(monitor.Update(T0, [Vessel(shipType: 70, sogKnots: 10.5)]));

        // Cargo vessel at 10.6 kn triggers 10 kn limit.
        var cargoViolation = Assert.Single(monitor.Update(T0.AddSeconds(5), [Vessel(reportedAt: T0.AddSeconds(5), shipType: 70, sogKnots: 10.6)]));
        Assert.Equal(ComplianceRuleKind.SpeedLimit, cargoViolation.Rule);
        Assert.Equal(ComplianceSeverity.Warning, cargoViolation.Severity);
        Assert.Equal(10.0, cargoViolation.SpeedLimit!.Value.TotalKnots, 6);
        Assert.Equal(10.6, cargoViolation.ObservedSpeed!.Value.TotalKnots, 6);

        // Tanker at 8.7 kn triggers tighter 8 kn tanker limit.
        monitor.Clear();
        var tankerViolation = Assert.Single(monitor.Update(T0.AddSeconds(10), [Vessel(mmsi: 235000002, reportedAt: T0.AddSeconds(10), shipType: 80, sogKnots: 8.7)]));
        Assert.Equal(8.0, tankerViolation.SpeedLimit!.Value.TotalKnots, 6);

        // S-122 MPA with restriction=27 and no DefaultMpaSpeedLimit does not fire.
        monitor.Clear();
        Assert.Empty(monitor.Update(T0.AddSeconds(15), [Vessel(mmsi: 235000003, position: new GeoPosition(50.25, 0.05), reportedAt: T0.AddSeconds(15), sogKnots: 15)]));

        // Configuring DefaultMpaSpeedLimit enforces the MPA speed limit.
        monitor.Options = InstantOptions with { DefaultMpaSpeedLimit = Speed.FromKnots(10) };
        var mpaViolation = Assert.Single(monitor.Update(T0.AddSeconds(20), [Vessel(mmsi: 235000003, position: new GeoPosition(50.25, 0.05), reportedAt: T0.AddSeconds(20), sogKnots: 11)]));
        Assert.Equal("mpa", mpaViolation.ZoneId);
        Assert.Equal(ComplianceRuleKind.SpeedLimit, mpaViolation.Rule);
        Assert.Equal(10.0, mpaViolation.SpeedLimit!.Value.TotalKnots, 6);
    }

    // ── Prohibited, State-Gated, Opt-In Restricted, & Dimensions ───────

    [Fact]
    public void Prohibited_and_atba_zones_raise_warning_while_restriction_8_is_opt_in()
    {
        var prohibited = new ComplianceZone("proh", ComplianceZoneKind.RestrictedArea, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Restrictions = [7],
        };
        var atba = new ComplianceZone("atba", ComplianceZoneKind.MarineProtectedArea, [Square(50.2, 0.0, 50.3, 0.1)])
        {
            Restrictions = [14],
        };
        var rna = new ComplianceZone("rna", ComplianceZoneKind.RestrictedArea, [Square(50.4, 0.0, 50.5, 0.1)])
        {
            Name = "NOAA RNA",
            Restrictions = [8],
        };
        var zones = new ComplianceZoneSet([prohibited, atba, rna]);
        var monitor = new ComplianceMonitor(zones, options: InstantOptions);

        var vProh = Assert.Single(monitor.Update(T0, [Vessel(position: new GeoPosition(50.05, 0.05))]));
        Assert.Equal(ComplianceRuleKind.EntryProhibited, vProh.Rule);
        Assert.Equal(ComplianceSeverity.Warning, vProh.Severity);

        var vAtba = Assert.Single(monitor.Update(T0.AddSeconds(5), [Vessel(position: new GeoPosition(50.25, 0.05), reportedAt: T0.AddSeconds(5))]));
        Assert.Equal(ComplianceRuleKind.EntryProhibited, vAtba.Rule);
        Assert.Equal(ComplianceSeverity.Warning, vAtba.Severity);

        // restriction=8 is OFF by default.
        Assert.Empty(monitor.Update(T0.AddSeconds(10), [Vessel(position: new GeoPosition(50.45, 0.05), reportedAt: T0.AddSeconds(10))]));

        // Enabling EntryRestricted raises Caution.
        monitor.Options = InstantOptions with { EnabledRules = ComplianceOptions.DefaultEnabledRules | ComplianceRuleKind.EntryRestricted };
        var vRna = Assert.Single(monitor.Update(T0.AddSeconds(15), [Vessel(position: new GeoPosition(50.45, 0.05), reportedAt: T0.AddSeconds(15))]));
        Assert.Equal(ComplianceRuleKind.EntryRestricted, vRna.Rule);
        Assert.Equal(ComplianceSeverity.Caution, vRna.Severity);
    }

    [Fact]
    public void Anchoring_stopping_and_fishing_restrictions_are_state_gated()
    {
        var noAnchor = new ComplianceZone("no-anchor", ComplianceZoneKind.RestrictedArea, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Restrictions = [1],
        };
        var noStop = new ComplianceZone("no-stop", ComplianceZoneKind.RestrictedArea, [Square(50.2, 0.0, 50.3, 0.1)])
        {
            Restrictions = [25],
        };
        var noFish = new ComplianceZone("no-fish", ComplianceZoneKind.MarineProtectedArea, [Square(50.4, 0.0, 50.5, 0.1)])
        {
            Restrictions = [3, 5],
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([noAnchor, noStop, noFish]), options: InstantOptions);

        // Transiting cargo vessel triggers none of them.
        Assert.Empty(monitor.Update(T0,
        [
            Vessel(mmsi: 1, position: new GeoPosition(50.05, 0.05), shipType: 70, navigationStatus: 0),
            Vessel(mmsi: 2, position: new GeoPosition(50.25, 0.05), shipType: 70, navigationStatus: 0),
            Vessel(mmsi: 3, position: new GeoPosition(50.45, 0.05), shipType: 70, navigationStatus: 0),
        ]));

        // Stopped (not anchored) does not fire restriction=1, but DOES fire restriction=25.
        var stoppedResult = monitor.Update(T0.AddSeconds(5),
        [
            Vessel(mmsi: 1, position: new GeoPosition(50.05, 0.05), reportedAt: T0.AddSeconds(5), isStopped: true, isAnchored: false, navigationStatus: 0),
            Vessel(mmsi: 2, position: new GeoPosition(50.25, 0.05), reportedAt: T0.AddSeconds(5), isStopped: true, isAnchored: false, navigationStatus: 0),
        ]);
        var stopOnly = Assert.Single(stoppedResult);
        Assert.Equal("no-stop", stopOnly.ZoneId);
        Assert.Equal(ComplianceRuleKind.AnchoringOrStoppingProhibited, stopOnly.Rule);

        // Anchored fires restriction=1; fishing vessel (ShipType 30) & engaged-in-fishing (status 7) fire restriction=3/5.
        monitor.Clear();
        var stateViolations = monitor.Update(T0.AddSeconds(10),
        [
            Vessel(mmsi: 1, position: new GeoPosition(50.05, 0.05), reportedAt: T0.AddSeconds(10), isAnchored: true),
            Vessel(mmsi: 3, position: new GeoPosition(50.45, 0.05), reportedAt: T0.AddSeconds(10), shipType: 30, navigationStatus: 0),
            Vessel(mmsi: 4, position: new GeoPosition(50.45, 0.05), reportedAt: T0.AddSeconds(10), shipType: 70, navigationStatus: 7),
        ]);
        Assert.Equal(3, stateViolations.Count);
        Assert.Contains(stateViolations, v => v.ZoneId == "no-anchor" && v.Rule == ComplianceRuleKind.AnchoringOrStoppingProhibited);
        Assert.Equal(2, stateViolations.Count(v => v.ZoneId == "no-fish" && v.Rule == ComplianceRuleKind.FishingProhibited));
    }

    [Fact]
    public void Dimension_limits_check_draught_and_length_when_present()
    {
        var fairway = new ComplianceZone("fairway", ComplianceZoneKind.RestrictedArea, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Name = "Inner Channel",
            MaximumPermittedDraught = Depth.FromMetres(10.0),
            MaximumPermittedLength = Length.FromMetres(200.0),
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([fairway]), options: InstantOptions);

        // Unknown or within-limit dimensions do not alert.
        Assert.Empty(monitor.Update(T0,
        [
            Vessel(mmsi: 1, draughtMetres: null, lengthMetres: null),
            Vessel(mmsi: 2, draughtMetres: 9.5, lengthMetres: 190),
        ]));

        // Exceeding draught and/or length raises DimensionLimit.
        var violations = monitor.Update(T0.AddSeconds(5),
        [
            Vessel(mmsi: 3, reportedAt: T0.AddSeconds(5), draughtMetres: 11.2, lengthMetres: 180),
            Vessel(mmsi: 4, reportedAt: T0.AddSeconds(5), draughtMetres: 8.0, lengthMetres: 225),
        ]);
        Assert.Equal(2, violations.Count);
        var draughtV = violations.Single(v => v.VesselId == TargetId.ForMmsi(3));
        Assert.Equal(ComplianceRuleKind.DimensionLimit, draughtV.Rule);
        Assert.Equal(11.2, draughtV.ObservedDraught!.Value.TotalMetres, 6);
        Assert.Equal(10.0, draughtV.MaximumPermittedDraught!.Value.TotalMetres, 6);
        Assert.Null(draughtV.ObservedLength);

        var lengthV = violations.Single(v => v.VesselId == TargetId.ForMmsi(4));
        Assert.Equal(ComplianceRuleKind.DimensionLimit, lengthV.Rule);
        Assert.Equal(225.0, lengthV.ObservedLength!.Value.TotalMetres, 6);
        Assert.Equal(200.0, lengthV.MaximumPermittedLength!.Value.TotalMetres, 6);
        Assert.Null(lengthV.ObservedDraught);
    }

    // ── Applicability & Seasonal Validity ────────────────────────────

    [Fact]
    public void Applicability_and_seasonal_validity_filter_violations()
    {
        var sanctuary = new ComplianceZone("sanctuary", ComplianceZoneKind.MarineProtectedArea, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Name = "Winter Tanker Exclusion",
            Restrictions = [7],
            PeriodicDateRanges = [new S100DateRange("--11-01", "--03-31")],
            Applicability = new ComplianceApplicability
            {
                MinimumLength = Length.FromMetres(100),
                MinimumDraught = Depth.FromMetres(8),
                ShipTypes = [80, 81],
                DangerousCargoCategories = [1],
                InBallast = false,
            },
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([sanctuary]), options: InstantOptions);

        var winter = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
        var summer = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

        // Matching loaded tanker in winter triggers.
        var loadedTanker = Vessel(
            mmsi: 1,
            reportedAt: winter,
            lengthMetres: 150,
            draughtMetres: 10,
            shipType: 81, // also hazardous category A
            isInBallast: false);
        Assert.Single(monitor.Update(winter, [loadedTanker]));

        // Same tanker in ballast, too short, shallow, wrong ship type, or in summer does NOT trigger.
        monitor.Clear();
        Assert.Empty(monitor.Update(winter.AddSeconds(5),
        [
            Vessel(mmsi: 2, reportedAt: winter.AddSeconds(5), lengthMetres: 150, draughtMetres: 10, shipType: 81, isInBallast: true),
            Vessel(mmsi: 3, reportedAt: winter.AddSeconds(5), lengthMetres: 80, draughtMetres: 10, shipType: 81, isInBallast: false),
            Vessel(mmsi: 4, reportedAt: winter.AddSeconds(5), lengthMetres: 150, draughtMetres: 5, shipType: 81, isInBallast: false),
            Vessel(mmsi: 5, reportedAt: winter.AddSeconds(5), lengthMetres: 150, draughtMetres: 10, shipType: 70, isInBallast: false),
            Vessel(mmsi: 6, reportedAt: winter.AddSeconds(5), lengthMetres: 150, draughtMetres: 10, shipType: 80, isInBallast: false), // non-DG
        ]));

        // Explicit DangerousCargoCategories on shipType 80 matches.
        Assert.Single(monitor.Update(winter.AddSeconds(10),
        [
            Vessel(mmsi: 7, reportedAt: winter.AddSeconds(10), lengthMetres: 150, draughtMetres: 10, shipType: 80, dangerousCargoCategories: [1], isInBallast: false),
        ]));

        // Out of season (summer): silent.
        Assert.Empty(monitor.Update(summer,
        [
            Vessel(mmsi: 1, reportedAt: summer, lengthMetres: 150, draughtMetres: 10, shipType: 81, isInBallast: false),
        ]));
    }

    // ── S-124 Navigational Warnings ──────────────────────────────────

    [Fact]
    public void Navigational_warnings_distinguish_closure_warning_from_caution_advisory()
    {
        var closure = new ComplianceZone("warn-closure", ComplianceZoneKind.NavigationalWarning, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            WarningLabel = "NAVAREA I 101/26",
            IsClosureWarning = true,
            Summary = "Live firing exercise",
        };
        var caution = new ComplianceZone("warn-caution", ComplianceZoneKind.NavigationalWarning, [Square(50.2, 0.0, 50.3, 0.1)])
        {
            WarningLabel = "NAVAREA I 102/26",
            IsClosureWarning = false,
            Summary = "Survey vessel operating",
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([closure, caution]), options: InstantOptions);

        var both = monitor.Update(T0,
        [
            Vessel(mmsi: 1, position: new GeoPosition(50.05, 0.05)),
            Vessel(mmsi: 2, position: new GeoPosition(50.25, 0.05)),
        ]);
        Assert.Equal(2, both.Count);
        Assert.Equal(ComplianceSeverity.Warning, both.Single(v => v.ZoneId == "warn-closure").Severity);
        Assert.Equal(ComplianceSeverity.Caution, both.Single(v => v.ZoneId == "warn-caution").Severity);

        // With AlertCautionWarnings = false, only closure fires.
        monitor.Options = InstantOptions with { AlertCautionWarnings = false };
        var closureOnly = monitor.Update(T0.AddSeconds(5),
        [
            Vessel(mmsi: 1, position: new GeoPosition(50.05, 0.05), reportedAt: T0.AddSeconds(5)),
            Vessel(mmsi: 2, position: new GeoPosition(50.25, 0.05), reportedAt: T0.AddSeconds(5)),
        ]);
        var single = Assert.Single(closureOnly);
        Assert.Equal("warn-closure", single.ZoneId);
        Assert.Equal(ComplianceSeverity.Warning, single.Severity);
    }

    // ── Schmitt-Trigger Dwell Hysteresis ─────────────────────────────

    [Fact]
    public void Dwell_hysteresis_ignores_transient_spikes_tolerates_brief_dropouts_and_clears_cleanly()
    {
        var sep = new ComplianceZone("sep", ComplianceZoneKind.SeparationZone, [Square(50.0, 0.0, 50.1, 0.1)]);
        var options = ComplianceOptions.Default with
        {
            DwellToRaise = TimeSpan.FromSeconds(30),
            DwellToClear = TimeSpan.FromSeconds(15),
            MaximumGap = TimeSpan.FromMinutes(10),
            RememberFor = TimeSpan.FromHours(1),
        };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([sep]), options: options);
        var inside = new GeoPosition(50.05, 0.05);
        var outside = new GeoPosition(50.50, 0.50);

        // 1. Short transient spike (20 s < 30 s) does not raise.
        Assert.Empty(monitor.Update(T0, [Vessel(position: inside, reportedAt: T0)]));
        Assert.Empty(monitor.Update(T0.AddSeconds(20), [Vessel(position: inside, reportedAt: T0.AddSeconds(20))]));
        Assert.Empty(monitor.Update(T0.AddSeconds(25), [Vessel(position: outside, reportedAt: T0.AddSeconds(25))]));

        // 2. Repeated stale report (same ReportedAt) does not falsely advance dwell.
        var t1 = T0.AddMinutes(1);
        Assert.Empty(monitor.Update(t1, [Vessel(position: inside, reportedAt: t1)]));
        Assert.Empty(monitor.Update(t1.AddSeconds(45), [Vessel(position: inside, reportedAt: t1)]));

        // 3. Silent gap > MaximumGap resets pending dwell rather than raising on resume.
        var tGap = t1.AddMinutes(15);
        Assert.Empty(monitor.Update(tGap, [Vessel(position: inside, reportedAt: tGap)]));

        // 4. Sustained violation >= 30 s raises cleanly.
        var raised = Assert.Single(monitor.Update(tGap.AddSeconds(30), [Vessel(position: inside, reportedAt: tGap.AddSeconds(30))]));
        Assert.Equal(tGap, raised.EnteredAt);
        Assert.Equal(tGap.AddSeconds(30), raised.RaisedAt);

        // 5. Brief non-violating dropout (10 s < 15 s) stays active without flickering.
        Assert.Single(monitor.Update(tGap.AddSeconds(40), [Vessel(position: outside, reportedAt: tGap.AddSeconds(40))]));
        Assert.Single(monitor.Update(tGap.AddSeconds(48), [Vessel(position: inside, reportedAt: tGap.AddSeconds(48))]));

        // 6. Sustained non-violating >= 15 s clears.
        Assert.Single(monitor.Update(tGap.AddSeconds(60), [Vessel(position: outside, reportedAt: tGap.AddSeconds(60))]));
        Assert.Single(monitor.Update(tGap.AddSeconds(74), [Vessel(position: outside, reportedAt: tGap.AddSeconds(74))]));
        Assert.Empty(monitor.Update(tGap.AddSeconds(75), [Vessel(position: outside, reportedAt: tGap.AddSeconds(75))]));
    }

    [Fact]
    public void Missing_vessel_keeps_active_violation_until_remember_for_expires()
    {
        var sep = new ComplianceZone("sep", ComplianceZoneKind.SeparationZone, [Square(50.0, 0.0, 50.1, 0.1)]);
        var log = new TrafficLog();
        var options = InstantOptions with { RememberFor = TimeSpan.FromMinutes(30) };
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([sep]), options: options, log: log);

        Assert.Single(monitor.Update(T0, [Vessel()]));
        Assert.Single(monitor.Update(T0.AddMinutes(20), [])); // within RememberFor
        Assert.Empty(monitor.Update(T0.AddMinutes(31), []));  // beyond RememberFor -> clears

        Assert.Equal(
            [TrafficLogEntryKind.ComplianceEntered, TrafficLogEntryKind.ComplianceCleared],
            log.Entries.Select(e => e.Kind).ToArray());
    }

    // ── TrafficLog Integration, Acknowledge, WatchLocation, & CSV ────

    [Fact]
    public void TrafficLog_records_enter_acknowledge_clear_with_location_and_exports_csv()
    {
        var area = new WatchArea("harbour", "Harbour", [Square(49.9, -0.1, 50.2, 0.2)])
        {
            Sectors = [new WatchSector("west", "West Sector", [Square(49.9, -0.1, 50.2, 0.1)])],
        };
        var lane = new ComplianceZone("tss-1", ComplianceZoneKind.TssLane, [Square(50.0, 0.0, 50.1, 0.1)])
        {
            Name = "Main Inbound",
            Orientation = Angle.FromDegrees(0),
        };
        var log = new TrafficLog();
        var monitor = new ComplianceMonitor(
            new ComplianceZoneSet([lane]),
            new WatchAreaSet([area]),
            InstantOptions,
            log);

        var changeCount = 0;
        monitor.Changed += (_, _) => changeCount++;

        var v = Assert.Single(monitor.Update(T0, [Vessel(name: "=BADNAME", headingDegrees: 180, sogKnots: 12, fleetIds: ["fleet-a"])]));
        Assert.Equal(1, changeCount);
        Assert.NotNull(v.Location);
        Assert.Equal("harbour", v.Location!.Value.Area.Id);
        Assert.Equal("West Sector", v.Location.Value.Sector?.Name);
        Assert.Equal(["fleet-a"], v.FleetIds);
        Assert.False(v.IsAcknowledged);

        // Steady-state update does not fire Changed again.
        Assert.Single(monitor.Update(T0.AddSeconds(5), [Vessel(name: "=BADNAME", reportedAt: T0.AddSeconds(5), headingDegrees: 180, sogKnots: 12)]));
        Assert.Equal(1, changeCount);

        // Acknowledge logs ComplianceAcknowledged and sets AcknowledgedAt.
        Assert.True(monitor.Acknowledge(v.ViolationKey, T0.AddSeconds(10)));
        Assert.False(monitor.Acknowledge(v.ViolationKey, T0.AddSeconds(11))); // idempotent
        Assert.Equal(2, changeCount);
        Assert.True(Assert.Single(monitor.Current).IsAcknowledged);
        Assert.Equal(T0.AddSeconds(10), Assert.Single(monitor.Current).AcknowledgedAt);

        // Leaving clears and logs ComplianceCleared.
        Assert.Empty(monitor.Update(T0.AddSeconds(20), [Vessel(name: "=BADNAME", position: new GeoPosition(50.5, 0.5), reportedAt: T0.AddSeconds(20), headingDegrees: 180, sogKnots: 12)]));
        Assert.Equal(3, changeCount);

        Assert.Equal(
            [
                TrafficLogEntryKind.ComplianceEntered,
                TrafficLogEntryKind.ComplianceAcknowledged,
                TrafficLogEntryKind.ComplianceCleared,
            ],
            log.Entries.Select(e => e.Kind).ToArray());

        var csv = log.ToCsv();
        Assert.Contains("zone_id,zone,compliance_rule,compliance_severity,summary", csv, StringComparison.Ordinal);
        Assert.Contains(",compliance_entered,ais:235000001,'=BADNAME,harbour,Harbour,West Sector,,,50.05,0.05,180,,,,tss-1,Main Inbound,tss_wrong_way,critical,", csv, StringComparison.Ordinal);
        Assert.Contains(",compliance_acknowledged,ais:235000001,'=BADNAME,harbour,Harbour,West Sector,", csv, StringComparison.Ordinal);
        Assert.Contains(",compliance_cleared,ais:235000001,'=BADNAME,harbour,Harbour,West Sector,", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Ukc_and_grounding_rule_kinds_are_enabled_by_default_and_record_cleanly_in_traffic_log()
    {
        Assert.True(ComplianceOptions.DefaultEnabledRules.HasFlag(ComplianceRuleKind.UnderKeelClearance));
        Assert.True(ComplianceOptions.DefaultEnabledRules.HasFlag(ComplianceRuleKind.GroundingAhead));
        Assert.True(ComplianceOptions.Default.EnabledRules.HasFlag(ComplianceRuleKind.UnderKeelClearance));
        Assert.True(ComplianceOptions.Default.EnabledRules.HasFlag(ComplianceRuleKind.GroundingAhead));
        Assert.False(ComplianceOptions.DefaultEnabledRules.HasFlag(ComplianceRuleKind.EntryRestricted));
        Assert.False(ComplianceOptions.DefaultEnabledRules.HasFlag(ComplianceRuleKind.RestrictedArea));

        // Optional UKC/grounding fields default to null on non-UKC violations.
        var nonUkc = new ComplianceViolation
        {
            ViolationKey = new ComplianceViolationKey(TargetId.ForMmsi(235000001), "zone-1", ComplianceRuleKind.SpeedLimit),
            VesselId = TargetId.ForMmsi(235000001),
            ZoneId = "zone-1",
            ZoneKind = ComplianceZoneKind.SpeedZone,
            Rule = ComplianceRuleKind.SpeedLimit,
            Severity = ComplianceSeverity.Warning,
            Position = new GeoPosition(50.05, 0.05),
            EnteredAt = T0,
            RaisedAt = T0,
            UpdatedAt = T0,
        };
        Assert.Null(nonUkc.ObservedUkc);
        Assert.Null(nonUkc.RequiredUkc);
        Assert.Null(nonUkc.ObservedWaterDepth);
        Assert.Null(nonUkc.TimeToReach);
        Assert.Null(nonUkc.DistanceAhead);
        Assert.Null(nonUkc.DepthBasis);

        var ukcViolation = new ComplianceViolation
        {
            ViolationKey = new ComplianceViolationKey(TargetId.ForMmsi(235000002), "ukc:live", ComplianceRuleKind.UnderKeelClearance),
            VesselId = TargetId.ForMmsi(235000002),
            VesselName = "MV DEEP",
            ZoneId = "ukc:live",
            ZoneName = "Live UKC",
            ZoneKind = ComplianceZoneKind.RestrictedArea,
            Rule = ComplianceRuleKind.UnderKeelClearance,
            Severity = ComplianceSeverity.Critical,
            Position = new GeoPosition(50.10, 0.12),
            EnteredAt = T0,
            RaisedAt = T0,
            UpdatedAt = T0,
            ObservedUkc = Length.FromMetres(0.4),
            RequiredUkc = Depth.FromMetres(1.5),
            ObservedWaterDepth = Depth.FromMetres(11.4),
            TimeToReach = TimeSpan.FromMinutes(3),
            DistanceAhead = Length.FromMetres(650),
            DepthBasis = "adjusted",
            Summary = "UKC 0.4 m below 1.5 m required",
        };
        Assert.Equal(Length.FromMetres(0.4), ukcViolation.ObservedUkc);
        Assert.Equal(Depth.FromMetres(1.5), ukcViolation.RequiredUkc);
        Assert.Equal(Depth.FromMetres(11.4), ukcViolation.ObservedWaterDepth);
        Assert.Equal(TimeSpan.FromMinutes(3), ukcViolation.TimeToReach);
        Assert.Equal(Length.FromMetres(650), ukcViolation.DistanceAhead);
        Assert.Equal("adjusted", ukcViolation.DepthBasis);

        var groundingViolation = new ComplianceViolation
        {
            ViolationKey = new ComplianceViolationKey(TargetId.ForMmsi(235000003), "grounding:rock-7", ComplianceRuleKind.GroundingAhead),
            VesselId = TargetId.ForMmsi(235000003),
            VesselName = "MV SHOAL",
            ZoneId = "grounding:rock-7",
            ZoneName = "Charted Rock",
            ZoneKind = ComplianceZoneKind.RestrictedArea,
            Rule = ComplianceRuleKind.GroundingAhead,
            Severity = ComplianceSeverity.Critical,
            Position = new GeoPosition(50.15, 0.18),
            EnteredAt = T0,
            RaisedAt = T0,
            UpdatedAt = T0,
            ObservedUkc = Length.FromMetres(-1.2),
            RequiredUkc = Depth.FromMetres(1.0),
            ObservedWaterDepth = Depth.FromMetres(4.8),
            TimeToReach = TimeSpan.FromMinutes(2),
            DistanceAhead = Length.FromMetres(420),
            DepthBasis = "charted_only",
            Summary = "Charted drying rock 420 m ahead",
        };

        var log = new TrafficLog();
        var ukcEntry = log.RecordCompliance(TrafficLogEntryKind.ComplianceEntered, ukcViolation, T0);
        var groundingEntry = log.RecordCompliance(TrafficLogEntryKind.ComplianceEntered, groundingViolation, T0.AddSeconds(5));
        log.RecordCompliance(TrafficLogEntryKind.ComplianceCleared, groundingViolation, T0.AddSeconds(30));

        Assert.Equal(ComplianceRuleKind.UnderKeelClearance, ukcEntry.ComplianceRule);
        Assert.Equal(ComplianceRuleKind.GroundingAhead, groundingEntry.ComplianceRule);

        // CSV column order is preserved and new rule kinds format in snake_case.
        Assert.Equal(20, TrafficLog.CsvColumns.Count);
        var csv = log.ToCsv();
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.Equal(string.Join(",", TrafficLog.CsvColumns), lines[0]);
        Assert.Contains(",ukc:live,Live UKC,under_keel_clearance,critical,UKC 0.4 m below 1.5 m required", lines[1], StringComparison.Ordinal);
        Assert.Contains(",grounding:rock-7,Charted Rock,grounding_ahead,critical,Charted drying rock 420 m ahead", lines[2], StringComparison.Ordinal);
        Assert.Contains(",compliance_cleared,ais:235000003,MV SHOAL,", lines[3], StringComparison.Ordinal);
        Assert.Contains(",grounding_ahead,critical,", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Remove_and_clear_drop_violations_and_notify_changed()
    {
        var sep = new ComplianceZone("sep", ComplianceZoneKind.SeparationZone, [Square(50.0, 0.0, 50.1, 0.1)]);
        var monitor = new ComplianceMonitor(new ComplianceZoneSet([sep]), options: InstantOptions);
        var changes = 0;
        monitor.Changed += (_, _) => changes++;

        monitor.Update(T0, [Vessel(mmsi: 1), Vessel(mmsi: 2)]);
        Assert.Equal(2, monitor.Current.Count);
        Assert.Equal(1, changes);

        monitor.Remove(TargetId.ForMmsi(1));
        Assert.Single(monitor.Current);
        Assert.Equal(2, changes);

        monitor.Clear();
        Assert.Empty(monitor.Current);
        Assert.Equal(3, changes);

        monitor.Clear(); // already empty -> no extra Changed
        Assert.Equal(3, changes);
    }

    // ── Spatial Index Correctness & Performance Benchmark ────────────

    [Fact]
    public void ZoneSet_spatial_index_handles_antimeridian_cell_boundaries_and_large_overflow_zones()
    {
        var smallBoundary = new ComplianceZone("small-edge", ComplianceZoneKind.SpeedZone, [Square(50.0, 0.0, 50.1, 0.1)]);
        var largeOverflow = new ComplianceZone("ocean-wide", ComplianceZoneKind.NavigationalWarning, [Square(48.0, -2.0, 52.0, 2.0)]);
        var antimeridian = new ComplianceZone("antimeridian", ComplianceZoneKind.SeparationZone,
        [
            new SurfacePart(
                [
                    new GeoPosition(10.0, 179.9),
                    new GeoPosition(10.1, 179.9),
                    new GeoPosition(10.1, -179.9),
                    new GeoPosition(10.0, -179.9),
                    new GeoPosition(10.0, 179.9),
                ],
                []),
        ]);

        var set = new ComplianceZoneSet([smallBoundary, largeOverflow, antimeridian]);

        // Preserves original set order when both grid bucket and overflow match.
        var atCenter = set.At(new GeoPosition(50.05, 0.05));
        Assert.Equal(["small-edge", "ocean-wide"], atCenter.Select(z => z.Id).ToArray());

        // Exact 0.1° boundary point still hits smallBoundary.
        var atEdge = set.At(new GeoPosition(50.099999, 0.099999));
        Assert.Equal(["small-edge", "ocean-wide"], atEdge.Select(z => z.Id).ToArray());

        // Antimeridian zone matches on both sides of ±180°.
        Assert.Equal(["antimeridian"], set.At(new GeoPosition(10.05, 179.95)).Select(z => z.Id).ToArray());
        Assert.Equal(["antimeridian"], set.At(new GeoPosition(10.05, -179.95)).Select(z => z.Id).ToArray());
        Assert.Equal(["antimeridian"], set.Near(new BoundingBox(10.0, 179.92, 10.1, 179.98)).Select(z => z.Id).ToArray());
    }

    [Fact]
    public void Benchmark_1000_vessels_against_200_polygons_completes_well_under_50ms_per_tick()
    {
        // Build 200 realistic compliance zones distributed across a 10° × 20° coastal region.
        var zones = new List<ComplianceZone>(200);
        for (var i = 0; i < 200; i++)
        {
            var row = i / 20;
            var col = i % 20;
            var south = 48.0 + row * 0.5;
            var west = -5.0 + col * 0.5;
            var kind = (i % 4) switch
            {
                0 => ComplianceZoneKind.TssLane,
                1 => ComplianceZoneKind.SeparationZone,
                2 => ComplianceZoneKind.SpeedZone,
                _ => ComplianceZoneKind.RestrictedArea,
            };

            zones.Add(new ComplianceZone($"zone-{i}", kind, [Square(south, west, south + 0.15, west + 0.15)])
            {
                Name = $"Zone {i}",
                Orientation = kind == ComplianceZoneKind.TssLane ? Angle.FromDegrees(90) : null,
                SpeedLimits = kind == ComplianceZoneKind.SpeedZone ? [new ComplianceSpeedLimit(Speed.FromKnots(10))] : [],
                Restrictions = kind == ComplianceZoneKind.RestrictedArea ? [7] : [],
            });
        }

        var zoneSet = new ComplianceZoneSet(zones);
        var monitor = new ComplianceMonitor(zoneSet, options: InstantOptions);

        // Build 1,000 vessels scattered across the region (~10% inside zones, ~5% violating).
        var vessels = new ComplianceVessel[1000];
        var rng = new Random(42);
        for (var i = 0; i < vessels.Length; i++)
        {
            var lat = 48.0 + rng.NextDouble() * 5.0;
            var lon = -5.0 + rng.NextDouble() * 10.0;
            vessels[i] = Vessel(
                mmsi: (uint)(200000000 + i),
                name: $"VESSEL-{i}",
                position: new GeoPosition(lat, lon),
                reportedAt: T0,
                sogKnots: 8.0 + rng.NextDouble() * 8.0,
                headingDegrees: rng.NextDouble() * 360.0);
        }

        // Warm up JIT.
        monitor.Update(T0, vessels);

        const int ticks = 10;
        var sw = Stopwatch.StartNew();
        for (var t = 1; t <= ticks; t++)
        {
            var now = T0.AddSeconds(t);
            for (var i = 0; i < vessels.Length; i++)
            {
                var prev = vessels[i];
                vessels[i] = new ComplianceVessel
                {
                    Id = prev.Id,
                    Name = prev.Name,
                    Position = prev.Position,
                    ReportedAt = now,
                    SpeedOverGround = prev.SpeedOverGround,
                    Heading = prev.Heading,
                    CourseOverGround = prev.CourseOverGround,
                    ShipType = prev.ShipType,
                    NavigationStatus = prev.NavigationStatus,
                };
            }

            monitor.Update(now, vessels);
        }

        sw.Stop();
        var msPerTick = sw.Elapsed.TotalMilliseconds / ticks;
        Assert.True(msPerTick < 50.0, $"Expected < 50 ms per tick for 1,000 vessels × 200 polygons, got {msPerTick:0.00} ms.");
    }

    // ── Wording (#2253) ──────────────────────────────────────────────

    /// <summary>A zone, a vessel in it, and the sentence the alert has always had.</summary>
    public static TheoryData<string, string> Sentences() => new()
    {
        { "wrong way", "Proceeding against traffic in Lane (225° vs lane 45°, deviation 180°)" },
        { "oblique", "Oblique crossing in Lane (95° vs lane 45°, deviation 50°)" },
        { "separation", "Entered traffic separation zone Zone" },
        { "speed", "Speed 15.5 kn exceeds 10.0 kn limit in Zone" },
        { "draught and length", "Draught 11.2 m (limit 10.0 m) and length 225.0 m (limit 200.0 m) exceeded in Zone" },
        { "draught", "Draught 11.2 m exceeds 10.0 m limit in Zone" },
        { "length", "Length 225.0 m exceeds 200.0 m limit in Zone" },
        { "prohibited", "Entered entry-prohibited area Zone" },
        { "avoid", "Entered area to be avoided Zone" },
        { "anchoring", "Anchored where prohibited in Zone" },
        { "stopping", "Stopped or moored where prohibited in Zone" },
        { "fishing", "Fishing where prohibited in Zone" },
        { "restricted", "Entered restricted area Zone" },
        { "restricted with summary", "Zone: Ask the harbour master" },
        { "inside", "Operating inside Zone" },
        { "closure", "Entered closure navigational warning NAVAREA I 101/26" },
        { "warning", "Entered navigational warning NAVAREA I 102/26" },
        { "warning with summary", "NAVAREA I 103/26: Live firing exercise" },
    };

    [Theory]
    [MemberData(nameof(Sentences))]
    public void An_alert_s_summary_is_the_same_English_in_every_language(string name, string expected)
    {
        var square = Square(50.0, 0.0, 50.1, 0.1);
        ComplianceZone Zone(ComplianceZoneKind kind) => new("z", kind, [square]) { Name = "Zone" };
        ComplianceZone Warning(string label, bool closure, string? summary = null) =>
            new("z", ComplianceZoneKind.NavigationalWarning, [square]) { WarningLabel = label, IsClosureWarning = closure, Summary = summary };
        var lane = new ComplianceZone("z", ComplianceZoneKind.TssLane, [square]) { Name = "Lane", Orientation = Angle.FromDegrees(45) };
        ComplianceZone Limits(double? draught, double? length) => new("z", ComplianceZoneKind.RestrictedArea, [square])
        {
            Name = "Zone",
            MaximumPermittedDraught = draught is { } d ? Depth.FromMetres(d) : null,
            MaximumPermittedLength = length is { } l ? Length.FromMetres(l) : null,
        };
        ComplianceZone Restricted(int restriction, string? summary = null) =>
            new("z", ComplianceZoneKind.RestrictedArea, [square]) { Name = "Zone", Restrictions = [restriction], Summary = summary };
        var big = Vessel(draughtMetres: 11.2, lengthMetres: 225);
        var (zone, vessel) = name switch
        {
            "wrong way" => (lane, Vessel(headingDegrees: 225)),
            "oblique" => (lane, Vessel(headingDegrees: 95)),
            "separation" => (Zone(ComplianceZoneKind.SeparationZone), Vessel()),
            "speed" => (new ComplianceZone("z", ComplianceZoneKind.SpeedZone, [square]) { Name = "Zone", SpeedLimits = [new ComplianceSpeedLimit(Speed.FromKnots(10), "All vessels")] }, Vessel(sogKnots: 15.5)),
            "draught and length" => (Limits(10, 200), big),
            "draught" => (Limits(10, null), big),
            "length" => (Limits(null, 200), big),
            "prohibited" => (Restricted(7), Vessel()),
            "avoid" => (Restricted(14), Vessel()),
            "anchoring" => (Restricted(1), Vessel(isAnchored: true)),
            "stopping" => (Restricted(25), Vessel(isStopped: true)),
            "fishing" => (Restricted(3), Vessel(shipType: 30)),
            "restricted" => (Restricted(8), Vessel()),
            "restricted with summary" => (Restricted(8, "Ask the harbour master"), Vessel()),
            "inside" => (Zone(ComplianceZoneKind.RestrictedArea), Vessel()),
            "closure" => (Warning("NAVAREA I 101/26", true), Vessel()),
            "warning" => (Warning("NAVAREA I 102/26", false), Vessel()),
            _ => (Warning("NAVAREA I 103/26", false, "Live firing exercise"), Vessel()),
        };
        var options = InstantOptions with
        {
            EnabledRules = ComplianceOptions.DefaultEnabledRules | ComplianceRuleKind.EntryRestricted | ComplianceRuleKind.RestrictedArea,
        };
        var (culture, language) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var violations = new ComplianceMonitor(new ComplianceZoneSet([zone]), options: options).Update(T0, [vessel]);

            Assert.Contains(violations, v => v.Summary == expected);
            Assert.All(violations, v => Assert.Equal(v.Summary, v.LocalizableSummary?.ToString()));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, language);
        }
    }
}
