# EncDotNet.S100.Datasets.S421

`EncDotNet.S100.Datasets.S421` reads and writes [IHO S-421](https://iho.int/)
Route Plan datasets: GML files (S-100 Part 10b) that hold a ship's route plan,
with waypoints, legs, schedules and action points. It parses a dataset,
resolves the `xlink:href` references between its objects, projects it into a
typed route, validates it, writes a typed route back to GML, and loads the
S-421 portrayal catalogue. Reference it when you need typed access to an S-421
route, its validation rules, or to export a route. To open and render
any product, including S-421, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package, which includes this
one.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S421
```

## Read a dataset

Open the dataset, then project it into the typed route plan:

```csharp
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Datasets.S421.DataModel;

var dataset = S421Dataset.Open("path/to/route.gml");
var plan = S421RoutePlan.From(dataset, out var diagnostics);

Console.WriteLine($"Route {plan.Route.RouteId} edition {plan.Route.EditionNumber}");
Console.WriteLine($"  Author: {plan.Route.Info?.Author}");
Console.WriteLine($"  Vessel: {plan.Route.Info?.Vessel?.Name} (MMSI {plan.Route.Info?.Vessel?.Mmsi})");

foreach (var wp in plan.Route.Waypoints)
{
    var leg = wp.OutgoingLeg;
    Console.WriteLine(
        $"  WP{wp.WaypointNumber} {wp.Position.Latitude:F4}, {wp.Position.Longitude:F4}"
        + (leg is not null ? $", leg {leg.Id}" : ""));
}

// Walk the route through the typed leg endpoints.
var cursor = plan.Route.Waypoints.FirstOrDefault();
while (cursor?.OutgoingLeg is { } next)
{
    Console.WriteLine($"  leg {next.Id}: {next.StartWaypoint?.Id} to {next.EndWaypoint?.Id}");
    cursor = next.EndWaypoint;
}

foreach (var diagnostic in diagnostics)
    Console.WriteLine(diagnostic);
```

To read the features without the typed model, use the dataset directly:

```csharp
using EncDotNet.S100.Datasets.S421;

var dataset = S421Dataset.Open("path/to/route.gml");

Console.WriteLine($"Dataset: {dataset.DatasetIdentifier}");
Console.WriteLine($"Features: {dataset.Features.Count}");
Console.WriteLine($"Information types: {dataset.InformationTypes.Count}");

foreach (var wp in dataset.Features.Where(f => f.FeatureType == "RouteWaypoint"))
{
    var (lat, lon) = wp.Points[0];
    Console.WriteLine($"  Waypoint {wp.Attributes.GetValueOrDefault("routeWaypointID")}: {lat}, {lon}");
}
```

## Write a dataset

Build an `S421Route` (or take one from `S421RoutePlan.From`) and write it with
`S421DatasetWriter`:

```csharp
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Datasets.S421.DataModel;

var plan = S421RoutePlan.From(S421Dataset.Open("path/to/route.gml"), out _);

S421DatasetWriter.WriteToFile("path/to/copy.gml", plan.Route);
```

The writer produces S-421 Edition 1.0.0 GML (namespace
`http://www.iho.int/S421/gml/cs0/1.0`) that `S421Dataset.Open` reads back:

- One `Route` with its `RouteInfo`, a `RouteWaypoints` collection, a
  `RouteWaypoint` per waypoint, a `RouteWaypointLeg` per leg, and the route's
  schedules and action points, linked with `xlink:href` in both directions.
- Each leg is referenced from the waypoint it ends at, as the S-421 samples do,
  so the first waypoint has none. A leg's geometry is its `Coordinates`, or the
  straight line between its waypoints.
- Positions are latitude first (EPSG:4326, S-100 Part 10b), numbers round-trip
  exactly, and times are written in UTC.
- Attributes the typed model doesn't know (`ExtraAttributes`) are written after
  the known ones.

`ToBytes` and `Write(route, stream)` write to memory or a stream, and
`S421WriteOptions.DatasetIdentifier` sets the dataset's `gml:id`. The same
route always gives the same bytes. The writer needs at least two waypoints.

## Check a route

`ToPassagePlan` converts a typed route to the `PassagePlan` that the
`EncDotNet.S100.Navigation` route and clearance checks take:

```csharp
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Datasets.S421.DataModel;

var route = S421RoutePlan.From(S421Dataset.Open("path/to/route.gml"), out _).Route;
var plan = route.ToPassagePlan();
```

Leg `i` reads waypoint `i`'s outgoing `RouteWaypointLeg`: its draft, static
UKC, cross-track distance limits (metres) and geometry type. Speeds and the
departure come from the planning schedule variant
(`S421Route.GetPlanningSchedule`): a leg's speed is its start waypoint's
planned SOG, and the departure is the first element's ETD. S-421 has no squat
allowance.

## Main types

- **`S421Dataset`**: the parsed dataset, with its features, information types
  and dataset identification. `Open` takes a path or a stream.
  `ReadMetadata` (static, for a path or stream, or on an open dataset) returns
  the declared product specification and the WGS 84 extent of the feature
  geometry without running portrayal. The extent is `null` when no feature has
  geometry.
- **`S421Feature`**: a feature with its type code, optional geometry,
  attributes (`S100AttributeSet`, with repeated values and nested complex
  attributes kept) and `xlink` references (`GmlReference`). The
  geometry kind is the shared `S100GeometryType` enum from
  `EncDotNet.S100.Core` (`None`, `Point`, `Curve`, `Surface`).
- **`S421InformationType`**: an information type without geometry, such as
  `RouteInfo`.
- **`GmlReference`**: an `xlink:href` reference from one object to another. It's
  in the `EncDotNet.S100.Features` namespace, in the `EncDotNet.S100.Core`
  package.
- **`S421RoutePlan`**: the typed model. See
  [Typed data model](#typed-data-model).
- **`S421DatasetWriter`**: writes an `S421Route` as S-421 GML. See
  [Write a dataset](#write-a-dataset).
- **`S421RoutePlanRules`**: the validation rule set. See [Validate](#validate).
- The portrayal catalogue is the product-neutral `VectorPortrayalCatalogue`
  (`EncDotNet.S100.Portrayals`), opened with the `PortrayalProfiles.S421` entry rule
  `main_Simplified`: it loads the catalogue's rules,
  symbols, line styles, area fills and colour palettes, and the processor runs
  whichever engine its rule files use (XSLT, S-100 Part 9; or Lua, Part 9a).

The reader extracts the route features (`Route`, `RouteWaypoints`,
`RouteWaypoint`, `RouteSchedules`, `RouteSchedule`, `RouteWaypointLeg`,
`RouteActionPoints`, `RouteActionPoint`) and information types such as
`RouteInfo`. It keeps the `xlink:href` references between objects, such as a
`Route` to its `RouteWaypoints` collection and a `RouteWaypoints` to each
`RouteWaypoint`.

## Typed data model

`S421Dataset` is a feature bag: attributes are strings keyed by code, and
references are unresolved. The `EncDotNet.S100.Datasets.S421.DataModel`
namespace projects it into typed objects:

- **`S421RoutePlan.From(dataset, out diagnostics)`** builds the typed graph,
  rooted at `S421Route`. It resolves `xlink:href` references and parses values
  (`int`, `double`, `bool`, `DateTimeOffset`).
- **`S421Route`** has `Info`, `Waypoints`, `Legs`, `ActionPoints` and
  `Schedules`.
- **`S421Waypoint`** has `OutgoingLeg` and `IncomingLeg`, so you can move along
  the route in either direction. S-421 references each leg from the waypoint
  it ends at; `From` also reads datasets that reference it from the waypoint it
  starts at, which it recognizes by a leg on the first waypoint.
- **`S421Leg`** has `StartWaypoint` and `EndWaypoint`, so from a leg you can
  reach both its waypoints without matching coordinates.
- **`S421ActionPoint`**, **`S421Schedule`** (manual, calculated or
  recommended) and **`S421ScheduleElement`** cover the rest of the plan.

Each object keeps attributes the model doesn't read in its `ExtraAttributes`
dictionary, so extension and later-edition attributes aren't lost. Unresolved
references and date-times that don't parse become `ProjectionDiagnostic`
entries (from `EncDotNet.S100.DataModel`) instead of exceptions. `From` throws
only when the dataset has no `Route` feature.

The typed model uses the shared `ProjectionDiagnostic`, `DiagnosticSeverity`,
`GeoPosition`, `XlinkResolver`, `AttributeParser` and `ExtraAttributes` types
from the `EncDotNet.S100.DataModel` namespace in `EncDotNet.S100.Core`.

## Validate

`S421RoutePlanRules`, in the `EncDotNet.S100.Datasets.S421.Validation`
namespace, is the default rule set for `S421RoutePlan`. Rule IDs have the form
`S421-R-{clause}` and trace to the S-421 specification (IEC 63173-1). The
`EncDotNet.S100` package's `dataset.Validate()` runs the same rule set.

```csharp
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Datasets.S421.DataModel;
using EncDotNet.S100.Datasets.S421.Validation;

var dataset = S421Dataset.Open("path/to/route.gml");
var plan = S421RoutePlan.From(dataset, out _);
var report = S421RoutePlanRules.Validate(plan);

foreach (var finding in report.Findings)
    Console.WriteLine($"[{finding.Severity}] {finding.RuleId}: {finding.Message}");
```

| Rule ID | Severity | Checks |
|---|---|---|
| `S421-R-3.1` | Error | The route has at least two waypoints. |
| `S421-R-3.2` | Error | Consecutive waypoints aren't at the same position (no zero-length leg). |
| `S421-R-5.1` | Warning | Leg planned speed over ground, when present, is non-negative, with the minimum no greater than the maximum. |
| `S421-R-6.1` | Error | The route edition number, when present, is at least 1. |
| `S421-R-7.1` | Warning | Each `RouteActionPoint` has at least one coordinate. |
| `S421-GML-GEOM-REF` | Error | A geometry property given by reference (`xlink:href="#id"`) names a geometry in the dataset (S-100 Part 10b §10b-10.1.4). The reader copies every geometry it can resolve into the referencing feature; this rule reports the others, whose features have no geometry. |
| `S158-100-100_nnnn` | Critical, Error or Warning | The generic GML checks of IHO S-158:100 Part 10b, listed in the [Core README](../EncDotNet.S100.Core/README.md#gml-encoding-checks). |

The generic checks replace a rule this pack had: `S421-R-4.1` is now
`S158-100-100_0183`. An Edition 1.0.0 dataset uses the older S-100 GML profile,
so it's checked only for what that profile asks.

The rules check one dataset at a time. Cross-dataset checks, such as comparing
waypoints with charted depths in an S-102 coverage, aren't included. A rule that
needs other datasets would reach them through `ValidationContext.Services`.

## Portrayal

The S-421 dataset processor in `EncDotNet.S100.Datasets.Pipelines` runs the
bundled S-421 portrayal catalogue's XSLT rules over the S-100 Part 9
FeatureXML that Core's `FeatureXmlWriter` writes from the dataset's
`GmlPortrayalDataView`. Route objects' references are written as
`<role featureRef="…"/>` elements.

## See also

- [Loading datasets](../../docs/loading-datasets.md): open files, folders, ZIPs
  and exchange sets through the `EncDotNet.S100` package.
- [Reading product data](../../docs/reading-product-data.md): features,
  information types and typed models for each product.
- [Typed data models](../../docs/typed-data-models.md): the typed
  root for each product and the shared diagnostic codes.
- [Custom catalogues and validation](../../docs/catalogues-and-validation.md):
  run the bundled rules and add your own.
- [`EncDotNet.S100.Datasets.S129.Fusion`](../EncDotNet.S100.Datasets.S129.Fusion/README.md):
  match an S-129 under-keel clearance plan's control points to an S-421 route.
