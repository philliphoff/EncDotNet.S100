# Radar overlay

> Status: **Proposed**. Nothing here is built. Follows the source, add-in and
> input model in [Sonar inputs](sonar-inputs.md), and the display planes in
> [S-98 interoperability](s98-interoperability.md). The panel, states, settings
> and map controls are decided in [Radar overlay UX](radar-overlay-ux.md), cited
> here as R1 to R19.

This note describes how SoundCharts could draw a ship's radar picture over the
chart: where the code goes, what an add-in supplies, how the picture is placed
and ordered, and what the map view needs.

It recommends:

- a radar source library, shaped like the sonar one
- one new add-in capability, `radar.provider.v1`, and no new host-context
  service
- a split of the S-101 display list, so that radar draws between the chart's
  `UnderRadar` and `OverRadar` content
- no separate own-ship map: head-up, course-up and locked follow become
  options of the existing map

## Constraints

- An echo in the wrong place is worse than a missing one.
- A simulated or replayed picture must never be taken for a live one.
- An old picture must not look current.
- No manufacturer's SDK, licensed format or GPL code can ship in this
  repository.
- Spokes can't block the radar's connection or the user interface.
- SoundCharts isn't a type-approved radar or ECDIS. The overlay helps compare
  the chart with what the radar sees. It isn't for collision avoidance.

## What exists now

| Part | What it does | Gap |
|---|---|---|
| `ISonarSource`, `SonarIngestPipeline`, `SonarService` | A source, its placement and a list of inputs | Made for pings |
| `SonarPoseHistory` | Gives position and heading at a past time, and refuses when the nearest fixes are too far apart | Named and placed for sonar |
| `OwnShipPoses` in `SonarInputRun.cs` | Fills that history from own ship | Uses course over ground when there's no heading, which radar can't accept |
| `IDynamicCoverageSource` | Live tiled grids, drawn by `MapsuiDynamicCoverageLayer` | Each cell is a depth with uncertainty and confidence |
| `IS100DynamicCoveragePlaneHost` | Places a live layer at an S-98 display plane | None: it takes any Mapsui layer |
| `MarinerSettings.RadarOverlay` | Makes the S-101 rules move content to the `OverRadar` plane | Set by hand with **Radar overlay mode**. Nothing is drawn between the planes |
| **Follow** | Centres the map when own ship leaves its middle third | The map jumps, and its rotation isn't tied to own ship |
| Add-in host | Runs provider add-ins, with review, secrets and options | No radar capability |

## Radar sources

A new `EncDotNet.S100.DynamicSources.Radar` library holds `IRadarSource`, the
counterpart of `ISonarSource`:

- `Metadata`: id, name and kind (live, simulated or replayed).
- `Subscribe()` returns an idle subscription with its status and an async
  stream of spoke batches.

A spoke has:

- the time it was measured
- its bearing, clockwise from the bow, and its angular width
- the distance of its first sample, and the distance between samples
- its samples, one byte each, from 0 (no echo) to 255

Distances are in every spoke, because the range can change partway through a
rotation.

Connecting, decoding and reconnecting belong to the source. The sources to
consider are:

| Source | Interface | Recommendation |
|---|---|---|
| Simulator | None | Build first. It makes echoes from a synthetic coast and targets, and is used by the tests |
| Signal K | The [Radar API](https://demo.signalk.org/documentation/Developing/REST_APIs/Radar_API.html) lists radars over REST and sends spokes over a WebSocket, one byte for each sample | The likeliest first real source: one client covers every radar its server supports |
| ASTERIX category 240 | EUROCONTROL's published [radar video format](https://zoranbosnjak.github.io/asterix-specs/specs/cat240/cats/cat1.3/definition.html) | Built-in decoder, once there's a recording to test with. Suits shore and commercial radars |
| Navico, Garmin, Raymarine and others | Their own network protocols | Add-in only. The OpenCPN plug-in [radar_pi](https://github.com/opencpn-radar-pi/radar_pi) decodes several, under GPL v2, so its code can't be used here |

This is from public pages in January 2027. None of it has been tested with a
radar.

Some category 240 senders put the number of spokes or the range in the
vendor-specific field, and the cell duration comes in nanoseconds or
femtoseconds. A decoder has to handle both.

One radar is shown at a time. Two radars, such as X-band and S-band, see the
same area differently, and a blend would hide which one an echo came from.

## Place the echoes

The host places the spokes. It needs own ship's position and heading at each
spoke's time, the antenna's place on the hull, and the antenna's heading offset.

`SonarPoseHistory` moves to a shared library as `VesselPoseHistory`. Radar
fills its own instance, from true heading only. When a ship drifts or is set by
a current, its course can differ from its heading by many degrees. At 6 NM, each
degree of error moves an echo about 190 m.

- **No true heading:** the overlay isn't drawn, and the map says why.
- **Own ship isn't live:** a live radar isn't drawn around a simulated or
  recorded own ship, or one that follows an AIS vessel. Real echoes would be in
  the wrong place (R6). A simulated radar around a live ship is allowed, and
  labelled.
- **Position or heading gap:** spokes inside it are dropped.
- **Alignment:** each input has a heading offset and a time offset, which the
  user sets by matching the coast.

The time offset matters most in a turn. At 60° a minute, half a second is half
a degree.

### Build the picture

Placed spokes go into a square north-up image in metres, centred near the
antenna. At 2,048 pixels across and a 6 NM range, a pixel is about 11 m, close
to the spacing of a 1,024-sample spoke.

- The image is made off the map thread, once, and both halves of a split map
  draw it.
- It keeps its place on the ground between spokes, so the map can pan, zoom and
  rotate without a new image.
- When own ship nears the edge of the centre area, the image moves by whole
  pixels. Echoes then aren't resampled again.
- Near the antenna several spokes share a pixel. The strongest wins, so a small
  target isn't lost.
- Each sector keeps the time it was painted. It fades when it isn't repainted,
  and is cleared after three rotations. Fading alone could be taken for a weak
  echo, so the layer also marks the sector's edges and the range ring above it
  (R4). The image builder therefore gives the layer the old sectors' bearings.
- The whole picture is cleared at once when the input stops, the overlay is
  turned off, or the input or range changes.

The picture shows now. Each half of a split map has its own time, so the overlay
is hidden only in a map that's at another time, and that map says so.

### Why not `IDynamicCoverageSource`

Its cells keep depth, uncertainty and confidence, and the navigation checks
read them as depths. A radar cell is an echo strength that's replaced every few
seconds. Widening the interface would weaken what its depth readers can rely
on. Radar needs its own layer, and can use the same plane host.

## Draw between the chart's planes

S-98 Main §9.2.2 says the radar image goes over portrayal catalogue planes with
a negative order, and below those with a positive order. In S-101 these are
`UnderRadar` and `OverRadar`.

With `RadarOverlay` on, the S-101 rules put coastlines, depth contours, the
safety contour, buoys, wrecks and more on `OverRadar`. Depth areas and land
fills stay on `UnderRadar`.

`S101DatasetProcessor` and `S57DatasetProcessor` split their display lists into
areas and everything else, so that S-102 fits between them. Both planes' lines
and symbols are therefore in one layer, and radar can't get between them.

### The split

While `RadarOverlay` is on, the processors make a third part from every
`OverRadar` instruction, whatever its type:

| Order | `S98DisplayPlane` | Content |
|---|---|---|
| 0 | `BaseChartUnder` | `UnderRadar` areas |
| 10–20 | `Bathymetry`, `OnDemandSurface` | S-102, S-104 and others, as now |
| 30 | `BaseChartOver` | `UnderRadar` lines, symbols and text |
| 35 | `Radar` (new) | The radar picture |
| 37 | `BaseChartOverRadar` (new) | `OverRadar` chart content |
| 40 and up | As now | Other overlays, warnings, vessels and alerts |

While it's off, the two parts stay as they are, so charts cost nothing more.

`MapsuiDatasetLayerSession.BuildMapLayers` already ends one chart layer and
starts another around a layer that isn't a chart tile. The sonar swath uses
this. Radar then gets a chart layer below it and one above it without a change
to the tile renderer.

These need checking:

- **S-98 suppression.** Every rule that selects S-101 content has to cover the
  third part. R-101-102-B hides S-101 depth features under S-102, and a contour
  that has moved to the new part must still be hidden.
- **Cells that overlap.** A finer cell hides a coarser one in all three parts.
- **Contour labels.** A label's gap in its line is cut within one chart layer.
  The line and its label must be on the same side of the radar.
- **Other products.** S-111 arrows are `UnderRadar` in their catalogue, but
  SoundCharts draws them at 60, above the chart. They'd stay above radar.
- **Headless rendering.** `ChartCompositor` uses the same planes, so the new
  values must not change its output while `RadarOverlay` is off.

### When the mode changes

`RadarOverlay` follows the **Radar overlay** switch. It doesn't follow the
arrival of spokes, because each change portrays every loaded chart again. A
radar that stops and starts would do that repeatedly.

**Radar overlay mode** in the chart settings becomes **Automatic** or **Always
on** (R14), so that the chart can still be checked without a radar. There's no
off: with it, echoes would cover buoys and the safety contour. People who have
the mode on now get **Always on**.

**Display controls** can hide the **Over Radar** plane. With radar on, that
plane holds coastlines, buoys, wrecks and the safety contour, so an earlier
choice to hide it would remove them. The **Radar** panel warns while it's hidden
(R15).

### Colours

The picture is one colour, with opacity from the echo strength, and is clear
where there's no echo. The user can change the overall opacity.

The layer has its own colour for Day, Dusk and Night (R18). The S-101 colour
`RADHI` can't be used: in every palette it's the same green as a green buoy, and
in Day it hardly shows on water or land.

## Add-ins

`radar.provider.v1` is a new capability on the existing host, in
`Protos/radar/v1/radar_provider.proto`. It follows `sonar.provider.v1`:

```text
service RadarProvider {
  rpc GetCapabilities(GetRadarCapabilitiesRequest) returns (RadarProviderCapabilities);
  rpc Stream(RadarSubscribeRequest) returns (stream RadarServerEvent);
}
```

- `GetCapabilities` gives the model, whether the picture is made up, the number
  of spokes in a rotation and the most samples in a spoke.
- `Stream` goes one way. The host sends the options once, and the add-in sends
  spoke batches and status. Status includes the radar's own state, such as
  standby or transmitting, so that an empty picture can be explained.
- Bearings are relative to the bow. Samples are packed in `bytes`.

4,096 spokes of 1,024 samples at 48 rpm is about 3.4 MB a second, against the
1.2 MB a second that sonar was designed for. Batches must stay below gRPC's
default limit of 4 MB a message. A batch of 32 spokes is about 32 KB, sent
about 100 times a second.

If the host falls behind, it drops whole batches, oldest first. A missing
sector fades, which shows the loss. A queue would show old echoes as new.

**No new host-context service is needed.** The host places the spokes, so an
add-in doesn't have to read `host.ownship.v1`. An add-in whose radar has its own
heading sensor can also offer `position.provider.v1`. The heading then goes
through the user's choice of position inputs like any other.

The .NET side gets `EncDotNet.S100.Addins.Radar` for hosts,
`EncDotNet.S100.Addins.Sdk.Radar` for add-ins, a conformance suite, a template
choice and a sample add-in, as the other capabilities have.

### Radar control

The first version only receives. Transmit, standby, range, gain and filters are
set on the radar or in the add-in's own software.

Switching on a transmitter can harm a person near the antenna. It needs a
confirmation that an add-in, an MCP tool or a restored setting can't give, and
a rule for what happens when SoundCharts stops. That needs its own note, and
would be a second capability, such as `radar.control.v1`, that the user allows
separately.

### Tracked targets

Targets that a radar tracks (ARPA) are positions with course and speed, not
part of the picture. They go to `TargetTracker` in `EncDotNet.S100.Tracking`
with an id of their own, and use the existing encounter checks.
`EncDotNet.S100.Nmea` would decode `TTM` and `TLL`. Matching a radar target with
the same ship's AIS report is the hard part, and isn't covered here.

## Map view

The picture has real positions, so it's correct on any map: north-up, rotated,
panned away from own ship or split. A separate own-ship map would need its own
tools, picks, overlays and settings, and would show the same chart.

Three options are added to each map, in one **Map view** button under its
compass (R11). They're useful without radar:

| Option | Values | Notes |
|---|---|---|
| Orientation | North, heading or course at the top | Turning the map by hand gives a fourth state, **FREE**, that isn't north up |
| Follow | **Off**, **Keep in view** (as now), **Locked** | Panning stops it. It's one flag for the window now, and becomes a setting of each map |
| **More ahead** | **Off**, **Some**, **Most** | Puts own ship below the centre. Needs **Locked**. "Look-ahead" is already the name of the depth check ahead of own ship |

When heading or course is lost, the map waits 5 seconds, goes to north up and
says so. It doesn't turn back by itself (R13).

Rotation is smoothed, and small changes in heading are ignored. Without that,
every heading report would turn the map and place its labels again.

One half of a split map can then be head up with radar while the other is a
north-up overview. A radar-only display is that same half with the chart hidden
and range rings shown. It can come later, if it's wanted.

## SoundCharts

`RadarService` holds the list of inputs, the chosen one and the overlay switch.
It connects only while the switch is on. The inputs are a single choice, not
switches (R2), and SoundCharts never changes the choice by itself, so a failed
radar is never replaced by the simulator.

The list goes in **Settings** > **Vessels**, below the sonar inputs, because
each antenna has a place on the hull. An add-in that offers the capability
appears on the list, and can't be chosen until the user has reviewed it (R17).

Each input has a name, an address or its add-in's options, the antenna's place,
the heading offset and the time offset, shown as **Clock correction**.

- **State.** `RadarService` gives one state for each map, in the fixed order of
  [the UX note](radar-overlay-ux.md#states). The **Radar** panel, the status bar
  and the notes on each map all show it, so they can't disagree. The status bar
  shows the state of the map it already describes (R3).
- **Made-up and recorded pictures.** `LiveSourceRole` gets a `Radar` value, so
  that the **Not happening now** strip names them too.
- **Alignment.** The heading offset can be set by turning the echoes to fit the
  coast (R9, R10). They can't be moved, because that would hide a position
  error.

`get_radar_status` gives the same state to MCP clients. MCP tools can't replace a
real radar with the simulator.

## Slices

1. **Chart split.** The third part, the two new planes and the suppression
   checks. It can be tested with a flat test layer, before any radar code.
2. **Library.** `IRadarSource`, the shared pose history, the image builder and
   the simulator.
3. **SoundCharts.** The layer, service, panel, status bar cell, map notes,
   inputs and MCP status, with the simulator.
4. **Signal K source.** The first real radar, with alignment.
5. **Add-ins.** The protocol, packages, conformance suite and sample.
6. **Map view.** Orientation, locked follow and **More ahead**.

Slices 1, 2 and 6 don't depend on each other. Slice 3 needs 1 and 2. Slices 4
and 5 need 3.

ASTERIX, tracked targets and radar control come after these, each as its own
piece of work.

## Measure first

These decide details above, and haven't been measured:

- The cost of portraying a typical set of charts again when `RadarOverlay`
  changes, and of drawing two chart layers in place of one.
- Frame times while the map turns continuously, with labels placed again.
- The time to build the image at 4,096 spokes and 48 rpm, and to send each
  changed part to the GPU.

## Alternatives considered

- **Draw radar over the whole chart.** This needs no split, but echoes would
  cover buoys, wrecks and the safety contour, against S-98 §9.2.2. It would do
  for a prototype.
- **The add-in sends a finished image.** This is less data, but the add-in
  would need own ship's position and heading, and SoundCharts couldn't check
  the placement, fade old sectors or follow the palette.
- **A general image overlay capability for add-ins.** It would suit more than
  radar, but it has no meaning that SoundCharts can check, such as age, range
  or whether the picture is simulated.
- **A separate radar window.** See [Map view](#map-view).
- **Blend several radars.** See [Radar sources](#radar-sources).

## Open questions

1. Is a radar, or a recording from one, available for testing? Until there is,
   only the simulator can be verified.
2. Should the Signal K source be built in, as proposed, or be the sample
   add-in? Built in, it needs no second program. As an add-in, it would test
   the protocol with real data.

Questions about the interface are in
[Radar overlay UX](radar-overlay-ux.md#open-questions).
