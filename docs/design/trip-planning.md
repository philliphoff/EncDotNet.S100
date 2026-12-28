# My boat, Plan a trip and GPX — Design Note

> Status: **Proposed**. Nothing here is built. §8 has the questions to answer
> first. Builds on [Route check architecture](route-check-architecture.md),
> [Tide predictions](tide-predictions/tide-predictions-design.md) and
> [Route planning and navigability](../route-planning.md).

SoundCharts was designed for people who work with charts for a living. This
note adds the first three features for recreational boaters:

- **My boat**: one place to say what the boat needs, which sets the values that
  are now spread over Mariner Settings and each route's Passage card.
- **Plan a trip**: choose where to start, stop and finish, compare suggested
  routes and departure times, and keep one as an ordinary route.
- **GPX**: read and write the route format that most recreational chart plotters
  and boating apps exchange.

## 0. Scope

**Planning ashore only.** The person is at a computer, before the trip. This
note adds nothing for use under way: no anchor alarm, look-ahead alerts,
live position, autopilot output or phone layout. A feature that would need
SoundCharts to be running and right at sea is out.

These also belong to later notes: a printed trip sheet, downloading all the data
for a trip in one step, places (Coast Pilot, #1538, and saved places), and a
simpler overall layout.

Nothing is taken away from professional users. With no boat set up, SoundCharts
behaves as it does today.

## 1. Problem

The calculations exist. A person using SoundCharts can't get at most of them.

| Need | In the libraries | In the SoundCharts UI |
|---|---|---|
| Suggest a route for a draft and air draft | `RoutePlanner`, up to 3 distinct routes | None. Routes are drawn by hand; only the `plan_route` MCP tool plans |
| Times that allow for current | `RouteCheckSettings.SpeedsThroughWater` | None. A route's speed is over the ground |
| When to leave | Clearance, timing and weather departure sweeps | Clearance only, in the **Departure** band |
| One answer from those sweeps | Private code in `PlanRouteTool` | None |
| Move a route to or from a plotter | RTZ and S-421 only | RTZ and S-421 only |

The defaults also assume a ship. The safety contour and safety depth are 30 m
and own ship is 50 m long. With a 30 m safety contour, most inshore
routes are **Must review**, and the finding is about the setting, not
the water. To fix that, a boater has to find and understand **Safety Contour**,
**Safety Depth**, **Safety Height**, **Draft · squat**, **Required UKC**, **Air
draft**, **Required air gap** and two weather limits, in two places, and enter
the Passage values again for every route.

## 2. Constraints found in the code

These shape the design:

1. **The planner sees only charts that have been read.** `ViewerDatasetCatalog`
   gains a dataset when it loads. An S-57 exchange set of more than 50 cells
   reads a cell only when it first comes into view, at a scale that suits it. A
   trip through cells nobody has looked at would therefore plan through
   "uncharted" water that is charted. **Check route** reads the same catalog, so
   its answer depended on where the map had been until slice 1.
2. **A missing sweep looks like a pass.** `plan_route` intersects the departure
   sweeps *that ran*. With no forecast loaded, its combined window says nothing
   about weather. An agent can read the fields that are null; a person looking
   at a green bar can't.
3. **Tidal gates must be named.** `TimingCheck` judges the gates it's given. It
   doesn't find them. A limit on opposing current covers a slow boat pushing
   against the stream, but not a narrows that is dangerous with the stream too.
4. **Planning can be slow.** The seven-day San Juan Islands example in
   [MCP server](../mcp-server.md#plan-a-route) takes about 50 seconds.
   `RoutePlanner` can be cancelled but doesn't report progress.
5. **A fleet vessel can't be the boat.** `VesselProfile` has nearly the right
   fields, but needs an IMO number or an MMSI as its key. Many small boats have
   neither.
6. **Tide predictions are off by default** and cover NOAA's stations only.
7. **One file is one route.** `IRouteFormat.ReadReceived` returns a single
   route, and a route with no ID is known by its file path. A GPX file can hold
   many routes and tracks, and gives them no IDs.

## 3. My boat

### 3.1 What it asks

**Settings** > **Vessels** gets a **My boat** section at the top. Depths and
heights use the depth unit, as the Passage card does.

| Field | Needed | Feeds |
|---|---|---|
| Name | No | The route's **Vessel** name |
| Length, beam | No | The route's **Vessel**, and own ship's hull size on the chart |
| Draft | **Yes** | **Draft**, and the safety values below |
| Water to keep under the keel | **Yes** | **Required UKC**, and the safety values below |
| Height above the water | For bridges | **Air draft** |
| Room to keep under bridges | For bridges | **Required air gap** |
| Cruising speed, through the water | For times | **Speed** (§3.4) |
| Most wind, highest waves | No | **Wind limit (kn)**, **Wave height limit** |
| Most current against you | No | A `LegCurrentLimit` on every leg |

There are no made-up defaults for draft, height or limits: a guessed draft is
worse than none. Each empty field says what won't be checked without it, such
as "Without a height, bridges aren't checked." **Squat** isn't asked for; it
stays in the Passage card for those who use it.

### 3.2 What it sets

| Setting | Value from the boat |
|---|---|
| **Safety Contour**, **Safety Depth** | draft + water to keep under the keel |
| **Safety Height** | height above the water + room to keep under bridges |
| **Shallow Contour** | draft |
| **Deep Contour** | twice the safety contour |

**Decision B1: linked, not copied.** While a setting is linked, it follows the
boat and Mariner Settings shows "From My boat". Typing another value there
unlinks that one setting, and **Reset** links it again. This is how a leg
already inherits from the Passage card, so there's one pattern to learn. The
link is stored beside the setting and doesn't overwrite the value the person had
typed, so removing the boat restores it.

**Decision B2: setting up a boat asks before it changes the chart.** The first
save lists each setting with its old and new value. Someone who chose a 10 m
safety contour on purpose can keep it.

**Decision B3: new routes copy the boat's values.** They go into the route's
Passage card when it's created. A saved plan then doesn't change when the boat
does, and an exported route is complete. If the boat has changed since, the card
says so and offers **Use current boat**. Existing routes aren't touched. A
received route keeps what its file says; the boat only fills **Your check
settings** that the file leaves empty, and the card says they came from My boat.

**Decision B4: one boat.** A list needs a chooser, and every screen then has to
say which boat it means. The stored form is a list with one entry, so a second
boat doesn't need a new file format.

### 3.3 Where it's kept

A `BoatSettings` record under `ViewerSettings`, in metres and knots like its
neighbours, saved by the existing debounced saver. A small service owns the
linking rules and raises one change event. `IMarinerSettingsProvider` and
`IRouteWeatherLimits` read resolved values through it, so portrayal, Check route
and the planner can't disagree.

### 3.4 Speed through the water

A boater knows cruising speed through the water. At 6 kn in a 3 kn current,
treating it as speed over the ground gives an arrival that is wrong by hours.

A route's passage gets a **through the water** choice next to **Speed**. It's on
for routes made from the boat, and off for every existing route, so no saved ETA
changes. `RouteEtas` and `PassageCheckService` both pass
`SpeedsThroughWater`, and ETAs in the list, on the map and in the check come
from one schedule.

Where no current is known, the engine uses the speed as over the ground and
reports `data.no_current_coverage`. The route's line then says "current not
included" for as long as any stretch is affected.

RTZ and S-421 give a planned speed over the ground. Export writes each leg's
computed speed over the ground for the planned departure, and the **Export**
dialog says so.

## 4. Plan a trip

**Plan a trip…** sits next to **Add** in the **Routes** panel. It takes over the
panel, not a modal dialog, because the person needs the chart to choose places
and compare routes. The panel has two steps.

### 4.1 Where and when

- **From**, any number of stops, and **To**. For each: **Pick on map**, or type
  a position. Stops can be reordered.
- **Leave between** two times, by default the next 24 hours. Optionally
  **Arrive by**.
- The boat in one line, "Draft 4 ft · keeps 2 ft under the keel · 6 kn", with a
  link to change it. With no boat, the two required fields are asked for here
  and saved as My boat.

**What this plan can use** lists the data before any planning:

| Row | States | Action offered |
|---|---|---|
| Charts | Covers the trip · Partly · None | Load them, or open the Library at this area |
| Tides | Measured forecast · Predicted · None | **Use tide predictions** |
| Currents | Forecast · Predicted · None | As above |
| Weather | Until a given time · None | Open the Library at the weather sources |
| Warnings | Loaded · None | Open the Library |

Only charts are required. The rest can be missing, but the result says so.

**Decision T1: the plan reads its own charts.** Planning works on the *trip
area*: a box around the stops with the margin the planner searches. The lazy
loader gets a "read this area" request, which reads every registered cell there
that hasn't been read, whatever the map shows. Planning waits for it. If a cell
can't be read, the Charts row says **Partly** and names it, and so does the
result. Check route makes the same request for the active route, which closed the
gap in §2 (`IDatasetCatalog.ReadAreaAsync`). One request reads at most 400 cells
(`LazyLoadOptions.MaxAreaCells`).

That limit was measured in SoundCharts with synthetic S-57 cells, copies of the
repository's NOAA test cell side by side in a grid. The figures are the managed
heap after a collection:

| Cell file | Per cell kept loaded | Per cell unloaded after reading | Heap after 400 cells |
|---|---|---|---|
| 0.09 MB | 5.9 MB | 0.4 MB | 3.2 GB, all kept loaded |
| 0.8 MB | 66 MB | 5 MB | 3.6 GB, with 25 kept loaded |

Kept loaded, 400 of the larger cells would need about 26 GB, nearly all of it
for drawing them. So a request unloads its cells as it goes and keeps 25 of
those no map wants (`LazyLoadOptions.RequestedRetention`). The dataset catalog
keeps what was read, so the answer is the same and asking again reads nothing.

Two costs remain. What the catalog keeps isn't bounded: each further request
over the limit adds up to 400 cells. And reading is slow for large cells: about
1.5 seconds for each 0.8 MB cell on four cores, so ten minutes for 400. Real NOAA cells vary more in size and content
than these copies, and haven't been measured.

### 4.2 Compare

Up to three routes are drawn, the selected one emphasised. Each has a card:

```text
West of the island            18.4 NM · about 3 h 10 min
Leave 06:20–08:05             Best time 07:10, fastest
1 to review · 3 to check      Shallow stretch, least 7 ft
Not checked: waves (no forecast)
```

- **Order**: fewest **Must review** findings, then whether any departure meets
  every limit, then time under way. Routes with problems are shown, never
  dropped.
- **Departure strip**: the clearance, current and weather sweeps in one lane
  each, and a combined lane under them. It extends the existing **Departure**
  band. Choosing a time updates all the cards.
- **Findings** use the existing rows and grouping.

**Decision T2: say what wasn't checked.** A lane whose sweep didn't run is
hatched and labelled "Not checked", with the reason. The combined lane is green
only where every sweep the person's limits call for ran and passed. Otherwise
it's amber: "Meets what could be checked". The same applies to departures past
the end of a forecast.

**Decision T3: never call a route safe.** The words are "suggested", "meets your
limits" and "to review". Under the cards, and not dismissible: "Suggested from
charts and forecasts, which can be wrong or out of date. Look at the whole route
on the chart before you use it. Not for navigation."

### 4.3 Keep one

**Use this route** creates an ordinary route with the boat's passage values and
the chosen departure, makes it active and turns on **Check route**. It can be
edited, checked, undone and exported like any other. The others are discarded.
Closing the panel without choosing leaves no routes behind.

The route is labelled **Suggested** in the list until the person selects **Mark
as reviewed**. The label is saved with the route. It's a reminder, and doesn't
block anything.

### 4.4 When there's no route

The planner says what blocks the way. The panel turns that into a sentence, zooms
to the place and offers what might help.

| `RoutePlanBlockage` kind | Text | Offered |
|---|---|---|
| `shoal_bar` | "Too shallow for your boat here: least depth 3 ft, you need 6 ft." | Plan with the tide |
| `bridge_clearance` | "This bridge is too low for your boat." | Edit My boat |
| `uncharted_gap` | "There's no chart for this stretch." | Open the Library here |
| `prohibited_area` | "Entry isn't allowed here." | Move a stop |
| `weather_or_cyclone` | "A tropical storm is forecast here." | Change the time |
| Others | The planner's own message | Move a stop |

**Plan with the tide** is offered, not automatic, because it makes the route
depend on the time. It uses the *lowest* level over the passage, as
`useWaterLevel` does, and the route's card then says "Needs the tide".

A stop on land or in shallow water moves to the nearest water that's deep
enough. The panel shows how far it moved and in which direction.

Wind and waves above the limits don't block a route: the planner steers round
them where it can, and the check reports what's left.

## 5. GPX

A route planned at home is only useful if it gets to the boat, and a route a
friend sends should open. Both usually mean GPX. This is file exchange before
and after planning; SoundCharts doesn't talk to a plotter.

### 5.1 Where it fits

GPX becomes a third `IRouteFormat` beside RTZ and S-421, so **Import route…**,
**Export…**, **Copy to edit**, `import_route` and `export_route` work with it. The
reader and writer are a new package, `EncDotNet.S100.Routes.Gpx`, shaped like
`EncDotNet.S100.Routes.Rtz`. `s100 route check` reads GPX too.

It reads GPX 1.0 and 1.1 and writes 1.1. Files come from strangers, so the reader
allows no DTD and limits the file size.

### 5.2 Import

| In the file | What happens |
|---|---|
| One route | It opens as a received route, as RTZ does |
| Several routes | The person chooses which to open |
| Tracks | Offered as **Make a route from this track** |
| Only waypoints | A message says that the file has places but no route. Saved places are a later note |

**Decision G1: a file can hold several routes.** `ReadReceived` changes to return
what the file contains, and a received route with no ID is keyed by its file and
its position in it. RTZ and S-421 return one.

**Decision G2: a track is simplified, and says so.** A track has a point every few
seconds. It's cut to the fewest waypoints that stay within 20 m of it, and the
dialog shows both counts. It shows where a boat went, not where the water is
deep enough, so **Check route** turns on when it opens.

**Decision G3: nothing is guessed.** GPX has no draft, speed, cross-track limits
or leg type. The check settings come from My boat (B3), legs are rhumb lines, and
times need a speed, which **Copy to edit** adds from the boat. A route point's
`time` is when the point was made, not an ETA, so it isn't read as one.

### 5.3 Export

The writer gives the route's name and its waypoints, in order, with names.
Unnamed waypoints become `WP01`, `WP02` and so on, because some devices need a
name. ETAs aren't written, for the reason in G3.

**Decision G4: the file says what the route depends on.** A GPX route looks the
same whether it was planned for a 3 ft draft or a 6 ft one. The route's `desc`
always carries "Not for navigation". For a route that needs the tide it always
adds the draft and departure it was planned for. For others, those are written
only with **Also write my check settings**. Many devices don't show `desc`, so the
**Export** dialog says the same before the file is saved.

The dialog's list of what the format can't hold gets the leg values, great circle
legs and notes. A plotter draws its own line between waypoints; on the short legs
of a coastal trip the difference is small, but the dialog names each great circle
leg.

Manufacturers' extensions aren't kept in v1. The dialog says so when a file had
them.

## 6. Shared code

Three hosts already share one check engine. Planning should work the same way,
so that an agent and the panel get the same answer.

- **Departure windows** move from `PlanRouteTool` to
  `EncDotNet.S100.Navigation`: intersecting the sweeps and choosing the best
  departure. The result names every sweep that didn't run and why. T2 depends on
  that, and agents get it too.
- **Trip orchestration** moves from `PlanRouteTool` and `RoutePlanningHelpers`
  to `EncDotNet.S100.Datasets.Pipelines/Navigation`, beside
  `CatalogRouteCheckSources`: read lanes from the charts, build the water level
  and weather inputs, plan, check each route and sweep departures. It reads
  loaded datasets, so it can't go in Navigation, which depends only on Core. It
  reports progress by stage and can be cancelled. `plan_route` becomes a thin
  adapter with the same inputs and results.
- **In the viewer**, a `TripPlanService` owns the request, the held area and the
  results. The view model only presents them, as
  [Viewer view model dependencies](viewer-view-model-dependencies.md) asks.

Trip sweeps use 15-minute steps, not 5, because up to three routes are swept.
Check route still uses 5 on the route that's kept.

**MCP.** `get_my_boat` and `set_my_boat` read and change the boat. In
SoundCharts, `plan_route` uses it when `vessel` is left out, and the result says
so. A `vessel` that is given always wins.

## 7. Slices

Each is useful alone and ends in a state that can ship.

| # | Slice | Done when |
|---|---|---|
| 1 (done) | Read an area in the lazy loader; Check route uses it | A route across more than 50 cells gives the same findings wherever the map has been |
| 2 | My boat: settings, linking, copy to new routes, MCP tools | A new route for a 4 ft draft needs no Passage entry, and a profile with no boat is unchanged |
| 3 | GPX import and export (§5) | A route goes to two makes of plotter and back with the same waypoints |
| 4 | Speed through the water in routes | The panel, Check route and `check_route` give the same arrival with a current |
| 5 | Move the shared code (§6) | `plan_route`'s tests pass unchanged, and results name the sweeps that didn't run |
| 6 | Plan a trip: where and when, one route, keep it | A person plans Cap Sante to Friday Harbor with no agent |
| 7 | Alternatives, departure strip, no-route help | §4.2 and §4.4 |
| 8 | User guide page and what's new | |

Slice 1 comes first because it fixes a wrong answer in a shipped feature. Slice
6 needs 1, 2, 4 and 5. GPX needs none of the others, except that its check
settings are filled in only once My boat exists, so it can move earlier.

Each UI slice needs a mock before code, a run on Xvfb with screenshots, and
strings marked `Safety:` where a wrong translation could make water or data seem
better than it is.

**Test with real boaters after slice 6.** Everything here about what they want is
our judgement. Ask five people to plan a trip they know well, and compare it with
what they'd do.

## 8. Questions

| # | Question | Recommendation |
|---|---|---|
| Q1 | Should safety contour and safety depth both be draft + water under the keel? | Yes. It's what the planner needs as its least depth, and one number can be explained |
| Q2 | Should tide predictions turn on for a trip? | Offer it in **What this plan can use**; don't change the setting silently |
| Q3 | What about narrows that are dangerous at full stream? | Leave automatic gates out of v1. Show the strongest current on the route, in either direction; the timing check records only the opposing one today, so it needs a new value. Then design gates from the current stations near it |
| Q4 | How big a trip? | Limit v1 to a single run with stops, no overnight stays. A multi-day trip needs a departure per day, and forecasts don't reach far enough |
| Q5 | Which plotters and apps must GPX work with? | Choose two or three you or testers own. Files that follow the schema can still fail on a device |
| Q6 | Is "My boat" the right name for professionals who use it too? | Yes in v1. It's plain, and they can ignore it |

## 9. Rejected

- **A separate boater app or mode.** Two products to build and test on one
  engine. Defaults and a new entry point do the same job.
- **Changing the 30 m default.** It's the S-101 catalogue's default, and no other
  single number is right for everyone.
- **Storing the boat as a fleet vessel.** It needs an IMO number or MMSI (§2),
  and fleets are for watching vessels, not planning for one.
- **GPX as a private viewer feature.** The CLI and agents would then need their
  own reader.
- **Putting speeds and ETAs in GPX extensions of our own.** No plotter would read
  them, and they'd suggest the file is complete.
- **A modal wizard.** It hides the chart, which is where the choice is made.
- **Routes that follow the boat live.** Editing the boat would silently change
  saved plans.
- **Picking one route for the person.** The trade-offs between distance, tide and
  shelter are theirs. Showing up to three with reasons makes that visible.
