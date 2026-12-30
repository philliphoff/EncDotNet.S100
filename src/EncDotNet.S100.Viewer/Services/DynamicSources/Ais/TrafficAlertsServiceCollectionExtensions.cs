using System.Runtime.CompilerServices;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Registers close approach alerts and what shows them.</summary>
internal static class TrafficAlertsServiceCollectionExtensions
{
    /// <summary>
    /// Adds the alerts, their notification, the TRAFFIC cell and the watch
    /// area. <see cref="TrafficAlertToast"/> must be created at start-up;
    /// nothing else asks for it.
    /// </summary>
    /// <param name="services">SoundCharts' services.</param>
    public static IServiceCollection AddTrafficAlerts(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ITrafficAlertService>(sp => new TrafficAlertService(
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetRequiredService<VesselTrafficState>(),
            sp.GetRequiredService<IAisInputMonitor>(),
            sp.GetRequiredService<WatchEncounterService>(),
            sp.GetRequiredService<WatchAnchorService>(),
            sp.GetOperationalTime(),
            UiThread.Post,
            sp.GetRequiredService<IWatchCompliance>()));

        // The shell needs the status bar, so the panel is opened through the provider, later.
        // With no alert there's nothing to filter for, so the panel keeps its list.
        static void OpenVessels(IServiceProvider sp)
        {
            if (sp.GetRequiredService<ITrafficAlertService>().Alerts.Any(a => a.Watch is null))
                sp.GetRequiredService<VesselListViewModel>().ShowCloseApproaches();
            else
                sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(VesselsPanelServiceCollectionExtensions.PanelId);
        }

        static void OpenWatch(IServiceProvider sp, int tab)
        {
            sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(WatchServiceCollectionExtensions.PanelId);
            sp.GetRequiredService<WatchPanelViewModel>().SelectedTab = tab;
        }

        services.AddSingleton(sp => new TrafficAlertToast(
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetOperationalTime(),
            new TrafficAlertToastActions(
                alert => ShowOnChart(sp, alert),
                alert => ShowVessel(sp, alert.Anchor.Vessel.Id, alert.Anchor.Vessel.Report.Position),
                () => OpenVessels(sp),
                () => OpenWatch(sp, WatchPanelViewModel.EncountersTab),
                () => OpenWatch(sp, WatchPanelViewModel.AnchoredTab),
                () => sp.GetService<IOwnShipPositionProvider>()?.Kind is null or DynamicSourceKind.Simulated,
                alert =>
                {
                    sp.GetRequiredService<SelectedComplianceViolation>().Select(alert.Violation.ViolationKey);
                    ShowVessel(sp, alert.Violation.VesselId, alert.Violation.Position);
                },
                () => OpenWatch(sp, WatchPanelViewModel.ComplianceTab))));

        services.AddSingleton(sp => new TrafficIndicatorViewModel(
            sp.GetRequiredService<ITrafficAlertService>(),
            sp.GetRequiredService<IWatchReports>(),
            () => OpenVessels(sp),
            () => OpenWatch(sp, WatchPanelViewModel.EncountersTab),
            () => OpenWatch(sp, WatchPanelViewModel.ReportsTab),
            () => OpenWatch(sp, WatchPanelViewModel.AnchoredTab),
            () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = true,
            () => sp.GetRequiredService<VesselTrafficState>().Update(s => s with { AlertsEnabled = true }),
            () => OpenWatch(sp, WatchPanelViewModel.ComplianceTab)));

        services.AddSingleton<ISourceHostExtension>(sp =>
        {
            var ownShip = sp.GetRequiredService<OwnShipSource>();
            var routes = sp.GetRequiredService<RoutesService>().Routes;

            // Routes can only be read on the UI thread; the watch asks on any.
            var hasActiveRoute = new StrongBox<bool>(routes.ActiveRoute is { Legs.Count: > 0 });
            var watch = new OwnShipWatchAreaExtension(
                sp.GetRequiredService<IOwnShipPositionProvider>(),
                () => ownShip.IsEnabled,
                sp.GetRequiredService<VesselTrafficState>(),
                () => Volatile.Read(ref hasActiveRoute.Value));
            routes.Changed += (_, _) =>
            {
                var has = routes.ActiveRoute is { Legs.Count: > 0 };
                if (has == hasActiveRoute.Value)
                    return;
                Volatile.Write(ref hasActiveRoute.Value, has);
                watch.Refresh();
            };
            ownShip.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OwnShipSource.IsEnabled))
                    watch.Refresh();
            };
            return watch;
        });
        return services;
    }

    private static void ShowOnChart(IServiceProvider services, TrafficAlert alert)
    {
        if (alert.Watch is { } watch)
        {
            services.GetRequiredService<SelectedEncounter>().Select(watch.Encounter.Pair);
            services.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current?.CenterOn(
                watch.Encounter.ClosestApproachPosition.Latitude, watch.Encounter.ClosestApproachPosition.Longitude);
            return;
        }

        if (alert.Mmsi is { } mmsi)
            ShowVessel(services, Tracking.TargetId.ForMmsi(mmsi), lastKnown: null);
    }

    private static void ShowVessel(IServiceProvider services, Tracking.TargetId id, DataModel.GeoPosition? lastKnown)
    {
        services.GetRequiredService<SelectedVessel>().Select(WatchVessels.MmsiOf(id));
        if (services.GetRequiredService<AisLayerSession>().Current is { } layer
            && layer.Tracker.TryGetTarget(id, out var target)
            && target is not null)
        {
            lastKnown = target.LastPosition;
        }

        if (lastKnown is { } position)
        {
            services.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                ?.CenterOn(position.Latitude, position.Longitude);
        }
    }
}
