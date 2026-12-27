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
    HazardDepthThresholdMetres = 5.0,
});

var simulator = new ForwardSonarSimulator(
    depthSource: chartedDepthSource,
    waterLevelFieldProvider: () => waterLevelField,
    transducerOffsets: new SonarTransducerOffsets
    {
        ForwardMetres = 12.0,
        DepthBelowWaterlineMetres = 2.5,
    });

var pose = new SonarVesselPose(
    new GeoPosition(47.6062, -122.3450),
    Angle.FromDegrees(0),
    DateTimeOffset.UtcNow);

simulator.EmitPing(sonar, pose);
```

## Connect a sonar

`SonarIngestPipeline` reads an `ISonarSource` in the background, gives each
ping the vessel's pose at the time it was measured and the transducer's place
on the hull, and passes it to the swath:

```csharp
using EncDotNet.S100.DynamicSources.Sonar.Transport;

// Keep adding to this from the GNSS, compass and motion sensor.
var poses = new SonarPoseHistory();
poses.AddPosition(fixTimeUtc, position, speedOverGround);
poses.AddHeading(headingTimeUtc, trueHeading);

var bow = PacketSonarSource.ForPingFrames("bow", "Bow sonar", "udp:10120", TimeProvider.System)
    ?? throw new FormatException("The address isn't understood.");

var pipeline = new SonarIngestPipeline(
    bow,
    poses,
    new SonarTransducerOffsets { ForwardMetres = 12.0, DepthBelowWaterlineMetres = 2.5 },
    ping => sonar.IngestPing(ping),
    TimeProvider.System);

await pipeline.RunAsync(cancellationToken); // until cancelled
```

To combine several sonars in one swath, give each its own source id and
pipeline, and share the `SonarPoseHistory` and the `ForwardSonarSource`. Where
they overlap, the shoaler confirmed depth is kept. Each sonar has its own fan
and hazard features; `ForwardSonarSource.ClearFeatures` removes those of a
sonar that has gone quiet. The swath can't take out one sonar's soundings, so
call `Clear` when you remove a sonar or move its transducer.

Never put live, simulated and recorded pings in one swath. `DynamicSourceKind`
says which a source is.

| Type | Purpose |
| --- | --- |
| `ISonarSource`, `ISonarSubscription` | A producer of pings and one reading of it, with its connection state. Implement it for a sonar whose software already decodes the pings. |
| `PacketSonarSource` | A source made of a transport and a decoder. `ForPingFrames` takes a UDP or TCP address. |
| `NmeaDepthSonarSource` | An echo sounder on an NMEA 0183 input. Take the lines from an `NmeaLineHub` to share the connection with AIS and position. |
| [`GrpcSonarSource`](../EncDotNet.S100.Addins.Sonar/README.md) | An add-in, or a service on another computer. In its own package. |
| `ReconnectingSonarSubscription` | The base of these sources' subscriptions: reads, waits and opens again. |
| `SonarReplay` | A recording, replayed as if it were now. |
| `ISonarPingTransport` | Where messages come from: `UdpSonarTransport`, `StreamSonarTransport` (`ForTcp`, or any stream, such as a serial port's) and `SonarCaptureTransport` (a capture file). |
| `ISonarPacketDecoder` | What they mean: `SonarPingFrame` or `NmeaDepthDecoder`. Write your own for a vendor's protocol. |
| `ISonarStreamFramer` | Cuts a byte stream into messages: `SonarPingFrame` or `LineSonarFramer`. |
| `SonarPoseHistory` | Position, heading and attitude, each at its own rate, interpolated to a ping's time. |
| `SonarIngestPipeline` | Runs the feed. `Status` has the source's connection state and the counts of pings delivered, dropped and without a pose. |
| `SonarCaptureWriter`, `CapturingSonarTransport` | Write the raw messages and the vessel's motion to a file. |

- A live input that fails is opened again, after 1 s at first and up to 30 s.
- When the consumer falls behind, the oldest pings are dropped.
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
var replay = await SonarReplay.OpenAsync("recording", "Session", "session.s1sc", TimeProvider.System);
var pipeline = new SonarIngestPipeline(
    replay.Source,
    replay.Poses,
    new SonarTransducerOffsets { ForwardMetres = 12.0, DepthBelowWaterlineMetres = 2.5 },
    ping => sonar.IngestPing(ping),
    TimeProvider.System,
    new SonarIngestOptions { TimeOffset = replay.TimeOffset });
await pipeline.RunAsync();
```

The replay runs at the recorded pace, and its times are moved so that the
first ping is now. To reduce the depths to chart datum, use the water level at
the recorded time: subtract `replay.TimeOffset` from the current time. A
capture doesn't hold the transducer's position, so keep a note of it.

To read a capture as fast as possible with its recorded times, as a test
wants, use `SonarCaptureTransport` in a `PacketSonarSource` and
`SonarCapture.ReadPosesAsync`.

A capture records where the vessel was. Treat it like a voyage log.

## See also

- [EncDotNet.S100.Datasets.S102](../EncDotNet.S100.Datasets.S102/README.md#record-a-live-survey-as-s-102):
  save a session as S-102.
- [EncDotNet.S100.Navigation](../EncDotNet.S100.Navigation/README.md#watch-the-water-ahead):
  compare the sonar with the vessel's draft and the chart.
