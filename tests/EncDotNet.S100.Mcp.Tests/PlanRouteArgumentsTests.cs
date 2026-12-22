using System.Text.Json;
using EncDotNet.S100.Mcp.Tools;

namespace EncDotNet.S100.Mcp.Tests;

/// <summary><c>plan_route</c> reads its arguments by <see cref="PlanRouteRequest"/>'s own names (#1560).</summary>
public class PlanRouteArgumentsTests
{
    [Fact]
    public void Points_may_be_objects_or_lat_lon_pairs()
    {
        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new { latitude = 48.5, longitude = -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["via"] = JsonSerializer.SerializeToElement(new object[] { new[] { 48.52, -122.8 }, new { latitude = 48.53, longitude = -122.9 } }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.1, safetyContourMeters = 1.5 }),
            ["prefer"] = JsonSerializer.SerializeToElement(new[] { "fairways" }),
            ["check"] = JsonSerializer.SerializeToElement(false),
        });

        Assert.Equal(48.5, request.From.Latitude);
        Assert.Equal(-123.01, request.To.Longitude);
        Assert.Equal([48.52, 48.53], request.Via!.Select(v => v.Latitude));
        Assert.Equal(1.5, request.Vessel!.SafetyContourMeters);
        Assert.Equal(["fairways"], request.Prefer);
        Assert.False(request.Check);
    }

    [Fact]
    public void Points_and_groups_may_be_json_text()
    {
        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement("[48.5, -122.6]"),
            ["to"] = JsonSerializer.SerializeToElement("""{"latitude":48.54,"longitude":-123.01}"""),
            ["vessel"] = JsonSerializer.SerializeToElement("""{"draftMeters":2}"""),
            ["routeName"] = JsonSerializer.SerializeToElement("[day 1]"),
        });

        Assert.Equal(-122.6, request.From.Longitude);
        Assert.Equal(48.54, request.To.Latitude);
        Assert.Equal(2, request.Vessel!.DraftMeters);
        Assert.Equal("[day 1]", request.RouteName);
        Assert.True(request.Check);
        Assert.False(request.UseWaterLevel);
        Assert.Equal(1, request.Alternatives);
    }

    [Fact]
    public void UseWaterLevel_binds_and_appears_in_input_schema()
    {
        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.5 }),
            ["useWaterLevel"] = JsonSerializer.SerializeToElement(true),
        });

        Assert.True(request.UseWaterLevel);
        var schema = S100McpServerToolFactory.PlanRouteInputSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("useWaterLevel", out _));
    }

    [Fact]
    public void Alternatives_argument_binds_and_is_in_schema_and_json_context()
    {
        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 2 }),
            ["alternatives"] = JsonSerializer.SerializeToElement(3),
        });

        Assert.Equal(3, request.Alternatives);

        var schema = S100McpServerToolFactory.PlanRouteInputSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("alternatives", out _));

        var withoutAlts = new PlanRouteResult(1.2, 2, 1.1, [], [], [], "{\"vertices\":[]}", null, null, "Not for navigation.");
        var jsonWithout = JsonSerializer.Serialize(withoutAlts, McpJson.Options);
        Assert.DoesNotContain("\"alternatives\"", jsonWithout, StringComparison.Ordinal);

        var withAlts = withoutAlts with
        {
            Alternatives =
            [
                new PlanRouteAlternative(2, 1.5, 0.3, [], [], "{\"vertices\":[]}", null),
            ],
        };
        var jsonWith = JsonSerializer.Serialize(withAlts, McpJson.Options);
        using var doc = JsonDocument.Parse(jsonWith);
        var alt = Assert.Single(doc.RootElement.GetProperty("alternatives").EnumerateArray());
        Assert.Equal(2, alt.GetProperty("rank").GetInt32());
        Assert.Equal(1.5, alt.GetProperty("distanceNm").GetDouble());
        Assert.Equal(0.3, alt.GetProperty("deltaDistanceNm").GetDouble());
    }

    [Fact]
    public void From_and_to_are_required()
    {
        Assert.Throws<ArgumentException>(() => S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
        }));

        var schema = S100McpServerToolFactory.PlanRouteInputSchema;
        Assert.Equal(["from", "to", "vessel"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.True(schema.GetProperty("properties").TryGetProperty("via", out _));
        Assert.True(schema.GetProperty("properties").TryGetProperty("avoid", out _));
        Assert.True(schema.GetProperty("properties").TryGetProperty("limits", out _));
        Assert.True(schema.GetProperty("properties").TryGetProperty("alternatives", out _));
    }

    [Fact]
    public void Avoid_and_area_kinds_off_are_read()
    {
        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.5 }),
            ["avoid"] = JsonSerializer.SerializeToElement(new[] { "warnings", "caution_areas" }),
            ["limits"] = JsonSerializer.SerializeToElement(new { areaKindsOff = new[] { "traffic_separation_zone" } }),
        });

        Assert.Equal(["warnings", "caution_areas"], request.Avoid);
        Assert.Equal(["traffic_separation_zone"], request.Limits!.AreaKindsOff);
    }

    [Fact]
    public void Avoid_zones_accept_lat_lon_pairs_and_objects_and_appear_in_schema()
    {
        var schema = S100McpServerToolFactory.PlanRouteInputSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("avoidZones", out _));

        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.5 }),
            ["avoidZones"] = JsonSerializer.SerializeToElement(new object[]
            {
                new
                {
                    vertices = new[] { new[] { 48.51, -122.8 }, new[] { 48.51, -122.7 }, new[] { 48.52, -122.75 } },
                    mode = "hard",
                },
                new
                {
                    center = new[] { 48.52, -122.9 },
                    radiusMeters = 400.0,
                    mode = "soft",
                },
                new
                {
                    center = new { latitude = 48.53, longitude = -122.95 },
                    radiusMeters = 250.0,
                },
            }),
        });

        Assert.NotNull(request.AvoidZones);
        Assert.Equal(3, request.AvoidZones!.Count);
        Assert.Equal(3, request.AvoidZones[0].Vertices!.Count);
        Assert.Equal(48.51, request.AvoidZones[0].Vertices![0].Latitude);
        Assert.Equal(-122.8, request.AvoidZones[0].Vertices![0].Longitude);
        Assert.Equal("hard", request.AvoidZones[0].Mode);
        Assert.Equal(48.52, request.AvoidZones[1].Center!.Latitude);
        Assert.Equal(-122.9, request.AvoidZones[1].Center!.Longitude);
        Assert.Equal(400.0, request.AvoidZones[1].RadiusMeters);
        Assert.Equal("soft", request.AvoidZones[1].Mode);
        Assert.Equal(48.53, request.AvoidZones[2].Center!.Latitude);
        Assert.Equal(250.0, request.AvoidZones[2].RadiusMeters);
        Assert.Null(request.AvoidZones[2].Mode);
    }

    [Fact]
    public void No_route_planned_with_blockage_serializes_with_mcp_json()
    {
        var error = new NoRoutePlanned(
            "no_navigable_way",
            null,
            0,
            "Blocked by shoal bar",
            new PlanRouteBlockage(
                "shoal_bar",
                new EncDotNet.S100.Datasets.Pipelines.Geometry.GeoPoint(48.52, -122.8),
                new EncDotNet.S100.Datasets.Pipelines.Geometry.GeoPoint(48.51, -122.8),
                new EncDotNet.S100.Datasets.Pipelines.Geometry.GeoPoint(48.53, -122.8),
                ControllingDepthMeters: 1.6));

        var json = McpJson.SerializeByRuntimeType(error, McpJson.Options);
        using var doc = JsonDocument.Parse(json);
        var blockage = doc.RootElement.GetProperty("blockage");
        Assert.Equal("shoal_bar", blockage.GetProperty("kind").GetString());
        Assert.Equal(1.6, blockage.GetProperty("controllingDepthMeters").GetDouble());
        Assert.Equal(48.52, blockage.GetProperty("location").GetProperty("latitude").GetDouble());
    }

    [Fact]
    public void Window_argument_binds_appears_in_schema_and_summary_round_trips_via_mcp_json()
    {
        var from = new DateTimeOffset(2026, 7, 1, 6, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var arriveBy = new DateTimeOffset(2026, 7, 1, 15, 0, 0, TimeSpan.Zero);

        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.5, speedKnots = 6.0 }),
            ["window"] = JsonSerializer.SerializeToElement(new
            {
                from,
                to,
                stepMinutes = 15,
                constraints = new
                {
                    applyCurrents = true,
                    gates = new[]
                    {
                        new { name = "Deception Pass", latitude = 48.4065, longitude = -122.644, station = "Deception Pass", slackWithinMinutes = 15.0 },
                    },
                    legLimits = new[] { new { leg = 0, maxOpposingKnots = 2.0 } },
                    arriveBy,
                    arrivalTide = new { minMeters = 1.0, maxMeters = 3.0 },
                },
            }),
        });

        Assert.NotNull(request.Window);
        Assert.Equal(from, request.Window!.From);
        Assert.Equal(to, request.Window.To);
        Assert.Equal(15, request.Window.StepMinutes);
        Assert.NotNull(request.Window.Constraints);
        Assert.True(request.Window.Constraints!.ApplyCurrents);
        var gate = Assert.Single(request.Window.Constraints.Gates!);
        Assert.Equal("Deception Pass", gate.Name);
        Assert.Equal(48.4065, gate.Latitude);
        Assert.Equal(-122.644, gate.Longitude);
        Assert.Equal(15.0, gate.SlackWithinMinutes);
        var legLimit = Assert.Single(request.Window.Constraints.LegLimits!);
        Assert.Equal(0, legLimit.Leg);
        Assert.Equal(2.0, legLimit.MaxOpposingKnots);
        Assert.Equal(arriveBy, request.Window.Constraints.ArriveBy);
        Assert.Equal(1.0, request.Window.Constraints.ArrivalTide!.MinMeters);
        Assert.Equal(3.0, request.Window.Constraints.ArrivalTide.MaxMeters);

        // Empty JSON text "{}" binds to default DepartureWindowArguments.
        var emptyWindowRequest = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.5 }),
            ["window"] = JsonSerializer.SerializeToElement("{}"),
        });
        Assert.NotNull(emptyWindowRequest.Window);
        Assert.Null(emptyWindowRequest.Window!.From);
        Assert.Null(emptyWindowRequest.Window.To);
        Assert.Equal(5, emptyWindowRequest.Window.StepMinutes);

        // Input schema exposes window and its nested properties.
        var schema = S100McpServerToolFactory.PlanRouteInputSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("window", out var windowSchema));
        var windowProps = windowSchema.GetProperty("properties");
        Assert.True(windowProps.TryGetProperty("from", out _));
        Assert.True(windowProps.TryGetProperty("to", out _));
        Assert.True(windowProps.TryGetProperty("stepMinutes", out _));
        Assert.True(windowProps.TryGetProperty("constraints", out _));

        // PlanRouteCheck omits "window" when null.
        var checkWithoutWindow = new PlanRouteCheck("clear", "No findings for your settings", 0, 0, 0, 0, [], []);
        var resultWithoutWindow = new PlanRouteResult(1.2, 2, 1.1, [], [], [], "{\"vertices\":[]}", checkWithoutWindow, null, "Not for navigation.");
        var jsonWithout = JsonSerializer.Serialize(resultWithoutWindow, McpJson.Options);
        Assert.DoesNotContain("\"window\"", jsonWithout, StringComparison.Ordinal);

        // PlanRouteWindowSummary round-trips cleanly via McpJson.Options.
        var summary = new PlanRouteWindowSummary(
            From: from,
            To: to,
            StepMinutes: 15,
            ClearanceWindows: [new CheckRouteWindowRange(from.AddHours(1), from.AddHours(4))],
            NearestClearDeparture: from.AddHours(1),
            ClearanceConfidence: ["charted_depth_from_s101"],
            TimingWindows: [new CheckRouteTimingWindow(from.AddHours(2), from.AddHours(5), from.AddHours(2.5), 42.5)],
            CurrentsApplied: true,
            PlannedRunningMinutes: 48.0,
            WeatherWindows: [new CheckRouteWindowRange(from, from.AddHours(3.5))],
            CombinedWindows: [new CheckRouteWindowRange(from.AddHours(2), from.AddHours(3.5))],
            BestDeparture: from.AddHours(2.5));

        var resultWithWindow = resultWithoutWindow with { Check = checkWithoutWindow with { Window = summary } };
        var jsonWith = JsonSerializer.Serialize(resultWithWindow, McpJson.Options);
        var roundTripped = JsonSerializer.Deserialize<PlanRouteResult>(jsonWith, McpJson.Options);
        Assert.NotNull(roundTripped?.Check?.Window);
        var rtWindow = roundTripped!.Check!.Window!;
        Assert.Equal(summary.From, rtWindow.From);
        Assert.Equal(summary.To, rtWindow.To);
        Assert.Equal(summary.StepMinutes, rtWindow.StepMinutes);
        Assert.Equal(summary.ClearanceWindows, rtWindow.ClearanceWindows);
        Assert.Equal(summary.NearestClearDeparture, rtWindow.NearestClearDeparture);
        Assert.Equal(summary.ClearanceConfidence, rtWindow.ClearanceConfidence);
        Assert.Equal(summary.TimingWindows, rtWindow.TimingWindows);
        Assert.Equal(summary.CurrentsApplied, rtWindow.CurrentsApplied);
        Assert.Equal(summary.PlannedRunningMinutes, rtWindow.PlannedRunningMinutes);
        Assert.Equal(summary.WeatherWindows, rtWindow.WeatherWindows);
        Assert.Equal(summary.CombinedWindows, rtWindow.CombinedWindows);
        Assert.Equal(summary.BestDeparture, rtWindow.BestDeparture);
    }

    [Fact]
    public void Weather_argument_binds_and_appears_in_input_schema()
    {
        var schema = S100McpServerToolFactory.PlanRouteInputSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("weather", out _));

        var request = S100McpServerToolFactory.ReadPlanRouteRequest(new Dictionary<string, object?>
        {
            ["from"] = JsonSerializer.SerializeToElement(new[] { 48.5, -122.6 }),
            ["to"] = JsonSerializer.SerializeToElement(new[] { 48.54, -123.01 }),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 2.0, speedKnots = 8.0 }),
            ["weather"] = JsonSerializer.SerializeToElement(new
            {
                maxWindKnots = 25.0,
                maxWaveHeightMeters = 3.0,
                cyclones = new { checkAgainstKnots = 34, mustReviewInside = "50" },
            }),
        });

        Assert.NotNull(request.Weather);
        Assert.Equal(25.0, request.Weather!.MaxWindKnots);
        Assert.Equal(3.0, request.Weather.MaxWaveHeightMeters);
        Assert.Equal(34, request.Weather.Cyclones!.CheckAgainstKnots);
        Assert.Equal("50", request.Weather.Cyclones.MustReviewInside);
    }
}
