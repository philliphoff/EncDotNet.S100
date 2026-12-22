using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position;

/// <summary>Registers the shared NMEA 0183 hub, aggregated own-ship position provider, and position inputs UI.</summary>
internal static class PositionInputsServiceCollectionExtensions
{
    public static IServiceCollection AddPositionInputs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(sp => new NmeaLineHub(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<PositionProviderRegistry>();
        services.TryAddSingleton<Func<IPositionSource?>>(sp => () =>
            PlatformLocationBackendFactory.CreatePositionSource(
                sp.GetRequiredService<TimeProvider>(),
                sp.GetService<ILoggerFactory>()));
        services.AddSingleton(sp => new AggregatedPositionProvider(
            timeProvider: sp.GetRequiredService<TimeProvider>(),
            deferStart: true));
        services.AddSingleton(sp => new PositionInputService(
            sp.GetRequiredService<ViewerSettings>(),
            sp.GetRequiredService<PositionProviderRegistry>(),
            sp.GetRequiredService<AggregatedPositionProvider>(),
            sp.GetRequiredService<NmeaLineHub>(),
            sp.GetRequiredService<AddinHostManager>(),
            sp.GetService<ISecretStore>(),
            deviceLocationFactory: sp.GetService<Func<IPositionSource?>>(),
            timeProvider: sp.GetRequiredService<TimeProvider>(),
            loggerFactory: sp.GetService<ILoggerFactory>(),
            post: UiThread.RunOrPost,
            addinsDirectory: sp.GetService<ViewerDataPaths>()?.AddinsDirectory));
        services.AddSingleton(sp => new PositionInputsViewModel(
            sp.GetRequiredService<PositionInputService>(),
            sp.GetService<IAddinReviewShell>(),
            UiThread.RunOrPost));
        return services;
    }
}
