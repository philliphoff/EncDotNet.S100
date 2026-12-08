# EncDotNet.S100.Tracking

`EncDotNet.S100.Tracking` provides source-agnostic maritime target tracking:
plausibility gating, multi-source deduplication and priority fusion,
online-thinned gap-segmented past-track history, WGS-84 dead reckoning
(constant velocity and damped constant turn rate), and adaptive target
lifecycle states. It depends only on
[`EncDotNet.S100.Core`](../EncDotNet.S100.Core/README.md) and has no UI or
transport dependencies.

## Install

```bash
dotnet add package EncDotNet.S100.Tracking
```

## Example: fuse observations, read history, and dead-reckon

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

// Dead-reckon 5 minutes ahead on WGS-84.
var projected = tracker.ProjectAll(t0 + TimeSpan.FromMinutes(5));

// Advance lifecycle states (Active -> Coasting/Sleeping -> Lost -> Expired).
tracker.Sweep(t0 + TimeSpan.FromMinutes(2));
```

## Main entry points

| Type | Purpose |
| --- | --- |
| `TargetTracker` | Thread-safe target tracker with `Ingest`, `IngestBatch`, `Sweep`, `GetSnapshot`, `ProjectAll`, and `GetHistory`. |
| `TargetTrackerOptions` | Plausibility limits, source priorities, deduplication window, thinning thresholds, CTRV decay, and lifecycle timeouts. |
| `TargetObservation` | Inbound kinematic fix tagged with `TargetId` and `SourceId`. |
| `TrackedTargetSnapshot` | Immutable snapshot of fused kinematics, provenance, anomalies, and `History`. |
| `TargetKinematics` | Pure WGS-84 dead reckoning (`Project`, `SamplePredictedPath`) and historical interpolation. |
| `TrackSegment` / `TrackSample` | Gap-segmented, online-thinned past-track history. |
