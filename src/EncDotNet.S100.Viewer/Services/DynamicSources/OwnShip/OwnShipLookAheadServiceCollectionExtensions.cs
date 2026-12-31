using System.ComponentModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Sonar;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Registers own ship's continuous chart-based live UKC and look-ahead service
/// and anti-grounding alert coordinator (#2317).
/// </summary>
internal static class OwnShipLookAheadServiceCollectionExtensions
{
    /// <summary>Registers <see cref="OwnShipLookAheadService"/>, <see cref="IOwnShipLookAhead"/>, and <see cref="OwnShipLookAheadAlertService"/>.</summary>
    /// <param name="services">Viewer service collection.</param>
    public static IServiceCollection AddOwnShipLookAhead(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(sp =>
        {
            var ownShip = sp.GetRequiredService<OwnShipSource>();
            var position = sp.GetRequiredService<IOwnShipPositionProvider>();
            var geometry = sp.GetRequiredService<IOwnShipVesselGeometryProvider>();
            var catalog = sp.GetRequiredService<ViewerDatasetCatalog>();
            var sources = sp.GetRequiredService<RouteCheckSourceCache>();
            var waterLevel = sp.GetRequiredService<IWaterLevelAdjustmentSettings>();
            var mariner = sp.GetRequiredService<IMarinerSettingsProvider>();
            var viewerSettingsService = sp.GetRequiredService<ViewerSettingsService>();
            var viewerSettings = sp.GetRequiredService<ViewerSettings>();
            var sonarState = sp.GetRequiredService<SonarState>();
            var time = sp.GetOperationalTime();

            var service = new OwnShipLookAheadService(new OwnShipLookAheadEnvironment
            {
                Position = position,
                Geometry = geometry,
                IsOwnShipOn = () => ownShip.IsEnabled,
                Charts = () => sources.Get(catalog.Datasets),
                ApplyUndeclaredDatum = () => waterLevel.WaterLevelApplyUndeclaredDatum,
                Draft = () => ResolveDraft(viewerSettings, sonarState),
                Squat = () => ResolveSquat(viewerSettings),
                RequiredUkc = () => ResolveRequiredUkc(viewerSettings, sonarState),
                SafetyContour = () => ResolveSafetyContour(mariner),
                GetEnabled = () => viewerSettingsService.OwnShipLookAheadEnabled,
                SetEnabled = value => viewerSettingsService.OwnShipLookAheadEnabled = value,
                Post = UiThread.Post,
                Time = time,
                Logger = sp.GetRequiredService<ILogger<OwnShipLookAheadService>>(),
            });

            PropertyChangedEventHandler onOwnShipPropChanged = (_, e) =>
            {
                if (e.PropertyName == nameof(OwnShipSource.IsEnabled))
                    service.NotifyConfigurationChanged();
            };
            Action<bool> onLookAheadEnabledChanged = _ => service.NotifyConfigurationChanged();
            EventHandler onSonarStateChanged = (_, _) => service.NotifyConfigurationChanged();
            Action<EncDotNet.S100.Pipelines.MarinerSettings> onMarinerChanged = _ => service.NotifyConfigurationChanged();
            Action onWaterLevelChanged = () => service.NotifyConfigurationChanged();
            EventHandler onGeometryChanged = (_, _) => service.NotifyConfigurationChanged();

            ownShip.PropertyChanged += onOwnShipPropChanged;
            viewerSettingsService.OwnShipLookAheadEnabledChanged += onLookAheadEnabledChanged;
            sonarState.InUseChanged += onSonarStateChanged;
            mariner.Changed += onMarinerChanged;
            waterLevel.WaterLevelAdjustmentChanged += onWaterLevelChanged;
            geometry.Changed += onGeometryChanged;

            service.AddDisposal(() =>
            {
                ownShip.PropertyChanged -= onOwnShipPropChanged;
                viewerSettingsService.OwnShipLookAheadEnabledChanged -= onLookAheadEnabledChanged;
                sonarState.InUseChanged -= onSonarStateChanged;
                mariner.Changed -= onMarinerChanged;
                waterLevel.WaterLevelAdjustmentChanged -= onWaterLevelChanged;
                geometry.Changed -= onGeometryChanged;
            });

            return service;
        });

        services.AddSingleton<IOwnShipLookAhead>(sp => sp.GetRequiredService<OwnShipLookAheadService>());

        services.AddSingleton(sp => new OwnShipLookAheadAlertService(
            sp.GetRequiredService<IOwnShipLookAhead>(),
            sp.GetService<SonarService>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            position => CentreOn(sp, position),
            UiThread.Post,
            sp.GetOperationalTime()));

        return services;
    }

    private static Quantities.Depth? ResolveDraft(ViewerSettings settings, SonarState sonarState)
    {
        if (settings.OwnShip?.DraftMetres is { } explicitDraft)
            return double.IsFinite(explicitDraft) && explicitDraft > 0 ? Quantities.Depth.FromMetres(explicitDraft) : null;

        var sonarDraft = sonarState.InUse.Draught;
        return double.IsFinite(sonarDraft) && sonarDraft > 0 ? Quantities.Depth.FromMetres(sonarDraft) : null;
    }

    private static Quantities.Depth ResolveSquat(ViewerSettings settings) =>
        settings.OwnShip?.SquatMetres is { } squat && double.IsFinite(squat) && squat > 0
            ? Quantities.Depth.FromMetres(squat)
            : Quantities.Depth.Zero;

    private static Quantities.Depth? ResolveRequiredUkc(ViewerSettings settings, SonarState sonarState)
    {
        if (settings.OwnShip?.RequiredUkcMetres is { } explicitUkc && double.IsFinite(explicitUkc) && explicitUkc >= 0)
            return Quantities.Depth.FromMetres(explicitUkc);

        var sonarUkc = sonarState.InUse.RequiredUkc;
        return double.IsFinite(sonarUkc) && sonarUkc >= 0 ? Quantities.Depth.FromMetres(sonarUkc) : null;
    }

    private static Quantities.Depth? ResolveSafetyContour(IMarinerSettingsProvider mariner)
    {
        var sc = mariner.Current.SafetyContour;
        return double.IsFinite(sc.TotalMetres) && sc.TotalMetres > 0 ? sc : null;
    }

    private static void CentreOn(IServiceProvider services, GeoPosition position) =>
        services.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
            ?.CenterOn(position.Latitude, position.Longitude);
}
