using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// S-101 features with date ranges are drawn at the view time, read in the
/// Local/UTC setting, and count towards "Display Not Real Time" (#1126).
/// </summary>
public sealed class DateDependentDrawingTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour = 12) =>
        new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private sealed class DatedProcessor(params PortrayalTimeInterval[] intervals) : IDatasetProcessor, IDateDependentDatasetProcessor
    {
        public string ProductSpec => "S-101";
        public SpecRef Spec { get; } = new("S-101", default);
        public FeatureInfo? GetFeatureInfo(string featureRef) => null;
        public IEnumerable<FeatureSummary> EnumerateFeatures() => [];
        public IReadOnlyList<PortrayalTimeInterval> PortrayalTimeIntervals { get; set; } = intervals;
    }

    private sealed class PlainProcessor : IDatasetProcessor
    {
        public string ProductSpec => "S-102";
        public SpecRef Spec { get; } = new("S-102", default);
        public FeatureInfo? GetFeatureInfo(string featureRef) => null;
        public IEnumerable<FeatureSummary> EnumerateFeatures() => [];
    }

    private sealed class StubTimeFormat(TimeFormat initial) : ITimeFormatProvider
    {
        public TimeFormat Current { get; private set; } = initial;
        public event Action<TimeFormat>? TimeFormatChanged;

        public void Set(TimeFormat value)
        {
            Current = value;
            TimeFormatChanged?.Invoke(value);
        }
    }

    private sealed class Zoned(TimeZoneInfo zone) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static readonly TimeZoneInfo East = TimeZoneInfo.CreateCustomTimeZone("UTC+1", TimeSpan.FromHours(1), "UTC+1", "UTC+1");

    // Drawn until 30.11.2013.
    private static readonly PortrayalTimeInterval OldScheme =
        new(PortrayalTimeKind.Date, null, "20131130", TimeIntervalClosure.LeSemiInterval);

    private sealed class Fixture
    {
        public FakeDatasetLoaderService Loader { get; } = new();
        public DatasetEntry Chart { get; } = new("/tmp/101AA00X0001.000", "S-101");
        public DatasetEntry Bathymetry { get; } = new("/tmp/102AA00.h5", "S-102");
        public DatedProcessor Processor { get; }
        public TestTime ViewTime { get; } = TestTime.PinnedAt(Utc(2013, 11, 30));
        public StubTimeFormat TimeFormat { get; } = new(Viewer.TimeFormat.Utc);
        public DateDependentDrawingService Service { get; }

        public Fixture(params PortrayalTimeInterval[] intervals)
        {
            Processor = new DatedProcessor(intervals);
            Loader.Processors = new Dictionary<DatasetEntry, IDatasetProcessor>
            {
                [Chart] = Processor,
                [Bathymetry] = new PlainProcessor(),
            };
            Service = new DateDependentDrawingService(Loader, ViewTime.Times, TimeFormat, new Zoned(East), dispatch: null);
        }
    }

    [Fact]
    public void Dated_charts_get_the_view_time_and_count_as_date_dependent()
    {
        var f = new Fixture(OldScheme);

        Assert.Equal(PortrayalTime.At(Utc(2013, 11, 30), TimeZoneInfo.Utc), f.Chart.PortrayalTime);
        Assert.Null(f.Bathymetry.PortrayalTime);
        Assert.True(f.Service.HasDateDependentData);
    }

    [Fact]
    public void A_chart_with_nothing_dated_is_not_date_dependent()
    {
        var f = new Fixture();

        Assert.False(f.Service.HasDateDependentData);
        Assert.NotNull(f.Chart.PortrayalTime);
    }

    [Fact]
    public void Moving_within_the_dates_keeps_the_drawn_time()
    {
        var f = new Fixture(OldScheme);
        var drawn = f.Chart.PortrayalTime;

        f.ViewTime.MoveTo(Utc(2013, 11, 30, 23));
        Assert.Same(drawn, f.Chart.PortrayalTime);

        f.ViewTime.MoveTo(Utc(2013, 12, 1, 0));
        Assert.Equal(Utc(2013, 12, 1, 0), f.Chart.PortrayalTime!.Start);
    }

    [Fact]
    public void Dates_follow_the_local_utc_setting()
    {
        // 23:30 UTC on 30 November is 1 December in the machine's zone.
        var f = new Fixture(OldScheme);
        f.ViewTime.MoveTo(new DateTimeOffset(2013, 11, 30, 23, 30, 0, TimeSpan.Zero));
        var utc = f.Chart.PortrayalTime;

        f.TimeFormat.Set(TimeFormat.Local);

        Assert.NotSame(utc, f.Chart.PortrayalTime);
        Assert.Equal(East, f.Chart.PortrayalTime!.Zone);
    }

    [Fact]
    public void On_load_policy_sets_the_time_for_dated_products_only()
    {
        var f = new Fixture(OldScheme);
        var policy = f.Loader.PortrayalTimeOnLoad!;

        Assert.NotNull(policy(f.Chart, f.Processor, null));
        Assert.Null(policy(f.Bathymetry, new PlainProcessor(), null));
    }

    [Fact]
    public void Changed_is_raised_when_dated_data_arrives_or_leaves()
    {
        var f = new Fixture();
        var raised = 0;
        f.Service.Changed += (_, _) => raised++;

        f.Processor.PortrayalTimeIntervals = [OldScheme];
        f.Loader.RaiseLoaded(f.Chart);
        Assert.True(f.Service.HasDateDependentData);

        f.Loader.Processors = new Dictionary<DatasetEntry, IDatasetProcessor>();
        f.Loader.RaiseRemoved(f.Chart);
        Assert.False(f.Service.HasDateDependentData);
        Assert.Equal(2, raised);
    }

    // A predicted-station-like source: its features are values at a time.
    private sealed class TimedSource : ITimeDependentDynamicSource
    {
        public string Id => "tide-stations";
        public DynamicSourceMetadata Metadata { get; } = new() { DisplayName = "Tide stations", RendererKey = "tides" };
        public IReadOnlyList<DynamicFeature> CurrentFeatures => [];
        public event EventHandler<DynamicFeaturesChanged>? Changed { add { } remove { } }
        public IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time, string? mapId) => [];
    }

    [Fact]
    public void A_time_dependent_live_source_gets_each_maps_time()
    {
        // Split map step 3 §2.7 (#1803): tide stations draw at each pane's own time.
        var time = new TestTime();
        var low = Utc(2026, 11, 29, 8);
        var high = Utc(2026, 11, 29, 14);
        var (one, two) = time.Split(low, high);
        var loader = new FakeDatasetLoaderService();
        var stations = new DatasetEntry("live:tide-stations", "Tide predictions");
        var processor = new DynamicSourceProcessor(new TimedSource(), Services.Tides.TideStationPortrayal.Instance, new SpecRef(SpecName.TidePredictions, default));
        loader.Processors = new Dictionary<DatasetEntry, IDatasetProcessor> { [stations] = processor };
        var service = new DateDependentDrawingService(loader, time.Times, new StubTimeFormat(TimeFormat.Utc), TimeProvider.System, dispatch: null);

        Assert.Equal(low, stations.PortrayalTimeIn(one.Id)!.Start);
        Assert.Equal(high, stations.PortrayalTimeIn(two.Id)!.Start);
        Assert.False(service.HasDateDependentData); // they don't make the display "not real time"
        Assert.NotNull(loader.PortrayalTimeOnLoad!(stations, processor, one.Id));

        // A move within the minute redraws nothing; to another minute, only that map.
        var drawnOne = stations.PortrayalTimeIn(one.Id);
        var drawnTwo = stations.PortrayalTimeIn(two.Id);
        var redrawn = new List<MapViewId>();
        stations.MapPortrayalChanged += (_, map) => redrawn.Add(map);
        time.Times.SetTime(two.Id, high.AddSeconds(20).UtcDateTime);
        Assert.Same(drawnTwo, stations.PortrayalTimeIn(two.Id));
        time.Times.SetTime(two.Id, high.AddMinutes(10).UtcDateTime);
        Assert.Equal(high.AddMinutes(10), stations.PortrayalTimeIn(two.Id)!.Start);
        Assert.Same(drawnOne, stations.PortrayalTimeIn(one.Id));
        Assert.Equal([two.Id], redrawn);
    }
}
