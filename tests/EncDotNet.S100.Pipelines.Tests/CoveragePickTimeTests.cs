using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Testing.Scenarios.Hdf5;
using static EncDotNet.S100.TestSupport.GribFixtures;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Coverage picks are stateless (#1796, split map step 3 slice 0b): two map
/// panes can show one processor at two times, and renders are serialised per
/// processor but picks aren't. A pick at time A while a render at time B runs
/// gets A's value, for S-104, S-111 and the weather grids.
/// </summary>
public sealed class CoveragePickTimeTests : IDisposable
{
    private static readonly ProjNetCrsTransformFactory Transforms = new();

    // Every fixture's grid starts at 50°N 1°W, 0.01° a cell; this is cell (0,0).
    private const double Latitude = 50.005;
    private const double Longitude = -0.995;

    private static readonly DateTime StepA = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime StepB = StepA.AddMinutes(20);

    private readonly string _dir = Directory.CreateTempSubdirectory("coverage-pick-time-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task An_S104_pick_at_one_time_during_renders_at_another_gets_its_own_time()
    {
        var path = Path.Combine(_dir, "s104.h5");
        S104FixtureBuilder.WriteTimeSeries(
            path,
            new S104FixtureBuilder.GridGeoreference(50.0, -1.0, 0.01, 0.01, 2, 2),
            [("20260101T000000Z", Level(1.0f)), ("20260101T002000Z", Level(3.0f))],
            new Dictionary<string, object>
            {
                ["productSpecification"] = "INT.IHO.S-104.2.0",
                ["horizontalCRS"] = 4326,
                ["issueDate"] = "20260101",
            });
        var processor = new S104DatasetProcessor(path, Transforms);

        await PickWhileRendering(
            render: () => processor.BuildCoveragePortrayalAsync(new RenderContext { TimeStep = StepB }, Ct),
            pick: () => Value(processor.GetCoverageInfo(Latitude, Longitude, StepA), "waterLevelHeight"),
            expected: "1");

        Assert.Equal("3", Value(processor.GetCoverageInfo(Latitude, Longitude, StepB), "waterLevelHeight"));

        static S104FixtureBuilder.SpecRow[] Level(float height) =>
            [.. Enumerable.Repeat(new S104FixtureBuilder.SpecRow { WaterLevelHeight = height, WaterLevelTrend = 3 }, 4)];
    }

    [Fact]
    public async Task An_S111_pick_at_one_time_during_renders_at_another_gets_its_own_time()
    {
        var path = Path.Combine(_dir, "s111.h5");
        S111FixtureBuilder.WriteMultiStepFile(
            path,
            [Speed(1.0f), Speed(3.0f)],
            numLat: 2,
            numLon: 2,
            dateTimeOfFirstRecord: "20260101T00:00:00Z",
            timeRecordInterval: 1200);
        using var catalogues = S111TestCatalogues.Create();
        // A gridded S-111 processor keeps the file open for lazy step reads
        // until it is disposed; Windows can't delete the file before then.
        using var processor = new S111DatasetProcessor(path, catalogues, Transforms);

        await PickWhileRendering(
            render: () => processor.BuildCoveragePortrayalAsync(new RenderContext { TimeStep = StepB }, Ct),
            pick: () => Value(processor.GetCoverageInfo(Latitude, Longitude, StepA), "surfaceCurrentSpeed"),
            expected: "1");

        Assert.Equal("3", Value(processor.GetCoverageInfo(Latitude, Longitude, StepB), "surfaceCurrentSpeed"));

        static S111FixtureBuilder.SpecRow[] Speed(float speed) =>
            [.. Enumerable.Repeat(new S111FixtureBuilder.SpecRow { SurfaceCurrentSpeed = speed, SurfaceCurrentDirection = 90f }, 4)];
    }

    [Fact]
    public async Task A_weather_pick_at_one_time_during_renders_at_another_gets_its_own_time()
    {
        using var processor = new GribDatasetProcessor(Fixture(WaveFilter), Transforms);
        var (latitude, longitude) = CropPoint(566);
        string? Pick(DateTime time) => Value(processor.GetCoverageInfo(latitude, longitude, time), "timePoint");

        await PickWhileRendering(
            render: () => processor.BuildCoveragePortrayalAsync(new RenderContext { TimeStep = Run.AddHours(6) }, Ct),
            pick: () => Pick(Run),
            expected: Run.ToString("u", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_weather_source_keeps_two_decoded_steps_for_each_of_two_panes() =>
        Assert.Equal(4, EncDotNet.S100.Datasets.Weather.WeatherCoverageSource.DefaultCacheCapacity);

    private static string? Value(FeatureInfo? info, string code) =>
        info?.Attributes.FirstOrDefault(a => a.Code == code)?.RawValue;

    // Renders at one time on another thread, as a second map pane would, and
    // picks at the other time until both have run many times side by side.
    private static async Task PickWhileRendering(Func<Task> render, Func<string?> pick, string expected)
    {
        using var stop = new CancellationTokenSource();
        int renders = 0;
        var rendering = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await render();
                Interlocked.Increment(ref renders);
            }
        }, Ct);

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            int picks = 0;
            while ((Volatile.Read(ref renders) < 25 || picks < 500) && DateTime.UtcNow < deadline)
            {
                Assert.Equal(expected, pick());
                picks++;
            }

            Assert.True(Volatile.Read(ref renders) > 0, "No render ran beside the picks.");
        }
        finally
        {
            stop.Cancel();
            await rendering;
        }
    }
}
