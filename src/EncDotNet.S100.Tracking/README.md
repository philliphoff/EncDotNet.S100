# EncDotNet.S100.Tracking

`EncDotNet.S100.Tracking` provides source-agnostic maritime target tracking:
plausibility gating, multi-source deduplication and priority fusion,
online-thinned gap-segmented past-track history, WGS-84 dead reckoning
(constant velocity and damped constant turn rate), adaptive target lifecycle
states, and cross-tracking / encounter analysis (CPA/TCPA, BCR/TBCR, projected
path crossings, COLREGs classification, planned-route encounters, and alert
hysteresis). It depends only on
[`EncDotNet.S100.Core`](../EncDotNet.S100.Core/README.md) and has no UI or
transport dependencies.

## Install

```bash
dotnet add package EncDotNet.S100.Tracking
```

## Example: fuse observations, dead-reckon, and evaluate crossings

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;

var tracker = new TargetTracker(new TargetTrackerOptions
{
    SourcePriorities = new Dictionary<string, int>
    {
        ["vhf-local"] = 100,
        ["aisstream"] = 50,
    },
});

var t0 = DateTimeOffset.UtcNow;
tracker.Ingest(new TargetObservation
{
    Id = TargetId.ForMmsi(366999111),
    SourceId = "vhf-local",
    Timestamp = t0,
    Position = new GeoPosition(47.60, -122.40),
    CourseOverGround = Angle.FromDegrees(0),
    SpeedOverGround = Speed.FromKnots(12),
});

var ownShip = new EncounterParticipant
{
    Id = TargetId.OwnShip,
    Position = new GeoPosition(47.62, -122.42),
    CourseOverGround = Angle.FromDegrees(90),
    SpeedOverGround = Speed.FromKnots(10),
};

var projected = tracker.ProjectAll(t0);
var participants = projected.Select(p => EncounterParticipant.FromProjected(p));
var encounters = EncounterAnalyzer.EvaluateAgainstReference(ownShip, participants, t0);
```

## Example: watch an area of water

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;

GeoPosition[] Box(double s, double w, double n, double e) =>
    [new(s, w), new(n, w), new(n, e), new(s, e), new(s, w)];

var port = new WatchArea("port", "Port", Box(50.0, 0.0, 50.1, 0.2))
{
    Limits = WatchLimits.Harbour,
    Sectors =
    [
        new WatchSector("inner", "Inner harbour", Box(50.0, 0.0, 50.1, 0.1)),
        new WatchSector("outer", "Outer harbour", Box(50.0, 0.1, 50.1, 0.2)),
    ],
};

var mine = WatchSectorSelection.None.With(new WatchSectorKey("port", "inner"), ticked: true);
var vessel = new GeoPosition(50.05, 0.15);
var sector = port.SectorAt(vessel);          // "outer"
var counts = mine.IsOperators(port, vessel); // false: a colleague's sector
```

## Example: close approaches between vessels in a watch area

`AreaEncounterMonitor` evaluates all pairs of moving vessels and keeps a pair
when its predicted closest approach falls inside a watch area. Call `Update`
once a second with every vessel the watch sees. Continuing from the area above:

```csharp
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;

var now = DateTimeOffset.UtcNow;
var monitor = new AreaEncounterMonitor(new WatchAreaSet([port]));

WatchVessel Vessel(string id, double lat, double lon, double course, int shipType) => new()
{
    Participant = new EncounterParticipant
    {
        Id = new TargetId(id),
        Position = new GeoPosition(lat, lon),
        CourseOverGround = Angle.FromDegrees(course),
        SpeedOverGround = Speed.FromKnots(10),
    },
    ShipType = shipType, // AIS ship type; 31, 32, 50, 52 and 53 are service craft
};

var encounters = monitor.Update(now,
[
    Vessel("ais:235000001", 50.05, 0.07, 90, 70),
    Vessel("ais:235000002", 50.05, 0.13, 270, 80),
]);

foreach (var e in encounters)
{
    // e.Pair, e.Area, e.Sector, e.Assessment.Cpa / Tcpa, e.State, e.Quiet
}

monitor.IgnorePair(encounters[0].Pair, now, TimeSpan.FromMinutes(30));
```

- **Overlapping areas.** A pair is listed once, in the area with the tightest
  limits at its closest-approach position, and in that area's sector there.
- **Alerts.** Each pair has one alert state, with the same 5-second dwell to
  alert and to clear as `EncounterAlertTracker`. `TargetPair` is the key, the
  same whichever way round the two vessels are given.
- **Stationary vessels** (`WatchVessel.IsStationary`) take part only with
  `AreaEncounterOptions.IncludeStationary`.
- **Quiet pairs** never alert. A pair is quiet when exactly one of the two is
  a service craft (`AreaEncounterOptions.QuietServicePairs`, on by default),
  or when the operator ignored it with `IgnorePair`: until either vessel
  leaves the area, or until the time given passes.

At 300 moving vessels within 15 NM of each other (all 44,850 pairs), one
`Update` takes about 155 ms on an Apple M-series laptop; see the
`area-encounters` PerfRunner scenario.

Watch areas made from chart features (VTS areas, ship reporting services,
anchorages) come from `ChartWatchFeatureSource` in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#shore-watch-features).

## Example: reporting lines and the traffic log

A watch area's reporting lines make report items when a vessel that must
report crosses one in a direction its traffic flow allows. The monitor also
logs area entries and exits; the log is kept in memory only.

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

// A calling-in point charted as a point: a line across its orientation,
// half a nautical mile each side. Inbound traffic heads north.
var alpha = new ReportingLine(ReportingLine.FromPoint("alpha", "Alpha", new(50.0, 0.0), Angle.FromDegrees(0)))
{
    TrafficFlow = TrafficFlow.Inbound,
    Rule = new ReportingRule(Length.FromMetres(50), [80, 81, 82, 83, 84]),
    OverdueAfter = TimeSpan.FromMinutes(5),
};
GeoPosition[] box = [new(49.9, -0.1), new(50.1, -0.1), new(50.1, 0.1), new(49.9, 0.1), new(49.9, -0.1)];
var approach = new WatchArea("approach", "Approach", box)
{
    ReportingLines = [alpha],
};

var monitor = new ReportingMonitor(new WatchAreaSet([approach]));
var tanker = new ReportingVessel(TargetId.ForMmsi(235000001)) { Length = Length.FromMetres(180), ShipType = 80 };
var t0 = DateTimeOffset.UtcNow;
monitor.Observe(tanker, new GeoPosition(49.99, 0.0), t0);
monitor.Observe(tanker, new GeoPosition(50.01, 0.0), t0.AddMinutes(2));

monitor.Update(t0.AddMinutes(7));                    // the item is now Overdue
var item = monitor.Items[0];
monitor.Answer(item.Id, ReportAnswer.Reported, t0.AddMinutes(8));
File.WriteAllText("traffic-log.csv", monitor.Log.ToCsv());
```

`ChartWatchFeature.ToReportingLines()` in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#shore-watch-features)
makes these lines from charted calling-in points, with their rule seeded from
`categoryOfVessel` and `categoryOfCargo`.

## Example: anchor watch

`AnchorWatch` keeps where each vessel in a watch area anchored, and says when
it drags or lies where it shouldn't. Call `Update` with the vessels' latest
reports, about once a second.

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

GeoPosition[] box = [new(49.9, -0.1), new(50.1, -0.1), new(50.1, 0.1), new(49.9, 0.1), new(49.9, -0.1)];
var watch = new AnchorWatch(new WatchAreaSet([new WatchArea("approach", "Approach", box)]));
var vessel = new ReportingVessel(TargetId.ForMmsi(235000001)) { Length = Length.FromMetres(150) };
var t0 = DateTimeOffset.UtcNow;

AnchorWatchVessel At(double longitude, DateTimeOffset time) =>
    new(vessel, new GeoPosition(50.0, longitude), time) { ReportsAtAnchor = true };

watch.Update(t0, [At(0.0, t0)]);                                         // anchored here
watch.Update(t0.AddMinutes(3), [At(0.01, t0.AddMinutes(3))]);            // outside its circle
var anchored = watch.Update(t0.AddMinutes(4), [At(0.01, t0.AddMinutes(4))])[0];
Console.WriteLine($"{anchored.IsDragging}, {anchored.OutsideBy?.TotalNauticalMiles:0.00} NM out");
```

- **Anchored** vessels report At anchor, or stay under 0.5 kn for 5 minutes
  away from a berth. `AnchorWatchOptions` has these limits.
- **Swing circle.** The vessel's length plus 0.1 NM around its anchor
  position. `SetSwingRadius` changes it and `MoveAnchorToVessel` moves it.
- **Dragging** is outside the circle for a minute; being back inside for a
  minute ends it.
- **Charted areas.** Set `Grounds` for `Anchorage`, `IsOutsideAnchorage` and
  `Fairway`, and to leave out vessels at a berth.
  `ChartWatchFeatureSource.GetAnchorGrounds` in
  [`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md#shore-watch-features)
  reads them from charts.

## Example: monitor a fleet and voyage

`FleetMonitor` resolves IMO-primary fleet rosters against `TargetTracker`,
`VoyageMonitor` evaluates route adherence with Schmitt-trigger hysteresis, and
`FleetAlertMonitor` turns transitions into deduplicated alerts:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

var imo = ImoNumber.Parse("9074729");
var key = VesselKey.ForImo(imo);
var t0 = DateTimeOffset.UtcNow;

var tracker = new TargetTracker();
var fleetMonitor = new FleetMonitor(new InMemoryVesselLastKnownStore());
fleetMonitor.AddOrUpdateFleet(new FleetDefinition
{
    Id = "feeder",
    Name = "Coastal Feeder",
    Vessels = [new VesselProfile { Key = key, Imo = imo, Name = "MV AURORA", Draft = Depth.FromMetres(8.5) }],
});

fleetMonitor.IngestStaticMetadata(new VesselStaticMetadata { Mmsi = 366999111, Imo = imo, ObservedAt = t0 });
tracker.SetPinnedTargets(fleetMonitor.GetPinnedTargetIds());
tracker.Ingest(new TargetObservation
{
    Id = TargetId.ForMmsi(366999111),
    SourceId = "vhf",
    Timestamp = t0,
    Position = new GeoPosition(47.62, -122.36),
    CourseOverGround = Angle.FromDegrees(335),
    SpeedOverGround = Speed.FromKnots(12),
});

var voyageMonitor = new VoyageMonitor();
voyageMonitor.SetAssignment(new VoyageAssignment(
    key,
    "sea-ptw",
    [new VoyageLeg(new EncounterRouteLeg { Start = new(47.60, -122.34), End = new(47.82, -122.50) }, Speed.FromKnots(12))],
    routeName: "Seattle to Point No Point",
    boundTargetId: TargetId.ForMmsi(366999111),
    departure: t0));

var alertMonitor = new FleetAlertMonitor();
var fleets = fleetMonitor.Evaluate(tracker, t0);
var voyages = voyageMonitor.Evaluate(tracker, t0);
var alerts = alertMonitor.Evaluate(t0, fleets, voyages);
```

## Main entry points

| Type | Purpose |
| --- | --- |
| `TargetTracker` | Thread-safe target tracker with `Ingest`, `IngestBatch`, `Sweep`, `GetSnapshot`, `ProjectAll`, `GetHistory`, and `SetPinnedTargets` (pinned targets transition to `TargetLifecycleState.Silent` instead of expiring and keep `PinnedHistoryRetention` history). `SetSourcePriorities` ranks sources while it runs. |
| `TargetTrackerOptions` | Plausibility limits, source priorities, deduplication window, thinning thresholds, CTRV decay, lifecycle timeouts, and `PinnedHistoryRetention`. |
| `TargetObservation` | Inbound kinematic fix tagged with `TargetId` and `SourceId`. |
| `TrackedTargetSnapshot` | Immutable snapshot of fused kinematics, provenance, anomalies, and `History`. |
| `TargetKinematics` | Pure WGS-84 dead reckoning (`Project`, `SamplePredictedPath`) and historical interpolation. Holds `TargetLifecycleState.Silent` targets at their last-known position. |
| `TrackSegment` / `TrackSample` | Gap-segmented, online-thinned past-track history. |
| `EncounterAnalyzer` | Pairwise, reference-vs-all, spatial-grid all-pairs, and route-vs-targets CPA/TCPA, BCR/TBCR, ray crossing, and COLREGs analysis. |
| `RouteProgress` / `EncounterRouteLeg` | Where a vessel is on the route it follows, by position and course, for `EncounterAnalyzer.EvaluateAgainstRoute`, which predicts whom it meets on the rest of it. |
| `EncounterThresholds` | The limits of a dangerous encounter: the default, `Harbour` and `Coastal` sets, or `ForLimits` for a distance and time. |
| `EncounterAlertTracker` | Schmitt-trigger hysteresis and debounce tracker over encounter assessments. |
| `Watch.WatchArea` | A shore watch's area of water: polygon with holes (or several), `Sectors`, `Limits` and, for an area made from a chart feature, its `Source`. `Contains`, `SectorAt` and `Locate` answer where a position is. |
| `Watch.WatchSector` | A part of a watch area one operator covers. Sectors that share an edge never both claim a position on it. |
| `Watch.WatchLimits` | An area's close-approach limits: the `Harbour`, `Standard` and `Coastal` presets or `Custom` thresholds. |
| `Watch.WatchSectorSelection` | The operator's ticked sectors ("My sectors") and the rule that, with no sector of an area ticked, the whole area is theirs. |
| `Watch.WatchAreaSet` | The watch's areas, with `Locate`, `Contains` and `IsOperators` across all of them. |
| `Watch.AreaEncounterMonitor` | Close approaches between pairs of vessels in watch areas: all pairs, the closest-approach-inside test, the tightest limits where areas overlap, quiet and ignored pairs, and one alert state per pair. |
| `Watch.WatchVessel` / `Watch.AreaEncounterOptions` | A vessel as the monitor sees it (kinematics, stationary, AIS ship type), and the monitor's settings. |
| `Watch.AreaEncounter` | One pair's close approach: `Pair`, `Location` (area and sector), `Assessment`, alert `State` and `Quiet` reason. |
| `TargetPair` | An unordered pair of target ids, the key of an encounter between two vessels. |
| `Watch.TrafficFlow` | The `trafficFlow` of a reporting point (inbound, outbound, one way, two way). |
| `Watch.ReportingLine` | A line vessels report on: a curve, or `FromPoint` across a calling-in point's orientation (half a nautical mile each side by default, `IsFromPoint` for a dashed line). `Directions` and `TrafficFlow` decide which crossings report; `Rule`, `OverdueAfter`, `CommunicationChannels` and `CallSign` go with it. `Midpoint` is where its symbol goes. `Cross` finds a track step's crossing. |
| `Watch.ReportingRule` | Who must report: `All`, or a `MinimumLength` plus included AIS `ShipTypes` (ITU-R M.1371-5 Table 53). An unknown length or type counts. |
| `Watch.ReportingMonitor` | Finds crossings and area entries and exits from consecutive vessel positions (`Observe`), keeps `ReportItem`s that go Due → Overdue (`Update`) → Reported or Not required (`Answer`), and raises `ItemsChanged`. |
| `Watch.ReportItem` | A report the operator expects: vessel, area, line, crossing time and place, course, `State` and `DueBy`. |
| `Watch.TrafficLog` | The session's crossings, area entries and exits and answers, in memory only, with `WriteCsv` / `ToCsv`. |
| `Watch.AnchorWatch` | The vessels at anchor in watch areas: their anchor position and swing circle, whether they drag, and the anchorage or fairway they're in. `Update` returns them as `AnchoredVessel`s. |
| `Watch.AnchorWatchVessel` / `Watch.AnchorWatchOptions` | A vessel as the anchor watch sees it (last report, speed, whether it reports At anchor or fast), and the watch's limits. |
| `Watch.AnchorGrounds` | The charted `Anchorages`, `Fairways` (`AnchorGround`) and `Berths` (`AnchorBerth`) an anchor watch compares positions with. |
| `Fleet.ImoNumber` / `Fleet.VesselKey` | Validated 7-digit IMO number (IMO check-digit rule) and durable vessel key preferring IMO with provisional MMSI fallback. |
| `Fleet.VesselProfile` / `Fleet.FleetDefinition` | Managed vessel particulars (draft, air draft, UKC, weather limits, metadata) and named fleet rosters, serializable via `FleetManifestJson` and `FleetCsv`. |
| `Fleet.FleetMonitor` / `Fleet.IVesselLastKnownStore` | Reconciles fleet rosters against `TargetTracker` snapshots and static metadata: IMO ↔ MMSI auto-binding and reflag re-binding, AIS vs. profile draft discrepancies, `Live`/`Stale`/`Silent`/`Unheard` presence, and last-known persistence. |
| `Voyage.VoyageAssignment` / `Voyage.VoyageMonitor` | Binds a vessel to a sequence of `VoyageLeg`s and evaluates live adherence (`BeforeStart`, `OnTrack`, `OffTrack`, `Diverted`, `Arrived`, `SignalLost`) with Schmitt-trigger hysteresis, signed cross-track, live ETA, and schedule variance. |
| `Fleet.FleetAlertMonitor` / `Fleet.FleetAlertOptions` | Evaluates fleet presence, voyage adherence, chart-neutral `FleetVoyageRiskInput` deltas, and MMSI rebinds into deduplicated `FleetAlert` snapshots with startup silence suppression, escalation, acknowledge, mute, and dismiss. |

## See also

- [AIS vessel tracking](../../docs/ais-tracking.md): practical and conceptual
  guide to live AIS feeds, multi-source target tracking, dead reckoning and
  CPA/TCPA encounter analysis.
- [Fleet and voyage monitoring](../../docs/fleet-monitoring.md): IMO-primary
  fleet rosters, MMSI auto-binding and reflagging, voyage adherence, underway
  passage risks, proactive alerts, and external fleet sync add-ins.
