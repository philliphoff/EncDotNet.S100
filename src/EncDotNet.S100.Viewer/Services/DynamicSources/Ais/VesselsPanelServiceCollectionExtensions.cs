using System.Globalization;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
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
                    Selection = sp.GetService<SelectedVessel>(),
                    Helm = sp.GetService<PirateModeController>(),
                    TimeFormat = sp.GetService<ITimeFormatProvider>(),
                    Time = sp.GetService<TimeProvider>() ?? TimeProvider.System,
                    IsOwnShipSimulated = sp.GetService<IOwnShipPositionProvider>() is SteerableOwnShipPositionProvider,
                    ShowOwnShip = () => sp.GetRequiredService<ViewerSettingsService>().OwnShipOverlayEnabled = true,
                    ShowInputs = () => ShowInputs(sp),
                    EditLimits = () =>
                    {
                        sp.GetRequiredService<ShellLayoutViewModel>().SelectTab("Settings");
                        sp.GetRequiredService<SettingsViewModel>().SelectedCategory = SettingsCategory.Vessels;
                    },
                    ShowPanel = () => sp.GetRequiredService<ShellLayoutViewModel>().SelectTab(PanelId),
                });
            panel.StartUpdating();
            return panel;
        });
    }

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

    // Library › Live feeds › AIS targets.
    private static void ShowInputs(IServiceProvider services)
    {
        var feed = services.GetRequiredService<CollectionLibrary>().Collections
            .SelectMany(c => c.Sources)
            .Select(s => s.Definition)
            .OfType<LiveFeedSource>()
            .FirstOrDefault(f => string.Equals(f.RegistrationId, S100Sources.AisStreamId, StringComparison.OrdinalIgnoreCase));
        if (feed is not null)
            services.GetRequiredService<LibraryTreeViewModel>().SelectArea(feed.Id, string.Empty);
        services.GetRequiredService<ShellLayoutViewModel>().SelectTab(LibraryImportCoordinator.LibraryPanelId);
    }
}
