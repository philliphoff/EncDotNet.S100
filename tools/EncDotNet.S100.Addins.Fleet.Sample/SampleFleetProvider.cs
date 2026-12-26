using EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>
/// Publishes a deterministic sample managed fleet with vessel profiles and an
/// optional planned voyage route, and refreshes on demand.
/// </summary>
internal sealed class SampleFleetProvider(SampleFleet sample) : FleetProvider<SampleFleetOptions>
{
    private static readonly DateTimeOffset BaseEta = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);

    public override string ProviderName => "Sample Fleet";

    public override bool IsSimulated => true;

    public override bool SupportsVoyageRoutes => true;

    public override bool SupportsRefreshCommand => true;

    public override TimeSpan? RecommendedSyncInterval => TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(IFleetSession<SampleFleetOptions> session, CancellationToken cancellationToken)
    {
        if (sample.Fails)
        {
            session.SetStatus(FleetProviderState.Error, "The upstream fleet service is offline.");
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

    private static async Task PublishAsync(IFleetSession<SampleFleetOptions> session, CancellationToken cancellationToken)
    {
        var fleet = BuildFleet(session.Options.FleetName);
        IReadOnlyList<FleetVoyageAssignment>? voyages = session.Options.IncludeVoyageRoutes
            ? BuildVoyages()
            : null;
        await session.PublishSnapshotAsync([fleet], voyages, DateTimeOffset.UtcNow, cancellationToken);
    }

    private static FleetDefinition BuildFleet(string fleetName) => new()
    {
        Id = "sample-puget-sound",
        Name = string.IsNullOrWhiteSpace(fleetName) ? "Puget Sound Express" : fleetName,
        ShortLabel = "PSE",
        ColourKey = "fleet-blue",
        Vessels =
        [
            new FleetVesselProfile
            {
                Imo = 9074729,
                BoundMmsi = 366999111,
                Name = "MV CASCADE TRADER",
                CallSign = "WDF9074",
                ShipType = 70,
                LengthOverallMetres = 148.5,
                BeamMetres = 23.2,
                DesignDraughtMetres = 8.4,
                SquatAllowanceMetres = 0.6,
                RequiredUkcMetres = 1.5,
                AirDraftMetres = 34.0,
                RequiredAirGapMetres = 2.0,
                MaxWindMetresPerSecond = 20.0,
                MaxWaveMetres = 4.0,
                Notes = "Sample container feeder vessel.",
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["operator"] = "SoundCharts Demo Line",
                    ["flag"] = "US",
                },
            },
            new FleetVesselProfile
            {
                Imo = 9321483,
                BoundMmsi = 366999222,
                Name = "MV OLYMPIC SOUND",
                CallSign = "WDF9321",
                ShipType = 60,
                LengthOverallMetres = 96.0,
                BeamMetres = 18.4,
                DesignDraughtMetres = 4.8,
                SquatAllowanceMetres = 0.4,
                RequiredUkcMetres = 1.0,
                AirDraftMetres = 22.5,
                RequiredAirGapMetres = 1.5,
                MaxWindMetresPerSecond = 18.0,
                MaxWaveMetres = 3.0,
                Notes = "Sample coastal passenger ferry.",
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["operator"] = "SoundCharts Demo Line",
                    ["flag"] = "US",
                },
            },
        ],
    };

    private static IReadOnlyList<FleetVoyageAssignment> BuildVoyages() =>
    [
        new FleetVoyageAssignment
        {
            VesselKey = "imo:9074729",
            RouteId = "sample-sea-ptw",
            RouteName = "Seattle to Admiralty Inlet",
            Waypoints =
            [
                new FleetWaypoint(47.6062, -122.3425)
                {
                    Name = "Elliott Bay Departure",
                    PlannedEta = BaseEta,
                },
                new FleetWaypoint(47.6615, -122.4420)
                {
                    Name = "West Point",
                    PlannedSpeedKnots = 13.5,
                    PlannedEta = BaseEta.AddMinutes(30),
                    PortCrossTrackLimitMetres = 250,
                    StarboardCrossTrackLimitMetres = 250,
                },
                new FleetWaypoint(47.8200, -122.4950)
                {
                    Name = "Point No Point",
                    PlannedSpeedKnots = 14.0,
                    PlannedEta = BaseEta.AddMinutes(75),
                    PortCrossTrackLimitMetres = 300,
                    StarboardCrossTrackLimitMetres = 300,
                },
            ],
        },
    ];
}
