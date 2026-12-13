using System.Text.Json.Nodes;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Mcp.Tools;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Routes.Rtz;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 route check --air-draft/--air-gap</c> and <c>check_route</c>'s
/// <c>vessel.airDraftMeters/requiredAirGapMeters</c> reach the chart check as
/// the S-101 PC 2.1.0 <c>SafetyHeight</c> (design note
/// <c>catalogue-versions-ux.md</c> D17, D18): a synthetic cell with one
/// <c>SpanFixed</c> of 19.5 m charted clearance across the track.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class RouteCheckAirDraftTests : IDisposable
{
    private const string Overhead = "route_check.overhead_on_route";
    private const double Clearance = 19.5;

    private readonly string _root = Directory.CreateTempSubdirectory("s100-route-air-draft-").FullName;
    private readonly string _charts;
    private readonly string _route;
    private readonly string _cell;

    public RouteCheckAirDraftTests()
    {
        _charts = Directory.CreateDirectory(Path.Combine(_root, "charts")).FullName;
        _cell = Path.Combine(_charts, "101AA00SPAN01.000");
        WriteSpanCell(_cell);
        _route = Path.Combine(_root, "span.rtz");
        RtzWriter.Write(new RtzRoute
        {
            Version = RtzVersions.Latest,
            Info = new RtzRouteInfo { RouteName = "Under the bridge" },
            Waypoints =
            [
                new RtzWaypoint { Id = 1, Position = new(50.0, 0.0) },
                new RtzWaypoint { Id = 2, Position = new(50.0, 0.1) },
            ],
        }, _route);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void The_cli_reviews_a_span_at_or_below_air_draft_plus_gap()
    {
        var (_, below) = RunJson("--air-draft", "18", "--air-gap", "2");
        var span = Assert.Single(Overheads(below));
        Assert.Equal("must_review", span!["group"]!.GetValue<string>());
        Assert.Equal(18, below["settings"]!["airDraftMeters"]!.GetValue<double>());
        Assert.Equal(2, below["settings"]!["requiredAirGapMeters"]!.GetValue<double>());

        var (_, above) = RunJson("--air-draft", "18");
        Assert.Empty(Overheads(above));
    }

    [Fact]
    public void Without_an_air_draft_the_cli_lists_the_span_to_check()
    {
        var (_, json) = RunJson();

        var span = Assert.Single(Overheads(json));
        Assert.Equal("check", span!["group"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(0.0, null, "--air-draft must be a positive number.")]
    [InlineData(18.0, -1.0, "--air-gap must be zero or more.")]
    public void The_cli_rejects_an_invalid_air_draft_or_gap(double airDraft, double? airGap, string message)
    {
        var settings = new RouteCheckCommand.Settings { Route = _route, Datasets = [_charts], AirDraftMeters = airDraft, AirGapMeters = airGap };

        Assert.Equal(message, settings.Validate().Message);
    }

    [Fact]
    public async Task Check_route_takes_the_air_draft_from_the_request_or_the_host_route()
    {
        var warnings = new List<string>();
        var inputs = DatasetInputResolver.Resolve(_cell, [], null, null, warnings, out var resolution);
        using var exchangeSet = resolution;
        var transforms = new ProjNetCrsTransformFactory();
        var catalog = FileDatasetCatalog.Build(inputs, transforms, TestLuaEngine.Create());
        var sources = new RouteCheckSourceCache(transforms);
        var polyline = new GeoPolyline([new GeoPoint(50.0, 0.0), new GeoPoint(50.0, 0.1)]);

        var request = await Check(new CheckRouteTool(catalog, null, sources, TimeProvider.System),
            new CheckRouteRequest(Polyline: polyline, Vessel: new VesselArguments(AirDraftMeters: 18, RequiredAirGapMeters: 2)));
        Assert.Equal("must_review", Assert.Single(request, f => f.Code == Overhead).Group);

        var host = new CheckRouteTool(catalog, new SpanRoute(airDraft: 18, airGap: 2), sources, TimeProvider.System);
        var fromRoute = await Check(host, new CheckRouteRequest());
        Assert.Equal("must_review", Assert.Single(fromRoute, f => f.Code == Overhead).Group);

        // The request's air draft replaces the route's.
        var replaced = await Check(host, new CheckRouteRequest(Vessel: new VesselArguments(AirDraftMeters: 10)));
        Assert.DoesNotContain(replaced, f => f.Code == Overhead);

        var invalid = await new CheckRouteTool(catalog, null, sources, TimeProvider.System).InvokeAsync(
            new CheckRouteRequest(Polyline: polyline, Vessel: new VesselArguments(AirDraftMeters: -1)), TestContext.Current.CancellationToken);
        Assert.True(invalid.TryGetError(out var error));
        Assert.Contains("airDraftMeters", error.Message, StringComparison.Ordinal);
    }

    private static async Task<IReadOnlyList<CheckRouteFinding>> Check(CheckRouteTool tool, CheckRouteRequest request)
    {
        var result = await tool.InvokeAsync(request, TestContext.Current.CancellationToken);
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error.Message : "");
        return value!.Findings;
    }

    private static IEnumerable<JsonNode?> Overheads(JsonObject json) =>
        json["check"]!["findings"]!.AsArray().Where(f => f!["code"]!.GetValue<string>() == Overhead);

    private (int Exit, JsonObject Json) RunJson(params string[] options)
    {
        var (exit, stdout) = Run([_route, _charts, "--format", "json", "--fail-on", "never", .. options]);
        Assert.True(exit == 0, $"exit {exit}: {stdout}");
        return (exit, JsonNode.Parse(stdout)!.AsObject());
    }

    private static (int Exit, string Stdout) Run(string[] args)
    {
        var original = Console.Out;
        var buffer = new StringWriter();
        Console.SetOut(buffer);
        try
        {
            return (CliApp.Build().Run(["route", "check", .. args]), buffer.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static void WriteSpanCell(string path)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddCurve(
            "SpanFixed",
            [new GeoPosition(49.995, 0.05), new GeoPosition(50.005, 0.05)],
            new FeatureAttribute("verticalClearanceFixed", string.Empty, [FeatureAttribute.Number("verticalClearanceValue", Clearance)]));
        S101DocumentWriter.WriteToFile(path, builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.1.0",
            ApplicationProfile = "1",
            DatasetName = Path.GetFileName(path),
            DatasetTitle = "Synthetic span cell",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        }));
    }

    /// <summary>A host route along the test track, with its own air draft and gap.</summary>
    private sealed class SpanRoute(double airDraft, double airGap) : IPassageRouteProvider
    {
        public Task<ToolResult<PassageRouteSnapshot>> GetRouteAsync(string? routeId, CancellationToken cancellationToken) =>
            Task.FromResult(ToolResult<PassageRouteSnapshot>.Ok(new PassageRouteSnapshot(
                "span",
                "Under the bridge",
                [new PassageRouteLeg([new GeoPosition(50.0, 0.0), new GeoPosition(50.0, 0.1)], LegGeometry.Rhumb, null, null, null, null, "Leg 1 → 2")],
                DateTimeOffset.UnixEpoch,
                AirDraftMeters: airDraft,
                RequiredAirGapMeters: airGap)));
    }
}
