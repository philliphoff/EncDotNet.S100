# Sonar inputs

> Status: **Built** ([#2161](https://github.com/philliphoff/EncDotNet.S100/issues/2161)).
> Follows the sonar epic [#2132](https://github.com/philliphoff/EncDotNet.S100/issues/2132)
> and the input models in
> [Target tracking, aggregated AIS and add-ins](ais-tracking-and-addins.md) and
> [Multi-source own-ship position inputs](own-ship-position-inputs.md).

SoundCharts read pings from its simulator or from one UDP port. This note
describes a list of sonar inputs that the user adds and manages like AIS and
position inputs, and a way for a manufacturer's software to supply pings from
its own process.

## Constraints

- No manufacturer's SDK or licensed format can ship in this repository. See
  [Protocols](sonar-transports.md#protocols).
- A ping in the wrong place is worse than a missing one.
- Simulated and replayed soundings must never be taken for live ones.
- The swath, alerts, **Object information** and MCP tools keep one source of
  truth, `SonarService`.

## Before this work

| Part | What it did | Gap |
|---|---|---|
| `ISonarPingTransport`, `ISonarPacketDecoder`, `SonarIngestPipeline` | UDP, TCP and other streams, captures; the ping frame and NMEA `DPT`/`DBT`; reconnection and pose lookup | A source that already decodes its pings, such as an add-in, has to encode them again |
| `ForwardSonarSource` | Takes posed pings from any thread into one grid | One set of `SonarTransducerOffsets` for all pings. `CurrentFeatures` and `LastPose` hold only the last ping, whichever source sent it |
| `LiveBathymetryGrid` | Keeps the shoalest depth that three separate pings agree on | Doesn't record which source a cell came from |
| `SonarConfiguration` | `Input`, `UdpPort` and one transducer position | No list of inputs |
| Add-in host | `ais.provider.v1` and `position.provider.v1`, with review, secrets and shared processes | No sonar capability |

## Combine live inputs

AIS inputs are combined and position inputs fail over. Sonar inputs are
combined: every live input that's on feeds the same swath.

- Each sounding has its own place, so soundings from two transducers don't
  conflict the way two positions for one ship do.
- Two sonars usually see different water, such as a forward-looking sonar ahead
  and an echo sounder below. Failover would throw one of them away.
- Where they overlap and disagree, the grid already keeps the shoaler confirmed
  depth, which is the safe choice.
- An input that stops needs no handover. Its soundings age and stop being
  trusted.

Pings with the same time in milliseconds count as one for confirmation. Two
inputs can therefore confirm a depth a little later, never too early.

The cost is that one faulty sonar can add false shoals. Each input's status and
switch make it possible to find and stop it. Switching an input off, removing
it or changing its transducer clears the swath, because the grid can't take out
one input's soundings. The order of the list has no meaning, so it has no
**Move up** and **Move down**.

### Keep live and made-up depths apart

The simulator and recordings are exclusive. Switching one on switches the live
inputs off, with the switches saying so, and clears the swath. Switching a live
input on does the opposite. `IsSimulated` becomes a kind: live, simulated or
replayed, shown wherever **Simulated** is shown now.

A recording carries its own positions and times. It's replayed on its recorded
poses with times shifted to now, so ages work as if live. The water level must be
the one at the recorded time, since that's when the depths were measured.
Look-ahead needs own ship, so it's off during a replay unless own ship follows
the recording, which this note leaves out.

## Library

`ISonarSource` is the counterpart of `IAisMessageSource` and `IPositionSource`,
in `EncDotNet.S100.DynamicSources.Sonar`:

- `Metadata`: id, name and kind (live, simulated or replayed).
- `Subscribe()` returns an idle `ISonarSubscription` with `Status`,
  `StatusChanged` and `ReadPingsAsync`, which gives each `DecodedSonarPing`:
  returns in the transducer's frame with the ping's time and no pose.

Pings are an async stream rather than an event, unlike the AIS and position
sources. A recording then waits for a slow reader instead of losing pings.

`SonarIngestPipeline` joins one source to the `SonarPoseHistory`, its transducer
offsets and its clock offset, and delivers posed pings. Opening, decoding and
reconnecting belong to the source. `SonarPing` has the source's id and
transducer offsets, and `ForwardSonarSource` keeps a fan and hazard features for
each source.

Built-in sources:

| Source | Address | Notes |
|---|---|---|
| `PacketSonarSource.ForPingFrames` | `udp:10120`, `udp://0.0.0.0:10120`, `tcp://host:port` | As now, plus TCP |
| `NmeaDepthSonarSource` | Any live `NmeaInput` address | Through `NmeaLineHub`, so one connection can carry AIS, position and depth. Lines are timed on arrival from the hub. SoundCharts must refuse a recorded NMEA file, because its depths would be placed where own ship is now |
| `SonarReplay` | A capture file | Recognizes ping frames and NMEA 0183 |

## Add-ins

`sonar.provider.v1` is a third capability on the same host, in
`Protos/sonar/v1/sonar_provider.proto`:

- `GetCapabilities`: the sonar's model, whether its pings are made up, and
  whether its output is already corrected for roll and pitch.
- `Stream`: the host sends the options once, and the add-in sends pings and
  status until the host stops reading. The host has nothing more to say, so the
  stream goes one way, unlike the other two capabilities, and has no heartbeats.
  A quiet sonar is told from a working one by the time of its last ping.

A ping has its time, range, sector width and returns as packed arrays, one for
each field of the [ping frame](sonar-transports.md#ping-frame-layout). 5,000
returns at 10 Hz is about 1.2 MB a second, which a local socket handles.

The host places the pings, not the add-in. The add-in may send pitch, roll and
heave when the sonar has its own motion sensor. That motion belongs to that
input only. An output that's already corrected must not be corrected again, so
the flag in `GetCapabilities` turns the correction off.

The host asks for the capabilities at each connection. A source made for live
pings fails before its first ping when the add-in says they're made up, and the
other way round. SoundCharts then marks the input as simulated. If another sonar
is on, the input is switched off: an add-in must not be able to switch a real
sonar off.

`EncDotNet.S100.Addins.Sonar` holds `GrpcSonarSource` and an endpoint probe, as
for position. A sample add-in under `tools/` sends a synthetic seabed and is
used by the tests. Remote providers use the same service over HTTPS.

## SoundCharts

`SonarConfiguration` holds the list of `SonarInput`s, and `SonarService` runs a
`SonarInputRun` for each one that's on, with its state and error. A change of
name or of another input leaves a run connected.

`SonarAddins` puts each add-in that offers `sonar.provider.v1` on the list,
switched off, and opens add-ins and remote endpoints. A run is opened again when
its add-in is allowed, blocked or changed. An endpoint's secrets are kept under
the input's own name and deleted with it, and aren't sent to a new address. An
add-in's secrets are shared with its AIS and position inputs, so they stay.

The list goes in **Settings** > **Vessels**, below **Position inputs**, because
each input has a transducer position on the hull. The **Sonar** panel shows each
input's name, state and switch, with a button that opens the list. It keeps the
swath,
vertical reference, draught and clearance settings, which aren't per input.

Each input has:

- a name and its address or file, or its add-in's options
- the transducer's distance behind the bow, right of the centerline and below
  the waterline
- a clock offset, added to ping times

The first start moves the present settings into the list: the simulator, and a
network input with the saved port when it was in use. Both get the saved
transducer position.

`get_sonar_status` gains `inputs`, with each one's id, name, kind, state, error
and last ping. `source` is `live`, `simulator` or `recording`.
`--sonar-input <SPEC>` adds an input for one run, like `--own-ship-input`. Neither it nor the
switches as they are during that run are saved.

## Slices

1. **Library.** `ISonarSource`, the session, offsets on each ping, and the
   built-in sources.
2. **SoundCharts.** The service, list, editor, panel, migration, MCP and
   `--sonar-input`.
3. **Add-ins.** The protocol, `EncDotNet.S100.Addins.Sonar`, the sample, and
   add-in and remote inputs in the list.

Slices 2 and 3 both need slice 1. Slice 3's library part can run alongside
slice 2.

## Alternatives rejected

- **One active sonar with failover.** It suits two copies of the same sonar,
  which is rarer than two that see different water.
- **A swath for each sonar.** It would show where they disagree, but the
  look-ahead, the card and the alerts would each have to pick one.
- **Only the UDP ping frame, with a bridge program for everything else.** This
  is what there is now. The user has to start and configure the bridge
  themselves, and SoundCharts can't say why it isn't sending.
- **In-process plug-ins.** A fault in a manufacturer's library would take
  SoundCharts down with it, and its licence would reach further.

## Decisions

- Live inputs are combined in one swath.
- The list goes in **Settings** > **Vessels**, and the **Sonar** panel shows each
  input's state and switch.
