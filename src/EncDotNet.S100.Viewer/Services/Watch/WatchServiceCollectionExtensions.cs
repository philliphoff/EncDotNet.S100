using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using Mapsui;
using Mapsui.Projections;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>Registers the shore watch: its areas' state and drawing, the encounters, reports and anchored vessels in them, map menu, Layer stack row, AIS subscription and the Watch panel.</summary>
internal static class WatchServiceCollectionExtensions
{
    /// <summary>The Watch activity tab's id.</summary>
    public const string PanelId = "Watch";

    /// <summary>Registers the watch's services and the Watch panel's view model.</summary>
    /// <param name="services">SoundCharts' services.</param>
    public static IServiceCollection AddWatch(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(sp => new WatchAreaState(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton(sp => new ChartWatchFeatures(sp.GetRequiredService<ViewerDatasetCatalog>()));
        services.AddSingleton(sp => new ChartComplianceZones(sp.GetRequiredService<ViewerDatasetCatalog>()));
        services.AddSingleton(sp =>
        {
            var features = sp.GetRequiredService<ChartWatchFeatures>();
            return new WatchAreaEditor(sp.GetRequiredService<WatchAreaState>(), features.SuggestLimits, features.AddReportingLines);
        });
        services.AddSingleton(sp =>
        {
            var features = sp.GetRequiredService<ChartWatchFeatures>();
            var workflow = new WatchAreaWorkflow(
                sp.GetRequiredService<WatchAreaState>(),
                () => features.Current,
                sp.GetService<INotificationService>());
            // Watching an area shows it in the Watch panel's Areas tab; Object information stays open on the right.
            workflow.Watched += (_, id) =>
            {
                sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(PanelId);
                sp.GetRequiredService<WatchPanelViewModel>().ShowArea(id);
            };
            return workflow;
        });

        // Each area is asked of the AIS inputs whatever the view shows, never zoom-gated.
        services.AddSingleton<ISourceHostExtension>(sp => new WatchAreaSubscription(sp.GetRequiredService<WatchAreaState>()));
        services.AddSingleton<ILayerStackOverlay>(sp => new WatchAreaLayerStackEntry(sp.GetRequiredService<WatchAreaState>(), UiThread.Post));
        services.AddSingleton<IMapMenuContributor>(sp => new WatchMapMenu(
            sp.GetRequiredService<WatchAreaEditor>(),
            () => sp.GetRequiredService<ShellLayoutViewModel>() is { IsLeftDockShown: true, SelectedLeftTab.Id: PanelId }));

        services.AddSingleton(sp => new WatchEncounterService(
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetRequiredService<WatchAreaState>(),
            sp.GetOperationalTime()));
        services.AddSingleton(sp => new WatchReportingService(
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetRequiredService<WatchAreaState>(),
            sp.GetOperationalTime(),
            UiThread.Post));
        // The charts are looked up when first read: the catalogue's vessels are
        // drawn with the alerts, so asking for it here would never return.
        services.AddSingleton(sp => new WatchAnchorService(
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetRequiredService<WatchAreaState>(),
            () => sp.GetRequiredService<ChartWatchFeatures>().Current,
            sp.GetOperationalTime(),
            static read => _ = Task.Run(read),
            UiThread.Post));
        services.AddSingleton(sp => new WatchComplianceService(
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetRequiredService<WatchAreaState>(),
            () => sp.GetRequiredService<ChartComplianceZones>().Current,
            sp.GetOperationalTime(),
            static read => _ = Task.Run(read),
            UiThread.Post,
            sp.GetService<FleetState>(),
            sp.GetRequiredService<WatchReportingService>().Log,
            sp.GetRequiredService<ViewerSettingsService>(),
            options: null,
            ukcSources: () => sp.GetRequiredService<RouteCheckSourceCache>().Get(sp.GetRequiredService<ViewerDatasetCatalog>().Datasets),
            applyUndeclaredDatum: () => sp.GetRequiredService<ViewerSettingsService>().WaterLevelApplyUndeclaredDatum));
        services.AddSingleton<IWatchCompliance>(sp => sp.GetRequiredService<WatchComplianceService>());
        services.AddSingleton<SelectedComplianceViolation>();
        services.AddSingleton(sp => new WatchComplianceDrawing(
            sp.GetRequiredService<IWatchCompliance>(),
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<SelectedComplianceViolation>()));
        services.AddSingleton(sp => new WatchComplianceViewModel(
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<IWatchCompliance>(),
            sp.GetRequiredService<SelectedComplianceViolation>(),
            new WatchComplianceServices
            {
                Areas = sp.GetRequiredService<WatchAreaState>(),
                Vessels = sp.GetRequiredService<WatchVessels>(),
                VesselSelection = sp.GetRequiredService<SelectedVessel>(),
                TimeFormat = sp.GetRequiredService<ITimeFormatProvider>(),
                Time = sp.GetOperationalTime(),
                CenterOn = position => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                    ?.CenterOn(position.Latitude, position.Longitude),
                ZoomToBounds = bounds =>
                {
                    var (west, south) = SphericalMercator.FromLonLat(bounds.WestLongitude, bounds.SouthLatitude);
                    var (east, north) = SphericalMercator.FromLonLat(bounds.EastLongitude, bounds.NorthLatitude);
                    sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                        ?.ZoomToExtent(new MRect(west, south, east, north).Grow((east - west) * 0.1, (north - south) * 0.1));
                },
            }));
        services.AddSingleton(sp => new WatchAnchorDrawing(
            sp.GetRequiredService<WatchAnchorService>(),
            sp.GetRequiredService<WatchAreaState>(),
            sp.GetRequiredService<SelectedVessel>()));
        services.AddSingleton(sp => new WatchAnchoredViewModel(
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<WatchAnchorService>(),
            new WatchAnchoredServices
            {
                Areas = sp.GetRequiredService<WatchAreaState>(),
                Vessels = sp.GetRequiredService<WatchVessels>(),
                Selection = sp.GetRequiredService<SelectedVessel>(),
                TimeFormat = sp.GetRequiredService<ITimeFormatProvider>(),
                Time = sp.GetOperationalTime(),
                CenterOn = position => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                    ?.CenterOn(position.Latitude, position.Longitude),
            }));
        services.AddSingleton<IWatchReports>(sp => sp.GetRequiredService<WatchReportingService>());
        services.AddSingleton(sp => new WatchVessels(
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetRequiredService<VesselTagState>()));
        services.AddSingleton<SelectedEncounter>();
        services.AddSingleton(sp => new WatchEncounterDrawing(
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<SelectedEncounter>(),
            sp.GetRequiredService<ITimeFormatProvider>()));
        services.AddSingleton(sp => new WatchEncountersViewModel(
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<WatchEncounterService>(),
            sp.GetRequiredService<SelectedEncounter>(),
            new WatchEncountersServices
            {
                Vessels = sp.GetRequiredService<WatchVessels>(),
                TimeFormat = sp.GetRequiredService<ITimeFormatProvider>(),
                Time = sp.GetOperationalTime(),
                Post = UiThread.Post,
                CenterOn = position => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                    ?.CenterOn(position.Latitude, position.Longitude),
            }));

        services.AddSingleton(sp => new WatchReportsViewModel(
            sp.GetRequiredService<WatchReportingService>(),
            new WatchReportsServices
            {
                Areas = sp.GetRequiredService<WatchAreaState>(),
                Alerts = sp.GetRequiredService<ITrafficAlertService>(),
                Vessels = sp.GetRequiredService<WatchVessels>(),
                Selection = sp.GetRequiredService<SelectedVessel>(),
                TimeFormat = sp.GetRequiredService<ITimeFormatProvider>(),
                Time = sp.GetOperationalTime(),
                CenterOn = position => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                    ?.CenterOn(position.Latitude, position.Longitude),
                PickExportFile = name =>
                    sp.GetRequiredService<ViewerSettings>().McpTestHooks
                    && Environment.GetEnvironmentVariable(RouteDialogs.TestSaveVariable) is { Length: > 0 } path
                        ? Task.FromResult<string?>(path)
                        : sp.GetRequiredService<IFileDialogService>().SaveTrafficLogAsync(MainTopLevel(), name),
                Notifications = sp.GetService<INotificationService>(),
                Post = UiThread.Post,
            }));

        services.AddSingleton(sp => new WatchPanelViewModel(
            sp.GetRequiredService<WatchAreaState>(),
            sp.GetRequiredService<WatchEncountersViewModel>(),
            sp.GetRequiredService<WatchReportsViewModel>(),
            sp.GetRequiredService<WatchAnchoredViewModel>(),
            new WatchPanelActions
            {
                Editor = sp.GetRequiredService<WatchAreaEditor>(),
                AddChartLines = sp.GetRequiredService<ChartWatchFeatures>().AddReportingLines,
                Warnings = sp.GetRequiredService<NavigationalWarningsViewModel>(),
                PickOnChart = () => sp.GetRequiredService<MapToolsViewModel>().IsPickModeActive = true,
                ShowArea = area =>
                {
                    var (west, south) = SphericalMercator.FromLonLat(area.Bounds.WestLongitude, area.Bounds.SouthLatitude);
                    var (east, north) = SphericalMercator.FromLonLat(area.Bounds.EastLongitude, area.Bounds.NorthLatitude);
                    sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                        ?.ZoomToExtent(new MRect(west, south, east, north).Grow((east - west) * 0.1, (north - south) * 0.1));
                },
            },
            UiThread.Post,
            sp.GetRequiredService<WatchComplianceViewModel>()));
        return services;
    }

    private static TopLevel? MainTopLevel() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } ? window : null;
}
