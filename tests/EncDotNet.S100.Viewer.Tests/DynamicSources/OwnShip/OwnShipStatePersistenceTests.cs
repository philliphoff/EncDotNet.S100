using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>Own ship's state is saved and comes back held at the next launch (own-ship UX design P2, Q2).</summary>
public sealed class OwnShipStatePersistenceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");

    private static SteerableOwnShipPositionProvider Seed()
        => SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            50.8, -1.3, Angle.FromDegrees(90.0), Speed.FromMetresPerSecond(5.0), DateTimeOffset.UnixEpoch));

    [Fact]
    public void SaveAndRestore_RoundTrip_ComesBackHeld()
    {
        var settings = ViewerSettings.Load(_path);
        using (var provider = Seed())
        using (var persistence = new OwnShipStatePersistence(
            provider, settings, new FakeTimeProvider(), post: a => a(), OwnShipStatePersistence.DefaultSaveInterval, () => null))
        {
            provider.SetState(47.6, -122.3, courseOverGroundDeg: 10.0);
            provider.SetCourse(45.0);
            provider.SetSpeed(Speed.FromKnots(6.5).TotalMetresPerSecond);
            provider.SetTurnRate(1.5);
            persistence.Flush();
        }

        var reloaded = ViewerSettings.Load(_path);
        using var restored = Seed();
        Assert.True(OwnShipStatePersistence.Restore(restored, reloaded));

        var fix = restored.Current!;
        Assert.Equal(47.6, fix.Latitude, 9);
        Assert.Equal(-122.3, fix.Longitude, 9);
        Assert.Equal(45.0, fix.CourseOverGround!.Value.TotalDegrees, 9);
        Assert.True(restored.IsHeld);
        Assert.Equal(0.0, fix.SpeedOverGround!.Value.TotalMetresPerSecond);
        Assert.Equal(1.5, restored.TurnRateDegPerSec);

        restored.Resume();
        Assert.Equal(6.5, Speed.FromMetresPerSecond(restored.OrderedSpeedMs).TotalKnots, 6);
    }

    [Fact]
    public void HeldAtShutdown_StillResumesTheLastSpeed()
    {
        var settings = ViewerSettings.Load(_path);
        using (var provider = Seed())
        using (var persistence = new OwnShipStatePersistence(
            provider, settings, new FakeTimeProvider(), post: a => a(), OwnShipStatePersistence.DefaultSaveInterval, () => null))
        {
            provider.Hold();
            persistence.Flush();
        }

        using var restored = Seed();
        OwnShipStatePersistence.Restore(restored, ViewerSettings.Load(_path));
        restored.Resume();

        Assert.Equal(5.0, restored.OrderedSpeedMs, 9);
    }

    [Fact]
    public void FirstRun_KeepsTheSeed()
    {
        using var provider = Seed();

        Assert.False(OwnShipStatePersistence.Restore(provider, ViewerSettings.Load(_path)));
        Assert.Equal(50.8, provider.Current!.Latitude);
        Assert.False(provider.IsHeld);
    }

    [Fact]
    public void OrderChanges_SaveAtOnce_PositionOnlyEveryInterval()
    {
        var settings = ViewerSettings.Load(_path);
        var clock = new FakeTimeProvider();
        var saves = 0;
        using var provider = Seed();
        using var persistence = new OwnShipStatePersistence(
            provider, settings, clock, post: a => { saves++; a(); }, TimeSpan.FromSeconds(30), () => null);

        provider.SetCourse(180.0);
        Assert.Equal(1, saves);
        Assert.Equal(180.0, settings.OwnShipState!.CourseDegrees);

        provider.Tick(TimeSpan.FromSeconds(1));
        provider.Tick(TimeSpan.FromSeconds(1));
        Assert.Equal(1, saves);

        clock.Advance(TimeSpan.FromSeconds(31));
        provider.Tick(TimeSpan.FromSeconds(1));
        Assert.Equal(2, saves);
    }

    public void Dispose()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
