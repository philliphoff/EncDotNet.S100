# Sonar transports and ingest

> Status: **Built** ([#2138](https://github.com/philliphoff/EncDotNet.S100/issues/2138)),
> part of epic [#2132](https://github.com/philliphoff/EncDotNet.S100/issues/2132).
> Covers `src/EncDotNet.S100.DynamicSources.Sonar/Transport` and the `DBT`
> and `DPT` decoders in `EncDotNet.S100.Nmea`. Not tested with sonar hardware.

`ForwardSonarSource` takes pings that already have a pose. This note records
how pings get from a sonar to it: the protocols chosen, how messages are cut
from a stream, how clocks are lined up, and what happens when something fails.

## Constraints

- No vendor SDK or licensed protocol definition can ship in an MIT-licensed
  repository.
- CI has no hardware, so every part has to run from a file or in memory.
- The reader can't block the sonar's socket or the user interface.
- A ping in the wrong place is worse than a missing one. An uncertain pose
  discards the ping.

## Protocols

This is what was found in public documents in December 2026:

| Sonar | Interface | Why it isn't decoded here |
|---|---|---|
| FarSounder | Protobuf over ZeroMQ, or HTTP and WebSocket ([examples](https://github.com/farsounder/SDK-Integration-Examples)) | Using the `.proto` files means accepting the SDK licence. |
| Kongsberg KMALL | Little-endian datagrams over UDP or TCP, split above 64 kB ([format](https://www.kongsbergdiscovery.online/sis/kmall/html/index.html)) | The document's terms restrict passing its contents on. It's a down-looking multibeam format. |
| Norbit WBMS | TCP with a `0xDEADBEEF` preamble and CRC-32; has a forward-looking mode ([format](https://github.com/uri-ocean-robotics/norbit/blob/master/norbit/doc/TN-180196-1D-WBMS_DFD_External.pdf)) | Reports range and angle, and firmware versions differ. The likeliest first vendor decoder, once there's a recording to test with. |
| WASSP | Framed datagrams with a checksum ([2013 format](https://www.ldeo.columbia.edu/res/pi/MB-System/mbweb/formatdoc/WASSP_Generic_ICD_2.2.pdf)) | The document can't be reproduced without consent, and leaves the checksum open. |
| Simrad ForwardScan, Garmin Panoptix | No public output was found | |
| Echo sounders, some forward-looking sonars | NMEA 0183 `DBT` and `DPT` | Decoded. |

NMEA 2000 (PGN 128267) and Signal K (`environment.depth`) also carry a single
depth. No swath message was found in either.

Two decoders ship:

- **The ping frame**, an open message of our own. A bridge that runs next to
  the vendor's SDK, under the vendor's terms, translates to it. It's also what
  synthetic captures are made of.
- **NMEA 0183 `DPT` and `DBT`**, for vessels with only an echo sounder.

Anything else implements `ISonarPacketDecoder`, and `ISonarStreamFramer` when
it arrives on a stream.

### Ping frame layout

Little-endian throughout. Angles are in degrees and lengths in metres.

| Offset | Type | Field |
|---|---|---|
| 0 | 4 bytes | `S1FS` |
| 4 | u8 | Version, 1 |
| 5 | u8 | Flags, 0 |
| 6 | u16 | Return count, *n* |
| 8 | i64 | Time of the ping, microseconds since 1970-01-01 UTC |
| 16 | f32 | Range |
| 20 | f32 | Width of the sector |
| 24 | 24 × *n* bytes | Returns |
| 24 + 24 × *n* | u32 | CRC-32C of everything before it |

Each return:

| Offset | Type | Field |
|---|---|---|
| 0 | f32 | Forward of the transducer |
| 4 | f32 | Starboard of the transducer |
| 8 | f32 | Depth below the transducer |
| 12 | f32 | Uncertainty, or NaN |
| 16 | f32 | Confidence, 0 to 1 |
| 20 | u32 | Flags; bit 0 for an in-water target |

Returns are in the transducer's frame, before roll and pitch, with depth below
the transducer rather than the waterline. If a sonar stabilises its own
output, don't give the pose history attitude, or it's corrected twice.

### NMEA depth

Both sentences give the depth below the transducer. The transducer's depth
comes from `SonarTransducerOffsets`, as for every other sonar, so the offset
in `DPT` isn't added: it would count twice. Many sounders send both sentences
for one sounding, which would count as two agreeing pings. Once a `DPT` has
been seen, `DBT` is ignored.

The sentences carry no time, so they get their arrival time. At 10 knots a
delay of 0.2 s moves a depth by 1 m, less than a grid cell.

## Framing

A UDP datagram is one message. A ping of more than 2,728 returns doesn't fit
in one, so it goes over TCP, or as several messages with the same time, which
the grid counts as one ping.

On a stream, `SonarPingFrame` looks for `S1FS`, waits for the length its count
implies, and checks the CRC. If it fails, the search starts again just after
those four bytes, so a damaged message costs itself and not the one after it.
NMEA is cut at CR and LF.

A stream that's silent for 30 s counts as dropped. A sonar that loses power
leaves a TCP connection that never reports an error.

## Time and pose

Every time has to be on one clock, normally GNSS time. `SonarPoseHistory`
keeps position, heading and attitude separately, since they arrive at
different rates, and interpolates each to the ping's time:

- Position along the geodesic, and heading the short way round.
- Across gaps of at most 3 s, or 0.5 s for attitude.
- Position and heading are carried on for at most 1 s past the last sample.
  Attitude never is, since a vessel can roll through most of its range in that
  time.
- Attitude is optional, but once any has arrived a ping needs it. Otherwise a
  failed motion sensor would look like a level vessel.

A live ping usually arrives before the fix that follows it, so the pipeline
holds it for up to 250 ms. The time runs from the ping's arrival, so pings that
queue behind a 1 Hz GNSS don't each wait in turn.

`TimeOffset` corrects a fixed difference between the clocks. Drift isn't
estimated. A wrong clock shows as a rising `PingsWithoutPose` when it's off by
seconds, but a smaller error only shows as a displaced swath.

## Ingest

One task reads the transport and another decodes, poses and delivers, with a
queue of 32 messages between them. When a live input fills it, the oldest
message is dropped, so the picture stays current. A replay waits instead, so
it loses nothing and gives the same result each time.

A live input that fails is opened again after 1 s, doubling up to 30 s, and
back to 1 s once a message arrives. A replay that fails ends the run with the
error.

## Captures

A capture is the bytes as they arrived, with the pose samples beside them, so
a decoder fix can be tried on old recordings. It starts with `S1SC`, a version
byte (1) and three zero bytes. Then come records:

| Type | Field |
|---|---|
| u8 | Kind: 1 message, 2 position, 3 heading, 4 attitude |
| i64 | UTC time in .NET ticks (100 ns since 0001-01-01) |
| i32 | Length in bytes, at most 16 MiB |
| bytes | The message, or f64 values |

A position holds latitude, longitude and speed over the ground in metres per
second (NaN when unknown); a heading holds true degrees; an attitude holds
pitch and roll in degrees and heave in metres. A reader skips kinds it doesn't
know, and a file cut off mid-record ends at its last whole one.

## Alternatives rejected

- **Reuse the NMEA line sources.** They deliver text lines and drop the arrival
  time. The sonar transports carry bytes with a time.
- **Place each ping at the latest fix.** It's simpler, but a heading 2° late
  moves a return at 300 m by 10 m.
- **Record decoded pings.** Smaller, but a decoding fault couldn't be found or
  fixed afterwards.
- **Use protobuf for our own frame.** It adds a dependency for one fixed
  message, and doesn't cut a stream into messages.
