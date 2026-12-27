using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>Chooses the host services an add-in reads, in <see cref="AddinApplicationBuilder.UseHostServices"/>.</summary>
public sealed class AddinHostServicesBuilder
{
    private readonly AddinApplicationBuilder _builder;

    internal AddinHostServicesBuilder(AddinApplicationBuilder builder) => _builder = builder;

    /// <summary>Reads own ship: <see cref="AddinHostServices.OwnShipV1"/>.</summary>
    /// <returns>This builder.</returns>
    public AddinHostServicesBuilder OwnShip() => Add(AddinHostServices.OwnShipV1);

    /// <summary>Reads depths and water levels: <see cref="AddinHostServices.EnvironmentV1"/>.</summary>
    /// <returns>This builder.</returns>
    public AddinHostServicesBuilder Environment() => Add(AddinHostServices.EnvironmentV1);

    /// <summary>Reads what the maps show: <see cref="AddinHostServices.ViewV1"/>.</summary>
    /// <returns>This builder.</returns>
    public AddinHostServicesBuilder View() => Add(AddinHostServices.ViewV1);

    /// <summary>Reads managed fleets, vessels, voyages and fleet alerts: <see cref="AddinHostServices.FleetV1"/>.</summary>
    /// <returns>This builder.</returns>
    public AddinHostServicesBuilder Fleet() => Add(AddinHostServices.FleetV1);

    /// <summary>Reads another host service by its identifier.</summary>
    /// <param name="serviceId">The identifier, such as <c>host.ownship.v1</c>.</param>
    /// <returns>This builder.</returns>
    public AddinHostServicesBuilder Add(string serviceId)
    {
        _builder.AddHostService(serviceId);
        return this;
    }
}
