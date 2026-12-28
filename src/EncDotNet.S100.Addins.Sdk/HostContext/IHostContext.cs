using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// What the host knows, read through the host-context services: own ship,
/// the depths at a place and what the maps show. Add it with
/// <see cref="AddinApplicationBuilder.UseHostServices"/> and take it in a
/// provider's constructor.
/// </summary>
/// <remarks>
/// A service answers only when the add-in declared it, the user granted it
/// and the host serves it; <see cref="IHostServiceClient.GetStatusAsync"/>
/// says which. A call that can't be answered throws an
/// <see cref="Grpc.Core.RpcException"/> with <c>PERMISSION_DENIED</c> (not
/// granted) or <c>UNIMPLEMENTED</c> (not in this host), or an
/// <see cref="InvalidOperationException"/> when the add-in runs without a host.
/// </remarks>
public interface IHostContext
{
    /// <summary>Whether the host gave the add-in a socket and token for its services.</summary>
    bool IsConnected { get; }

    /// <summary><c>host.ownship.v1</c>: own ship's position, course, speed and the vessel.</summary>
    IHostOwnShipClient OwnShip { get; }

    /// <summary><c>host.environment.v1</c>: every depth at given points, with the water level.</summary>
    IHostEnvironmentClient Environment { get; }

    /// <summary><c>host.view.v1</c>: the area, scale and time each map shows, and the palette.</summary>
    IHostViewClient View { get; }

    /// <summary><c>host.fleet.v1</c>: managed fleets, vessels, assigned voyages, passage risk and fleet alerts.</summary>
    IHostFleetClient Fleet { get; }

    /// <summary>The host's name, from <c>HostInfo</c>, or <see langword="null"/> without a host.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The name, such as <c>SoundCharts</c>.</returns>
    Task<string?> GetHostNameAsync(CancellationToken cancellationToken = default);
}

/// <summary>Whether an add-in can call a host service.</summary>
public enum HostServiceAvailability
{
    /// <summary>The host serves it and the user granted it.</summary>
    Available,

    /// <summary>The host serves it, but the user didn't grant it: calls fail with <c>PERMISSION_DENIED</c>.</summary>
    NotGranted,

    /// <summary>This host doesn't serve it: calls fail with <c>UNIMPLEMENTED</c>.</summary>
    NotInHost,

    /// <summary>The add-in didn't declare it with <see cref="AddinApplicationBuilder.AddHostService"/> or <see cref="AddinApplicationBuilder.UseHostServices"/>.</summary>
    NotDeclared,

    /// <summary>The add-in runs without a host's socket and token, such as under a debugger or <c>s100 addin probe</c> with an address.</summary>
    NoHost,
}

/// <summary>A client of one host service.</summary>
public interface IHostServiceClient
{
    /// <summary>The service identifier, such as <see cref="AddinHostServices.OwnShipV1"/>.</summary>
    string ServiceId { get; }

    /// <summary>
    /// Whether the add-in can call the service. The host is asked once, with
    /// <c>HostInfo.GetServices</c>, and the answer kept.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The availability.</returns>
    ValueTask<HostServiceAvailability> GetStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>A client of <c>host.ownship.v1</c>.</summary>
public interface IHostOwnShipClient : IHostServiceClient
{
    /// <summary>Own ship now.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The state; its <c>Fix</c> is <see langword="null"/> when the host has none.</returns>
    Task<OwnShipState> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>Own ship now and on each change, at most once per <paramref name="minimumInterval"/>.</summary>
    /// <param name="minimumInterval">The least time between states; the host raises a shorter one to its own minimum.</param>
    /// <param name="cancellationToken">Ends the watch.</param>
    /// <returns>The states.</returns>
    IAsyncEnumerable<OwnShipState> WatchAsync(TimeSpan minimumInterval, CancellationToken cancellationToken = default);
}

/// <summary>A client of <c>host.environment.v1</c>.</summary>
public interface IHostEnvironmentClient : IHostServiceClient
{
    /// <summary>The most points one call takes.</summary>
    const int MaxPoints = 1000;

    /// <summary>Every depth the host has at each point.</summary>
    /// <param name="points">From 1 to <see cref="MaxPoints"/> WGS 84 points.</param>
    /// <param name="time">When to read the water level; <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// One sample for each point, in order, and the datasets round the points
    /// that the host has open but couldn't read. <see cref="HostDepths.Choose"/>
    /// picks the depth SoundCharts uses.
    /// </returns>
    Task<SampleDepthResponse> SampleDepthAsync(IReadOnlyList<GeoPoint> points, DateTimeOffset? time = null, CancellationToken cancellationToken = default);

    /// <summary>Every depth the host has at one point.</summary>
    /// <param name="latitude">WGS 84 latitude, in degrees.</param>
    /// <param name="longitude">WGS 84 longitude, in degrees.</param>
    /// <param name="time">When to read the water level; <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The sample.</returns>
    Task<DepthSample> SampleDepthAsync(double latitude, double longitude, DateTimeOffset? time = null, CancellationToken cancellationToken = default);
}

/// <summary>A client of <c>host.view.v1</c>.</summary>
public interface IHostViewClient : IHostServiceClient
{
    /// <summary>What the maps show now.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The state.</returns>
    Task<ViewState> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>What the maps show now and on each change, at most once per <paramref name="minimumInterval"/>.</summary>
    /// <param name="minimumInterval">The least time between states; the host raises a shorter one to its own minimum.</param>
    /// <param name="cancellationToken">Ends the watch.</param>
    /// <returns>The states.</returns>
    IAsyncEnumerable<ViewState> WatchAsync(TimeSpan minimumInterval, CancellationToken cancellationToken = default);
}

/// <summary>A client of <c>host.fleet.v1</c>.</summary>
public interface IHostFleetClient : IHostServiceClient
{
    /// <summary>The host's managed fleets, vessels, assigned voyages and alerts now.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The current fleet state.</returns>
    Task<HostFleetState> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>The fleet state now and on each change, at most once per <paramref name="minimumInterval"/>.</summary>
    /// <param name="minimumInterval">The least time between states; the host raises a shorter one to its own minimum.</param>
    /// <param name="cancellationToken">Ends the watch.</param>
    /// <returns>The states.</returns>
    IAsyncEnumerable<HostFleetState> WatchAsync(TimeSpan minimumInterval, CancellationToken cancellationToken = default);
}
