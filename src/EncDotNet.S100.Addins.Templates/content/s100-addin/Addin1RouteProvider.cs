using EncDotNet.S100.Addins.Sdk.Routes;

namespace Addin1;

/// <summary>
/// Publishes a synthetic catalog of curated routes and responds to refresh requests.
/// Replace <see cref="BuildRoutes"/> with calls to your route repository or routing API.
/// </summary>
public sealed class Addin1RouteProvider : RouteProvider<Addin1Options>
{
    public override string ProviderName => "Addin1";

    public override bool IsSimulated => true;

    public override bool SupportsRefreshCommand => true;

    public override TimeSpan? RecommendedSyncInterval => TimeSpan.FromMinutes(15);

    protected override async Task RunAsync(IRouteSession<Addin1Options> session, CancellationToken cancellationToken)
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

    private static async Task PublishAsync(IRouteSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        var routes = BuildRoutes(session.Options.GroupName);
        await session.PublishSnapshotAsync(routes, DateTimeOffset.UtcNow, cancellationToken);
    }

    private static ContributedRoute[] BuildRoutes(string groupName)
    {
        var group = string.IsNullOrWhiteSpace(groupName) ? "Standard Passages" : groupName;
        return
        [
            new ContributedRoute
            {
                RouteId = "addin1-sample-passage",
                Name = "Puget Sound Transit",
                Edition = 1,
                Group = group,
                Category = RouteCategory.Standard,
                Tags = ["standard"],
                IsBidirectional = true,
                Author = "Addin1",
                Description = "Sample curated passage.",
                Defaults = new RoutePassageDefaults
                {
                    PlannedSpeedKnots = 12.0,
                    PortCrossTrackMetres = 185,
                    StarboardCrossTrackMetres = 185,
                },
                Waypoints =
                [
                    new RouteWaypoint(47.6062, -122.3425) { Number = 1, Name = "Elliott Bay" },
                    new RouteWaypoint(47.6240, -122.4200) { Number = 2, Name = "West Point", TurnRadiusNm = 0.3 },
                    new RouteWaypoint(47.7100, -122.4600) { Number = 3, Name = "Point Wells" },
                ],
                Legs =
                [
                    new RouteLeg { Geometry = RouteLegGeometry.Loxodrome, Note = "Harbor departure" },
                    new RouteLeg { Geometry = RouteLegGeometry.Loxodrome },
                ],
            },
        ];
    }
}
