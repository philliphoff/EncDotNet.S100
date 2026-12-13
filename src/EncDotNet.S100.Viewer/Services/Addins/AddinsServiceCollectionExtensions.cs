using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>Registers the generic local out-of-process add-in host runtime and Settings page.</summary>
internal static class AddinsServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IAddinTrustStore"/>, <see cref="IAddinVerifier"/>,
    /// <see cref="AddinHostManager"/>, <see cref="IAddinReviewShell"/>, and the
    /// Settings → Add-ins page.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="sessionAllowedAddinIds">Optional add-in IDs allowed for this session via <c>--allow-addin</c>.</param>
    public static IServiceCollection AddAddinHost(
        this IServiceCollection services,
        IReadOnlyCollection<string>? sessionAllowedAddinIds = null)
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
                () => CollectSearchDirectories(paths, settings),
                sp.GetRequiredService<IAddinTrustStore>(),
                sp.GetRequiredService<IAddinVerifier>(),
                OutOfProcAddinOptions.Default,
                dataRootDirectory: paths.AddinDataDirectory,
                timeProvider: sp.GetRequiredService<TimeProvider>(),
                loggerFactory: sp.GetService<ILoggerFactory>());
        });
        services.AddSingleton<IAddinReviewShell, AddinReviewShell>();
        services.AddSettingsPage<AddinsSettingsPageViewModel>();
        return services;
    }

    internal static IReadOnlyList<string> CollectSearchDirectories(ViewerDataPaths paths, ViewerSettings settings)
    {
        var dirs = new List<string> { paths.AddinsDirectory };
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
