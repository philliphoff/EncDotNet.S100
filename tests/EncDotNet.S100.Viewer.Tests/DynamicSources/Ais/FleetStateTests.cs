using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Sources;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>
/// <see cref="FleetState"/> and <see cref="FleetWatchTargetsExtension"/>: CRUD,
/// persistence and last-known restoration across restarts, IMO auto-binding and
/// reflagging, draught discrepancy, composite tag+fleet marks, and JSON/CSV exchange.
/// </summary>
public sealed class FleetStateTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly ImoNumber ImoOne = new(9074729);
    private static readonly ImoNumber ImoTwo = new(9305582);

    [Fact]
    public void Fleet_crud_and_vessel_management_persist_and_notify()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fleets-crud-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new ViewerSettings { SettingsFilePath = path };
            var service = new ViewerSettingsService(settings);
            using var state = new FleetState(service, new FakeTimeProvider(Start), lastKnownSaveDelayMs: 0);
            var changes = 0;
            state.Changed += (_, _) => changes++;

            var fleet = state.CreateFleet("Pacific Tankers", "PAC", VesselMarkColour.Blue);
            Assert.Equal("Pacific Tankers", fleet.Name);
            Assert.Equal("PAC", FleetState.ShortLabelOf(fleet));
            Assert.Equal(VesselMarkColour.Blue, FleetState.ColourOf(fleet));

            state.AddOrUpdateVessel(fleet.Id, new VesselProfile
            {
                Key = VesselKey.ForImo(ImoOne),
                Imo = ImoOne,
                BoundMmsi = 366100100,
                Name = "MV AURORA",
                Draft = Depth.FromMetres(11.2),
                AirDraft = Length.FromMetres(42.0),
                RequiredUkc = Depth.FromMetres(1.5),
                MaxWindSpeed = Speed.FromKnots(35),
                MaxWaveHeight = Length.FromMetres(4.0),
                Notes = "Double hull",
            });

            var updated = state.UpdateFleet(fleet.Id, "Pacific Fleet", "PF", VesselMarkColour.Violet);
            Assert.Equal("Pacific Fleet", updated.Name);
            Assert.Equal("PF", FleetState.ShortLabelOf(updated));
            Assert.Equal(VesselMarkColour.Violet, FleetState.ColourOf(updated));
            Assert.True(changes >= 3);

            // Reload from disk into a brand-new FleetState instance.
            var reloadedSettings = ViewerSettings.Load(path);
            using var reloaded = new FleetState(reloadedSettings, new FakeTimeProvider(Start));
            var reloadedFleet = Assert.Single(reloaded.Fleets);
            Assert.Equal("Pacific Fleet", reloadedFleet.Name);
            Assert.Equal("PF", reloadedFleet.ShortLabel);
            Assert.Equal(VesselMarkColour.Violet, FleetState.ColourOf(reloadedFleet));
            var reloadedVessel = Assert.Single(reloadedFleet.Vessels);
            Assert.Equal(ImoOne, reloadedVessel.Imo);
            Assert.Equal(366100100u, reloadedVessel.BoundMmsi);
            Assert.Equal(11.2, reloadedVessel.Draft!.Value.TotalMetres, 2);
            Assert.Equal(42.0, reloadedVessel.AirDraft!.Value.TotalMetres, 2);
            Assert.Equal(1.5, reloadedVessel.RequiredUkc!.Value.TotalMetres, 2);
            Assert.Equal(35.0, reloadedVessel.MaxWindSpeed!.Value.TotalKnots, 1);
            Assert.Equal(4.0, reloadedVessel.MaxWaveHeight!.Value.TotalMetres, 2);
            Assert.Equal("Double hull", reloadedVessel.Notes);

            Assert.True(reloaded.RemoveVessel(reloadedFleet.Id, VesselKey.ForImo(ImoOne)));
            Assert.Empty(reloaded.Monitor.GetFleet(reloadedFleet.Id)!.Vessels);
            Assert.True(reloaded.DeleteFleet(reloadedFleet.Id));
            Assert.Empty(reloaded.Fleets);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Last_known_fixes_persist_and_restore_as_silent_across_restarts()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fleets-lk-{Guid.NewGuid():N}.json");
        try
        {
            var clock = new FakeTimeProvider(Start);
            var settings = new ViewerSettings { SettingsFilePath = path };
            using (var state = new FleetState(settings, clock, lastKnownSaveDelayMs: 5000))
            {
                var fleet = state.CreateFleet("North Sea", "NS", VesselMarkColour.Teal);
                state.AddOrUpdateVessel(fleet.Id, new VesselProfile
                {
                    Key = VesselKey.ForImo(ImoOne),
                    Imo = ImoOne,
                    BoundMmsi = 211000111,
                    Name = "NORDIC WAVE",
                });

                var tracker = new TargetTracker(TargetTrackerOptions.Default, clock);
                tracker.Ingest(new TargetObservation
                {
                    Id = TargetId.ForMmsi(211000111),
                    SourceId = "local",
                    Timestamp = Start,
                    Position = new GeoPosition(57.50, 4.25),
                    CourseOverGround = Angle.FromDegrees(185),
                    SpeedOverGround = Speed.FromKnots(11.5),
                });

                state.SyncLastKnown(tracker, Start);
                state.Flush();
            }

            // Restart into a fresh FleetState with no tracker observations: vessel restores as Silent.
            var loaded = ViewerSettings.Load(path);
            var later = Start.AddHours(2);
            using var restored = new FleetState(loaded, new FakeTimeProvider(later));
            var snapshot = Assert.Single(restored.GetSnapshots(tracker: null, later));
            var member = Assert.Single(snapshot.Members);
            Assert.Equal(FleetVesselPresence.Silent, member.Presence);
            Assert.NotNull(member.LastKnown);
            Assert.Equal(57.50, member.LastKnown.Position.Latitude, 4);
            Assert.Equal(4.25, member.LastKnown.Position.Longitude, 4);
            Assert.Equal(TimeSpan.FromHours(2), member.SilenceDuration);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Static_ingestion_auto_binds_imo_detects_reflag_and_flags_draft_discrepancy()
    {
        var clock = new FakeTimeProvider(Start);
        using var state = new FleetState(new ViewerSettings { IsReadOnly = true }, clock, lastKnownSaveDelayMs: 0);
        var fleet = state.CreateFleet("Tankers", "TNK", VesselMarkColour.Blue);
        state.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoOne),
            Imo = ImoOne,
            Name = "PACIFIC STAR",
            Draft = Depth.FromMetres(11.2),
        });

        var bindingEvents = new List<VesselBindingChangedEventArgs>();
        state.VesselBindingChanged += (_, e) => bindingEvents.Add(e);

        // Initial IMO auto-bind + draught discrepancy (10.4 m vs 11.2 m profile = 0.8 m delta >= 0.5 m).
        state.IngestStaticFromFeatures([AisFeature(211000111u, ImoOne.Value, "PACIFIC STAR", draught: 10.4, Start)]);

        var firstBind = Assert.Single(bindingEvents);
        Assert.False(firstBind.IsReflag);
        Assert.Null(firstBind.PreviousMmsi);
        Assert.Equal(211000111u, firstBind.NewMmsi);
        Assert.Contains(211000111u, state.GetAllBoundMmsis());

        var snap1 = Assert.Single(state.GetSnapshots(tracker: null, Start)).Members[0];
        Assert.Equal(VesselBindingStatus.Bound, snap1.BindingStatus);
        Assert.True(snap1.HasDraftDiscrepancy);
        Assert.Equal(10.4, snap1.ReportedDraught!.Value.TotalMetres, 2);

        // Reflag: same IMO arrives under a new MMSI.
        var reflagTime = Start.AddMinutes(30);
        state.IngestStaticFromFeatures([AisFeature(636019876u, ImoOne.Value, "PACIFIC STAR", draught: 11.1, reflagTime)]);

        Assert.Equal(2, bindingEvents.Count);
        Assert.True(bindingEvents[1].IsReflag);
        Assert.Equal(211000111u, bindingEvents[1].PreviousMmsi);
        Assert.Equal(636019876u, bindingEvents[1].NewMmsi);

        var snap2 = Assert.Single(state.GetSnapshots(tracker: null, reflagTime)).Members[0];
        Assert.Equal(VesselBindingStatus.Rebound, snap2.BindingStatus);
        Assert.Equal(636019876u, snap2.BoundMmsi);
        Assert.NotNull(snap2.LastBindingChange);
        Assert.True(snap2.LastBindingChange.IsReflag);
        Assert.False(snap2.HasDraftDiscrepancy);
    }

    [Fact]
    public void Composite_mark_gives_operational_tag_ring_colour_precedence_and_appends_fleet_short_label()
    {
        var clock = new FakeTimeProvider(Start);
        var tagSettings = new ViewerSettings { IsReadOnly = true };
        var tags = new VesselTagState(tagSettings, clock, TimeZoneInfo.Utc);
        tags.SetVessel(366100100, [VesselTagSnapshot.Watch], [], null, VesselTagExpiry.Never);

        using var fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, clock, lastKnownSaveDelayMs: 0);
        var fleet = fleets.CreateFleet("Pacific Tankers", "PAC", VesselMarkColour.Blue);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366100100),
            BoundMmsi = 366100100,
            Name = "TAGGED FLEET VESSEL",
        });
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366200200),
            BoundMmsi = 366200200,
            Name = "UNTAGGED FLEET VESSEL",
        });

        var marks = FleetState.CreateCompositeMarkProvider(tags.Current, fleets, clock);

        // Vessel with Watch (Violet) + Fleet PAC (Blue) => Watch ring colour wins, label combines both.
        var taggedMark = marks(AisFeature(366100100u, imo: null, "TAGGED FLEET VESSEL", draught: null, Start));
        Assert.Equal(new VesselMark(VesselMarkColour.Violet, "Watch · PAC"), taggedMark);

        // Fleet vessel with no operational tags => Fleet colour + short label.
        var fleetOnlyMark = marks(AisFeature(366200200u, imo: null, "UNTAGGED FLEET VESSEL", draught: null, Start));
        Assert.Equal(new VesselMark(VesselMarkColour.Blue, "PAC"), fleetOnlyMark);

        // Non-fleet, non-tagged vessel => no mark.
        Assert.Null(marks(AisFeature(366300300u, imo: null, "OTHER", draught: null, Start)));
    }

    [Fact]
    public void Json_and_csv_import_and_export_round_trip()
    {
        var clock = new FakeTimeProvider(Start);
        using var state = new FleetState(new ViewerSettings { IsReadOnly = true }, clock, lastKnownSaveDelayMs: 0);
        var fleet = state.CreateFleet("Atlantic Cargo", "ATL", VesselMarkColour.Olive);
        state.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoOne),
            Imo = ImoOne,
            BoundMmsi = 311000001,
            Name = "ATLANTIC ONE",
            Draft = Depth.FromMetres(9.5),
            MaxWindSpeed = Speed.FromKnots(40),
        });
        state.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoTwo),
            Imo = ImoTwo,
            Name = "ATLANTIC TWO",
        });

        var json = state.ExportJson(fleet.Id);
        var csv = state.ExportCsv(fleet.Id);

        using var importedFromJson = new FleetState(new ViewerSettings { IsReadOnly = true }, clock, lastKnownSaveDelayMs: 0);
        var jsonFleets = importedFromJson.ImportJson(json);
        var jsonFleet = Assert.Single(jsonFleets);
        Assert.Equal("Atlantic Cargo", jsonFleet.Name);
        Assert.Equal(2, jsonFleet.Vessels.Count);

        using var importedFromCsv = new FleetState(new ViewerSettings { IsReadOnly = true }, clock, lastKnownSaveDelayMs: 0);
        var csvFleet = importedFromCsv.ImportCsv(csv, "Imported CSV");
        Assert.Equal("Imported CSV", csvFleet.Name);
        Assert.Equal(2, csvFleet.Vessels.Count);
        Assert.Equal(9.5, csvFleet.Vessels[0].Draft!.Value.TotalMetres, 2);
        Assert.Equal(40.0, csvFleet.Vessels[0].MaxWindSpeed!.Value.TotalKnots, 1);
    }

    [Fact]
    public void Watch_targets_extension_tracks_bound_mmsis_and_raises_targets_changed()
    {
        var clock = new FakeTimeProvider(Start);
        using var state = new FleetState(new ViewerSettings { IsReadOnly = true }, clock, lastKnownSaveDelayMs: 0);
        var extension = new FleetWatchTargetsExtension(state);
        using var processor = new Datasets.Pipelines.DynamicSources.DynamicSourceProcessor(
            new ExcludingAisFeatureSource(new AggregatedAisFeatureSource("ais", timeProvider: clock, deferSubscription: true)),
            VesselPortrayal.Ais,
            new Core.SpecRef(Core.SpecName.Ais, default),
            ownsSource: true,
            timeProvider: clock);
        var entry = new Viewer.ViewModels.DatasetEntry("AIS", "S-100");

        using var attachment = extension.Attach(entry, processor);
        var watchTargets = Assert.IsAssignableFrom<ISourceWatchTargets>(attachment);
        Assert.Empty(watchTargets.Mmsis);

        var targetChanges = 0;
        watchTargets.TargetsChanged += (_, _) => targetChanges++;

        var fleet = state.CreateFleet("Coastal", "CST", VesselMarkColour.Sky);
        Assert.Equal(0, targetChanges); // empty fleet doesn't change MMSI set

        state.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoOne),
            Imo = ImoOne,
            BoundMmsi = 366555111,
            Name = "COASTAL ONE",
        });

        Assert.Equal(1, targetChanges);
        Assert.Equal([366555111u], watchTargets.Mmsis.ToArray());
    }

    private static DynamicFeature AisFeature(
        uint mmsi,
        int? imo,
        string name,
        double? draught,
        DateTimeOffset observedAt)
    {
        var attrs = new Dictionary<string, object?>
        {
            [AisTargetAttributes.Mmsi] = mmsi,
            ["vesselName"] = name,
        };
        if (imo is { } imoVal)
            attrs["imoNumber"] = (uint)imoVal;
        if (draught is { } d)
            attrs[AisTargetAttributes.DraughtMetres] = d;
        return new DynamicFeature
        {
            Id = AisDynamicFeatureSource.FeatureIdForMmsi(mmsi),
            Kind = "vessel.ais.tanker",
            GeometryType = GeometryType.Point,
            Coordinates = [new GeoPosition(47.61, -122.34)],
            Attributes = attrs,
            LastUpdated = observedAt,
        };
    }
}
