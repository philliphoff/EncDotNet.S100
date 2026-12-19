# EncDotNet.S100.DynamicSources.Sonar

Real-time forward-looking sonar (FLS) dynamic coverage and feature source for
`EncDotNet.S100`. Georeferences vessel-frame sonar pings against own-ship pose
and transducer lever-arm offsets, reconciles instantaneous waterline depths
against S-104/predicted water levels without silently mixing datums, maintains
a tiled rolling bathymetry grid (`LiveBathymetryGrid`), publishes the active
ahead-of-bow sonar sector and protruding hazard detections, and ships a
deterministic own-ship simulator.

> Not for navigation.

## Key types

- `ForwardSonarSource` — implements both `IDynamicCoverageSource` (accumulated
  tiled bathymetry swath in EPSG:3857) and `IDynamicFeatureSource` (active
  ahead-of-bow sector polygon `Kind = "sonar.fan"` and protruding/shoal hazard
  markers `Kind = "sonar.hazard"`).
- `SonarVesselPose`, `SonarTransducerOffsets`, `SonarBeamReturn`, `SonarPing` —
  vessel pose, CCRP-relative transducer lever-arm offsets (with
  `SonarTransducerOffsets.FromHull` over `DynamicVesselGeometry`), polar/Cartesian
  beam returns, and ping payloads.
- `SonarVerticalReductionMode` — chooses between:
  - `InstantaneousWaterline` (default): depths remain observed depth below the
    waterline (`depthBelowTransducer + transducerDepthBelowWaterline - heave`).
  - `ReduceToChartDatum`: subtracts `h` from an `IWaterLevelField` when
    `VerticalDatumCheck` confirms datum compatibility, combining uncertainties
    in quadrature; marks cells `DynamicCoverageVerticalReferenceKind.Unreduced`
    whenever no compatible water level covers the vessel.
- `ForwardSonarSimulator` & `SimulatedSonarHazard` — deterministic ping
  generator driven by own-ship poses, an optional `IChartedDepthSource`
  (S-102/S-101), an optional `IWaterLevelField`, and injectable uncharted
  shoals or in-water obstacles.

## Quick start

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Quantities;

using var sonar = new ForwardSonarSource(new ForwardSonarSourceOptions
{
    TransducerOffsets = new SonarTransducerOffsets
    {
        ForwardMetres = 12.0,
        DepthBelowWaterlineMetres = 2.5,
    },
    HazardDepthThresholdMetres = 5.0,
});

var simulator = new ForwardSonarSimulator(
    depthSource: chartedDepthSource,
    waterLevelFieldProvider: () => waterLevelField,
    transducerOffsets: sonar.Options.TransducerOffsets);

var pose = new SonarVesselPose(
    new GeoPosition(47.6062, -122.3450),
    Angle.FromDegrees(0),
    DateTimeOffset.UtcNow);

simulator.EmitPing(sonar, pose);
```
