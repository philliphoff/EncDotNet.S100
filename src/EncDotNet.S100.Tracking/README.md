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

## See also

- [AIS vessel tracking](../../docs/ais-tracking.md): practical and conceptual
  guide to live AIS feeds, multi-source target tracking, dead reckoning and
  CPA/TCPA encounter analysis.
