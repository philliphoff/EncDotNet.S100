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
}
