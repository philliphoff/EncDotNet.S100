using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Features;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Mcp.Tests;

public class S100McpServerRoundTripTests
{
    [Fact]
    public async Task ListTools_returns_seven_tools_with_schemas()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var names = tools.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(
            new[]
            {
                "check_route",
                "describe_feature",
                "describe_feature_type",
                "get_navigability_grid",
                "identify_features",
                "list_datasets",
                "list_specs",
                "list_time_steps",
                "nearest_features",
                "plan_route",
                "query_features",
                "repair_route",
                "sample",
                "sample_cross_section",
                "search_features",
            },
            names);
        foreach (var tool in tools)
        {
            // ProtocolTool exposes the JSON schema; ensure it is non-empty.
            var schema = tool.ProtocolTool.InputSchema;
            Assert.True(schema.ValueKind == JsonValueKind.Object && schema.GetRawText().Length > 2,
                $"Tool {tool.Name} has no input schema.");
        }
    }

    [Fact]
    public async Task ListDatasets_round_trip_returns_summaries()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1"),
            LoadedDatasetFactory.S124("synth-warn-1"));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("list_datasets", new Dictionary<string, object?>
        {
            ["page"] = 0,
            ["pageSize"] = 50,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"list_datasets returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var datasets = payload["datasets"]!.AsArray();
        Assert.Equal(2, datasets.Count);
        var ids = datasets
            .Select(d => d!["id"]!.GetValue<string>())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "synth-bathy-1", "synth-warn-1" }, ids);
    }

    [Fact]
    public async Task DescribeFeature_round_trip_returns_feature_payload()
    {
        var feature = S124Synth.Feature(
            id: "feat-1",
            featureType: "NavwarnPart",
            attributes: new Dictionary<string, string>
            {
                ["warningInformation"] = "Test warning text.",
            });
        var dataset = S124Synth.Dataset(feature);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-1", model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("describe_feature", new Dictionary<string, object?>
        {
            ["datasetId"] = "synth-warn-1",
            ["featureId"] = "feat-1",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"describe_feature returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.Equal("S-124", payload["spec"]!["name"]!.GetValue<string>());
        Assert.Equal("NavwarnPart", payload["featureTypeName"]!.GetValue<string>());
        Assert.NotNull(payload["attributes"]);
    }

    [Fact]
    public async Task SampleCoverage_round_trip_returns_depth()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1",
                bounds: LoadedDatasetFactory.Box(0, 0, 0.04, 0.04),
                source: S102Synth.Source(S102Synth.Dataset(depth: 17.5f, uncertainty: 0.5f))));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("sample", new Dictionary<string, object?>
        {
            ["spec"] = "S-102/2.1.0",
            ["latitude"] = 0.01,
            ["longitude"] = 0.01,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"sample returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var depth = payload["value"]!["depthMeters"]!.GetValue<double>();
        Assert.InRange(depth, 17.49, 17.51);
    }

    [Fact]
    public async Task SampleCoverage_time_out_of_range_round_trips_details_and_nearest_opt_in()
    {
        // S111Synth's default run has hourly steps 2024-01-01T00:00Z .. 02:00Z.
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S111("sfbofs", source: S111Synth.Source()));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var args = new Dictionary<string, object?>
        {
            ["spec"] = "S-111",
            ["latitude"] = 0.02,
            ["longitude"] = 0.02,
            ["time"] = "2024-01-03T22:00:00Z",
        };

        var strict = await client.CallToolAsync("sample", args, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(strict.IsError ?? false, "Expected time_out_of_range by default.");
        var error = ParseSingleJson(strict);
        Assert.Equal("time_out_of_range", error["code"]!.GetValue<string>());
        var details = error["details"]!;
        Assert.Equal("sfbofs", details["datasetId"]!.GetValue<string>());
        Assert.StartsWith("2024-01-03T22:00:00", details["requestedTime"]!.GetValue<string>());
        Assert.StartsWith("2024-01-01T00:00:00", details["validFrom"]!.GetValue<string>());
        Assert.StartsWith("2024-01-01T02:00:00", details["validTo"]!.GetValue<string>());
        Assert.StartsWith("2024-01-01T02:00:00", details["nearestStep"]!.GetValue<string>());
        Assert.Single(details["candidates"]!.AsArray());

        args["outOfRange"] = "nearest";
        var nearest = await client.CallToolAsync("sample", args, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(nearest.IsError ?? false, $"sample returned an error: {DumpText(nearest)}");
        var payload = ParseSingleJson(nearest);
        Assert.Equal("after_end", payload["timeStatus"]!.GetValue<string>());
        Assert.StartsWith("2024-01-01T02:00:00", payload["value"]!["sampleTime"]!.GetValue<string>());

        args["outOfRange"] = "clamp";
        var invalid = await client.CallToolAsync("sample", args, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(invalid.IsError ?? false);
        Assert.Equal("invalid_argument", ParseSingleJson(invalid)["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task SampleCrossSection_takes_each_position_shape_and_names_a_bad_one()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1",
                bounds: LoadedDatasetFactory.Box(0, 0, 0.04, 0.04),
                source: S102Synth.Source(S102Synth.Dataset(depth: 17.5f))));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var args = new Dictionary<string, object?>
        {
            ["a"] = new[] { 0.01, 0.005 },
            ["b"] = new Dictionary<string, object?> { ["latitude"] = 0.01, ["longitude"] = 0.025 },
            ["draftMeters"] = 10,
            ["requiredUkcMeters"] = 1.5,
            ["times"] = """{"kind":"range","from":"2024-01-01T00:00:00Z","to":"2024-01-01T01:00:00Z"}""",
        };
        var result = await client.CallToolAsync("sample_cross_section", args, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"sample_cross_section returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.Equal(11.5, payload["neededDepthMeters"]!.GetValue<double>());
        Assert.InRange(payload["navigableWidthMeters"]!.GetValue<double>(), 2_200, 2_230);
        Assert.Equal("line_end", payload["stretches"]![0]!["startLimit"]!.GetValue<string>());
        Assert.Equal("no_coverage", payload["waterLevelReasons"]![0]!.GetValue<string>());
        Assert.Equal(3, payload["widths"]!.AsArray().Count);

        args["a"] = "0.01, 0.005";
        var invalid = await client.CallToolAsync("sample_cross_section", args, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(invalid.IsError ?? false);
        var error = ParseSingleJson(invalid);
        Assert.Equal("invalid_argument", error["code"]!.GetValue<string>());
        Assert.Equal("a", error["details"]!["parameter"]!.GetValue<string>());
    }

    [Fact]
    public async Task DescribeFeature_unknown_dataset_returns_structured_error()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("describe_feature", new Dictionary<string, object?>
        {
            ["datasetId"] = "missing",
            ["featureId"] = "x",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for unknown dataset.");
        var payload = ParseSingleJson(result);
        Assert.Equal("dataset_not_found", payload["code"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(payload["message"]?.GetValue<string>()));
    }

    [Fact]
    public async Task ListDatasets_with_a_point_returns_the_datasets_containing_it()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("warn-here", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10)),
            LoadedDatasetFactory.S124("warn-elsewhere", bounds: LoadedDatasetFactory.Box(50, 50, 60, 60)));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("list_datasets", new Dictionary<string, object?>
        {
            ["latitude"] = 5.0,
            ["longitude"] = 5.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"list_datasets returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var datasets = payload["datasets"]!.AsArray();
        Assert.Single(datasets);
        Assert.Equal("warn-here", datasets[0]!["id"]!.GetValue<string>());
        Assert.Equal(1, payload["totalCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task ListDatasets_invalid_latitude_returns_structured_error()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("list_datasets", new Dictionary<string, object?>
        {
            ["latitude"] = 95.0,
            ["longitude"] = 0.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for out-of-range latitude.");
        var payload = ParseSingleJson(result);
        Assert.Equal("invalid_argument", payload["code"]!.GetValue<string>());
        Assert.Equal("query.latitude", payload["details"]!["parameter"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_countOnly_round_trip_returns_type_tallies()
    {
        var feature = new S124Feature
        {
            Id = "feat-1",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var dataset = S124Synth.Dataset(feature);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-1", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?> { ["countOnly"] = true }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.Equal(1, payload["totalCount"]!.GetValue<int>());
        Assert.Equal(1, payload["datasetCount"]!.GetValue<int>());
        Assert.Empty(payload["features"]!.AsArray());
        var types = payload["counts"]!.AsArray();
        var tally = Assert.Single(types);
        Assert.Equal("NavwarnPart", tally!["featureType"]!.GetValue<string>());
        Assert.Equal(1, tally["count"]!.GetValue<int>());
        Assert.Equal(1, tally["withGeometry"]!.GetValue<int>());
    }

    [Fact]
    public async Task IdentifyFeatures_round_trip_returns_ranked_matches()
    {
        var area = new S124Feature
        {
            Id = "area-1",
            FeatureType = "RestrictedArea",
            GeometryType = S100GeometryType.Surface,
            ExteriorRing = [
                new GeoPosition(4.0, 4.0), new GeoPosition(4.0, 6.0), new GeoPosition(6.0, 6.0), new GeoPosition(6.0, 4.0), new GeoPosition(4.0, 4.0)],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var point = new S124Feature
        {
            Id = "light-1",
            FeatureType = "Light",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var dataset = S124Synth.Dataset(area, point);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-2", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("identify_features", new Dictionary<string, object?>
        {
            ["latitude"] = 5.0,
            ["longitude"] = 5.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"identify_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.Equal(2, payload["totalMatched"]!.GetValue<int>());
        var features = payload["features"]!.AsArray();
        Assert.Equal(2, features.Count);
        // The point ranks above the area.
        Assert.Equal("light-1", features[0]!["featureId"]!.GetValue<string>());
        Assert.Equal("point", features[0]!["geometry"]!.GetValue<string>());
        Assert.Equal("surface", features[1]!["geometry"]!.GetValue<string>());
        Assert.Equal("inside", features[1]!["containment"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(210.0)]
    [InlineData(-150.0)]
    public async Task IdentifyFeatures_matches_continuous_frame_data_from_either_world(double longitude)
    {
        // Data kept east of the antimeridian (~175°E → ~225°E, like the NWS
        // Alaska S-411) is found at its own longitude (210°) and at the same
        // place in the standard world (150°W), where the viewer also draws it
        // (issue #773).
        var area = new S124Feature
        {
            Id = "ice-1",
            FeatureType = "RestrictedArea",
            GeometryType = S100GeometryType.Surface,
            ExteriorRing = [
                new GeoPosition(70.0, 180.0), new GeoPosition(70.0, 220.0), new GeoPosition(75.0, 220.0), new GeoPosition(75.0, 180.0), new GeoPosition(70.0, 180.0)],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-alaska", bounds: LoadedDatasetFactory.Box(70, 180, 75, 220), model: S124Synth.Dataset(area)));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("identify_features", new Dictionary<string, object?>
        {
            ["latitude"] = 72.5,
            ["longitude"] = longitude,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"identify_features returned an error: {DumpText(result)}");
        var feature = Assert.Single(ParseSingleJson(result)["features"]!.AsArray());
        Assert.Equal("ice-1", feature!["featureId"]!.GetValue<string>());
    }

    [Fact]
    public async Task IdentifyFeatures_rejects_longitude_beyond_the_adjacent_worlds()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("identify_features", new Dictionary<string, object?>
        {
            ["latitude"] = 0.0,
            ["longitude"] = 600.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false);
    }

    [Fact]
    public async Task NearestFeatures_round_trip_ranks_by_true_distance()
    {
        var near = new S124Feature
        {
            Id = "near-1",
            FeatureType = "Light",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.1)],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var far = new S124Feature
        {
            Id = "far-1",
            FeatureType = "Light",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 6.0)],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var dataset = S124Synth.Dataset(far, near);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-3", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("nearest_features", new Dictionary<string, object?>
        {
            ["latitude"] = 5.0,
            ["longitude"] = 5.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"nearest_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.Equal(2, payload["totalMatched"]!.GetValue<int>());
        var features = payload["features"]!.AsArray();
        Assert.Equal("near-1", features[0]!["featureId"]!.GetValue<string>());
        Assert.Equal("far-1", features[1]!["featureId"]!.GetValue<string>());
        Assert.True(
            features[0]!["distanceMeters"]!.GetValue<double>() < features[1]!["distanceMeters"]!.GetValue<double>());
        Assert.NotNull(features[0]!["bearingDegrees"]);
    }

    [Fact]
    public async Task NearestFeatures_invalid_latitude_returns_structured_error()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("nearest_features", new Dictionary<string, object?>
        {
            ["latitude"] = 120.0,
            ["longitude"] = 0.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false);
        Assert.Contains("latitude", DumpText(result), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task QueryFeatures_precise_drops_bounding_box_false_positive()
    {
        // A triangle whose bounding box covers (1.5, 1.5) but whose body
        // does not — the coarse query matches, the precise query does not.
        var triangle = new S124Feature
        {
            Id = "tri-1",
            FeatureType = "RestrictedArea",
            GeometryType = S100GeometryType.Surface,
            ExteriorRing = [
                new GeoPosition(0, 0), new GeoPosition(2, 0), new GeoPosition(0, 2), new GeoPosition(0, 0)],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };
        var dataset = S124Synth.Dataset(triangle);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-4", bounds: LoadedDatasetFactory.Box(-1, -1, 3, 3), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var pointQuery = "{\"kind\":\"point\",\"latitude\":1.5,\"longitude\":1.5}";

        var coarse = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = pointQuery,
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(coarse.IsError ?? false, $"query_features returned an error: {DumpText(coarse)}");
        Assert.Equal(1, ParseSingleJson(coarse)["totalCount"]!.GetValue<int>());

        var precise = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = pointQuery,
            ["precise"] = true,
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(precise.IsError ?? false, $"query_features returned an error: {DumpText(precise)}");
        Assert.Equal(0, ParseSingleJson(precise)["totalCount"]!.GetValue<int>());

        // #1628: latitude and longitude stand in for a point query.
        var shorthand = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["latitude"] = 1.5,
            ["longitude"] = 1.5,
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(shorthand.IsError ?? false, $"query_features returned an error: {DumpText(shorthand)}");
        Assert.Equal(1, ParseSingleJson(shorthand)["totalCount"]!.GetValue<int>());

        var both = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = pointQuery,
            ["latitude"] = 1.5,
            ["longitude"] = 1.5,
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(both.IsError ?? false);
        Assert.Contains("invalid_argument", DumpText(both));
    }

    [Fact]
    public async Task DescribeFeatureType_round_trip_introspects_bundled_catalogue()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("describe_feature_type", new Dictionary<string, object?>
        {
            ["spec"] = "S-124",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"describe_feature_type returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.True(payload["totalFeatureTypeCount"]!.GetValue<int>() > 0);
        Assert.NotEmpty(payload["featureTypes"]!.AsArray());
    }

    [Fact]
    public async Task DescribeFeatureType_round_trip_normalises_edition_suffix_and_casing()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("describe_feature_type", new Dictionary<string, object?>
        {
            ["spec"] = "s124/1.5.0",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"describe_feature_type returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        Assert.True(payload["totalFeatureTypeCount"]!.GetValue<int>() > 0);
    }

    [Fact]
    public async Task DescribeFeatureType_round_trip_missing_catalogue_lists_accepted_specs()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        // S-100 is a valid spec-name pattern but is the framework, not a
        // product spec, so it has no bundled Feature Catalogue.
        var result = await client.CallToolAsync("describe_feature_type", new Dictionary<string, object?>
        {
            ["spec"] = "S-100",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for a spec without a bundled Feature Catalogue.");
        var payload = ParseSingleJson(result);
        Assert.Equal("feature_catalogue_not_available", payload["code"]!.GetValue<string>());
        var accepted = payload["details"]!["acceptedSpecs"]!.AsArray();
        Assert.Contains(accepted, n => n!.GetValue<string>() == "S-124");
    }

    [Fact]
    public async Task DescribeFeatureType_round_trip_unrecognised_spec_suggests_canonical_names()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("describe_feature_type", new Dictionary<string, object?>
        {
            ["spec"] = "bathymetry",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for an unrecognised spec name.");
        var payload = ParseSingleJson(result);
        Assert.Equal("invalid_argument", payload["code"]!.GetValue<string>());
        Assert.Contains("S-101", payload["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task DescribeFeatureType_round_trip_accepts_the_spec_object_results_return()
    {
        // Regression for #317: results carry spec as {"name","edition"}, and
        // passing that object back used to fail argument binding with an
        // opaque "An error occurred invoking" message.
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("describe_feature_type", new Dictionary<string, object?>
        {
            ["spec"] = new Dictionary<string, object?>
            {
                ["name"] = "S-124",
                ["edition"] = new Dictionary<string, object?> { ["major"] = 1, ["minor"] = 5, ["clarification"] = 0 },
            },
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"describe_feature_type returned an error: {DumpText(result)}");
        Assert.True(ParseSingleJson(result)["totalFeatureTypeCount"]!.GetValue<int>() > 0);
    }

    [Fact]
    public async Task ListDatasets_round_trip_filters_by_a_spec_object_taken_from_a_result()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1"),
            LoadedDatasetFactory.S124("synth-warn-1"));
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var all = ParseSingleJson(await client.CallToolAsync("list_datasets", new Dictionary<string, object?>(), cancellationToken: TestContext.Current.CancellationToken));
        var warnSpec = all["datasets"]!.AsArray()
            .Single(d => d!["id"]!.GetValue<string>() == "synth-warn-1")!["spec"]!.DeepClone();

        var filtered = await client.CallToolAsync("list_datasets", new Dictionary<string, object?>
        {
            ["spec"] = warnSpec,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(filtered.IsError ?? false, $"list_datasets returned an error: {DumpText(filtered)}");
        var ids = ParseSingleJson(filtered)["datasets"]!.AsArray().Select(d => d!["id"]!.GetValue<string>());
        Assert.Equal(["synth-warn-1"], ids);
    }

    [Fact]
    public async Task SampleCoverage_round_trip_rejects_a_malformed_spec_as_invalid_argument()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("sample", new Dictionary<string, object?>
        {
            ["spec"] = 42,
            ["latitude"] = 0.0,
            ["longitude"] = 0.0,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for a numeric spec.");
        var payload = ParseSingleJson(result);
        Assert.Equal("invalid_argument", payload["code"]!.GetValue<string>());
        Assert.Contains("spec", payload["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_returns_matching_features()
    {
        var feature = new S124Feature
        {
            Id = "feat-1",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["warningInformation"] = "Test warning text." }).Concat([])),
            References = [],
        };
        var dataset = S124Synth.Dataset(feature);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-1", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"box","south":-5,"west":-5,"north":15,"east":15}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        Assert.NotEmpty(features);
        Assert.Equal("feat-1", features[0]!["featureId"]!.GetValue<string>());
        Assert.Equal("NavwarnPart", features[0]!["featureType"]!.GetValue<string>());

        var breakdown = payload["typeBreakdown"]!.AsArray();
        var tally = Assert.Single(breakdown);
        Assert.Equal("NavwarnPart", tally!["featureType"]!.GetValue<string>());
        Assert.Equal(1, tally["count"]!.GetValue<int>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_with_attributes_filters_on_attribute_value()
    {
        var matching = new S124Feature
        {
            Id = "match",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["navwarnTypeGeneral"] = "1" }).Concat([])),
            References = [],
        };
        var other = new S124Feature
        {
            Id = "other",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(6.0, 6.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["navwarnTypeGeneral"] = "2" }).Concat([])),
            References = [],
        };
        var dataset = S124Synth.Dataset(matching, other);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-attr", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"box","south":-5,"west":-5,"north":15,"east":15}""",
            ["attributes"] = """{"navwarnTypeGeneral":"1"}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        Assert.Single(features);
        Assert.Equal("match", features[0]!["featureId"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_with_attribute_predicate_array()
    {
        var deep = new S124Feature
        {
            Id = "deep",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["valueOfDepth"] = "20" }).Concat([])),
            References = [],
        };
        var shallow = new S124Feature
        {
            Id = "shallow",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(6.0, 6.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["valueOfDepth"] = "5" }).Concat([])),
            References = [],
        };
        var dataset = S124Synth.Dataset(deep, shallow);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-depth", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"box","south":-5,"west":-5,"north":15,"east":15}""",
            ["attributes"] = """[{"attribute":"valueOfDepth","op":"ge","value":"10"}]""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        Assert.Single(features);
        Assert.Equal("deep", features[0]!["featureId"]!.GetValue<string>());
    }

    [Fact]
    public async Task SearchFeatures_round_trip_finds_features_by_name()
    {
        var named = new S124Feature
        {
            Id = "warn-named",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["objectName"] = "Nab Tower Light" }).Concat([])),
            References = [],
        };
        var other = new S124Feature
        {
            Id = "warn-other",
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(6.0, 6.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(new Dictionary<string, string> { ["objectName"] = "Spit Sand Fort" }).Concat([])),
            References = [],
        };
        var dataset = S124Synth.Dataset(named, other);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-named", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("search_features", new Dictionary<string, object?>
        {
            ["text"] = "nab tower",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"search_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        Assert.Single(features);
        Assert.Equal("warn-named", features[0]!["featureId"]!.GetValue<string>());
        Assert.Equal("Nab Tower Light", features[0]!["matchedName"]!.GetValue<string>());
        Assert.Equal("objectName", features[0]!["matchedAttribute"]!.GetValue<string>());
    }

    [Fact]
    public async Task SearchFeatures_blank_text_returns_error()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("search_features", new Dictionary<string, object?>
        {
            ["text"] = "   ",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for blank search text.");
        var payload = ParseSingleJson(result);
        Assert.Equal("invalid_argument", payload["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_invalid_query_json_returns_error()
    {
        var catalog = McpTestHelpers.NewCatalog();
        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"unknown"}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "Expected isError=true for unknown query kind.");
        var payload = ParseSingleJson(result);
        // Malformed query envelopes now map to a structured invalid_argument
        // error (naming the offending parameter) rather than an opaque
        // internal_error — see issue #312.
        Assert.Equal("invalid_argument", payload["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_with_times_filters_out_disjoint_validity()
    {
        var inWindow = MakeS122WithFixedRange("in", "2024-01-01", "2024-12-31");
        var outOfWindow = MakeS122WithFixedRange("out", "2030-01-01", "2030-12-31");
        var s122 = new S122Dataset
        {
            Features = [inWindow, outOfWindow],
            InformationTypes = [],
        };
        var loaded = new LoadedDataset(
            new DatasetId("mpa-1"),
            new SpecRef("S-122", new SpecVersion(1, 0, 0)),
            LoadedDatasetFactory.Box(0, 0, 10, 10),
            null,
            new S122DatasetData(s122));
        var catalog = McpTestHelpers.NewCatalog(loaded);

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"box","south":-5,"west":-5,"north":15,"east":15}""",
            ["times"] = """{"kind":"instant","t":"2024-06-15T12:00:00Z"}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        Assert.Single(features);
        Assert.Equal("in", features[0]!["featureId"]!.GetValue<string>());
    }

    private static S122Feature MakeS122WithFixedRange(string id, string start, string end)
    {
        var sub = new Dictionary<string, string> { ["dateStart"] = start, ["dateEnd"] = end };
        return new S122Feature
        {
            Id = id,
            FeatureType = "MarineProtectedArea",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet([S100Attribute.CreateComplex("fixedDateRange", S100AttributeSet.FromValues(sub))]),
        };
    }


    [Fact]
    public async Task Sample_along_a_polyline_round_trip_returns_per_vertex_results()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1",
                bounds: LoadedDatasetFactory.Box(0, 0, 0.04, 0.04),
                source: S102Synth.Source(S102Synth.Dataset(depth: 17.5f, uncertainty: 0.5f))));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("sample", new Dictionary<string, object?>
        {
            ["spec"] = "S-102/2.1.0",
            ["polyline"] = """{"vertices":[[0.01,0.01],[0.02,0.02],[50.0,50.0]]}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"sample returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var samples = payload["samples"]!.AsArray();
        Assert.Equal(3, samples.Count);
        // First two vertices are inside the bathy bounds and should resolve.
        Assert.NotNull(samples[0]!["result"]);
        Assert.NotNull(samples[1]!["result"]);
        // Last vertex is far outside any coverage — per-vertex miss -> null.
        Assert.Null(samples[2]!["result"]);
    }

    // #1557: charted depth by quantity, with the polyline as a JSON object.
    [Fact]
    public async Task Sample_depth_round_trip_takes_a_polyline_object_and_names_the_source()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1",
                bounds: LoadedDatasetFactory.Box(0, 0, 0.04, 0.04),
                source: S102Synth.Source(S102Synth.Dataset(depth: 17.5f, uncertainty: 0.5f))));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var point = await client.CallToolAsync("sample", new Dictionary<string, object?>
        {
            ["quantity"] = "depth",
            ["latitude"] = 0.015,
            ["longitude"] = 0.015,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(point.IsError ?? false, $"sample returned an error: {DumpText(point)}");
        var depth = ParseSingleJson(point);
        Assert.Equal("uncharted", depth["waterMask"]!.GetValue<string>());
        Assert.Equal("bathymetry", depth["depth"]!["kind"]!.GetValue<string>());
        Assert.Equal(17.5, depth["depth"]!["depthMeters"]!.GetValue<double>());
        Assert.Equal("synth-bathy-1", depth["depth"]!["datasetId"]!.GetValue<string>());

        var line = await client.CallToolAsync("sample", new Dictionary<string, object?>
        {
            ["quantity"] = "depth",
            ["polyline"] = System.Text.Json.Nodes.JsonNode.Parse("""{"vertices":[[0.01,0.01],[0.01,0.02]]}"""),
            ["spacingMeters"] = 500,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(line.IsError ?? false, $"sample returned an error: {DumpText(line)}");
        var profile = ParseSingleJson(line);
        Assert.Equal("depth", profile["quantity"]!.GetValue<string>());
        Assert.Equal(4, profile["samples"]!.AsArray().Count);
        Assert.Equal(17.5, profile["shoalest"]!["depthMeters"]!.GetValue<double>());
    }

    [Fact]
    public async Task CheckRoute_round_trip_checks_a_polyline_with_its_clearance()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1",
                bounds: LoadedDatasetFactory.Box(0, 0, 0.04, 0.04),
                source: S102Synth.Source(S102Synth.Dataset(depth: 17.5f, uncertainty: 0.5f))),
            LoadedDatasetFactory.S104("synth-wl-1"));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("check_route", new Dictionary<string, object?>
        {
            ["polyline"] = """{"vertices":[[0.005,0.005],[0.005,0.025]]}""",
            ["vessel"] = new Dictionary<string, object?> { ["draftMeters"] = 10.0, ["speedKnots"] = 6.0, ["requiredUkcMeters"] = 2.0 },
            ["departure"] = "2024-01-01T00:00:00Z",
            ["samples"] = new Dictionary<string, object?> { ["include"] = true },
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"check_route returned an error: {DumpText(result)}");
        var report = ParseSingleJson(result);
        var clearanceCheck = report["checks"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "clearance")!;
        Assert.Equal("ran", clearanceCheck["state"]!.GetValue<string>());
        Assert.Equal("weather", report["checks"]!.AsArray()[^1]!["name"]!.GetValue<string>());
        Assert.NotNull(report["verdict"]!["kind"]);
        Assert.StartsWith("Not for navigation", report["disclaimer"]!.GetValue<string>());
        Assert.Contains(report["findings"]!.AsArray(), f => f!["code"]!.GetValue<string>() == "confidence.datum_unconfirmed" && f["details"]?["clearance"] is not null);
        var payload = report["clearance"]!;

        // Neither synthetic dataset declares a vertical datum, so the water
        // level is applied but every sample is lower confidence; the state
        // still reports the clearance band (#939).
        Assert.Equal("meets_settings", payload["verdict"]!.GetValue<string>());
        Assert.Equal("datum_unconfirmed", payload["lowConfidence"]!.AsArray().Single()!["kind"]!.GetValue<string>());
        var sample = payload["samples"]!.AsArray()[0]!;
        Assert.NotEqual("no_data", sample["state"]!.GetValue<string>());
        Assert.Equal("datum_unconfirmed", sample["confidence"]!.AsArray().Single()!.GetValue<string>());
        Assert.Contains("datum_unconfirmed", payload["confidence"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Single(payload["legs"]!.AsArray());
        Assert.StartsWith("computed from S-102", payload["disclaimer"]!.GetValue<string>());
    }

    [Fact]
    public async Task CheckRoute_without_routes_needs_a_polyline()
    {
        await using var server = await McpTestHelpers.StartServerAsync(McpTestHelpers.NewCatalog());
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("check_route", new Dictionary<string, object?>
        {
            ["vessel"] = new Dictionary<string, object?> { ["draftMeters"] = 10.0 },
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("invalid_argument", DumpText(result));
    }

    [Fact]
    public async Task ListSpecs_round_trip_returns_capabilities()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S102("synth-bathy-1"),
            LoadedDatasetFactory.S124("synth-warn-1"));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("list_specs", new Dictionary<string, object?>(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"list_specs returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var specs = payload["specs"]!.AsArray();
        Assert.NotEmpty(specs);
        // Every entry exposes its capability flags.
        foreach (var entry in specs)
        {
            Assert.NotNull(entry!["name"]);
            var caps = entry!["capabilities"]!.AsObject();
            Assert.NotNull(caps["canQueryFeatures"]);
            Assert.NotNull(caps["canDescribeFeature"]);
            Assert.NotNull(caps["canSampleCoverage"]);
            Assert.NotNull(caps["canListTimeSteps"]);
        }
    }

    [Fact]
    public async Task ListTimeSteps_round_trip_returns_cadence_for_S104()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S104("wl-1"));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync(
            "list_time_steps",
            new Dictionary<string, object?> { ["datasetId"] = "wl-1" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"list_time_steps returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var times = payload["times"]!.AsArray();
        Assert.NotEmpty(times);
        Assert.NotNull(payload["firstTime"]);
        Assert.NotNull(payload["lastTime"]);
        Assert.NotNull(payload["cadence"]);
        Assert.Equal("S-104", payload["spec"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task SampleCoverage_round_trip_with_times_range_returns_series()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S104("wl-series"));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("sample", new Dictionary<string, object?>
        {
            ["spec"] = "S-104/2.0.0",
            ["latitude"] = 0.01,
            ["longitude"] = 0.01,
            ["times"] = """{"kind":"range","from":"2024-01-01T00:00:00Z","to":"2024-01-01T02:00:00Z"}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"sample returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var series = payload["series"]!.AsArray();
        Assert.Equal(3, series.Count);
        foreach (var step in series)
        {
            Assert.NotNull(step!["sampleTime"]);
            Assert.NotNull(step["requestedTime"]);
            Assert.NotNull(step["value"]);
        }
    }


    [Fact]
    public async Task ListDatasets_with_box_query_envelope_returns_intersecting_datasets()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("warn-here", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10)),
            LoadedDatasetFactory.S124("warn-elsewhere", bounds: LoadedDatasetFactory.Box(50, 50, 60, 60)));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("list_datasets", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"box","south":-5,"west":-5,"north":15,"east":15}""",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"list_datasets returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var datasets = payload["datasets"]!.AsArray();
        Assert.Single(datasets);
        Assert.Equal("warn-here", datasets[0]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_accepts_structured_object_query()
    {
        var feature = MakeNavwarn("feat-struct", 5.0, 5.0);
        var dataset = S124Synth.Dataset(feature);
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("synth-warn-struct", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: dataset));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        // Pass the query envelope as a structured JSON object (the ergonomic
        // form an agent intuitively reaches for) rather than a stringified
        // JSON envelope — see issue #312.
        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = new JsonObject
            {
                ["kind"] = "box",
                ["south"] = -5,
                ["west"] = -5,
                ["north"] = 15,
                ["east"] = 15,
            },
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        Assert.Single(features);
        Assert.Equal("feat-struct", features[0]!["featureId"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_scopes_to_datasetId()
    {
        var a = S124Synth.Dataset(MakeNavwarn("in-a", 5.0, 5.0));
        var b = S124Synth.Dataset(MakeNavwarn("in-b", 6.0, 6.0));
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("ds-a", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: a),
            LoadedDatasetFactory.S124("ds-b", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10), model: b));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = """{"kind":"box","south":-5,"west":-5,"north":15,"east":15}""",
            ["datasetId"] = "ds-b",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsError ?? false, $"query_features returned an error: {DumpText(result)}");
        var payload = ParseSingleJson(result);
        var features = payload["features"]!.AsArray();
        var feature = Assert.Single(features);
        Assert.Equal("in-b", feature!["featureId"]!.GetValue<string>());
        Assert.Equal("ds-b", feature["datasetId"]!.GetValue<string>());
    }

    [Fact]
    public async Task QueryFeatures_round_trip_malformed_query_returns_invalid_argument()
    {
        var catalog = McpTestHelpers.NewCatalog(
            LoadedDatasetFactory.S124("ds", bounds: LoadedDatasetFactory.Box(0, 0, 10, 10),
                model: S124Synth.Dataset(MakeNavwarn("f", 5.0, 5.0))));

        await using var server = await McpTestHelpers.StartServerAsync(catalog);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);

        // A query object missing the required "kind" discriminator should
        // surface a structured invalid_argument error, not an opaque
        // internal_error — see issue #312.
        var result = await client.CallToolAsync("query_features", new Dictionary<string, object?>
        {
            ["query"] = new JsonObject
            {
                ["boundingBox"] = new JsonObject
                {
                    ["south"] = -5,
                    ["west"] = -5,
                    ["north"] = 15,
                    ["east"] = 15,
                },
            },
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError ?? false, "expected an error for a malformed query.");
        var payload = ParseSingleJson(result);
        Assert.Equal("invalid_argument", payload["code"]!.GetValue<string>());
    }

    private static S124Feature MakeNavwarn(string id, double lat, double lon) =>
        new()
        {
            Id = id,
            FeatureType = "NavwarnPart",
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(lat, lon)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = S100AttributeSet.Empty,
            References = [],
        };

    private static JsonObject ParseSingleJson(CallToolResult result)
    {
        var text = DumpText(result);
        var node = JsonNode.Parse(text)
            ?? throw new InvalidOperationException("Tool result text was not valid JSON.");
        return node.AsObject();
    }

    private static string DumpText(CallToolResult result)
    {
        foreach (var block in result.Content)
        {
            if (block is TextContentBlock t) return t.Text;
        }
        return "";
    }
}
