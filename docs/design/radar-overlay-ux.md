# Radar overlay UX

> Status: **Proposed**. Nothing here is built. Follows
> [Radar overlay](radar-overlay.md), which covers the libraries, add-ins and
> chart planes. The interactive mock is `radar-overlay-mock.html`, next to this
> note. The same mocks are on the **Radar overlay · design pass** artboard, on
> the *Navigation & time* page of the SoundCharts design canvas
> (<https://claude.ai/artifact/2hWbgQ9wKM1gC2gM51mSCs>). Their chart, echoes and
> ships are invented.

This note decides how someone turns on a radar picture over the chart, sets it
up, lines it up with the coast and knows when not to trust it. It also decides
how the map turns and follows own ship, which is useful without a radar.

## What decides the design

- **A missing echo doesn't mean clear water.** A map without echoes looks the
  same whether the sea is empty or the radar has stopped. The map has to say
  which.
- **A wrong echo is worse than none.** The overlay needs a true heading and a
  live position, and is hidden without them.
- **Simulated, recorded and old pictures must not look live.**
- **SoundCharts only receives.** Nothing in the design may look like a control
  on the radar itself.
- **One radar is shown at a time.**
- **The chart's own marks stay on top.** Buoys, coastlines, wrecks and the
  safety contour are drawn over the echoes.

## Decisions

| # | Decision |
|---|---|
| R1 | Radar gets its own **Radar** panel in the activity bar, after **Sonar**. |
| R2 | **Radar overlay** is the only on/off switch. Inputs are a single choice, shown as radio buttons. Off means not connected. |
| R3 | The status bar says the radar's state in words. A map has a note only when its echoes are missing, old or being aligned. |
| R4 | A ring shows the radar's range. An old sector gets a dotted ring and dashed edges, and fades. |
| R5 | States are checked in a fixed order. The first that applies is shown. |
| R6 | A live radar is hidden when own ship isn't live. |
| R7 | **Simulated** and **Recorded** are added to any other state, in the status bar, the panel and the **Not happening now** strip. |
| R8 | Radar inputs go in **Settings** > **Vessels**, below the sonar inputs, and use the same rows and buttons. |
| R9 | Alignment only turns the echoes. It never moves them, and never changes own ship's heading. |
| R10 | Alignment shows the heading, course and position accuracy, says when not to save, and needs a confirmation above 5°. |
| R11 | One **Map view** button under each compass holds orientation, follow and **More ahead**. |
| R12 | Panning stops following and offers **Back to own ship**. Turning the map by hand stops head up or course up. |
| R13 | When heading or course is lost, the map waits 5 seconds, goes to north up and says so. It doesn't turn back by itself. |
| R14 | **Radar overlay mode** becomes **Automatic** or **Always on**. There's no off. |
| R15 | If **Over Radar** is hidden in **Display controls** while radar is on, the panel warns and offers to show it. |
| R16 | In a split map, orientation, follow, **More ahead** and whether radar is shown belong to each map. Everything else is shared. |
| R17 | With no radar, the panel lists what's needed. A newly found add-in is listed but can't be chosen until it's reviewed. |
| R18 | Echoes have their own colour for Day, Dusk and Night. The S-101 radar colours aren't used. |
| R19 | Every action has a key or a button, and no state relies on colour alone. |

## The panel and the status bar

![The Radar panel beside a chart with radar echoes, a range ring and a status bar that reads RADAR 3 NM](radar-overlay-mock-1-live.png)

**Where it lives (R1).** Three places were considered:

| Place | Why not |
|---|---|
| **Sonar** | It answers another question, how deep the water is, and its tab shows only while sonar is on |
| **Vessels** | That panel lists ships. An echo isn't a ship until someone or something has identified it |
| **Display controls** | It has room for a switch, but not for an input, its state and alignment |

The tab shows while own ship is on or a radar input has been chosen, so it can
be found before there's a radar.

**One switch (R2).** Sonar has a switch for each input because several can run.
Only one radar is used, so switches would let someone turn on two and wonder
which they're seeing. Choosing another input clears the old picture at once.
SoundCharts never chooses an input by itself, so a failed radar is never
replaced by the simulator.

**Range and gain** are shown or explained, and can't be changed. The panel says
**Range and gain are set on the radar.**

**Opacity** goes from 30% to 100%, in steps of 5, and starts at 70%. Below 30%
a weak echo can't be seen, and the overlay would be on without showing it.

**The status bar (R3)** has a radar cell after own ship, since the picture is
drawn around it. It reads **RADAR 3 NM**, or gives the reason there's no
picture, with a warning icon. Clicking it opens the panel. The age of the last
data is in the tooltip and the panel: it matters only when data is late, and the
state then says so. The cell shows once a radar has been chosen, and reads
**RADAR Off** while the overlay is off.

The status bar is one line and is often full. In a narrow window the cell
shrinks to **RADAR** with its icon, and the tooltip has the rest. It's never cut
short with an ellipsis. **SIM**, **REC** and the warning icon always stay, as
for [**DEPTHS**](depth-basis-indicator.md).

**A note on the map** appears only when echoes that should be there are missing
or old, or are being aligned. It's at the top of that map, below the **Not
happening now** strip, and clicking it opens the panel. There's none while radar
is live, off, or turned off for that map: the ring shows that it's on, and the
person chose the others.

The note is needed as well as the status bar, for three reasons:

- A chart whose echoes have gone looks like clear water, so the reason has to
  be where people look.
- There's one status bar, and a split map can show radar in one half and hide
  it in the other.
- The status bar can be hidden.

Rejected: a label that's always on the map, which was in the first version of
this design. It covers the chart to say that nothing is wrong. The
[depth indicator](depth-basis-indicator.md) rejected a label in a corner of the
chart for the same reason. A button in the map's tool column was also rejected,
because the column already wraps.

**The ring (R4)** shows where the radar has looked. Outside it, no echo means
nothing. A rotating sweep line was rejected: it suggests live data even when
it's only an animation, and redraws the map continually.

## States

![Twelve small maps, each with its note, status bar and panel text for one state](radar-overlay-mock-2-states.png)

The first state that applies is shown (R5):

| Order | State | Status bar, after **RADAR** | Note on the map | In the panel |
|---|---|---|---|---|
| 1 | Off | **Off** | None | **Off. Not connected.** |
| 2 | Not shown in this map | **Not shown here** | None | The map's number is off |
| 3 | Map isn't at now | **Hidden at 14:00** | **Radar hidden: map is at 14:00** | The time, and **Go live** |
| 4 | Input error | **Not connecting** | **Radar: not connecting** | The address and the next attempt |
| 5 | Connecting | **Connecting…** | **Radar: connecting…** | The input's name |
| 6 | Standby | **On standby** | **Radar: on standby** | To start it at the radar |
| 7 | Nothing received | **Nothing for 12 s** | **Radar: nothing for 12 s** | The same |
| 8 | Own ship isn't live | **Own ship isn't live** | **Radar hidden: own ship isn't live** | Why, and **Open own ship** |
| 9 | No position | **No position** | **Radar hidden: no position** | The same, and **Position inputs…** |
| 10 | No true heading | **No true heading** | **Radar hidden: no true heading** | Why course isn't used, and **Position inputs…** |
| 11 | Part is old | **Part is old** | **Radar: 035°–080° is old** | The sector and its age |
| 12 | Live | **3 NM** | None | The input's name |

The map's own conditions come first, because they explain that map whatever the
radar is doing. After that the order follows the data from the radar to the
chart, so the message names the first thing to fix.

Nothing is drawn in states 1 to 10. The ring goes too.

**Map time is a matter for each map.** Each half of a split map has its own
time, so one can show radar while the other is at 14:00.

**Own ship isn't live (R6).** A real radar with a simulated ship, a ship
followed by AIS or a recorded one would draw real echoes in the wrong place.
The reverse is allowed: a simulated radar around a live ship is how someone
tries the overlay, and it's labelled.

**Simulated and recorded (R7)** use the strip that own ship, AIS and sonar
already use. It reads **Not happening now** with **Radar simulated** or **Radar
recorded**, and can't be dismissed. The status bar adds **SIM** or **REC** before
the state. The map has no second label.
A recording brings its own ship's position, so both are named.

**Old sectors (R4).** Fading alone isn't enough. Opacity also shows the echo's
strength and the user's setting, so a faint sector could be a weak echo.

## Radar inputs in Settings

![Settings, Vessels, with four radar inputs and the editor for one of them](radar-overlay-mock-3-inputs.png)

The list follows the sonar inputs (R8): the same rows, **Review…**, **Edit…**
and **Remove**, and an editor in place. What differs:

- **Add Signal K radar** asks for the server's address. **Test connection**
  reports how many radars it has, and one is picked from a list.
- The **Simulator** is always listed, and its row says its echoes are made up.
- Rows are a single choice, the same one as in the panel. An input chosen here
  doesn't connect until **Radar overlay** is on.

The editor has a name, the source's own settings, and for every input:

| Field | Range | Note |
|---|---|---|
| **Behind the bow (m)** | As for sonar | The antenna's place |
| **Right of centreline (m)** | As for sonar | The antenna's place |
| **Heading offset (°)** | −180 to 180 | Also set by alignment |
| **Clock correction (s)** | As for sonar | The hint says what it's for |

The hint matters, because a clock error looks like a heading error while the
ship turns. It reads: **Echoes that swing off the coast only while you turn need
a clock correction, not a heading offset.**

A remote endpoint has an address and, if it needs one, a token that goes in the
computer's secret store. An add-in shows its own options above these fields. An
add-in that hasn't been reviewed shows only **Review…**.

## Align with the chart

![The alignment steps in the Radar panel, and a map where the echoes have been turned 1.8 degrees from a faint saved copy](radar-overlay-mock-4-align.png)

**Align with the chart…** replaces the panel's content until it's saved or
cancelled. A card over the map was tried first and lost: it covered the western
coast, which is half of what has to be compared.

- Drag around own ship, use the buttons, or press the left and right arrow keys
  for 0.1° and Shift with them for 1°.
- A faint copy shows where the saved offset puts the echoes. **Show saved**
  switches to it alone.
- **Save** keeps the offset. **Cancel** or Esc goes back. **Reset to 0°** sets
  zero and still needs saving.
- The map's note reads **Aligning radar: not saved**, and the status bar **RADAR
  Not saved**.

It's available only with a live, current picture from a real radar. A change of
input, or the loss of heading or position, cancels it.

### Not hiding a fault

A position error, a wrong antenna position and a compass error can each look
like a turned picture on one side of the ship. Turning the echoes would make
that side fit and hide the fault. So:

- The echoes can't be moved (R9). Moving them would hide a position error
  completely.
- The steps ask for a fit **on both sides**, and say not to save when only one
  side fits (R10).
- Heading, course and position accuracy are in view, so a compass that
  disagrees with the course is noticed.
- Above 5°, **Save** needs a tick that the heading was checked another way.
- The offset changes only the radar. Own ship's heading, its symbol and other
  overlays stay as they were, so a compass error still shows there.
- The panel keeps the offset, its date and the heading source in view. If the
  heading source changes, it asks for a new check.

Rejected: matching two or three echoes to charted points. What's left over
after the fit would help to find a position error, so it's worth another look
once there's a real radar to test with.

## Map view

![A head-up map with the Map view flyout open below the compass](radar-overlay-mock-5-map-view.png)

One button under the compass shows **N UP**, **H UP**, **C UP** or **FREE**, and
opens a flyout (R11):

| Group | Choices |
|---|---|
| **At the top** | **North**, **Heading**, **Course** |
| **Follow own ship** | **Off**, **Keep in view** (as now), **Locked** |
| **More ahead** | **Off**, **Some**, **Most**. Needs **Locked** |

It sits with the compass because that's where people look to see which way is
up, and because the compass already belongs to each map. Own ship's existing
**Follow** buttons stay. They act on the active map and go between **Off** and
the last following choice.

It isn't called "look ahead". That name is already used for the check of depths
in front of own ship.

Rejected: three buttons in the tool column, which has no room, and putting
these in the **Own ship** panel, which isn't in view when the map turns.

| When | What happens (R12, R13) |
|---|---|
| The map is panned | Following stops and **Back to own ship** appears. It restores the earlier choice. Head up keeps turning the map |
| The compass is dragged | The map becomes **FREE**. Following goes on |
| The compass is double-clicked | North up, as now |
| Two fingers twist the map | Ignored in head up and course up, because it's easy to do by accident while zooming |
| Speed is below 1 kn | Course up holds its last direction, because course is unreliable |
| Heading or course is lost | After 5 seconds the map goes to north up. A message says so until it's dismissed or an orientation is chosen |
| Heading comes back | Nothing turns by itself. The message offers **Head up** |

Keeping the last rotation after heading is lost was rejected. The map would
still look head up, and be wrong as soon as the ship turned. The message in the
mock doesn't show the offer.

## Split map

![A head-up map with radar beside a north-up overview that shows the first map's outline](radar-overlay-mock-6-split.png)

| Each map has its own (R16) | Both maps share |
|---|---|
| Orientation | The switch and the input |
| Follow and **More ahead** | Opacity and colour |
| Whether radar is shown | Alignment |
| Notes on the map | **Radar overlay mode** |

The status bar gives the state for the map under the pointer, or else the active
one, and shows that map's number. It already does this for scale and depths.

**Shown in** has the same numbered buttons as datasets. It's in the panel only
while the map is split. Radar is shown in both maps at first, so that turning
on the switch never seems to do nothing.

The chart is portrayed once for both maps, so **Radar overlay mode** can't
differ between them. A map that hides radar still draws the chart in the same
order, which looks the same without echoes.

While the two views are linked, one map can follow own ship. The other takes
its centre from the link. Orientation isn't linked now, and stays that way.

A second opacity setting was rejected. It would be one more thing to check when
the two maps look different.

## First use

![The empty Radar panel, a panel with an unreviewed add-in, and two messages](radar-overlay-mock-7-first-use.png)

The empty panel (R17) lists the three things needed: a source, a position input
and a true heading. Many boats have no heading sensor, and it's better to learn
that before setting up a radar. **Try the simulator** is there, and everything
it draws is labelled.

An add-in that was just found is listed with **Review…**. It can't be chosen,
nothing starts, and there's no notification, as for sonar.

The first time a real radar's echoes are drawn, a message offers **Align with
the chart…**. It shows once for each input. Until it's aligned, the panel reads
**Not aligned yet**.

## The chart settings

**Radar overlay mode** now moves chart content between planes, and someone sets
it by hand. It becomes a choice of two (R14), with a line that gives the state
now:

- **Automatic**: on while **Radar overlay** is on.
- **Always on**: for checking the chart without a radar.

An off choice was rejected. With it, echoes would be drawn over buoys and the
safety contour while radar is shown.

People who have it on now get **Always on**, so their chart doesn't change.
Everyone else gets **Automatic**.

**Display controls** can already hide the **Over Radar** plane (R15). Today
that has little effect. With radar on, the plane holds coastlines, buoys,
wrecks and the safety contour, and a choice made months ago would remove them.
The panel warns for as long as it's so, with **Show Over Radar**. Turning it on
without asking was rejected, because it changes a setting the user made.

## Colours

![The same chart and echoes in Day, Dusk and Night, with swatches](radar-overlay-mock-8-colours.png)

| Palette | Echo | Against the chart's areas | Coastline against the echo |
|---|---|---|---|
| Day | `#0E7A5A` | 1.9 to 2.65 | 1.75 to 2.15 |
| Dusk | `#25806A` | 1.7 to 2.6 | 1.45 to 1.94 |
| Night | `#14523E` | About 1.6 | 1.1 to 1.2 |

These are WCAG contrast ratios for a full-strength echo at 70% opacity,
calculated and not measured on a display.

It's a trade. A darker echo shows better on water and hides the coastline drawn
over it. At night the coastline is hard to see on a strong echo, and lower
opacity helps.

The S-101 colours `RADHI` and `RADLO` were the obvious choice (R18). In Day,
`RADHI` has a ratio of only 1.1 to 1.3 against depth areas and land, and in
every palette it's the same green as a green buoy.

Rain uses nearly every hue, from green to purple, so no colour is unlike all of
it. Echoes are a darker blue-green than light rain, are speckled, and stop at
the ring. An amber echo, common on radar displays, was rejected: it's close to
heavy rain, own ship and the warning colour.

## Keyboard and screen readers

| Key | Action |
|---|---|
| Ctrl/⌘+Shift+R | Turn **Radar overlay** on or off |
| U | Next orientation: north, heading, course |
| Left, Right | Turn the echoes 0.1° while aligning. With Shift, 1° |
| Esc | Cancel alignment, or close **Map view** |

Neither new shortcut was found in the key handlers that were searched. That
needs a full check before they're used.

- The compass can now be used only with a pointer, and has no name. It becomes
  a control named **Compass**, where the left and right arrows turn the map 5°
  and Home goes to north up.
- The **Map view** button's name includes its value, such as **Map view: head
  up**.
- The panel's status is announced politely. The age of the last data isn't
  announced each second, only a change of state.
- Warnings have an icon and words as well as colour. Old sectors have dots and
  dashes.

## New text

Safety text needs a `Safety:` comment for translators. Text shown above and
already used for sonar isn't repeated here.

| Text | Where | Safety |
|---|---|---|
| **Radar: the picture from the ship's radar** | Activity bar tooltip | |
| **Radar overlay** | Switch | |
| **Off. Not connected.** | Panel status | |
| **Receiving from {0}** | Panel status | |
| **Range and gain are set on the radar.** | Panel | |
| **For comparing with the chart, not for avoiding collisions. Small or distant targets may give no echo.** | Panel | Yes |
| **No echo doesn't mean clear water.** | Tooltip of the status bar cell and the map's note | Yes |
| **RADAR**, **SIM**, **REC** | Status bar | Yes |
| **Off**, **Not shown here** | Status bar | Yes |
| **Hidden at {0}** | Status bar | Yes |
| **Not connecting**, **Connecting…**, **On standby**, **Nothing for {0}** | Status bar | Yes |
| **Own ship isn't live**, **No position**, **No true heading** | Status bar | Yes |
| **Part is old**, **Not saved** | Status bar | Yes |
| **Last received {0} ago.** | Status bar tooltip | Yes |
| **Radar hidden: map is at {0}** | Map note | Yes |
| **Radar hidden: own ship isn't live** | Map note | Yes |
| **Radar hidden: no position**, **Radar hidden: no true heading** | Map note | Yes |
| **Radar: not connecting**, **Radar: connecting…**, **Radar: on standby** | Map note | Yes |
| **Radar: nothing for {0}** | Map note | Yes |
| **Radar: {0}–{1} is old** | Map note, with bearings | Yes |
| **Radar simulated**, **Radar recorded** | **Not happening now** strip | Yes |
| **Simulated: made up, not measured** | Panel | Yes |
| **Recording: measured earlier, not now** | Panel | Yes |
| **Hidden: own ship is simulated, so real echoes would be in the wrong place.** | Panel | Yes |
| **Hidden: own ship has no current position.** | Panel | Yes |
| **Hidden: no true heading. Course isn't used, because a ship doesn't always point the way it moves.** | Panel | Yes |
| **Hidden on the map: its time is {0}, and radar shows only now.** | Panel | Yes |
| **Hidden in {0}: its time is {1}, and radar shows only now.** | Panel, split map | Yes |
| **The radar is on standby. Start it at the radar.** | Panel | |
| **Nothing received from {0} to {1} for {2}. That part is fading.** | Panel | Yes |
| **Turn the echoes until they fit the coast on both sides of the ship.** | Alignment | Yes |
| **If one side fits and the other doesn't, don't save. The position, the antenna's place or the compass is wrong, and turning the echoes would hide it.** | Alignment | Yes |
| **That's a large offset. I've checked the heading against another compass or a known bearing.** | Alignment | Yes |
| **Aligning radar: not saved** | Map note | Yes |
| **Not aligned yet** | Panel | Yes |
| **Check the radar against the coast** | First message | Yes |
| **Echoes that swing off the coast only while you turn need a clock correction, not a heading offset.** | Input editor | Yes |
| **Map view**, **At the top**, **Follow own ship**, **More ahead** | Flyout | |
| **N UP**, **H UP**, **C UP**, **FREE** | Button | Yes |
| **Heading lost. The map is north up.** | Map message | Yes |
| **Course lost. The map is north up.** | Map message | Yes |
| **Back to own ship** | Map button | |
| **Some chart content is hidden** | Panel | Yes |
| **Over Radar is off in Display controls. With radar on, that hides coastlines, buoys, wrecks and the safety contour.** | Panel | Yes |
| **On now, because the radar overlay is on.** | Chart display | |
| **SoundCharts only receives. It can't start, stop or adjust a radar.** | Empty panel | Yes |

## Open questions

1. **Watch** uses the radar icon now. Can it change, so that **Radar** has it?
   An eye icon is available in the same set.
2. Are 5° for a large offset and 5 seconds for a lost heading right? Both are
   judgements. Someone who uses radar at sea should check them.
3. Does the Night echo work on a dimmed display in the dark? The colours have
   only been calculated.
4. Should a radar recording be added as its own input, or come only with a set
   of recorded inputs, as now for sonar?
5. Is it acceptable that sonar inputs have switches and radar inputs have radio
   buttons? The difference is real, but the lists are next to each other.
