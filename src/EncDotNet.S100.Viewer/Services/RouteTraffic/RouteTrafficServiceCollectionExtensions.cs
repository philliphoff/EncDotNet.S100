using EncDotNet.S100.Collections;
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
            sp.GetKeyedService<IDynamicFeatureRenderer>(OwnShipSource.FeatureKind) as PortrayedDynamicFeatureRenderer,
            sp.GetRequiredService<OwnShipSource>()));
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
                sp.GetRequiredService<TimeProvider>(),
                UiThread.RunOrPost);
        });
        services.AddSingleton(sp => new RouteTrafficViewModel(
            sp.GetRequiredService<RouteTrafficService>(),
            sp.GetRequiredService<DisplayFormatting>(),
            sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
            () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = true,
            () => ShowInputs(
                sp.GetRequiredService<LibraryPanelViewModel>().Tree,
                sp.GetRequiredService<ShellLayoutViewModel>())));
        return services;
    }

    // The AIS inputs are the details of Live feeds › AIS targets in the Library.
    private static void ShowInputs(LibraryTreeViewModel tree, ShellLayoutViewModel layout)
    {
        layout.SelectTab(LibraryImportCoordinator.LibraryPanelId);
        foreach (var collection in tree.Nodes)
        {
            if (collection.Children.FirstOrDefault(IsAis) is { } node)
            {
                collection.IsExpanded = true;
                tree.SelectedNode = node;
                return;
            }
        }

        static bool IsAis(LibraryNodeViewModel node) =>
            node.Source?.Definition is LiveFeedSource { RegistrationId: AisSource.Id };
    }
}
