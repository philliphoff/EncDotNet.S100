using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>Registers an alerts provider.</summary>
public static class AlertsAddinBuilderExtensions
{
    /// <summary>
    /// Serves the <c>alerts.provider.v1</c> capability with a provider, and
    /// registers the provider's options type.
    /// </summary>
    /// <typeparam name="TProvider">The provider, derived from <see cref="AlertProvider{TOptions}"/>.</typeparam>
    /// <param name="builder">The add-in's builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// An alerts provider is already registered, or a different options type is.
    /// </exception>
    public static AddinApplicationBuilder AddAlertProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
        this AddinApplicationBuilder builder)
        where TProvider : AlertProvider, IAddinProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCapability<AlertsProviderService<TProvider>>(AddinCapabilities.AlertsProviderV1);
        TProvider.AddOptionsTo(builder);
        builder.Services.AddTransient<TProvider>();
        return builder;
    }
}
