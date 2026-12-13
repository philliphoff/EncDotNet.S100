using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources;

public sealed class PirateModeCoordinatorTests
{
    private sealed class StubHelm : IOwnShipHelm
    {
        public int SetStateCalls { get; private set; }

        public void SetState(double latitude, double longitude, double? courseOverGroundDeg = null, double? speedOverGroundMs = null, double? headingDeg = null) => SetStateCalls++;
        public void SetCourse(double courseDeg) { }
        public void NudgeCourse(double deltaDeg) { }
        public void SetSpeed(double speedMs) { }
        public void NudgeSpeed(double deltaMs) { }
        public void SetTurnRate(double degreesPerSecond) { }
        public void SteerToward(double latitude, double longitude) { }
        public void Hold() { }
        public void Resume() { }
        public void SetEngineOrder(EngineOrder order) { }
        public void StepEngineOrder(int detents) { }
        public void TrimSpeed(double deltaKnots) { }
        public void FollowTrack(OwnShipTrack track, OwnShipTrackJoin join) { }
        public void FollowTrackHeld(OwnShipTrack track) { }
        public void UpdateTrack(OwnShipTrack track) { }
        public void SteerByHeading() { }
        public void SetEngineOrderSpeeds(EngineOrderSpeeds speeds) { }
    }

    private sealed class StubGeometryOverride : IOwnShipVesselGeometryOverride
    {
        public void SetOverride(DynamicVesselGeometry? geometry) { }
        public void ClearOverride() { }
    }

    private static DynamicFeature Target(string id = "ais:123") => new()
    {
        Id = id,
        Kind = "vessel.ais.cargo",
        GeometryType = GeometryType.Point,
        Coordinates = new[] { new GeoPosition(50.0, -1.0) },
        Motion = new DynamicMotion { CourseOverGround = Angle.FromDegrees(90.0), Heading = Angle.FromDegrees(88.0), SpeedOverGround = Speed.FromKnots(10.0) },
        LastUpdated = DateTimeOffset.UnixEpoch,
    };

    private static readonly TimeProvider Clock = TimeProvider.System;

    private static (PirateModeController Controller, ExcludingAisFeatureSource Exclusion) Build(params DynamicFeature[] features)
        => Build(new StubHelm(), features);

    private static (PirateModeController Controller, ExcludingAisFeatureSource Exclusion) Build(StubHelm helm, params DynamicFeature[] features)
    {
        var raw = new FakeDynamicFeatureSource(
            "ais",
            new DynamicSourceMetadata { DisplayName = "AIS targets", RendererKey = "vessel.ais" });
        raw.SetFeatures(features);
        var exclusion = new ExcludingAisFeatureSource(raw);
        var controller = new PirateModeController(exclusion, helm, new StubGeometryOverride(), Clock);
        return (controller, exclusion);
    }

    [Fact]
    public void Engage_CopiesTheVessel_TurnsOwnShipOn_AndPersists()
    {
        var helm = new StubHelm();
        var (controller, exclusion) = Build(helm, Target("ais:123456789"));
        var settings = new ViewerSettings { IsReadOnly = true };
        var copiedBeforeTurnedOn = false;

        var coordinator = new PirateModeCoordinator(
            controller, settings, e => copiedBeforeTurnedOn = e && helm.SetStateCalls == 1, Clock);

        var outcome = coordinator.Engage(123456789u, HelmVesselMode.StartFrom);

        Assert.Equal(PirateFollowOutcome.AppliedFix, outcome);
        Assert.True(copiedBeforeTurnedOn); // so it isn't placed at the view centre
        Assert.Equal(OwnShipPositionSource.FollowAisTarget.ToString(), settings.OwnShipPositionSource);
        Assert.Equal(123456789u, settings.OwnShipFollowMmsi);
        Assert.True(controller.IsActive);
        Assert.Equal(123456789u, controller.FollowedMmsi);
        Assert.Equal("ais:123456789", exclusion.ExcludedId);
    }

    [Fact]
    public void Release_StopsController_AndRevertsSettings()
    {
        var (controller, _) = Build(Target("ais:123456789"));
        var settings = new ViewerSettings { IsReadOnly = true };

        var coordinator = new PirateModeCoordinator(controller, settings, _ => { }, Clock);

        coordinator.Engage(123456789u, HelmVesselMode.StartFrom);
        coordinator.Release();

        Assert.False(controller.IsActive);
        Assert.Equal(OwnShipPositionSource.Simulated.ToString(), settings.OwnShipPositionSource);
        Assert.Null(settings.OwnShipFollowMmsi);
    }

    [Fact]
    public void RestoreFromSettings_ReattachesWithoutCopyingAgain()
    {
        var helm = new StubHelm();
        var (controller, exclusion) = Build(helm, Target("ais:555"));
        var settings = new ViewerSettings
        {
            IsReadOnly = true,
            OwnShipOverlayEnabled = true,
            OwnShipPositionSource = "FollowAisTarget",
            OwnShipFollowMmsi = 555u,
        };

        var coordinator = new PirateModeCoordinator(controller, settings, _ => { }, Clock);

        Assert.True(coordinator.RestoreFromSettings());
        Assert.True(controller.IsActive);
        Assert.Equal(555u, controller.FollowedMmsi);
        Assert.NotNull(controller.LastFixUtc);
        Assert.Equal("ais:555", exclusion.ExcludedId);
        Assert.Equal(0, helm.SetStateCalls); // own ship stays where it was restored
    }

    [Fact]
    public void RestoreFromSettings_WhenOwnShipOff_DoesNothing()
    {
        var (controller, _) = Build(Target("ais:555"));
        var settings = new ViewerSettings
        {
            IsReadOnly = true,
            OwnShipPositionSource = "FollowAisTarget",
            OwnShipFollowMmsi = 555u,
        };

        var coordinator = new PirateModeCoordinator(controller, settings, _ => { }, Clock);

        Assert.False(coordinator.RestoreFromSettings());
        Assert.False(controller.IsActive);
    }

    [Fact]
    public void RestoreFromSettings_WhenSimulated_DoesNothing()
    {
        var (controller, _) = Build(Target("ais:555"));
        var settings = new ViewerSettings { IsReadOnly = true, OwnShipOverlayEnabled = true, OwnShipPositionSource = "Simulated" };

        var coordinator = new PirateModeCoordinator(controller, settings, _ => { }, Clock);

        Assert.False(coordinator.RestoreFromSettings());
        Assert.False(controller.IsActive);
    }

    [Fact]
    public void Engage_Shadow_PersistsTheShadowSource_AndRaisesChanged()
    {
        var (controller, exclusion) = Build(Target("ais:123456789"));
        var settings = new ViewerSettings { IsReadOnly = true };
        var coordinator = new PirateModeCoordinator(controller, settings, _ => { }, Clock);
        var changes = 0;
        coordinator.Changed += (_, _) => changes++;

        coordinator.Engage(123456789u, HelmVesselMode.Shadow);

        Assert.Equal(OwnShipPositionSource.ShadowAisTarget.ToString(), settings.OwnShipPositionSource);
        Assert.Equal(HelmVesselMode.Shadow, coordinator.Status?.Mode);
        Assert.Equal("ais:123456789", exclusion.ExcludedId);
        Assert.True(changes > 0);

        changes = 0;
        coordinator.Release();
        Assert.Null(coordinator.Status);
        Assert.Null(exclusion.ExcludedId);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void RestoreFromSettings_Shadow_TakesTheVesselsLatestReport()
    {
        var helm = new StubHelm();
        var (controller, exclusion) = Build(helm, Target("ais:555"));
        var settings = new ViewerSettings
        {
            IsReadOnly = true,
            OwnShipOverlayEnabled = true,
            OwnShipPositionSource = "ShadowAisTarget",
            OwnShipFollowMmsi = 555u,
        };

        var coordinator = new PirateModeCoordinator(controller, settings, _ => { }, Clock);

        Assert.True(coordinator.RestoreFromSettings());
        Assert.Equal(HelmVesselMode.Shadow, controller.Mode);
        Assert.Equal("ais:555", exclusion.ExcludedId);
        Assert.Equal(1, helm.SetStateCalls); // a shadow sits on the vessel
    }
}
