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

## Main entry points

| Type | Purpose |
| --- | --- |
| `TargetTracker` | Thread-safe target tracker with `Ingest`, `IngestBatch`, `Sweep`, `GetSnapshot`, `ProjectAll`, and `GetHistory`. `SetSourcePriorities` ranks sources while it runs. |
| `TargetTrackerOptions` | Plausibility limits, source priorities, deduplication window, thinning thresholds, CTRV decay, and lifecycle timeouts. |
| `TargetObservation` | Inbound kinematic fix tagged with `TargetId` and `SourceId`. |
| `TrackedTargetSnapshot` | Immutable snapshot of fused kinematics, provenance, anomalies, and `History`. |
| `TargetKinematics` | Pure WGS-84 dead reckoning (`Project`, `SamplePredictedPath`) and historical interpolation. |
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

## See also

- [AIS vessel tracking](../../docs/ais-tracking.md): practical and conceptual
  guide to live AIS feeds, multi-source target tracking, dead reckoning and
  CPA/TCPA encounter analysis.
