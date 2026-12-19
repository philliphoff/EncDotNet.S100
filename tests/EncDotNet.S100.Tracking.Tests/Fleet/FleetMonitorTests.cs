using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Tests.Fleet;

public sealed class FleetMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly ImoNumber ImoAlpha = new(9074729);
    private static readonly ImoNumber ImoBravo = new(9321483);
    private static readonly ImoNumber ImoCharlie = new(9454436);

    [Fact]
    public void Imo_only_vessel_auto_binds_when_static_metadata_arrives()
    {
        var monitor = new FleetMonitor();
        var vessel = new VesselProfile
        {
            Key = VesselKey.ForImo(ImoAlpha),
            Imo = ImoAlpha,
            Name = "MV Alpha",
        };
        monitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "fleet-1",
            Name = "North Sea",
            Vessels = [vessel],
        });

        var changes = new List<VesselBindingChangedEventArgs>();
        monitor.VesselBindingChanged += (_, e) => changes.Add(e);

        var tracker = new TargetTracker();
        var before = monitor.EvaluateFleet("fleet-1", tracker, T0);
        Assert.NotNull(before);
        var beforeMember = Assert.Single(before.Members);
        Assert.Equal(VesselBindingStatus.Unbound, beforeMember.BindingStatus);
        Assert.Null(beforeMember.BoundMmsi);
        Assert.Equal(FleetVesselPresence.Unheard, beforeMember.Presence);
        Assert.Empty(monitor.GetPinnedTargetIds());

        // AIS Type 5 arrives with matching IMO and MMSI 244111222.
        monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 244111222,
            Imo = ImoAlpha,
            Name = "MV ALPHA",
            CallSign = "PBAA",
            ObservedAt = T0 + TimeSpan.FromSeconds(10),
        });

        var bindingEvent = Assert.Single(changes);
        Assert.Equal(VesselKey.ForImo(ImoAlpha), bindingEvent.VesselKey);
        Assert.Null(bindingEvent.PreviousMmsi);
        Assert.Equal(244111222u, bindingEvent.NewMmsi);
        Assert.Equal(T0 + TimeSpan.FromSeconds(10), bindingEvent.OccurredAt);
        Assert.False(bindingEvent.IsReflag);

        var pinned = monitor.GetPinnedTargetIds();
        Assert.Single(pinned);
        Assert.Contains(TargetId.ForMmsi(244111222), pinned);

        // Position report arrives for the auto-bound MMSI.
        var pos = new GeoPosition(52.0, 4.0);
        tracker.Ingest(MakeObs(244111222, T0 + TimeSpan.FromSeconds(15), pos, sogKnots: 12));

        var after = monitor.EvaluateFleet("fleet-1", tracker, T0 + TimeSpan.FromSeconds(20));
        Assert.NotNull(after);
        var afterMember = Assert.Single(after.Members);
        Assert.Equal(VesselBindingStatus.Bound, afterMember.BindingStatus);
        Assert.Equal(244111222u, afterMember.BoundMmsi);
        Assert.Equal(FleetVesselPresence.Live, afterMember.Presence);
        Assert.Equal(bindingEvent, afterMember.LastBindingChange);
        Assert.NotNull(afterMember.TrackedTarget);
        Assert.Equal(pos, afterMember.TrackedTarget.LastPosition);
    }

    [Fact]
    public void Reflagged_vessel_rebinds_mmsi_and_raises_reflag_event()
    {
        var monitor = new FleetMonitor();
        var vessel = new VesselProfile
        {
            Key = VesselKey.ForImo(ImoAlpha),
            Imo = ImoAlpha,
            BoundMmsi = 244111222,
            Name = "MV Alpha",
        };
        monitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "fleet-1",
            Name = "North Sea",
            Vessels = [vessel],
        });

        Assert.Contains(TargetId.ForMmsi(244111222), monitor.GetPinnedTargetIds());

        var changes = new List<VesselBindingChangedEventArgs>();
        monitor.VesselBindingChanged += (_, e) => changes.Add(e);

        // Same IMO appears under a new flag / MMSI 257999888.
        monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 257999888,
            Imo = ImoAlpha,
            ObservedAt = T0 + TimeSpan.FromMinutes(5),
        });

        var reflagEvent = Assert.Single(changes);
        Assert.Equal(VesselKey.ForImo(ImoAlpha), reflagEvent.VesselKey);
        Assert.Equal(244111222u, reflagEvent.PreviousMmsi);
        Assert.Equal(257999888u, reflagEvent.NewMmsi);
        Assert.True(reflagEvent.IsReflag);

        var pinned = monitor.GetPinnedTargetIds();
        Assert.Single(pinned);
        Assert.DoesNotContain(TargetId.ForMmsi(244111222), pinned);
        Assert.Contains(TargetId.ForMmsi(257999888), pinned);

        var tracker = new TargetTracker();
        tracker.Ingest(MakeObs(257999888, T0 + TimeSpan.FromMinutes(6), new GeoPosition(53.0, 4.5), sogKnots: 11));

        var snapshot = monitor.EvaluateFleet("fleet-1", tracker, T0 + TimeSpan.FromMinutes(6));
        Assert.NotNull(snapshot);
        var member = Assert.Single(snapshot.Members);
        Assert.Equal(VesselBindingStatus.Rebound, member.BindingStatus);
        Assert.Equal(257999888u, member.BoundMmsi);
        Assert.Equal(FleetVesselPresence.Live, member.Presence);
        Assert.Equal(reflagEvent, member.LastBindingChange);

        // Out-of-order static report from the old MMSI does not revert the rebind.
        monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 244111222,
            Imo = ImoAlpha,
            ObservedAt = T0 + TimeSpan.FromMinutes(1),
        });
        Assert.Single(changes);
        Assert.Contains(TargetId.ForMmsi(257999888), monitor.GetPinnedTargetIds());
    }

    [Fact]
    public void Draft_discrepancy_checks_signed_difference_against_tolerance()
    {
        var monitor = new FleetMonitor(draftDiscrepancyTolerance: Depth.FromMetres(0.5));
        monitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "drafts",
            Name = "Draft Fleet",
            Vessels =
            [
                new VesselProfile
                {
                    Key = VesselKey.ForImo(ImoAlpha),
                    Imo = ImoAlpha,
                    BoundMmsi = 366000001,
                    Draft = Depth.FromMetres(10.0),
                },
                new VesselProfile
                {
                    Key = VesselKey.ForImo(ImoBravo),
                    Imo = ImoBravo,
                    BoundMmsi = 366000002,
                    Draft = Depth.FromMetres(10.0),
                },
                new VesselProfile
                {
                    Key = VesselKey.ForImo(ImoCharlie),
                    Imo = ImoCharlie,
                    BoundMmsi = 366000003,
                    Draft = Depth.FromMetres(10.0),
                },
            ],
        });

        // Deeper than profile by +0.8 m -> discrepancy flagged.
        monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 366000001,
            Imo = ImoAlpha,
            Draught = Depth.FromMetres(10.8),
            ObservedAt = T0,
        });

        // Shallower than profile by -0.6 m -> discrepancy flagged with negative sign.
        monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 366000002,
            Imo = ImoBravo,
            Draught = Depth.FromMetres(9.4),
            ObservedAt = T0,
        });

        // Within tolerance (+0.2 m) -> no discrepancy flag, signed delta still available.
        monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 366000003,
            Imo = ImoCharlie,
            Draught = Depth.FromMetres(10.2),
            ObservedAt = T0,
        });

        var tracker = new TargetTracker();
        var snapshot = monitor.EvaluateFleet("drafts", tracker, T0);
        Assert.NotNull(snapshot);

        var deeper = snapshot.Members[0];
        Assert.True(deeper.HasDraftDiscrepancy);
        Assert.NotNull(deeper.DraftDiscrepancy);
        Assert.Equal(0.8, deeper.DraftDiscrepancy.Value.TotalMetres, precision: 6);
        Assert.Equal(Depth.FromMetres(10.8), deeper.ReportedDraught);

        var shallower = snapshot.Members[1];
        Assert.True(shallower.HasDraftDiscrepancy);
        Assert.NotNull(shallower.DraftDiscrepancy);
        Assert.Equal(-0.6, shallower.DraftDiscrepancy.Value.TotalMetres, precision: 6);

        var withinTolerance = snapshot.Members[2];
        Assert.False(withinTolerance.HasDraftDiscrepancy);
        Assert.NotNull(withinTolerance.DraftDiscrepancy);
        Assert.Equal(0.2, withinTolerance.DraftDiscrepancy.Value.TotalMetres, precision: 6);
    }

    [Fact]
    public void Evaluate_maps_live_stale_silent_and_unheard_presence_and_counts()
    {
        var store = new InMemoryVesselLastKnownStore();
        var monitor = new FleetMonitor(store);

        var mmsiLive = 366100001u;
        var mmsiSleeping = 366100002u;
        var mmsiStale = 366100003u;
        var mmsiSilent = 366100004u;
        var mmsiUnheard = 366100005u;

        monitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "ops",
            Name = "Operations",
            Vessels =
            [
                new VesselProfile { Key = VesselKey.ForMmsi(mmsiLive), BoundMmsi = mmsiLive, Name = "Live" },
                new VesselProfile { Key = VesselKey.ForMmsi(mmsiSleeping), BoundMmsi = mmsiSleeping, Name = "Sleeping" },
                new VesselProfile { Key = VesselKey.ForMmsi(mmsiStale), BoundMmsi = mmsiStale, Name = "Stale" },
                new VesselProfile { Key = VesselKey.ForMmsi(mmsiSilent), BoundMmsi = mmsiSilent, Name = "Silent" },
                new VesselProfile { Key = VesselKey.ForMmsi(mmsiUnheard), BoundMmsi = mmsiUnheard, Name = "Unheard" },
            ],
        });

        var tracker = new TargetTracker();
        tracker.SetPinnedTargets(monitor.GetPinnedTargetIds());

        var evalTime = T0 + TimeSpan.FromMinutes(10);

        // Live: active moving report 10s ago.
        tracker.Ingest(MakeObs(mmsiLive, evalTime - TimeSpan.FromSeconds(10), new GeoPosition(47.60, -122.40), sogKnots: 12));

        // Sleeping: stationary report 4m ago (StationarySleepingAfter = 3m, StationaryLostAfter = 6m).
        tracker.Ingest(MakeObs(mmsiSleeping, evalTime - TimeSpan.FromMinutes(4), new GeoPosition(47.61, -122.41), sogKnots: 0.0, stationary: true));

        // Stale: moving report 90s ago (MovingCoastingAfter = 45s, MovingLostAfter = 3m).
        tracker.Ingest(MakeObs(mmsiStale, evalTime - TimeSpan.FromSeconds(90), new GeoPosition(47.62, -122.42), sogKnots: 10));

        // Silent: moving report 10m ago (past MovingLostAfter + ExpireAfterLost = 5m, retained because pinned).
        tracker.Ingest(MakeObs(mmsiSilent, T0, new GeoPosition(47.63, -122.43), sogKnots: 10));

        tracker.Sweep(evalTime);

        var snapshots = monitor.Evaluate(tracker, evalTime);
        var snapshot = Assert.Single(snapshots);

        Assert.Equal(2, snapshot.LiveCount);
        Assert.Equal(1, snapshot.StaleCount);
        Assert.Equal(1, snapshot.SilentCount);
        Assert.Equal(1, snapshot.UnheardCount);

        Assert.Equal(FleetVesselPresence.Live, snapshot.Members[0].Presence);
        Assert.Equal(FleetVesselPresence.Live, snapshot.Members[1].Presence);
        Assert.Equal(FleetVesselPresence.Stale, snapshot.Members[2].Presence);
        Assert.Equal(FleetVesselPresence.Silent, snapshot.Members[3].Presence);
        Assert.Equal(FleetVesselPresence.Unheard, snapshot.Members[4].Presence);

        Assert.Equal(TimeSpan.FromMinutes(10), snapshot.Members[3].SilenceDuration);
        Assert.Null(snapshot.Members[4].LastSeenAt);
        Assert.Null(snapshot.Members[4].SilenceDuration);
        Assert.Equal(4, store.Count);
    }

    [Fact]
    public void Last_known_store_persists_position_as_silent_across_tracker_resets()
    {
        var store = new InMemoryVesselLastKnownStore();
        var monitor = new FleetMonitor(store);
        var key = VesselKey.ForImo(ImoAlpha);
        var pos = new GeoPosition(47.65, -122.35);

        monitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "tugs",
            Name = "Harbour Tugs",
            Vessels =
            [
                new VesselProfile
                {
                    Key = key,
                    Imo = ImoAlpha,
                    BoundMmsi = 366555666,
                    Name = "Tug One",
                },
            ],
        });

        // Session 1: live observation gets recorded in the last-known store.
        var tracker1 = new TargetTracker();
        tracker1.Ingest(MakeObs(366555666, T0, pos, cog: 125, sogKnots: 8.5));
        var snap1 = monitor.EvaluateFleet("tugs", tracker1, T0 + TimeSpan.FromSeconds(5));
        Assert.NotNull(snap1);
        Assert.Equal(FleetVesselPresence.Live, snap1.Members[0].Presence);
        Assert.True(store.TryGet(key, out var stored));
        Assert.NotNull(stored);
        Assert.Equal(pos, stored.Position);

        // Session 2 (simulated restart with an empty tracker): falls back to store as Silent.
        var tracker2 = new TargetTracker();
        var restartTime = T0 + TimeSpan.FromHours(3);
        var snap2 = monitor.EvaluateFleet("tugs", tracker2, restartTime);
        Assert.NotNull(snap2);
        var member2 = Assert.Single(snap2.Members);

        Assert.Equal(FleetVesselPresence.Silent, member2.Presence);
        Assert.Null(member2.TrackedTarget);
        Assert.NotNull(member2.LastKnown);
        Assert.Equal(pos, member2.LastKnown.Position);
        Assert.Equal(T0, member2.LastSeenAt);
        Assert.Equal(TimeSpan.FromHours(3), member2.SilenceDuration);
        Assert.Equal(1, snap2.SilentCount);

        // Fresh report arrives in tracker2 -> transitions back to Live and updates store.
        var newPos = new GeoPosition(47.70, -122.30);
        tracker2.Ingest(MakeObs(366555666, restartTime + TimeSpan.FromSeconds(5), newPos, cog: 45, sogKnots: 9.0));
        var snap3 = monitor.EvaluateFleet("tugs", tracker2, restartTime + TimeSpan.FromSeconds(10));
        Assert.NotNull(snap3);
        Assert.Equal(FleetVesselPresence.Live, snap3.Members[0].Presence);
        Assert.True(store.TryGet(key, out var updated));
        Assert.NotNull(updated);
        Assert.Equal(newPos, updated.Position);
    }

    [Fact]
    public void Remove_fleet_clears_fleet_and_pinned_targets()
    {
        var monitor = new FleetMonitor();
        monitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "f1",
            Name = "Fleet One",
            Vessels = [new VesselProfile { Key = VesselKey.ForMmsi(366111111), BoundMmsi = 366111111 }],
        });

        Assert.NotNull(monitor.GetFleet("f1"));
        Assert.Single(monitor.GetFleets());
        Assert.Single(monitor.GetPinnedTargetIds());

        Assert.True(monitor.RemoveFleet("f1"));
        Assert.False(monitor.RemoveFleet("f1"));
        Assert.Null(monitor.GetFleet("f1"));
        Assert.Empty(monitor.GetFleets());
        Assert.Empty(monitor.GetPinnedTargetIds());
    }

    [Fact]
    public void Vessel_profile_with_bound_mmsi_preserves_fields_and_updates_target_id()
    {
        var original = new VesselProfile
        {
            Key = VesselKey.ForImo(ImoAlpha),
            Imo = ImoAlpha,
            Name = "MV Alpha",
            Draft = Depth.FromMetres(7.5),
            Metadata = new Dictionary<string, string> { ["flag"] = "NL" },
        };

        Assert.Null(original.BoundTargetId);

        var bound = original.WithBoundMmsi(244111222);
        Assert.Equal(244111222u, bound.BoundMmsi);
        Assert.Equal(TargetId.ForMmsi(244111222), bound.BoundTargetId);
        Assert.Equal(original.Key, bound.Key);
        Assert.Equal(original.Draft, bound.Draft);
        Assert.Equal("NL", bound.Metadata["flag"]);

        var unbound = bound.WithBoundMmsi(null);
        Assert.Null(unbound.BoundMmsi);
        Assert.Null(unbound.BoundTargetId);

        Assert.Throws<ArgumentOutOfRangeException>(() => original.WithBoundMmsi(0));
    }

    [Fact]
    public void In_memory_last_known_store_supports_set_get_remove_and_clear()
    {
        var store = new InMemoryVesselLastKnownStore();
        var key = VesselKey.ForImo(ImoAlpha);
        var state = new VesselLastKnownState
        {
            Key = key,
            BoundMmsi = 244111222,
            Position = new GeoPosition(52.0, 4.0),
            ObservedAt = T0,
            SourceId = "ais",
        };

        Assert.Equal(0, store.Count);
        Assert.Empty(store.GetAll());
        Assert.False(store.TryGet(key, out _));

        store.Set(state);
        Assert.Equal(1, store.Count);
        Assert.Single(store.GetAll());
        Assert.True(store.TryGet(key, out var fetched));
        Assert.Equal(state, fetched);

        Assert.True(store.Remove(key));
        Assert.False(store.Remove(key));
        Assert.Equal(0, store.Count);

        store.Set(state);
        store.Clear();
        Assert.Equal(0, store.Count);
        Assert.Empty(store.GetAll());
    }

    private static TargetObservation MakeObs(
        uint mmsi,
        DateTimeOffset timestamp,
        GeoPosition position,
        double? cog = null,
        double? sogKnots = null,
        bool stationary = false) =>
        new()
        {
            Id = TargetId.ForMmsi(mmsi),
            SourceId = "ais-feed",
            Timestamp = timestamp,
            Position = position,
            CourseOverGround = cog is { } c ? Angle.FromDegrees(c) : null,
            SpeedOverGround = sogKnots is { } s ? Speed.FromKnots(s) : null,
            IsStationaryStatus = stationary,
        };
}
