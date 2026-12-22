using EncDotNet.S100.Addins.Sdk.Sonar;

namespace Addin1;

/// <summary>
/// A synthetic sonar over a flat seabed at the depth in the options. Replace
/// the loop with reads from the sonar.
/// </summary>
public sealed class Addin1SonarProvider : SonarProvider<Addin1Options>
{
    private const float Range = 100;
    private const float Sector = 60;

    public override string Model => "Addin1";

    public override bool IsSimulated => true;

    protected override async Task RunAsync(ISonarSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        var depth = (float)session.Options.DepthMetres;
        session.SetStatus(SonarProviderState.Streaming);
        while (!cancellationToken.IsCancellationRequested)
        {
            var returns = new List<SonarReturn>();
            for (var bearing = -Sector / 2; bearing <= Sector / 2; bearing += 5)
            {
                var (sin, cos) = MathF.SinCos(bearing * MathF.PI / 180);
                for (var distance = 10f; distance <= Range; distance += 10)
                {
                    returns.Add(new SonarReturn(distance * cos, distance * sin, depth));
                }
            }

            await session.ReportPingAsync(
                new SonarPing
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    MaxRangeMetres = Range,
                    SectorWidthDegrees = Sector,
                    Returns = returns,
                },
                cancellationToken);
            await Task.Delay(session.Options.Interval, cancellationToken);
        }
    }
}
