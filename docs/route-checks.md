# Route checks and under-keel clearance

A route check compares a route with the loaded data. It covers land, drying
ground, the safety contour, charted dangers, regulated and protected areas,
S-124 navigational warnings and chart coverage. With a draft, it also computes
the under-keel clearance (UKC) along the route at each point's ETA. With wind
or wave limits and a weather forecast loaded, it compares the forecast along
the route at the ETAs with the limits. Three
hosts run the same checks and report the same findings and codes:

- **SoundCharts**: **Check route** in the **Routes** panel. See the
  [SoundCharts README](../src/EncDotNet.S100.Viewer/README.md#check-a-route).
- **MCP**: the `check_route` tool. See
  [Check a route](mcp-server.md#check-a-route).
- **The command line**: `s100 route check`, for batch runs and CI. See
  [route check](cli.md#route-check).

In your own code, `RouteChecker` in the `EncDotNet.S100.Navigation` package
runs every check on one `PassagePlan` and returns one `RouteCheckReport`, as
all three hosts do. [How a route check works](how-a-route-check-works.md)
explains which data each check reads, the time and keel rules, the verdict
and each check's status.

A check doesn't use AIS vessels. SoundCharts predicts those separately, while
own ship is on the route; see
[See the traffic ahead on a route](../src/EncDotNet.S100.Viewer/README.md#see-the-traffic-ahead-on-a-route).

The results are an aid for exploring the data, not for navigation.

## What a check uses

- **The route.** Each leg is a rhumb line or a great circle between two
  waypoints.
- **The corridor.** Each leg's port and starboard cross-track limits (XTD)
  bound the area swept beside the track. They're half-widths: how far the
  corridor reaches to each side. A side without a limit uses 50 m. MCP and
  `s100 route check` can replace every leg's limits with one half-width.
- **The safety contour and safety depth.** These are the mariner settings
  that also drive S-101 portrayal. SoundCharts uses **Mariner Settings**. MCP
  and the command line take them as arguments; the command line defaults to
  30 m, the S-101 portrayal default.
- **The draft, squat and required UKC** of each leg. They set the depth a
  leg's dangers are judged against, and the UKC check runs when every leg
  has a draft. See [Keel](how-a-route-check-works.md#keel).
- **The departure and speeds.** Speeds give each point an ETA, and
  warnings, seasonal areas, S-104 water levels and the weather forecast are
  judged at the ETAs. Speeds are over the ground unless you say they're
  through the water (`vessel.speedThroughWater` in `check_route`, or the
  timing check's `applyCurrents`). Then each stretch of up to 500 m adds the
  current along the track at its ETA, from S-111 where it covers the place
  and time, else from a current-station prediction within reach (with
  predictions on), and every check uses those ETAs. Where neither has a
  value at the ETA, the speed stands as over the ground and the stretch is
  a `data.no_current_coverage` finding (Info). Set across the track and
  leeway aren't applied.
- **Wind and wave limits.** The highest wind speed and significant wave
  height the vessel accepts, for the weather check. SoundCharts uses
  **Mariner Settings**; MCP and the command line take them as arguments. An
  RTZ route's `vesselMaxWind` and `vesselMaxWave` are used where those leave
  a limit unset.
  See [Time](how-a-route-check-works.md#time) for the time used where there's
  no ETA.

## Finding groups

Each finding is in one of three groups:

| Group | Meaning |
|---|---|
| Must review | Something on the track that needs a decision: land, drying ground, water shallower than the safety contour, a danger inside the limits, a prohibited area, a warning in force on the route, or UKC below your setting. |
| Check | Something inside the limits or near the route that's worth a look, such as shoal ground beside the track, a danger just outside the limits, a caution area or a warning near the route. |
| Info | Context that doesn't need action, such as an area or warning that isn't in force during the passage. |

The summary names the worst group: "2 to review", "1 to check", or "No
findings for your settings". A finding inside the limits but off the track is
one group lighter than the same finding on the track.

Each finding has a code, a title, a meta line (leg, distance, feature and
values), its leg, its distance from departure, a location (a point or a span
of the route) and, when one is behind it, a feature reference you can open
with **Identify** in SoundCharts or `describe_feature` over MCP.

## Land, drying ground and coverage

These checks need no draft and no mariner settings.

| Code | Group | When |
|---|---|---|
| `route_check.crosses_land` | Must review | The track crosses a `LandArea`, or a `Coastline` where no land area is charted. |
| `route_check.crosses_drying` | Must review | The track crosses a `DepthArea` that dries (DRVAL1 below the datum). |
| `route_check.land_in_corridor` | Check | Land reaches inside the cross-track limits, but the track doesn't cross it. |
| `route_check.drying_in_corridor` | Check | The same, for drying ground. |
| `data.outside_chart_coverage` | Check | The track leaves the `DataCoverage` of every loaded cell. |
| `data.datasets_not_read` | Check | The host has datasets on the route open that it couldn't read (`RouteCheckSettings.UnreadDatasets`). |

The charts are S-101 cells, S-401 inland cells and S-57 cells translated to
S-101. Where cells overlap, only the finest cell at a place counts, so a
coarse cell's generalised land doesn't fire where a finer cell charts water.
Crossings of the track are exact. Ground that only reaches into the corridor
is found at cross-sections every 10 m.

SoundCharts reads the cells of a large exchange set only as the map shows them.
A check first reads the cells along the route that haven't been read, so its
findings don't depend on where the map has been. `data.datasets_not_read` names
the cells that couldn't be read. Treat the water they cover as unchecked. The
checks of the fleet's voyages do the same for the route ahead of each vessel.

## Depths and charted dangers

These checks run when the safety contour and safety depth are both set.

| Code | Group | When |
|---|---|---|
| `route_check.crosses_safety_contour` | Must review | The track crosses depth, dredged or drying areas shallower than the safety contour, or another feature that raises the `SafetyContour` alert. |
| `route_check.safety_contour_in_corridor` | Check | Such areas or features inside the limits, off the track. |
| `route_check.berth_structures` | Info | Structures that raise the `SafetyContour` alert within the berth radius (100 m) of the departure or arrival, and the docks joined to them, one finding per end; a breakwater or other non-berth structure the track line cuts stays a crossing. |
| `route_check.soundings_below_safety_contour` | Check | Soundings no deeper than the safety contour inside the limits, outside water already shallower than it. |
| `route_check.crosses_s102_shoal` | Must review | The track crosses S-102 cells shallower than the safety contour. |
| `route_check.s102_shoal_in_corridor` | Check | Such S-102 cells inside the limits, off the track. |
| `route_check.danger_in_corridor` | Must review | A wreck, obstruction or rock shallower than the threshold, awash, or of unknown depth, inside the cross-track limits. |
| `route_check.danger_near_route` | Check | Such a danger within 0.1 NM beyond the limits. |

Besides depth areas, every feature whose S-101 portrayal raises the
`SafetyContour` alert is safety-contour ground: floating docks, hulks,
pontoons, shoreline constructions, unsurveyed areas, and land charted as
points or curves. An area is crossed or in the corridor as the depth areas
are; a point or curve is crossed when the track passes within the track
clearance (30 m) of it. A structure (anything but an unsurveyed area or
land) is titled for itself, "Crosses a structure" or "Structure inside the
cross-track limits", with the safety contour alert as its reason.

A route that starts or ends at a marina berth always touches its pontoons and
piers, and a marina entrance is often narrower than the track clearance either
side, so its breakwaters are close too. Structures within the berth radius of
the departure or arrival waypoint are grouped into one Info finding per end,
"Structures at the departure berth" or "Structures at the arrival berth",
which lists them. A large marina's docks spread past any one radius, so a
pontoon, floating dock, pier or wharf within 60 m of a structure already
grouped joins the group too, out to four times the radius: the dock system
counts as one berth. The radius is a setting (`--berth-radius` in
`s100 route check`, `limits.berthRadiusMeters` in `check_route`); 0 turns the
grouping off.

The one exception is a structure that isn't a berth and that the track line
itself cuts: it crosses the area, or passes within 1 m of the point or curve.
Being inside the track clearance isn't enough. Such a structure stays "Crosses
a structure" (Must review) however close to the berth it is. A berth is a
structure a vessel lies against, so it's grouped even when the track touches
it: a `Pontoon`, a `FloatingDock`, or a `ShorelineConstruction` whose
`categoryOfShorelineConstruction` (S-57 `CATSLC`) is 4 pier (jetty), 5
promenade pier, 6 wharf (quay), 11 landing steps, 14 fender, 15 solid face
wharf or 16 open face wharf. A ruined structure (`condition` 2) or one that
is always under water, covers and uncovers or is awash (`waterLevelEffect` 3,
4 or 5) isn't a berth, and neither are breakwaters, moles, groynes, training
walls, sea walls or a shoreline construction without a category.

Soundings follow the portrayal's `SOUNDG03`: a sounding counts when it's no
deeper than the safety contour. The safety depth only decides how the chart
draws a sounding (bold when shallower), so a soundings finding notes it when
its least depth is also shallower than the safety depth.

A danger is a `Wreck`, an `Obstruction` or an `UnderwaterAwashRock`:

- Its depth is its `valueOfSounding` (VALSOU). Without one, it's the
  `defaultClearanceDepth` S-101 2.0 gives instead, as the portrayal's
  `OBSTRN07` and `WRECKS05` take it, unless the danger reaches the surface.
  The S-57 translation fills that attribute in for hazards without VALSOU.
- One without a charted depth (above water, covering and uncovering, awash,
  or of unknown depth) always counts.
- A danger judged by its `defaultClearanceDepth` (such as -15 m for a
  floating obstruction) doesn't show that depth: its meta line says what the
  water level does to it instead ("floating", "covers and uncovers",
  "awash"), or "depth unknown".
- One with a depth counts when it's no deeper than the safety contour, as
  the portrayal's `UDWHAZ05` judges it, or, on a leg with a draft, when
  it's shallower than that leg's draft + squat + required UKC.
  The meta line names the threshold that fired, the draft one when both do.
- A danger counts wherever it lies, also inside water already shallower
  than the safety contour, where the safety-contour finding covers the
  stretch: `UDWHAZ05` raises its alert either way.

A danger finding is located at the danger itself, and its distance is the
point on the route nearest to it. A danger near a turn is reported once, on
the closer leg. Shoal soundings or S-102 cells less than 100 m apart along the
route make one finding.

## Navigational hazards

Buoys, beacons, piles, platforms, bridges and other features whose S-101
portrayal raises the `NavHazard` alert are reported by where they lie from the
track. These checks need no depth settings.

| Code | Group | When |
|---|---|---|
| `route_check.aid_to_navigation` | Check or Info | An aid to navigation (a buoy, beacon, daymark, light float or vessel, or AIS aid) inside the cross-track limits; Info within 0.1 NM beyond them. |
| `route_check.structure_on_track` | Must review | A structure, such as a pile, dolphin, platform or fishing facility, within the track clearance (30 m) of the track line. |
| `route_check.structure_in_corridor` | Check or Info | A structure elsewhere inside the limits; Info within 0.1 NM beyond them. |
| `route_check.overhead_on_route` | Check, Must review or Info | A bridge, span, overhead cable or pipeline, or conveyor inside the limits; Info within 0.1 NM beyond them. A bridge span whose clearance at the water level at the ETA (else charted) is at or below the air draft plus the required air gap is Must review; see [Bridge spans and air draft](#bridge-spans-and-air-draft). |

The route check runs the S-101 portrayal rules on the features in each leg's
corridor, at the check's safety contour, and keeps the alerts they raise, so a
hazard counts exactly when an ECDIS would raise the alert for it. Wrecks,
obstructions and rocks are the dangers above. A feature type the check
doesn't know is treated as a structure. The track clearance and the 0.1 NM
near band are settings (`--track-clearance` and `--nearby` in
`s100 route check`, `limits.trackClearanceMeters` and `limits.nearbyDistanceMeters` in
`check_route`).

### Bridge spans and air draft

A plan's `PassagePlan.AirDraft` and `PassagePlan.RequiredAirGap` (0 m when
unset) give the route's Safety Height: air draft + air gap. The check
portrays with it, so under the S-101 2.1.0 catalogue a `SpanFixed` or
`SpanOpening` raises `NavHazard` when its vertical clearance
(`verticalClearanceFixed` or `verticalClearanceClosed`) is missing or at or
below it. The finding's meta line shows the clearance, or *no charted
clearance*.

When S-104 water levels or tide predictions cover a span, the check reads
the water level at the ETA at the span and applies it to the charted
clearance, as in
[Water level adjustment of vertical clearances](design/clearance-water-level-adjustment.md).
More water means less clearance. The water level is related to the
clearance's own datum (the span's `datumDifferenceInformation`, its
`verticalDatum`, or the cell's `VerticalDatumOfData`), through the
`datumSeparationValue` when the water level is on the sounding datum. Its
height above the clearance datum is rounded up to 0.1 m. The chart source
returns every span, not only those that raise `NavHazard` at charted values,
so a span charted above the Safety Height that is below it at the ETA is
found.

| Clearance compared with the Safety Height | Group | Meta line |
|---|---|---|
| At the ETA, at or below it | **Must review** | `clearance 22.3 m at 18:40 (charted 23.0 m), below air draft + gap 23.5 m` |
| Charted at or below it, above it at the ETA | **Check** | `clearance 24.4 m at 14:20 (charted 23.0 m), clears air draft + gap 23.5 m only with this water level` |
| Both above it | No finding | |
| Water level not applied, charted at or below it | **Must review** | `clearance 23.0 m · water level not applied: <reason>` |
| No charted clearance | **Check** | `no charted clearance` |

- The check compares the clearance itself, so this holds under a 2.0.0
  catalogue too. A 2.0.0 portrayal raises `NavHazard` on every span; one
  above the Safety Height stays **Check**.
- The reason is given only when a water level covers the span: the
  clearance datum isn't declared or can't be related, the leg has no speed
  so there's no ETA, or there's no value at the ETA. With no water level
  the meta line is the charted clearance alone.
- In the near band a span is **Info**.
- Without an air draft, every span is listed as **Check**, with its
  clearance. SoundCharts shows *Add an air draft to check bridge spans*
  above the findings. With an air draft, a span listed without an ETA
  shows *Add a speed to check bridge spans at the water level at each ETA*.
- `HazardDetails` carries `VerticalClearance` (the value compared),
  `ChartedVerticalClearance`, `WaterLevel`, `WaterLevelTime`,
  `WaterLevelAboveClearanceDatum` and `ClearanceAdjustment`. `check_route`
  and `s100 route check --format json` give them as `verticalClearanceMeters`,
  `chartedVerticalClearanceMeters`, `safetyHeightMeters`, `waterLevel` and
  `clearanceAdjustment`.

The chart sweep doesn't depend on time, so changing the departure judges
the spans again without sweeping the charts.

RTZ and S-421 carry no air draft. Set it on SoundCharts' Passage card, with
`s100 route check --air-draft` and `--air-gap`, or with `check_route`'s
`vessel.airDraftMeters` and `vessel.requiredAirGapMeters`.

Bridges, cables and pipelines without a span keep their own rules.

## Regulated and protected areas

These checks need no draft. An area's date range or season is judged at the
ETAs where it meets the route.

| Code | Group | When |
|---|---|---|
| `route_check.enters_prohibited_area` | Must review | The track enters an S-101 area where entry is prohibited or restricted. |
| `route_check.prohibited_area_in_corridor` | Check | Such an area inside the limits, off the track. |
| `route_check.restricted_area` | Check, Info or Must review | Another S-101 restricted or military practice area, offshore production area, seaplane landing area or marine farm; Info when its restrictions don't bear on a passage, such as fishing or anchoring prohibited; Must review when the track enters an area to be avoided. |
| `route_check.caution_area` | Check | A caution area. |
| `route_check.traffic_area` | Check, Info or Must review | A precautionary area or submarine transit lane; Info for an inshore traffic zone; Must review when the track enters a traffic separation zone. |
| `route_check.anchorage_area` | Check | An anchorage area. |
| `route_check.protected_area` | Check or Info | An S-122 marine protected or restricted area. It's never Must review. |
| `route_check.area_not_in_force` | Info | The area's date range or season doesn't cover the ETAs. |
| `route_check.area_kind_off` | Info | The route meets areas of a kind whose indication is turned off; one finding per kind. |

The S-101 areas are the ones whose portrayal raises the `ProhAre` alert, in
the 13 kinds of the S-101 alert catalogue, plus precautionary areas. Areas
charted as points count too. Each kind can be turned off (`--areas-off` in
`s100 route check`, `limits.areaKindsOff` in `check_route`; S-164 calls this the
user selection of prohibited areas). The areas of a kind that's off aren't
reported; instead one finding, worded as the catalogue words it, says the
indication of some areas is off, with the kind and how many the route meets.
The kinds are `traffic_separation_zone`, `inshore_traffic_zone`,
`restricted_area`, `area_to_be_avoided`, `particularly_sensitive_sea_area`,
`caution_area`, `offshore_production_area`, `user_area_to_be_avoided`,
`military_practice_area`, `seaplane_landing_area`, `submarine_transit_lane`,
`anchorage_area` and `marine_farm`.

## S-124 navigational warnings

Each part of every loaded S-124 warning is compared with the corridor. A
warning **crosses** the route when its line or area reaches the corridor. It's
**near** the route when it's within 0.5 NM of the track, or when it's a point
inside the corridor. Whether it applies is judged at the ETA where the route
meets it, from its validity, its cancellation date, cancelling warnings and
the latest in-force bulletin.

| Code | Group | When |
|---|---|---|
| `s124.on_route` | Must review | The warning crosses the route and is in force while the vessel is there. |
| `s124.near_route` | Check | The warning is near the route and in force while the vessel is there. |
| `s124.not_in_force` | Info | The warning is on or near the route, but not in force while the vessel is there. |
| `s124.cancelled` | Info | The warning is on or near the route, but cancelled by the time the vessel is there, or left out of the latest in-force bulletin. |

Each S-124 finding also carries the warning: its number, title, locality,
validity, text, and when the vessel reaches and leaves it.

## Under-keel clearance

With a draft on every leg, the UKC check samples the route and computes, at
each sample's ETA:

UKC = charted depth + water level − draft − squat

and compares it with the required UKC (0 m when none is set).

- **Charted depth** comes from S-102. Where there's no S-102, or a cell has
  no data, it comes from S-101: the shallowest covering dredged area, then
  depth area (DRVAL1), then a sounding within 250 m.
- **Water level** comes from S-104 at the ETA, interpolated between time
  steps: grids first, then the nearest station within 10 km. The 10 km is
  measured through the loaded charts' water, so land on an S-101 chart
  blocks a station from the next basin; where no chart covers, it's a
  straight line.
- **Tide predictions.** When the host turns them on (`s100 route check
  --tide-predictions`, or **Use tide predictions where there's no S-104** in
  SoundCharts), a harmonic prediction at the tide station nearest by water,
  within 10 km, gives the water level where no S-104 covers the stretch and
  the ETA. S-104 always wins where it covers. A prediction is the
  astronomical tide only, not a forecast, so the stretch is lower
  confidence. A subordinate station is predicted from its reference station
  with NOAA's offsets.
- **Gaps.** Outside the S-104 extent or time range, with no prediction in
  reach, there's no water level, and the stretch is a gap.
- **Datums.** When the depth and water-level vertical datums differ, the
  water level is reported but not applied, and the stretch is a gap.
- **Squat** is a fixed allowance by default. With a block coefficient
  (`--block-coefficient`, `check_route` `vessel.blockCoefficient`), each leg
  with a speed has its squat estimated from that speed with Barrass's
  formula: `Cb × V² / 100` m in open water, twice that in a confined channel
  (`--confined`, `vessel.confinedWater`), with `V` in knots. A leg without a
  speed keeps the fixed allowance. The estimate also sets the keel the
  chart check judges dangers against. Squat depends on speed through the
  water, so with speeds over the ground the estimate is approximate in a
  current. It suits depth-to-draft ratios of about 1.1 to 1.4, overestimates
  in deep water, and gives one maximum sinkage without trim. `check_route`
  reports each leg's `squatMeters` and `squatSource` (`fixed`,
  `estimated_open_water` or `estimated_confined`).

Each sample has a state:

| State | Meaning |
|---|---|
| Meets your settings | UKC is at least 0.5 m above the required UKC. |
| Tight | UKC is less than 0.5 m above the required UKC. |
| Below your UKC setting | UKC is below the required UKC. |
| No data | No charted depth, or no water level to apply. |

The verdict is the first of these that applies: water level ends before
arrival, below your UKC setting, incomplete data, meets your settings but
tight, meets your settings. A departure window sweeps departures across the
S-104 time range and lists the runs of departures that meet your settings.
Predictions have no time range, so they don't set the window.
For how samples are spaced and what the result reports, see
[Under-keel clearance](mcp-server.md#under-keel-clearance).

## Confidence

Confidence is reported separately from the state. A stretch can meet your
settings and still be lower confidence. The reasons are:

| Reason | Meaning |
|---|---|
| `charted_depth_from_s101` | The depth is from a chart cell (S-101, S-401 or S-57) because no S-102 covers the stretch. |
| `datum_unconfirmed` | The depth or water-level datum isn't declared, or isn't an S-100 code, so they can't be confirmed to share a reference. The water level is applied anyway. |
| `depth_from_live_sonar` | The depth is from a live sonar, not an official dataset. Only for an application that gives the check a `CompositeChartedDepthSource`; SoundCharts and `s100` don't. |
| `water_level_predicted` | The water level is a harmonic tide prediction, not S-104: the astronomical tide only. Wind, pressure and river flow can move the real water level 0.5 m or more. |
| `water_level_from_lowest_low` | Departure options only. No water level covers part of the route. The departure is judged there with the lowest water level applied anywhere on the route during its passage, capped at chart datum (0 m), and the charted depth at that level meets your settings, so the departure isn't failed for the gap. Where it doesn't meet them, the departure still has no data there and doesn't meet your settings. |
| `water_level_at_chart_datum` | As `water_level_from_lowest_low`, but no water level was applied anywhere on the route during the passage, so the gap was judged at chart datum (0 m). The real low may be below datum. |

SoundCharts draws a lower-confidence stretch in its state's colour, dashed.
The verdict follows the clearance; the confidence reasons qualify it and
never replace it.

## Clearance findings

The UKC check turns the stretches behind its verdict and confidence into
findings:

| Code | Group | When |
|---|---|---|
| `clearance.below_setting` | Must review | A stretch where UKC is below the required UKC. |
| `clearance.tight_on_predicted` | Check | A stretch that's Tight or below your UKC setting on a predicted water level. The tight margin is no wider than weather can move a prediction. |
| `confidence.charted_depth_from_s101` | Check | A stretch where the charted depth is from a chart cell (S-101, S-401 or S-57) because no S-102 covers it. The title names the product. |
| `confidence.datum_unconfirmed` | Check | A stretch where a depth or water-level datum isn't declared, so they can't be confirmed to match. |
| `confidence.water_level_predicted` | Info | A stretch where the water level is a harmonic tide prediction, naming the stations. |
| `data.water_level_ends` | Check | The water-level data ends before the vessel reaches a stretch, so the water level isn't applied there. |
| `data.water_level_starts_late` | Check | The water-level data starts after the vessel passes a stretch. |
| `data.no_water_level_coverage` | Check | A stretch outside every water-level dataset's coverage. |
| `data.water_level_no_data` | Check | A stretch inside water-level coverage where the data has no value. |
| `data.datum_mismatch` | Check | The water level's datum differs from the charted depth's, so it isn't applied. |
| `data.no_charted_depth` | Check | A stretch with no charted depth from S-102 or S-101. |
| `data.no_current_coverage` | Info | With speeds through the water, a stretch where no S-111 or current prediction has a value at the ETA, so the speed is taken as over the ground there. |

## Weather along the route

With a wind or wave limit set and a GRIB2 or NetCDF weather grid loaded, the
weather check samples the track every nautical mile at the vessel's ETA. At
each sample it reads the wind speed at 10 m and the significant wave height
and compares them with the limits.

- **Where and when.** A sample reads the nearest grid node and the nearest
  forecast step, as the weather layers draw them. There's no interpolation.
- **Which grid.** Where grids overlap, the finest grid wins, then the newest
  model run. A regional model is read before a global one. A grid that
  reaches the ETA wins over one that doesn't, and a grid with no value at a
  node, such as a wave model near the coast, gives way to the next one.
- **Not checked.** An ETA more than half a time step after a forecast's last
  step isn't checked, and the stretch is reported. It never counts as a
  pass. The same applies before the first step, outside every grid, and
  where the grid has no value.
- **ETAs.** ETAs are distance over the entered speed, with the current
  along the track added when speeds are through the water. Set across the
  track isn't applied, so weather at an ETA is only as good as the ETA.
- **Advisory.** Weather model output isn't official S-100 data. Every
  weather finding is Check, and none is for navigation.

| Code | Group | When |
|---|---|---|
| `weather.wind_above_limit` | Check | A stretch where the forecast wind is above the wind limit at the ETA. |
| `weather.waves_above_limit` | Check | A stretch where the forecast significant wave height is above the wave limit at the ETA. |
| `weather.forecast_ends` | Check | The forecast ends before the vessel reaches a stretch, so wind or waves aren't checked there. |
| `weather.forecast_starts_late` | Check | The forecast starts after the vessel passes a stretch. |
| `weather.no_coverage` | Check | A stretch outside every weather grid that has the quantity. |
| `weather.no_data` | Check | A stretch inside a weather grid where the forecast has no value, such as waves near land. |

A stretch above a limit gives its time window and highest value, for example
"Wind above 25 kn for 3 h" with "Leg 4 → 5 · max 31 kn at 15:00 ·
14:00–17:00". A gap is reported once for each quantity, so a wave forecast that
ends earlier than the wind forecast gives its own finding.

With a departure window, the weather check also sweeps departures across the
forecast. It lists the runs of departures that keep the route within the
limits and outside the tropical cyclone radius you check against.

### Tropical cyclones

With an NHC tropical cyclone advisory loaded, the weather check also tests
the route against the storm. It runs without wind or wave limits.

- **The storm at the ETA.** At each sample within 600 NM of the storm's
  track, the check takes the storm at the sample's ETA, as the cyclone layer
  draws it: a forecast point, an estimate between two of them, or the best
  track before the advisory.
- **Wind radii.** The sample is inside a radius when it's no farther from
  the centre than the radius reaches in the sample's quadrant (NE, SE, SW or
  NW). The check tests the radius you check against and every stronger one,
  so a stretch inside the 50 kt radius is also reported inside the 34 kt
  radius. It doesn't add a buffer: the cone already widens with time.
- **The cone.** A sample inside the forecast cone while the forecast runs is
  reported. The cone is always tested.
- **Closest approach.** The nearest any sample comes to the storm's centre
  at its ETA, with where and when.
- **Not checked.** A stretch the vessel reaches after the last forecast point
  isn't checked against the storm, and is reported.
- **Advisory.** NHC advisories aren't official S-100 data, and no finding is
  for navigation.

Three settings shape the rule. SoundCharts keeps them in **Settings > Chart
display > Mariner Settings > Tropical cyclones on a route**; MCP and the
command line take them as arguments.

| Setting | Default | Effect |
|---|---|---|
| Check against | 34 kt radius | The outermost radius tested: 34, 50 or 64 kt. Weaker radii aren't reported. |
| Report closest approach | On | Adds the `weather.tc_cpa` finding. |
| Must review inside | 50 kt radius | Radii at or above it are Must review: 64, 50 or 34 kt, or Never. Weaker radii and the cone are Check. It can't be weaker than **Check against**. |

| Code | Group | When |
|---|---|---|
| `weather.tc_radius_34` | Check | A stretch inside the storm's 34 kt wind radius at the ETA. Must review when **Must review inside** is 34 kt. |
| `weather.tc_radius_50` | Must review | A stretch inside the 50 kt wind radius. Check when **Must review inside** is 64 kt or Never. |
| `weather.tc_radius_64` | Must review | A stretch inside the 64 kt wind radius. Check when **Must review inside** is Never. |
| `weather.tc_cone` | Check | A stretch inside the forecast cone while the forecast runs. |
| `weather.tc_cpa` | Info | The route's closest approach to the storm's centre. |
| `weather.tc_beyond_forecast` | Check | A stretch near the storm that the vessel reaches after its last forecast point, so it isn't checked. |

A radius finding gives its time window and the advisory, for example "Inside
the 50 kt radius" with "Legs 2 → 4 · 02:00–07:00 · ZELDA adv 17".

## Received routes and Copy to edit

A route opened from a file is a **received** route. It's read-only, so a check
reports on the route as its author planned it.

- Only your check settings can change: draft, squat, required UKC and
  departure. They're yours, not the route's. SoundCharts keeps them on your
  computer under the route ID and edition (an RTZ route's under its file
  path), and exports them only when you ask.
- Speed and cross-track limits are route values. They stay as the file gives
  them.
- **Copy to edit** makes an owned, editable copy with a new route ID, a
  reference to the source's ID and edition, edition 1 and status Planned.
  What SoundCharts' route can't hold is kept and written back when you export
  the copy in the same format.

`s100 route check` reads the file's values and applies any options you pass
to every leg, so a CI run checks the route as it was received unless you say
otherwise.

## Route file formats

| Format | Versions | Read | Write |
|---|---|---|---|
| S-421 (GML) | 1.0 | SoundCharts, MCP, `s100 route check` | SoundCharts, MCP |
| RTZ (IEC 61174 Annex S) | 1.0, 1.1, 1.2 | SoundCharts, MCP, `s100 route check` | SoundCharts, MCP (1.2 by default) |

Both formats give waypoints, leg geometry (rhumb line or great circle),
cross-track limits, draft, static UKC, speeds and the departure. Neither has a
squat allowance. Speeds and the departure come from the route's planning
schedule: the first calculated schedule, else the first manual one.

RTZ differs from S-421 in a few ways:

- A waypoint's `leg` in RTZ describes the leg arriving at it, so leg `i` is
  read from waypoint `i+1`.
- Cross-track limits are nautical miles in RTZ and metres everywhere else.
- Draft is the deeper of the forward and aft draughts.
- A leg with no speed takes the speed its ETD and ETA imply.
- RTZ has no route ID or edition, so an RTZ route is known by its file.

The `EncDotNet.S100.Routes.Rtz` package reads and writes RTZ, and
`EncDotNet.S100.Datasets.S421` reads and writes S-421.
