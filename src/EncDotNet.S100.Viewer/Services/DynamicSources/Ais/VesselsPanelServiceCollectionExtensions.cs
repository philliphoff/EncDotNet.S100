using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Registers the Vessels panel and the detail of a picked AIS target, which share their view models.</summary>
internal static class VesselsPanelServiceCollectionExtensions
{
    /// <summary>The Vessels activity tab's id.</summary>
    public const string PanelId = "Vessels";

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
                    ShowRoute = route => sp.GetRequiredService<RoutesPanelViewModel>().ShowRoute(route),
                    Selection = sp.GetService<SelectedVessel>(),
                    Helm = sp.GetService<PirateModeController>(),
                    TimeFormat = sp.GetService<ITimeFormatProvider>(),
                    Time = sp.GetService<TimeProvider>() ?? TimeProvider.System,
                    Notifications = sp.GetService<INotificationService>(),
                    Dispatch = UiThread.RunOrPost,
                    IsOwnShipSimulatedProvider = () => sp.GetService<IOwnShipPositionProvider>()?.IsSimulated ?? true,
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
