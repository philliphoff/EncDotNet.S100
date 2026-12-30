using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Position;

/// <summary>Made-up own-ship fixes off Seattle, heading east.</summary>
internal sealed class SamplePositionProvider(SampleCapabilitiesOptions capabilities) : PositionProvider<SampleOptions>
{
    public override AddinSourceKind SourceKind => AddinSourceKind.Simulated;

    public override bool ProvidesAccuracy => true;

    public override bool ProvidesSatellites => true;

    public override bool SupportsRateControl => true;

    public override double MaxUpdateRateHz => 20;

    protected override async Task RunAsync(IPositionSession<SampleOptions> session, CancellationToken cancellationToken)
    {
        session.SetStatus(PositionProviderState.Streaming, "Streaming synthetic own-ship fixes.");
        for (var tick = 0; !cancellationToken.IsCancellationRequested; tick++)
        {
            await session.ReportHeadingAsync(
                new HeadingReading { Timestamp = DateTimeOffset.UtcNow, HeadingDegrees = 91.5, RateOfTurnDegreesPerMinute = 1.2 },
                cancellationToken);
            await session.ReportFixAsync(Fix(tick), cancellationToken);
            await Task.Delay(IntervalOf(session), cancellationToken);
        }
    }

    // One-shot queries get a fix at once, unless the sample was started to refuse them.
    protected override Task<PositionFix?> GetCurrentPositionAsync(
        SampleOptions options,
        PositionAccuracy accuracy,
        PositionFix? latest,
        CancellationToken cancellationToken) =>
        Task.FromResult(capabilities.DisableUnaryPosition ? null : latest ?? Fix(0));

    // The IntervalMs option wins; without it, the host's requested interval, within 10 ms to 5 s.
    private static TimeSpan IntervalOf(IPositionSession<SampleOptions> session) =>
        session.Raw.Config.ContainsKey(nameof(SampleOptions.IntervalMs))
            ? TimeSpan.FromMilliseconds(session.Options.IntervalMs)
            : session.Request.MinUpdateInterval is { } requested && requested >= TimeSpan.FromMilliseconds(10)
                ? TimeSpan.FromMilliseconds(Math.Min(requested.TotalMilliseconds, 5000))
                : TimeSpan.FromMilliseconds(50);

    private static PositionFix Fix(int tick) => new()
    {
        Timestamp = DateTimeOffset.UtcNow,
        Latitude = 47.6100 + (tick * 0.0001),
        Longitude = -122.3500 + (tick * 0.0001),
        AltitudeMetres = 4.5,
        CourseOverGroundDegrees = 90.0,
        SpeedOverGroundKnots = 10.2,
        HeadingDegrees = 91.5,
        RateOfTurnDegreesPerMinute = 1.2,
        MagneticVariationDegrees = 15.0,
        HorizontalAccuracyMetres = 1.8,
        VerticalAccuracyMetres = 2.4,
        Hdop = 0.7,
        SatellitesInUse = 12,
        Quality = PositionFixQuality.Differential,
    };
}
