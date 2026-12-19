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

## Connect a sonar

`SonarIngestPipeline` reads a sonar in the background, gives each ping the
vessel's pose at the time it was measured, and passes it to the source:

```csharp
using EncDotNet.S100.DynamicSources.Sonar.Transport;

// Keep adding to this from the GNSS, compass and motion sensor.
var poses = new SonarPoseHistory();
poses.AddPosition(fixTimeUtc, position, speedOverGround);
poses.AddHeading(headingTimeUtc, trueHeading);

var pipeline = new SonarIngestPipeline(
    new UdpSonarTransport(port: 50100, TimeProvider.System),
    new SonarPingFrame(),
    poses,
    ping => sonar.IngestPing(ping),
    TimeProvider.System);

await pipeline.RunAsync(cancellationToken); // until cancelled
```

| Type | Purpose |
| --- | --- |
| `ISonarPingTransport` | Where messages come from: `UdpSonarTransport`, `StreamSonarTransport` (`ForTcp`, or any stream, such as a serial port's) and `SonarCaptureTransport` (a capture file). |
| `ISonarPacketDecoder` | What they mean: `SonarPingFrame` or `NmeaDepthDecoder`. Write your own for a vendor's protocol. |
| `ISonarStreamFramer` | Cuts a byte stream into messages: `SonarPingFrame` or `LineSonarFramer`. |
| `SonarPoseHistory` | Position, heading and attitude, each at its own rate, interpolated to a ping's time. |
| `SonarIngestPipeline` | Runs the feed. `Status` has the connection state and the counts of pings delivered, dropped, rejected and without a pose. |
| `SonarCaptureWriter`, `CapturingSonarTransport` | Write the raw messages and the vessel's motion to a file. |

- A live input that fails is opened again, after 1 s at first and up to 30 s.
- When the consumer falls behind, the oldest messages are dropped.
- A ping whose pose isn't known is discarded, not placed at the latest fix.
  If nothing appears on the chart, check `Status.PingsWithoutPose`: either the
  position or heading is missing, or the sonar's clock and the pose's differ.
  `SonarIngestOptions.TimeOffset` corrects a known difference.

### Supported protocols

- **`SonarPingFrame`**: this library's own open message for a swath ping.
  Vendor protocols differ and most are licensed, so a small bridge program
  that uses the vendor's SDK sends these instead.
- **NMEA 0183 `DPT` and `DBT`** (`NmeaDepthDecoder`): an ordinary echo
  sounder. It records the depth under the vessel and sees nothing ahead. Use
  `LineSonarFramer` for a stream.

No vendor's sonar protocol is decoded directly, and none of this has been
tested with sonar hardware. [Sonar transports and
ingest](../../docs/design/sonar-transports.md) has the message layouts and
the reasons.

### Capture and replay

A capture holds the messages byte for byte, so a problem at sea can be
replayed ashore with the same result:

```csharp
var poses = await SonarCapture.ReadPosesAsync("session.s1sc");
var replay = new SonarIngestPipeline(
    new SonarCaptureTransport("session.s1sc"), // pass a TimeProvider to replay at the recorded pace
    new SonarPingFrame(),
    poses,
    ping => sonar.IngestPing(ping),
    TimeProvider.System);
await replay.RunAsync();
```

A capture records where the vessel was. Treat it like a voyage log.

## See also

- [EncDotNet.S100.Datasets.S102](../EncDotNet.S100.Datasets.S102/README.md#record-a-live-survey-as-s-102):
  save a session as S-102.
- [EncDotNet.S100.Navigation](../EncDotNet.S100.Navigation/README.md#watch-the-water-ahead):
  compare the sonar with the vessel's draft and the chart.
