using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>Registers the generic local out-of-process add-in host runtime and Settings page.</summary>
internal static class AddinsServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IAddinTrustStore"/>, <see cref="IAddinVerifier"/>,
    /// <see cref="AddinHostManager"/>, which serves <c>host.ownship.v1</c>,
    /// <c>host.environment.v1</c>, <c>host.view.v1</c> and <c>host.fleet.v1</c>
    /// to add-ins that declare them, <see cref="IAddinReviewShell"/>, and the
    /// Settings → Add-ins page.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="sessionAllowedAddinIds">Optional add-in IDs allowed for this session via <c>--allow-addin</c>.</param>
    /// <param name="sessionAddinDirectories">Optional add-ins folders searched for this session via <c>--addin-dir</c>.</param>
    public static IServiceCollection AddAddinHost(
        this IServiceCollection services,
        IReadOnlyCollection<string>? sessionAllowedAddinIds = null,
        IReadOnlyCollection<string>? sessionAddinDirectories = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAddinVerifier>(UnverifiedAddinVerifier.Instance);
        services.AddSingleton<IAddinTrustStore>(sp =>
        {
            var paths = sp.GetRequiredService<ViewerDataPaths>();
            var settings = sp.GetRequiredService<ViewerSettings>();
            var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<JsonAddinTrustStore>();
            return new JsonAddinTrustStore(
                paths.AddinTrustFilePath,
                isReadOnly: settings.IsReadOnly,
                sessionAllowedIds: sessionAllowedAddinIds,
                logger: logger);
        });
        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<ViewerDataPaths>();
            var settings = sp.GetRequiredService<ViewerSettings>();
            return new AddinHostManager(
                () => CollectSearchDirectories(paths, settings, sessionAddinDirectories),
                sp.GetRequiredService<IAddinTrustStore>(),
                sp.GetRequiredService<IAddinVerifier>(),
                OutOfProcAddinOptions.Default with
                {
                    HostServices = new AddinHostServiceCatalog(
                        "SoundCharts",
                        [
                            AddinHostServiceDefinition.OwnShip(new ViewerOwnShipHostSource(sp), sp.GetRequiredService<TimeProvider>()),
                            AddinHostServiceDefinition.Environment(new ViewerEnvironmentHostSource(sp)),
                            AddinHostServiceDefinition.View(new ViewerViewHostSource(sp), sp.GetRequiredService<TimeProvider>()),
                            AddinHostServiceDefinition.Fleet(new ViewerFleetHostSource(sp), sp.GetRequiredService<TimeProvider>()),
                        ]),
                },
                dataRootDirectory: paths.AddinDataDirectory,
                timeProvider: sp.GetRequiredService<TimeProvider>(),
                loggerFactory: sp.GetService<ILoggerFactory>());
        });
        services.AddSingleton(sp =>
        {
            var addins = sp.GetRequiredService<AddinHostManager>();
            return new AddinAlertService(
                addins,
                sp.GetRequiredService<ViewerSettings>(),
                sp.GetRequiredService<Notifications.INotificationService>(),
                position => sp.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current?.CenterOn(position.Latitude, position.Longitude),
                UiThread.Post,
                AddinAlertService.FeedFactory(addins, sp.GetService<Secrets.ISecretStore>(), sp.GetRequiredService<TimeProvider>(), sp.GetService<ILoggerFactory>()),
                sp.GetService<ILogger<AddinAlertService>>());
        });
        services.AddSingleton<IAddinReviewShell, AddinReviewShell>();
        services.AddSettingsPage<AddinsSettingsPageViewModel>();
        return services;
    }

    internal static IReadOnlyList<string> CollectSearchDirectories(
        ViewerDataPaths paths,
        ViewerSettings settings,
        IReadOnlyCollection<string>? sessionDirectories = null)
    {
        // Folders from --addin-dir come first: discovery keeps the first add-in with an id,
        // so a developer's build replaces an installed copy for the session. A relative
        // path is relative to the folder SoundCharts was started in.
        var dirs = new List<string>();
        if (sessionDirectories is not null)
        {
            dirs.AddRange(sessionDirectories.Where(d => !string.IsNullOrWhiteSpace(d)).Select(Path.GetFullPath));
        }

        dirs.Add(paths.AddinsDirectory);
        if (settings.Addins?.SearchDirectories is { Count: > 0 } configured)
        {
            dirs.AddRange(configured);
        }

        // Backward compatibility for earlier settings stored under AisOverlay.AddinDirectories.
        if (settings.AisOverlay?.AddinDirectories is { Count: > 0 } legacy)
        {
            dirs.AddRange(legacy);
        }

        return [.. dirs.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
