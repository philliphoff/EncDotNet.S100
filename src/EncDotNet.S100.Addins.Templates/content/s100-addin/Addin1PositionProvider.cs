using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Position;

namespace Addin1;

/// <summary>
/// A synthetic own ship circling the point in the options. Replace the loop
/// with reads from a receiver or a service.
/// </summary>
public sealed class Addin1PositionProvider : PositionProvider<Addin1Options>
{
    // Remove this when the reports are real.
    public override AddinSourceKind SourceKind => AddinSourceKind.Simulated;

    protected override async Task RunAsync(IPositionSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        var options = session.Options;
        session.SetStatus(PositionProviderState.Streaming);
        for (var step = 0; !cancellationToken.IsCancellationRequested; step++)
        {
            var angle = step * Math.PI / 30;
            await session.ReportFixAsync(
                new PositionFix
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    Latitude = options.Latitude + (0.01 * Math.Sin(angle)),
                    Longitude = options.Longitude + (0.015 * Math.Cos(angle)),
                    Quality = PositionFixQuality.Simulated,
                    SpeedOverGroundKnots = 6,
                    CourseOverGroundDegrees = (360 - (step * 6)) % 360,
                    HeadingDegrees = (360 - (step * 6)) % 360,
                },
                cancellationToken);
            await Task.Delay(options.Interval, cancellationToken);
        }
    }
}
