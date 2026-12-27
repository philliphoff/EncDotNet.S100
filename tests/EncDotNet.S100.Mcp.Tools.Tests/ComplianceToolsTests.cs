using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Features;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>Unit tests for the chart-driven compliance MCP tools (#2221).</summary>
public class ComplianceToolsTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Get_compliance_violations_returns_all_active_violations_and_rules_summary()
    {
        var host = new FakeComplianceHost();
        var tool = new GetComplianceViolationsTool(host);

        var result = Value(await tool.InvokeAsync(ct: TestContext.Current.CancellationToken));

        Assert.True(result.Monitoring);
        Assert.Equal(Now, result.Time);
        Assert.Equal(3, result.Count);
        Assert.Equal(3, result.TotalActiveCount);
        Assert.True(result.Rules.Enabled);
        Assert.True(result.Rules.TssWrongWay);
        Assert.False(result.Rules.EntryRestricted);
        Assert.Equal(0.5, result.Rules.SpeedLimitMarginKnots, 3);

        var first = result.Violations[0];
        Assert.Equal("critical", first.Severity);
        Assert.Equal("tss_wrong_way", first.Rule);
        Assert.Equal("tss_lane", first.ZoneKind);
        Assert.Equal(235000001u, first.Vessel.Mmsi);
        Assert.Equal("ALPHA", first.Vessel.Name);
        Assert.Equal(185.0, first.ObservedCourseDegrees!.Value, 3);
        Assert.Equal(5.0, first.ExpectedOrientationDegrees!.Value, 3);
        Assert.Equal(180.0, first.CourseDeviationDegrees!.Value, 3);
        Assert.Equal(("area-1", "Dover", "sector-1", "West"), (first.WatchAreaId, first.WatchAreaName, first.SectorId, first.SectorName));
        Assert.Equal(["fleet-1"], first.FleetIds);
    }

    [Theory]
    [InlineData("all", null, null, null, null, 3)]
    [InlineData("watch_areas", null, null, null, null, 2)]
    [InlineData("fleet", null, null, null, null, 2)]
    [InlineData(null, "fleet-2", null, null, null, 1)]
    [InlineData(null, null, "area-1", null, null, 2)]
    [InlineData(null, null, null, "speed_limit", null, 1)]
    [InlineData(null, null, null, "navigational_warning", null, 1)]
    [InlineData(null, null, null, null, "warning", 2)]
    [InlineData(null, null, null, null, "critical", 1)]
    public async Task Get_compliance_violations_filters_by_scope_fleet_area_rule_and_severity(
        string? scope,
        string? fleetId,
        string? watchAreaId,
        string? ruleKind,
        string? minSeverity,
        int expectedCount)
    {
        var tool = new GetComplianceViolationsTool(new FakeComplianceHost());

        var result = Value(await tool.InvokeAsync(scope, fleetId, watchAreaId, ruleKind, minSeverity, TestContext.Current.CancellationToken));

        Assert.Equal(expectedCount, result.Count);
        Assert.Equal(expectedCount, result.Violations.Count);
        Assert.Equal(3, result.TotalActiveCount);
    }

    [Theory]
    [InlineData("unknown_scope", null, null, "scope")]
    [InlineData(null, "not_a_rule", null, "ruleKind")]
    [InlineData(null, null, "extreme", "minSeverity")]
    public async Task Get_compliance_violations_refuses_invalid_arguments(
        string? scope,
        string? ruleKind,
        string? minSeverity,
        string expectedParameter)
    {
        var tool = new GetComplianceViolationsTool(new FakeComplianceHost());

        var error = Assert.IsType<InvalidArgument>(Error(await tool.InvokeAsync(scope, null, null, ruleKind, minSeverity, TestContext.Current.CancellationToken)));

        Assert.Equal(expectedParameter, error.Parameter);
    }

    [Fact]
    public async Task List_compliance_zones_returns_zones_with_rules_limits_and_metadata()
    {
        var tool = new ListComplianceZonesTool(new FakeComplianceHost());

        var result = Value(await tool.InvokeAsync(ct: TestContext.Current.CancellationToken));

        Assert.Equal(4, result.Count);
        Assert.Equal(4, result.TotalMatchingCount);
        Assert.False(result.Truncated);
        Assert.Null(result.InForceAt);

        var tss = result.Zones.Single(z => z.Id == "enc-1/10");
        Assert.Equal("tss_lane", tss.Kind);
        Assert.Equal("S-101", tss.SourceProduct);
        Assert.Equal(45.0, tss.OrientationDegrees!.Value, 3);
        Assert.False(tss.IsOmnidirectional);
        Assert.Contains("tss_wrong_way", tss.Rules);
        Assert.Contains("tss_oblique_crossing", tss.Rules);

        var speed = result.Zones.Single(z => z.Id == "enc-1/20");
        Assert.Equal("speed_zone", speed.Kind);
        Assert.Equal(10.0, Assert.Single(speed.SpeedLimits).MaximumSpeedKnots, 3);
        Assert.Equal([27], speed.Restrictions);

        var mpa = result.Zones.Single(z => z.Id == "s122-1/1");
        Assert.Equal("mpa", mpa.Kind);
        Assert.Single(mpa.PeriodicDateRanges);

        var warn = result.Zones.Single(z => z.Id == "s124-1/1");
        Assert.Equal("navigational_warning", warn.Kind);
        Assert.True(warn.IsClosureWarning);
        Assert.Equal("NAVAREA I 217/26", warn.WarningLabel);
        Assert.Equal(111, warn.NavwarnTypeCode);
    }

    [Fact]
    public async Task List_compliance_zones_filters_by_bbox_kind_inForceAt_and_maxResults()
    {
        var host = new FakeComplianceHost();
        var tool = new ListComplianceZonesTool(host);
        var ct = TestContext.Current.CancellationToken;

        var byBbox = Value(await tool.InvokeAsync(bbox: "50.9,1.1,51.2,1.5", ct: ct));
        Assert.Equal(["enc-1/10", "s124-1/1"], byBbox.Zones.Select(z => z.Id));

        var byKind = Value(await tool.InvokeAsync(kind: "mpa", ct: ct));
        Assert.Equal(["s122-1/1"], byKind.Zones.Select(z => z.Id));

        // Seasonal MPA is in force June-August (--06-01 to --08-31).
        var inSeason = Value(await tool.InvokeAsync(kind: "marine_protected_area", inForceAt: "2026-07-15T12:00:00Z", ct: ct));
        Assert.Single(inSeason.Zones);
        Assert.Equal(new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero), inSeason.InForceAt);

        var outOfSeason = Value(await tool.InvokeAsync(kind: "mpa", inForceAt: "2026-01-15T12:00:00Z", ct: ct));
        Assert.Empty(outOfSeason.Zones);

        var capped = Value(await tool.InvokeAsync(maxResults: 2, ct: ct));
        Assert.Equal(2, capped.Count);
        Assert.Equal(4, capped.TotalMatchingCount);
        Assert.True(capped.Truncated);
    }

    [Theory]
    [InlineData("50,1,51", null, null, null, "bbox")]
    [InlineData("52,1,50,2", null, null, null, "bbox")]
    [InlineData("95,1,96,2", null, null, null, "bbox")]
    [InlineData(null, "not_a_kind", null, null, "kind")]
    [InlineData(null, null, "not-a-timestamp", null, "inForceAt")]
    [InlineData(null, null, null, 0, "maxResults")]
    public async Task List_compliance_zones_refuses_invalid_arguments(
        string? bbox,
        string? kind,
        string? inForceAt,
        int? maxResults,
        string expectedParameter)
    {
        var tool = new ListComplianceZonesTool(new FakeComplianceHost());

        var error = Assert.IsType<InvalidArgument>(Error(await tool.InvokeAsync(bbox, kind, inForceAt, maxResults, TestContext.Current.CancellationToken)));

        Assert.Equal(expectedParameter, error.Parameter);
    }

    [Fact]
    public async Task Set_compliance_rules_updates_requested_fields_and_preserves_omitted_fields()
    {
        var host = new FakeComplianceHost();
        var tool = new SetComplianceRulesTool(host);
        var ct = TestContext.Current.CancellationToken;

        var updated = Value(await tool.InvokeAsync(
            new SetComplianceRulesRequest
            {
                TssObliqueCrossing = false,
                EntryRestricted = true,
                SpeedLimitMarginKnots = 1.25,
                DefaultMpaSpeedLimitKnots = 10.0,
                AlertCautionWarnings = false,
                ExemptServiceCraft = false,
            },
            ct));

        Assert.True(updated.Enabled);
        Assert.True(updated.TssWrongWay);
        Assert.False(updated.TssObliqueCrossing);
        Assert.True(updated.SeparationZone);
        Assert.True(updated.EntryRestricted);
        Assert.Equal(1.25, updated.SpeedLimitMarginKnots, 3);
        Assert.Equal(10.0, updated.DefaultMpaSpeedLimitKnots!.Value, 3);
        Assert.False(updated.AlertCautionWarnings);
        Assert.False(updated.ExemptServiceCraft);

        var cleared = Value(await tool.InvokeAsync(
            new SetComplianceRulesRequest
            {
                Enabled = false,
                ClearDefaultMpaSpeedLimit = true,
            },
            ct));

        Assert.False(cleared.Enabled);
        Assert.Null(cleared.DefaultMpaSpeedLimitKnots);
        Assert.True(cleared.EntryRestricted);
        Assert.Equal(1.25, cleared.SpeedLimitMarginKnots, 3);
    }

    [Fact]
    public async Task Set_compliance_rules_refuses_invalid_speed_values()
    {
        var tool = new SetComplianceRulesTool(new FakeComplianceHost());
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal("speedLimitMarginKnots", Assert.IsType<InvalidArgument>(Error(await tool.InvokeAsync(new SetComplianceRulesRequest { SpeedLimitMarginKnots = -1 }, ct))).Parameter);
        Assert.Equal("defaultMpaSpeedLimitKnots", Assert.IsType<InvalidArgument>(Error(await tool.InvokeAsync(new SetComplianceRulesRequest { DefaultMpaSpeedLimitKnots = double.NaN }, ct))).Parameter);
        Assert.Equal("clearDefaultMpaSpeedLimit", Assert.IsType<InvalidArgument>(Error(await tool.InvokeAsync(new SetComplianceRulesRequest { DefaultMpaSpeedLimitKnots = 8, ClearDefaultMpaSpeedLimit = true }, ct))).Parameter);
    }

    private static T Value<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error.Message : "no value");
        return value;
    }

    private static ToolError Error<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetError(out var error));
        return error;
    }

    private sealed class FakeComplianceHost : IComplianceHost
    {
        private readonly ComplianceZoneSet _zones;
        private readonly IReadOnlyList<ComplianceViolation> _violations;
        private bool _enabled = true;
        private ComplianceOptions _options = ComplianceOptions.Default;

        public FakeComplianceHost()
        {
            var area = new WatchArea("area-1", "Dover", [new GeoPosition(51.0, 1.0), new GeoPosition(51.0, 1.6), new GeoPosition(51.3, 1.6), new GeoPosition(51.3, 1.0)])
            {
                Sectors = [new WatchSector("sector-1", "West", [new GeoPosition(51.0, 1.0), new GeoPosition(51.0, 1.3), new GeoPosition(51.3, 1.3), new GeoPosition(51.3, 1.0)])],
            };
            var location = new WatchLocation(area, area.Sectors[0]);

            _zones = new ComplianceZoneSet(
            [
                new ComplianceZone("enc-1/10", ComplianceZoneKind.TssLane, [Box(51.0, 1.2, 51.1, 1.3)])
                {
                    SourceProduct = "S-101",
                    Source = new WatchFeatureLink("enc-1", "10", "TrafficSeparationSchemeLanePart"),
                    Name = "NE Lane",
                    Orientation = Angle.FromDegrees(45),
                    TrafficFlow = TrafficFlow.OneWay,
                },
                new ComplianceZone("enc-1/20", ComplianceZoneKind.SpeedZone, [Box(47.5, -122.5, 47.6, -122.3)])
                {
                    SourceProduct = "S-101",
                    Name = "Harbour 10 kt",
                    SpeedLimits = [new ComplianceSpeedLimit(Speed.FromKnots(10))],
                    Restrictions = [27],
                },
                new ComplianceZone("s122-1/1", ComplianceZoneKind.MarineProtectedArea, [Box(48.0, -123.5, 48.2, -123.2)])
                {
                    SourceProduct = "S-122",
                    Name = "Summer Whale Sanctuary",
                    PeriodicDateRanges = [new S100DateRange("--06-01", "--08-31")],
                    Restrictions = [27],
                },
                new ComplianceZone("s124-1/1", ComplianceZoneKind.NavigationalWarning, [Box(51.05, 1.25, 51.12, 1.40)])
                {
                    SourceProduct = "S-124",
                    Name = "Exclusion Zone",
                    IsClosureWarning = true,
                    NavwarnTypeCode = 111,
                    WarningLabel = "NAVAREA I 217/26",
                    Summary = "Live exercise exclusion zone.",
                },
            ]);

            var v1 = TargetId.ForMmsi(235000001);
            var v2 = TargetId.ForMmsi(235000002);
            var v3 = TargetId.ForMmsi(235000003);
            _violations =
            [
                new ComplianceViolation
                {
                    ViolationKey = new ComplianceViolationKey(v1, "enc-1/10", ComplianceRuleKind.TssWrongWay),
                    VesselId = v1,
                    VesselName = "ALPHA",
                    ZoneId = "enc-1/10",
                    ZoneName = "NE Lane",
                    ZoneKind = ComplianceZoneKind.TssLane,
                    Rule = ComplianceRuleKind.TssWrongWay,
                    Severity = ComplianceSeverity.Critical,
                    Position = new GeoPosition(51.05, 1.25),
                    EnteredAt = Now.AddMinutes(-2),
                    RaisedAt = Now.AddMinutes(-1),
                    UpdatedAt = Now,
                    ObservedCourse = Angle.FromDegrees(185),
                    ExpectedOrientation = Angle.FromDegrees(5),
                    CourseDeviation = Angle.FromDegrees(180),
                    Summary = "Proceeding against traffic in NE Lane",
                    Location = location,
                    FleetIds = ["fleet-1"],
                },
                new ComplianceViolation
                {
                    ViolationKey = new ComplianceViolationKey(v2, "enc-1/20", ComplianceRuleKind.SpeedLimit),
                    VesselId = v2,
                    VesselName = "BRAVO",
                    ZoneId = "enc-1/20",
                    ZoneName = "Harbour 10 kt",
                    ZoneKind = ComplianceZoneKind.SpeedZone,
                    Rule = ComplianceRuleKind.SpeedLimit,
                    Severity = ComplianceSeverity.Warning,
                    Position = new GeoPosition(47.55, -122.4),
                    EnteredAt = Now.AddMinutes(-3),
                    RaisedAt = Now.AddMinutes(-2),
                    UpdatedAt = Now,
                    ObservedSpeed = Speed.FromKnots(14.2),
                    SpeedLimit = Speed.FromKnots(10),
                    Summary = "Exceeding speed limit in Harbour 10 kt",
                    FleetIds = ["fleet-2"],
                },
                new ComplianceViolation
                {
                    ViolationKey = new ComplianceViolationKey(v3, "s124-1/1", ComplianceRuleKind.NavigationalWarning),
                    VesselId = v3,
                    ZoneId = "s124-1/1",
                    ZoneName = "Exclusion Zone",
                    ZoneKind = ComplianceZoneKind.NavigationalWarning,
                    Rule = ComplianceRuleKind.NavigationalWarning,
                    Severity = ComplianceSeverity.Caution,
                    Position = new GeoPosition(51.08, 1.3),
                    EnteredAt = Now.AddMinutes(-1),
                    RaisedAt = Now,
                    UpdatedAt = Now,
                    Summary = "Operating inside NAVAREA I 217/26",
                    Location = location,
                },
            ];
        }

        public Task<ComplianceHostSnapshot> ReadAsync(CancellationToken ct = default) => Task.FromResult(new ComplianceHostSnapshot
        {
            Time = Now,
            Enabled = _enabled,
            Options = _options,
            Violations = _enabled ? _violations : [],
            VesselNames = new Dictionary<TargetId, string> { [TargetId.ForMmsi(235000003)] = "CHARLIE" },
        });

        public Task<ComplianceZoneSet> GetZonesAsync(BoundingBox? extent = null, DateTimeOffset? at = null, CancellationToken ct = default) =>
            Task.FromResult(extent is null ? _zones : new ComplianceZoneSet(_zones.Near(extent)));

        public Task<ComplianceRuleConfig> SetRulesAsync(bool enabled, ComplianceOptions options, CancellationToken ct = default)
        {
            _enabled = enabled;
            _options = options;
            return Task.FromResult(new ComplianceRuleConfig(_enabled, _options));
        }

        private static SurfacePart Box(double south, double west, double north, double east) =>
            new([new(south, west), new(south, east), new(north, east), new(north, west)], []);
    }
}
