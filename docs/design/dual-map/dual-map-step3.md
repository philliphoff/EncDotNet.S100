# Dual map, step 3: a time per pane

> Status: **Accepted** (2026-11-28). The user approved the slice plan in
> §5 and resolved Q1–Q7 (§6) with the recommendations.

Step 1 split the map into panes with their own viewports
([dual-map-architecture.md](dual-map-architecture.md), epic #1727). Step 2
let each pane show its own subset of the loaded datasets
([dual-map-step2.md](dual-map-step2.md), epic #1765). Step 3 gives each
pane its own time: the entrance at low water in one pane and at high
water in the other, or now and in six hours.

The behaviour is set by the design pass
([dual-map-design.md](dual-map-design.md)):

- one numbered cursor per pane on the Timeline (D21)
- a time chip in each pane header and one Time HUD for the active pane
  (D22)
- **Link times**, with a fixed offset, separate from the viewport link
  (D23, O4)
- Live and Pinned per pane, and a *Display Not Real Time* stamp per pane
  (D24)
- *Next low water* and *Next high water* from the time chip (D25)
- water level adjustment applied at each pane's own time (D26)
- a pick ghost for a feature not at a pane's time, and Object
  information at the picked pane's time with an **Other maps** row (D10,
  D11)
- overlays at each pane's time (D27), and `map` on the time tools (D28)

Times are always shown in the machine's time zone or in UTC, as the
Local/UTC setting says. No pane has a time zone of its own.

This note covers the model and the services underneath, and plans the
slices.

## 1. Findings

### 1.1 One clock, pushed to every session

`GlobalTimeService` is one singleton. It attaches every pane's session,
follows only the first one (the primary) for the range, samples and
clock events, and keeps one `Mode` (Live or Pinned) and one open-ended
time for tide predictions (`Services/GlobalTimeService.cs:95,162,207`).
`SetCurrentTime` and `GoLive` set every session's clock. The loader then
re-renders every session at that time (`DatasetLoaderService.cs:309,1384`,
`MapSessionSet.SetCurrentTime`), and a pane added later catches up to
the one recorded time (`MapSessionSet.cs:459`).

Each session already has its own clock (`IMapDatasetSession.SetCurrentTime`,
`GetTimeSnapshot`, `CurrentTimeChanged`). It snaps that clock per dataset
and passes the selected sample into each render
(`MapsuiDatasetLayerSession.cs:503,860`). **Nothing in the session assumes
that two sessions agree on the time.**

The only thing that moves a Live time is a one-minute timer in
`TimelineViewModel` (`:96`, `OnClockTick` at `:580`), which calls
`GoLive(now)` again. Stepping is `TimelineStepper.Step` from the Timeline
and from MCP `step_time`. There is no "next low or high water" step
today: tide extremes are only marks on the tide-prediction lane.

### 1.2 Three services write time-derived state for every map

Three singletons turn the view time into dataset state that every
session draws:

| Service | Writes | Where it lives |
|---|---|---|
| `DateDependentDrawingService` | `PortrayalTime`: S-101 features with a date range are drawn only in it (S-100 Part 9 `timeValid`, S-98 §12.8.1) | `DatasetEntry.PortrayalTime` |
| `NavigationalWarningDrawingService` | `HiddenFeatures`: S-124 parts not in force at the time (S-98 §12.12) | `DatasetEntry.HiddenFeatures` |
| `ChartWaterLevelAdjustmentService` | The water level the S-101 and S-102 depths are adjusted by (S-98 Annex D) | `MapPresentationState.DepthAdjustment`, applied to every session through `ViewerPresentationCoordinator` |

Step 2 made visibility per (map, dataset) with `DatasetEntry.MapDatasetFor(map)`
and `MapSessionSet.ReapplyDataset(id, map)`. `PortrayalTime` and
`HiddenFeatures` can ride the same projection. The water level can't:
it is part of the presentation, which D26 keeps global, so the
presentation has to carry a per-map depth adjustment.

### 1.3 About 35 places read the time

They fall into five groups:

| Group | Where | Step 3 answer |
|---|---|---|
| What a pane draws | the three services in §1.2, `TideStationsOverlay`, `ViewerMapDrawState` (MCP `identify_features`), the loader's time re-render | That pane's own time |
| What the user is looking at | `TimelineViewModel` (and the HUD, the stamp text), `LayerTimeCoordinator` (Datasets row times), `DepthBasisService` (DEPTHS), `LegendViewModel`, `NavigationalWarningsViewModel` ("in force at view time"), Library "valid at view time" (`LibraryListViewModel`, `LibraryDetailsViewModel`, `ViewerLibraryController`) | The active pane (D6) |
| What a pick reports | `PickService` (coverage values, depth card), `StationChartContext` and `StationTimeSeriesViewModel` (the now marker), the tide, current and warning cards, `PickPresence`, `PickMapPresencePresenter` | The picked pane (D11) |
| Writers | the Timeline, the HUD, `LayerTimeCoordinator` (a row's "jump to data"), `LibraryTimelineLink`, `FollowPassageService`, MCP `set_view_time`/`step_time`, the `--time-step` start-up option | Set one pane's time; the link moves the others (§2.3) |
| Not tied to a pane | route checks and their findings (`RoutesService.ViewTime`, `PassageCheckService:735`), the Navigational warnings "NEW" badge (wall clock), AIS and own ship (always live; they never read the view time) | See §2.9; the rest don't change |

### 1.4 Shared caches at two times

Step 1's sharing track keys content by what it depends on, so two panes
at different times share whatever doesn't depend on the time. What
does:

- **Scenes and portrayal results** (step 1 S1, S4). Both caches hold
  several entries per processor, weakly, keyed by the hash of the
  resolved instructions. Two panes at different times keep both scenes
  while each is bound; neither evicts the other. An S-101 cell whose
  instructions don't change with the time stays one scene.
- **Coverage layers** (S-104, S-111, S-102 and weather grids, arrows and
  isolines) aren't chart tiles. Each session builds its own Mapsui
  layers per render (`MapsuiDatasetRenderer.cs:505`), so two times cost
  two layer sets. The per-sample data under them (HDF5 values, S-104
  isolines per step) is held per processor and shared.
- **Chart tiles.** A tile's key has no time in it, but it hashes the
  slot's layers. Three things make an S-101 slot differ between panes at
  different times:
  1. The water level adjustment re-portrays the S-101 depth features in
     its footprint with that pane's water level. Every slot in the
     footprint then differs.
  2. S-98 rules that depend on a time-varying product being drawn
     (`R_104_A`, `R_101_104_B`, `R_111_A`, `R_111_WX_B`) can come out
     differently in a pane where the S-104 or S-111 has no sample at its
     time (`BuildLoadedDatasetInfos`, `:2190`).
  3. A date-dependent S-101 feature in force at one time and not the
     other.

  Everywhere else the S-101, S-57 and S-102 tiles stay shared.

These single-slot or last-render caches thrash or race once two
sessions render one processor at two times:

| What | Where | Effect |
|---|---|---|
| The adjusted S-101 display list | `S101DatasetProcessor._adjustedPortrayal` (`:106`), one slot keyed by the adjustment | Two panes with water levels at two times alternate, and each render re-runs the partial Lua re-portrayal of the depth features. |
| The adjustment last drawn | `S101DatasetProcessor._drawnAdjustment` (`:107`), read by the pick report (`:1512`) | A pick reports the water level of whichever pane rendered last. |
| Last-render state | S-101 `_portrayalTimeIntervals`, `_drawingPriorities` | Read after the render, from whichever pane rendered last. |
| The selected time step | `source.SelectTime` and `_stationSelectedTime` in S-104 and S-111, `_selectedTimeIndex` in `WeatherCoverageSource` | Renders are serialised per processor, but `GetCoverageInfo` (the pick path) calls `SelectTime` outside the render gate (`S104DatasetProcessor.cs:854`, `S111DatasetProcessor.cs:917`) and races a render of the other pane. |
| Decoded weather steps | `WeatherCoverageSource`, an LRU of `DefaultCacheCapacity = 2` steps | Two panes stepping through neighbouring steps evict each other. |
| The S-98 suppression memo | `FilterSuppressed`, one slot per base scene (`S100VectorTileRenderer.Chart.cs:217`) | Two panes with different suppressed sets rebuild it alternately. Related to #1789. |

`RenderGates` serialise both panes' renders of one processor. A scrub in
one pane can queue behind the other pane's renders.

`CellSceneKey.For` still returns null for an entry with a
`PortrayalTime` (`Services/Caching/CellSceneKey.cs:54`), so cells with
date-dependent features get no stored scene on disk. That is true with
one pane too and isn't step 3 work.

### 1.5 Step 1 and step 2 left these seams

- `PickPresence` says in its remarks that step 3 adds "not at this map's
  time". `MapSplitController` already declares the `not_at_time` reason
  (`:65`), and MCP documents it, but nothing produces it.
- `PickMapPresencePresenter` already builds the **Other maps** rows from
  each pane's session clock (`:115`). In steps 1 and 2 they are always
  empty. They carry only the other pane's time, not a value.
- `PickResult.Map` and `PickReportViewModel.PickedMap` carry the picked
  pane (step 2 slice 0a). But the engine pick runs on
  `MapSessionSet.Reader`, the active pane's session
  (`DatasetLoaderService.cs:186`), not the picked pane's. A click makes
  its pane active first, so this only goes wrong for an MCP pick with a
  `map` that isn't active. With per-pane `HiddenFeatures` it would report
  the other pane's warnings.
- The map stamp is already in each `MapPane` (`Views/MapPane.axaml:321`),
  but it binds to the one `Timeline.StampText`.
- `MapPaneSettings` saves each pane's view and name. Neither the time nor
  Live/Pinned is saved today, with one pane or several.

## 2. Design for step 3

### 2.1 Per-map time: the model and its owner

**Time is per map. A new singleton `MapTimes` owns it.** For each
`MapViewId` it holds:

```csharp
DateTime Current { get; }        // the time this map draws at
TimeMode Mode { get; }           // Live or Pinned
TimeSpan LiveOffset { get; }     // Live: Current = now + LiveOffset
```

and the window-wide link state:

```csharp
bool IsLinked { get; }
TimeSpan OffsetOf(MapViewId map);   // from the active map, while linked
```

with the calls that say which map they mean:

```csharp
void SetTime(MapViewId map, DateTime time);   // pins it
void GoLive(MapViewId map);
void Step(MapViewId map, TimeSpan delta);
void SetLinked(bool linked);                  // captures the offsets
event EventHandler<MapViewId>? TimeChanged;
event EventHandler<MapViewId>? ModeChanged;
event EventHandler? LinkChanged;
```

`MapTimes` follows `MapViews`, as step 2's `MapDatasetVisibility` does:

- **A pane opens** (D2). It copies the active pane's time, mode and live
  offset, and it joins the link with a zero offset. This happens in
  `ViewSeeding`, before the loader catches the new session up, so the new
  pane never renders at another time first.
- **A pane closes.** Its entry is removed.
- **The split closes** (D3). The surviving pane keeps its own time and
  mode.

`GlobalTimeService` keeps only what isn't per map: the loaded range, the
samples, coverage segments, the timed datasets, the open-ended flag for
tide predictions and the app clock. It's renamed `TimelineRange`. The
range is the same for every pane, because every session holds every
loaded dataset (step 2 hides; it doesn't unload), so it still reads the
primary session. Its `SetCurrentTime`, `GoLive` and `Mode` move to
`MapTimes`. This is a clean break; the packages are preview.

The Live tick moves from `TimelineViewModel` to `MapTimes`: one
one-minute timer advances every Live map to `now + LiveOffset`. The
open-ended time for tide predictions with no timed dataset becomes a
per-map `Current` like any other.

`IViewTime` stays the interface consumers read. There are three kinds:

- `MapViewTime(map)`: one map's time.
- `ActiveViewTime`: the active map's time. It raises `Changed` when that
  map's time changes and when the active map changes. It is what the
  current singleton `IViewTime` becomes, so the "active map" consumers in
  §1.3 don't change.
- `PickedViewTime`: the time of the map the open pick was made in. It
  follows `PickReportViewModel.PickedMap`.

Each consumer in §1.3 takes the kind its group says. With one map all
three give today's answer, so the model ships before anything else.

### 2.2 The loader projects time onto each session

- **The clock.** `MapSessionSet.SetCurrentTime(map, time)` and
  `RefreshTimeAsync(map, …)` replace the every-session calls. The set
  records a time per map, and a session added later catches up to its own
  map's time, which §2.1 has already seeded. The loader re-renders only
  the map whose time moved, so scrubbing an unlinked pane no longer
  re-renders the others.
- **`PortrayalTime` and `HiddenFeatures`** become per (map, dataset).
  `DatasetEntry` keeps them in a small map keyed by `MapViewId`, with
  calls like step 2's `IsVisibleIn`/`SetVisibleIn`. `MapDatasetFor(map)`
  folds them in with the visibility. A change for one map raises a
  per-map event, and the loader calls `ReapplyDataset(id, map)`, which
  step 2 built. With one map nothing changes.
- **`DateDependentDrawingService` and `NavigationalWarningDrawingService`**
  judge each map at that map's time and write that map's value. Their
  load-time hooks (`SetPortrayalTimeOnLoad`, `SetHiddenFeaturesOnLoad`)
  take the map. `NavigationalWarningDrawingService.IsDrawn` and `DrawTime`
  take a map; the Navigational warnings panel passes the active map, and a
  Warning card passes the picked map.
- **The water level** is §2.5.
- **Progress.** "Drawing … · *n* of *m* layers ready" on the Timeline and
  the stamp describes the active pane's refresh.
- **`ProjectSessionState`** still reads the primary session. It projects
  sub-layers, content resolution and info, which don't depend on the time.

### 2.3 Live, Pinned and the time link

**Unlinked** (the link off), each pane is on its own:

- Scrubbing, stepping or a jump pins that pane and moves only it.
- *Go live* makes that pane Live with a zero offset.

**Linked** (D23), the panes keep fixed offsets from each other:

- Turning the link on captures each pane's offset from the active pane.
  Two panes at the same time link with a zero offset, which is steps 1
  and 2's behaviour. Times start linked (D23).
- Scrubbing, stepping or a jump in any pane moves every pane by the same
  amount (O4). A *Sample* or *Data* step snaps the pane being stepped to
  its next sample; the other panes move by the same delta and don't snap
  (Q2).
- *Go live* makes every linked pane Live, each at `now + offset`. Map 1
  reads "Live" and Map 2 reads "Live +6 h 12 m" (D24). Going Pinned in one
  pins them all.
- **Setting one pane alone while linked.** The time chip's jumps (*Next
  low water*, *Next high water*, *Same time as Map n*) and an Alt-drag of a
  Timeline cursor move only that pane and re-capture its offset. That is
  how the skipper sets "this pane at low water, that one at high water"
  without unlinking (Q3).

Turning the link off keeps every pane where it is. A pane that was Live
at an offset stays Live at that offset.

A pane is **in real time** only when it is Live with a zero offset. A
pane at "Live +6 h" isn't, so it shows the stamp (§2.6).

### 2.4 Shared caches: what to fix

Each fix below is an engine change that keeps one pane exactly as it is.

- **The adjusted S-101 display list** becomes a small LRU (four entries)
  keyed by `ruleKey|adjustment.Key`, so two panes' water levels both
  stay cached.
- **The adjustment drawn**, the date intervals and the drawing priorities
  go with the render result instead of the processor. The pick report
  asks for the adjustment the picked pane's session drew.
- **Coverage picks are stateless.** `GetCoverageInfo` in S-104, S-111 and
  the weather processors samples at the time it is given, without
  `SelectTime` on the shared source, or takes the processor's render gate.
  The station series' selected time is passed in, not kept.
- **Vector picks go through the render (#1809).** A render's
  `DrawnFeatures` hit-tests, locates and describes the features it drew, so
  S-412, CAP, S-124, surface analysis, tropical cyclone and AML picks answer
  for the picked pane. The processors keep no last-render state for picks.
  The exception is AML's drawing priorities in the catalog payload, which
  MCP identify reads: they're still the last render's.
- **Weather steps.** The decoded-step LRU grows to two steps per pane
  (four by default).
- **The suppression memo** keeps one entry per (base scene, suppressed
  set). #1789 (re-key only the slots a suppression touches) stays a
  separate fix.

Not changed: the scene and portrayal caches already hold several entries
(§1.4), and `RenderGates` stays per processor. While panes are linked, the
loader starts the active pane's time refresh first, so the pane the user
is scrubbing paints first.

### 2.5 Water level adjustment per pane

D26 keeps water level adjustment one setting, applied at each pane's own
time. So the adjustment is per map; the setting isn't.

- `ChartWaterLevelAdjustmentService` keeps one request per map, built
  from that map's time. `IDepthAdjustmentRequests` gains the map:
  `Requested(map)`, `RequestChanged(map)`, `MarkApplied(map, adjustment)`
  and `Current(map)`.
- `MapSessionSet` keeps the one global presentation and a depth
  adjustment per map, and renders each session with
  `presentation.WithDepthAdjustment(adjustmentOf(map))`.
  `IMapPresentationController.SetDepthAdjustmentAsync` takes the map, and
  re-draws only that map's depth layers.
- DEPTHS (`DepthBasisService`) reports the active pane's applied
  adjustment, as D6 says. The adjusted-area edge is drawn per pane from
  that pane's applied adjustment (D27).
- The station the adjustment uses is the one in that pane's view
  (`TidePredictionsInViewSource.For(view)`), which is per pane already.
- A pane's re-draw re-portrays its depth features and can take many
  seconds. #1836 found that cancelling it for each new time meant no
  re-draw landed while the time kept moving (a Live tick, linked steps),
  and that a cancelled pass kept running in Lua. So
  `ViewerPresentationCoordinator` keeps one re-draw in flight per map and
  then draws that map's latest request. `MarkApplied` accepts any of a
  map's requests newer than the one it last drew, so DEPTHS moves forward
  with each re-draw and never back, and `IsUpdatingIn(map)` drives its
  "· updating" suffix. `LuaPortrayalSession.Portray` takes a token, checked
  per feature, so a superseded re-portrayal stops.

With the adjustment on, a pane at low water and a pane at high water
share no S-101 or S-102 tiles in the adjustment's footprint. That is the
point of the comparison, and the main memory cost of step 3 (§3).

### 2.6 UI

**Timeline cursors (D21).** The active pane's cursor is the Timeline's
slider, as today, solid accent with its number and time on a flag. Every
other pane gets a dashed, outlined cursor with its own flag, drawn over
the axis. Dragging a cursor sets that pane's time (and, linked, every
pane's) and makes it active. With one pane the Timeline is unchanged.

The toolbar's mode pill names the active pane ("PINNED · Map 2"). **Link
times** is a toggle in the toolbar. While it is on, the offsets show as a
chip between the cursors ("+6 h 12 m") and on the toggle ("Link times ·
+6 h 12 m"). With three or more panes, each non-active cursor's flag
shows its own offset from the active one.

Lanes and the axis don't change: the range is the same for every pane
(§2.1), and step 2's lane chips and dimming stay. A lane's "no data at
…" text and the Datasets rows' layer times describe the active pane.

**Pane header time chip (D22, D25).** While split, each header shows its
pane's time ("08:06"), "Live" or "Live +6 h". A **LW** or **HW** tag is
added while the time is within ten minutes of a low or high water at the
pane's station, so the tag stays true after stepping (O4). The chip opens
a menu:

- **Go live**
- **Same time as Map *n*** (one item per other pane)
- **Next low water · Seattle 9447130**, with its time and height
- **Next high water · Seattle 9447130**, with its time and height
- **Pick a time…**, which opens the Timeline tab and focuses that pane's
  cursor

The station is the tide-prediction station the water level adjustment
uses in that pane's view. With no station in view, the two tide items are
disabled, and their tooltip says why. "Next" means the first extreme after
the pane's own time, from `ITidePredictor.FindExtremes`. Each item makes
the pane active and sets only that pane (§2.3).

**Time HUD (D22).** One HUD, in the active pane, controlling it. It
follows today's rules (hidden while the dock shows the Timeline, compact
on narrow panes). While linked, it shows the active pane's offset from
the pane it's linked to, when that offset isn't zero.

**Stamp (D24).** `MapPane` binds its stamp to a per-pane `MapTimeViewModel`.
A pane shows *Display Not Real Time* when it isn't in real time (§2.3)
and date-dependent data is loaded (S-98 §12.8.2), the rule the Timeline
uses today. The stamp's drawing progress is that pane's.

**Datasets, Legend, DEPTHS, warnings and Library.** They follow the
active pane's time and refresh on `ActiveChanged` (D6). The Library's
"valid at view time" filter uses the active pane's time (Q4).

**Automation.** Cursors get `Timeline.Cursor` (scoped by pane number),
the link toggle `Timeline.LinkTimes`, and the chip
`MapPane.Header.TimeChip` with its menu items. Names: "Map 2 time",
"Link times".

### 2.7 Overlays that follow the view (D27)

| Overlay | Step 3 |
|---|---|
| Adjusted-area edge | Each pane, from its own applied adjustment (§2.5) |
| Tide stations | Each pane, values at its own time. As built (#1803): the stations are one live dataset drawn in every session, so instead of one overlay per pane the tide and current sources are `ITimeDependentDynamicSource`s, each map's entry gets its `PortrayalTimeIn`, and `DynamicSourceProcessor` draws `FeaturesAt` that time. Each pane draws the stations in its own view (#1836): `RenderContext.MapId` names the pane, and the sources keep every pane's viewport |
| Map stamp | Each pane not in real time (§2.6) |
| Pick highlight | Ghost where the feature isn't drawn at the pane's time (§2.8) |
| AIS and own ship | Every pane, live, unchanged. They never read the view time |
| Routes, route-check findings, Measure | Every pane, unchanged. Findings are at the route check's time (§2.9) |

Everything else in the D27 table was done in steps 1 and 2.

### 2.8 Picks

- **The engine pick runs on the picked pane's session**, not the active
  one, so a pick sees that pane's hidden warnings and drawn samples.
  `MapSessionSet` gains `SessionOf(map)`; `Reader` stays for the Layer
  stack.
- **Values at the picked pane's time (D11).** `PickService` samples S-104,
  S-102 and S-111 values and the depth card at the picked pane's time. The
  tide, current and warning cards and the station-chart now marker read
  `PickedViewTime`.
- **Other maps row (D11).** Each other pane at a different time gets a
  row with its time and, for a time-varying value, the value at that time:
  the water level, the current, or whether the warning is in force ("Map
  2 at 14:18 · 3.3 m"). The rows are built by sampling the same processor
  at the other pane's time, now that coverage picks are stateless (§2.4).
- **Ghost "not at that time" (D10).** `PickPresence.Draws` also checks
  time: an S-124 part in that map's `HiddenFeatures` is ghosted with "Not
  in force at 08:06", and a time-varying coverage with no sample at that
  pane's time is ghosted with "No data at 08:06". Date-dependent S-101
  features aren't ghosted in step 3 (Q5). `shownIn` reports `not_at_time`.
- `PickPresence.Changed` already re-runs the highlight; a per-map time
  change raises it too, so the ghost follows a scrub.

### 2.9 Route checks

A route check runs at the route's departure. With no departure it runs at
the view time today (`PassageCheckService.cs:735`), and so do route
findings and the S-124 findings in them. There is one route check, drawn
in every pane, so it needs one time.

**Recommendation (Q1): the active pane's time**, the same rule as every
other "what the user is working in" reading (D6). The check re-runs when
the active pane changes only if the route has no departure and the new
active pane is at a different time; with times linked at a zero offset
(the default) it never re-runs. Routes with a departure don't depend on
any pane.

*Follow passage* (`FollowPassageService`) drives the time of the pane
that was active when it was turned on, and the link moves the others. It
turns off when that pane closes, or when its time is set by anything else,
as today.

The UKC engine (`EncDotNet.S100.Navigation`) takes the time as input and
doesn't change.

### 2.10 MCP

From D28:

- `set_view_time` gains `map`, and `live: true` replaces a separate
  call for going live. Without `map`, it sets the active map, as the HUD
  does, and the link moves the others (Q6). It also takes
  `tide: "next_low_water" | "next_high_water"`, which jumps that map as
  the time chip does.
- `step_time` gains `map`, with the same rule.
- `set_time_link { linked, offsets? }` turns the link on or off.
  `offsets` (`{ "map-2": "PT6H12M" }`) sets offsets from the active map
  directly.
- `list_maps` gains `time`, `live`, `liveOffset` and `timeLinked` per map.
- `get_timeline_state` reports the active map, as today, plus `maps: [{
  map, time, live, offset }]`.
- `identify_features` and `sample` gain the map's time as their default.
  `ViewerMapDrawState` is built per map, so `identify_features { map }`
  uses that map's time.
- `pick_features`' `shownIn` reports `not_at_time`, and Other maps rows
  gain the value (§2.8).
- `get_depth_basis { map }` reports that map's applied adjustment.

`s100 mcp serve` has one map and refuses `map`, as in steps 1 and 2.

### 2.11 Settings

The times aren't saved, as today. A restored split opens every pane at
the start-up time with the link on and zero offsets (Q7).

## 3. Memory and CPU cost

What two panes at two different times hold twice, and nothing else:

- **Time-varying layers** (S-104, S-111, weather, S-411 and S-124
  scenes): one set per distinct time. Coverage layers were per session
  already; only their content now differs.
- **With water level adjustment on:** S-101 and S-102 tiles inside the
  adjustment's footprint, and the adjusted S-101 display list (four LRU
  entries per cell, §2.4). This is the largest cost. It should land
  close to step 2's disjoint case: about twice the chart tile bytes of
  matching panes in the footprint, below the 1 536 MB default budget.
- **S-98 outcomes** (§1.4 points 2 and 3) re-key the slots they change.

S-101, S-57 and S-102 cells outside the footprint, scenes whose
instructions don't change with the time, and processors stay shared.

CPU:

- **Scrubbing one unlinked pane** re-renders only that pane, which is
  cheaper than step 2, where every pane re-rendered.
- **Scrubbing linked panes at an offset** portrays every time-varying
  dataset once per pane, serialised per processor. With the adjustment
  on, it also re-portrays the S-101 depth features once per pane. The
  active pane goes first (§2.4).

Slice 9 measures this before anyone tunes it.

## 4. Risks

- **The adjustment re-portrays S-101 per pane.** The partial Lua
  re-portrayal of depth features is the most expensive time-dependent
  step. Two panes double it on every linked scrub. §2.4's LRU makes
  scrubbing back cheap, but not the first pass. Slice 9 measures it.
- **Last-render state on processors.** §1.4 lists what was found. Others
  may exist in products not checked (S-122, S-127, S-411). Slice 0b
  checks every product processor's pick path for state left by the
  last render.
- **Seeding order.** A new pane must take its time before the loader
  catches it up (§2.1), as step 2's visibility does.
- **Silent "one time" assumptions.** Removing `GlobalTimeService`'s
  clock and the singleton `IViewTime` registration makes the compiler
  find every reader.
- **Feedback loops.** The link turns one write into several. `MapTimes`
  applies a linked move as one batch and raises one event per map, so no
  handler re-enters it. A test covers a writer (Follow passage) that
  reacts to `TimeChanged`.
- **#1789.** S-98 suppression re-keys every slot of the suppressed layer.
  With per-pane time, an S-104 with no sample at one pane's time changes
  R_101_104_B there, which re-keys the S-101 layer in every slot of that
  pane. It costs memory, not correctness. Fixing #1789 first would help
  slice 9's numbers but isn't needed.
- **Test churn.** `IViewTime` fakes, `GlobalTimeService` users, the
  Timeline view-model tests and the MCP timeline tests change in slices 1
  and 2.

## 5. Slices for step 3

Each slice ships on its own and keeps the viewer working with one pane
and with a split. The epic is #1794. The slices are #1795 (0a), #1796
(0b), and #1797 to #1805 for slices 1 to 9. Q5's follow-up is #1806.

0. **Engine prerequisites.** Neither changes behaviour with one pane.
   - **0a. S-101 adjustment per render.** The adjusted display list as a
     four-entry LRU; the drawn adjustment, date intervals and drawing
     priorities returned with the render result instead of kept on the
     processor; the pick report reads the adjustment from the result.
     *Done when* a processor test renders one cell with two adjustments
     alternately and runs the depth re-portrayal twice, not four times,
     and a pick after two renders reports the adjustment it is asked for.
     *Needs* nothing.
   - **0b. Stateless coverage picks.** `GetCoverageInfo` in S-104, S-111
     and the weather processors samples at the given time without moving
     the shared selection; the station series' selected time is passed
     in; the weather step LRU holds four steps; every other product
     processor's pick path is checked for last-render state. *Done when*
     a test picks one processor at time A while a render at time B runs,
     and gets A's value. *Needs* nothing.
1. **Per-map time model.** `MapTimes` (time, mode, live offset per map;
   the link with offsets; seed on open, prune on close, keep on unsplit;
   the Live tick), `GlobalTimeService` reduced to `TimelineRange`,
   `MapViewTime`, `ActiveViewTime` and `PickedViewTime`, and every
   consumer in §1.3 moved to its kind. *Done when* unit tests cover
   seed, prune, keep, linked and unlinked moves, Live at an offset,
   Sample steps while linked and one-pane-alone jumps, and the full viewer
   suite passes. *Needs* nothing.
2. **Project time per session.** `MapSessionSet` time per map with
   catch-up; the loader re-rendering only the moved map;
   `PortrayalTime` and `HiddenFeatures` per (map, dataset) through
   `MapDatasetFor`; both drawing services per map. *Done when*
   `DatasetLoaderSplitMapTests` sets two maps to two times and checks
   each session's clock, `PortrayalTime` and `HiddenFeatures`; a pane
   opened from a pane at another time renders only at its own; and
   scrubbing one unlinked pane doesn't refresh the other. *Needs* 1.
3. **Water level adjustment per pane.** Per-map requests, a depth
   adjustment per session, DEPTHS from the active pane, the adjusted-area
   edge per pane. *Done when* a loader test with two maps at two times
   and the adjustment on renders each session with its own adjustment,
   DEPTHS switches with the active pane, and a live check shows the
   Shilshole soundings differ between a low-water and a high-water pane.
   *Needs* 2 and 0a.
4. **Timeline cursors and Link times** (D21, D23). Per-pane cursors and
   flags, dragging and Alt-dragging, the toggle and the offset chip, the
   mode pill, the HUD on the active pane. *Done when* headless view tests
   drag a non-active cursor (linked and not), Alt-drag one, and toggle the
   link by automation id, and the accessibility guard passes. *Needs* 1.
5. **Pane header time chip and stamp** (D22, D24, D25). The chip, its
   LW/HW tag, the menu with tide jumps from the pane's station, and the
   per-pane stamp. *Done when* view tests jump one pane to the next low
   water and the other to the next high water with the link on and the
   offset is re-captured; a pane at "Live +6 h" shows the stamp and one at
   Live doesn't; with no station in view, the tide items are disabled.
   *Needs* 1.
6. **Picks at the picked pane's time** (D10, D11). The pick on the picked
   pane's session, values and cards at its time, Other maps rows with
   values, and the `not_at_time` ghost for S-124 and coverages. *Done when*
   `SplitMapPicksToolsTests` picks an S-124 part in force in one pane and
   not the other and checks the ghost and `shownIn`, and picks an S-104
   point with Other maps showing both heights. *Needs* 2 and 0b.
7. **Overlays and other readers.** Tide stations per pane, the Library,
   warnings panel, Legend and Datasets row times on the active pane, the
   route check and Follow passage per Q1. *Done when* tests switch the
   active pane between two times and check each reader, and a route with
   no departure re-checks only when the active pane's time differs.
   *Needs* 2.
8. **MCP and docs.** §2.10, `docs/mcp-server.md`, `docs/whats-new.md`, the
   Viewer README and the Timeline docs. *Done when* `SplitMapMcpToolsTests`
   covers `set_view_time` and `step_time` with and without `map`, linked
   and not, the tide jumps, `set_time_link`, `list_maps` times and a
   `not_at_time` pick. *Needs* 2, 4 and 5; its pick part follows 6.
9. **Measure differing times.** Over MCP, at Shilshole with the US5WA12M,
   US5WA13M, US4WA11M and US3WA46M cells, NOAA S-104 and S-111 for Puget
   Sound and tide predictions (Seattle 9447130): two panes at low and
   high water, with the adjustment off and on, against two panes at the
   same time. Record tile and GPU bytes, cold paint, the time to settle
   after a linked step, and pan frame times, as step 2's slice 8 did.
   *Done when* the numbers are in this note, and every cost that needs
   work has an issue. *Needs* 3 and 8.

Slices 0a, 0b and 1 can run in parallel. After slice 1, slices 2, 4 and
5 can run in parallel. Slice 3 needs 2 and 0a; slices 2 and 3 both touch
`MapSessionSet` and the loader, so they run one after the other. Slice 6
needs 2 and 0b. Slice 7 needs 2 and can run alongside 3 and 6. Slice 8
needs 2, 4 and 5, and slice 9 needs 3 and 8. #1789 and #1762 aren't
needed and can run at any time.

## 6. Resolved questions

Answered by the user on 2026-11-28, who approved the slice plan in §5 and
took the recommendation on each question.

- **Q1. The route check's time when the route has no departure.** The
  active pane's time (§2.9).
- **Q2. Sample and Data steps while linked.** The stepped pane snaps to
  its next sample, and the other panes move by the same delta, so the
  offset stays fixed (§2.3).
- **Q3. Setting one pane alone while linked.** The time chip's jumps and
  an Alt-drag of a cursor move only that pane and re-capture its offset
  (§2.3).
- **Q4. The Library's "valid at view time" and the Navigational warnings
  panel's "in force at view time".** Both use the active pane's time
  (§2.6).
- **Q5. Ghosts for date-dependent S-101 features.** Not in step 3;
  #1806 tracks them (§2.8).
- **Q6. `set_view_time` and `step_time` without `map`.** They act on the
  active map, and the link moves the others (§2.10).
- **Q7. Saving times with the layout.** No. A restored split starts
  linked at the start-up time (§2.11).
