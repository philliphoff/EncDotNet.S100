# Own ship without GPS: placing and steering it

Status: design pass, round 1. Decisions settled (see the end); nothing here is built.
Board: "Own ship · design pass" on the Navigation & time page of the design
canvas.

Builds on [Steerable own-ship and "pirate mode"](steerable-own-ship.md),
[Own-ship vessel symbology](own-ship-symbology.md) and
[AIS inputs, vessels and close approaches](ais-traffic-ux.md).

## Why now

Own ship used to be decoration. Since the AIS work it's the origin of
everything the traffic features measure: distance and closest approach in the
Vessels panel, close-approach alerts, the TRAFFIC cell, Traffic ahead on a
route, and the NEW-within-distance filter for navigational warnings. SoundCharts
still has no position input, so every one of those features is only as good as
the user's ability to put the simulated own ship where they mean, point it,
and keep it there. Today that is hard.

## What we have today

Inventory from the code and a live run (Solent, UKHO S-101 trial cells,
2026-12-12).

| # | Area | Today |
|---|---|---|
| A1 | Turning it on | Only Settings › Vessels › "Show simulated own-ship position" (off by default). Vessels, TRAFFIC and Traffic ahead each have a "Show own ship" fix button that flips the same setting. The Layer stack has a second, independent `ownship` row. |
| A2 | Where it starts | Always the fixed seed 50.8° N 1.3° W (Solent), 090°, 5 m/s, moving. Nothing about its state is saved, so every launch starts there again. Turning it on elsewhere in the world draws it off-screen. |
| A3 | Placing it | No way in the UI. Only `set_own_ship` (MCP), `--own-ship-pos` (CLI, which doesn't turn it on) or Take the helm on an AIS vessel. `IOwnShipHelm.SteerToward` and `NudgeSpeed` exist but nothing calls them. |
| A4 | Helm panel | Activity-bar tab, only while own ship is on. Course (°T), Speed, Rate of turn (°/s) spinners; Port 5° / Stbd 5°; Hold/Resume; Steady; a readout of position, COG, SOG, heading. |
| A5 | Units | "Speed (kn)" edits metres per second: 5.0 in the field reads 9.7 kn below it. `set_own_ship` and `--own-ship-sog` are m/s too. |
| A6 | Ordered vs actual | The fields are overwritten from the live fix every 250 ms. During a turn the Course field changes under the user's cursor. On Hold the Speed field still shows the old speed while SOG reads 0.0. |
| A7 | Keeping it in view | No centre or follow mode, no course-up. Clicking the Own ship row in Vessels centres once, and only while an AIS input is loaded. It sails off the screen at 10 kn in a few minutes. |
| A8 | Map | Hull at true scale when big enough, else a disc; COG vector with arrowhead at the Vessels panel's vector time. Pickable; Object information shows no "simulated". No context menu, no drag, no keyboard. Blue on blue against deep water. |
| A9 | Take the helm | On AIS vessels in Object information and the Vessels detail. It copies the target's position, course, speed and size once and then dead-reckons; later reports are ignored. The tooltip and README say it keeps "updating as the target reports". The target is hidden while helmed. Release only from the Vessels detail. |
| A10 | Saying it's simulated | Vessels row ("Simulated · 040° · 11.0 kn"), alert toasts, Traffic ahead and the TRAFFIC tooltip. Not the Helm panel, the map, Object information or any status bar cell. |
| A11 | Routes | Traffic ahead treats own ship as on a route within the leg's cross-track limit (default 0.25 NM). Nothing steers along a route, and there's no XTE or next-waypoint readout. |
| A12 | Time | Own ship runs on the wall clock. Timeline scrubbing doesn't move it. Hold is the only way to pause; there is no way to look ahead. |
| A13 | Automation | `set_own_ship` only: no tool to read own-ship state, show it, take or release the helm, or set a turn rate. |

## What's wrong, in the user's words

1. "I turned it on and it isn't there." (A1, A2)
2. "I want it *here*, pointing *that way*." (A3)
3. "Is that 5 knots or 5 metres a second?" (A5)
4. "I typed 045 and it changed while I was typing." (A6)
5. "Where did it go?" (A7)
6. "I took the helm of that ferry but it's going somewhere else now." (A9)
7. "I want to see what traffic I meet if I run this route." (A11)

## Proposals

### P1. One switch, in reach, that puts it in view

- An **Own ship** button on the map's right rail, beside measure and routes.
  Click toggles it; its chevron opens the own-ship popover (P4).
- The Settings toggle stays as the same setting. The Layer stack row stops
  being a second gate: it mirrors the switch.
- Turning own ship on when its last position isn't in view puts it at the
  **centre of the view, held** (speed 0, course 000°), and says so in a toast:
  "Own ship placed at the centre of the view. Drag it or set a course to get
  under way." It never appears off-screen.

### P2. Remember it

- Position, ordered course and speed, turn rate, source and the followed
  route or vessel are saved and restored.
- On launch it comes back **held** at its last position, with its last
  speed remembered for Resume (see Q2). A restart never teleports it back to
  the Solent seed.

### P3. Place and steer it on the map

Own ship gets the same select-then-edit model as a route waypoint, so a stray
click can't move it.

- **Select** own ship (click it, or its row anywhere). Selected, it shows a
  ring, a **move handle** on the hull and a **vector handle** at the tip of the
  course vector.
- **Drag the hull** to move it. Course and speed are kept.
- **Drag the vector tip** to set course and speed together: the angle is the
  course, the length is speed × vector time. A label follows the cursor:
  "045° · 6.5 kn". Shift snaps to 5° and 0.5 kn.
- **Right-click the map** (own ship on): "Put own ship here", "Steer own ship
  toward here". Right-click own ship: Hold/Resume, Centre, Follow,
  Follow route…, Open own ship.
- **Keyboard** while own ship is selected: ←/→ course 1° (Shift 10°), ↑/↓
  speed 0.5 kn (Shift 5 kn), Space hold/resume, Esc deselects, Ctrl+Z undoes
  the last move or course/speed change.
- With own ship off, the context menu offers "Show own ship here", which turns
  it on at that point, held.
- **While shadowing an AIS vessel** (P7), waiting for it or dead-reckoning
  after losing it, the map can't move or steer own ship, matching the panel's
  greyed helm: the vessel's next report would put it straight back. Own ship
  can still be selected, but the vector handle is hidden, the hull doesn't
  drag, ←/→, ↑/↓, Space and Ctrl+Z do nothing, and right-clicking the chart
  offers nothing for own ship. Own ship's menu keeps Centre, Follow,
  Release NAME and Open own ship. Hull drag is off rather than asking
  "Release NAME and move own ship here?": a question in the middle of a drag
  breaks the gesture, and Release is one right-click away on the same hull,
  so the lock is the same as Track's (Q8) and needs no new prompt.

### P4. An Own ship panel instead of Helm

The Helm tab becomes **Own ship** (same place, same icon), always available;
with own ship off it shows one line and a "Show own ship" button. Top to
bottom:

1. **Header**: "Own ship", a SIMULATED chip and a ⋯ menu (Vessel
   dimensions…, Copy position).
2. **Source**, segmented: *Simulated* · *AIS vessel* · *Position input*.
   Position input is disabled with "No position input. Add one in Library ›
   Live feeds" until a GPS or NMEA source exists. AIS vessel shows the
   vessel's name, Start from it / Shadow it (P7) and Release.
3. **Steer by**, segmented: *Heading* · *Track* (follow the active route, P6). Held is the STOP engine order (P5a), not a mode.
4. **Position**: latitude and longitude fields in the user's format, a
   "Pick on map" button (crosshair cursor, Esc cancels) and Move to ▾ (centre
   of view, start of active route, selected waypoint, selected vessel).
5. **Ordered course and speed** (P5): Course °T and Speed kn, each with a
   small actual value beside it while they differ ("turning, 032°"). Port 5° /
   Stbd 5° and −/+ 1 kn buttons, with icons as well as words.
6. **Turn rate**: 1, 3 or 10 °/s, or Custom.
7. **Readout**: position, COG, SOG, heading, and when following a route, XTE,
   next waypoint, distance and time to it.
8. **Keep in view**: Centre once, Follow (re-centres when own ship nears the
   edge of the middle third), and, later, Course up (Q6).

### P5. Ordered course and speed, not live values

The fields hold what the user ordered; the ship converges on it.

- Typing 045 sets the ordered course. The ship turns toward it at the turn
  rate and the field stays 045.
- Port 5° / Stbd 5° change the ordered course by 5°.
- Hold sets the ordered speed to 0 and keeps the last speed for Resume; the
  Speed field shows "0.0 (held, 6.5 on resume)".
- The old "Rate of turn" spinner for a continuous turn is retired: a
  continuous circle is a course change you don't stop. Steady goes with it.

### P5a. Helm controls that feel like a ship

The Ordered block in P4 is drawn as bridge instruments rather than spinners:

- **Heading dial**: a head-up gyro-repeater card under a fixed lubber line,
  with an orange set-heading bug on the rim. Drag the bug or type in the
  centre. The map's vector-tip drag (P3) moves the same bug.
- **Autopilot keypad**: ◂10 ◂1 1▸ 10▸ change the set heading; port keys in
  red, starboard in green. ←/→ and Shift+←/→ are the same keys.
- **Engine telegraph**: a lever with detents STOP, D SLOW, SLOW, HALF, FULL.
  The knots for each order belong to the vessel and are set in
  Settings › Vessels beside its dimensions; −/+ trims by 0.5 kn. ↑/↓ move a
  detent and Space is STOP, so Hold becomes the STOP order and Resume returns
  to the order you left.
- **The ship answers**: SOG ramps to the order and the heading swings at the
  turn rate. Turn is Gentle, Standard or Hard, each a vessel rate of turn.
- **Rate of turn bar** in °/min, port red and starboard green.
- **Steer by** Heading or Track. Track (P6) greys the keypad and lever, the
  bug follows the leg and the bar shows cross-track error instead.
- Left out: a wheel and rudder angle (a heading bug says what you want), and
  astern orders.

### P6. Follow route

- From the Own ship panel's Mode, or a route's ⋯ menu "Own ship follows this
  route".
- Own ship starts at the nearest point on the route ahead of it if within the
  route's cross-track limit, otherwise it asks: "Start at WP 1" or "Join at
  the nearest point".
- It steers along the legs at each leg's passage speed (else the route
  speed), turns at waypoints at the turn rate, and holds at the last waypoint.
- XTE, next waypoint, distance and time to go show in the panel and the
  status cell. Traffic ahead starts reporting because own ship is now on the
  route.
- Built in #2015. The map follows the lever lock: in Track the arrow keys and
  Space do nothing, the vector handle is hidden and "Steer own ship toward
  here" isn't offered; moving the hull keeps Track and own ship steers back to
  the route. A course or speed ordered outside the panel (MCP, start from an
  AIS vessel) takes control back to Heading. At the last waypoint own ship
  stops held and steers by Heading again.
- Built in #2032: Track is saved with the rest of own ship's state. On launch
  own ship comes back held in Track on the same route (lever locked, XTE
  showing, status cell TRK); Resume sets off along it, joining as above. A
  route that no longer exists leaves it steering by Heading.

### P7. Two ways to use an AIS vessel

The current behaviour stays but gets an honest name, and the behaviour the
copy promised becomes a second option (see Q1).

- **Start from this vessel**: copies its position, course, speed and size
  once; you steer from there. This is what Take the helm does today.
- **Shadow this vessel**: own ship sits on the vessel and moves with each
  report until released or lost. Source shows "Shadowing NORTHERN PETREL".
  If the vessel is lost, own ship dead-reckons and the panel says "Lost
  3 min ago, dead-reckoning".
- Release is offered in the panel, Object information, Vessels and the
  context menu, not only Vessels.
- While shadowing, the map's gestures and keys don't steer own ship (see P3);
  Release first to take control. Start from leaves own ship steerable.

### P8. Say it's simulated where people look

- A compact status bar cell, about 115 px, because the status bar is
  crowded: the own-ship glyph, a source tag (SIM, TRK when following a route,
  AIS when shadowing) and two values: "057° 9.0 kn", "STOP 045°" or
  "XTE 0.03 S". Position, COG, SOG and the engine order are in its tooltip.
  Click opens the panel. In a narrow window it shrinks to the glyph and tag.
  Folding it into the TRAFFIC cell is an option.
- Object information on own ship shows "Simulated position" at the top.
- The selected own ship on the map gets a small SIM tag beside the hull. Not
  drawn when it isn't selected, so the chart stays clean.

### P9. Readable on the chart

The own-ship ink needs to separate from deep-water blue in Day: an orange
hull outline and vector (S-52 OWNSHP uses orange), and a white halo on the
pictogram. Dusk and Night follow the palette. Owned by the symbology note.

### P10. Automation follows the UI

- `get_own_ship`: source, mode, position, ordered and actual course and speed,
  turn rate, followed route or vessel, XTE.
- `set_own_ship` gains `sogKnots`, `mode` (`held`, `under_way`,
  `follow_route`) and `routeId`; `sog` in m/s stays.
- `show_own_ship {visible, atCentre?}`, `helm_vessel {mmsi, mode: start_from|shadow}`,
  `release_vessel`.
- `--own-ship-pos` turns own ship on.

## Out of scope

- A real position input (GPS, NMEA 0183/2000 RMC/GGA/VTG/HDT). P4 leaves room
  for it as a Source option; its own design comes with the input.
- Fast-forwarding simulated time (Q3).
- Route monitoring alarms (off-track, approaching waypoint, anti-grounding).
  P6 shows the numbers; alarms need a real position.
- Sounds.

## Slices

1. **Fixes**: speed in knots in the panel (A5); fields hold ordered values
   (P5); Take the helm copy matches its behaviour (A9); one gate (P1);
   placed at the centre of the view when off-screen (P1); state saved (P2).
2. **Map**: right-rail button and popover, context menu, select with move and
   vector handles, keyboard, undo (P1, P3).
3. **Own ship panel** with Source, Mode, Position and Pick on map; status bar
   cell; SIM in Object information (P4, P8).
4. **Follow route** with XTE and next waypoint (P6).
5. **Shadow** a vessel; Release everywhere (P7).
6. **Automation** (P10), landing with each slice where it can.
7. **Symbology** contrast (P9).

Slice 1 can go first on its own; 2 and 3 are independent of each other; 4
and 5 need 3.

## Decisions

Settled with the owner on 2026-12-12.

- **Q1. AIS vessels:** offer both. "Start from it" copies the vessel once
  (today's behaviour, renamed); "Shadow it" follows each report (P7, slice 5).
- **Q2. On launch:** own ship comes back held (STOP) at its last position and
  heading; Resume returns to the last engine order.
- **Q3. Faster than real time:** left out. Own ship runs on the wall clock.
- **Q4. Moving it on the map:** select first, then drag the hull or the
  vector tip.
- **Q5. Status cell:** its own compact cell, shown whenever own ship is on.
- **Q6. Course up:** later, with a real position input.
- **Q7. Engine orders:** the knots for D SLOW, SLOW, HALF and FULL belong to
  the vessel, set in Settings › Vessels; defaults 3, 6, 9 and 12 kn.
- **Q8. Speed in Track:** the lever is locked to the leg's speed; switch to
  Heading to take control.
