using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using Mapsui;
using Mapsui.Projections;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>Registers the shore watch: its areas' state and drawing, the encounters in them, map menu, Layer stack row, AIS subscription and the Watch panel.</summary>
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
        services.AddSingleton(sp =>
        {
            var features = sp.GetRequiredService<ChartWatchFeatures>();
            return new WatchAreaEditor(sp.GetRequiredService<WatchAreaState>(), features.SuggestLimits);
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
            sp.GetRequiredService<TimeProvider>()));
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
                Session = sp.GetRequiredService<AisLayerSession>(),
                Tags = sp.GetRequiredService<VesselTagState>(),
                TimeFormat = sp.GetRequiredService<ITimeFormatProvider>(),
                Time = sp.GetRequiredService<TimeProvider>(),
                Post = UiThread.Post,
                CenterOn = position => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                    ?.CenterOn(position.Latitude, position.Longitude),
            }));

        services.AddSingleton(sp => new WatchPanelViewModel(
            sp.GetRequiredService<WatchAreaState>(),
            sp.GetRequiredService<WatchEncountersViewModel>(),
            new WatchPanelActions
            {
                Editor = sp.GetRequiredService<WatchAreaEditor>(),
                PickOnChart = () => sp.GetRequiredService<MapToolsViewModel>().IsPickModeActive = true,
                ShowArea = area =>
                {
                    var (west, south) = SphericalMercator.FromLonLat(area.Bounds.WestLongitude, area.Bounds.SouthLatitude);
                    var (east, north) = SphericalMercator.FromLonLat(area.Bounds.EastLongitude, area.Bounds.NorthLatitude);
                    sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                        ?.ZoomToExtent(new MRect(west, south, east, north).Grow((east - west) * 0.1, (north - south) * 0.1));
                },
            },
            UiThread.Post));
        return services;
    }
}
