using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>Registers a fleet provider.</summary>
public static class FleetAddinBuilderExtensions
{
    /// <summary>
    /// Serves the <c>fleet.provider.v1</c> capability with a provider, and
    /// registers the provider's options type.
    /// </summary>
    /// <typeparam name="TProvider">The provider, derived from <see cref="FleetProvider{TOptions}"/>.</typeparam>
    /// <param name="builder">The add-in's builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// A fleet provider is already registered, or a different options type is.
    /// </exception>
    public static AddinApplicationBuilder AddFleetProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
        this AddinApplicationBuilder builder)
        where TProvider : FleetProvider, IAddinProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCapability<FleetProviderService<TProvider>>(AddinCapabilities.FleetProviderV1);
        TProvider.AddOptionsTo(builder);
        builder.Services.AddTransient<TProvider>();
        return builder;
    }
}
