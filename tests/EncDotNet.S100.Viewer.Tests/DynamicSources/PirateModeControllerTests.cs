using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources;

public sealed class PirateModeControllerTests
{
    private sealed record SetStateCall(double Lat, double Lon, double? Cog, double? SogMs, double? Heading);

    private sealed class RecordingHelm : IOwnShipHelm
    {
        public List<SetStateCall> States { get; } = new();

        public void SetState(double latitude, double longitude, double? courseOverGroundDeg = null, double? speedOverGroundMs = null, double? headingDeg = null)
            => States.Add(new SetStateCall(latitude, longitude, courseOverGroundDeg, speedOverGroundMs, headingDeg));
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

    private sealed class RecordingGeometryOverride : IOwnShipVesselGeometryOverride
    {
        public int SetCount { get; private set; }
        public int ClearCount { get; private set; }
        public DynamicVesselGeometry? Last { get; private set; }
        public bool LastWasNull { get; private set; }

        public void SetOverride(DynamicVesselGeometry? geometry)
        {
            SetCount++;
            Last = geometry;
            LastWasNull = geometry is null;
        }

        public void ClearOverride() => ClearCount++;
    }

    private static DynamicFeature Target(
        string id = "ais:123",
        double lat = 50.0, double lon = -1.0,
        double? cog = 90.0, double? heading = 88.0, double? sogKn = 10.0,
        DynamicVesselGeometry? geometry = null,
        DateTimeOffset? reported = null,
        string? name = null)
        => new()
        {
            Id = id,
            Kind = "vessel.ais.cargo",
            GeometryType = GeometryType.Point,
            Coordinates = new[] { new GeoPosition(lat, lon) },
            Motion = new DynamicMotion
            {
                CourseOverGround = cog is { } c ? Angle.FromDegrees(c) : null,
                Heading = heading is { } h ? Angle.FromDegrees(h) : null,
                SpeedOverGround = sogKn is { } s ? Speed.FromKnots(s) : null,
            },
            VesselGeometry = geometry,
            LastUpdated = reported ?? DateTimeOffset.UnixEpoch,
            Attributes = name is null ? new Dictionary<string, object?>() : new Dictionary<string, object?> { ["vesselName"] = name },
        };

    private static FakeDynamicFeatureSource Raw(params DynamicFeature[] features)
    {
        var raw = new FakeDynamicFeatureSource(
            "ais",
            new DynamicSourceMetadata { DisplayName = "AIS targets", RendererKey = "vessel.ais" });
        raw.SetFeatures(features);
        return raw;
    }

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch);

    private (PirateModeController Controller, RecordingHelm Helm, RecordingGeometryOverride Geom, ExcludingAisFeatureSource Exclusion)
        Build(FakeDynamicFeatureSource raw)
    {
        var exclusion = new ExcludingAisFeatureSource(raw);
        var helm = new RecordingHelm();
        var geom = new RecordingGeometryOverride();
        var controller = new PirateModeController(exclusion, helm, geom, _clock);
        return (controller, helm, geom, exclusion);
    }

    private static void Report(FakeDynamicFeatureSource raw, DynamicFeature feature)
    {
        raw.SetFeatures([feature]);
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = [feature.Id],
        });
    }

    [Fact]
    public void Removing_the_AIS_entry_stops_following_and_a_new_one_can_be_followed()
    {
        var raw = Raw(Target());
        var (controller, _, _, exclusion) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        controller.AttachAis(null);

        Assert.False(controller.IsActive);
        Assert.False(controller.HasAis);
        Assert.Null(exclusion.ExcludedId);

        var other = new ExcludingAisFeatureSource(Raw(Target()));
        controller.AttachAis(other);
        Assert.Equal(PirateFollowOutcome.AppliedFix, controller.Follow(123, HelmVesselMode.StartFrom));
        Assert.Equal("ais:123", other.ExcludedId);
    }

    [Fact]
    public void Follow_KnownTarget_AppliesFixAndExcludes()
    {
        var geometry = new DynamicVesselGeometry { LengthMetres = 200, BeamMetres = 30, BowOffsetMetres = 100, PortOffsetMetres = 15 };
        var raw = Raw(Target(sogKn: 10.0, geometry: geometry));
        var (controller, helm, geom, exclusion) = Build(raw);

        var outcome = controller.Follow(123, HelmVesselMode.StartFrom);

        Assert.Equal(PirateFollowOutcome.AppliedFix, outcome);
        Assert.True(controller.IsActive);
        Assert.Equal(123u, controller.FollowedMmsi);
        Assert.Equal("ais:123", exclusion.ExcludedId);

        var call = Assert.Single(helm.States);
        Assert.Equal(50.0, call.Lat);
        Assert.Equal(-1.0, call.Lon);
        Assert.Equal(90.0, call.Cog);
        // Heading is deliberately not adopted from AIS; the helm has no
        // gyro-heading control, so passing null lets the arrow mirror
        // course as the user steers.
        Assert.Null(call.Heading);
        Assert.NotNull(call.SogMs);
        Assert.Equal(10.0 * 0.514_444_444, call.SogMs!.Value, 4);

        Assert.Equal(1, geom.SetCount);
        Assert.Same(geometry, geom.Last);
        Assert.NotNull(controller.LastFixUtc);
    }

    [Fact]
    public void Follow_UnknownTarget_ArmsWaiting()
    {
        var raw = Raw(); // empty
        var (controller, helm, _, exclusion) = Build(raw);

        var outcome = controller.Follow(123, HelmVesselMode.StartFrom);

        Assert.Equal(PirateFollowOutcome.ArmedWaiting, outcome);
        Assert.True(controller.IsActive);
        Assert.Equal("ais:123", exclusion.ExcludedId);
        Assert.Empty(helm.States);
        Assert.Null(controller.LastFixUtc);
    }

    [Fact]
    public void Update_AfterAdoption_DoesNotApply()
    {
        // Adopt-and-detach: once the initial fix has landed, subsequent
        // AIS updates for the followed target must NOT be applied —
        // otherwise the user's helm commands would be silently overwritten
        // on the next AIS tick.
        var raw = Raw(Target(lat: 50.0, lon: -1.0));
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        raw.SetFeatures(new[] { Target(lat: 51.0, lon: -2.0) });
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = new[] { "ais:123" },
        });

        Assert.Single(helm.States);
        Assert.Equal(50.0, helm.States[0].Lat);
        Assert.Equal(-1.0, helm.States[0].Lon);
    }

    [Fact]
    public void Update_WhileArmedWaiting_AdoptsFirstReport()
    {
        // Armed-waiting: target was not yet in the AIS snapshot when
        // Follow ran, so the very next report for that target must
        // adopt. After that, further reports are ignored.
        var raw = Raw(); // empty
        var (controller, helm, geom, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        Assert.Empty(helm.States);
        Assert.Null(controller.LastFixUtc);

        raw.SetFeatures(new[] { Target(lat: 51.0, lon: -2.0) });
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = new[] { "ais:123" },
        });

        Assert.Single(helm.States);
        Assert.Equal(51.0, helm.States[0].Lat);
        Assert.NotNull(controller.LastFixUtc);
        Assert.Equal(1, geom.SetCount);

        // A second update must not push another fix.
        raw.SetFeatures(new[] { Target(lat: 52.0, lon: -3.0) });
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = new[] { "ais:123" },
        });

        Assert.Single(helm.States);
    }

    [Fact]
    public void Update_ForOtherTarget_Ignored()
    {
        var raw = Raw(Target(id: "ais:123"));
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        raw.SetFeatures(new[] { Target(id: "ais:123"), Target(id: "ais:999") });
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = new[] { "ais:999" },
        });

        Assert.Single(helm.States);
    }

    [Fact]
    public void Stop_ClearsExclusionAndGeometry_LeavesHelm()
    {
        var raw = Raw(Target(geometry: new DynamicVesselGeometry { LengthMetres = 100, BeamMetres = 20, BowOffsetMetres = 50, PortOffsetMetres = 10 }));
        var (controller, helm, geom, exclusion) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);
        var helmCallsBefore = helm.States.Count;

        controller.Stop();

        Assert.False(controller.IsActive);
        Assert.Null(controller.FollowedMmsi);
        Assert.Null(exclusion.ExcludedId);
        Assert.Equal(1, geom.ClearCount);
        // No teleport: the helm is not driven again on stop.
        Assert.Equal(helmCallsBefore, helm.States.Count);
    }

    [Fact]
    public void Stop_AfterStop_IsNoOp()
    {
        var raw = Raw(Target());
        var (controller, _, geom, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);
        controller.Stop();
        var clearsAfterFirstStop = geom.ClearCount;

        controller.Stop();

        Assert.Equal(clearsAfterFirstStop, geom.ClearCount);
    }

    [Fact]
    public void Retarget_SwitchesExclusionAndIgnoresOldTarget()
    {
        var raw = Raw(Target(id: "ais:123"), Target(id: "ais:456", lat: 10, lon: 20));
        var (controller, helm, _, exclusion) = Build(raw);

        controller.Follow(123, HelmVesselMode.StartFrom);
        controller.Follow(456, HelmVesselMode.StartFrom);

        Assert.Equal("ais:456", exclusion.ExcludedId);
        Assert.Equal(456u, controller.FollowedMmsi);
        var callsAfterRetarget = helm.States.Count;

        // An update for the old target must be ignored.
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = new[] { "ais:123" },
        });

        Assert.Equal(callsAfterRetarget, helm.States.Count);
    }

    [Fact]
    public void FollowedTargetRemoved_KeepsLastFix_NoNewHelmCall()
    {
        var raw = Raw(Target());
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);
        var callsBefore = helm.States.Count;

        // Target aged out / lost.
        raw.SetFeatures(Array.Empty<DynamicFeature>());
        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Removed,
            ChangedIds = new[] { "ais:123" },
        });

        Assert.True(controller.IsActive); // still armed
        Assert.Equal(callsBefore, helm.States.Count); // dead-reckoning continues
    }

    [Fact]
    public void TargetWithNoDimensions_OverridesWithNull()
    {
        var raw = Raw(Target(geometry: null));
        var (controller, _, geom, _) = Build(raw);

        controller.Follow(123, HelmVesselMode.StartFrom);

        Assert.Equal(1, geom.SetCount);
        Assert.True(geom.LastWasNull);
    }

    [Fact]
    public void Reset_AfterAdoption_DoesNotReApply()
    {
        // Adopt-and-detach: a Reset event after adoption is ignored
        // just like any other update.
        var raw = Raw(Target(lat: 50, lon: -1));
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        raw.SetFeatures(new[] { Target(lat: 60, lon: -3) });
        raw.RaiseChanged(new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Reset });

        Assert.Single(helm.States);
        Assert.Equal(50.0, helm.States[0].Lat);
    }

    [Fact]
    public void Reset_WhileArmedWaiting_AdoptsFix()
    {
        // Reset carries no ids but must still let armed-waiting adopt
        // if the target is now present in the new snapshot.
        var raw = Raw(); // empty
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        raw.SetFeatures(new[] { Target(lat: 60, lon: -3) });
        raw.RaiseChanged(new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Reset });

        Assert.Single(helm.States);
        Assert.Equal(60.0, helm.States[0].Lat);
    }

    [Fact]
    public void Dispose_StopsTrackingUpdates()
    {
        var raw = Raw(Target());
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);
        var callsBefore = helm.States.Count;

        controller.Dispose();

        raw.RaiseChanged(new DynamicFeaturesChanged
        {
            Kind = DynamicSourceChangeKind.Updated,
            ChangedIds = new[] { "ais:123" },
        });

        Assert.Equal(callsBefore, helm.States.Count);
    }

    // ── Shadow (own-ship UX design P7) ─────────────────────────────

    [Fact]
    public void Shadow_follows_each_report_but_not_a_repeat_of_the_last()
    {
        var raw = Raw(Target(lat: 50.0, name: "NORTHERN PETREL"));
        var (controller, helm, _, _) = Build(raw);

        Assert.Equal(PirateFollowOutcome.AppliedFix, controller.Follow(123, HelmVesselMode.Shadow));
        Assert.Equal(HelmVesselMode.Shadow, controller.Status?.Mode);
        Assert.Equal("NORTHERN PETREL", controller.Status?.Name);

        _clock.Advance(TimeSpan.FromSeconds(10));
        Report(raw, Target(lat: 50.01, cog: 95.0, reported: DateTimeOffset.UnixEpoch.AddSeconds(10)));
        _clock.Advance(TimeSpan.FromSeconds(10));
        Report(raw, Target(lat: 50.02, cog: 100.0, reported: DateTimeOffset.UnixEpoch.AddSeconds(20)));

        Assert.Equal([50.0, 50.01, 50.02], helm.States.Select(c => c.Lat));
        Assert.Equal(100.0, helm.States[^1].Cog);
        Assert.Equal(_clock.GetUtcNow(), controller.Status?.LastReportUtc);

        // The same report again (a source re-publishing) doesn't pull own
        // ship back to it while it dead-reckons.
        Report(raw, Target(lat: 50.02, cog: 100.0, reported: DateTimeOffset.UnixEpoch.AddSeconds(20)));
        Assert.Equal(3, helm.States.Count);
    }

    [Fact]
    public void Start_from_ignores_later_reports_but_shadow_does_not()
    {
        var raw = Raw(Target(lat: 50.0));
        var (controller, helm, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        Report(raw, Target(lat: 51.0, reported: DateTimeOffset.UnixEpoch.AddSeconds(10)));
        Assert.Single(helm.States);

        // Switching to Shadow takes the latest report at once.
        controller.Follow(123, HelmVesselMode.Shadow);
        Assert.Equal(51.0, helm.States[^1].Lat);
    }

    [Fact]
    public void A_moving_shadowed_vessel_is_lost_after_a_minute_of_silence_and_recovers_when_it_reports()
    {
        var raw = Raw(Target(sogKn: 10.0));
        var (controller, helm, _, exclusion) = Build(raw);
        controller.Follow(123, HelmVesselMode.Shadow);
        var changes = 0;
        controller.StatusChanged += (_, _) => changes++;

        _clock.Advance(TimeSpan.FromSeconds(55));
        Assert.False(controller.Status?.IsLost);
        Assert.Equal(0, changes);

        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(controller.Status?.IsLost);
        Assert.Equal(TimeSpan.FromSeconds(65), controller.Status?.LostFor);
        Assert.True(changes > 0); // the lost check said so without a report
        Assert.Equal("ais:123", exclusion.ExcludedId); // still hidden while lost

        // While lost nothing moves own ship but its own dead-reckoning,
        // even when the vessel ages out of the source.
        raw.SetFeatures([]);
        raw.RaiseChanged(new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Removed, ChangedIds = ["ais:123"] });
        Assert.Single(helm.States);
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(TimeSpan.FromSeconds(185), controller.Status?.LostFor);

        Report(raw, Target(lat: 50.5, reported: DateTimeOffset.UnixEpoch.AddMinutes(3)));

        Assert.False(controller.Status?.IsLost);
        Assert.Equal(50.5, helm.States[^1].Lat);
    }

    [Fact]
    public void A_slow_shadowed_vessel_is_given_six_minutes_before_it_is_lost()
    {
        var raw = Raw(Target(sogKn: 0.5));
        var (controller, _, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.Shadow);

        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(controller.Status?.IsLost);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(controller.Status?.IsLost);
    }

    [Theory]
    [InlineData(null, 6.0)]
    [InlineData(0.0, 6.0)]
    [InlineData(1.0, 6.0)]
    [InlineData(1.1, 1.0)]
    [InlineData(10.0, 1.0)]
    public void LostAfter_depends_on_how_often_AIS_reports_at_that_speed(double? sogMs, double minutes)
        => Assert.Equal(TimeSpan.FromMinutes(minutes), PirateModeController.LostAfter(sogMs));

    [Fact]
    public void A_shadow_still_waiting_for_its_vessel_is_not_lost()
    {
        var raw = Raw();
        var (controller, helm, _, _) = Build(raw);

        Assert.Equal(PirateFollowOutcome.ArmedWaiting, controller.Follow(123, HelmVesselMode.Shadow));
        _clock.Advance(TimeSpan.FromMinutes(10));

        Assert.True(controller.Status?.IsWaiting);
        Assert.False(controller.Status?.IsLost);

        Report(raw, Target(lat: 52.0));
        Assert.Equal(52.0, Assert.Single(helm.States).Lat);
        Assert.False(controller.Status?.IsWaiting);
    }

    [Fact]
    public void Starting_from_a_vessel_is_never_lost()
    {
        var raw = Raw(Target());
        var (controller, _, _, _) = Build(raw);
        controller.Follow(123, HelmVesselMode.StartFrom);

        _clock.Advance(TimeSpan.FromHours(1));

        Assert.False(controller.Status?.IsLost);
    }

    [Fact]
    public void The_shadowed_vessel_stays_out_of_the_overlay_and_shows_again_on_release()
    {
        var raw = Raw(Target(), Target(id: "ais:456", lat: 10.0));
        var (controller, helm, geom, exclusion) = Build(raw);
        controller.Follow(123, HelmVesselMode.Shadow);

        Assert.Equal(["ais:456"], exclusion.CurrentFeatures.Select(f => f.Id));
        raw.SetFeatures([Target(lat: 50.1, reported: DateTimeOffset.UnixEpoch.AddSeconds(5)), Target(id: "ais:456", lat: 10.0)]);
        raw.RaiseChanged(new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Updated, ChangedIds = ["ais:123"] });
        Assert.Equal(["ais:456"], exclusion.CurrentFeatures.Select(f => f.Id));
        Assert.Equal(50.1, helm.States[^1].Lat);

        var changes = 0;
        controller.StatusChanged += (_, _) => changes++;
        controller.Stop();

        Assert.Null(controller.Status);
        Assert.Equal(1, changes);
        Assert.Equal(["ais:123", "ais:456"], exclusion.CurrentFeatures.Select(f => f.Id).Order());
        Assert.Equal(1, geom.ClearCount);

        // Own ship stays where the last report put it: no new correction,
        // and later reports no longer move it.
        var calls = helm.States.Count;
        Report(raw, Target(lat: 51.0, reported: DateTimeOffset.UnixEpoch.AddSeconds(10)));
        Assert.Equal(calls, helm.States.Count);
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Reattaching_a_shadow_after_a_restart_waits_for_the_vessel_and_then_follows_it()
    {
        var raw = Raw();
        var (controller, helm, _, exclusion) = Build(raw);

        controller.Reattach(123, HelmVesselMode.Shadow, _clock.GetUtcNow());

        Assert.True(controller.Status?.IsWaiting);
        Assert.Equal("ais:123", exclusion.ExcludedId);
        Report(raw, Target(lat: 49.0));
        Report(raw, Target(lat: 49.1, reported: DateTimeOffset.UnixEpoch.AddSeconds(10)));
        Assert.Equal([49.0, 49.1], helm.States.Select(c => c.Lat));
    }

    [Fact]
    public void Attaching_AIS_while_shadowing_takes_the_vessels_latest_report()
    {
        var (controller, helm, _, _) = Build(Raw());
        controller.AttachAis(null);
        controller.Reattach(123, HelmVesselMode.Shadow, _clock.GetUtcNow());

        controller.AttachAis(new ExcludingAisFeatureSource(Raw(Target(lat: 48.0))));

        Assert.Equal(48.0, Assert.Single(helm.States).Lat);
    }
}
