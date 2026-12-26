using EncDotNet.S100.Addins.Sdk.Fleet;

namespace Addin1;

/// <summary>
/// Publishes a synthetic managed fleet and responds to refresh requests.
/// Replace <see cref="BuildFleet"/> with calls to your fleet management API.
/// </summary>
public sealed class Addin1FleetProvider : FleetProvider<Addin1Options>
{
    public override string ProviderName => "Addin1";

    public override bool IsSimulated => true;

    public override bool SupportsVoyageRoutes => true;

    public override bool SupportsRefreshCommand => true;

    public override TimeSpan? RecommendedSyncInterval => TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(IFleetSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        await PublishAsync(session, cancellationToken);

        while (!cancellationToken.IsCancellationRequested)
        {
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            waitCts.CancelAfter(session.Options.Interval);
            try
            {
                await session.WaitForRefreshAsync(waitCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Periodic sync interval elapsed.
            }

            await PublishAsync(session, cancellationToken);
        }
    }

    private static async Task PublishAsync(IFleetSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        var fleet = BuildFleet(session.Options.FleetName);
        var voyages = new[]
        {
            new FleetVoyageAssignment
            {
                VesselKey = "imo:9074729",
                RouteId = "addin1-sample-route",
                RouteName = "Puget Sound Transit",
                Waypoints =
                [
                    new FleetWaypoint(47.6062, -122.3425) { Name = "Seattle" },
                    new FleetWaypoint(47.6240, -122.4200) { Name = "West Point", PlannedSpeedKnots = 12.0, PortCrossTrackLimitMetres = 200, StarboardCrossTrackLimitMetres = 200 },
                    new FleetWaypoint(47.7100, -122.4600) { Name = "Point Wells", PlannedSpeedKnots = 12.0, PortCrossTrackLimitMetres = 200, StarboardCrossTrackLimitMetres = 200 },
                ],
            },
        };

        await session.PublishSnapshotAsync([fleet], voyages, DateTimeOffset.UtcNow, cancellationToken);
    }

    private static FleetDefinition BuildFleet(string fleetName) => new()
    {
        Id = "addin1-fleet",
        Name = string.IsNullOrWhiteSpace(fleetName) ? "Addin1 Fleet" : fleetName,
        ShortLabel = "A1",
        ColourKey = "fleet-primary",
        Vessels =
        [
            new FleetVesselProfile
            {
                Imo = 9074729,
                BoundMmsi = 366999111,
                Name = "MV EXAMPLE ONE",
                CallSign = "WDF1234",
                ShipType = 70,
                LengthOverallMetres = 120,
                BeamMetres = 20,
                DesignDraughtMetres = 6.5,
                RequiredUkcMetres = 1.5,
            },
        ],
    };
}
