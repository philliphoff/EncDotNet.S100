using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>Registers an AIS provider.</summary>
public static class AisAddinBuilderExtensions
{
    /// <summary>
    /// Serves the <c>ais.provider.v1</c> capability with a provider, and
    /// registers the provider's options type.
    /// </summary>
    /// <typeparam name="TProvider">The provider, derived from <see cref="AisProvider{TOptions}"/>.</typeparam>
    /// <param name="builder">The add-in's builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// An AIS provider is already registered, or a different options type is.
    /// </exception>
    public static AddinApplicationBuilder AddAisProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
        this AddinApplicationBuilder builder)
        where TProvider : AisProvider, IAddinProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCapability<AisProviderService<TProvider>>(AddinCapabilities.AisProviderV1);
        TProvider.AddOptionsTo(builder);
        builder.Services.AddTransient<TProvider>();
        return builder;
    }
}
