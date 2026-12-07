using System.Text.Json;
using EncDotNet.S100.Mcp.Tools;

namespace EncDotNet.S100.Mcp.Tests;

/// <summary><c>repair_route</c> registration, schema, argument binding and JSON serialization (#1984).</summary>
public class RepairRouteArgumentsTests
{
    [Fact]
    public void Repair_route_is_registered_in_routes_toolset_with_input_schema()
    {
        var tools = S100McpTools.Create(McpTestHelpers.NewCatalog());
        var tool = Assert.Single(tools, t => t.ProtocolTool.Name == RepairRouteTool.Name);
        Assert.Equal(McpToolsets.Routes, McpToolsets.Of(tool));

        var schema = S100McpServerToolFactory.RepairRouteInputSchema;
        Assert.False(schema.TryGetProperty("required", out _));
        var props = schema.GetProperty("properties");
        Assert.True(props.TryGetProperty("routeId", out _));
        Assert.True(props.TryGetProperty("polyline", out var polylineProp));
        Assert.Equal("string", polylineProp.GetProperty("type").GetString());
        Assert.True(props.TryGetProperty("vessel", out _));
        Assert.True(props.TryGetProperty("clearanceMeters", out _));
        Assert.True(props.TryGetProperty("prefer", out _));
        Assert.True(props.TryGetProperty("avoid", out _));
        Assert.True(props.TryGetProperty("avoidZones", out _));
        Assert.True(props.TryGetProperty("check", out _));
        Assert.True(props.TryGetProperty("routeName", out _));
        Assert.True(props.TryGetProperty("departure", out _));
        Assert.True(props.TryGetProperty("limits", out _));
        Assert.True(props.TryGetProperty("useWaterLevel", out _));
    }

    [Fact]
    public void Polyline_and_avoid_zones_bind_lat_lon_pairs_and_objects()
    {
        var request = S100McpServerToolFactory.ReadRepairRouteRequest(new Dictionary<string, object?>
        {
            ["polyline"] = JsonSerializer.SerializeToElement("""{"vertices":[[48.5,-122.6],[48.52,-122.8],[48.54,-123.01]]}"""),
            ["vessel"] = JsonSerializer.SerializeToElement(new { draftMeters = 1.8, safetyContourMeters = 2.0 }),
            ["prefer"] = JsonSerializer.SerializeToElement(new[] { "fairways" }),
            ["avoid"] = JsonSerializer.SerializeToElement(new[] { "warnings", "caution_areas" }),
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
                    radiusMeters = 300.0,
                    mode = "soft",
                },
            }),
            ["check"] = JsonSerializer.SerializeToElement(false),
            ["useWaterLevel"] = JsonSerializer.SerializeToElement(true),
        });

        Assert.NotNull(request.Polyline);
        Assert.Equal(3, request.Polyline!.Vertices.Count);
        Assert.Equal(48.5, request.Polyline.Vertices[0].Latitude);
        Assert.Equal(-123.01, request.Polyline.Vertices[2].Longitude);
        Assert.Equal(1.8, request.Vessel!.DraftMeters);
        Assert.Equal(["fairways"], request.Prefer);
        Assert.Equal(["warnings", "caution_areas"], request.Avoid);
        Assert.Equal(2, request.AvoidZones!.Count);
        Assert.Equal(48.51, request.AvoidZones[0].Vertices![0].Latitude);
        Assert.Equal(-122.8, request.AvoidZones[0].Vertices![0].Longitude);
        Assert.Equal(48.52, request.AvoidZones[1].Center!.Latitude);
        Assert.Equal(-122.9, request.AvoidZones[1].Center!.Longitude);
        Assert.Equal(300.0, request.AvoidZones[1].RadiusMeters);
        Assert.False(request.Check);
        Assert.True(request.UseWaterLevel);
    }

    [Fact]
    public void Polyline_also_accepts_object_array_and_routeId_defaults()
    {
        var fromObject = S100McpServerToolFactory.ReadRepairRouteRequest(new Dictionary<string, object?>
        {
            ["polyline"] = JsonSerializer.SerializeToElement(new
            {
                vertices = new object[]
                {
                    new { latitude = 48.5, longitude = -122.6 },
                    new[] { 48.54, -123.01 },
                },
            }),
        });
        Assert.NotNull(fromObject.Polyline);
        Assert.Equal(2, fromObject.Polyline!.Vertices.Count);
        Assert.Equal(48.5, fromObject.Polyline.Vertices[0].Latitude);
        Assert.Equal(-123.01, fromObject.Polyline.Vertices[1].Longitude);
        Assert.True(fromObject.Check);
        Assert.False(fromObject.UseWaterLevel);

        var fromRouteId = S100McpServerToolFactory.ReadRepairRouteRequest(new Dictionary<string, object?>
        {
            ["routeId"] = JsonSerializer.SerializeToElement("[route-1]"),
            ["routeName"] = JsonSerializer.SerializeToElement("[repaired]"),
        });
        Assert.Null(fromRouteId.Polyline);
        Assert.Equal("[route-1]", fromRouteId.RouteId);
        Assert.Equal("[repaired]", fromRouteId.RouteName);
    }

    [Fact]
    public void Repair_route_result_serializes_with_mcp_json()
    {
        var result = new RepairRouteResult(
            Changed: true,
            DistanceNm: 2.45,
            DeltaDistanceNm: 0.15,
            InitialFindingCount: 1,
            RemainingFindingCount: 0,
            MinimumDepthMeters: 2.0,
            BerthDepthMeters: 1.5,
            Legs:
            [
                new RepairRouteLegResult(0, 1.0, 10.0, 0, 1, Changed: false, InitialFindings: 0, RemainingFindings: 0),
                new RepairRouteLegResult(1, 1.45, 14.5, 1, 3, Changed: true, InitialFindings: 1, RemainingFindings: 0),
            ],
            Waypoints:
            [
                new PlanRouteWaypoint(48.5, -122.6, "from"),
                new PlanRouteWaypoint(48.52, -122.7, null),
                new PlanRouteWaypoint(48.53, -122.8, null),
                new PlanRouteWaypoint(48.54, -122.9, "to"),
            ],
            Polyline: "{\"vertices\":[[48.5,-122.6],[48.52,-122.7],[48.53,-122.8],[48.54,-122.9]]}",
            Check: null,
            RouteId: "route-9",
            Caveat: "Not for navigation.");

        var json = McpJson.SerializeByRuntimeType(result, McpJson.Options);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("changed").GetBoolean());
        Assert.Equal(2.45, root.GetProperty("distanceNm").GetDouble());
        Assert.Equal(0.15, root.GetProperty("deltaDistanceNm").GetDouble());
        Assert.Equal(1, root.GetProperty("initialFindingCount").GetInt32());
        Assert.Equal(0, root.GetProperty("remainingFindingCount").GetInt32());
        Assert.Equal("route-9", root.GetProperty("routeId").GetString());
        Assert.Equal(2, root.GetProperty("legs").GetArrayLength());
        Assert.False(root.GetProperty("legs")[0].GetProperty("changed").GetBoolean());
        Assert.True(root.GetProperty("legs")[1].GetProperty("changed").GetBoolean());
        Assert.False(root.TryGetProperty("waterLevel", out _));
    }
}
