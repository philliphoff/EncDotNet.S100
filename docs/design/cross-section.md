# Depth cross section

> Status: **Built** (2026-12-18,
> [#2124](https://github.com/philliphoff/EncDotNet.S100/issues/2124)), except
> the note for the lowest level over a period (D15). §9 lists what differs from
> the decisions below. To use it, see
> [Depth cross sections](../cross-section.md).

A cross section shows the depth along a line between two points on the map,
such as across a narrow channel, with the water surface at the view time. As
the view time moves, the surface rises and falls, and SoundCharts says how much
of the line is deep enough.

![The Cross section tab at high water: the channel on the map with 167 m of the line highlighted, and below it the section, the tide curve and the navigable width over the day](cross-section/cross-section-tab.png)

*The tab as designed, from the prototype. All data is synthetic.*

The mocks are the **Cross section · design pass** board on the
*Navigation & time* page of the SoundCharts design canvas
(<https://claude.ai/artifact/2hWbgQ9wKM1gC2gM51mSCs>): placement (A1–A4), time
(B1–B4), a working prototype (C), the parts of the section (D), awkward states
(E1–E12) and the recommendation (F). Where this note and the board differ, this
note is right; §7 lists the differences.

## 1. Problem

SoundCharts can answer "how deep is it here?" and "does my route have enough
water?", but not "how wide is the deep part, and when?":

| Today | Answers | Doesn't answer |
|---|---|---|
| The **Depth** card in Object information | Depth at one point, and over time | What the water is like to either side |
| The **Clearance** tab | Depth and under-keel clearance along a checked route | Anything across the route; it needs a route with a draft |
| Chart-wide water level adjustment | Which water is deeper than the safety contour | The width in metres, or the other times of the day |
| The MCP `sample` tool with a `polyline` | Depths along a line at one time | It has no view in SoundCharts and no width |

Pilots, people planning a passage and vessel traffic service (VTS) staff ask
the width question at narrow, tidal places: whether a vessel fits, whether two
can pass, and when the channel opens and closes.

## 2. Constraints

- **One answer everywhere.** For the same point and time, the section, the
  route check, the **Depth** card and the `sample` tool must give the same
  depth and water level. The section reads the same `IChartedDepthSource` and
  `IWaterLevelSource`, and applies no rule of its own.
- **Not every depth is a survey.** S-102 is a surveyed grid. An S-101 depth
  area only gives a minimum and a maximum for the whole area, so it has no
  slope to draw.
- **Water level has limits.** It's refused on a different vertical datum, and
  it's never held past the first or last time step
  ([Chart-wide water level adjustment](chart-wide-water-level-adjustment.md)
  §2). Tide predictions are the astronomical tide only.
- **The chart can lag.** With water level adjustment on, redrawing the chart
  for a new time can take several seconds
  ([#1863](https://github.com/philliphoff/EncDotNet.S100/issues/1863)). The
  section can't wait for it, and can't hide the difference.
- **One dock tab shows at a time.** A section in the bottom dock hides the
  Timeline.
- **Decision support, not decision.** A width is easy to over-trust, so what it
  leaves out has to be shown with it (D7, D9, D10).

## 3. Decisions

### The line

**D1. A new map tool, Cross section.** It sits after Range & bearing in the map
toolbar. `Cmd/Ctrl+D` toggles it; nothing in the viewer uses that today. The
first click places A and the second places B. The section draws while B
follows the pointer. `Backspace` removes the last point and `Esc` leaves the
tool, as in Measure.

**D2. The line stays editable.** A and B drag, and dragging the middle moves
the whole line, for example along the channel. Both positions can be typed in
the tab, with the parser Measure uses (`LatLonFormatter.TryParse`). **Swap
ends** mirrors the section. A is always on the left of the section, and both
letters show on the map and the section, so left and right can't be confused.

**D3. One section at a time.** It stays on the map when another tool or tab is
used, until it's closed. With the map split, the line is drawn in every pane,
as a measurement is ([Split map](dual-map/dual-map-design.md) D12), and each
pane highlights the width at its own time.

### The tab

**D4. A Cross section tab in the bottom dock, next to Clearance.** The tab
shows only while there's a section. Placing B opens the dock on it, and
closing the section goes back to the tab that was showing before. If placing B
would leave the line behind the dock, the map pans to show it.

The dock takes about 45% of the map's height at the default 1100 × 700 window,
against 30% of its area for a card. That's the cost of never covering the water
being asked about. The section is one self-contained view, so a separate window
can host it later.

**D5. The plot reads like the Clearance profile.** Elevation is up, relative to
chart datum (CD), with the seabed filled below. The seabed never moves. The
water surface, the keel line and the needed-depth line move together. Dotted
lines mark high and low water for the day shown, so the range and the drying
banks are visible without changing the time. A drawn line always has its value
written beside it.

**D6. The vertical stretch is always stated.** Heights are drawn larger than
distances, typically 10 to 15 times, which makes slopes look far steeper than
they are. The corner of the plot says so, such as `Vertical ×12`.

### The width

**D7. The headline is the navigable width.** It's the longest single stretch of
the line where charted depth plus water level is at least the needed depth.
Other stretches are listed beside it, and are never added up: a vessel can't
use two channels at once. The same number appears in the tab, on a bracket over
the section, and on the highlighted part of the map line.

The width is measured along the line. A line 20° off square to the channel
overstates it by 6%. The tab shows the line's length and bearing, and the
tooltip on the width says this.

**D8. The needed depth comes from the active route, and is always shown.** With
an active route that has a draft, it's the leg's draft, plus squat and required
under-keel clearance (UKC). The leg is the one the line crosses, or the route's
deepest leg when it crosses none. Otherwise it's the mariner's **Safety Depth**.
Values typed in the tab apply to this section only, are marked as changed, and
can be reset.

Every width is shown with the depth it was measured against. The needed depth
never changes because the water level is missing or refused: the same vessel
needs the same water.

**D9. Uncertainty is shown, not subtracted.** The S-102 uncertainty is a band on
the seabed, and the source line gives its value. The headline doesn't allow for
it, to match Clearance. The width's tooltip gives the width with the
uncertainty taken off. In the mock's channel, ±0.3 m turns 141 m into 135 m.

**D10. Charted dangers near the line are marked.** The depth sources behind the
section don't include wrecks, obstructions or rocks, so a stretch could look
clear with a wreck in it. Dangers within 50 m of the line are drawn on the
section at their distance from A. A danger's depth follows the route check's
rule (`ChartCheck`): its charted sounding, otherwise the default clearance depth
S-101 gives it, unless it reaches the surface. The water level is added to it as
to any other depth. One of unknown depth is drawn at the full height of the plot.
A danger that's too shallow, or of unknown depth, splits the stretch it stands
in. The width's tooltip gives the 50 m reach.

**D11. An optional needed width.** The field starts empty. With a value, the tab
lists when the line is at least that wide, such as `100 m or more 08:40–16:50`,
and offers the next such time when it isn't wide enough now.

### Time

**D12. The section uses the app's view time.** There's no separate section time.
Moving it moves water levels, currents, weather and the Timeline, and leaves
Live, as dragging the Timeline does. **Go live** or `N` returns. The time HUD
stays on the map.

**D13. The tide curve sits beside the section, on the same height scale.** The
water surface runs straight across to its point on the curve, so the two plots
explain each other. Dragging along the curve, or clicking a high or low water
mark, changes the view time. With the curve focused, the arrow keys move one
step, `Page Up` and `Page Down` one hour, and `Home` and `End` go to the ends.
Below the curve, the navigable width is plotted over the same day, which shows
when the channel is wide enough.

The curve covers the calendar day that contains the view time, in the user's
**Local** or **UTC** setting. It's read at the line's deepest charted point. The
section itself reads the water level at every sample, since a grid can slope
along a long line.

**D14. The section doesn't wait for the chart.** It follows a drag at once.
While the chart still shows another time, the tab says so (`Chart still shows
09:40`), using `ChartAdjustmentState.AppliedTime`. The **DEPTHS** indicator keeps
naming the time the chart really shows.

**D15. When the chart isn't adjusted, offer to adjust it.** Water level
adjustment is off by default. The highlighted width can then cross water the
chart shades as too shallow. A note beside the line says the section includes
the water level and the chart doesn't, with a **Show on chart** button that sets
**Water level adjustment** to **At view time**. The section never changes the
setting by itself. When the setting is the lowest level over a period, the note
says that instead. That mode isn't in the viewer yet, so neither is its note.

### Missing and weak data

The rule is to never draw or count what isn't known, and to say why in words.

| State | What the section does |
|---|---|
| **D16. S-101 depth areas only** | Draws a step for each area: solid at its minimum depth, hatched down to its maximum. Steps are never joined into a slope. The width uses the minimum depth and reads "at least" (`≥ 80 m`), with "from depth areas · lower confidence". |
| **D17. No depth on part of the line** | Hatches and labels the gap. A stretch stops at its edge and reads "at least". A point whose only depth is a nearby sounding counts as a gap, because one sounding up to 250 m away doesn't describe the seabed there. Land with no height reads "Land". |
| **D18. No water level, or a different vertical datum** | Draws charted depths only and leaves out the surface and the tide curve. The width is at chart datum for the same needed depth (D8), and the header gives the reason, such as `S-104 on another datum · water level not applied`. Where a datum isn't declared, the level is applied and marked **Datums not confirmed**, as in Clearance. |
| **D19. View time outside the data** | Draws the seabed with no surface and no width. A button goes to the nearest time with data, and says which time that is. |
| **D20. Tide predictions only** | Draws the surface and curve dashed, with **Predicted** beside the width, and names the station and its distance. The source line says wind, pressure and river flow aren't included. |

A width of zero is a result, not an error. It reads `0 m`, with how much water
is missing. No state depends on colour alone: the width has a bracket and a
number, a prediction is dashed, and a gap is hatched and labelled.

## 4. Where the code goes

The calculation is a library feature, so the `s100` tool and the MCP server can
use it without the viewer.

**`EncDotNet.S100.Navigation`** gets a `CrossSection` in two halves, like
`PassageDepthProfile` and its evaluation in the clearance check:

1. **Build**, once per line. Samples the line at the finest S-102 cell size
   that overlaps it (`FinestGridSpacingMeters`), keeps the `ChartedDepth` and
   the `IWaterLevelSeries` list for each sample, and finds the dangers
   (`IRouteChartSource.FeaturesInCorridor`, kind `Danger`, with the finest-cell
   rule `ChartCheck` applies). Points that share a series share its reads.
   Without S-102, samples are 5 m apart. A line gets at most 2,000 samples, and
   the tab states the spacing when that limit makes it coarser than the data.
2. **Evaluate**, for a time and a needed depth. Resolves each sample with
   `WaterLevelSnapshot.Resolve`, as the clearance check does, and returns the
   surface, the stretches and the reasons for any gap. It reads no dataset
   again, so moving the time is cheap. The width over the day is the same
   calculation at each step.

A stretch runs from its first deep-enough sample to its last, and the width is
rounded down to a whole metre. It's never extended towards a sample that's too
shallow, so sampling can't overstate it by itself.

**`EncDotNet.S100.Viewer`**:

| Part | Follows |
|---|---|
| `CrossSectionTool` (`IMapTool`) and its state and overlay | `RangeBearingTool`, `RangeBearingState`, `RangeBearingOverlayLayer` |
| `CrossSectionService`: the current line, the built section and the evaluation for each map's time | `PassageCheckService` |
| `CrossSectionViewModel` and `CrossSectionView`, in a bottom dock tab shown only while there's a section | `ClearanceViewModel`, `CheckModeVisibilitySource` |
| Time | `MapTimes.SetTime` and `GoLive`, for the active map |
| Sources | `RouteCheckSourceCache`, shared with the route check and the chart adjustment |

The section is built off the UI thread and rebuilt when the line or the loaded
datasets change. A result for an older line is dropped.

**Agents and accessibility.** Viewer tools set, read and clear the section, as
the measure tools do. The tide curve is a slider to assistive technology: its
name is "Tide", and its value is the time and the water level. The current
width, needed depth and time are in text, not only in the drawing.

## 5. Alternatives rejected

- **A card over the map (A1).** It's the lighter option and takes less map, but
  a card wide enough to read covers the channel, and panning can put the line
  under it.
- **The dock split between the section and the Timeline (A3).** It keeps every
  layer's lane visible, but each half is too narrow in a small window, and the
  dock would have to show two tabs at once.
- **A separate window only (A4).** It suits a second screen, but on one screen
  it gets lost behind the chart. It's a later addition to the tab.
- **The time HUD alone (B1).** Stepping doesn't show when high water is.
- **A tide strip under the section (B2).** It puts a time axis directly below a
  distance axis, as if the two lined up.
- **Dragging the water surface (B4).** The same height occurs twice in each
  tide, so SoundCharts would have to guess the time.
- **A separate time for the section.** The section and the chart beside it would
  disagree for no visible reason.
- **Falling back to the safety depth when the water level is refused.** The first
  mock did this. The needed depth went from 11.0 m to 8.0 m, so 0 m of
  navigable width became 131 m.
- **Interpolating between S-101 depth areas or soundings.** It would draw a
  seabed nobody surveyed.

## 6. Slices

All five are merged.

1. **Library** ([#2130](https://github.com/philliphoff/EncDotNet.S100/pull/2130)). `CrossSection` in `EncDotNet.S100.Navigation`: build, evaluate,
   stretches and dangers, with unit tests.
2. **Tool and tab at one time** ([#2142](https://github.com/philliphoff/EncDotNet.S100/pull/2142)). The line, the section, the width and the
   states in D16–D20, following the time HUD.
3. **Tide curve** ([#2144](https://github.com/philliphoff/EncDotNet.S100/pull/2144)). Dragging, high and low water, the width over the day and the
   needed width.
4. **Chart agreement** ([#2145](https://github.com/philliphoff/EncDotNet.S100/pull/2145)). The lag notice, **Show on chart** and split maps.
5. **Agents.** `sample_cross_section` in both MCP hosts
   ([#2141](https://github.com/philliphoff/EncDotNet.S100/pull/2141)), and the
   SoundCharts tools with slice 2. There's no `s100` command, because no
   scripting use was found for one.

Later, in no order: a separate window, a vessel outline at its beam and draft,
starting from a measurement or square to a route leg, sweeping along a route,
comparing two times, overhead clearance where a bridge crosses, S-111 current
across the line, playing through the day, and export.

Tests that matter most:

- The depth and water level at a sample equal the clearance check's for the same
  point and time.
- A water level below chart datum narrows the width.
- The needed depth is unchanged when the datum differs or there's no water
  level (D8).
- A stretch isn't carried across a gap or a shallow danger, and two stretches
  aren't added.
- S-101 steps aren't interpolated, and a nearby sounding is a gap.
- Times outside the series give no surface and no width.

## 7. Differences from the board

- **Dangers (D10)** aren't on the board. They came from checking what the depth
  sources include.
- **Width rounding.** The board finds where its synthetic seabed crosses the
  needed depth exactly. The product stops at the last deep-enough sample, so it
  can read up to two sample spacings less.
- **Draft.** The board says "draught". The route and Clearance labels say
  **Draft**, and the section uses their word.
- **The vessel outline** is in the prototype, but isn't in the first slices.

## 8. Settled questions

1. **How far from the line does a danger count (D10)?** 50 m. It's a starting
   value, to be checked against real channels. Using half the vessel's length
   instead is a possible refinement, since a vessel turning or crossing
   occupies more than the line.
2. **Does a danger of unknown depth always end the stretch (D10)?** Yes. The
   route check always treats one as a danger too, and the mark says why the
   stretch ends.
3. **Does the dock open smaller for this tab (D4)?** No. The dock keeps one
   height for all its tabs. This can change if 45% is a problem in use.

## 9. As built

What differs from the decisions, or settles something they left open:

- **Redrawing (D1).** While a point is being placed or dragged, the section is
  redrawn when the pointer pauses, not on every move.
- **Dragging the line (D2).** The line drags only while the tool is on, so
  panning can't move a line left on the map.
- **High and low water (D5, D13).** The section's dotted lines are the day's
  highest and lowest levels, and are left out unless the data covers the whole
  day. The curve marks turns of at least 0.1 m on each side, so the two can
  differ.
- **Needed depth (D8).** Where the line crosses several legs, the one that needs
  the most water is used. A crossed leg without a draft falls back to the
  route's deepest leg. A missing required UKC counts as 0, and the tab says so.
- **Needed width (D11).** The next time is looked for up to 15 days past the day
  shown, within the data.
- **The curve (D13).** Arrow keys move 10 minutes and dragging moves in 5-minute
  steps. `End` goes to 23:59, because midnight belongs to the next day.
- **Chart notes (D14, D15).** They're at the lower right of the tab, so the plot
  doesn't move as they come and go. Two were added, for when adjustment is on
  but the chart still leaves the water level out: for S-57, and for depths with
  no declared vertical datum.

**A width belongs to its exact line.** The section follows a geodesic, and the
MCP `sample` tool follows a rhumb line between the same ends. In one check on
NOAA data for Elliott Bay, Seattle, the two were at most 0.19 m apart on a 3 km
line, but read different grid cells: one gave 1,884 m and the other 1,712 m. At
the same points they agree exactly. One cell that's too shallow ends a stretch.
