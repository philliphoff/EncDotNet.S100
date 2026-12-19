using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>Registers the forward-looking sonar (#2139): its set-up, the sonar itself, its alerts and its panel.</summary>
internal static class SonarServiceCollectionExtensions
{
    /// <summary>The Sonar activity tab's id.</summary>
    public const string PanelId = "Sonar";

    /// <summary>Registers the sonar's services and the Sonar panel's view model.</summary>
    /// <param name="services">SoundCharts' services.</param>
    public static IServiceCollection AddSonar(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(sp => new SonarState(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton(sp =>
        {
            var ownShip = sp.GetRequiredService<OwnShipSource>();
            var catalog = sp.GetRequiredService<ViewerDatasetCatalog>();
            var sources = sp.GetRequiredService<RouteCheckSourceCache>();
            var waterLevel = sp.GetRequiredService<IWaterLevelAdjustmentSettings>();
            var time = sp.GetRequiredService<TimeProvider>();
            return new SonarService(
                sp.GetRequiredService<SonarState>(),
                new SonarInputs
                {
                    Position = sp.GetRequiredService<IOwnShipPositionProvider>(),
                    Geometry = sp.GetRequiredService<IOwnShipVesselGeometryProvider>(),
                    IsOwnShipOn = () => ownShip.IsEnabled,
                    Charts = () => sources.Get(catalog.Datasets),
                    ApplyUndeclaredDatum = () => waterLevel.WaterLevelApplyUndeclaredDatum,
                    OpenPort = port => new UdpSonarTransport(port, time),
                    Time = time,
                    Logger = sp.GetRequiredService<ILogger<SonarService>>(),
                });
        });
        services.AddSingleton<ISonarDepths>(sp => sp.GetRequiredService<SonarService>());
        services.AddSingleton(sp => new SonarAlertService(
            sp.GetRequiredService<SonarService>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            position => CentreOn(sp, position),
            UiThread.Post,
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new SonarPanelViewModel(
            sp.GetRequiredService<SonarState>(),
            sp.GetRequiredService<SonarService>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            position => CentreOn(sp, position),
            UiThread.Post));
        return services;
    }

    private static void CentreOn(IServiceProvider services, DataModel.GeoPosition position) =>
        services.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
            ?.CenterOn(position.Latitude, position.Longitude);
}
