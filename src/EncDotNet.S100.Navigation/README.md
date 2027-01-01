# EncDotNet.S100.Navigation

`EncDotNet.S100.Navigation` holds route-planning and passage-checking
calculations that combine S-100 products and weather data: navigability grids
(`NavigabilityGrid`), navigable-water snapping (`NavigableSnap`), A* route
planning (`RoutePlanner`), leg distances and ETAs, tidal-gate timing checks
(`TimingCheck`), depth cross sections (`CrossSection`), live sonar ahead of the
vessel (`LookAheadEvaluator`), and `RouteChecker`, which checks a route against the chart,
navigational warnings, restricted and protected areas, the under-keel
clearance (UKC), and forecast wind, waves and tropical cyclones. The UKC check
computes, at each sample's ETA:

```text
UKC = charted depth + water level − draft − squat
```

and compares it with the required UKC. Charted depth comes from S-102, with
S-101 as a low-confidence fallback; water level comes from S-104. The package
depends only on `EncDotNet.S100.Core`. Data reaches it through small source
interfaces, gathered in one `RouteCheckSources` bundle, so it never loads a
file itself. `CatalogRouteCheckSources` in `EncDotNet.S100.Datasets.Pipelines`
builds the bundle from loaded datasets, and `RouteCheckSourceCache` keeps one
per set of loaded datasets. Every source is safe to call from several threads
at once, so one bundle can serve concurrent checks.

This is a calculation aid for exploring data. It isn't for navigation.

## Install

```bash
dotnet add package EncDotNet.S100.Navigation
```

To check a passage against loaded datasets, also install
`EncDotNet.S100.Datasets.Pipelines` and a CRS backend such as
`EncDotNet.S100.Crs.ProjNet`.

## Check a route

`RouteChecker` runs every check on a plan and returns one `RouteCheckReport`:
the findings of the chart, area, warning, clearance and weather checks in one sorted
list, a verdict, and whether each check ran. Create one checker per sources
bundle and keep it while the data is loaded:

```csharp
var sources = CatalogRouteCheckSources.FromDatasets(catalog.Datasets, new ProjNetCrsTransformFactory());
var checker = new RouteChecker(sources);

var report = checker.Check(plan, RouteCheckSettings.FromMarinerSettings(marinerSettings, DateTimeOffset.UtcNow));

Console.WriteLine($"{report.Verdict.Kind}: {report.Verdict.Headline?.Title}");   // MustReview: Crosses land
foreach (var check in report.Checks)
{
    Console.WriteLine($"{check.Name}: {check.State} {check.Reason}");             // clearance: Skipped draft_missing
}
```

- **Verdict.** `MustReview` when any finding is Must review or the clearance
  is below your setting; then `WaterLevelEndsBeforeArrival`; then `Check` for
  Check findings or a tight or incomplete clearance; else `Clear`. The
  headline is the Must review finding with the lowest
  `RouteFindingCode.HeadlineRank`, or the first Check finding.
- **Skipped checks.** A check that can't run says why rather than finding
  nothing (`RouteCheckReasons`): no charts, areas, warnings, depth or water
  level in the sources, or a leg without a draft (`draft_missing`). Without
  a safety contour and safety depth the chart check runs `Partial`
  (`safety_settings_missing`): land, drying ground and coverage only.
- **Reuse.** The checks keep what the last run computed. The chart sweep is
  reused while the legs, depth settings and corridor override are unchanged,
  and the clearance check's depth profile is reused leg by leg, so changing
  the departure resamples nothing and moving a waypoint resamples only the
  legs that meet there. `RouteCheckSettings.DepartureWindow` adds a departure
  sweep (`report.Departures`), which a departure change alone doesn't redo.
- **Shared work.** `RouteTrack` (the legs' distances and corridor
  half-widths, `PositionAt` and `PathBetween`) and the `PassageSchedule` are
  built once per run and shared by every check through `RouteCheckContext`.
- **Your own checks.** Implement `IRouteCheck` and pass it as
  `additionalChecks`, or pass exactly the checks to run, such as
  `new RouteChecker(sources, [new ClearanceCheck()])`.

`RouteCheckOptions` tunes every check at once: `DefaultLimit` (50 m) and
`Formatter` apply to all of them, and `Chart`, `Areas`, `Warnings`,
`Clearance` and `Weather` tune each one. `Check` may be called from several threads at once.

[How a route check works](../../docs/how-a-route-check-works.md) explains
which dataset feeds each check, the time and keel rules, the verdict and
each check's status. The
[route check sample](../../samples/EncDotNet.S100.Samples.RouteCheck/README.md)
runs a check end to end.

## Run one check

Each built-in check is an `IRouteCheck<TDetail>`, and its `Run` returns a
`RouteCheckOutcome<TDetail>`: the findings, the state and reason, and the
check's own result, typed, with no cast. Build a `RouteCheckContext` for the
run and pass it:

```csharp
var context = new RouteCheckContext(plan, settings, sources);
var chart = new ChartCheck().Run(context);

Console.WriteLine($"{chart.State}: {chart.Findings.Count} findings");
Console.WriteLine(chart.Detail?.LengthMeters);                    // null only when skipped
```

| Check | `Name` | `Detail` | In the report |
|---|---|---|---|
| `ChartCheck` | `chart` | `ChartCheckResult`: each leg's corridor | `report.Chart` |
| `AreaCheck` | `areas` | `AreaCheckResult`: every area near the route | `report.Areas` |
| `WarningCheck` | `warnings` | `WarningCheckResult`: every warning near the route | `report.Warnings` |
| `ClearanceCheck` | `clearance` | `ClearanceCheckResult`: the `PassageCheckResult` and the departure sweep | `report.Clearance`, `report.Departures` |
| `WeatherCheck` | `weather` | `WeatherCheckResult`: the limits used, the samples, the verdict and the departure sweep | `report.Weather` |

A check object keeps what its last run computed, as it does inside a
checker, so keep one per sources bundle when you run it often. A check of
your own can implement `IRouteCheck<TDetail>` too, and
`report.Detail<TDetail>(name)` gives its result back.

## Check a passage

This example builds the sources from a catalog of loaded datasets, describes a
two-leg passage, and checks its under-keel clearance:

```csharp
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

IDatasetCatalog catalog = /* S-102, S-101 and S-104 datasets */;
var sources = CatalogRouteCheckSources.FromDatasets(catalog.Datasets, new ProjNetCrsTransformFactory());

var a = new GeoPosition(50.672, -0.978);
var b = new GeoPosition(50.725, -1.040);
var c = new GeoPosition(50.763, -1.105);
PassageLeg Leg(GeoPosition from, GeoPosition to, double knots) => new()
{
    Points = [from, to],
    Speed = Speed.FromKnots(knots),
    Draft = Depth.FromMetres(11.5),
    Squat = Depth.FromMetres(0.3),
    RequiredUkc = Depth.FromMetres(1.0),
};

var plan = new PassagePlan([Leg(a, b, 12), Leg(b, c, 8)], DateTimeOffset.Parse("2021-04-01T07:10:00Z"));
var settings = new RouteCheckSettings { At = DateTimeOffset.UtcNow };   // used only when the plan has no departure

var result = new ClearanceCheck().Run(new RouteCheckContext(plan, settings, sources)).Detail!.Clearance;

Console.WriteLine(result.Verdict);                        // BelowSetting, MeetsSettings, ...
Console.WriteLine(result.Minimum?.ClearanceMeters);       // smallest margin's UKC
Console.WriteLine(result.Minimum?.Time);                  // and when it occurs
foreach (var gap in result.Gaps)
{
    Console.WriteLine($"{gap.Kind}: {gap.StartDistanceMeters:F0}–{gap.EndDistanceMeters:F0} m");
}
```

Each `PassageLeg` carries the effective values for that leg: its points,
geometry, cross-track limits, speed, draft, squat and required UKC. Resolve
route defaults and per-leg overrides before you build it. Every check reads
the same legs. The clearance check needs a draft on every leg, and is
skipped (`draft_missing`) without one; everything else is optional:

- Without a speed, there are no ETAs, and every sample uses the departure
  time. Without a departure, the plan leaves at `RouteCheckSettings.At`.
- Without a required UKC, the check uses 0 m and sets `NoMarginSet`.
- Squat is the leg's fixed allowance (`Squat`) by default. Set
  `SquatEstimate` to estimate it from the leg's speed instead (see
  [Squat from speed](#squat-from-speed)).
- The speed is the speed over ground. S-111 currents aren't applied.

### Squat from speed

`SquatEstimate` estimates the maximum squat with Barrass's simplified
formula, where `Cb` is the block coefficient and `V` the speed in knots:

| Waterway | Squat |
|---|---|
| `SquatWaterway.OpenWater` | `Cb × V² / 100` m |
| `SquatWaterway.Confined` | `Cb × V² / 50` m |

```csharp
var leg = new PassageLeg
{
    Points = [new GeoPosition(50.80, -1.10), new GeoPosition(50.76, -1.05)],
    Speed = Speed.FromKnots(10),
    Draft = Depth.FromMetres(11.5),
    Squat = Depth.FromMetres(0.3),                  // used when the leg has no speed
    SquatEstimate = new SquatEstimate(0.8),         // 0.8 × 10² / 100 = 0.8 m
};

AppliedSquat squat = leg.AppliedSquat;              // 0.8 m, SquatSource.Estimated
```

- The estimate replaces the fixed `Squat` on a leg with a positive speed. A
  leg without a speed keeps the fixed allowance. Without a `SquatEstimate`
  (the default) every leg uses the fixed allowance, as before.
- Both the clearance check (UKC) and the chart check's keel
  (`Draft + squat + RequiredUkc`) use `PassageLeg.AppliedSquat`. Each
  `UkcSample` reports the squat in `SquatMeters` and where it came from in
  `SquatSource`.
- `LookAheadVessel.SquatEstimate` does the same for the look-ahead, from the
  speed over the ground.
- Squat depends on speed through the water. The leg's speed is over the
  ground unless the plan's speeds are through the water, so in a current the
  estimate is approximate.
- The formula suits depth-to-draft ratios of about 1.1 to 1.4 and
  overestimates in deep water. It gives one maximum sinkage; trim (bow or
  stern, by `Cb` above or below about 0.7) isn't modelled. Source: C. B.
  Barrass, *Ship Squat and Interaction* (2009).

## What the result says

Each sample stands for a stretch of the leg of at most
`PassageCheckOptions.SampleSpacingMeters` (default 50 m) and carries the
shallowest depth found in it. Along S-102 the check steps at half the finest
grid cell, so it doesn't skip any cell the leg crosses. A sample's `State` is
one of:

| State | Meaning |
|---|---|
| `MeetsSettings` | UKC is at least 0,5 m above the required UKC. |
| `Tight` | UKC meets the required UKC with less than 0,5 m to spare. |
| `BelowSetting` | UKC is less than the required UKC. |
| `NoData` | There's no charted depth, or no water level that can be applied. |

A source can add harmonic tide predictions after S-104
(`WaterLevelSources.WithFallback`): a series of kind
`WaterLevelSourceKind.Prediction`, whose `WaterLevelSourceInfo` carries the
station, its name, its distance and, for a subordinate station, its reference
station. S-104 wins wherever it covers a point and time. A predicted sample is
lower confidence (`WaterLevelPredicted`): it's the astronomical tide only, not
a forecast. The findings name the stations: `confidence.water_level_predicted`
(Info) for each stretch on predicted water, and
`clearance.tight_on_predicted` (Check) where such a stretch is Tight or below
your setting. A prediction has no time range, so it doesn't set the departure
window.

The water level counts as missing outside the S-104 extent or time range,
where a value is NoData, or where its vertical datum differs from the charted
depth's. A datum mismatch is reported as a gap and the two values are never
added. A datum that isn't declared, or isn't an S-100 vertical datum code,
can't be confirmed. In that case the water level is applied and the sample is
lower confidence.

Where a chart cell stands in for S-102, `ChartedDepth.Product` is the cell's own
product: a translated S-57 cell says `S-57`. `PassageSources.FallbackProducts`
lists them for the result, and `ClearanceDetails.DepthProducts` for a finding.

Confidence is separate from the state. A sample's `Confidence` lists why it's
lower confidence (`ChartedDepthFromS101`, `DatumUnconfirmed`,
`WaterLevelPredicted`), and the state
still says whether the clearance meets, is tight or is below. Legs, the
minimum, the whole result and each departure option combine their samples'
reasons the same way. A departure that meets your settings with lower
confidence still meets them.

`Verdict` follows this priority:

1. `WaterLevelEndsBeforeArrival`
2. `BelowSetting`
3. `IncompleteData`
4. `MeetsSettingsTight`
5. `MeetsSettings`

`Gaps` and `LowConfidence` list the affected stretches, with their distances
and times. Stretches of one kind less than 100 m apart are reported as one,
and low-confidence stretches shorter than 100 m are left out (the samples
still carry their confidence); `PassageCheckOptions.StretchMergeGapMeters`
and `MinimumLowConfidenceStretchMeters` tune this. `Legs` summarises each leg, and `Sources` names the datasets,
stations and datums that were used.

## Recompute cheaply

The clearance check splits its work in two. Sampling walks the legs, reads
the charted depths and finds the covering S-104 series: the slow, spatial
step, which depends only on the legs' points and geometry. Evaluating
applies times and vessel values to those samples. A `ClearanceCheck` keeps
its last samples for the same sources bundle and options, so:

- changing the departure, speed, draft, squat or required UKC samples
  nothing again
- moving a waypoint samples only the legs whose points changed

`RouteCheckSettings.DepartureWindow` adds a departure sweep, evaluated over
the same samples, in `ClearanceCheckResult.Departures` (`report.Departures`):

- `DepartureRange.Between(from, to, step)` sweeps fixed departures.
- `DepartureRange.WaterLevelData(step)` sweeps the whole time range of the
  S-104 data that covers the route, starting at the first whole step. Over
  a long forecast, the step widens so the sweep stays under `maxDepartures`
  (default 2000). Without S-104 coverage there's no sweep.

Where no water-level dataset covers part of the route, the sweep judges that
stretch, per departure, with the lowest water level applied anywhere on the
route during that departure's passage, capped at chart datum (0 m). If the
charted depth at that level meets the setting there, the departure can still
meet your settings, with `ConfidenceReasons.WaterLevelFromLowestLow` (or
`WaterLevelAtChartDatum` when no water level was applied during the passage,
so 0 m was used); otherwise the stretch is "no data" and the departure doesn't
meet them. The passage check itself still reports
the stretch as a `NoWaterLevelCoverage` gap.

`DepartureSweep.Windows()` returns the runs of departures that meet the
settings, `NearestMeeting(departure)` the meeting departure closest to one,
and `ArrivalAfterDataEnds()` the departures that arrive after the water-level
data ends. The check keeps its last sweep too, which a changed departure
alone doesn't redo.

## ETAs on their own

`PassageSchedule.Compute(legs, departure)` returns each leg's distance,
duration and start and end ETA, and the arrival time. `EtaAt(leg, distance)`
gives the ETA at any point along a leg.

## Check a route against the chart

`ChartCheck` checks a route against charted land, drying ground and the
extent of the loaded charts, and, given the mariner's depths, against charted
dangers and the safety contour. It reads charted features through
`IRouteChartSource` (`sources.Charts`), and S-102 through the same
`IChartedDepthSource` the clearance check uses (`sources.Depth`), reading only
its S-102 surfaces (`SampleBathymetry`).

The chart source also portrays the corridor's features at the check's safety
contour and safety depth, and each feature keeps the S-101 alerts its
portrayal raises (`RouteChartFeature.Alerts`: `NavHazard`, `ProhAre` with
its kind of area, `SafetyContour`). Features of no other kind that raise one,
such as buoys and piles, come back as `RouteChartFeatureKind.Alerted`. A
source built from processors (the viewer, `s100 mcp serve`) can always
portray; `FileDatasetCatalog.Build` and `LoadedDatasetProjector.Project` need
a Lua engine for it.

```csharp
var sources = CatalogRouteCheckSources.FromDatasets(catalog.Datasets, new ProjNetCrsTransformFactory());

var plan = new PassagePlan(
[
    new PassageLeg
    {
        Points = [a, b],
        PortLimit = Length.FromMetres(185),
        StarboardLimit = Length.FromMetres(185),
        Draft = Depth.FromMetres(11.5),       // this leg's dangers are also judged against draft + squat + UKC
        Squat = Depth.FromMetres(0.3),
        RequiredUkc = Depth.FromMetres(1.0),
    },
    new PassageLeg { Points = [b, c] },       // both sides use RouteCheckOptions.DefaultLimit (50 m)
]);

// The mariner's safety contour and safety depth turn on the depth and danger checks.
var settings = RouteCheckSettings.FromMarinerSettings(marinerSettings, DateTimeOffset.UtcNow);

foreach (var finding in new ChartCheck().Run(new RouteCheckContext(plan, settings, sources)).Findings)
{
    Console.WriteLine($"{finding.Group} {finding.Code} at {finding.Distance?.TotalMetres:F0} m: {finding.Meta}");
}
```

Each leg's corridor reaches `PortLimit` to port of the track and
`StarboardLimit` to starboard. Both are **half-widths**, measured from the
track to one edge, the same as S-421 and RTZ cross-track limits, so the full
corridor is their sum. `RouteCheckSettings.CorridorOverride` replaces every
leg's limits with one half-width.

| Code | Group | When |
| --- | --- | --- |
| `route_check.crosses_land` | MustReview | The track crosses a `LandArea`, or a `Coastline` where no land area is charted |
| `route_check.crosses_drying` | MustReview | The track crosses a `DepthArea` that dries (DRVAL1 below the datum) |
| `route_check.land_in_corridor` | Check | Land reaches inside the cross-track limits, but the track doesn't cross it |
| `route_check.drying_in_corridor` | Check | The same for drying ground |
| `data.outside_chart_coverage` | Check | The track leaves the `DataCoverage` of every loaded cell |
| `data.datasets_not_read` | Check | The host has datasets on the route open that it couldn't read (`RouteCheckSettings.UnreadDatasets`) |
| `route_check.danger_in_corridor` | MustReview | A wreck, obstruction or rock inside the limits is shallower than the threshold, or of unknown depth |
| `route_check.danger_near_route` | Check | The same within the near band (`RouteCheckSettings.NearbyDistance`, default 0,1 NM) beyond the limits |
| `route_check.aid_to_navigation` | Check | An aid to navigation whose portrayal raises `NavHazard`, inside the limits (Info in the near band) |
| `route_check.structure_on_track` | MustReview | A structure that raises `NavHazard` within `RouteCheckSettings.TrackClearance` (default 30 m) of the track line |
| `route_check.structure_in_corridor` | Check | Such a structure elsewhere inside the limits (Info in the near band) |
| `route_check.overhead_on_route` | Check | A bridge, span, overhead cable or pipeline, or conveyor inside the limits (Info in the near band). MustReview for a span whose clearance (`HazardDetails.VerticalClearance`: at the water level at the ETA when `ClearanceAdjustment` is `Adjusted`, else charted) is at or below `PassagePlan.AirDraft` + `RequiredAirGap`; Check for one that clears it only at that water level |
| `route_check.crosses_safety_contour` | MustReview | The track crosses depth, dredged or drying areas shallower than the safety contour, or another feature that raises the `SafetyContour` alert |
| `route_check.safety_contour_in_corridor` | Check | Such areas reach inside the limits, but the track doesn't cross them |
| `route_check.berth_structures` | Info | Structures that raise `SafetyContour` (except a breakwater or other non-berth structure the track line cuts) within `RouteCheckSettings.BerthRadius` (default 100 m) of the departure or arrival, one finding per end |
| `route_check.soundings_below_safety_contour` | Check | Soundings inside the limits, in deeper areas, are no deeper than the safety contour (S-101 `SOUNDG03`) |
| `route_check.crosses_s102_shoal` | MustReview | The track crosses S-102 cells shallower than the safety contour |
| `route_check.s102_shoal_in_corridor` | Check | S-102 cells shallower than the safety contour inside the limits, off the track |

Crossings of the track are found exactly. Ground that only reaches into the
corridor is found at cross-sections every
`ChartCheckOptions.StationSpacingMeters` (default 10 m). Where cells overlap,
only the finest cell at a place counts (`CellScaleRanking`), so a coarse cell's
generalised land doesn't fire where a finer cell charts water.

The depth checks run only when the settings have both a safety contour and a
safety depth. Dangers are judged against the safety contour, as the S-101
portrayal's `UDWHAZ05` judges them, and, on a leg with a draft, against that
leg's draft + squat + required UKC on the static charted depth; the meta line
names the threshold that fired. A danger counts wherever it lies, also inside
water already shallower than the safety contour. Aids to navigation, structures and
overhead features (`HazardDetails`, classed by `RouteHazardClasses`) come from
the alerts the chart source tags them with, and need no depth settings.
A structure that raises `SafetyContour` (`SafetyContourFeatureDetails`) is
titled for the structure ("Crosses a structure"), not for depth. A danger
without a `valueOfSounding` is judged by its `defaultClearanceDepth`
(`DangerDetails.DepthIsDefault`), but its meta line describes its water level
("floating", "awash") rather than showing that stand-in as a depth.
Adjacent shallow areas, soundings and S-102 cells merge into one span, so a
long bank is one finding. `ChartCheck.Dangers.cs` writes out the rules.

Once the cells' indexes are built (the first check), checking the 24 NM Solent
route against 17 UKHO trial cells takes about 50 ms, and re-checking the two
legs either side of a dragged waypoint about 11 ms. Its findings don't depend
on time, so the check keeps its last sweep and reuses it while the legs, the
depth settings, the corridor override, the options and the sources are
unchanged. The wording comes from `RouteCheckOptions.Formatter`, so hosts can
pass their own resources.

`SkinOfTheEarth` holds the water, land and drying rules the route check and
the viewer's pick report share.

## Check a route against navigational warnings

`WarningCheck` checks a route against S-124 navigational warnings
(Editions 1.0.0 and 2.0.0): which ones cross its corridor or come near it, and
whether each is in force while the vessel is there. It reads the warnings
through `IRouteWarningSource` (`sources.Warnings`), which gives the parts near
each leg and the set of every loaded warning, including cancellations and
in-force bulletins. The catalog bundle has one part per S-124 `NavwarnPart`,
with its geometry and affected areas; `RouteWarningList` wraps a list you
already have:

```csharp
var outcome = new WarningCheck().Run(new RouteCheckContext(
    plan,                                          // legs with cross-track limits and speeds, and the departure
    new RouteCheckSettings { At = viewTime },      // used only when the plan has no departure
    sources));

foreach (var finding in outcome.Findings)
{
    Console.WriteLine($"{finding.Group} {finding.Title}: {finding.Meta}");
}
```

A line or area **crosses** when it touches the track or comes within the
leg's cross-track limit on its side. A warning is **near** when it comes
within `RouteWarningOptions.NearDistanceMeters` of the track (default 0,5 NM),
or is a point inside the corridor. The time is the ETA where the vessel meets
the warning; where a leg has no ETA, the plan's departure; and without one,
`RouteCheckSettings.At`. A warning is cancelled when
`NavigationalWarningSet.WithdrawnAt` withdraws it by the time the vessel gets
there: its cancellation date passes, another warning cancels it
(`References`, category 1) and was published by then, or the latest in-force
bulletin for its series, published after it, leaves it out (S-124 Edition
2.0.0 §9.2.1). Without a set, `RouteWarningList` builds one from its warnings.
The viewer's Warning card and Navigational warnings panel judge with the same
set, so they agree. A finding's `WarningDetails.Withdrawal` says why; one left out of
a bulletin reads "Navigational warning 105/26 not in in-force bulletin
NAVAREA X 110/26".

| Code | Group | When |
| --- | --- | --- |
| `s124.on_route` | MustReview | Crosses the corridor and in force |
| `s124.near_route` | Check | Near the route and in force |
| `s124.not_in_force` | Info | On or near the route, but no validity range overlaps the vessel's time there |
| `s124.cancelled` | Info | On or near the route, but cancelled by then |

Every finding has category `Warning`, the part's feature, and
`WarningDetails` with the message, relation, status and the times it was
judged at. `WarningCheckResult.Matches` (`report.Warnings`) also lists the
warnings near the route that give no finding. The meta line names the series
and number, the locality, the validity and the status; the wording comes from
`RouteCheckOptions.Formatter`.

## Check a route against the weather

`WeatherCheck` samples the track every `WeatherCheckOptions.SampleSpacingMeters`
(1 NM) at the vessel's ETA and compares forecast wind speed at 10 m and
significant wave height with the vessel's limits. It reads them through
`IRouteWeatherSource` (`sources.Weather`): for a position and a
`WeatherQuantity`, the time series (`IRouteWeatherSeries`) of every grid that
covers it, best first. `CatalogRouteCheckSources` implements it over loaded
GRIB2 and NetCDF grids, at the nearest node; a later check can read other
quantities, such as surface currents, through the same interface.

```csharp
var settings = new RouteCheckSettings
{
    At = DateTimeOffset.UtcNow,
    WeatherLimits = new WeatherLimits { MaxWind = Speed.FromKnots(25), MaxWaveHeight = Length.FromMetres(3) },
};
var weather = new WeatherCheck().Run(new RouteCheckContext(plan, settings, sources));

Console.WriteLine(weather.Detail?.Verdict);                                     // AboveLimits
foreach (var finding in weather.Findings)
{
    Console.WriteLine($"{finding.Title} · {finding.Meta}");                     // Wind above 25 kn for 3 h · Leg 4 → 5 · max 31 kn at …
}
```

- **Limits.** `RouteCheckSettings.WeatherLimits` replaces the plan's
  `PassagePlan.VesselLimits` value by value. `RtzPassagePlan` fills
  `VesselLimits` from RTZ `vesselMaxWind` (knots) and `vesselMaxWave`
  (metres). `WeatherCheckResult.Limits` says where each came from.
- **Time.** Each sample reads the forecast step nearest its ETA, no
  interpolation. A time more than half a step beyond a series' range isn't
  checked: `WeatherSampleState.ForecastEnds` or `ForecastStartsLate`. A
  covering series without a value (a masked cell) gives way to the next
  series that has one; with none, `NoData`.
- **Findings.** One per run of samples in the same state, per quantity, with
  `WeatherDetails`: above the limit with its time window (`StartTime`,
  `EndTime`) and highest value, or a gap with its reason and the forecast's
  end. Every weather finding is Check: model data is advisory.
- **Reuse and sweep.** The located series are kept while the legs and source
  stay the same, so changing the departure or the limits reads no new places.
  With `DepartureWindow` it also sweeps departures
  (`WeatherCheckResult.Departures`), following the forecast's range when the
  window follows the data.

### Tropical cyclones

With tropical cyclones on `RouteCheckSources.Cyclones` (`IRouteCyclone`:
the storm at a time and the forecast cone; `CatalogRouteCheckSources` builds
them from loaded NHC advisories), the weather check also tests each sample
within `WeatherCheckOptions.CycloneNearbyMeters` (600 NM) of a storm's track
against the storm at the sample's ETA. It runs without wind or wave limits.

```csharp
var settings = new RouteCheckSettings
{
    At = departure,
    TropicalCyclones = new TropicalCycloneCheckSettings
    {
        CheckAgainst = TropicalCycloneRadius.Knots34,       // the default
        ReportClosestApproach = true,                       // the default
        MustReviewInside = TropicalCycloneRadius.Knots50,   // the default; null for never
    },
};
var weather = new WeatherCheck().Run(new RouteCheckContext(plan, settings, sources));
foreach (var storm in weather.Detail!.Cyclones)
    Console.WriteLine($"{storm.Info.Name}: {storm.StrongestRadius} · CPA {storm.ClosestApproach?.DistanceMeters / 1852:0} NM");
```

- **Radii.** A sample is inside a radius when it's no farther from the
  storm's centre than the radius reaches in the sample's quadrant. Every
  radius from `CheckAgainst` up is tested, so the stretches nest.
  `WeatherSample.Cyclones` holds each storm's reading.
- **Findings.** `weather.tc_radius_34`, `_50` and `_64` stretches (grouped by
  `MustReviewInside`), `weather.tc_cone` (Check), `weather.tc_cpa` (Info) and
  `weather.tc_beyond_forecast` (Check, not checked), with
  `TropicalCycloneDetails`.
- **Verdict and sweep.** A radius met makes the verdict
  `WeatherVerdict.InsideCycloneRadius`; a stretch beyond a storm's forecast
  makes it `ForecastEndsBeforeArrival`. Each swept departure gives the
  `CycloneRadius` it meets and its `CycloneClosestMeters`.

## Check a route against restricted and protected areas

`AreaCheck` checks a route against regulated areas: S-101 restricted,
military practice, caution, anchorage and traffic areas, and S-122 marine
protected and restricted areas. It finds which ones the track enters or which
reach inside its cross-track limits, and whether each is in force while the
vessel is there. It reads the areas through `IRouteAreaSource`
(`sources.Areas`), over loaded S-101 cells and S-122 datasets:

```csharp
var outcome = new AreaCheck().Run(new RouteCheckContext(plan, new RouteCheckSettings { At = viewTime }, sources));
```

An area's `ProductName` is the product a finding names: a translated S-57 cell's
areas say `S-57` and an S-401 cell's `S-401`, although both are
`RouteAreaProduct.S101`.

`RouteFindingText` has the words for the codes a finding names: an area's
`restriction` and category, and the feature type of a hazard. They are in
English unless you ask for another language, and `null` for a code it doesn't
know:

```csharp
var english = RouteFindingText.GetRestriction(7)?.ToString();   // entry prohibited
var german = RouteFindingText.GetRestriction(7)?.GetText(CultureInfo.GetCultureInfo("de"));
```

`RouteFindingFormatter` uses the English ones. To show findings in another
language, derive from it and override `RestrictionLabel`, `CategoryLabel` and
`HazardKind` along with its other phrases.

The S-101 areas are those whose portrayal raises the `ProhAre` alert:
restricted, military practice, caution, anchorage and mooring, traffic
separation, inshore traffic, submarine transit, offshore production,
seaplane landing and marine farm areas and discoloured water, plus
`PrecautionaryArea`. Areas charted as points count too. Each carries its
alert-catalogue kind in `RouteArea.AreaKind` (`RouteAreaKinds`, the
`ProhAre` highlight's viewing groups 53012–53024), and
`RouteCheckSettings.AreaKindsOff` turns kinds off. A source that can't
portray reads the same types and gives each the kind the S-101 rules would.
Cable and pipeline areas, dumping grounds, fairways and traffic lanes aren't
checked: they restrict anchoring or fishing, or are where a route is meant
to go.

| Code | Group | When |
| --- | --- | --- |
| `route_check.enters_prohibited_area` | MustReview | The track enters an S-101 area whose `restriction` is entry prohibited (7) |
| `route_check.prohibited_area_in_corridor` | Check | Such an area reaches inside the limits, but the track doesn't enter it |
| `route_check.restricted_area` | Check or Info | Another S-101 restricted or military practice area (entry restricted (8) is Check, since it often applies only to some vessels), offshore production or seaplane landing area or marine farm; Info when its restrictions don't bear on a passage (fishing, anchoring, dredging and the like); MustReview when the track enters an area to be avoided |
| `route_check.caution_area` | Check | A `CautionArea` |
| `route_check.traffic_area` | Check or Info | A precautionary area or submarine transit lane; Info for an inshore traffic zone; MustReview when the track enters a traffic separation zone |
| `route_check.anchorage_area` | Check | An `AnchorageArea` |
| `route_check.protected_area` | Check or Info | An S-122 marine protected or restricted area; Info by restriction, as above. Never MustReview |
| `route_check.area_not_in_force` | Info | The area's `fixedDateRange` or season doesn't cover the vessel's time there |
| `route_check.area_kind_off` | Info | The route meets areas of a kind in `AreaKindsOff` (`AreaKindOffDetails`); one per kind, in the alert catalogue's words |

An area that only reaches inside the limits is one group lighter (Check
becomes Info). Findings have category `Area` and `AreaDetails`, and the
code catalogue ranks an entry-prohibited area just after land and drying
ground when a verdict names the worst finding. The meta line names the leg,
the product, the restrictions, the categories, the dates and the ETAs.

Time works as for S-124 warnings: the ETAs over the stretch where the vessel
is in the area; without them, the plan's departure; and without one,
`RouteCheckSettings.At`. A `periodicDateRange`
repeats each year by month and day (`--03-01`, `----0301`) and may run over
the new year; an area with both a fixed range and seasons must be in both. A
date that can't be read counts as open. An area that isn't in force stays in
the list as Info, like an S-124 warning that isn't, rather than being
dropped, so the navigator still sees it on the route.

Holes are outside the area, and where S-101 cells overlap only the finest
cell at the place the route meets an area counts, so a coarse cell's copy of
an area gives no second finding. The wording, and the labels of the
restriction and category codes, come from `RouteCheckOptions.Formatter`.

## Findings

`RouteFinding` is one entry in a route's findings list. Each check (the
chart and depth checks, areas, S-124 warnings, and under-keel clearance)
produces these, so one list can show them
all. A finding has:

- a `Code` from `RouteFindingCodes`, the one catalogue of codes. Each
  `RouteFindingCode` has its `Value` (such as `route_check.crosses_land`),
  its `Category`, its default `Group`, and its `HeadlineRank`, the order in
  which Must review findings name a verdict
- a `Group`: `MustReview`, `Check` or `Info`
- a `Category`, what it's about: `Chart`, `Depth`, `Area`, `Warning`,
  `Clearance`, `Confidence` or `Data`
- the `LegIndex` and `Distance` along the route
- a `Location`: a point, or a span of the route
- an optional `Feature` (dataset, feature id and, for chart findings, feature
  type) that pick and describe can open
- typed `Details`, so a client gets the numbers without parsing text:
  `DangerDetails`, `ShoalDetails`, `AreaDetails`, `WarningDetails` or
  `ClearanceDetails`
- a `Title` and a `Meta` line, rendered by a `RouteFindingFormatter`

The formatter's wording is English by default, in the invariant culture,
metres and UTC. Pass a culture, a depth unit or a time zone to its
constructor, or subclass it and override its virtual phrases to use your own
resources (SoundCharts reads its `Strings.resx`). `Render` renders a finding
again, so a host can switch depth unit or time format without checking again.

```csharp
var formatter = new RouteFindingFormatter(CultureInfo.GetCultureInfo("fr-FR"), DepthUnit.Feet);
var report = new RouteChecker(sources, new RouteCheckOptions { Formatter = formatter }).Check(plan, settings);

foreach (var finding in report.Findings)
{
    if (finding.Details is DangerDetails danger)
    {
        Console.WriteLine($"{danger.FeatureType}: {danger.Depth?.TotalMetres} m, {danger.ThresholdKind}");
    }
}
```

## Rules shared with the pick report

SoundCharts' pick report uses the same rules as the passage check, so the two
give the same answer at a point:

- `ChartedDepthResolver` sets the order of charted-depth sources: S-102, then
  S-101 dredged areas, then depth areas, then the nearest sounding.
- `WaterLevelPreference` chooses between overlapping S-104 grids.
- `VerticalDatumCheck` compares the datums.
- `WaterLevelSnapshot.Resolve` chooses the series at a point and time: the
  most preferred one that covers the time, skipping one whose datum differs
  from the depth's when another covers too. The clearance check uses it too.

`IChartedDepthSource.SampleAll` lists every depth at a point rather than the
one the order picks: each S-102 surface's value, then each covering cell's
dredged area and depth area (or its nearest sounding), finest first. An
add-in reads it through `host.environment.v1` to choose a depth itself.

## Reach by water

A station's water level, S-104 or predicted, applies within 10 km of it,
measured through the loaded charts' water. `IWaterMask` says where the
charts have water, land or no coverage at a point or across a grid, and
`WaterReach` gives the distance by water from a station to a point, or
`null` beyond the reach: land blocks a station from the next basin, and
uncharted ground counts as water, so with no chart the distance is a
straight line. `RouteCheckSources.WaterMask` carries the mask, for the
adjusted-area edge to be clipped to as well.

## Check departure timing and tidal gates

`TimingCheck` (an opt-in `IRouteCheck<PassageTimingResult>`, not in
`RouteChecker`'s default set) evaluates a departure sweep against tidal gates
and current limits when `RouteCheckSettings.Timing`
(`PassageTimingSettings`) is set and `sources.Currents`
(`IRouteCurrentSource`, built from S-111 with current-station predictions as
fallback) is available. With `ApplyCurrents = true`, leg speeds are treated as
speeds through the water and each leg's running time and ETAs integrate the
predicted along-track current in 500 m stretches (`TimingCheck.StretchMeters`).
Constraints include `TimingGate` (slack within a window, maximum current or
fair current only), `LegCurrentLimit` (maximum opposing current), arrival
bounds (`ArriveBy`, `ArriveNotBefore`) and `ArrivalTide` (`ArrivalTideRange`).
Pass `new TimingCheck()` in `additionalChecks` to include it in a
`RouteChecker` run, or run it on its own with `new TimingCheck().Run(context)`.

## Navigable water

For a full conceptual walkthrough and practical examples of navigability
grids, stop snapping and route planning, see
[Route planning and navigability](../../docs/route-planning.md).

`NavigabilityGrid.Build` lays a regular grid over a box and classes each
cell from the route-check sources: navigable, shoal (shallower than the
minimum depth), hazard (a charted danger, a structure in it, or—when
`SafetyHeightMeters` is set—an overhead feature whose charted vertical
clearance is at or below it), land, uncharted, or water
with no depth. A cell's depth is the least at its centre and corners, with
the finest chart cell winning where cells overlap. Passing an optional
`IWaterLevelField` on `NavigabilityGridRequest.WaterLevel` adjusts charted
depths by the water-level height (sampled on a coarse sub-grid with vertical
datum validation matching `ClearanceCheck`, then bilinearly interpolated)
before classifying navigable vs shoal cells: positive tides can open a shoal
bar and negative tides can close marginal water, while missing coverage,
`NoData` or a vertical datum mismatch falls back conservatively to static
charted depth (0 m). Charted dangers and structures always remain judged
conservatively at static chart datum (matching `ChartCheck`). The grid gives
each navigable cell's clearance to the nearest cell that isn't, its connected
area, and whether two positions are joined by water.

`NavigableSnap.Snap` answers "is this spot navigable, and if not, where is
the nearest that is?" for a minimum depth, clearance, optional safety height
and optional `NavigableSnapRequest.WaterLevel`. It builds a grid
round the point, or uses one you pass, and returns why the point fails
(`land`, `uncharted`, `shoal`, `hazard`, `no_depth` or `too_close`) and the
nearest qualifying cell's centre, depth, clearance, distance and bearing.
A point it moves to has one cell more room than asked for, so a check on
another grid finds it navigable too. The search widens in steps (500 m on
5 m cells, then 1.5 km and 5 km on coarser ones) up to `SearchRadiusMeters`.

```csharp
var snap = NavigableSnap.Snap(sources, new GeoPosition(48.660, -123.140),
    new NavigableSnapRequest(MinimumDepthMeters: 3, ClearanceMeters: 50));
if (snap.Status == NavigableSnapStatus.Moved)
{
    Console.WriteLine($"{snap.Reason}: moved {snap.DistanceMeters} m on {snap.BearingDegrees}°");
}
```

## Plan a route

`RoutePlanner.Plan` suggests a route through a list of stops for a minimum
depth: each stop moved to navigable water as `NavigableSnap` moves a point
(at the berth depth, so a stop in a marina stays in it), then each leg a
least-cost way through the grid's navigable cells, costing distance and
closeness to anything that isn't navigable, and cut to few waypoints by line
of sight. Round each stop it searches 5 m cells; in between, 20 m cells
(coarser on a long leg, snapped up to power-of-two tiers from 5 m so
consecutive legs share tiles, and finer when a narrow channel closes). Within
`BerthRadiusMeters` of a stop, water down to `BerthDepthMeters` is allowed
and blocked regulated areas are downgraded to a high penalty so a stop stays
reachable. Set `SafetyHeightMeters` (air draft plus required air gap) to block
overhead bridge spans whose charted vertical clearance is at or below it.
Setting `RoutePlanRequest.WaterLevel` forwards an `IWaterLevelField` (such as
`WaterLevelSnapshot` or `WaterLevelPeriodMinimum`) to stop snapping and every
navigability grid while keeping charted dangers and structures at static chart
datum.

When `sources.Areas` is present, in-force S-101 entry-prohibited areas
(`restriction` 7), areas to be avoided (`restriction` 14) and traffic
separation zones (`RouteAreaKind.SeparationZone`) block their cells away from
the stops, respecting `AreaKindsOff`, polygon holes and S-101 finest-cell
precedence (`CellScaleRanking`). Active S-124 navigational warning surfaces
and curves from `sources.Warnings` are heavily penalised by default
(`RoutePlanAvoidance.Warnings`) so routes detour around them whenever a
navigable way exists without stranding a stop inside a broad advisory;
`RoutePlanRequest.Avoid` can also softly avoid `CautionAreas`,
`RestrictedAreas`, `Anchorages` and S-122 `ProtectedAreas` (or set `None` to
turn warning avoidance off). Caller-supplied polygons and circles in
`RoutePlanRequest.AvoidZones` (`RouteAvoidZone.FromSurface` /
`RouteAvoidZone.FromCircle`) apply either as hard blocks
(`RouteAvoidZoneMode.Hard`, downgraded to a high penalty inside the berth
radius so stops stay reachable) or as high soft penalties
(`RouteAvoidZoneMode.Soft`). Date ranges, seasons and S-124 validity and
cancellations are judged at `RoutePlanRequest.At` (`DateTimeOffset.UtcNow`
when omitted). `PreferredAreas` and `PreferredLines` (such as fairways and
recommended tracks) cost less. `DirectedLanes` (`RouteDirectedLane`: a surface
and its `OrientationDegrees`) respects one-way traffic separation and
recommended traffic lanes (COLREGs Rule 10): steps against traffic are
forbidden outside the berth radius, near-perpendicular crossings are allowed,
aligned steps are mildly preferred, and line-of-sight simplification preserves
lane flow around bends. With `RoutePlanRequest.RepairFindings` (on by default),
when `sources.Charts` or `sources.Areas` is present, each simplified leg is
checked with `ChartCheck` and `AreaCheck`; any `MustReview` finding farther
than `BerthRadiusMeters` from the stops triggers up to two local repair passes
on a 5 m patch grid with an exclusion buffer around each finding, keeping only
strict improvements (clean legs return immediately with no extra grids built).
The result is the `RoutePlan`, or a `RoutePlanFailure` saying which stop or leg
failed; on `no_navigable_way`, `Failure.Blockage` (`RoutePlanBlockage`) reports
the bottleneck `Kind` (`land_barrier`, `shoal_bar`, `uncharted_gap`,
`hazard_or_structure`, `bridge_clearance`, `prohibited_area`, `avoid_zone`,
`clearance_too_wide`, or `mixed`), its `Location`, the closest reachable
positions (`ClosestFrom`, `ClosestTo`), and the shoal bar's
`ControllingDepthMeters` or uncharted `GapExtent`. Run the full plan through
`RouteChecker` for UKC, warnings, weather and timing checks.

`RouteCheckSources` keeps a thread-safe, LRU-bounded (64 MB) cache of
depth-independent water-mask and charted-depth tiles (and per-depth and
safety-height hazard overlays) shared across `NavigableSnap` and `RoutePlanner`
calls on the same sources bundle, so repeated plans, overlapping legs, depth
or safety-height changes and different water-level snapshots reuse rasterized
base tiles (water level is applied as a post-assembly overlay);
`RoutePlanner.Plan` also prebuilds unique 5 m stop approaches and plans
multi-stop legs in parallel across cores, reusing each stop's approach across
adjacent legs while preserving deterministic leg order and earliest-leg failure
reporting.

A host that reads charts on request sets `RoutePlanRequest.ReadArea` to the boxes
it has read. The planner doesn't search outside them. When it needs to, it stops
and returns the boxes in `RoutePlanResult.AreaToRead`, with no plan and no
failure: read them, add them to `ReadArea` and plan again. The route is then the
one that planning over every chart gives. `RouteRepairRequest.ReadArea` and
`RouteRepairResult.AreaToRead` work the same way.

Set `RoutePlanRequest.Alternatives` (in `1..RoutePlanRequest.MaxAlternatives`,
default `1`, max `3`) to request topologically distinct alternative corridors
in `RoutePlanResult.Alternatives` while keeping the optimal route in
`RoutePlanResult.Plan`. Each candidate reuses the same built grids with
inflated step costs along prior candidates' interior corridors (excluding stop
approaches), keeping only candidates with less than 60 % interior overlap and
within the detour cap (`1.85×` primary length, or `+2 km` on short legs). For
multi-stop itineraries, per-leg alternatives are combined into distinct
full-itinerary plans ordered by total distance; when no distinct alternate
passage exists, `Alternatives` is empty.

Set `RoutePlanRequest.Weather` (`RoutePlanWeather`: `MaxWindKnots`,
`MaxWaveHeightMeters`, `Cyclones`, `ForecastEnd`) to avoid forecast wind/wave
exceedances in `RouteCheckSources.Weather` and tropical cyclone wind radii and
cones in `RouteCheckSources.Cyclones` over `[At, ForecastEnd]`: forecast wind
and wave exceedances, cyclone cones and weaker tested cyclone radii apply soft
routing penalties, while radii at or above `EffectiveMustReviewInside`
hard-block cells away from stops (reporting `weather_or_cyclone` in
`RoutePlanFailure.Blockage` when no detour exists).

```csharp
var result = RoutePlanner.Plan(sources, new RoutePlanRequest(
    [new GeoPosition(48.5119, -122.6052), new GeoPosition(48.5393, -123.0135)],
    MinimumDepthMeters: 1.5)
{
    BerthDepthMeters = 1.1,
    At = DateTimeOffset.UtcNow,
    Avoid = RoutePlanAvoidance.Warnings | RoutePlanAvoidance.CautionAreas,
    WaterLevel = sources.WaterLevel is { } wl ? new WaterLevelSnapshot(wl, DateTime.UtcNow) : null,
    Alternatives = 2,
});
if (result.Plan is { } plan)
{
    Console.WriteLine($"{plan.DistanceMeters / 1852:0.0} NM, {plan.Waypoints.Count} waypoints, {result.Alternatives.Count} alternatives");
}
```

## Repair a route

`RoutePlanner.Repair` surgically repairs an existing route without replanning
clean legs. It evaluates the route away from its overall departure
(`Waypoints[0]`) and arrival (`Waypoints[^1]`) against `ChartCheck`
(`MustReview` findings), `AreaCheck` (`MustReview` findings), active S-124
`WarningCheck` crossings (when `RoutePlanAvoidance.Warnings` is enabled), and
caller `AvoidZones`. Clean legs keep their exact original waypoints and build
zero grids; only stretches with findings or avoid-zone intersections (including
stretches spanning across an offending intermediate waypoint) are locally
re-routed on a 5 m patch grid (or `RouteRepairRequest.CellMeters`) for up to
`MaxIterations` passes (default 2, max 5), keeping only strict reductions in
finding count. `RouteRepairResult` returns the repaired `Waypoints`, per-leg
`Legs` (`Changed`, `InitialFindings`, `RemainingFindings`, `DistanceMeters`),
and total before/after finding counts.

```csharp
var repaired = RoutePlanner.Repair(sources, new RouteRepairRequest(existingWaypoints, MinimumDepthMeters: 1.5)
{
    BerthDepthMeters = 1.1,
    At = DateTimeOffset.UtcNow,
    AvoidZones = [RouteAvoidZone.FromCircle(new GeoPosition(48.52, -122.8), 300)],
});
Console.WriteLine($"Changed={repaired.Changed}, findings {repaired.InitialFindingCount} -> {repaired.RemainingFindingCount}");
```

## Water level across an area

An `IWaterLevelField` is the water level to apply across an area for one time
or period, built on an `IWaterLevelSource`:

- `WaterLevelSnapshot` is the field at one instant. A point outside every
  series' time range isn't adjusted; times are never clamped to the first or
  last step.
- `WaterLevelPeriodMinimum` is the lowest water level at each point over a
  period, from the values at every step inside it and at its two ends (S-98
  Appendix D-2.5).
- `WaterLevelPeriodMaximum` is the highest, by the same rules: the
  conservative water level for overhead clearances, which more water reduces.

`Resolve(position, depthDatum)` returns a `WaterLevelAtPoint` with a
`WaterLevelStatus`, the `AppliedWaterLevel` read (height above the datum,
uncertainty, source and step) and the `DatumAgreement`. `Sample(position)`
returns the height to apply, or `null`. `Basis` names the time or period and
the datasets, and `Footprint` the areas the source covers.

```csharp
var field = new WaterLevelSnapshot(sources.WaterLevel!, DateTime.UtcNow);
var water = field.Resolve(new GeoPosition(47.6, -122.4), depthDatum: 12);
if (water is { Status: WaterLevelStatus.Applied, Sample: { } sample })
{
    Console.WriteLine($"{12.0 + sample.HeightMeters:F1} m ± {sample.UncertaintyMeters}");
}
```

## Water level and vertical clearances

A vertical clearance is measured from its own vertical datum, usually a
high-water datum, while S-104 heights are on the chart's sounding datum.
`ClearanceDatumCheck.Relate(clearance, soundingDatum, waterLevelDatum)` says
whether a water level can be applied to a clearance on a `ClearanceDatum`, and
gives a `ClearanceDatumRelation`:

- Water level on the clearance datum: applied as it is.
- Water level on the sounding datum, and the chart gives the clearance
  datum's height above it (`datumSeparationValue`, S-101 FC 2.1.0): the
  separation is taken off first.
- Anything else isn't adjusted, with a `ClearanceAdjustmentStatus` saying
  why. There's no "apply anyway" for an undeclared datum.

The separation is taken as positive when the clearance datum is above the
sounding datum; a negative separation for a datum at or above mean sea level
is refused as `SeparationInconsistent`. `ClearanceAdjustmentText.GetText`
gives the words the pick report uses for each status, in any language they're
translated to; `Reason` gives them in English.

The chart check applies the same rule to bridge spans. The chart source
gives each span's `RouteChartFeature.ClearanceDatum` and `SoundingDatum`;
the check reads `RouteCheckSources.WaterLevel` at the ETA at the span, rounds
the water level above the clearance datum up to 0.1 m and compares the
clearance under it with the air draft plus air gap. `HazardDetails` keeps the
charted clearance (`ChartedVerticalClearance`), the `WaterLevel` read, its
`WaterLevelTime` and `WaterLevelAboveClearanceDatum`, and the
`ClearanceAdjustment` status; `NoEta` when the leg has no speed. See
[Bridge spans and air draft](../../docs/route-checks.md#bridge-spans-and-air-draft).

```csharp
// 23.0 m above MHWS (17); MHWS 4.6 m above LAT (23); water 3.2 m above LAT.
var datum = new ClearanceDatum(17, 4.6, ClearanceDatumOrigin.DatumDifferenceInformation);
var relation = ClearanceDatumCheck.Relate(datum, soundingDatum: 23, waterLevelDatum: 23);
Console.WriteLine($"{relation.AdjustedClearance(23.0, 3.2):F1} m"); // 24.4 m
```

See [Water level adjustment of vertical clearances](../../docs/design/clearance-water-level-adjustment.md).

## Cross section across a channel

`CrossSection` gives the depth along a straight line between two points, the
water surface at a time, and the navigable width: the longest single stretch
where charted depth plus water level is at least a needed depth. It reads the
same sources as the clearance check, so a sample's depth and water level are
the clearance check's for the same point and time.

The work is in two halves:

1. `CrossSection.Build(a, b, sources)` reads the datasets once per line. It
   samples the line at the finest S-102 cell size that overlaps it
   (`IChartedDepthSource.FinestGridSpacingMeters`), otherwise every 5 m, with
   at most 2,000 samples (`IsSpacingLimited` says when that makes it coarser
   than the data). Each `CrossSectionSample` keeps its `ChartedDepth` and its
   water-level series. Charted dangers within 50 m of the line
   (`CrossSection.DangerReach`) are kept as `Dangers`, from the finest cell
   that covers each, as the chart check finds them.
2. `Evaluate(time, neededDepth)` reads no dataset. It resolves each sample's
   water level with `WaterLevelSnapshot.Resolve` and returns a
   `CrossSectionEvaluation`: a `CrossSectionPoint` per sample, the
   `Stretches` deep enough, the `Gaps` with their reasons, each danger's
   judgement, and `NavigableWidth`. `EvaluateOver(start, end, step, ...)`
   gives one evaluation per step, for the width over a day.

`EvaluatePeriod(start, end, step, neededDepth)` gives a `CrossSectionPeriod`:
the water level at the line's deepest charted point (`DeepestSample`) and the
navigable width at each step, with the high and low waters (`Tides`). It also
evaluates at the water-level data's own steps, so a short low water between two
steps isn't missed. `TimesAtLeast(width)` lists when the line is at least that
wide, and `NextAtLeast(after, width)` the next such time in the period.
`FindNextAtLeast` on the section searches past it.

```csharp
var day = section.EvaluatePeriod(start, start.AddDays(1), TimeSpan.FromMinutes(10), Depth.FromMetres(11));
foreach (var span in day.TimesAtLeast(Length.FromMetres(100)))
{
    Console.WriteLine($"{span.Start:HH:mm}–{span.End:HH:mm}");
}
```

The rules never count what isn't known:

- A stretch runs from its first deep-enough sample to its last, and its width
  is rounded down to a whole metre. Stretches are never added together.
- A stretch ends at a sample that's too shallow, at a gap, or at a danger
  that's too shallow or of unknown depth. A danger's depth is the one the
  chart check judges it by, plus the water level at its nearest sample.
- S-101 depth and dredged areas give their minimum depth and are never
  interpolated; a stretch from them has `FromDepthAreas` and reads "at least"
  (`IsAtLeast`), as does one that ends at a gap or the end of the line. A
  point whose only depth is a nearby sounding is a gap.
- A sample with no depth to count that stands on a charted `LandArea` has
  `IsLand`, so its gap can read "Land" instead of "No depth".
- Without an applied water level (no coverage, NoData or a different datum)
  the depth is at chart datum, for the same needed depth, and
  `WaterLevelReasons` says why. An undeclared datum is applied and flagged
  with `IsDatumUnconfirmed`, as in the clearance check.
- A time outside the water-level data gives no surface and no width
  (`IsOutsideWaterLevelTime`, `NavigableWidth` is `null`).
  `WaterLevelTimeRange()` gives the range that has data.
- Over a period, a time without an applied water level has no width, and a span
  ends there. A span runs from its first wide-enough step to its last.
- `NavigableWidthLessUncertainty` is the width with each S-102 depth's
  uncertainty taken off. The headline width doesn't allow for it.

```csharp
var section = CrossSection.Build(
    new GeoPosition(47.600, -122.420),
    new GeoPosition(47.601, -122.415),
    sources);
var now = section.Evaluate(DateTimeOffset.UtcNow, Depth.FromMetres(11));
Console.WriteLine(now.NavigableWidth is { } width
    ? $"{width.TotalMetres:F0} m at {now.NeededDepth.TotalMetres:F1} m"
    : "No water level at this time");
```

The design is tracked in [#2124](https://github.com/philliphoff/EncDotNet.S100/issues/2124).

## Combine charted depth with live sonar

`CompositeChartedDepthSource` puts a live coverage
(`IDynamicCoverageSource`, such as
[forward-looking sonar](../EncDotNet.S100.DynamicSources.Sonar/README.md))
behind `IChartedDepthSource`, so the clearance check, cross sections and
navigability grids can read it. The official datasets are only read. You
choose the policy; the default never reads live data:

| `DepthFusionPolicy` | Depth used |
|---|---|
| `ChartOnly` (default) | The charted depth. For planning a passage. |
| `ShoalBiased` | The shoaler of the charted depth and a trusted live one. |
| `LiveSensorPriority` | A trusted live depth wherever there is one, even when it's deeper than the chart. For survey and dredging work. |

```csharp
var depth = new CompositeChartedDepthSource(
    charted,      // S-102, then S-101
    sonar,        // IDynamicCoverageSource
    waterLevel,   // IWaterLevelSource
    new CompositeDepthOptions { Policy = DepthFusionPolicy.ShoalBiased },
    TimeProvider.System);
```

- **Datum.** A depth below the waterline is reduced with the water level at
  the time it was observed, on the charted depth's datum. Without a compatible
  water level the charted depth is returned. Undeclared datums aren't combined
  unless you set `AllowUndeclaredDatum`.
- **Trust.** `LiveDepthGate` takes observations with a confidence of at least
  0.5, no older than 5 minutes, and the depth three separate pings agree on.
- **Labels.** A live depth has the kind `LiveSonar`. The clearance check
  reports its stretches as lower confidence
  (`ConfidenceReasons.DepthFromLiveSonar`) and lists the source in
  `PassageSources.LiveDepthSources`.
- **Official S-102.** `SampleBathymetry` always returns the official S-102
  depth, whatever the policy.
- **Caching.** Checks keep results while a route is unchanged, but live data
  changes by the second. Build a new check when you need it to read new
  soundings, or use the look-ahead evaluator below.

## Watch the water ahead

`LookAheadEvaluator` compares what the sonar sees now with the vessel's draft
and with the chart, in a corridor along its expected path:

```csharp
var evaluator = new LookAheadEvaluator(sonar, charted, waterLevel, LookAheadOptions.Default);
var report = evaluator.Evaluate(
    new LookAheadVessel(new GeoPosition(47.62, -122.36), Angle.FromDegrees(10), Depth.FromMetres(8))
    {
        SpeedOverGround = Speed.FromKnots(8),
        TurnRateDegreesPerMinute = 5,
        Beam = Length.FromMetres(20),
        RequiredUkc = Depth.FromMetres(1),
    },
    DateTimeOffset.UtcNow);

foreach (var finding in report.Findings)
{
    Console.WriteLine($"{finding.Kind} {finding.Range.TotalMetres:F0} m ahead, {finding.ObservedDepth.TotalMetres:F1} m");
}
```

The corridor starts at the bow and follows the course over the ground, or the
arc of the present turn. It reaches as far as the vessel goes in
`LookAheadTime` (3 minutes), from 100 m to 1,000 m, and is half the beam plus
a margin on each side, widening with distance.

| `LookAheadFindingKind` | When |
|---|---|
| `UkcBreach` | The observed water leaves less than the required under-keel clearance, by the clearance check's rule. A depth below the waterline needs no water level for this; a reduced one does. |
| `ChartDiscrepancy` | The sonar reads shoaler than the chart at the present water level by more than `DiscrepancyTolerance` (1 m). Needs a compatible water level. |

To show the sonar beside the chart at one place, such as where the user clicks,
call `ReadAt`. It compares the two by the same rules, so it agrees with the
findings:

```csharp
if (evaluator.ReadAt(new GeoPosition(47.621, -122.36), DateTimeOffset.UtcNow) is { } reading)
{
    Console.WriteLine($"Seen {reading.Age.TotalSeconds:F0} s ago: {reading.TrustedDepth}, {reading.Difference} from the chart");
}
```

`TrustedDepth` is `null` until enough recent pings confirm the depth, and
`Difference` is `null` where the chart can't be compared: there's no water level
on its datum, or the nearest charted depth is a sounding some distance away.
`Comparison` says which.

An empty list of findings isn't an all-clear. `HasLiveData` and
`TrustedFraction` say how much of the corridor the sonar has seen, and
`ClearancePoints` and `ComparedPoints` how much could be judged. Show those
next to the findings.

## Ahead-of-ship voyage re-checks

For a vessel already underway on a planned route, `PassagePlan.SliceFrom`
builds a remaining-passage plan starting from the vessel's live position on
`legIndex` with `Departure = now`, applying actual speed over ground on the
current leg and optional `PassageVesselOverrides` (draft, squat, required UKC,
air draft, required air gap, and weather limits). Leg indexes and distances in
the report count from the vessel. `PassagePlan.FirstLegIndex` is the index of
the first remaining leg in the full route: pass it to
`RouteFinding.WithLegOffset`, then render the finding again, to name legs as
the full route does.

`VoyageRiskEvaluator` wraps `RouteChecker` with only the checks selected by
`VoyageRiskCheckKinds` (default `VoyageRiskCheckKinds.Dynamic`: areas, S-124
warnings, UKC clearance, and weather — skipping static `ChartCheck` runs) and
diffs each run against the prior `RouteCheckReport` into a `VoyageRiskDelta`
(`Added`, `Worsened`, and `Resolved` findings, matching findings across
re-slices by code + feature, ID, or title so slicing passed legs away does not
cause false churn):

```csharp
var evaluator = new VoyageRiskEvaluator(sources, VoyageRiskCheckKinds.Dynamic);
var delta = evaluator.EvaluateFromPosition(
    fullPlan,
    legIndex: progress.NearestLegIndex,
    currentPosition: vesselPosition,
    now: DateTimeOffset.UtcNow,
    settings: settings,
    actualSog: vesselSog,
    vesselOverrides: overrides,
    previousReport: lastReport);

if (delta.HasNewOrWorsenedRisks)
{
    Console.WriteLine($"+{delta.Added.Count} added, {delta.Worsened.Count} worsened");
}
```

## Specification references

- S-102 Ed 3.0.0 §5.3 and §10.2.1 (Table 10-2): the vertical datum of S-102
  depths.
- S-104 Ed 2.0.0 §5.2 (Table 5-1): the S-104 vertical datum. It must be
  consistent with the S-101 and S-102 datasets.
- S-129 Ed 2.0.0 §3.2 and §7.1.2: non-navigable and almost non-navigable areas,
  and tidal windows. These correspond to "below your UKC setting", "tight" and
  the departure sweep.
