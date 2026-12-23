# EncDotNet.S100.Datasets.S104

This package reads S-104 Water Level Information for Surface Navigation
datasets from HDF5 files: water-level grids per time step, and time series at
fixed stations. It writes station series too, including harmonic tide
predictions from [`EncDotNet.S100.Tides`](../EncDotNet.S100.Tides/README.md).
It also draws them, as station gauges and surface isolines, and validates
them against the S-104 Edition 2.0.0 checklist. Reference it when you need the
water levels directly, for example to sample a tide curve at a position. To
open and render a dataset without wiring catalogues yourself, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package instead.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S104
dotnet add package EncDotNet.S100.Hdf5.PureHdf
```

`EncDotNet.S100.Hdf5.PureHdf` provides the HDF5 reader the example uses.

## Read a dataset

A file holds either a regular grid per time step or a series of values per
station. `ReadAny` returns whichever the file contains:

```csharp
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Hdf5.PureHdf;

using var file = PureHdfFile.Open("path/to/dataset.h5");

switch (S104DatasetReader.ReadAny(file))
{
    case S104DatasetData.GriddedCoverage gridded:
        foreach (WaterLevelCoverage step in gridded.Dataset.Coverages.Take(3))
            Console.WriteLine($"{step.TimePoint:u}: {step.Values.Length} cells");
        break;

    case S104DatasetData.StationSeries stations:
        foreach (WaterLevelStation station in stations.Dataset.Stations)
            Console.WriteLine($"{station.Identifier}: {station.NumberOfTimes} samples");
        break;
}
```

Each `WaterLevelValue` has a `Height` in metres relative to the dataset's
vertical datum and a `Trend`: 1 (decreasing), 2 (increasing), 3 (steady) or
0 (unknown). Grid cells without data hold the fill value `-9999`. For more,
see [Reading product data](../../docs/reading-product-data.md).

## Write a station series

`S104StationSeriesWriter.Encode` turns an `S104StationSeriesDataset` into an
S-104 Edition 2.0.0 file in data coding format 8 (time series at fixed
stations), the layout the reader above reads back. It returns an HDF5 tree
(`Hdf5WriteGroup`, in `EncDotNet.S100.Core`); `PureHdfWriter` writes it out.

The dataset must give everything S-104 Edition 2.0.0 makes mandatory: an
S-100 vertical datum code, data coding format 8, `IssueDate`, `IssueTime` and
`WaterLevelTrendThreshold` (Table 12-1) and `DataDynamicity` (Table 12-3).
`TrendInterval` is optional (default 60 minutes). The writer throws
`ArgumentException`, naming the missing attribute and its table, when one is
absent, and also when the threshold is negative or not a number, the data
dynamicity isn't an Edition 2.0.0 code (1, 2, 3 or 5; hindcast, 4, was
dropped), or the stations' times, values or positions are inconsistent.

To write tide predictions for a station, `S104TidePredictions.CreateDataset`
predicts the heights from the station's harmonic constituents and fills in the
dataset:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Tides;

// A station on its chart datum (MLLW); see the Tides README.
var seattle = new TideStation(
    "9447130",
    "Seattle",
    [
        new TideConstituent("M2", 1.063, 10.8),
        new TideConstituent("K1", 0.834, 276.8),
        // ... the station's other constituents
    ],
    new TideDatum("MLLW", 4.443 - 2.419));
var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

var dataset = S104TidePredictions.CreateDataset(
    seattle,
    new GeoPosition(47.6026, -122.3393),
    startUtc: start,
    endUtc: start.AddDays(7),
    step: TimeSpan.FromMinutes(6),
    issuedUtc: DateTime.UtcNow);

PureHdfWriter.Write(
    S104StationSeriesWriter.Encode(dataset),
    S104TidePredictions.FileName(seattle));   // 104ZZ019447130.h5
```

A predicted dataset isn't an official product, and says so:

- Its producer code is `ZZ01` (`S104TidePredictions.ProducerCode`). `ZZ`
  codes are never a real producer's; the scenario generator's synthetic data
  uses `ZZ00`.
- Its `dataDynamicity` is astronomical prediction, and its
  `methodWaterLevelProduct` names the station and says the data is a harmonic
  prediction, not an official product and not for navigation.
  `S104TidePredictions.IsPrediction` recognises it.
- The heights are on the station's datum, written as the S-100 vertical datum
  code (`MLLW` is 12, `LAT` 23). A datum with no code, such as station datum,
  mean tide level or NAVD88, throws `ArgumentException`.
- Its `issueTime` and `issueDate` are the `issuedUtc` you pass; the CLI
  passes the time the predictions are generated.
- Each trend compares the rise over an hour with 0.2 m, as NOAA's S-104 files
  do: steady below it, otherwise increasing or decreasing. The dataset
  records this as `waterLevelTrendThreshold` 0.2 m/h and `trendInterval`
  60 minutes.

To write any `ITidePredictor`, such as a subordinate station's
`SubordinateTidePredictor`, use the overload that takes the predictor, the
station's id and name, its S-100 vertical datum and how the heights are
derived (`"from reference station 9447130, with offsets"`), and
`FileName(stationId)` for the file name. `s100 tides predict --format s104`
writes predictions this way from the station catalogue.

PureHDF's writer needs runtime code generation, so writing works in a trimmed
application but not under NativeAOT. Reading works under both.

## Write a gridded dataset

`S104GriddedWriter.Encode` turns an `S104Dataset` into an S-104 Edition 2.0.0
file in data coding format 2 (regular grid), the layout the reader reads back.
Each `WaterLevelCoverage` is one time step of the same grid. Like the station
writer, it returns an `Hdf5WriteGroup` for `PureHdfWriter` to write.

Edition 2.0.0 allows only format 2 for gridded water level: Table 10-1 says
S-104 contains one format, regularly gridded data; Table 12-2 allows only
`dataCodingFormat` 2; and Table 12-9 lists only `regularGrid`, with
`irregularGrid` and `variableCellSize` not used. There's no writer for a
curvilinear grid or mesh at its own points, as `S111UngeorectifiedGridWriter`
does for currents: such water level is regridded first, on request, by
`NetCdfWaterLevelGrid` (see the NetCdf README). (Annex D-2.1
also names formats 3 and 7, which conflicts with those tables; this library
follows the tables.)

```csharp
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

var start = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
var coverages = Enumerable.Range(0, 24).Select(hour => new WaterLevelCoverage
{
    // The south-west node and the spacing, in degrees (EPSG:4326).
    OriginLatitude = 50.0,
    OriginLongitude = -1.5,
    SpacingLatitudinal = 0.01,
    SpacingLongitudinal = 0.01,
    NumPointsLatitudinal = 100,
    NumPointsLongitudinal = 150,
    TimePoint = start.AddHours(hour),
    // Your model's heights and trends, row-major and south row first:
    // Values[row * 150 + column].
    Values = HeightsAndTrendsAt(start.AddHours(hour)),
}).ToList();

var dataset = new S104Dataset
{
    VerticalDatum = 3,                        // S-100 code: mean sea level
    IssueDate = "20260301",
    IssueTime = "000000Z",
    MethodWaterLevelProduct = "Hydrodynamic model forecast",
    DataDynamicity = 5,                       // hydrodynamic forecast
    WaterLevelTrendThreshold = 0.2,           // m/h
    Coverages = coverages,
};

PureHdfWriter.Write(S104GriddedWriter.Encode(dataset), "104ZZ00EXAMPLE.h5");
```

The writer:

- writes the root metadata (S-104 Ed 2.0.0 Table 12-1), `Group_F` (Table
  10-3), the `WaterLevel` feature container with `axisNames`, the sequencing
  rule and nearest-neighbour interpolation (Table 12-2), one `WaterLevel.01`
  instance with the grid origin, spacing, number of points and record times
  (Table 12-3), and a `Group_NNN` per time step with its `timePoint` and a
  two-dimensional `values` compound of `waterLevelHeight` and
  `waterLevelTrend`.
- adds the `uncertainty` member to every step's values when any coverage has
  `Uncertainties`; steps without them get the fill value −1.0.
- writes a height that isn't a finite number, such as NaN for land in model
  output, as the fill value −9999.0.
- writes the dataset's `issueTime`, `waterLevelTrendThreshold` and
  `dataDynamicity`, which Edition 2.0.0 makes mandatory, and its
  `trendInterval` when it gives one (default 60 minutes).
- writes the root and instance bounding boxes as the grid's cell extent:
  half a spacing outside the outer grid points, rounded outward to 32-bit
  floats and kept within latitudes −90 to 90 and longitudes −180 to 180.
  Each grid point is the sample point of a neighbourhood half a cell in each
  direction (§7.9.1), and this is the extent the reader reports.
- writes no `dataOffsetCode`. §7.9.1 says it should not be encoded for data
  at the grid points. Code 5 (barycentre of cell) is for data at the centres
  of the cells between grid points, with a `values` array one row and one
  column smaller than the number of points (§10.2.2.7, Note).

It throws `ArgumentException`, naming the problem, when the dataset can't be
encoded:

- The data coding format isn't 2, the horizontal CRS isn't EPSG:4326 (or
  unset), or there's no issue date.
- A mandatory attribute is missing: `IssueTime` or `WaterLevelTrendThreshold`
  (Table 12-1), or `DataDynamicity` (Table 12-3). The message names the
  attribute and the table. The threshold must be zero or more and the data
  dynamicity an Edition 2.0.0 code: 1, 2, 3 or 5 (Table 12-10). Hindcast (4)
  was dropped in Edition 2.0.0; the reader still accepts it from older files,
  but the writer refuses it.
- The vertical datum isn't an S-100 vertical datum code. The writer never
  guesses a datum.
- The coverages aren't all on one grid with a positive spacing inside
  latitudes −90 to 90 and longitudes −180 to 180, or one doesn't have a value
  (and an uncertainty, when given) per node.
- The times aren't in UTC, in order and a uniform step of whole seconds apart,
  at most 65,535 s.
- A trend code is above 3, or a height is outside ±99.99 m.

The file has one feature instance, so a dataset read from a file with several
`WaterLevel.NN` instances on different grids can't be written back.

### Derive trends

A model gives heights but no trends. `S104WaterLevelTrends` derives them as
`S104TidePredictions` does: the rise over `trendInterval` (60 minutes by
default) is steady below `waterLevelTrendThreshold`, otherwise increasing or
decreasing.

```csharp
// Before encoding: trends from consecutive heights, 0.2 m/h threshold.
var withTrends = S104WaterLevelTrends.Derive(coverages, thresholdMetresPerHour: 0.2);
```

`Derive` uses the central difference between the steps before and after each
one, and a one-sided difference at the ends or next to a missing height. A
node with no height, or no neighbour with one, gets 0 (unknown), as does a
dataset with one step. `FromNeighbours` works on one step and its neighbours,
for a producer that keeps steps the dataset leaves out
(`NetCdfWaterLevelConverter` uses the file's own neighbours when its step
skips steps), and `Classify` classifies one rate. Readers never recompute
trends; these are for writing. `NetCdfWaterLevelConverter` in
`EncDotNet.S100.Datasets.Pipelines` builds a gridded dataset this way from
NetCDF model output, and `s100 s104 convert` calls it (see
[Command-line rendering](../../docs/cli.md#s104-convert)).

## Main types

- **`S104Dataset`**: a gridded dataset, with its horizontal CRS, vertical
  datum, data coding format, trend threshold and interval, and one coverage
  per time step.
- **`S104DatasetReader`**: reads data coding formats 2 (regular grid), 1
  (time-major station series) and 8 (station-major station series).
  - For format 1, each `Group_NNN/timePoint` is the timestamp, including on
    uneven time axes. The time-major values are transposed into the same
    per-station model as format 8.
  - The reader targets the Edition 2.0.0 HDF5 layout and still reads datasets
    that declare older editions. Schema errors throw
    `S100DatasetSchemaException`.
  - The `waterLevelTrend` compound member accepts the signed and unsigned
    integer widths found in production data, including IC-ENC's `Int16`.
  - The optional `uncertainty` member of each values record, and the optional
    `uncertainty` dataset of each `WaterLevel.NN` instance, are read into
    `WaterLevelCoverage.Uncertainties` and `WaterLevelStation.Uncertainties`
    (S-104 Ed 2.0.0 §10.2.2.4 and Table 10-3). A record's own value overrides
    the instance value. The fill value −1.0 means no uncertainty, and
    `UncertaintyAt` returns `null` for it.
  - A file with more than one vertical datum has a `WaterLevel.NN` instance
    for each, over the same grid (§7.8). `S104Dataset.Coverages` lists every
    step of every instance; `GroupPath` tells the instances apart. An
    instance's own `verticalDatum` becomes `WaterLevelCoverage.VerticalDatum`,
    and its `domainExtent.polygon` becomes `WaterLevelCoverage.DomainExtent`.
    Use `S104Dataset.GetVerticalDatum(coverage)` for the datum that applies.
- **`WaterLevelCoverage`** and **`WaterLevelValue`**: a grid at one time step
  and its values. `WaterLevelCoverage.GroupPath` is the HDF5 path of the
  coverage, such as `/WaterLevel/WaterLevel.01`. Validation findings use it as
  `RelatedFeatureId`.
- **`S104StationSeriesDataset`** and **`WaterLevelStation`**: a station series
  and one station's name, heights and trends, with the dataset's
  `IssueTime`, `WaterLevelTrendThreshold`, `DataDynamicity` and
  `TrendInterval` when it gives them.
- **`S104StationSeriesWriter`** and **`S104TidePredictions`** (namespace
  `EncDotNet.S100.Datasets.S104.Writing`): write a station series, and turn
  tide predictions into one. See [Write a station series](#write-a-station-series).
- **`S104GriddedWriter`** (namespace `EncDotNet.S100.Datasets.S104.Writing`):
  writes a regular-grid dataset. See [Write a gridded dataset](#write-a-gridded-dataset).
- **`S104WaterLevelTrends`** (namespace `EncDotNet.S100.Datasets.S104.Writing`):
  derives `waterLevelTrend` codes from heights. See [Derive trends](#derive-trends).
- **`S104TimeSeriesSampler`**: samples a regular-grid (format 2) dataset at a
  geographic position across its time steps. It returns an `S104TimeSeries`:
  the nearest cell and an `S104TimeSeriesPoint` per step with height and
  trend, in time order and optionally limited to a `from`/`to` range. It finds
  the nearest cell in the coverage's geographic coordinates (EPSG:4326 in
  S-104 Ed 2.0.0) without reprojecting, out to half a spacing past the
  outer grid points. Cells with the fill value report a
  `null` height. The MCP server's `sample` tool uses it for time
  windows.
- **`S104CoverageSource`**: the `ICoverageSource` for the coverage pipeline.
  `AtTime` returns a copy at another time step without moving this one, so
  a pick at one time can run beside a render at another.
  `Metadata.NativeExtent` is the area the grid's cells cover. Values are at
  the grid points and the origin is the south-western point (S-104 Ed 2.0.0
  §4.5.2), and each point stands for a neighbourhood half a cell in each
  direction (§7.9.1). So the extent runs from `origin − spacing / 2` to
  `origin + (numPoints − 0.5) × spacing` on each axis
  (`GridMetadata.CellExtent`). `S104DatasetReader.ReadMetadata`, the processor's
  metadata and the catalog's dataset bounds report the same box, and a pick
  or `sample` finds the nearest grid point anywhere inside it.
  `S104Dataset.DataOffsetCode` reports a `dataOffsetCode` from the
  `WaterLevel` container or else an instance. Code 5 with a `values` array one
  row and one column smaller than `numPointsLatitudinal` by
  `numPointsLongitudinal` is the cell-centre form (§7.9.1; S-104 Ed 2.0.0
  §10.2.2.7, Note): the reader reads the cell centres as the grid, with the
  origin moved half a spacing north-east and one point fewer each way, and
  sets `WaterLevelCoverage.PointsAtCellCentres`. The extent is then the declared grid
  points' box. It checks the first time step's `values` shape without
  reading the values. Any other code or shape is read
  with the values at the grid points: the S-164 test datasets declare 5
  with a value at every grid point, as S-102 does, so they read as before.
- **`S104CoverageStyle`**: the SoundCharts portrayal of water level: the
  palette, station symbols, instruction builders, isoline interval and label
  formats. See [Portrayal](#portrayal).

The `S104DatasetProcessor` that renders, samples and validates a dataset is in
[`EncDotNet.S100.Datasets.Pipelines`](../EncDotNet.S100.Datasets.Pipelines/README.md).

## Portrayal

S-104 Edition 2.0.0 has no portrayal. Clause 9 says the data is used to adjust
depths in the ENC or bathymetry (S-98 Annex C), and the edition removed the
earlier portrayal catalogue. The `content/S104/2.0.0/pc/` folder in
`EncDotNet.S100.Specifications` is empty.

Both renderings below are SoundCharts' own, not IHO symbology.
`S104CoverageStyle` describes them and `S104DatasetProcessor` builds them.
Wherever a user meets them, they're labelled "SoundCharts portrayal: S-104 Ed
2.0.0 defines no symbology" (`S100Products.S104Portrayal`, the S-104 registration's `Portrayal` trait): in SoundCharts'
Object information panel for a station or grid cell and its dataset inspector,
on the **Portrayal** row of `s100 info`, and as `portrayalNote` in the MCP
`list_specs` and `describe_feature` results. `s100 render` and
`render_to_image` draw them unlabelled.
They use one ink colour per palette, draw no colour fill over the ENC, and
avoid magenta (mariner information), red and amber (danger) and blue and green
(depth). Colour doesn't encode the trend or the height.

| Palette | Ink | Square fill and value halo | Isoline label halo |
|---------|-----|----------------------------|--------------------|
| Day | `#0F5E73` | `#FFFFFF` | `#F6FBFE` |
| Dusk | `#9FD3DE` | `#3B4650` | `#3B4650` |
| Night | `#3E7C88` | `#0B0F14` | `#0B0F14` |

Night colours stay under luminance 0.2. `S104CoverageStyle.Palette` holds
them as the colour tokens `S104INK`, `S104FILL`, `S104HALO` and `S104ISOHALO`
(an `ApplicationPalette`); `Palette.Resolve(token, palette)` returns one colour
and `Palette.GetColorPalette(palette)` the `ColorPalette` the station gauges
resolve against.

The style is built with the code-defined portrayal toolkit in
[`EncDotNet.S100.Portrayals`](../EncDotNet.S100.Portrayals/README.md#code-defined-portrayal)
(`EncDotNet.S100.Portrayals.Application`).

### Stations

Fixed-station series (data coding formats 1 and 8) are drawn as a gauge at
each station, on the `s104.stations` sub-layer:

- A 16 px rounded square. The mark inside shows `waterLevelTrend` at the
  selected time step: a chevron up for increasing, a chevron down for
  decreasing, a dash for steady and "?" for unknown. Steady means the change
  is under the dataset's `waterLevelTrendThreshold`.
- The height at the selected step, to the right of the square, in metres above
  the dataset's vertical datum: sign always shown, two decimals, no unit, for
  example `+1.42` or `−0.12` (`FormatStationValue`). It's drawn at
  1:100 000 and larger scales (`StationLabelMaxScaleDenominator`); at smaller
  scales only the square is drawn.
- A station whose height at the step is the fill value (`-9999`) draws "—" in
  the square and no value.

The gauges are ordinary S-100 symbols and text instructions. The symbols are
SVG files in this project's `Symbols/` folder, embedded and served by
`S104CoverageStyle.Symbols` (a `SymbolSet`); the instructions are built by
`S104CoverageStyle.StationSymbols` and `StationLabels` (`InstructionBuilder`s)
with `StationLabelStyle`. They're carried on a
`VectorCoverageSubLayer` and drawn by the same renderer as S-101. So they follow
the same rules as S-101 symbols and labels: the mariner's symbol and text
scale, the label's scale minimum (SCAMIN), label decluttering (a label that
overlaps a higher-priority one is dropped; symbols always draw), upright
symbols and text on a rotated display, and picking. The value label uses the
S-100 Part 9 font characteristics `MonoSpaced` and `Bold`, with a halo
(`TextInstruction.HaloColor`).

The gauges use the warm tile disk cache. Their content scope is a hash of the
dataset's bytes plus `S104CoverageStyle.ContentScope`: the style name, its
`StyleVersion` and the toolkit's version. Bump `StyleVersion` when you change a
symbol or a colour, so tiles drawn with the old style aren't reused.

### Surface

A regular grid (data coding format 2) is drawn as dashed water-level isolines
for the selected step, on the `s104.isolines` sub-layer, with no fill:

- The interval is 0.5 m, or 0.25 m when the dataset's whole range (all steps,
  fill values excluded) is under 1 m (`SelectIsolineInterval`). It's chosen
  once per dataset, so the line density doesn't change while you scrub through
  time.
- Each line is labelled with its level in metres, about every 250 px of line:
  one decimal (two for 0.25 m steps), "−" for negatives and no "+", for example
  `1.0`, `0.5`, `0` or `−0.5` (`FormatIsolineLabel`).
- Lines stop at fill-value nodes. A coarse grid is subdivided bilinearly before
  tracing (`IsolineTracer`) so the lines aren't angular.
- Labels are drawn upright on a rotated display, scale with the mariner's text
  scale, and are dropped where they would overlap another isoline label.

`s100 render` draws the same stations and isolines.

### Visibility and clipping to water

SoundCharts loads a gridded surface hidden; you can show it from the layer
controls. Station gauges are shown by default. `S104DatasetProcessor.IsGriddedSurface`
tells the two apart.

When the surface is shown with an S-101 ENC, the S-98 interoperability rule
`R-101-104-B` (`S98DefaultRules.R_101_104_B_ClipSurfaceToWater`) attaches the
ENC's `LandArea` geometry to the isoline sub-layer
(`IsolineCoverageSubLayer.LandAreaMask`). The isolines are then clipped to
water at output-pixel resolution, in the viewer and in headless renders, so
they never cross land however coarse the grid is. The surface is layered like
S-102 bathymetry, under the ENC's line work.

## Validation

`S104DatasetRules.ValidateFile` checks a dataset's HDF5 file and returns a
`ValidationReport`. `S104DatasetProcessor.Validate()` runs it for you. To run it
directly:

```csharp
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Hdf5.PureHdf;

using var file = PureHdfFile.Open(path);
var report = S104DatasetRules.ValidateFile(file);
foreach (var finding in report.Findings)
    Console.WriteLine($"{finding.RuleId} {finding.Severity}: {finding.Message}");
```

The rules are the IHO S-158:100 Edition 1.0.0 checks on S-100 Part 10c, shared
by the HDF5 products in
[`S158Part100Hdf5Rules`](../EncDotNet.S100.Core/README.md#part-10c-hdf5-checks)
and given the S-104 Edition 2.0.0 tables by `S104Hdf5Profile`. Their ids are the check
ids, such as `S158-100-100_0199`, and their severities the check classes.
A finding's `RelatedFeatureId` is the path of the HDF5 group it's about.
A file that declares an older edition gets only the checks that don't depend
on Edition 2.0.0's tables.

`S104DatasetRules.Default` holds the rules that aren't in S-158:100. They run
on a gridded `S104Dataset`; `S104DatasetProcessor.Validate()` runs both sets.

| Rule ID | Severity | Checks |
|---------|----------|--------|
| `S104-R-1.4` | Info | A grid that declares `DataOffsetCode` 5 has (`numPointsLatitudinal` − 1) × (`numPointsLongitudinal` − 1) values at the cell centres. One finding per instance read at its grid points instead; the S-164 test datasets and NOAA's S-104 files report it. |
| `S104-R-2.2` | Warning | The intervals between `TimePoint`s are within ±10% of the median interval. Skipped when there are fewer than three coverages. |
| `S104-R-3.1` | Warning | `MethodWaterLevelProduct` is set when there's more than one coverage. |
| `S104-R-4.1` | Warning | Water levels other than the fill value are within [-15, 15] m. There's one finding per coverage with values outside the range. `-9999`, `NaN` and ±`Infinity` are skipped. |
| `S104-PROJ-SCHEMA` | Error | The HDF5 dataset failed schema parsing inside `Validate()`. |
| `S104-PROJ-UNSUPPORTED` | Error | The reader raised `S100DatasetNotSupportedException` inside `Validate()`. |

These checks replace earlier `S104-*` rules:

| Earlier rule | Check |
|---|---|
| `S104-R-1.1` (number of values), `S104-STATION-SHAPE` | `S158-100-100_0243` |
| `S104-R-1.2` (data coding format), `S104-R-1.3` (data offset code) | `S158-100-100_0214` |
| `S104-R-2.1` (time order), `S104-STATION-TIME` | `S158-100-100_0245` |
| `S104-R-4.2` (grid extent) | `S158-100-100_0227` and `S158-100-100_0231` |
| `S104-STATION-TREND` | `S158-100-100_0189` |

S-104 Edition 2.0.0 allows only data coding format 2 (regular grid, Table
12-2), so a station file, including one from `S104StationSeriesWriter`, has one
Critical `S158-100-100_0214` finding. `S104DatasetProcessor.Validate()` also
adds `S104-PROJ-AXIS` for swapped coordinates, and `S104-PROJ-REOPEN`
(Warning) when the file can't be opened again to check it.

For the validation API and your own rules, see
[Custom catalogues and validation](../../docs/catalogues-and-validation.md).

## See also

- [Reading product data](../../docs/reading-product-data.md): read grids and
  station series for S-104 and S-111.
- [S-98 interoperability](../../docs/design/s98-interoperability.md): how
  S-104 is layered with other products.
