using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// A <see cref="VoyageRiskService"/> over <see cref="VoyageRig"/>, with MV
/// AURORA assigned the route and S-124 warnings a test puts on it. Another
/// route is active, as the vessel's route needn't be.
/// </summary>
internal sealed class VoyageRiskRig : IAsyncDisposable
{
    private readonly Dictionary<DatasetEntry, IDatasetProcessor> _processors = [];

    /// <param name="post">Runs a result on the UI thread; <see langword="null"/> for <see cref="PassageCheckFixture.SerialPost"/>.</param>
    /// <param name="catalog">The loaded charts; <see langword="null"/> for none.</param>
    public VoyageRiskRig(Action<Action>? post = null, IDatasetCatalog? catalog = null)
    {
        post ??= PassageCheckFixture.SerialPost;
        Voyage = new VoyageRig();
        Warnings = new NavigationalWarningsService(
            Loader, datasets: null, sources: null, seen: new NavigationalWarningSeenStore(null), clock: Voyage.Traffic.Clock,
            ownShip: null, activeRoute: null, classifications: new NavigationalWarningClassificationStore(null));
        catalog ??= new PassageCheckFixture.FixedCatalog([]);
        Check = new PassageCheckService(
            Routes, catalog, post, Weather, PassageCheckFixture.NewSources(),
            PassageCheckService.BuiltInChecks, new PanelRouteWarningSource(Warnings), mariner: null, options: null, debounce: TimeSpan.Zero);
        Findings = new RouteFindingsService(
            Check, Routes, catalog, viewport: null, mariner: null,
            timeFormat: new TestStationCharts.FixedTimeFormat(TimeFormat.Utc), warnings: Warnings);
        Risks = new VoyageRiskService(Voyage.Service, Check, Findings, Voyage.Traffic.Clock, post);
        Route.SetPassageValue(RoutePassageField.Speed, 12);
        Voyage.Service.Assign(VoyageRig.Aurora, Route);
        Other = Routes.Routes.CreateRoute("Another route");
        Other.AppendWaypoint(new GeoPosition(10, 10));
        Other.AppendWaypoint(new GeoPosition(10, 11));
        Routes.Routes.SetActiveRoute(Other);
    }

    public VoyageRig Voyage { get; }

    public FakeDatasetLoaderService Loader { get; } = new();

    public NavigationalWarningsService Warnings { get; }

    public FixedWeatherLimits Weather { get; } = new();

    public PassageCheckService Check { get; }

    public RouteFindingsService Findings { get; }

    public VoyageRiskService Risks { get; }

    public RoutesService Routes => Voyage.Traffic.Routes;

    public Route Route => Voyage.Route;

    public Route Other { get; }

    public VoyageRiskDelta Delta => Assert.IsType<VoyageRisk>(Risks.RiskOf(VoyageRig.Aurora)).Delta;

    public string? Summary => Risks.SummaryOf(VoyageRig.Aurora)?.Text;

    /// <summary>A place on the second leg, the east-going one.</summary>
    public static GeoPosition OnSecondLeg(double nauticalMiles) =>
        RouteTrafficFixture.At(RouteTrafficFixture.Turn, 90, nauticalMiles);

    /// <summary>A place on the first leg, the north-going one.</summary>
    public static GeoPosition OnFirstLeg(double nauticalMiles) =>
        RouteTrafficFixture.At(RouteTrafficFixture.Start, 0, nauticalMiles);

    /// <summary>Loads a dataset with one warning in force now, at a place.</summary>
    public void AddWarning(string number, GeoPosition at)
    {
        var from = RouteTrafficFixture.T0.AddDays(-1);
        var entry = new DatasetEntry($"/tmp/{number.Replace('/', '-')}.gml", "S-124");
        _processors[entry] = new Processor(new NavigationalWarningInfo
        {
            Series = "NAVAREA XII",
            Number = number,
            WarningType = "Drifting hazard",
            GeneralArea = "Puget Sound",
            Issuer = "Test",
            PublicationTime = from,
            Validity = [new NavigationalWarningValidity(from, from.AddDays(10))],
            Texts = [new NavigationalWarningText("eng", number)],
        }, at);
        Loader.Processors = new Dictionary<DatasetEntry, IDatasetProcessor>(_processors);
        Loader.RaiseLoaded(entry);
    }

    /// <summary>Lets time pass, reports the vessel and waits for the checks that start.</summary>
    public async Task ReportAsync(TimeSpan later, GeoPosition position, double course, double knots = 12)
    {
        Voyage.Traffic.Clock.Advance(later);
        PassageCheckFixture.Serially(() => Voyage.Report(position, course, knots));
        await Risks.WhenIdle();
    }

    public async ValueTask DisposeAsync()
    {
        Risks.Dispose();
        Findings.Dispose();
        Check.Dispose();
        await Voyage.DisposeAsync();
    }

    private sealed class Processor(NavigationalWarningInfo warning, GeoPosition at) : IDatasetProcessor
    {
        public string ProductSpec => "S-124";

        public SpecRef Spec { get; } = new("S-124", default);

        public FeatureInfo? GetFeatureInfo(string featureRef) => null;

        public IEnumerable<FeatureSummary> EnumerateFeatures() => [];

        public IReadOnlyList<NavigationalWarningFeature> GetNavigationalWarnings() => [new("part.0", 0, warning)];

        public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal) => new()
        {
            Primitive = S100GeometryType.Point,
            Points = [at],
        };
    }
}
