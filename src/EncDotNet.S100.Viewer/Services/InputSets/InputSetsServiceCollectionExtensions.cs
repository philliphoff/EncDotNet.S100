using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.Sonar;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.InputSets;

/// <summary>Registers what applies an <see cref="InputSet"/> to the AIS, position and sonar inputs (#2237).</summary>
internal static class InputSetsServiceCollectionExtensions
{
    /// <summary>Adds the input sets.</summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddInputSets(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(sp => new InputSetService(
            [
                sp.GetRequiredService<AisInputService>(),
                sp.GetRequiredService<PositionInputService>(),
                sp.GetRequiredService<SonarService>(),
            ],
            sp.GetRequiredService<ILogger<InputSetService>>()));
        return services;
    }
}
