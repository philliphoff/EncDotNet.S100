# Forward-looking sonar

A forward-looking sonar measures the seabed ahead of the vessel. SoundCharts
draws what it sees over the chart, compares it with the charted depths, and
warns when there's too little water ahead or the seabed is shallower than
charted. This page explains how to set it up in SoundCharts and what each
depth means.

The charted depth stays the official one. Sonar depths are always labeled, are
shown beside the charted depths, and never replace them. Route checks, the depth
cross section and the safety contour don't use them.

> [!WARNING]
> Sonar support is for evaluation, not for navigation. It hasn't been tested
> with sonar hardware. The sonar sees only part of the water ahead, so no alert
> doesn't mean that the way is clear.

## Try it with the simulator

The simulator makes up sonar pings from the loaded charts, so you need no
hardware.

1. Load charts with depths: S-101, S-57 or S-102. Load S-104 water levels, or
   turn on tide predictions, to compare the sonar with the chart.
2. Turn own ship on, and put it in charted water. See
   [Show the simulated own ship](../src/EncDotNet.S100.Viewer/README.md#show-the-simulated-own-ship).
3. Open the **Sonar** panel from the activity bar, and turn on
   **Forward-looking sonar**.
4. Select **Add shoal ahead** to put an uncharted shoal about 110 m in front of
   the transducer. After a few pings the alerts appear.
5. Select **Remove shoals** to take it away.

Everything that comes from the simulator says that it's simulated. Its swath
starts again when you load or close a dataset, because the simulated seabed
comes from the charts.

The simulator uses the water level at the present time, not at the time set in
the Timeline. If the loaded S-104 data doesn't cover the present, the sonar
can't be compared with the chart.

## Connect a sonar

1. Open **Settings** > **Vessels** and go to **Sonar inputs**, or select
   **Set up inputs…** in the **Sonar** panel.
2. Select what to add, and enter its address or file:

   | Button | What it reads | Example |
   |---|---|---|
   | **Add network sonar** | SoundCharts' own ping message, over UDP or TCP | `udp:10120` to listen, `tcp://192.168.1.50:10120` to connect |
   | **Add NMEA 0183 sounder** | The depth sentences `DPT` and `DBT` | `udp:10110` to listen, `tcp://192.168.1.50:10110` to connect |
   | **Add recording** | A file of recorded pings. See [Play a recording](#play-a-recording). | |
   | **Add remote endpoint** | An add-in's service on another computer. See [Use an add-in](#use-an-add-in). | `https://boat-pi.local:7443` |

3. Set [where the transducer is](#set-up-the-transducer), and select **Save**.

The **Sonar** panel shows what each input is doing, and has its switch.

No manufacturer's protocol is decoded, so a forward-looking sonar needs an
[add-in](#use-an-add-in), or a bridge that sends the ping message, which
[Sonar transports and ingest](design/sonar-transports.md) describes. Own ship
must have a live position and heading to place the pings. If an input says that
pings arrive but own ship's position isn't known at their times, the sonar's
clock may be wrong: set **Clock correction (s)**.

Anything that can send to the port can add depths to the swath, so use a network
you trust.

To use an input for one run only, start SoundCharts with `--sonar-input`, for
example `--sonar-input udp:10120`. The other forms are `simulator`,
`nmea:udp:10110`, `recording:PATH` and `https://HOST:PORT` for a remote
endpoint. The input, and which switches are on
during that run, aren't saved.

### Use an add-in

An add-in is a separate program that reads a sonar, usually with its
manufacturer's software, and sends the pings to SoundCharts.

1. In **Sonar inputs**, select **Open add-ins folder**, and put the add-in's
   folder there.
2. Select **Find add-ins**. The add-in appears in the list, switched off.
3. Select **Review…**, check what the add-in is, and select **Run add-in** if
   you trust it. SoundCharts asks again when the add-in's files change.
4. Select **Edit…** to set its options and
   [where the transducer is](#set-up-the-transducer), and then turn it on.

For an add-in on another computer, select **Add remote endpoint**. The address
must use `https`, unless it's on this computer. **Test connection** asks the
endpoint what it is without sending it any key, and then shows its options. When
you change the address, the options and keys of the old one are dropped.

An add-in says whether its pings are made up. One that does is marked as
simulated and used on its own, like the simulator. If other sonars are on when
it says so, it's switched off and they stay on.

To write an add-in, see
[EncDotNet.S100.Addins.Sonar](../src/EncDotNet.S100.Addins.Sonar/README.md).

### Use several sonars

Every live input that's on adds to the same swath. Where two of them overlap,
the shallower confirmed depth counts. The order of the list has no meaning.

Simulators and recordings are used on their own, so their depths never mix
with live ones. Turning one on turns the other inputs off, and turning a live
input on turns simulators and recordings off.

When an input fails, the others go on, and the panel says what's wrong with it.

### Play a recording

A recording has the pings with own ship's position and heading at the time. It's
drawn where it was recorded, and compared with the chart at the water level of
that time. The S-104 data or tide predictions must cover it. Own ship doesn't
need to be on.

The panel, the **DEPTHS** pill and **Object information** say that the depths
are a recording. The water ahead of own ship isn't checked, because the depths
weren't measured there now. A recording plays once; turn it off and on to play
it again.

SoundCharts plays recordings but doesn't make them. `SonarCaptureWriter` and
`CapturingSonarTransport` in
[EncDotNet.S100.DynamicSources.Sonar](../src/EncDotNet.S100.DynamicSources.Sonar/README.md)
write them.

## Read the swath

The swath is drawn over the bathymetry and under the chart's lines, symbols and
text. In a split map every pane draws it. **Swath shows** has three settings:

| Setting | What the map draws |
|---|---|
| **Depth** | The observed depths, in the chart's depth colors and at your depth contours. |
| **Difference** | How the observed depths differ from the charted ones. |
| **Off** | No swath. The sonar still runs, and still checks the water ahead. |

In **Difference**, the colors mean:

| Color | Meaning |
|---|---|
| Red, hatched | At least 1.5 m shallower than the chart |
| Amber, hatched | From 0.5 m to 1.5 m shallower than the chart |
| Green | Within 0.5 m of the chart |
| Teal | Deeper than the chart |
| Gray | Nothing to compare with: no charted depth area, or no water level |

Set **Opacity** to see more of the chart through the swath. Old soundings fade
until they reach the age in **Fade after (min)**; 0 turns fading off.

## Know what a depth is measured from

A sonar measures from the waterline as it is now. A chart measures from a
vertical datum, such as Mean Lower Low Water. They can be compared only when a
water level on the chart's datum connects them.

**Depths measured from** sets which of the two the sonar uses:

- **Waterline now** leaves depths as measured. The charted depth has the water
  level added before the two are compared.
- **Chart datum** takes the water level off the measured depth, to match the
  datum of the chart that own ship is on. Where no water level on that datum
  applies, depths stay below the waterline and are marked **not reduced**.

While the sonar is on, the **DEPTHS** pill in the status bar always says so, with
what its depths are measured from. For example,
`Charted · Simulated sonar from waterline`. Select the pill for details.

## Compare a place

Select a place in the swath. **Object information** shows **Observed sonar
depth** under the charted depth, and updates it with each ping:

| Row | Meaning |
|---|---|
| **Sonar** | The observed depth, with its uncertainty. |
| **Measured** | What the observed depth is measured from. |
| **Charted** | The charted depth, on the chart's datum. |
| **Charted plus water level** | The charted depth at the present water level. |
| **Difference** | How much shallower or deeper the sonar reads than the chart. |
| **Confidence** | How sure the observation is, and whether enough recent pings confirm it. |
| **Last seen** | The age of the observation. |

When the depths aren't compared, a line says why. A charted sounding nearby isn't
compared, because it's the depth at its own position and not at yours.

The card, the **Difference** colors and the alerts use the same rules, so they
agree.

## Watch the water ahead

SoundCharts checks a corridor along own ship's expected path, shown with a dotted
outline. It reaches as far as the ship goes in 3 minutes, from 100 m to 1,000 m.
Set **Draught (m)** and **Required under-keel clearance (m)** in the **Sonar** panel.

| Alert | When |
|---|---|
| **Sonar: too little water ahead** | The observed depth leaves less than the required under-keel clearance. |
| **Sonar: shallower than the chart ahead** | The sonar reads more than 1 m shallower than the chart at the present water level. |

Each alert gives the bearing, range, observed depth and charted depth of the
worst place. It updates as the ship moves, and goes 10 seconds after the place is
no longer found. **Show** centers the map on it. After you dismiss an alert, it
stays away for that place.

The panel's **WATER AHEAD** section lists every place found and how much of the
corridor the sonar has seen. Only depths that several recent pings confirm count.

## Set up the transducer

Each input has its own transducer. Select **Edit…** beside the input in
**Settings** > **Vessels** > **Sonar inputs**, and set where it is, so that
soundings land in the right place:

- **Behind the bow (m)**
- **Right of centreline (m)**, negative to port
- **Below waterline (m)**

The bow's position comes from own ship's dimensions, also in **Settings** >
**Vessels**.

A new transducer position, address or vertical reference starts a new swath, and
so does turning an input off or removing it, because one input's soundings can't
be taken out of the swath.

## Use it from an agent

With SoundCharts' [MCP server](mcp-server.md) on, an agent can read the sonar's
status, sample the observed depth at a place, and list what the sonar found
ahead. The answers match the **Sonar** panel and **Object information**. See
[Sonar tools](mcp-server.md#sonar-tools).

## Use it from code

- [Ingest, simulate and render forward-looking sonar](../src/EncDotNet.S100.DynamicSources.Sonar/README.md)
- [Combine charted depth with live sonar](../src/EncDotNet.S100.Navigation/README.md#combine-charted-depth-with-live-sonar)
