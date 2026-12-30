using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.RouteTraffic;

/// <summary>Registers how vessels are drawn on the map, and the Routes panel's Traffic ahead.</summary>
internal static class RouteTrafficServiceCollectionExtensions
{
    /// <summary>Adds the services.</summary>
    /// <param name="services">SoundCharts' services.</param>
    public static IServiceCollection AddVesselPortrayalAndRouteTraffic(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<Sources.ISourceHostExtension>(sp => new VesselPortrayalLink(
            sp.GetRequiredService<VesselTrafficState>(),
            sp.GetRequiredService<SelectedVessel>(),
            sp.GetOperationalTime(),
            sp.GetKeyedService<IDynamicFeatureRenderer>(OwnShipSource.FeatureKind) as PortrayedDynamicFeatureRenderer,
            sp.GetRequiredService<OwnShipSource>(),
            sp.GetService<VesselTagState>(),
            sp.GetRequiredService<Watch.WatchEncounterDrawing>(),
            sp.GetService<FleetState>()));
        services.AddSingleton(sp =>
        {
            var helm = sp.GetService<PirateModeController>();
            return new RouteTrafficService(
                sp.GetRequiredService<RoutesService>(),
                sp.GetRequiredService<AisLayerSession>(),
                sp.GetRequiredService<IAisInputMonitor>(),
                sp.GetRequiredService<VesselTrafficState>(),
                sp.GetRequiredService<IOwnShipPositionProvider>(),
                sp.GetRequiredService<OwnShipSource>(),
                () => helm?.FollowedMmsi,
                sp.GetOperationalTime(),
                UiThread.RunOrPost,
                sp.GetService<Voyages.VoyageBindingService>(),
                sp.GetService<SelectedVessel>());
        });
        services.AddSingleton(sp => new RouteTrafficViewModel(
            sp.GetRequiredService<RouteTrafficService>(),
            sp.GetRequiredService<DisplayFormatting>(),
            sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
            () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = true,
            () =>
            {
                sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(LibraryImportCoordinator.LibraryPanelId);
                sp.GetRequiredService<LibraryPanelViewModel>().ShowAisInputs();
            }));
        return services;
    }
}
