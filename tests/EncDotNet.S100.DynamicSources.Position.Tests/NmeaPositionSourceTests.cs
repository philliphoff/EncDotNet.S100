using EncDotNet.S100.Nmea;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Position.Tests;

public sealed class NmeaPositionSourceTests
{
    [Fact]
    public async Task CoalescesEpochMetadataOntoRmcFixAndEmitsHeading()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var nmeaText = string.Join(
            '\n',
            NmeaSentence.Format("GPGGA,123519.00,5048.000,N,00118.000,W,2,11,0.8,12.5,M,45.0,M,,"),
            NmeaSentence.Format("GNGST,123519.00,1.0,2.5,1.5,30.0,1.5,2.0,3.2"),
            NmeaSentence.Format("HEHDT,088.5,T"),
            NmeaSentence.Format("TIROT,6.5,A"),
            NmeaSentence.Format("GPRMC,123519.00,A,5048.000,N,00118.000,W,10.5,090.0,151226,1.2,W,D"));

        var source = new NmeaPositionSource(NmeaStreamLineSource.FromText(nmeaText), timeProvider: clock);
        var fixes = new List<PositionFix>();
        var headings = new List<HeadingReading>();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);
        sub.FixReceived += (_, fix) => fixes.Add(fix);
        sub.HeadingReceived += (_, h) => headings.Add(h);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.Stopped)
            {
                stopped.TrySetResult();
            }
        };

        if (sub.ConnectionStatus.State != PositionConnectionState.Stopped)
        {
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, fixes.Count); // GGA fix + enriched RMC fix
        var rmcFix = fixes[^1];
        Assert.Equal(50.8, rmcFix.Latitude, 5);
        Assert.Equal(-1.3, rmcFix.Longitude, 5);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 12, 35, 19, TimeSpan.Zero), rmcFix.Timestamp);
        Assert.Equal(clock.GetUtcNow(), rmcFix.ReceivedAt);
        Assert.Equal(90.0, rmcFix.CourseOverGround!.Value.TotalDegrees, 4);
        Assert.Equal(10.5, rmcFix.SpeedOverGround!.Value.TotalKnots, 4);
        Assert.Equal(88.5, rmcFix.Heading!.Value.TotalDegrees, 4);
        Assert.Equal(6.5, rmcFix.RateOfTurnDegPerMin!.Value, 4);
        Assert.Equal(-1.2, rmcFix.MagneticVariation!.Value.TotalDegrees, 4);
        Assert.Equal(PositionFixQuality.Differential, rmcFix.Quality);
        Assert.Equal(11, rmcFix.SatellitesInUse);
        Assert.Equal(0.8, rmcFix.Hdop!.Value, 4);
        Assert.Equal(12.5, rmcFix.Altitude!.Value.TotalMetres, 4);
        Assert.Equal(2.5, rmcFix.HorizontalAccuracy!.Value.TotalMetres, 4);
        Assert.Equal(3.2, rmcFix.VerticalAccuracy!.Value.TotalMetres, 4);

        Assert.True(headings.Count >= 2);
        Assert.Equal(88.5, headings[^1].Heading!.Value.TotalDegrees, 4);
        Assert.Equal(6.5, headings[^1].RateOfTurnDegPerMin!.Value, 4);
    }

    [Fact]
    public async Task InvalidRmcReportsNoFixWithoutEmittingPosition()
    {
        var nmeaText = NmeaSentence.Format("GPRMC,123519.00,V,,,,,,,151226,,,N");
        var source = new NmeaPositionSource(NmeaStreamLineSource.FromText(nmeaText));
        var sawNoFix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixes = new List<PositionFix>();

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);
        sub.FixReceived += (_, f) => fixes.Add(f);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.NoFix)
            {
                sawNoFix.TrySetResult();
            }
        };

        await sawNoFix.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(fixes);
    }

    [Fact]
    public async Task GetCurrentPositionAsync_ReturnsFirstValidFix()
    {
        var nmeaText = string.Join(
            '\n',
            NmeaSentence.Format("GPRMC,120000.00,V,,,,,,,151226,,,N"),
            NmeaSentence.Format("GNGLL,5048.000,N,00118.000,W,120001.00,A,A"));
        var source = new NmeaPositionSource(NmeaStreamLineSource.FromText(nmeaText));

        var fix = await ((IPositionSource)source).GetCurrentPositionAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(fix);
        Assert.Equal(50.8, fix.Latitude, 5);
        Assert.Equal(-1.3, fix.Longitude, 5);
    }
}
