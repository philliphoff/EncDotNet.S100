using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>Registers a route provider.</summary>
public static class RouteAddinBuilderExtensions
{
    /// <summary>
    /// Serves the <c>routes.provider.v1</c> capability with a provider, and
    /// registers the provider's options type.
    /// </summary>
    /// <typeparam name="TProvider">The provider, derived from <see cref="RouteProvider{TOptions}"/>.</typeparam>
    /// <param name="builder">The add-in's builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// A route provider is already registered, or a different options type is.
    /// </exception>
    public static AddinApplicationBuilder AddRouteProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
        this AddinApplicationBuilder builder)
        where TProvider : RouteProvider, IAddinProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCapability<RouteProviderService<TProvider>>(AddinCapabilities.RouteProviderV1);
        TProvider.AddOptionsTo(builder);
        builder.Services.AddTransient<TProvider>();
        return builder;
    }
}
