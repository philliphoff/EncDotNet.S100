using EncDotNet.S100.Addins.Sdk.Routes;

/// <summary>
/// Publishes a deterministic sample catalog of curated Puget Sound passages
/// (standard bidirectional ferry corridors and a contingency route), and
/// refreshes on demand.
/// </summary>
internal sealed class SampleRouteProvider(SampleRoutes sample) : RouteProvider<SampleRouteOptions>
{
    private static readonly DateTimeOffset BaseUpdated = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);

    public override string ProviderName => "Sample Route Catalog";

    public override bool IsSimulated => true;

    public override bool SupportsRefreshCommand => true;

    public override TimeSpan? RecommendedSyncInterval => TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(IRouteSession<SampleRouteOptions> session, CancellationToken cancellationToken)
    {
        if (sample.Fails)
        {
            session.SetStatus(RouteProviderState.Error, "The upstream route repository is offline.");
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return;
        }

        await PublishAsync(session, cancellationToken);

        var interval = TimeSpan.FromMilliseconds(session.Options.IntervalMs);
        while (!cancellationToken.IsCancellationRequested)
        {
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            waitCts.CancelAfter(interval);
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

    private static async Task PublishAsync(IRouteSession<SampleRouteOptions> session, CancellationToken cancellationToken)
    {
        var routes = BuildRoutes(session.Options);
        await session.PublishSnapshotAsync(routes, DateTimeOffset.UtcNow, cancellationToken);
    }

    private static IReadOnlyList<ContributedRoute> BuildRoutes(SampleRouteOptions options)
    {
        var all = new List<ContributedRoute>
        {
            new()
            {
                RouteId = "pse-seattle-bainbridge",
                Name = "Seattle – Bainbridge Standard",
                Edition = 3,
                Group = "Standard Passages",
                Category = RouteCategory.Standard,
                Tags = ["ferry", "year-round"],
                FleetIds = ["sample-puget-sound"],
                IsBidirectional = true,
                Author = "SoundCharts Demo Line",
                Description = "Routine Elliott Bay to Eagle Harbor commuter crossing.",
                DeparturePortId = "USSEA",
                ArrivalPortId = "USBIH",
                UpdatedAt = BaseUpdated,
                Defaults = new RoutePassageDefaults
                {
                    PlannedSpeedKnots = 15.0,
                    PortCrossTrackMetres = 90.0,
                    StarboardCrossTrackMetres = 90.0,
                    RequiredUkcMetres = 1.0,
                },
                Waypoints =
                [
                    new RouteWaypoint(47.6025, -122.3387) { Number = 1, Name = "Colman Dock Slip 2", Fixed = true },
                    new RouteWaypoint(47.6207, -122.4080) { Number = 2, Name = "Alki Traffic Lane Entry", TurnRadiusNm = 0.25 },
                    new RouteWaypoint(47.6235, -122.4850) { Number = 3, Name = "Tyee Shoal Buoy", TurnRadiusNm = 0.20 },
                    new RouteWaypoint(47.6226, -122.5105) { Number = 4, Name = "Eagle Harbor Slip 1", Fixed = true },
                ],
                Legs =
                [
                    new RouteLeg { Geometry = RouteLegGeometry.Loxodrome, PlannedSpeedKnots = 15.0, Note = "Watch outbound VTS lane" },
                    new RouteLeg { Geometry = RouteLegGeometry.Loxodrome, PlannedSpeedKnots = 15.0 },
                    new RouteLeg { Geometry = RouteLegGeometry.Loxodrome, PlannedSpeedKnots = 9.0, PortCrossTrackMetres = 50.0, StarboardCrossTrackMetres = 50.0, Note = "Reduce speed entering Eagle Harbor" },
                ],
            },
            new()
            {
                RouteId = "pse-seattle-bremerton",
                Name = "Seattle – Bremerton Standard",
                Edition = 2,
                Group = "Standard Passages",
                Category = RouteCategory.Standard,
                Tags = ["ferry", "rich-passage"],
                FleetIds = ["sample-puget-sound"],
                IsBidirectional = true,
                Author = "SoundCharts Demo Line",
                Description = "Standard crossing via Rich Passage and Sinclair Inlet.",
                DeparturePortId = "USSEA",
                ArrivalPortId = "USPWT",
                UpdatedAt = BaseUpdated,
                Defaults = new RoutePassageDefaults
                {
                    PlannedSpeedKnots = 14.5,
                    PortCrossTrackMetres = 100.0,
                    StarboardCrossTrackMetres = 100.0,
                },
                Waypoints =
                [
                    new RouteWaypoint(47.6025, -122.3387) { Number = 1, Name = "Colman Dock Slip 1" },
                    new RouteWaypoint(47.5775, -122.4580) { Number = 2, Name = "Restoration Point" },
                    new RouteWaypoint(47.5880, -122.5560) { Number = 3, Name = "Rich Passage East" },
                    new RouteWaypoint(47.5625, -122.6250) { Number = 4, Name = "Bremerton Terminal" },
                ],
            },
        };

        if (options.IncludeContingency)
        {
            all.Add(new ContributedRoute
            {
                RouteId = "pse-colvos-contingency",
                Name = "Colvos Passage Southbound",
                Edition = 1,
                Group = "Contingency",
                Category = RouteCategory.Contingency,
                Tags = ["contingency", "weather-lee"],
                FleetIds = ["sample-puget-sound"],
                IsBidirectional = false,
                Author = "SoundCharts Demo Line",
                Description = "Sheltered southbound transit west of Vashon Island in heavy southerly weather.",
                DeparturePortId = "USSEA",
                ArrivalPortId = "USTIW",
                UpdatedAt = BaseUpdated,
                Defaults = new RoutePassageDefaults
                {
                    PlannedSpeedKnots = 12.0,
                    PortCrossTrackMetres = 150.0,
                    StarboardCrossTrackMetres = 150.0,
                },
                Waypoints =
                [
                    new RouteWaypoint(47.5720, -122.4350) { Number = 1, Name = "Blake Island North" },
                    new RouteWaypoint(47.4500, -122.5150) { Number = 2, Name = "Southworth Channel" },
                    new RouteWaypoint(47.3420, -122.5360) { Number = 3, Name = "Point Dalco" },
                ],
            });
        }

        if (!string.IsNullOrWhiteSpace(options.FleetFilter))
        {
            var filter = options.FleetFilter.Trim();
            return [.. all.Where(r => r.FleetIds.Contains(filter, StringComparer.OrdinalIgnoreCase))];
        }

        return all;
    }
}
