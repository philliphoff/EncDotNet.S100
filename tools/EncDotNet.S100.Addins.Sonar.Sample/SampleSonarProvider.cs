using EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>A flat seabed, with a shoal half as deep 80 m ahead.</summary>
internal sealed class SampleSonarProvider(SampleSonar sonar) : SonarProvider<SampleSonarOptions>
{
    private const float Range = 120;
    private const float Sector = 90;
    private const float ShoalAhead = 80;
    private const float ShoalRadius = 12;

    public override string Model => "Sample sonar";

    public override bool IsSimulated => sonar.IsSimulated;

    public override bool IsMotionCompensated => sonar.IsMotionCompensated;

    protected override async Task RunAsync(ISonarSession<SampleSonarOptions> session, CancellationToken cancellationToken)
    {
        if (sonar.Fails)
        {
            session.SetStatus(SonarProviderState.Error, "The sonar is switched off.");
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return;
        }

        session.SetStatus(SonarProviderState.Streaming);
        var interval = TimeSpan.FromMilliseconds(session.Options.IntervalMs);
        while (!cancellationToken.IsCancellationRequested)
        {
            await session.ReportPingAsync(Ping((float)session.Options.DepthMetres), cancellationToken);
            await Task.Delay(interval, cancellationToken);
        }
    }

    private SonarPing Ping(float depth)
    {
        var returns = new List<SonarReturn>();
        for (var bearing = -Sector / 2; bearing <= Sector / 2; bearing += 2)
        {
            var (sin, cos) = MathF.SinCos(bearing * MathF.PI / 180);
            for (var distance = 5f; distance <= Range; distance += 2.5f)
            {
                var (forward, starboard) = (distance * cos, distance * sin);
                var fromShoal = MathF.Sqrt(((forward - ShoalAhead) * (forward - ShoalAhead)) + (starboard * starboard));
                returns.Add(new SonarReturn(forward, starboard, fromShoal <= ShoalRadius ? depth / 2 : depth));
            }
        }

        return new SonarPing
        {
            Timestamp = DateTimeOffset.UtcNow,
            MaxRangeMetres = Range,
            SectorWidthDegrees = Sector,
            Returns = returns,
            Motion = sonar.SendsMotion ? new SonarMotion { PitchDegrees = 2, RollDegrees = -3, HeaveMetres = 0.4 } : null,
        };
    }
}
