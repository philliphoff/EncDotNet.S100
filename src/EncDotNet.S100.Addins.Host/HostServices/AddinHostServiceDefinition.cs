using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// One host-context service that a host serves to its add-ins, such as
/// <see cref="AddinHostServices.OwnShipV1"/>: its identifier, the gRPC service
/// that implements it, and the implementation.
/// </summary>
/// <remarks>
/// Create one with <see cref="Create{TService}"/>, or with a factory such as
/// <see cref="OwnShip"/>, and give the host's services to
/// <see cref="AddinHostServiceCatalog"/>. The implementation is shared by
/// every add-in; it learns which add-in is calling from
/// <see cref="AddinCallerExtensions.GetAddinCaller"/>.
/// </remarks>
public sealed class AddinHostServiceDefinition
{
    private const DynamicallyAccessedMemberTypes ServiceMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.PublicMethods
        | DynamicallyAccessedMemberTypes.NonPublicMethods;

    private readonly Action<IServiceCollection> _register;
    private readonly Action<IEndpointRouteBuilder> _map;

    private AddinHostServiceDefinition(
        string id,
        string grpcServiceName,
        Action<IServiceCollection> register,
        Action<IEndpointRouteBuilder> map)
    {
        Id = id;
        GrpcServiceName = grpcServiceName;
        _register = register;
        _map = map;
    }

    /// <summary>The service identifier, such as <see cref="AddinHostServices.OwnShipV1"/>.</summary>
    public string Id { get; }

    /// <summary>The full name of the gRPC service that implements it, such as <c>encdotnet.s100.host.v1.OwnShip</c>.</summary>
    public string GrpcServiceName { get; }

    /// <summary>Defines a host service implemented by <paramref name="implementation"/>.</summary>
    /// <typeparam name="TService">The service, derived from its generated base class, such as <c>OwnShip.OwnShipBase</c>.</typeparam>
    /// <param name="id">The service identifier.</param>
    /// <param name="grpcServiceName">The full name of the gRPC service, from its generated <c>Descriptor</c>.</param>
    /// <param name="implementation">The implementation, shared by every add-in.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> isn't a well-formed service identifier.</exception>
    public static AddinHostServiceDefinition Create<[DynamicallyAccessedMembers(ServiceMembers)] TService>(
        string id,
        string grpcServiceName,
        TService implementation)
        where TService : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grpcServiceName);
        ArgumentNullException.ThrowIfNull(implementation);
        if (!AddinHostServices.IsValidId(id))
        {
            throw new ArgumentException($"'{id}' isn't a host service identifier such as '{AddinHostServices.OwnShipV1}'.", nameof(id));
        }

        return new AddinHostServiceDefinition(
            id,
            grpcServiceName,
            services => services.AddSingleton(implementation),
            static endpoints => endpoints.MapGrpcService<TService>());
    }

    /// <summary>Defines <see cref="AddinHostServices.OwnShipV1"/>, reading own ship from <paramref name="source"/>.</summary>
    /// <param name="source">Own ship as the host knows it.</param>
    /// <param name="timeProvider">Optional clock that spaces the states <c>Watch</c> sends.</param>
    /// <returns>The definition.</returns>
    public static AddinHostServiceDefinition OwnShip(IHostOwnShipSource source, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Create(
            AddinHostServices.OwnShipV1,
            Protocol.Host.V1.OwnShip.Descriptor.FullName,
            new HostOwnShipService(source, timeProvider));
    }

    /// <summary>
    /// Defines <see cref="AddinHostServices.EnvironmentV1"/>, reading depths
    /// and water levels from <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The water as the host's loaded data describes it.</param>
    /// <returns>The definition.</returns>
    public static AddinHostServiceDefinition Environment(IHostEnvironmentSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Create(
            AddinHostServices.EnvironmentV1,
            Protocol.Host.V1.HostEnvironment.Descriptor.FullName,
            new HostEnvironmentService(source));
    }

    /// <summary>Defines <see cref="AddinHostServices.ViewV1"/>, reading the view from <paramref name="source"/>.</summary>
    /// <param name="source">What the host's maps show.</param>
    /// <param name="timeProvider">Optional clock that spaces the states <c>Watch</c> sends.</param>
    /// <returns>The definition.</returns>
    public static AddinHostServiceDefinition View(IHostViewSource source, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Create(
            AddinHostServices.ViewV1,
            Protocol.Host.V1.View.Descriptor.FullName,
            new HostViewService(source, timeProvider));
    }

    /// <summary>Defines <see cref="AddinHostServices.FleetV1"/>, reading managed fleets, voyages and alerts from <paramref name="source"/>.</summary>
    /// <param name="source">The host's managed fleets, voyages and alerts.</param>
    /// <param name="timeProvider">Optional clock that spaces the states <c>Watch</c> sends.</param>
    /// <returns>The definition.</returns>
    public static AddinHostServiceDefinition Fleet(IHostFleetSource source, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Create(
            AddinHostServices.FleetV1,
            Protocol.Host.V1.Fleet.Descriptor.FullName,
            new FleetHostService(source, timeProvider));
    }

    internal void Register(IServiceCollection services) => _register(services);

    internal void Map(IEndpointRouteBuilder endpoints) => _map(endpoints);
}
