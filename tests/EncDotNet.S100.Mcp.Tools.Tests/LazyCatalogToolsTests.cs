using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using DatasetBounds = EncDotNet.S100.Pipelines.BoundingBox;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// The tools over a host that reads a large exchange set's cells only when a
/// map shows them or a tool asks: an answer doesn't depend on where the maps
/// have been, and says what couldn't be read.
/// </summary>
/// <remarks>
/// One coastal cell of 20 m of water under 128 harbour cells of 0.05°. Across
/// the middle the harbour cells chart a 1 m bar that a route has to go well
/// round; the coastal cell doesn't show it. A tide station is 5 km from one of
/// the points asked about, in a dataset that doesn't reach it.
/// </remarks>
public sealed class LazyCatalogToolsTests : IDisposable
{
    private const double Side = 0.05;
    private static readonly DateTimeOffset Midnight = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly VesselArguments Vessel = new(DraftMeters: 3, SafetyContourMeters: 5, SafetyDepthMeters: 5, SpeedKnots: 10);
    private static readonly GeoPolyline Track = new([new GeoPoint(0.02, 0.02), new GeoPoint(0.02, 0.38)]);
    private static readonly IReadOnlyList<LoadedDataset> Set = Build();

    private readonly string _directory = Directory.CreateTempSubdirectory("lazy-tools").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The tools, each asked about something the harbour cells or the station decide.</summary>
    public static TheoryData<string> Tools =>
    [
        "check_route", "plan_route", "plan_route_alternatives", "repair_route", "get_navigability_grid",
        "sample_depth", "sample_depth_water_level", "sample_navigable", "sample_polyline", "sample_water_level",
        "sample_cross_section", "identify_features", "query_features", "search_features", "search_features_finest",
        "nearest_features", "list_datasets",
    ];

    /// <summary>The tools that ask for an area with <c>US5BAD</c> in it.</summary>
    public static TheoryData<string> AreaTools => [.. Tools.Select(t => (string)t.Data)];

    [Theory]
    [MemberData(nameof(Tools))]
    public async Task The_answer_is_the_same_wherever_the_map_has_been(string tool)
    {
        var everywhere = new LazyDatasetCatalog(Set);
        everywhere.Show(Set.Select(d => d.Id.Value));
        var expected = await RunAsync(tool, everywhere);
        Assert.Null(JsonNode.Parse(expected)?[nameof(ToolError.Code)]);
        Assert.Null(JsonNode.Parse(expected)?["DatasetsNotRead"]);

        var nowhere = new LazyDatasetCatalog(Set);
        var coast = new LazyDatasetCatalog(Set);
        coast.Show("US3COAST");
        var harbour = new LazyDatasetCatalog(Set);
        harbour.Show("US3COAST", Harbour(4, 4), Harbour(0, 15));

        Assert.Equal(expected, await RunAsync(tool, nowhere));
        Assert.Equal(expected, await RunAsync(tool, coast));
        Assert.Equal(expected, await RunAsync(tool, harbour));

        // Without the reading it does depend on it, so the scenario shows something.
        var unasked = new LazyDatasetCatalog(Set);
        unasked.Show("US3COAST");
        Assert.NotEqual(expected, await RunAsync(tool, new WithoutReading(unasked)));
    }

    [Theory]
    [MemberData(nameof(AreaTools))]
    public async Task What_could_not_be_read_is_said(string tool)
    {
        var answer = await RunAsync(tool, new LazyDatasetCatalog(Set, unreadable: Set.Select(d => d.Id.Value).Where(id => id != "US3COAST")));

        if (tool == "check_route")
        {
            Assert.Contains("data.datasets_not_read", answer, StringComparison.Ordinal);
            return;
        }

        var unread = JsonNode.Parse(answer)?["DatasetsNotRead"];
        Assert.NotNull(unread);
        Assert.True(unread["Count"]?.GetValue<int>() > 0);
        Assert.NotEmpty(unread["Names"]?.AsArray() ?? []);
    }

    [Fact]
    public async Task A_plan_reads_only_near_the_way_it_searches()
    {
        var far = LoadedDatasetFactory.S101("US5FAR", Water(5, 5, 5.1, 5.1, 20, 22_000), new DatasetBounds(5, 5, 5.1, 5.1));
        var catalog = new LazyDatasetCatalog([.. Set, far]);

        await RunAsync("plan_route", catalog);

        Assert.Equal(["US5FAR"], catalog.ListUnread());
    }

    [Fact]
    public async Task A_plan_that_reaches_the_limit_stops_reading_and_says_so()
    {
        var catalog = new LazyDatasetCatalog(Set, limit: 10);

        var unread = JsonNode.Parse(await RunAsync("plan_route", catalog))?["DatasetsNotRead"];

        Assert.NotNull(unread);
        Assert.True(unread["Count"]!.GetValue<int>() > UnreadDatasets.MaxNames);
        Assert.Equal(UnreadDatasets.MaxNames, unread["Names"]!.AsArray().Count);
        Assert.InRange(catalog.Datasets.Count, 1, 40);
    }

    [Fact]
    public async Task Without_an_area_nothing_is_read_and_the_rest_is_counted()
    {
        var catalog = new LazyDatasetCatalog(Set);
        catalog.Show("US3COAST");

        var listed = Ok(await new ListDatasetsTool(catalog).InvokeAsync(new ListDatasetsRequest(), Ct));
        var searched = Ok(await new SearchFeaturesTool(catalog).InvokeAsync(new SearchFeaturesRequest("Kestrel"), Ct));

        Assert.Empty(catalog.Asked);
        Assert.Equal(1, listed.TotalCount);
        Assert.Equal(Set.Count - 1, listed.DatasetsNotRead?.Count);
        Assert.Equal(Set.Count - 1, searched.DatasetsNotRead?.Count);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string Harbour(int row, int column) => $"US5R{row:00}C{column:00}";

    private static List<LoadedDataset> Build()
    {
        var set = new List<LoadedDataset>
        {
            LoadedDatasetFactory.S101("US3COAST", Water(-0.2, -0.2, 0.2, 0.6, 20, 180_000), new DatasetBounds(-0.2, -0.2, 0.2, 0.6), 180_000),
        };
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 16; column++)
            {
                var south = -0.2 + (row * Side);
                var west = -0.2 + (column * Side);
                var isBar = column == 8 && row is >= 1 and <= 6;
                set.Add(LoadedDatasetFactory.S101(
                    Harbour(row, column),
                    Water(south, west, south + Side, west + Side, isBar ? 1 : 12, 22_000, $"Kestrel {row}-{column}"),
                    new DatasetBounds(south, west, south + Side, west + Side),
                    22_000));
            }
        }

        // 5 km west of (0.02, 0.02).
        set.Add(LoadedDatasetFactory.S104Stations("104TIDE", Tide(0.02, -0.025), new DatasetBounds(0.019, -0.026, 0.021, -0.024)));
        return set;
    }

    private static Datasets.S101.S101Dataset Water(double south, double west, double north, double east, double depth, int scale, string? name = null)
    {
        var box = S101AreaSynth.Box(south, west, north, east);
        List<S101AreaSynth.AreaFeature> areas = [S101AreaSynth.DataCoverage(scale, box), S101AreaSynth.DepthArea(depth, box)];
        if (name is not null)
            areas.Add(new S101AreaSynth.AreaFeature("SeaAreaNamedWaterArea", box, new Dictionary<string, string> { ["OBJNAM"] = name }));
        return S101AreaSynth.Cell(areas);
    }

    private static S104StationSeriesDataset Tide(double latitude, double longitude)
    {
        var start = Midnight.UtcDateTime;
        return new S104StationSeriesDataset
        {
            HorizontalCRS = 4326,
            DataCodingFormat = 8,
            Stations =
            [
                new WaterLevelStation
                {
                    Identifier = "TIDE",
                    Latitude = latitude,
                    Longitude = longitude,
                    StartTime = start,
                    EndTime = start.AddHours(3),
                    TimeRecordInterval = TimeSpan.FromHours(1),
                    NumberOfTimes = 4,
                    Heights = [1.0f, 1.5f, 2.0f, 1.5f],
                    Trends = [2, 2, 3, 1],
                },
            ],
            MinTime = start,
            MaxTime = start.AddHours(3),
        };
    }

    // The answer as JSON, without the counts that are of the datasets read.
    private async Task<string> RunAsync(string tool, IDatasetCatalog catalog)
    {
        var sources = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        var check = new CheckRouteTool(catalog, null, sources, TimeProvider.System);
        var box = new GeoQuery.Box(new GeoBoundingBox(-0.01, 0.18, 0.06, 0.26));
        return tool switch
        {
            "check_route" => Json(await check.InvokeAsync(new CheckRouteRequest(Polyline: Track, Vessel: Vessel, Departure: Midnight), Ct)),
            "plan_route" => Json(await Plan().InvokeAsync(new PlanRouteRequest(Track.Vertices[0], Track.Vertices[^1], Vessel: Vessel, Departure: Midnight), Ct)),
            "plan_route_alternatives" => Json(await Plan().InvokeAsync(
                new PlanRouteRequest(Track.Vertices[0], Track.Vertices[^1], Vessel: Vessel, Check: false, Alternatives: 2), Ct)),
            "repair_route" => Json(await new RepairRouteTool(catalog, null, sources, check, null).InvokeAsync(
                new RepairRouteRequest(Polyline: Track, Vessel: Vessel, Departure: Midnight), Ct)),
            "get_navigability_grid" => Json((await new NavigabilityGridTool(catalog, sources, new ResultFileStore(_directory, "navigability", "s100://grids/")).InvokeAsync(
                new NavigabilityGridToolRequest(-0.02, 0.15, 0.06, 0.3, CellMeters: 200, SafetyContourMeters: 5, Format: NavigabilityGridTool.FormatNone), Ct)).Result),
            "sample_depth" => await Sample(new SampleRequest(SampleQuantity.Depth, Latitude: 0.02, Longitude: 0.22)),
            "sample_depth_water_level" => await Sample(new SampleRequest(SampleQuantity.Depth, Latitude: 0.02, Longitude: 0.02, Time: Midnight)),
            "sample_navigable" => await Sample(new SampleRequest(SampleQuantity.Depth, Latitude: 0.02, Longitude: 0.202, MinDepthMeters: 5)),
            "sample_polyline" => await Sample(new SampleRequest(SampleQuantity.Depth, Polyline: Track, SpacingMeters: 2_000)),
            "sample_water_level" => await Sample(new SampleRequest(SampleQuantity.WaterLevel, Latitude: 0.02, Longitude: -0.0249, Time: Midnight)),
            "sample_cross_section" => Json(await new SampleCrossSectionTool(catalog, sources, TimeProvider.System).InvokeAsync(
                new SampleCrossSectionRequest(new(0.02, 0.18), new(0.02, 0.27), 5, Time: Midnight), Ct)),
            "identify_features" => Json(await new IdentifyFeaturesTool(catalog).InvokeAsync(new IdentifyFeaturesRequest(0.02, 0.22), Ct)),
            "query_features" => Json(await new QueryFeaturesTool(catalog).InvokeAsync(new QueryFeaturesRequest(box, FeatureType: "DepthArea"), Ct)),
            "search_features" => Json(await new SearchFeaturesTool(catalog).InvokeAsync(new SearchFeaturesRequest("Kestrel", Query: box), Ct)),
            "search_features_finest" => Json(await new SearchFeaturesTool(catalog).InvokeAsync(new SearchFeaturesRequest("Kestrel", Query: box, FinestOnly: true), Ct)),
            "nearest_features" => Json(await new NearestFeaturesTool(catalog).InvokeAsync(
                new NearestFeaturesRequest(0.02, 0.22, FeatureType: "SeaAreaNamedWaterArea", Limit: 5), Ct)),
            "list_datasets" => Json(await new ListDatasetsTool(catalog).InvokeAsync(new ListDatasetsRequest(Query: box), Ct)),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null),
        };

        PlanRouteTool Plan() => new(catalog, sources, check, null);

        async Task<string> Sample(SampleRequest request)
        {
            var result = await new SampleTool(catalog, new ProjNetCrsTransformFactory(), sources, TimeProvider.System).InvokeAsync(request, Ct);
            return result.TryGetValue(out var output) ? Json(output.Payload) : Json(result);
        }
    }

    private static string Json<T>(ToolResult<T> result) =>
        result.TryGetValue(out var value) ? Json((object)value!) : result.TryGetError(out var error) ? Json((object)error) : "";

    private static string Json(object value)
    {
        var node = JsonSerializer.SerializeToNode(value, value.GetType(), new JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        });
        if (value is NearestFeaturesResult && node is JsonObject nearest)
        {
            nearest.Remove(nameof(NearestFeaturesResult.TotalMatched));
        }

        return node?.ToJsonString() ?? "";
    }

    private static T Ok<T>(ToolResult<T> result) =>
        result.TryGetValue(out var value) ? value : throw new InvalidOperationException(result.TryGetError(out var error) ? error.Message : "no result");

    /// <summary>The catalog as it was before the tools asked: it reads nothing on request.</summary>
    private sealed class WithoutReading(LazyDatasetCatalog inner) : IDatasetCatalog
    {
        public IReadOnlyList<LoadedDataset> Datasets => inner.Datasets;

        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }
    }
}
