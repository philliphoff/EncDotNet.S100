using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Registers the AIS inputs and their list in the Library.</summary>
internal static class AisInputsServiceCollectionExtensions
{
    /// <summary>Adds the AIS inputs.</summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddAisInputs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<AisProviderRegistry>();
        services.AddSingleton(sp => new AisInputService(
            sp.GetRequiredService<ViewerDataPaths>(),
            sp.GetRequiredService<ViewerSettings>(),
            sp.GetRequiredService<AisProviderRegistry>(),
            sp.GetRequiredService<AisLayerSession>(),
            sp.GetService<ISecretStore>(),
            sp.GetRequiredService<CollectionLibrary>(),
            sp.GetOperationalTime(),
            sp.GetService<ILoggerFactory>(),
            post: UiThread.RunOrPost,
            addinManager: sp.GetService<AddinHostManager>(),
            nmeaHub: sp.GetService<NmeaLineHub>()));
        services.AddSingleton<IAisInputMonitor, AisInputMonitor>();
        services.AddSingleton<IAisInputsShell, AisInputsShell>();
        services.AddSingleton(sp => new AisInputsViewModel(
            sp.GetRequiredService<AisInputService>(),
            sp.GetRequiredService<IAisInputsShell>(),
            UiThread.RunOrPost,
            sp.GetRequiredService<IUrlOpener>(),
            sp.GetOperationalTime(),
            sp.GetRequiredService<ITimeFormatProvider>()));
        return services;
    }
}
