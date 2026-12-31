using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShadUI;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Registers the Vessels panel, proactive fleet alerts, and the detail of a picked AIS target.</summary>
internal static class VesselsPanelServiceCollectionExtensions
{
    /// <summary>The Vessels activity tab's id.</summary>
    public const string PanelId = "Vessels";

    /// <summary>
    /// Registers <see cref="IFleetAlertService"/> and <see cref="FleetAlertToast"/> (#2223).
    /// <see cref="FleetAlertToast"/> must be resolved at startup so proactive alerts appear
    /// even while the Vessels panel is closed.
    /// </summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddFleetAlerts(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IFleetAlertService>(sp =>
        {
            var aisSession = sp.GetRequiredService<AisLayerSession>();
            return new FleetAlertService(
                sp.GetRequiredService<FleetState>(),
                sp.GetRequiredService<VoyageBindingService>(),
                sp.GetRequiredService<VoyageRiskService>(),
                sp.GetRequiredService<ViewerSettingsService>(),
                () => aisSession.Current?.Tracker,
                sp.GetOperationalTime(),
                UiThread.Post,
                start: true,
                compliance: sp.GetService<IWatchCompliance>());
        });

        services.AddSingleton(sp => new FleetAlertToast(
            sp.GetRequiredService<IFleetAlertService>(),
            sp.GetRequiredService<INotificationService>(),
            new FleetAlertToastActions(
                alert =>
                {
                    if (sp.GetRequiredService<FleetState>().BoundMmsiOf(alert.VesselKey) is { } mmsi)
                        sp.GetRequiredService<SelectedVessel>().Select(mmsi);
                    if (alert.Position is { } position)
                    {
                        sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
                            ?.CenterOn(position.Latitude, position.Longitude);
                    }
                },
                alert => sp.GetRequiredService<VoyageRiskService>().Review(alert.VesselKey),
                () => sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(PanelId))));

        return services;
    }

    /// <summary>
    /// Registers <see cref="FleetSyncService"/> for external <c>fleet.provider.v1</c> add-in
    /// and remote HTTPS fleet synchronization (#2226).
    /// </summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddFleetSync(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(sp => new FleetSyncService(
            sp.GetRequiredService<FleetState>(),
            sp.GetService<VoyageBindingService>(),
            sp.GetRequiredService<AddinHostManager>(),
            sp.GetService<ISecretStore>(),
            sp.GetRequiredService<TimeProvider>(),
            UiThread.Post,
            sp.GetService<ViewerDataPaths>()?.AddinsDirectory,
            loggerFactory: sp.GetService<ILoggerFactory>()));

        return services;
    }

    /// <summary>Registers the Vessels panel.</summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddVesselsPanel(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton(sp =>
        {
            // The AIS source comes and goes with its entry (AisHostExtension).
            var panel = new VesselListViewModel(
                sp.GetServices<IDynamicFeatureSource>(),
                sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>(),
                new VesselListServices
                {
                    Alerts = sp.GetService<ITrafficAlertService>(),
                    Inputs = sp.GetService<IAisInputMonitor>(),
                    Traffic = sp.GetService<VesselTrafficState>(),
                    Tags = sp.GetService<VesselTagState>(),
                    Fleets = sp.GetService<FleetState>(),
                    Voyages = sp.GetService<Voyages.VoyageBindingService>(),
                    VoyageRisks = sp.GetService<Voyages.VoyageRiskService>(),
                    Compliance = sp.GetService<IWatchCompliance>(),
                    ShowRoute = route => sp.GetRequiredService<RoutesPanelViewModel>().ShowRoute(route),
                    Selection = sp.GetService<SelectedVessel>(),
                    Helm = sp.GetService<PirateModeController>(),
                    TimeFormat = sp.GetService<ITimeFormatProvider>(),
                    Time = sp.GetOperationalTime(),
                    Notifications = sp.GetService<INotificationService>(),
                    Dispatch = UiThread.RunOrPost,
                    IsOwnShipSimulatedProvider = () => sp.GetService<IOwnShipPositionProvider>()?.Kind is null or DynamicSourceKind.Simulated,
                    ShowOwnShip = () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = true,
                    ShowInputs = () =>
                    {
                        sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(LibraryImportCoordinator.LibraryPanelId);
                        sp.GetRequiredService<LibraryPanelViewModel>().ShowAisInputs();
                    },
                    EditLimits = () =>
                    {
                        sp.GetRequiredService<ShellLayoutViewModel>().SelectTab("Settings");
                        sp.GetRequiredService<SettingsViewModel>().SelectedCategory = SettingsCategory.Vessels;
                    },
                    ShowPanel = () => sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(PanelId),
                    PickFleetImportFile = () => sp.GetRequiredService<IFileDialogService>().OpenFleetFileAsync(MainTopLevel()),
                    PickFleetExportJsonFile = name => sp.GetRequiredService<IFileDialogService>().SaveFleetJsonAsync(MainTopLevel(), name),
                    PickFleetExportCsvFile = name => sp.GetRequiredService<IFileDialogService>().SaveFleetCsvAsync(MainTopLevel(), name),
                    ManageFleetSources = sp.GetService<FleetSyncService>() is { } fleetSync
                        ? () =>
                        {
                            var dialogs = sp.GetRequiredService<DialogManager>();
                            var dialog = new FleetSourcesDialogViewModel(
                                fleetSync,
                                sp.GetService<IAddinReviewShell>(),
                                time: sp.GetRequiredService<TimeProvider>(),
                                post: UiThread.Post);
                            dialog.Closed += (_, _) =>
                            {
                                dialogs.Close(dialog);
                                dialog.Dispose();
                            };
                            dialogs.CreateDialog(dialog).Dismissible().WithMaxWidth(560).Show();
                        }
                    : null,
                });
            panel.StartUpdating();
            return panel;
        });
    }

    private static TopLevel? MainTopLevel() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;

    /// <summary>Shows a picked AIS target as the panel does. Own ship, which has no MMSI, keeps its rows.</summary>
    /// <param name="presenters">How Object Information presents each kind of section.</param>
    /// <param name="panel">The Vessels panel.</param>
    public static void RegisterVesselCard(this PickSectionPresenters presenters, VesselListViewModel panel)
    {
        ArgumentNullException.ThrowIfNull(presenters);
        ArgumentNullException.ThrowIfNull(panel);
        presenters.Register(VesselSection.KindName, section =>
            section is VesselSection vessel
            && uint.TryParse(vessel.Mmsi, NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
                ? panel.CreateCard(mmsi)
                : null);
    }
}
