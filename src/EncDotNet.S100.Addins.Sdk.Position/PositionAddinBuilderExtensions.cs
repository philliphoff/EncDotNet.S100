using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>Registers a position provider.</summary>
public static class PositionAddinBuilderExtensions
{
    /// <summary>
    /// Serves the <c>position.provider.v1</c> capability with a provider, and
    /// registers the provider's options type.
    /// </summary>
    /// <typeparam name="TProvider">The provider, derived from <see cref="PositionProvider{TOptions}"/>.</typeparam>
    /// <param name="builder">The add-in's builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// A position provider is already registered, or a different options type is.
    /// </exception>
    public static AddinApplicationBuilder AddPositionProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
        this AddinApplicationBuilder builder)
        where TProvider : PositionProvider, IAddinProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCapability<PositionProviderService<TProvider>>(AddinCapabilities.PositionProviderV1);
        TProvider.AddOptionsTo(builder);
        builder.Services.AddTransient<TProvider>();
        builder.Services.AddSingleton<PositionLatestFix<TProvider>>();
        return builder;
    }
}
