using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Ais;

namespace Addin1;

/// <summary>
/// One synthetic vessel circling the point in the options. Replace the loop
/// with reads from a receiver or a service. The SDK drops the reports
/// SoundCharts didn't ask for, such as targets outside the chart's view.
/// </summary>
public sealed class Addin1AisProvider : AisProvider<Addin1Options>
{
    // Remove this when the reports are real.
    public override AddinSourceKind SourceKind => AddinSourceKind.Simulated;

    private const uint Mmsi = 366999001;

    protected override async Task RunAsync(IAisSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        var options = session.Options;
        session.SetStatus(AisProviderState.Streaming);
        await session.ReportAsync(
            new AisStaticData
            {
                Mmsi = Mmsi,
                Timestamp = DateTimeOffset.UtcNow,
                VesselName = "ADDIN SAMPLE",
                ShipType = 52,
            },
            cancellationToken);

        for (var step = 0; !cancellationToken.IsCancellationRequested; step++)
        {
            var angle = step * Math.PI / 30;
            await session.ReportAsync(
                new AisPositionReport
                {
                    Mmsi = Mmsi,
                    Timestamp = DateTimeOffset.UtcNow,
                    Latitude = options.Latitude + (0.01 * Math.Sin(angle)),
                    Longitude = options.Longitude + (0.015 * Math.Cos(angle)),
                    SpeedOverGroundKnots = 6,
                    CourseOverGroundDegrees = (360 - (step * 6)) % 360,
                },
                cancellationToken);
            await Task.Delay(options.Interval, cancellationToken);
        }
    }
}
