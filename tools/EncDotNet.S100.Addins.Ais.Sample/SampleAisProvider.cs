using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>
/// Two made-up vessels: one in Puget Sound heading north and one in San
/// Francisco Bay heading east, far enough apart for a test to tell the area
/// filter works. The SDK drops the reports the host's filter doesn't want.
/// </summary>
internal sealed class SampleAisProvider : AisProvider<SampleOptions>
{
    public override AddinSourceKind SourceKind => AddinSourceKind.Simulated;

    private const uint PugetSound = 366900001u;
    private const uint SanFrancisco = 366900002u;

    protected override async Task RunAsync(IAisSession<SampleOptions> session, CancellationToken cancellationToken)
    {
        session.SetStatus(AisProviderState.Streaming, "Streaming synthetic Puget Sound targets.");
        var interval = TimeSpan.FromMilliseconds(session.Options.IntervalMs);
        for (var tick = 0; !cancellationToken.IsCancellationRequested; tick++)
        {
            var now = DateTimeOffset.UtcNow;
            if (tick == 0)
            {
                await session.ReportAsync(
                    new AisStaticData
                    {
                        Mmsi = PugetSound,
                        Timestamp = now,
                        VesselName = "PUGET SOUND SAMPLE",
                        CallSign = "WDF0001",
                        ShipType = 60,
                        Destination = "BAINBRIDGE",
                        Dimensions = new AisDimensions(LengthMetres: 110, BeamMetres: 26, BowOffsetMetres: 55, PortOffsetMetres: 13),
                    },
                    cancellationToken);
            }

            await session.ReportAsync(
                new AisPositionReport
                {
                    Mmsi = PugetSound,
                    Timestamp = now,
                    Latitude = 47.60 + (tick * 0.0005),
                    Longitude = -122.40,
                    CourseOverGroundDegrees = 0,
                    HeadingDegrees = 0,
                    SpeedOverGroundKnots = 12,
                    NavigationStatus = 0,
                },
                cancellationToken);
            await session.ReportAsync(
                new AisPositionReport
                {
                    Mmsi = SanFrancisco,
                    Timestamp = now,
                    Latitude = 37.80,
                    Longitude = -122.42 + (tick * 0.0005),
                    CourseOverGroundDegrees = 90,
                    HeadingDegrees = 90,
                    SpeedOverGroundKnots = 10,
                    NavigationStatus = 0,
                },
                cancellationToken);
            await Task.Delay(interval, cancellationToken);
        }
    }
}
