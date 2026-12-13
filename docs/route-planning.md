# Route planning and navigability

`EncDotNet.S100.Navigation` plans routes through charted navigable water from
the same `RouteCheckSources` bundle that `RouteChecker` reads. Three types do
the work:

- `NavigabilityGrid` classifies every cell of a bounding box as navigable,
  shoal, hazard, land, uncharted or water without depth.
- `NavigableSnap` tests whether a point is navigable and, if it isn't, finds
  the nearest qualifying cell.
- `RoutePlanner` snaps a list of stops to navigable water, searches a
  least-cost path through navigable cells, simplifies the path to waypoints
  and repairs any remaining chart or regulated-area findings.
  `RoutePlanner.Repair` surgically repairs an existing route without replanning
  clean legs.

The results are a calculation aid for exploring chart data, not for
navigation. Always run a planned route through `RouteChecker` for under-keel
clearance (UKC), weather, tropical cyclone and timing checks, and review it on
the chart.

```mermaid
flowchart LR
  D[Loaded datasets] --> S[RouteCheckSources]
  S --> G[NavigabilityGrid]
  S --> N[NavigableSnap]
  N --> P[RoutePlanner.Plan]
  G --> P
  P --> R[RoutePlan]
  R --> C[RouteChecker]
  R --> E[RTZ / S-421 export]
```

## Install the packages

`EncDotNet.S100.Navigation` depends only on `EncDotNet.S100.Core`. To build
sources from loaded chart, bathymetry, water-level, area and warning datasets,
also install `EncDotNet.S100.Datasets.Pipelines` and a coordinate reference
system backend such as `EncDotNet.S100.Crs.ProjNet`:

```bash
dotnet add package EncDotNet.S100.Navigation
dotnet add package EncDotNet.S100.Datasets.Pipelines
dotnet add package EncDotNet.S100.Crs.ProjNet
```

To export a planned route to RTZ or S-421, add `EncDotNet.S100.Routes.Rtz` or
`EncDotNet.S100.Datasets.S421`.

## Plan a route

Load your datasets into a `FileDatasetCatalog`, build `RouteCheckSources` once
with `CatalogRouteCheckSources.FromDatasets`, and call `RoutePlanner.Plan`:

```csharp
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;

var transforms = new ProjNetCrsTransformFactory();
var inputs = Directory.EnumerateFiles("path/to/charts", "*", SearchOption.AllDirectories)
    .Select(path => (Path: path, Spec: DatasetPipelineFactory.DetectProductSpec(path)))
    .Where(file => file.Spec is not null)
    .Select(file => new FileDatasetInput(new DatasetId(file.Path), file.Spec!, file.Path));
var catalog = FileDatasetCatalog.Build(inputs, transforms);

var sources = CatalogRouteCheckSources.FromDatasets(catalog.Datasets, transforms);

var request = new RoutePlanRequest(
    Stops:
    [
        new GeoPosition(48.5119, -122.6052),
        new GeoPosition(48.5393, -123.0135),
    ],
    MinimumDepthMeters: 5.0)
{
    BerthDepthMeters = 2.5,
    ClearanceMeters = 30,
    At = DateTimeOffset.UtcNow,
};

var result = RoutePlanner.Plan(sources, request);
if (result.Plan is { } plan)
{
    Console.WriteLine($"{plan.DistanceMeters / 1852:0.0} NM, {plan.Waypoints.Count} waypoints");
    foreach (var stop in plan.Stops)
    {
        if (stop.Moved)
            Console.WriteLine($"Stop {stop.Index} moved {stop.DistanceMeters:0} m ({stop.Reason})");
    }

    foreach (var leg in plan.Legs)
    {
        Console.WriteLine(
            $"Leg {leg.From}->{leg.To}: {leg.DistanceMeters / 1852:0.0} NM, " +
            $"least depth {leg.LeastDepthMeters:0.0} m, least clearance {leg.LeastClearanceMeters:0} m");
    }
}
else
{
    var failure = result.Failure!;
    Console.WriteLine($"Failed ({failure.Reason}): {failure.Message}");
}
```

Pass more than two positions in `Stops` to plan a multi-stop itinerary in one
call. `plan.Legs` gives the waypoints and statistics between each consecutive
pair of stops, and `plan.Waypoints` joins all legs in order without repeating
shared stop positions.

`MinimumDepthMeters` is the least depth the route keeps to away from the
stops: typically the larger of the vessel's draft plus squat and required UKC,
and the safety contour. `BerthDepthMeters` relaxes that depth within
`BerthRadiusMeters` (default 300 m) of each stop so a route can enter a
shallower marina or berth.

## How route planning works

Every planning call reads the same chart, depth, area and warning sources as
`RouteChecker`, so a planned route and a route check agree on what counts as
water, shoal, danger or prohibited ground.

```mermaid
flowchart TD
  A[1. Snap each stop at BerthDepthMeters] --> B[2. Build 5 m stop approaches and leg grid]
  B --> C[3. Apply depth, hazard, area, warning and lane rules]
  C --> D[4. Run 8-neighbour A* search with clearance cost]
  D --> E[5. Simplify path by line of sight]
  E --> F[6. Verify with ChartCheck and AreaCheck; repair MustReview findings]
  F --> G[7. Optional: search alternative corridors]
```

### How a navigability grid classifies cells

`NavigabilityGrid.Build` lays a regular latitude/longitude grid over a box
with uniform metre spacing along both axes (computed at the box's middle
latitude) and assigns each cell a `NavigabilityCellClass`:

| Class | Meaning |
|---|---|
| `Navigable` | Charted water at least `MinimumDepthMeters` deep, with no blocking hazard or overhead obstruction. |
| `Shoal` | Charted water shallower than `MinimumDepthMeters`, including drying ground. |
| `Hazard` | Charted water containing a wreck, obstruction or rock at or shallower than `HazardDepthMeters` (or of unknown depth), a charted structure in the water, or an overhead feature at or below `SafetyHeightMeters`. |
| `Land` | Land in the finest overlapping chart cell at the cell's centre. |
| `Uncharted` | Outside the `DataCoverage` of every loaded chart cell. |
| `NoDepth` | Charted water with no charted depth (neither S-102 nor an S-101 depth or dredged area or nearby sounding). |

Three rules keep the grid conservative:

- **Finest chart wins.** Where S-101, S-401 or translated S-57 cells overlap,
  `IWaterMask` and `IChartedDepthSource` resolve the cell with the finest
  compilation scale (`CellScaleRanking`), so a coarse cell's generalised coast
  doesn't mask a finer harbour chart.
- **Centre and corners for depth.** A cell's `LeastDepthAt` is the shoalest
  charted depth at its centre and its four corners, using S-102 bathymetry
  first and falling back to S-101 dredged areas, depth areas and soundings. A
  depth contour cutting across a cell therefore counts its shoaler side.
- **Static chart datum for dangers.** Even when you supply a water-level
  field, charted dangers and structures stay judged at static chart datum,
  matching `ChartCheck`.

Once built, the grid computes two derived fields on demand:

- **Clearance (`ClearanceMeters`).** A chamfer distance transform (within
  about 8 % of Euclidean distance) from every navigable cell's centre to the
  nearest cell that isn't navigable.
- **Connected components (`ComponentAt`, `ComponentSizes`).** Four-connected
  regions of navigable cells, used by `Connect` to test whether two positions
  share a navigable basin and to find the narrowest bottleneck on the widest
  way between them.

### Staged stop snapping and grid tiers

Before searching a leg, `RoutePlanner` snaps each stop with `NavigableSnap` at
`BerthDepthMeters` (and zero clearance) so a stop placed on a pier or in a
marina moves to the nearest navigable water inside the marina instead of
jumping outside it. `NavigableSnap` searches in widening rings — 500 m on 5 m
cells, then 1.5 km, then 5 km, then up to `SearchRadiusMeters` (at most 20 km)
on coarser cells — and adds one extra cell of room around the cell it moves to
so another grid whose cell boundaries don't line up still finds that point
navigable.

For each leg, `RoutePlanner` builds a fine 5 m approach grid around each stop
and a main leg grid over the stops' bounding box padded so the route can detour
around islands, expanding if needed. On multi-stop itineraries, `RoutePlanner`
prebuilds unique 5 m stop approaches and plans legs in parallel across CPU
cores, reusing each stop's approach across adjacent legs while preserving
deterministic leg order and earliest-leg failure reporting. When `CellMeters`
is `null`, the planner chooses `RoutePlanner.DefaultCellMeters` (20 m),
coarsens to power-of-two multiples of 5 m (20 m, 40 m, 80 m, ...) when a long
leg would exceed `MaxCellsPerLeg` (default 3,000,000), and refines when a
narrow channel closes on a coarse grid.

### Search cost, berth relaxation and simplification

The planner runs eight-neighbour A* without cutting blocked corners. Each step
pays its geodesic length multiplied by cost factors:

- **Comfort distance.** Steps within `ComfortMeters` (default 200 m) of any
  non-navigable cell cost up to 3× more right beside the obstacle, keeping the
  track in open water where there's room. Steps nearer than `ClearanceMeters`
  are forbidden outside the berth radius.
- **Berth relaxation.** Within `BerthRadiusMeters` (default 300 m) of any
  stop, water down to `BerthDepthMeters` is passable, `ClearanceMeters` isn't
  required, and hard-blocked regulated areas or hard avoid zones are
  downgraded to a high penalty rather than impassable so a stop stays
  reachable.
- **Preferences and penalties.** Preferred areas and lines scale step cost by
  `PreferredCostFactor` (default `0.5`). Soft-avoided areas, active S-124
  warnings (with a 60 m outer margin) and soft avoid zones multiply step cost
  so the route detours around them whenever navigable water exists.

After A* finds a cell path, line-of-sight simplification drops intermediate
vertices that a straight segment can skip. A shortcut is accepted only when it
stays inside passable cells, preserves directed traffic lane flow, keeps at
least the clearance of the path it replaces and doesn't enter higher-penalty
cells.

### Post-simplification finding repair

A raster grid can miss a narrow vector feature or let a simplified chord brush
a charted hazard or area boundary. When `RepairFindings` is `true` (the
default) and `sources.Charts` or `sources.Areas` is present, `RoutePlanner`
checks each simplified leg with `ChartCheck` and `AreaCheck`.

Clean legs return immediately without building extra grids. If any
`MustReview` finding lies farther than `BerthRadiusMeters` from the stops, the
planner builds a local 5 m patch grid around the affected sub-segment with an
exclusion buffer around each finding and re-routes it. It runs at most two
repair passes per leg and keeps a patch only when it strictly reduces the
`MustReview` findings away from the stops.

## Snap a point or query a navigability grid

Use `NavigableSnap.Snap` when you want to validate a user-clicked waypoint or
berth position without planning a full route:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;

var snap = NavigableSnap.Snap(
    sources,
    new GeoPosition(48.660, -123.140),
    new NavigableSnapRequest(
        MinimumDepthMeters: 3.0,
        ClearanceMeters: 50,
        SearchRadiusMeters: 5_000));

switch (snap.Status)
{
    case NavigableSnapStatus.Navigable:
        Console.WriteLine($"Navigable: depth {snap.DepthMeters:0.0} m, room {snap.ClearanceMeters:0} m");
        break;
    case NavigableSnapStatus.Moved:
        Console.WriteLine(
            $"Moved from {snap.Reason} by {snap.DistanceMeters:0} m on {snap.BearingDegrees:0}° " +
            $"to {snap.Position!.Value.Latitude:0.00000}, {snap.Position!.Value.Longitude:0.00000}");
        break;
    case NavigableSnapStatus.NotFound:
        Console.WriteLine($"Not navigable ({snap.Reason}) and no qualifying water within search radius");
        break;
}
```

`snap.Reason` is one of `land`, `uncharted`, `shoal`, `hazard`, `no_depth` or
`too_close` (navigable water, but closer than `ClearanceMeters` to an
obstacle).

Use `NavigabilityGrid.Build` when you want to inspect an area, test
connectivity between two positions or export a grid to your own algorithm:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

var extent = new BoundingBox(
    southLatitude: 48.45,
    westLongitude: -123.10,
    northLatitude: 48.60,
    eastLongitude: -122.55);

var gridRequest = new NavigabilityGridRequest(
    Extent: extent,
    CellMeters: 50,
    MinimumDepthMeters: 5.0);

if (gridRequest.CellCount() > NavigabilityGridRequest.MaxCells)
{
    gridRequest = gridRequest with { CellMeters = gridRequest.CellMetersFor(NavigabilityGridRequest.MaxCells) };
}

var grid = NavigabilityGrid.Build(sources, gridRequest);

var from = new GeoPosition(48.5119, -122.6052);
var to = new GeoPosition(48.5393, -123.0135);
var connection = grid.Connect(from, to);

if (connection.Connected)
{
    Console.WriteLine($"Connected; narrowest clearance on widest way is {connection.NarrowestClearanceMeters:0} m");
}
else
{
    Console.WriteLine($"Not connected: {connection.Reason}");
}
```

## Plan with tides and air draft

By default, `RoutePlanner` and `NavigabilityGrid` classify water against
static charted depths and ignore overhead clearances. Two options bring in
dynamic water level and bridge clearances:

- **`WaterLevel`** (`IWaterLevelField`). Pass a `WaterLevelSnapshot` for a
  single instant or a `WaterLevelPeriodMinimum` for the lowest water level
  over a passage window (S-98 Appendix D-2.5). `WaterLevelPeriodMaximum`
  computes the highest water level over a period when evaluating overhead
  clearances (which higher water reduces). The grid samples the field on a
  coarse 250 m sub-grid with vertical datum checks matching `ClearanceCheck`
  and bilinearly interpolates it before classifying navigable vs shoal cells.
  Positive tides can open a shoal bar and negative tides can close marginal
  water. Where water-level coverage is missing, returns `NoData` or has a
  vertical datum mismatch, the cell falls back conservatively to 0 m (static
  charted depth). Charted dangers and structures always remain at static chart
  datum.
- **`SafetyHeightMeters`.** Set this to the vessel's air draft plus required
  air gap. Overhead features whose S-101 portrayal raises `NavHazard` and
  whose charted vertical clearance is at or below `SafetyHeightMeters` mark
  their cells as `Hazard`. When you later run `RouteChecker`, `ChartCheck`
  also adjusts bridge span clearances for S-104 water level when the chart
  declares the clearance datum separation (`ClearanceDatumCheck`).

```csharp
using EncDotNet.S100.Navigation;

var departure = DateTime.UtcNow;
IWaterLevelField? waterLevel = sources.WaterLevel is { } wl
    ? new WaterLevelPeriodMinimum(wl, departure, departure.AddHours(6))
    : null;

var request = new RoutePlanRequest(stops, MinimumDepthMeters: 4.0)
{
    BerthDepthMeters = 2.5,
    SafetyHeightMeters = 18.0, // air draft + required air gap
    WaterLevel = waterLevel,
    At = departure,
};

var result = RoutePlanner.Plan(sources, request);
```

## Avoid regulated areas, warnings and custom zones

`RoutePlanner` separates hard blocks from soft detours:

- **Always hard-blocked away from stops.** When `sources.Areas` is present,
  in-force S-101 entry-prohibited areas (`restriction` 7), areas to be avoided
  (`restriction` 14) and traffic separation zones
  (`RouteAreaKind.SeparationZone`) block their cells outside
  `BerthRadiusMeters`, honouring polygon holes and finest-cell precedence. Use
  `AreaKindsOff` (constants in `RouteAreaKinds`) to ignore specific area kinds
  the same way `RouteCheckSettings.AreaKindsOff` does.
- **Soft avoidance (`RoutePlanAvoidance`).** By default, `Avoid` is
  `RoutePlanAvoidance.Warnings`, which heavily penalises active S-124
  navigational warning surfaces and curves (plus a 60 m buffer) so the route
  steers around them without stranding a stop inside a broad advisory. Combine
  flags to also detour around `CautionAreas`, `RestrictedAreas`, `Anchorages`
  and S-122 `ProtectedAreas`, or pass `RoutePlanAvoidance.None` to turn
  warning avoidance off.
- **Caller-supplied avoid zones (`AvoidZones`).** Add temporary exclusion
  polygons (`RouteAvoidZone.FromSurface`) or circles
  (`RouteAvoidZone.FromCircle`) in `RouteAvoidZoneMode.Hard` (impassable away
  from stops, downgraded to a high penalty inside `BerthRadiusMeters`) or
  `RouteAvoidZoneMode.Soft` (detoured around when navigable water exists).

Date ranges, seasons and S-124 validity and cancellations are evaluated at
`RoutePlanRequest.At` (`DateTimeOffset.UtcNow` when omitted).

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;

var workZone = new SurfacePart(
    ExteriorRing:
    [
        new GeoPosition(48.520, -122.820),
        new GeoPosition(48.520, -122.790),
        new GeoPosition(48.540, -122.790),
        new GeoPosition(48.540, -122.820),
        new GeoPosition(48.520, -122.820),
    ],
    InteriorRings: []);

var request = new RoutePlanRequest(stops, MinimumDepthMeters: 5.0)
{
    At = DateTimeOffset.UtcNow,
    Avoid = RoutePlanAvoidance.Warnings
          | RoutePlanAvoidance.CautionAreas
          | RoutePlanAvoidance.ProtectedAreas,
    AvoidZones =
    [
        RouteAvoidZone.FromCircle(new GeoPosition(48.530, -122.700), radiusMeters: 500, RouteAvoidZoneMode.Hard),
        RouteAvoidZone.FromSurface(workZone, RouteAvoidZoneMode.Soft),
    ],
};

var result = RoutePlanner.Plan(sources, request);
```

## Avoid forecast weather and tropical cyclones

Set `RoutePlanRequest.Weather` (`RoutePlanWeather`) to route around forecast
wind and wave exceedances in `sources.Weather` and tropical cyclone wind radii
and forecast cones in `sources.Cyclones` over `[At, ForecastEnd]` (or at `At`
alone when `ForecastEnd` is omitted):

- Forecast wind speeds above `MaxWindKnots`, wave heights above
  `MaxWaveHeightMeters`, cyclone forecast cones and weaker tested cyclone
  radii apply soft routing penalties so the route detours when a navigable way
  exists.
- Cyclone wind radii at or above
  `TropicalCycloneCheckSettings.EffectiveMustReviewInside` (default 50 kt)
  hard-block cells away from stops, downgraded to a high penalty inside
  `BerthRadiusMeters`. If no detour exists, planning fails with
  `Blockage.Kind == "weather_or_cyclone"`.

```csharp
using EncDotNet.S100.Navigation;

var departure = DateTimeOffset.UtcNow;
var request = new RoutePlanRequest(stops, MinimumDepthMeters: 5.0)
{
    At = departure,
    Weather = new RoutePlanWeather
    {
        MaxWindKnots = 25,
        MaxWaveHeightMeters = 2.5,
        Cyclones = TropicalCycloneCheckSettings.Default,
        ForecastEnd = departure.AddHours(24),
    },
};

var result = RoutePlanner.Plan(sources, request);
```

## Prefer fairways and follow traffic lanes

`RoutePlanRequest` accepts chart-derived routing guidance directly as
geometries so `EncDotNet.S100.Navigation` stays decoupled from S-101 dataset
types:

- **`PreferredAreas` and `PreferredLines`** (such as S-101 `Fairway`,
  `DredgedArea` and `RecommendedTrack`). Cells inside preferred areas or along
  preferred lines multiply step cost by `PreferredCostFactor` (default `0.5`,
  in `(0, 1]`).
- **`DirectedLanes`** (`RouteDirectedLane(Surface, OrientationDegrees)`), such
  as S-101 `TrafficSeparationSchemeLanePart` or `RecommendedTrafficLanePart`.
  Steps opposing the lane's orientation (more than about 110° off) are
  forbidden outside `BerthRadiusMeters`; near-perpendicular crossings are
  allowed at a slight penalty (COLREGs Rule 10(c)); steps aligned within ±60°
  receive a mild cost discount. Line-of-sight simplification preserves lane
  flow around bends.

To extract these from loaded S-101 (or translated S-57) datasets in a catalog:

```csharp
using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;

var preferredAreas = new List<SurfacePart>();
var preferredLines = new List<IReadOnlyList<GeoPosition>>();
var directedLanes = new List<RouteDirectedLane>();

foreach (var dataset in catalog.Datasets)
{
    if (dataset.Data is not S101DatasetData s101)
        continue;

    foreach (var feature in new S101VectorSource(s101.Dataset).GetFeatures())
    {
        if (feature is not IS100Feature s100)
            continue;

        if (feature.FeatureType is "Fairway" or "DredgedArea")
        {
            preferredAreas.AddRange(s100.Surfaces);
        }
        else if (feature.FeatureType is "RecommendedTrack")
        {
            preferredLines.AddRange(s100.Curves);
        }
        else if (feature.FeatureType is "TrafficSeparationSchemeLanePart" or "RecommendedTrafficLanePart"
            && feature.Attributes.TryGetValue("orientationValue", out var raw)
            && raw is not null
            && double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var orientation))
        {
            foreach (var surface in s100.Surfaces)
                directedLanes.Add(new RouteDirectedLane(surface, orientation));
        }
    }
}

var request = new RoutePlanRequest(stops, MinimumDepthMeters: 5.0)
{
    PreferredAreas = preferredAreas,
    PreferredLines = preferredLines,
    DirectedLanes = directedLanes,
};
```

## Ask for alternative routes

Set `Alternatives` between `1` and `RoutePlanRequest.MaxAlternatives` (`3`) to
request topologically distinct routes in `result.Alternatives` while keeping
the optimal route in `result.Plan`:

```csharp
using EncDotNet.S100.Navigation;

var result = RoutePlanner.Plan(sources, new RoutePlanRequest(stops, MinimumDepthMeters: 5.0)
{
    Alternatives = 3,
});

if (result.Plan is { } primary)
{
    Console.WriteLine($"Primary: {primary.DistanceMeters / 1852:0.0} NM");
    for (var i = 0; i < result.Alternatives.Count; i++)
    {
        var alt = result.Alternatives[i];
        var deltaNm = (alt.DistanceMeters - primary.DistanceMeters) / 1852;
        Console.WriteLine($"Alternative {i + 2}: {alt.DistanceMeters / 1852:0.0} NM (+{deltaNm:0.0} NM)");
    }
}
```

Each candidate reuses the same built leg grids with inflated step costs along
prior candidates' interior corridors (excluding stop approaches). A candidate
is kept only when its interior overlaps every prior candidate by less than
60 % and its length stays within the detour cap (`1.85×` the primary leg, or
`+2 km` on short legs). On multi-stop itineraries, per-leg alternatives are
combined into distinct full-itinerary plans ordered by total distance. When
only one passage exists, `result.Alternatives` is empty.

## Handle a failed plan

When `RoutePlanner.Plan` returns `Plan == null`, `result.Failure` explains
why:

- `stop_not_navigable`: `StopIndex` has no navigable water within
  `SnapRadiusMeters` at `BerthDepthMeters`.
- `no_navigable_way`: no passable path joins stop `LegIndex` and stop
  `LegIndex + 1`. `Failure.Blockage` (`RoutePlanBlockage`) classifies the
  bottleneck and gives `Location`, `ClosestFrom` and `ClosestTo` on each
  reachable side, plus `ControllingDepthMeters` or `GapExtent` when relevant:

| `Blockage.Kind` | Meaning | What to inspect or adjust |
|---|---|---|
| `land_barrier` | Land separates the reachable basins. | Check that stops are in connected waters, or add a via point around a peninsula or island. |
| `shoal_bar` | Water shallower than `MinimumDepthMeters` blocks the crossing. `ControllingDepthMeters` gives the controlling depth. | Wait for a higher tide (`WaterLevel`), lower `MinimumDepthMeters` if appropriate, or choose another passage. |
| `uncharted_gap` | Uncharted cells separate the two sides. `GapExtent` gives the gap's bounding box. | Load charts covering `GapExtent`. |
| `hazard_or_structure` | Charted dangers or structures block the passage. | Inspect the chart at `Location`, or add a via point. |
| `bridge_clearance` | An overhead feature is at or below `SafetyHeightMeters`. | Check the charted clearance at `Location` or choose another route. |
| `prohibited_area` | An in-force prohibited area, area to be avoided or separation zone blocks the passage. | Review the restriction, add `AreaKindsOff` if permitted, or route around it. |
| `avoid_zone` | A caller-supplied hard `RouteAvoidZone` blocks the passage. | Adjust the zone or switch it to `RouteAvoidZoneMode.Soft`. |
| `weather_or_cyclone` | A hard-blocked tropical cyclone wind radius (`EffectiveMustReviewInside`) blocks the passage. | Wait for the storm to clear, adjust `Weather.Cyclones`, or choose another passage. |
| `clearance_too_wide` | A channel is navigable, but narrower than `ClearanceMeters`. | Reduce `ClearanceMeters`. |
| `mixed` | More than one obstacle type forms the barrier. | Inspect `Location`, `ControllingDepthMeters` and `GapExtent`. |

## Repair an existing route

When you already have a route — for example, edited by hand or imported from
RTZ or S-421 — and want to fix specific hazards, prohibited areas, active
S-124 warnings or new avoid zones without disturbing clean legs, call
`RoutePlanner.Repair`:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;

var repaired = RoutePlanner.Repair(
    sources,
    new RouteRepairRequest(existingWaypoints, MinimumDepthMeters: 5.0)
    {
        BerthDepthMeters = 2.5,
        At = DateTimeOffset.UtcNow,
        Avoid = RoutePlanAvoidance.Warnings,
        AvoidZones = [RouteAvoidZone.FromCircle(new GeoPosition(48.520, -122.800), 300)],
        MaxIterations = 2,
    });

Console.WriteLine(
    $"Changed={repaired.Changed}, findings {repaired.InitialFindingCount} -> {repaired.RemainingFindingCount}");
foreach (var leg in repaired.Legs)
{
    if (leg.Changed)
        Console.WriteLine($"Leg {leg.Index}: {leg.InitialFindings} -> {leg.RemainingFindings} findings");
}
```

- Findings within `BerthRadiusMeters` of the route's overall departure
  (`Waypoints[0]`) and arrival (`Waypoints[^1]`) are ignored; intermediate
  waypoints are not treated as berth ends.
- Clean legs keep their exact input waypoints and build zero grids.
- Offending stretches (including stretches spanning an offending intermediate
  waypoint) are locally re-routed on 5 m patch grids (or
  `RouteRepairRequest.CellMeters`) for up to `MaxIterations` passes (default
  2, max 5), keeping only strict reductions in finding count.

## Check and export the planned route

`RoutePlanner.Plan` returns waypoints (`RoutePlan`), not vessel speeds,
squat or a full time-varying UKC or weather evaluation. Turn the planned
waypoints into a `PassagePlan`, check it with `RouteChecker`, and export it to
RTZ when ready:

```csharp
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Routes.Rtz;

var plan = result.Plan!;
var legs = new List<PassageLeg>(plan.Waypoints.Count - 1);
for (var i = 0; i + 1 < plan.Waypoints.Count; i++)
{
    legs.Add(new PassageLeg
    {
        Points = [plan.Waypoints[i], plan.Waypoints[i + 1]],
        PortLimit = Length.FromMetres(100),
        StarboardLimit = Length.FromMetres(100),
        Speed = Speed.FromKnots(8),
        Draft = Depth.FromMetres(3.5),
        Squat = Depth.FromMetres(0.3),
        RequiredUkc = Depth.FromMetres(1.0),
    });
}

var passage = new PassagePlan(legs, DateTimeOffset.UtcNow)
{
    AirDraft = Length.FromMetres(16),
    RequiredAirGap = Length.FromMetres(2),
};

var checker = new RouteChecker(sources);
var report = checker.Check(passage, new RouteCheckSettings
{
    SafetyContour = Depth.FromMetres(5),
    SafetyDepth = Depth.FromMetres(5),
    At = passage.Departure!.Value,
});
Console.WriteLine($"Check verdict: {report.Verdict.Kind}");

var rtz = new RtzRoute
{
    Info = new RtzRouteInfo { RouteName = "Planned passage" },
    Waypoints =
    [
        .. plan.Waypoints.Select((position, index) => new RtzWaypoint
        {
            Id = index + 1,
            Position = position,
        }),
    ],
};
RtzWriter.Write(rtz, "planned-passage.rtz", RtzVersions.V1_2);
```

See [How a route check works](how-a-route-check-works.md) for how
`RouteChecker` evaluates every check, [Route checks and under-keel
clearance](route-checks.md) for every finding code, and the
[`EncDotNet.S100.Datasets.S421` README](../src/EncDotNet.S100.Datasets.S421/README.md#write-a-dataset)
to write an S-421 route plan instead of RTZ.

## Reuse sources across plans

Keep one `RouteCheckSources` bundle (or use `RouteCheckSourceCache`) for as
long as the loaded datasets don't change:

- Every source in `RouteCheckSources` is safe to call from several threads at
  once.
- `RouteCheckSources` carries a thread-safe, 64 MB LRU cache of 128 × 128
  depth-independent base tiles (water mask and least charted depth) and
  per-depth and safety-height hazard overlays. Repeated calls to
  `NavigableSnap.Snap` and `RoutePlanner.Plan`, overlapping legs, depth or
  safety-height tweaks and different `WaterLevel` snapshots all reuse those
  cached base tiles.
- Reusing the same `RouteCheckSources` between `RoutePlanner.Plan` and
  `RouteChecker.Check` also shares the S-101 spatial indexes and S-102 grids.

## Use from the MCP server

The MCP server wraps these APIs as `plan_route`, `repair_route` and
`get_navigability_grid`, automatically extracting S-101 fairways, dredged
areas, recommended tracks and directed traffic lanes from the loaded charts,
running a trailing `check_route` summary, and optionally sweeping a departure
window across primary and alternative routes. See
[Plan a route](mcp-server.md#plan-a-route) and
[Navigability over an area](mcp-server.md#navigability-over-an-area).
