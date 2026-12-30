using System.Net;
using System.Text.Json;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Mcp.Watch;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Mcp.Tests;

/// <summary>The shore watch tools (#2051) over MCP: arguments in, JSON out.</summary>
public class WatchMcpToolsTests
{
    [Fact]
    public async Task Add_watch_area_reads_a_polygon_argument_and_returns_the_area()
    {
        var watch = new Watch();
        await using var server = await StartAsync(watch);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "add_watch_area",
            new Dictionary<string, object?>
            {
                ["polygon"] = new[] { new[] { 50.0, -1.0 }, new[] { 50.0, -0.9 }, new[] { 50.1, -0.9 } },
                ["name"] = "Approach",
                ["limits"] = "coastal",
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError, Text(result));
        using var json = JsonDocument.Parse(Text(result));
        var area = json.RootElement.GetProperty("area");
        Assert.True(json.RootElement.GetProperty("added").GetBoolean());
        Assert.Equal("Approach", area.GetProperty("name").GetString());
        Assert.Equal("coastal", area.GetProperty("limits").GetProperty("preset").GetString());
        Assert.Equal(3, watch.Areas.Single().Surfaces[0].ExteriorRing.Distinct().Count());
    }

    [Fact]
    public async Task Add_watch_area_refuses_a_polygon_that_is_not_a_list_of_positions()
    {
        await using var server = await StartAsync(new Watch());
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "add_watch_area",
            new Dictionary<string, object?> { ["polygon"] = new[] { "north", "south", "east" } },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("invalid_argument", Text(result), StringComparison.Ordinal);
        Assert.Contains("polygon", Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_reports_and_answer_report_round_trip()
    {
        var watch = new Watch();
        await using var server = await StartAsync(watch);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);
        var ct = TestContext.Current.CancellationToken;

        var listed = await client.CallToolAsync("list_reports", new Dictionary<string, object?> { ["state"] = "open" }, cancellationToken: ct);
        var answered = await client.CallToolAsync("answer_report", new Dictionary<string, object?> { ["id"] = "report-1", ["answer"] = "reported" }, cancellationToken: ct);
        var missing = await client.CallToolAsync("answer_report", new Dictionary<string, object?> { ["id"] = "report-9", ["answer"] = "reported" }, cancellationToken: ct);

        Assert.False(listed.IsError, Text(listed));
        using (var json = JsonDocument.Parse(Text(listed)))
        {
            var report = Assert.Single(json.RootElement.GetProperty("reports").EnumerateArray());
            Assert.Equal("overdue", report.GetProperty("state").GetString());
            Assert.Equal(235000001u, report.GetProperty("vessel").GetProperty("mmsi").GetUInt32());
            Assert.Equal(1, json.RootElement.GetProperty("overdueInMySectors").GetInt32());
        }

        Assert.False(answered.IsError, Text(answered));
        Assert.Contains("\"state\":\"reported\"", Text(answered), StringComparison.Ordinal);
        Assert.True(missing.IsError);
        Assert.Contains("report_not_found", Text(missing), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tag_vessel_takes_a_list_of_tags()
    {
        await using var server = await StartAsync(new Watch());
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "tag_vessel",
            new Dictionary<string, object?> { ["mmsi"] = 235000001, ["tags"] = new[] { "Watch" }, ["note"] = "Check cargo" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError, Text(result));
        using var json = JsonDocument.Parse(Text(result));
        Assert.Equal("watch", Assert.Single(json.RootElement.GetProperty("tags").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal("end_of_shift", json.RootElement.GetProperty("expiry").GetString());
    }

    [Fact]
    public async Task Compliance_tools_round_trip_zones_violations_and_rules_over_mcp()
    {
        var watch = new Watch();
        await using var server = await StartAsync(watch);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);
        var ct = TestContext.Current.CancellationToken;

        var zones = await client.CallToolAsync(
            "list_compliance_zones",
            new Dictionary<string, object?> { ["kind"] = "tss_lane" },
            cancellationToken: ct);
        Assert.False(zones.IsError, Text(zones));
        using (var doc = JsonDocument.Parse(Text(zones)))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
            var zone = Assert.Single(doc.RootElement.GetProperty("zones").EnumerateArray());
            Assert.Equal("enc-1/1", zone.GetProperty("id").GetString());
            Assert.Equal("tss_lane", zone.GetProperty("kind").GetString());
            Assert.Equal(45.0, zone.GetProperty("orientationDegrees").GetDouble(), 3);
        }

        var violations = await client.CallToolAsync(
            "get_compliance_violations",
            new Dictionary<string, object?> { ["minSeverity"] = "critical" },
            cancellationToken: ct);
        Assert.False(violations.IsError, Text(violations));
        using (var doc = JsonDocument.Parse(Text(violations)))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
            var item = Assert.Single(doc.RootElement.GetProperty("violations").EnumerateArray());
            Assert.Equal("tss_wrong_way", item.GetProperty("rule").GetString());
            Assert.Equal("critical", item.GetProperty("severity").GetString());
        }

        var updated = await client.CallToolAsync(
            "set_compliance_rules",
            new Dictionary<string, object?>
            {
                ["entryRestricted"] = true,
                ["speedLimitMarginKnots"] = 1.5,
                ["defaultMpaSpeedLimitKnots"] = 10.0,
            },
            cancellationToken: ct);
        Assert.False(updated.IsError, Text(updated));
        using (var doc = JsonDocument.Parse(Text(updated)))
        {
            Assert.True(doc.RootElement.GetProperty("enabled").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("entryRestricted").GetBoolean());
            Assert.Equal(1.5, doc.RootElement.GetProperty("speedLimitMarginKnots").GetDouble(), 3);
            Assert.Equal(10.0, doc.RootElement.GetProperty("defaultMpaSpeedLimitKnots").GetDouble(), 3);
        }
    }

    private static async Task<S100McpServer> StartAsync(Watch watch)
    {
        var server = new S100McpServer(McpTestHelpers.NewCatalog(), new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = WatchMcpTools.Create(watch, watch, watch),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        return server;
    }

    private static string Text(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().Select(t => t.Text).FirstOrDefault() ?? "";

    /// <summary>A watch with one area, one overdue report, and one compliance zone/violation; tags kept in memory.</summary>
    private sealed class Watch : IShoreWatch, IVesselTagging, IComplianceHost
    {
        private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        private readonly List<ReportItem> _reports;
        private readonly ComplianceZoneSet _zones;
        private readonly IReadOnlyList<ComplianceViolation> _violations;
        private VesselTagEntryInfo? _entry;
        private bool _complianceEnabled = true;
        private ComplianceOptions _complianceOptions = ComplianceOptions.Default;

        public Watch()
        {
            var area = new WatchArea("area-1", "Harbour", [new GeoPosition(50, -1), new GeoPosition(50, -0.9), new GeoPosition(50.1, -0.9)])
            {
                ReportingLines = [new ReportingLine("line-1", "Line", [new GeoPosition(50.02, -1), new GeoPosition(50.02, -0.9)])],
            };
            _reports =
            [
                new ReportItem
                {
                    Id = "report-1",
                    Vessel = new ReportingVessel(TargetId.ForMmsi(235000001)) { Name = "ALPHA" },
                    Area = area,
                    Line = area.ReportingLines[0],
                    CrossedAt = Now.AddMinutes(-10),
                    Position = new GeoPosition(50.02, -0.95),
                    Course = Angle.FromDegrees(0),
                    From = LineSide.Left,
                    State = ReportItemState.Overdue,
                },
            ];
            Areas = [area];
            _zones = new ComplianceZoneSet(
            [
                new ComplianceZone("enc-1/1", ComplianceZoneKind.TssLane, [new SurfacePart([new(50.0, -1.0), new(50.0, -0.9), new(50.1, -0.9), new(50.1, -1.0)], [])])
                {
                    SourceProduct = "S-101",
                    Name = "Approach Lane",
                    Orientation = Angle.FromDegrees(45),
                },
            ]);
            var vesselId = TargetId.ForMmsi(235000001);
            _violations =
            [
                new ComplianceViolation
                {
                    ViolationKey = new ComplianceViolationKey(vesselId, "enc-1/1", ComplianceRuleKind.TssWrongWay),
                    VesselId = vesselId,
                    VesselName = "ALPHA",
                    ZoneId = "enc-1/1",
                    ZoneName = "Approach Lane",
                    ZoneKind = ComplianceZoneKind.TssLane,
                    Rule = ComplianceRuleKind.TssWrongWay,
                    Severity = ComplianceSeverity.Critical,
                    Position = new GeoPosition(50.05, -0.95),
                    EnteredAt = Now.AddMinutes(-2),
                    RaisedAt = Now.AddMinutes(-1),
                    UpdatedAt = Now,
                    ObservedCourse = Angle.FromDegrees(225),
                    ExpectedOrientation = Angle.FromDegrees(45),
                    CourseDeviation = Angle.FromDegrees(180),
                    Summary = "Proceeding against traffic in Approach Lane",
                },
            ];
        }

        public List<WatchArea> Areas { get; }

        public IReadOnlyList<VesselTagInfo> Tags { get; } = [new("watch", "Watch", false)];

        public ShoreWatchSnapshot Read() => new()
        {
            Time = Now,
            IsWatching = true,
            Areas = new WatchAreaSet(Areas),
            Reports = [.. _reports],
        };

        public Task<WatchAreaMade> WatchFeatureAsync(string? datasetId, string featureId, string? featureType, WatchLimitsPreset? limits, CancellationToken ct = default) =>
            Task.FromResult(new WatchAreaMade(null));

        public Task<WatchAreaMade> AddAreaAsync(string? name, IReadOnlyList<GeoPosition> ring, WatchLimitsPreset? limits, CancellationToken ct = default)
        {
            Areas.Clear();
            var area = new WatchArea("area-2", name ?? "Watch area 1", ring) { Limits = WatchLimits.FromPreset(limits ?? WatchLimitsPreset.Standard) };
            Areas.Add(area);
            return Task.FromResult(new WatchAreaMade(area));
        }

        public Task<ReportItem?> AnswerReportAsync(string itemId, ReportAnswer answer, CancellationToken ct = default)
        {
            var index = _reports.FindIndex(r => r.Id == itemId);
            if (index < 0)
                return Task.FromResult<ReportItem?>(null);
            _reports[index] = _reports[index] with { State = ReportItemState.Reported, AnsweredAt = Now };
            return Task.FromResult<ReportItem?>(_reports[index]);
        }

        public VesselTagEntryInfo? Find(uint mmsi) => _entry?.Mmsi == mmsi ? _entry : null;

        public Task<VesselTagEntryInfo?> SetAsync(uint mmsi, VesselTagChange change, CancellationToken ct = default)
        {
            _entry = new VesselTagEntryInfo(mmsi, [.. Tags.Where(t => change.TagIds.Contains(t.Id))], change.Note, change.Expiry, null);
            return Task.FromResult<VesselTagEntryInfo?>(_entry);
        }

        Task<ComplianceHostSnapshot> IComplianceHost.ReadAsync(CancellationToken ct) => Task.FromResult(new ComplianceHostSnapshot
        {
            Time = Now,
            Enabled = _complianceEnabled,
            Options = _complianceOptions,
            Violations = _complianceEnabled ? _violations : [],
        });

        public Task<ComplianceZoneSet> GetZonesAsync(BoundingBox? extent = null, DateTimeOffset? at = null, CancellationToken ct = default) =>
            Task.FromResult(extent is null ? _zones : new ComplianceZoneSet(_zones.Near(extent)));

        public Task<ComplianceRuleConfig> SetRulesAsync(bool enabled, ComplianceOptions options, CancellationToken ct = default)
        {
            _complianceEnabled = enabled;
            _complianceOptions = options;
            return Task.FromResult(new ComplianceRuleConfig(_complianceEnabled, _complianceOptions));
        }
    }
}
