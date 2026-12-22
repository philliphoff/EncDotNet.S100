# Shore watch: VTS areas, close approaches between vessels and reporting points

Status: design settled (see Decisions). Watch areas, close approaches
between vessels, reporting points and the anchor watch (P1 to P5) are built;
the rest is tracked in
[#2040](https://github.com/philliphoff/EncDotNet.S100/issues/2040). Board:
"Shore watch · design pass" on the Navigation page of the design canvas.

Builds on [AIS inputs, vessels and close approaches](ais-traffic-ux.md),
[Own ship without GPS](own-ship-ux.md) and
[AIS tracking and add-ins](ais-tracking-and-addins.md).

## Why now

Every traffic feature so far measures from own ship: distance and closest
approach in the Vessels panel, close-approach alerts, the TRAFFIC cell and
Traffic ahead. A vessel traffic service (VTS) operator sits ashore. There's no
own ship. They watch every vessel in an area against every other vessel and
against the rules of that area: who has reported in, who is anchored where,
which pairs will meet too closely, and which vessels need extra attention.

The tracking library already does most of the arithmetic, and the charts
already carry most of the geography. What's missing is a way to say "watch
this water" without an own ship, and the places to show what that watch finds.

## What we have today

| # | Area | Today |
|---|---|---|
| T1 | All-pairs encounters | `EncounterAnalyzer.EvaluateAllPairs` exists in `EncDotNet.S100.Tracking` but no host calls it. `EncounterAlertTracker` already keys its state by `(ReferenceId, TargetId)`, with the 5-second dwell to alert and to clear. |
| T2 | Alerts in the viewer | `ITrafficAlertService` keeps one list of alerts, each keyed by one vessel's MMSI and measured from own ship. Acknowledge, mute and "closer than acknowledged" work per vessel. Acknowledgements don't survive a restart. |
| T3 | Watch area | `ISourceWatchArea` lets an attachment ask the AIS inputs for water outside the view. Today only own ship uses it: a 27.5 NM box around own ship. |
| T4 | Stationary vessels | Nav status At anchor or Moored marks a target stationary, and stationary vessels don't alert unless asked to. Nothing tracks where a vessel anchored or whether it moves from there. |
| T5 | Chart features | S-101 (2.0.0 and 2.1.0) has `VesselTrafficServiceArea`, `RadioCallingInPoint` and `AnchorageArea`. S-127 2.0.0 has `VesselTrafficServiceArea` (consisting of `RadioCallingInPoint`, `RadarRange` and `SignalStationWarning`), `ShipReportingServiceArea` and `RadioCallingInPoint` as a point or a curve, with `communicationChannel`, `callSign`, `trafficFlow`, `orientationValue`, `categoryOfVessel` and `categoryOfCargo`. S-57 cells reach the viewer as S-101, so their reporting points and anchorages come along. The viewer draws all of them and does nothing else with them. |
| T6 | Vessel notes | None. A vessel can be muted for up to 2 hours; there's no tag, note or highlight that lasts. |

## What's wrong, in an operator's words

1. "There's no own ship here. I want to watch the whole port." (T2, T3)
2. "Tell me when *those two* are going to get close, not when something gets
   close to me." (T1, T2)
3. "I only cover the inner harbour. Sector 2 is my colleague's." (T3)
4. "Who's crossed the calling-in point and hasn't called me yet?" (T5)
5. "That tanker has been dragging for ten minutes and nobody noticed." (T4)
6. "That's the one with the dangerous cargo. I need to see that at a glance,
   all shift." (T6)

## Proposals

### P1. Watch an area instead of (or as well as) own ship

- A **watch area** is a polygon the viewer keeps asking the AIS inputs for,
  whatever the view shows, through the same `ISourceWatchArea` seam own ship
  uses. Close approaches between vessels, reporting points and anchor watch
  (P3 to P5) all apply inside watch areas only.
- Watch areas come from two places:
  - **From the chart.** Pick a VTS area, ship reporting service area or
    anchorage on the map, or in Object information, and choose **Watch this
    area**. The watch area keeps its geometry and a link to the feature it
    came from (dataset, feature id), and is named after the feature.
  - **Drawn.** **New area** in the Watch panel's Areas tab (and its
    "Nothing watched" state) starts drawing on the map. Drawing is part of
    the watch, not a map tool, so the right rail gets no button for it. While
    the Watch panel is open, the map's context menu also offers **Draw watch
    area here**. Drawing shows a Done / Cancel strip, as route editing does.
    The drawn polygon has vertex handles, and **Edit** on an Areas row
    reshapes it later.
- Every watch area has a name and a colour, and can be split into **sectors**:
  further polygons drawn inside it, or other areas grouped under it. S-127
  doesn't model sectors, so the operator defines them.
- **My sectors.** The operator ticks the sectors they cover. Alerts and
  reporting items outside those sectors are still shown, quietly (grey,
  uncounted), so a hand-over between colleagues loses nothing.
- Watch areas are saved with the user's settings and come back on launch.
  They aren't datasets and don't appear in the Library.
- The map draws watch areas as a thin outline in their colour, with the
  sector names along the inside of their edges. Drawing them can be turned off
  in the Layer stack.

### P2. A Watch panel

A new activity-bar panel, **Watch**, next to Vessels, shown whenever AIS is
on. Vessels stays the list of everything heard. Watch is the list of
what needs the operator. It has four tabs:

| Tab | Shows |
|---|---|
| **Encounters** | Close approaches between pairs of vessels (P3) |
| **Reports** | Reporting-point crossings waiting for an answer (P4) |
| **Anchored** | Vessels at anchor, with drag and placement warnings (P5) |
| **Areas** | Watch areas and sectors, My sectors, limits per area (P1, P3) |

- The tabs are the panels' usual segmented tabs (`TabControl.segmentTabs`
  in `PanelStyles.axaml`), as in Routes › Check, Datasets and Legend.
- The tab headers carry counts of new items, as the Findings tab of a route
  check does. The activity-bar badge counts
  new encounters plus overdue reports plus dragging anchors, in My sectors
  only.
- A row selects the vessel(s) on the map and in Vessels. Double-clicking a
  row centres the map on it.
- A filter at the top limits every tab to one sector or tag (P6).

#### Watch, Vessels and Navigational warnings

Three panels, one rule each:

| Panel | Holds | Comes from | Time | What the user does |
|---|---|---|---|---|
| **Navigational warnings** | Messages someone published (S-124) | Authorities, as datasets or feeds | Hours to weeks; follows the view time | Reads, finds on the map, marks seen |
| **Vessels** | Every vessel heard, and own ship's close approaches | AIS inputs | Now | Looks up, selects, follows |
| **Watch** | Things vessels did or are about to do in the watched water | Computed by the viewer from AIS and the watch areas | Now; seconds to minutes | Answers each one: acknowledge, reported, mute, ignore |

- **A published message is a warning; something a vessel does is a watch
  item.** A warning that has an area (a firing range, a wreck, a closure) can
  later become the geometry of a watch rule, such as "alert when a vessel
  enters it", and that alert goes in Watch, linked back to the warning.
- Own-ship close approaches stay in Vessels. Close approaches between
  vessels are in Watch. Both stay in the one `ITrafficAlertService` list, so
  the toast and the TRAFFIC cell show both.
- The Areas tab says how many warnings are in force inside each watch area,
  and opens Navigational warnings filtered to that area (a new filter: the
  panel has none by area today). Watch doesn't list
  warnings itself.
- Watch avoids the word "warning" in its labels, so the two panels don't
  read as the same thing.

### P3. Close approaches between vessels

- For every watch area, the viewer evaluates all pairs of moving vessels with
  `EvaluateAllPairs` once a second and passes the results through one
  `EncounterAlertTracker` per area, so the dwell and clearing rules match
  own-ship alerts exactly.
- **Which pairs count.** A pair counts when its predicted closest approach
  falls inside the watch area. Two vessels passing outside it don't count,
  even if one of them is inside now.
- **Limits per area.** Each watch area has its own limits, chosen from the
  presets in [the AIS note](ais-traffic-ux.md#decisions) (Harbour, Standard,
  Coastal, Custom). A new area drawn over a harbour starts at Harbour.
- **Quiet pairs.** Some pairs are close on purpose: a tug and its tow, a
  pilot boat alongside, a bunker barge. The operator can **Ignore this pair**
  until either vessel leaves the area, or for a set time. AIS ship types for
  towing, pilot, tug and port tender (31, 32, 50, 52 and 53) close to a vessel
  of another type are quiet by default, with a setting to turn that off.
- **Rows** read like the own-ship alerts but name both vessels:
  "SEA SPRITE ↔ NORDIC STAR · 0.12 NM in 7 min · crossing". Same responses
  as own-ship alerts: Acknowledge, Mute, and closer-than-acknowledged. A
  response belongs to the pair.
- **Map.** Each vessel of a pair gets a ring, and a thin line joins their
  predicted positions at closest approach, labelled with the distance and
  time. Selecting the row brings both vessels' course vectors up to the
  closest-approach time, even if vectors are off.
- **Geometry, not rules** still holds: "crossing", "head-on",
  "overtaking", never "give way".

### P4. Reporting points

- Every `RadioCallingInPoint` inside a watch area becomes a **reporting
  line**. One with a curve geometry uses its curve. One with a point
  geometry becomes a line through the point, across `orientationValue` where
  it's given, half a nautical mile each side by default. The operator can
  drag the ends. Operators can also draw their own lines.
- A vessel crossing a reporting line, in a direction its `trafficFlow` allows,
  makes a **report item**: vessel, line, direction, time, and the channel and
  call sign to expect. The item stays **Due** until the operator marks it
  **Reported** or **Not required**.
- A Due item becomes **Overdue** after a time set per line (default 5
  minutes). Overdue is counted on the badge and outlined on the map. It isn't
  a toast: it's a reminder, not a danger.
- **Who must report.** Each line has a rule: all vessels, or vessels at
  least a given length, plus included AIS ship types. It starts from the
  feature's `categoryOfVessel` and `categoryOfCargo` where they map to AIS
  values, and can be edited.
- The map draws reporting lines with the chart's own calling-in symbol at the
  middle, in grey when nothing is due, amber with a count when something is,
  and outlined red when overdue.
- A **traffic log** keeps every crossing, area entry and area exit for the
  session, with the operator's answer and the time they gave it. It can be
  exported as CSV from the Reports tab. Like acknowledgements, it doesn't
  survive a restart in this round.

### P5. Anchor watch

- A vessel in a watch area that reports At anchor, or that stays under
  0.5 kn for 5 minutes outside a berth, gets an **anchor position**: where it
  was when that began. Its **swing circle** has a radius of its length plus a
  scope allowance (default 0.1 NM), which the operator can edit per vessel.
- **Dragging.** Outside its swing circle for 60 seconds while still reporting
  At anchor or still slow. This is an alert, like a close approach, with a
  toast.
- **Outside an anchorage.** Anchored, but not inside any S-101
  `AnchorageArea`. A notice in the Anchored tab, not an alert.
- **In the fairway.** Anchored inside a traffic separation scheme lane or
  fairway, and not inside an anchorage: charts put anchorages inside harbour
  fairways (Charleston's Commercial Anchorage A). An alert.
- The map draws the swing circle as a dashed ring and the anchor position as
  a small anchor glyph, only for vessels in the Anchored tab, so a busy
  anchorage doesn't fill with rings. Selecting a row shows that vessel's ring
  even if they're turned off.

### P6. Tags and notes on vessels

- Any vessel can carry **tags**: Dangerous cargo, Deep draught, Pilot
  required, Tow, Watch, plus the operator's own. A tag has a colour and a
  short label.
- **Automatic tags** from AIS: Dangerous cargo from ship types with hazard
  categories (x1 to x4), Deep draught above a set draught, Tow from nav status
  and ship type. The operator can turn each automatic tag off.
- A **note** is free text on a vessel, shown in Object information and on
  hover.
- Tagged vessels get a coloured halo on the map and their tag labels next to
  the name label. Tags are chips on Vessels and Watch rows and are filters in
  both panels.
- Tags and notes are kept per MMSI and survive a restart, unlike
  acknowledgements and mutes. An **Expires** option (end of shift, 12 hours,
  never) keeps the list from growing forever.

### P7. Status bar

While a watch area exists, the TRAFFIC cell measures the watch instead of own
ship: "2 encounters · 1 report overdue". With own ship on as well, it shows
own ship's count first, then the watch: "Own ship 1 · Watch 3". Its tooltip
breaks the count down by sector.

### P8. Automation

MCP tools, landing with their slices: `list_watch_areas`,
`add_watch_area` (from a feature id or a polygon), `list_encounters`,
`list_reports`, `answer_report`, `list_anchored`, `tag_vessel`. The Watch
panel's controls get automation ids under `Watch.*`.

## Where the logic lives

Everything that another host could use is in a library. The CLI's MCP
session, a headless monitor or another app built on these packages could all
use it. The viewer keeps only what is about this user and this screen.

| Piece | Home | Viewer only? |
|---|---|---|
| Watch area and sector model (polygon, sectors, limits, reporting lines, quiet-pair rules) | `EncDotNet.S100.Tracking`, namespace `EncDotNet.S100.Tracking.Watch` | No |
| Point-in-polygon and segment crossing on geographic positions | Promoted to `EncDotNet.S100.Core`; `Navigation`'s internal `PlanarGeometry` moves onto it | No |
| Close approaches in an area: all pairs (the existing spatial-grid broad phase), the closest-approach-inside-the-area test, the tighter limits where areas overlap, quiet pairs, one alert state per pair | `Tracking.Watch` (`AreaEncounterMonitor`), built on `EncounterAnalyzer.EvaluateAllPairs` and `EncounterAlertTracker` | No |
| Reporting lines: line from a point and orientation, crossing detection with direction against `trafficFlow`, who must report, Due / Overdue / Reported / Not required, the traffic log and its CSV form | `Tracking.Watch` (`ReportingLine`, `ReportingMonitor`, `TrafficLog`) | No |
| Anchor watch: anchor position, swing circle, dragging, outside an anchorage, in a fairway | `Tracking.Watch` (`AnchorWatch`), given anchorage and fairway polygons | No |
| AIS-derived facts: hazard category from ship type, tug / pilot / towing classes, deep draught | `EncDotNet.S100.DynamicSources.Ais` (`AisShipType`, `AisShipTypeClass`) | No |
| Watch features from charts: VTS areas, ship reporting service areas, calling-in points, anchorages, fairways and TSS parts from S-101 (and S-57 through it) and S-127, with `categoryOfVessel` / `categoryOfCargo` mapped to AIS ship types | `EncDotNet.S100.Datasets.Pipelines`, beside the route check's catalogue adapters | No |
| MCP tools (P8) | `EncDotNet.S100.Mcp`, over the library types, so the CLI host can offer them too | No |
| Saved watch areas, My sectors, tags and notes; acknowledgements and mutes; the Watch panel, map drawing and TRAFFIC cell | Viewer | Yes |

`TrafficAlert` gets a subject that is one vessel (own ship) or a pair (watch),
and a reference to the watch area. Own-ship and watch alerts stay in one
`ITrafficAlertService` list, per the decision "One list of alerts".

## Engineering notes

- **Cost.** All pairs is quadratic: 300 moving vessels make about 45,000
  pairs a second. `EvaluateAllPairs` already rejects distant pairs with a
  spatial grid at the broad-phase range (`EncounterThresholds.BroadPhaseRange`).
  `AreaEncounterMonitor` gets a benchmark, and the synthetic NMEA feed is the
  live check.
- **Watch areas and subscriptions.** Each watch area adds its bounding box to
  `ISourceWatchArea`. A watch is never zoom-gated, so the rules of
  [AIS zoom-gated subscription](ais-zoom-gated-subscription.md) need a check
  for large areas.
- **Reporting lines from points** are built by `ReportingLine` from the
  feature's position and `orientationValue`. They belong to the watch area,
  not to the chart data.
- **Palettes.** The watch-area outline colour is checked against the Dusk and
  Night palettes.

## Out of scope

- Traffic separation scheme rules (wrong-way, crossing angle), speed limits,
  live under-keel clearance per vessel and traffic forecasting. These are the
  next proposals, and reuse the watch areas defined here.
- S-212 traffic clearances and other messages to ships.
- Radar targets, record and replay, and sharing a watch between operators.
- Keeping the traffic log after a restart (Q5).
- Sound (Q6).
- Changes to the Navigational warnings badge.

## Slices

Library slices come first in each pair and are reviewed on their own.

1. **Geometry in Core**: point-in-polygon and segment crossing on geographic
   positions; `Navigation` moves onto them.
2. **Watch model and chart features**: `Tracking.Watch` areas, sectors and
   limits; the Datasets.Pipelines adapter that finds watch features in S-101
   and S-127 (needs 1).
3. **Watch areas in the viewer**: Watch panel shell (shown whenever AIS is on,
   segmented tabs), Areas tab, "Watch this area", New area / Edit / context
   menu drawing, sectors and My sectors, saved, subscribed whatever the view,
   Layer stack entry (P1, P2; needs 2).
4. **Encounters between vessels, library**: `AreaEncounterMonitor` over
   `EvaluateAllPairs`, closest-approach-in-area, overlap rule and quiet pairs, plus a
   benchmark (P3; needs 2).
5. **Encounters between vessels, viewer**: pair-keyed `TrafficAlert`,
   Encounters tab, map rings and line, TRAFFIC cell states (P3, P7; needs 3
   and 4).
6. **Reporting points, library**: `ReportingLine`, `ReportingMonitor`,
   `TrafficLog` with CSV (P4; needs 2).
7. **Reporting points, viewer**: Reports tab, reporting lines on the map
   (dashed when made from a point), traffic log export (P4; needs 3 and 6).
8. **Anchor watch**: `AnchorWatch` in the library, then the Anchored tab and
   swing circles (P5; needs 3).
9. **Tags and notes**: automatic-tag facts in `DynamicSources.Ais`, then
   tags, notes, halos and filters in the viewer (P6). Independent of the rest.
10. **Navigational warnings by area**: an area filter in that panel's own
    filter row, which Watch › Areas also sets (P2; needs 3).
11. **Automation**: MCP tools in `EncDotNet.S100.Mcp`, landing with each slice
    where they can (P8).

## Decisions

Settled with the owner on 2026-12-13, against the "Shore watch · design pass"
board.

- **Q1. Own ship and a watch at once:** yes. Two kinds of alert in one list.
  Own-ship close approaches stay in Vessels; close approaches between vessels
  are in Watch.
- **Q2. Where it lives:** a separate Watch panel, distinct from Vessels and
  Navigational warnings as set out under P2. It's in the activity bar whenever
  AIS is on, so "Nothing watched" has a home, and it uses its own radar-sweep
  icon.
- **Q3. Which pairs count:** a pair whose closest approach falls inside the
  watch area. Where areas overlap, the pair is listed once, with the tighter
  limits.
- **Q4. Reporting lines from a point:** half a nautical mile each side,
  across `orientationValue`, with end handles. Lines made this way are
  dashed; lines from the chart are solid.
- **Q5. Traffic log:** not kept after a restart in this round.
- **Q6. Sound:** none for now.
- **Q7. Quiet pairs:** tug, pilot, port tender and towing pairs are quiet by
  default, with a setting to turn that off.
- **Sectors.** With no sector ticked, the whole area is the operator's. Other
  sectors' items show grey on the map and in the panel, and aren't counted.
- **Drawing** starts from the Watch panel (New area, Edit) or the map's
  context menu while Watch is open. There's no right-rail button.
- **Tabs** are the panels' segmented tabs, compact if four don't fit, with a
  count only above zero.
- **Colours.** The TRAFFIC cell is amber when the only items are overdue
  reports. Tag colours leave out alert red and amber and the watch-area
  colours: Dangerous cargo is teal, coded DG.
- **Order.** Encounter rows list the vessel in the operator's sector first.
- **Anchorages.** "Outside an anchorage" uses S-101 (and S-57 through it)
  `AnchorageArea`. S-127 has none.
- **Wording.** The link to Navigational warnings in Watch › Areas is the one
  place Watch says "warning".
- **Shared logic.** Calculations live in the libraries whenever another host
  or library client could use them (see "Where the logic lives").
