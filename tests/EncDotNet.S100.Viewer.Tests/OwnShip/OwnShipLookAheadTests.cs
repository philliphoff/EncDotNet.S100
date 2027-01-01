using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.Tests.Sonar;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui.Layers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Depth = EncDotNet.S100.Quantities.Depth;
using Length = EncDotNet.S100.Quantities.Length;

namespace EncDotNet.S100.Viewer.Tests.OwnShip;

/// <summary>
/// Own-ship live under-keel clearance, forward chart look-ahead, grounding
/// alerts with sonar deduplication, map overlay, and Own ship panel readout (#2317).
/// </summary>
public sealed class OwnShipLookAheadTests : IDisposable
{
    private const int Mllw = 12;
    private const int LatDatum = 23;

    private static readonly GeoPosition Origin = SonarRig.Start;
    private static readonly DateTimeOffset T0 = SonarRig.T0;

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public OwnShipLookAheadTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
    }

    private static GeoPosition Ahead(double metres) =>
        Wgs84Geodesy.GeodesicDestination(Origin, 0, metres);

    // ── Under-hull UKC & datum honesty ───────────────────────────────────────

    [Fact]
    public void UnderHull_UKC_is_Adjusted_when_chart_and_water_level_datums_match()
    {
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(5.0),
            Squat = Depth.FromMetres(0.5),
            RequiredUkc = Depth.FromMetres(1.0),
            DepthSampler = _ => new ChartedDepth(10.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw, DatasetId: "102TEST"),
            WaterLevelDatum = Mllw,
            WaterLevelMetres = 2.0,
        };
        rig.PushPosition(Origin, speedKnots: 8);
        rig.Service.EvaluateNow();

        var assessment = rig.Service.Current.Assessment;
        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.Adjusted, assessment.UnderHull.Basis);
        Assert.Equal(12.0, assessment.UnderHull.WaterDepth?.TotalMetres ?? 0, 3);
        Assert.Equal(6.5, assessment.UnderHull.Clearance?.TotalMetres ?? 0, 3);
        Assert.Equal(ClearanceBand.Meets, assessment.UnderHull.Band);
        Assert.Empty(assessment.Findings);
    }

    [Fact]
    public void UnderHull_UKC_is_ChartedOnly_when_no_water_level_source_is_loaded()
    {
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(5.0),
            RequiredUkc = Depth.FromMetres(1.0),
            DepthSampler = _ => new ChartedDepth(10.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw, DatasetId: "102TEST"),
            WaterLevelMetres = null,
        };
        rig.PushPosition(Origin, speedKnots: 8);
        rig.Service.EvaluateNow();

        var assessment = rig.Service.Current.Assessment;
        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.ChartedOnly, assessment.UnderHull.Basis);
        Assert.Equal(10.0, assessment.UnderHull.WaterDepth?.TotalMetres ?? 0, 3);
        Assert.Equal(5.0, assessment.UnderHull.Clearance?.TotalMetres ?? 0, 3);
    }

    [Fact]
    public void UnderHull_UKC_withholds_unverified_water_level_conservatively_until_opted_in_and_never_applies_mismatch()
    {
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(5.0),
            RequiredUkc = Depth.FromMetres(1.0),
            DepthSampler = _ => new ChartedDepth(10.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw, DatasetId: "102TEST"),
            WaterLevelDatum = null, // undeclared datum
            WaterLevelMetres = 2.0,
            ApplyUndeclaredDatum = false,
        };
        rig.PushPosition(Origin, speedKnots: 8);
        rig.Service.EvaluateNow();

        // Undeclared water-level datum without opt-in -> conservative static depth.
        var unverified = rig.Service.Current.Assessment;
        Assert.NotNull(unverified);
        Assert.Equal(LiveUkcBasis.DatumUnverified, unverified.UnderHull.Basis);
        Assert.Equal(10.0, unverified.UnderHull.WaterDepth?.TotalMetres ?? 0, 3);
        Assert.Equal(5.0, unverified.UnderHull.Clearance?.TotalMetres ?? 0, 3);

        // Opting in applies the undeclared water level.
        rig.ApplyUndeclaredDatum = true;
        rig.Service.EvaluateNow();
        var optedIn = rig.Service.Current.Assessment;
        Assert.NotNull(optedIn);
        Assert.Equal(LiveUkcBasis.Adjusted, optedIn.UnderHull.Basis);
        Assert.Equal(12.0, optedIn.UnderHull.WaterDepth?.TotalMetres ?? 0, 3);
        Assert.Equal(7.0, optedIn.UnderHull.Clearance?.TotalMetres ?? 0, 3);

        // Explicit datum mismatch is NEVER applied even with opt-in enabled.
        rig.WaterLevelDatum = LatDatum;
        rig.RebuildSources();
        rig.Service.EvaluateNow();
        var mismatched = rig.Service.Current.Assessment;
        Assert.NotNull(mismatched);
        Assert.Equal(LiveUkcBasis.DatumUnverified, mismatched.UnderHull.Basis);
        Assert.Equal(10.0, mismatched.UnderHull.WaterDepth?.TotalMetres ?? 0, 3);
        Assert.Equal(5.0, mismatched.UnderHull.Clearance?.TotalMetres ?? 0, 3);
    }

    [Fact]
    public void Missing_or_non_positive_draft_yields_null_assessment_and_no_alerts()
    {
        using var rig = new LookAheadRig
        {
            Draft = null,
            DepthSampler = _ => new ChartedDepth(2.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw),
            WaterLevelMetres = null,
        };
        rig.PushPosition(Origin, speedKnots: 8);
        rig.StepAndEvaluate(seconds: 20);

        Assert.Null(rig.Service.Current.Assessment);
        Assert.Empty(rig.Service.Current.ActiveAlerts);

        rig.Draft = Depth.Zero;
        rig.StepAndEvaluate(seconds: 5);
        Assert.Null(rig.Service.Current.Assessment);
        Assert.Empty(rig.Service.Current.ActiveAlerts);
    }

    // ── Look-ahead corridor UKC breach + land/wreck hazard detection ─────────

    [Fact]
    public void LookAhead_detects_corridor_UKC_breach_and_raises_debounced_alert()
    {
        var shoal = Ahead(200);
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(3.0),
            RequiredUkc = Depth.FromMetres(1.0),
            DepthSampler = pos => Wgs84Geodesy.GeodesicDistanceMetres(pos, shoal) <= 60
                ? new ChartedDepth(3.4, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw, DatasetId: "102SHOAL")
                : new ChartedDepth(18.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw, DatasetId: "102DEEP"),
            WaterLevelMetres = null,
        };
        rig.PushPosition(Origin, speedKnots: 10);
        rig.Service.EvaluateNow();

        var assessment = rig.Service.Current.Assessment;
        Assert.NotNull(assessment);
        Assert.NotNull(assessment.Corridor);
        Assert.Equal(15.0, assessment.UnderHull.Clearance?.TotalMetres ?? 0, 3);
        var breach = Assert.Single(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadUkcBreach);
        Assert.Equal(LiveUkcSeverity.Critical, breach.Severity);
        Assert.Empty(rig.Service.Current.ActiveAlerts); // DwellToRaise (15 s) not elapsed yet

        rig.StepAndEvaluate(seconds: 16);
        var alert = Assert.Single(rig.Service.Current.ActiveAlerts);
        Assert.Equal(LiveUkcFindingKind.LookAheadUkcBreach, alert.Kind);
        Assert.Equal(LiveUkcSeverity.Critical, alert.Severity);
    }

    [Fact]
    public void LookAhead_detects_charted_land_and_wreck_hazards_in_corridor()
    {
        var wreckPos = Ahead(180);
        var landCenter = Ahead(320);
        var landRing = SquareAround(landCenter, halfSizeMetres: 40);
        var cell = new StubChartCell("101TEST");

        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(4.0),
            RequiredUkc = Depth.FromMetres(1.0),
            DepthSampler = _ => new ChartedDepth(20.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw),
            WaterLevelMetres = null,
            ChartFeatures =
            [
                new RouteChartFeature(
                    RouteChartFeatureKind.Danger,
                    cell,
                    "wreck-1",
                    "Wreck",
                    Surfaces: [],
                    Curves: [])
                {
                    Points = [wreckPos],
                    DepthMeters = 2.0,
                },
                new RouteChartFeature(
                    RouteChartFeatureKind.Land,
                    cell,
                    "land-1",
                    "LandArea",
                    Surfaces: [new SurfacePart(landRing, [])],
                    Curves: []),
            ],
        };
        rig.PushPosition(Origin, speedKnots: 10);
        rig.Service.EvaluateNow();

        var assessment = rig.Service.Current.Assessment;
        Assert.NotNull(assessment);
        Assert.Contains(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadLand && f.Severity == LiveUkcSeverity.Critical);
        Assert.Contains(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadHazard && f.Severity == LiveUkcSeverity.Critical);
    }

    // ── Alert service: Show on chart, Acknowledge, simulated/replayed, sonar dedup ──

    [Fact]
    public void AlertService_surfaces_persistent_alert_with_Show_Acknowledge_and_simulated_prefix()
    {
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(5.0),
            RequiredUkc = Depth.FromMetres(1.5),
            DepthSampler = _ => new ChartedDepth(5.5, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw),
            WaterLevelMetres = null,
            SourceKind = DynamicSourceKind.Simulated,
        };
        var notifications = new NotificationService(new ImmediateUiDispatcher(), rig.Time, new RecordingUrls());
        var announced = new List<string>();
        notifications.Announced += (_, text) => announced.Add(text);
        GeoPosition? centred = null;
        using var alerts = new OwnShipLookAheadAlertService(
            rig.Service,
            sonar: null,
            notifications,
            rig.MarinerSettings,
            pos => centred = pos,
            static a => a(),
            rig.Time);

        rig.PushPosition(Origin, speedKnots: 0);
        rig.StepAndEvaluate(seconds: 16);

        var toast = Assert.Single(notifications.Active);
        Assert.Equal(NotificationSeverity.Error, toast.Severity);
        Assert.Equal("Own ship: under-hull UKC breach", toast.Title);
        Assert.StartsWith("Simulated. ", toast.Message, StringComparison.Ordinal);
        Assert.Contains("Charted only", toast.Message, StringComparison.Ordinal);
        Assert.Single(announced);

        // Two actions: Show on chart (keeps toast) and Acknowledge (acknowledges & dismisses).
        Assert.Equal(2, toast.Actions.Count);
        toast.Actions[0].Command.Execute(null);
        Assert.NotNull(centred);
        Assert.Single(notifications.Active);

        toast.Actions[1].Command.Execute(null);
        Assert.Empty(notifications.Active);
        var acked = Assert.Single(rig.Service.Current.ActiveAlerts);
        Assert.True(acked.IsAcknowledged);

        // Subsequent 1 Hz ticks must not re-show an acknowledged alert.
        rig.StepAndEvaluate(seconds: 5);
        Assert.Empty(notifications.Active);
    }

    [Fact]
    public void AlertService_marks_replayed_source_clearly()
    {
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(5.0),
            RequiredUkc = Depth.FromMetres(1.5),
            DepthSampler = _ => new ChartedDepth(5.5, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw),
            WaterLevelMetres = null,
            SourceKind = DynamicSourceKind.Replayed,
        };
        var notifications = new NotificationService(new ImmediateUiDispatcher(), rig.Time, new RecordingUrls());
        using var alerts = new OwnShipLookAheadAlertService(
            rig.Service,
            sonar: null,
            notifications,
            rig.MarinerSettings,
            static _ => { },
            static a => a(),
            rig.Time);

        rig.PushPosition(Origin, speedKnots: 8);
        rig.StepAndEvaluate(seconds: 16);

        var toast = Assert.Single(notifications.Active);
        Assert.StartsWith("Replayed. ", toast.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AlertService_deduplicates_UKC_breach_within_200m_of_active_sonar_but_still_alerts_for_land_and_distant_shoals()
    {
        using var sonarRig = SonarRig.Running();
        Assert.True(sonarRig.Service.AddSimulatedShoal());
        sonarRig.Run(5);

        var sonarBreach = Assert.Single(
            sonarRig.Service.Current.Report!.Findings,
            f => f.Kind == LookAheadFindingKind.UkcBreach);

        var fakeLookAhead = new FakeOwnShipLookAhead();
        var notifications = new NotificationService(new ImmediateUiDispatcher(), sonarRig.Time, new RecordingUrls());
        using var alerts = new OwnShipLookAheadAlertService(
            fakeLookAhead,
            sonarRig.Service,
            notifications,
            sonarRig.MarinerSettings,
            static _ => { },
            static a => a(),
            sonarRig.Time);

        // 1. Chart LookAheadUkcBreach within 200 m of live sonar UkcBreach -> suppressed!
        var nearbyPos = Wgs84Geodesy.GeodesicDestination(sonarBreach.Position, 90, 50);
        fakeLookAhead.Publish(
            LiveUkcFindingKind.LookAheadUkcBreach,
            LiveUkcSeverity.Critical,
            nearbyPos,
            sonarRig.Time.GetUtcNow());
        Assert.Empty(notifications.Active);

        // 2. Chart LookAheadLand at the very same spot -> NOT suppressed by sonar!
        fakeLookAhead.Publish(
            LiveUkcFindingKind.LookAheadLand,
            LiveUkcSeverity.Critical,
            nearbyPos,
            sonarRig.Time.GetUtcNow());
        var landToast = Assert.Single(notifications.Active);
        Assert.Equal("Own ship: land ahead", landToast.Title);

        // 3. Chart LookAheadUkcBreach > 200 m away (450 m north of sonar shoal) -> NOT suppressed!
        var distantPos = Wgs84Geodesy.GeodesicDestination(sonarBreach.Position, 0, 450);
        fakeLookAhead.Publish(
            LiveUkcFindingKind.LookAheadUkcBreach,
            LiveUkcSeverity.Critical,
            distantPos,
            sonarRig.Time.GetUtcNow());
        var distantToast = Assert.Single(notifications.Active);
        Assert.Equal("Own ship: too little water ahead", distantToast.Title);
    }

    // ── Map overlay ──────────────────────────────────────────────────────────

    [Fact]
    public void Overlay_draws_corridor_and_worst_finding_and_clears_when_disabled()
    {
        var shoal = Ahead(200);
        using var rig = new LookAheadRig
        {
            Draft = Depth.FromMetres(3.0),
            RequiredUkc = Depth.FromMetres(1.0),
            DepthSampler = pos => Wgs84Geodesy.GeodesicDistanceMetres(pos, shoal) <= 60
                ? new ChartedDepth(3.4, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw)
                : new ChartedDepth(18.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw),
            WaterLevelMetres = null,
        };
        var layers = new RecordingLayerCollection();
        var appearance = new StubAppearanceProvider(PaletteType.Day);
        var redraws = 0;

        using var overlay = new OwnShipLookAheadOverlayController(
            layers,
            rig.Service,
            appearance,
            rig.MarinerSettings,
            static a => a(),
            () => redraws++);

        rig.PushPosition(Origin, speedKnots: 10);
        rig.Service.EvaluateNow();

        Assert.Contains(overlay.Layer, layers.Overlays);
        Assert.True(overlay.Layer.Features.Count() >= 2); // corridor outline + finding marker
        Assert.True(redraws > 0);

        // Switching Day -> Dusk -> Night rebuilds cleanly.
        appearance.SetPalette(PaletteType.Night);
        Assert.True(overlay.Layer.Features.Count() >= 2);

        // Disabling look-ahead clears all overlay features.
        rig.Service.IsEnabled = false;
        rig.Service.EvaluateNow();
        Assert.Empty(overlay.Layer.Features);
    }

    // ── Own ship panel live UKC readout & toggle ─────────────────────────────

    [AvaloniaFact]
    public void Panel_shows_live_UKC_basis_status_ShowOnChart_and_persists_toggle()
    {
        var dir = Directory.CreateTempSubdirectory("s100-ownship-ukc-panel-");
        try
        {
            var settings = new ViewerSettingsService(new ViewerSettings
            {
                SettingsFilePath = Path.Combine(dir.FullName, "settings.json"),
                OwnShipOverlayEnabled = true,
            });
            using var provider = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
                Origin.Latitude, Origin.Longitude, Angle.Zero, Speed.FromKnots(10), T0, Angle.Zero));
            var routes = new RoutesService(new ClockViewTime(TimeProvider.System));
            using var follower = new OwnShipRouteFollower(
                routes, provider, provider, provider, () => true, _ => { }, () => { });
            using var mapEditor = new OwnShipMapEditor(
                provider, provider, provider, () => true, _ => { }, () => TimeSpan.FromMinutes(6),
                () => null, () => null, () => { }, () => false, () => { }, static a => a());

            var mariner = new MutableMarinerSettings(MarinerSettings.Default);
            var wreckPos = Ahead(240);
            var cell = new StubChartCell("101TEST");
            List<RouteChartFeature> chartFeatures = [];
            var sources = new RouteCheckSources
            {
                Depth = new FuncDepthSource(_ => new ChartedDepth(10.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw)),
                WaterLevel = new StubWaterLevelSource(Mllw, 2.0),
                Charts = new FuncChartSource(() => chartFeatures, cell),
            };
            var time = new FakeTimeProvider(T0);
            using var lookAhead = new OwnShipLookAheadService(new OwnShipLookAheadEnvironment
            {
                Position = provider,
                Geometry = new StubHull(),
                IsOwnShipOn = () => settings.OwnShipOverlayEnabled,
                Charts = () => sources,
                ApplyUndeclaredDatum = () => false,
                Draft = () => Depth.FromMetres(5.0),
                Squat = () => Depth.FromMetres(0.5),
                RequiredUkc = () => Depth.FromMetres(1.0),
                SafetyContour = () => Depth.FromMetres(8.0),
                GetEnabled = () => settings.OwnShipLookAheadEnabled,
                SetEnabled = value => settings.OwnShipLookAheadEnabled = value,
                Post = static a => a(),
                Time = time,
                Logger = NullLogger<OwnShipLookAheadService>.Instance,
            });

            GeoPosition? centred = null;
            using var vm = new OwnShipPanelViewModel(provider, provider, provider, settings, new OwnShipPanelServices
            {
                Picker = new OwnShipMapPicker(new MapToolController(), provider),
                MapEditor = mapEditor,
                ViewCentre = () => Origin,
                RouteStart = () => null,
                SelectedWaypoint = () => null,
                SelectedVessel = () => null,
                VesselLink = new StubVesselLink(),
                RouteFollower = follower,
                OpenVesselSettings = () => { },
                LookAhead = lookAhead,
                Mariner = mariner,
                CentreOn = pos => centred = pos,
            });

            lookAhead.EvaluateNow();
            using var host = ViewHost.Show(new OwnShipPanelView { DataContext = vm }, width: 340, height: 1300);

            Assert.Equal("UKC 6.5 m", host.Find<TextBlock>("OwnShip.LookAhead.Ukc").Text);
            Assert.Equal("Adjusted", host.Find<TextBlock>("OwnShip.LookAhead.Basis").Text);
            Assert.Equal("Clear", host.Find<TextBlock>("OwnShip.LookAhead.Status").Text);
            Assert.False(host.IsShown("OwnShip.LookAhead.ShowFinding"));

            // Switching depth unit to Feet updates the readout immediately.
            mariner.Update(mariner.Current with { DepthUnit = DepthUnit.Feet });
            host.Settle();
            Assert.Contains("ft", host.Find<TextBlock>("OwnShip.LookAhead.Ukc").Text, StringComparison.Ordinal);

            // Adding a charted wreck ahead surfaces status + Show on chart button.
            chartFeatures.Add(new RouteChartFeature(
                RouteChartFeatureKind.Danger, cell, "wreck-1", "Wreck", [], [])
            {
                Points = [wreckPos],
                DepthMeters = 2.0,
            });
            sources = new RouteCheckSources
            {
                Depth = sources.Depth,
                WaterLevel = sources.WaterLevel,
                Charts = new FuncChartSource(() => chartFeatures, cell),
            };
            lookAhead.EvaluateNow();
            host.Settle();

            Assert.StartsWith("Hazard in ", host.Find<TextBlock>("OwnShip.LookAhead.Status").Text, StringComparison.Ordinal);
            Assert.True(host.IsShown("OwnShip.LookAhead.ShowFinding"));
            host.Click(host.Find<Button>("OwnShip.LookAhead.ShowFinding"));
            Assert.NotNull(centred);

            // Toggling chart look-ahead off updates settings and hides UKC readout.
            var toggle = host.Find<ToggleSwitch>("OwnShip.LookAhead.Toggle");
            Assert.True(toggle.IsChecked);
            host.Click(toggle);
            lookAhead.EvaluateNow();
            host.Settle();

            Assert.False(settings.OwnShipLookAheadEnabled);
            Assert.True(host.IsShown("OwnShip.LookAhead.Off"));
            Assert.False(host.IsShown("OwnShip.LookAhead.Ukc"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ── DI wiring & operational clock ────────────────────────────────────────

    [AvaloniaFact]
    public async Task App_DI_resolves_look_ahead_services_with_operational_clock()
    {
        var dataDir = Directory.CreateTempSubdirectory("viewer-ownship-lookahead-di-").FullName;
        App.StartupOptions = new ViewerCommandSettings { DataDir = dataDir };
        try
        {
            await using var services = Assert.IsType<ServiceProvider>(App.ConfigureServices());
            var operational = services.GetRequiredService<AdjustableTimeProvider>();

            var lookAhead = services.GetRequiredService<IOwnShipLookAhead>();
            var alertService = services.GetRequiredService<OwnShipLookAheadAlertService>();

            Assert.NotNull(lookAhead);
            Assert.NotNull(alertService);
            Assert.Same(operational, ClockOf(lookAhead));
            Assert.Same(operational, ClockOf(alertService));
        }
        finally
        {
            App.StartupOptions = null;
            try { Directory.Delete(dataDir, recursive: true); }
            catch (IOException) { }
        }
    }

    private static object? ClockOf(object service) =>
        Assert.Single(
            service.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
            field => field.FieldType == typeof(TimeProvider)).GetValue(service);

    private static GeoPosition[] SquareAround(GeoPosition center, double halfSizeMetres)
    {
        var n = Wgs84Geodesy.GeodesicDestination(center, 0, halfSizeMetres);
        var s = Wgs84Geodesy.GeodesicDestination(center, 180, halfSizeMetres);
        var e = Wgs84Geodesy.GeodesicDestination(center, 90, halfSizeMetres);
        var w = Wgs84Geodesy.GeodesicDestination(center, 270, halfSizeMetres);
        return
        [
            new GeoPosition(n.Latitude, w.Longitude),
            new GeoPosition(n.Latitude, e.Longitude),
            new GeoPosition(s.Latitude, e.Longitude),
            new GeoPosition(s.Latitude, w.Longitude),
            new GeoPosition(n.Latitude, w.Longitude),
        ];
    }

    // ── Test rig & stubs ─────────────────────────────────────────────────────

    private sealed class LookAheadRig : IDisposable
    {
        private readonly StubChartCell _cell = new("101TEST");
        private RouteCheckSources _sources;

        public LookAheadRig()
        {
            _sources = BuildSources();
            Service = new OwnShipLookAheadService(new OwnShipLookAheadEnvironment
            {
                Position = Position,
                Geometry = new StubHull(),
                IsOwnShipOn = () => IsOwnShipOn,
                Charts = () => _sources,
                ApplyUndeclaredDatum = () => ApplyUndeclaredDatum,
                Draft = () => Draft,
                Squat = () => Squat,
                RequiredUkc = () => RequiredUkc,
                SafetyContour = () => SafetyContour,
                GetEnabled = () => IsEnabled,
                SetEnabled = v => IsEnabled = v,
                Post = static a => a(),
                Time = Time,
                Logger = NullLogger<OwnShipLookAheadService>.Instance,
            });
        }

        public FakeTimeProvider Time { get; } = new(T0);

        public ConfigurablePositionProvider Position { get; } = new();

        public SonarRig.Mariner MarinerSettings { get; } = new();

        public bool IsOwnShipOn { get; set; } = true;

        public bool IsEnabled { get; set; } = true;

        public bool ApplyUndeclaredDatum { get; set; }

        public Depth? Draft { get; set; } = Depth.FromMetres(3.0);

        public Depth Squat { get; set; } = Depth.Zero;

        public Depth? RequiredUkc { get; set; } = Depth.FromMetres(1.0);

        public Depth? SafetyContour { get; set; } = Depth.FromMetres(8.0);

        public DynamicSourceKind SourceKind
        {
            get => Position.Kind;
            set => Position.Kind = value;
        }

        public Func<GeoPosition, ChartedDepth?> DepthSampler { get; set; } =
            _ => new ChartedDepth(20.0, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw);

        public int? WaterLevelDatum { get; set; } = Mllw;

        public double? WaterLevelMetres { get; set; } = 2.0;

        public IReadOnlyList<RouteChartFeature> ChartFeatures { get; set; } = [];

        public OwnShipLookAheadService Service { get; }

        public void RebuildSources() => _sources = BuildSources();

        public void PushPosition(GeoPosition pos, double speedKnots = 10, double headingDeg = 0)
        {
            RebuildSources();
            Position.Push(new OwnShipPosition(
                pos.Latitude,
                pos.Longitude,
                Angle.FromDegrees(headingDeg),
                Speed.FromKnots(speedKnots),
                Time.GetUtcNow(),
                Angle.FromDegrees(headingDeg)));
        }

        public void StepAndEvaluate(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                Time.Advance(TimeSpan.FromSeconds(1));
                Service.EvaluateNow();
            }
        }

        private RouteCheckSources BuildSources() => new()
        {
            Depth = new FuncDepthSource(pos => DepthSampler(pos)),
            WaterLevel = WaterLevelMetres is { } h ? new StubWaterLevelSource(WaterLevelDatum, h) : null,
            Charts = ChartFeatures.Count > 0 ? new FuncChartSource(() => ChartFeatures, _cell) : null,
        };

        public void Dispose() => Service.Dispose();
    }

    private sealed class ConfigurablePositionProvider : IOwnShipPositionProvider
    {
        public OwnShipPosition? Current { get; private set; }

        public bool IsSimulated => Kind == DynamicSourceKind.Simulated;

        public DynamicSourceKind Kind { get; set; } = DynamicSourceKind.Simulated;

        public event EventHandler<OwnShipPosition>? Updated;

        public void Push(OwnShipPosition fix)
        {
            Current = fix;
            Updated?.Invoke(this, fix);
        }
    }

    private sealed class StubHull : IOwnShipVesselGeometryProvider
    {
        public DynamicVesselGeometry? Current { get; } = new()
        {
            LengthMetres = 50,
            BeamMetres = 10,
            BowOffsetMetres = 25,
            PortOffsetMetres = 5,
        };

        public event EventHandler? Changed { add { } remove { } }
    }

    private sealed class FuncDepthSource(Func<GeoPosition, ChartedDepth?> sample) : IChartedDepthSource
    {
        public double? FinestGridSpacingMeters(BoundingBox extent) => 4;

        public ChartedDepth? Sample(GeoPosition position) => sample(position);

        public ChartedDepth? SampleBathymetry(GeoPosition position) =>
            sample(position) is { Kind: ChartedDepthKind.Bathymetry } d ? d : null;
    }

    private sealed class StubWaterLevelSource(int? datum, double heightMetres) : IWaterLevelSource
    {
        public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position) => [new Series(datum, heightMetres)];

        private sealed class Series(int? datum, double heightMetres) : IWaterLevelSeries
        {
            public WaterLevelSourceInfo Source { get; } = new("104TEST", WaterLevelSourceKind.Grid, datum);

            public DateTime Start => T0.UtcDateTime.AddDays(-1);

            public DateTime End => T0.UtcDateTime.AddDays(1);

            public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(heightMetres, utc);

            public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) => [start, end];
        }
    }

    private sealed class StubChartCell(string id) : RouteChartCell(id)
    {
        public override CellRank? Rank => null;

        public override bool Covers(GeoPosition position) => true;
    }

    private sealed class FuncChartSource(Func<IReadOnlyList<RouteChartFeature>> features, RouteChartCell cell) : IRouteChartSource
    {
        public IReadOnlyList<RouteChartCell> CellsNear(BoundingBox extent) => [cell];

        public IReadOnlyList<RouteChartFeature> FeaturesInCorridor(
            IReadOnlyList<GeoPosition> corridor,
            BoundingBox extent,
            RouteChartQuery query) => features();
    }

    private sealed class FakeOwnShipLookAhead : IOwnShipLookAhead
    {
        public OwnShipLookAheadSnapshot Current { get; private set; } = new()
        {
            IsEnabled = true,
            IsOwnShipOn = true,
            SourceKind = DynamicSourceKind.Simulated,
        };

        public bool IsEnabled { get; set; } = true;

        public event EventHandler? Changed;

        public void EvaluateNow() { }

        public bool Acknowledge(LiveUkcAlertKey key) => true;

        public void Publish(LiveUkcFindingKind kind, LiveUkcSeverity severity, GeoPosition pos, DateTimeOffset now)
        {
            var alert = new LiveUkcAlert
            {
                AlertKey = new LiveUkcAlertKey(OwnShipSource.FeatureId, kind),
                VesselId = OwnShipSource.FeatureId,
                Kind = kind,
                Severity = severity,
                EnteredAt = now,
                RaisedAt = now,
                UpdatedAt = now,
                Finding = new LiveUkcFinding
                {
                    Kind = kind,
                    Severity = severity,
                    Position = pos,
                    Bearing = Angle.Zero,
                    Range = Length.FromMetres(130),
                    DistanceAlong = Length.FromMetres(130),
                    TimeToReach = TimeSpan.FromSeconds(25),
                    Clearance = Length.FromMetres(0.2),
                    RequiredUkc = Depth.FromMetres(1.0),
                    Basis = LiveUkcBasis.Adjusted,
                    Summary = "Test finding",
                },
            };
            Current = Current with { ActiveAlerts = [alert] };
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class RecordingLayerCollection : IMapLayerCollection
    {
        public List<ILayer> Overlays { get; } = [];

        public void SetBasemapLayer(ILayer? layer) { }

        public void AddOverlayLayer(ILayer layer) => Overlays.Add(layer);

        public void RemoveOverlayLayer(ILayer layer) => Overlays.Remove(layer);

        public void AddRouteLayer(ILayer layer) { }

        public void RemoveRouteLayer(ILayer layer) { }

        public void AddToolLayer(ILayer layer) { }

        public void RemoveToolLayer(ILayer layer) { }
    }

    private sealed class StubAppearanceProvider(PaletteType palette) : IMeasureOverlayAppearanceProvider
    {
        public MeasureOverlayAppearance Current { get; private set; } = MeasureOverlayAppearance.Default with { Palette = palette };

        public event EventHandler? Changed;

        public void SetPalette(PaletteType palette)
        {
            Current = Current with { Palette = palette };
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class MutableMarinerSettings(MarinerSettings initial) : IMarinerSettingsProvider
    {
        public MarinerSettings Current { get; private set; } = initial;

        public event Action<MarinerSettings>? Changed;

        public void Update(MarinerSettings next)
        {
            Current = next;
            Changed?.Invoke(next);
        }
    }

    private sealed class StubVesselLink : IOwnShipVesselLink
    {
        public HelmVesselStatus? Status => null;

        public event EventHandler? Changed { add { } remove { } }

        public PirateFollowOutcome Engage(uint mmsi, HelmVesselMode mode) => default;

        public void Release() { }
    }
}
