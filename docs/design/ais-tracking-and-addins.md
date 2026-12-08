# Target Tracking, Aggregated AIS, and Out-of-Proc gRPC Add-ins

This design note documents the architecture introduced across epics #1992
(`EncDotNet.S100.Tracking`) and #1997 (Aggregated AIS & out-of-proc gRPC
add-ins).

## 1. Goals

1. **General target tracking (`EncDotNet.S100.Tracking`):** Source-agnostic,
   UI-free kinematic tracking handling sparse/noisy observations, multi-source
   priority fusion, online-thinned gap-segmented past-track history, WGS-84
   dead reckoning (CV and damped CTRV), adaptive lifecycle states, and
   cross-tracking / encounter analysis (CPA/TCPA, BCR/TBCR, projected path
   crossings, COLREGs Rules 13–15, planned-route encounters, and alert
   hysteresis).
2. **Single aggregated AIS map layer:** Replace single-provider AIS coupling
   with one unified AIS layer (`AggregatedAisFeatureSource`) that fuses `0..N`
   prioritized `IAisMessageSource` providers (built-in `aisstream.io`, built-in
   local NMEA 0183 `!AIVDM`/`!AIVDO`, and out-of-proc/remote gRPC add-ins).
3. **General out-of-proc gRPC add-in framework:** Language-agnostic,
   crash-isolated plugin runtime over Unix Domain Sockets (local child
   processes) and HTTP/2 TLS (remote services), designed to start with AIS
   (`ais.provider.v1`) and expand cleanly to additional capabilities (weather,
   radar, buoys, pick contributors, custom overlays).

## 2. Layered Data Flow

```text
  Built-in: aisstream.io ───────────────┐
  Built-in: NMEA !AIVDM / !AIVDO ───────┼──► AggregatedAisFeatureSource
  Local Add-in (gRPC over UDS) ─────────┤       │  TargetTracker (fusion, history, DR)
  Remote Provider (gRPC over HTTP/2) ───┘       │  EncounterAnalyzer + EncounterAlertTracker
                                                ▼
                                  ITimeDependentDynamicSource
                                                │
                                                ▼
                        ExcludingAisFeatureSource (pirate mode)
                                                │
                                                ▼
                     DynamicSourceProcessor → VesselPortrayal
                     (past tracks, CTRV curves, coasting, CPA)
```

## 3. Target Tracking Library (`EncDotNet.S100.Tracking`)

- **Plausibility gating & sparse fixes:** Rejects out-of-range coordinates and
  Null Island `(0, 0)`, flags implausible teleportation jumps with N-fix
  re-lock (`JumpRelockCount`) in a fresh track segment, backfills out-of-order
  timestamps into history without regressing latest state, and derives EMA-smoothed
  COG/SOG when omitted (suppressing stationary GPS jitter).
- **Online adaptive history thinning:** Keeps vertices when course delta,
  cross-track deviation, or periodic tick interval triggers, splitting into a
  new `TrackSegment` across reporting gaps (`HistoryGapThreshold`) or relocks.
- **WGS-84 dead reckoning:** Evaluates historical timestamps by geodesic
  interpolation and future timestamps via constant velocity (CV) or
  exponentially damped constant turn rate & velocity (CTRV) on `Wgs84Geodesy`,
  with growing uncertainty radius during coasting.
- **Cross-tracking (`EncounterAnalyzer` & `EncounterAlertTracker`):** Fast
  local ENU tangent-plane CPA/TCPA, CTRV golden-section refinement for turning
  vessels, signed Bow Crossing Range/Time (BCR/TBCR), geometric track-ray
  intersection, COLREGs classification, spatial-grid broad-phase filtering,
  multi-leg route encounter checks, and Schmitt-trigger alert hysteresis.

## 4. Out-of-Proc gRPC Add-in Protocol

### Core Service (`encdotnet.s100.addins.v1.AddinHost`)
Every add-in implements `GetManifest`, `ValidateConfig`, `CheckHealth`, and
`Shutdown`. `AddinManifest.options` returns declarative `OptionFieldSchema`
descriptors that map 1:1 to `SourceOptionField`, giving out-of-proc add-ins
native SoundCharts settings forms and `ISecretStore` secret handling without
compiled .NET options types.

### Capability Services
- **`ais.provider.v1` (`AisProvider`):** Bi-directional `Stream` accepting
  `Subscribe` (with host-resolved config and initial area/MMSI filters), live
  `UpdateArea` (several `areas`, with the box around them in `area` for an
  add-in that reads only one), and `Heartbeat`, streaming batched `AisPositionReportProto`,
  `AisStaticVoyageDataProto`, `AisTargetLostProto`, and `AisStreamStatusProto`.
- Future capabilities (e.g., `dynamic_features.v1`, `weather.grid.v1`,
  `pick.contributor.v1`) add new `.proto` services while reusing discovery,
  transport, supervision, logging, health checks, and settings UI.

### Local Child-Process Handshake & Supervision
1. Drop-in manifests live at `<addinsDir>/<name>/addin.json`.
2. `OutOfProcAddinHost` passes `--uds <socketPath>` and `S100_ADDIN_UDS_PATH`.
3. The add-in binds HTTP/2 gRPC to the UDS socket and prints `READY` on stdout.
4. Stderr is piped to `ILogger`; closing stdin signals parent exit for
   cross-platform orphan prevention.
5. Crashed child processes restart with exponential backoff up to a circuit
   breaker limit (`MaxConsecutiveRestarts`).

### SoundCharts Viewer Integration
- `AisProviderRegistry` holds external AIS providers and hot-plugs them into
  the currently loaded `AggregatedAisFeatureSource` so all AIS feeds share one
  unified map layer, vessel list, and pirate-mode exclusion wrapper.
- `AisAddinLoader` discovers local `ais.provider.v1` add-ins from
  `ViewerDataPaths.AddinsDirectory` plus `AisOverlaySettings.AddinDirectories`,
  connects any `AisOverlaySettings.RemoteGrpcEndpoints`, resolves secrets via
  `ISecretStore`, and shuts down all supervised child processes cleanly on
  `ShutdownRequested`.
